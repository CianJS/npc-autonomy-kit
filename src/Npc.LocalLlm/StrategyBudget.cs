using System.Diagnostics;

namespace Npc.LocalLlm;

/// <summary>
/// 선택 사항. 최근 프레임과 부하에 여유가 이어졌을 때만 StrategyAdvisor가 새로 묻게 한다. 이미 보낸 요청은 멈추지 않는다.
/// 게임마다 하나를 만들어 모든 NPC가 공유하고, 가장 급한 NPC부터 묻는다. 60fps가 기준이다.
/// 목표 프레임이 더 낮거나 여유를 직접 판단하는 게임은 이 객체 없이 자기 값을 spareTime에 넘긴다.
/// <code>
/// using var load = WindowsInferenceLoad.Start(budget.ReportLoad); // 64비트 Windows에서만. 다른 곳은 직접 재거나 생략한다.
/// budget.ReportFrame(frameMilliseconds);                          // 프레임마다 한 번
/// if (budget.HasSpareTime &amp;&amp; !advisor.IsBusy)                     // 묻는 데 쓸 자료는 이 뒤에 만든다.
///     foreach (var npc in stuckByUrgency)                         // 가장 급한 NPC가 먼저
///         if (Ask(npc, spareTime: true) != null) break;           // Ask는 게임이 advisor.TryRequest를 부르는 함수
/// </code>
/// </summary>
public sealed class StrategyBudget
{
    // 초. 여유가 Settle만큼 끊기지 않아야 묻는다. 끊긴 보고는 여유로 보지 않는다.
    private const double Settle = 1, FrameStale = 0.25, LoadStale = 1;

    // 부하는 측정 스레드에서, 나머지는 게임 스레드에서 온다. 잠금 안에서는 계산만 한다.
    private readonly object _gate = new();
    private readonly Func<double> _clock;
    // 느린 프레임과 바쁜 장치의 기준은 FrameBudget의 것을 그대로 쓴다. 하나는 CPU만, 하나는 GPU만 본다.
    private readonly FrameBudget _cpuBudget = new(0);
    private readonly FrameBudget? _gpuBudget;
    private double _cpu = -1, _gpu = -1;
    // 부하를 받지 않는 동안에는 양의 무한대라 끊긴 것으로 보지 않는다.
    private double _loadAt = double.PositiveInfinity;
    private double _frameAt = double.NegativeInfinity;
    private double _quietSince = double.PositiveInfinity;

    /// <param name="cpuOnly">모델 서버가 GPU를 전혀 쓰지 않으면 true. GPU 부하와 GPU 대기를 보지 않는다.</param>
    public StrategyBudget(bool cpuOnly = false) : this(cpuOnly, () => (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency) { }

    // clock은 단조 증가하는 초. 테스트가 기다리지 않고 시간을 넘길 때만 바꾼다.
    internal StrategyBudget(bool cpuOnly, Func<double> clock)
    {
        _clock = clock;
        if (!cpuOnly) _gpuBudget = new FrameBudget(FrameBudget.AllLayers);
    }

    /// <summary>
    /// 새로 물어도 되는지. 느린 프레임이나 바쁜 장치 없이 1초가 이어졌을 때만 참이다. 기다리거나 할당하지 않는다.
    /// 프레임 보고가 0.25초, 알리던 부하가 1초 넘게 끊기면 거짓이고 다시 1초를 잰다.
    /// </summary>
    public bool HasSpareTime
    {
        get
        {
            lock (_gate)
            {
                double now = _clock();
                return now - _frameAt <= FrameStale && now - _loadAt <= LoadStale && now - _quietSince >= Settle;
            }
        }
    }

    /// <summary>게임 스레드에서 프레임마다 한 번 알린다. 0 이하·NaN·무한대인 프레임 시간은 보고하지 않은 것과 같다.</summary>
    /// <param name="frameMilliseconds">직전 프레임 전체 시간. 수직 동기화나 프레임 제한을 기다린 시간도 넣는다.</param>
    /// <param name="gpuQueueWaitMilliseconds">게임이 GPU를 기다리며 실제로 막혀 있던 시간. 재지 않으면 0이다.</param>
    public void ReportFrame(double frameMilliseconds, double gpuQueueWaitMilliseconds = 0)
    {
        if (!(frameMilliseconds > 0) || double.IsInfinity(frameMilliseconds)) return;
        lock (_gate)
        {
            double now = _clock();
            _cpuBudget.Report(frameMilliseconds, _cpu, -1, now);
            _gpuBudget?.Report(frameMilliseconds, -1, _gpu, now, gpuQueueWaitMilliseconds);
            bool quiet = _cpuBudget.LevelAt(now) == 0 && (_gpuBudget?.LevelAt(now) ?? 0) == 0 && now - _loadAt <= LoadStale;
            if (!quiet || now - _frameAt > FrameStale) _quietSince = now;
            _frameAt = now;
        }
    }

    /// <summary>
    /// 부하를 0..1로 약 0.2초마다 알린다. 어느 스레드에서 불러도 되며 다음 프레임 보고부터 쓴다. 부르지 않으면 프레임만 본다.
    /// 범위를 벗어나거나 NaN인 값은 모르는 것으로 본다. 둘 다 모르면(-1, -1) 다시 프레임만 본다.
    /// </summary>
    /// <param name="cpu">PC 전체의 CPU 사용률.</param>
    /// <param name="gpu">게임 프로세스의 렌더링 GPU 사용률. 장치 전체 값에는 모델 서버의 추론도 들어간다.</param>
    public void ReportLoad(double cpu, double gpu)
    {
        lock (_gate)
        {
            _cpu = cpu >= 0 && cpu <= 1 ? cpu : -1;
            _gpu = gpu >= 0 && gpu <= 1 ? gpu : -1;
            double now = _clock();
            // 두 프레임 사이에 부하 보고가 끊겼다 돌아오면 이전 시각을 덮기 전에 감지한다.
            if (now - _loadAt > LoadStale) _quietSince = now;
            _loadAt = _cpu < 0 && _gpu < 0 ? double.PositiveInfinity : now;
        }
    }
}
