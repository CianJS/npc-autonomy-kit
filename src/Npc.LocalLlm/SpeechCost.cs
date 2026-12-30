using System.Diagnostics;
using Npc.Autonomy;

namespace Npc.LocalLlm;

// 서버별로 최근의 입력 처리 시간과 토큰당 생성 시간만 기억한다. 플레이어의 말은 저장하지 않는다.
internal sealed class SpeechCost
{
    private readonly Stopwatch _age = new();
    private double _readMs, _tokenMs, _errorMs;
    private const int DecodeSteps = LlamaCppModel.ConversationTokens - 1;
    private double EstimateMs => _readMs + DecodeSteps * _tokenMs;
    private int _limited;
    internal int Limited => Volatile.Read(ref _limited);

    internal void Observe(LlamaCppModel.SpeechTiming timing)
    {
        // 첫 토큰은 입력과 함께 계산된다. 짧은 제어 응답은 속도 표본으로 쓰지 않는다.
        if (timing.Tokens < 4 || !(timing.ReadMs > 0 && timing.WriteMs > 0) ||
            double.IsInfinity(timing.ReadMs) || double.IsInfinity(timing.WriteMs)) return;
        lock (_age)
        {
            bool recent = _age.IsRunning && _age.ElapsedMilliseconds < 30000;
            double tokenMs = timing.WriteMs / (timing.Tokens - 1);
            // 캐시 적중과 장면 전환이 번갈아 일어날 때 최근 예측 오차만큼 여유를 둔다.
            double observed = timing.ReadMs + DecodeSteps * tokenMs;
            _errorMs = recent ? (3 * _errorMs + Math.Abs(observed - EstimateMs)) / 4 : 0;
            // 같은 인물의 대화는 앞부분을 재사용한다. 장면 전환으로 다시 길어진 입력을 짧은 이전 표본이 가리지 않게 한다.
            _readMs = recent ? Math.Max(timing.ReadMs, (_readMs + timing.ReadMs) / 2) : timing.ReadMs;
            _tokenMs = recent ? Math.Max(tokenMs, (_tokenMs + tokenMs) / 2) : tokenMs;
            _age.Restart();
        }
    }

    internal bool Limit(DialoguePrompt prompt)
    {
        if (prompt.RemainingMilliseconds is not int remaining || prompt.HasPurpose || !LlamaCppModel.CanLimit(prompt)) return false;
        lock (_age)
        {
            if (!_age.IsRunning || _age.ElapsedMilliseconds >= 30000 ||
                EstimateMs + _errorMs <= remaining) return false;
            _limited++;
            return true;
        }
    }
}
