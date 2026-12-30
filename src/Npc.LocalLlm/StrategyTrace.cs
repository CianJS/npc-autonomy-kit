namespace Npc.LocalLlm;

public enum StrategyTraceResult
{
    /// <summary>적힌 결과대로라면 목표의 조건이 맞는 순서를 만들었다. 게임에서 실제로 되는지는 확인하지 않았다.</summary>
    Proposed,
    /// <summary>더 고를 행동이 없어 멈췄다. 전부 찾아본 것이 아니므로 길이 없다는 뜻은 아니다.</summary>
    Stalled,
    /// <summary>모델 호출이나 단계 수의 한도에 걸렸다.</summary>
    Limited,
    /// <summary>모델이 보기 가운데 알맞은 행동이 없다고 답했다.</summary>
    Declined,
    /// <summary>모델의 답이 잘렸거나 보기와 정확히 같지 않았다.</summary>
    Rejected,
    /// <summary>요청을 만들 수 없었거나, 통신 오류, 시간 초과, 취소로 멈췄다.</summary>
    Failed
}

/// <summary>한 단계를 어떻게 정했는지. 번호는 StrategyProblem.Primitives의 것이다.</summary>
public sealed class StrategyTraceStep
{
    internal StrategyTraceStep(IReadOnlyList<int> eligible, bool asked) => (Eligible, Asked) = (eligible, asked);

    /// <summary>이 단계에서 고를 수 있던 행동 전부. 모델에 보인 순서와 같다.</summary>
    public IReadOnlyList<int> Eligible { get; }
    /// <summary>참이면 HTTP 요청을 한 번 시도했다. 거짓이면 규칙으로 정했다.</summary>
    public bool Asked { get; }
    /// <summary>모델을 더 부르지 않고 남은 여러 후보 중 CPU가 골랐다.</summary>
    public bool Planned => !Asked && Eligible.Count > 1;
    /// <summary>고른 행동이 Eligible의 몇 번째인지. 0부터 센다. 모델이 고르지 않았거나 믿을 답을 받지 못했으면 null이다.</summary>
    public int? Position { get; internal set; }
}

/// <summary>제안 하나를 만든 과정. 실행 기록이 아니다. 이름, ID, 사실의 값, 프롬프트와 모델의 답은 담지 않는다.</summary>
public sealed class StrategyTrace
{
    internal StrategyTrace(StrategyTraceResult result, IReadOnlyList<StrategyTraceStep> steps) => (Result, Steps) = (result, steps);

    public StrategyTraceResult Result { get; }
    public IReadOnlyList<StrategyTraceStep> Steps { get; }
    /// <summary>시도한 HTTP 요청 수. 모델이 사양한 요청도 센다.</summary>
    public int Calls => Steps.Count(s => s.Asked);
    /// <summary>모델 없이 규칙으로 정한 단계 수.</summary>
    public int Forced => Steps.Count(s => !s.Asked);
}
