namespace Npc.Decision;

/// <summary>게임이 인지 가능한 사건만 골라 시간순으로 전달한다.</summary>
public sealed record Memory(string EventId, string Kind, string SubjectId);

/// <summary>한 번의 판단에 사용할 스냅샷. 호출 중에는 컬렉션을 변경하지 않는다.</summary>
public sealed record NpcInput(
    string NpcId,
    long Revision,
    string? RequestedId,
    IReadOnlyDictionary<string, int> Facts,
    IReadOnlyList<Memory> Memories);

public enum Eligibility { Allowed, Refused, Blocked }
public enum CommandResult { None, Accepted, Refused, Unavailable }

public sealed record Evaluation(
    Eligibility Status, int Score, string Reason, string? EvidenceId = null)
{
    public static Evaluation Allow(int score, string reason) => new(Eligibility.Allowed, score, reason);
    public static Evaluation Refuse(string reason, string? evidenceId = null) =>
        new(Eligibility.Refused, 0, reason, evidenceId);
    public static Evaluation Block(string reason) => new(Eligibility.Blocked, 0, reason);
}

/// <summary>Id는 후보의 고유 키다. Evaluate는 상태를 변경하지 않는 결정적 함수여야 한다.</summary>
public interface IActionRule
{
    string Id { get; }
    Evaluation Evaluate(NpcInput input);
}

/// <summary>별도 클래스 없이 메서드나 람다로 후보를 등록할 수 있다.</summary>
public sealed class ActionRule(string id, Func<NpcInput, Evaluation> evaluate) : IActionRule
{
    private readonly Func<NpcInput, Evaluation> _evaluate =
        evaluate ?? throw new ArgumentNullException(nameof(evaluate));

    public string Id { get; } = id;
    public Evaluation Evaluate(NpcInput input) => _evaluate(input);
}

public sealed record Trace(string Id, Evaluation Evaluation);

/// <summary>
/// Command와 Reason은 요청 결과다. 요청이 없을 때만 선택된 행동이 Reason을 정한다.
/// SelectedId는 대체 행동일 수 있고, null이면 새 행동을 시작하지 않는다.
/// </summary>
public sealed record Decision(
    string NpcId, long Revision, string? SelectedId, CommandResult Command,
    string Reason, IReadOnlyList<Trace> Trace);

public interface IDecider
{
    Decision Decide(NpcInput input, IReadOnlyList<IActionRule> rules);
}
