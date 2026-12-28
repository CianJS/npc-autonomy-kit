namespace Npc.Execution;

/// <summary>
/// 실행기가 끝낸 일 하나의 증거. 게임이 직접 만들 수 없으므로 말로 한 주장과 구별된다.
/// RequesterId는 부탁이나 명령을 수락해서 한 일에만 있다. Version은 같은 행위자의 종료 순서이며 저장 뒤에도 이어진다.
/// </summary>
public sealed class Deed
{
    public string ActorId { get; }
    public string? RequesterId { get; }
    public string ActionId { get; }
    public string? TargetId { get; }
    public EndStatus Status { get; }
    public string Reason { get; }
    public long Tick { get; }
    public long Version { get; }

    /// <summary>시작할 때의 ActionPolicy.Teaches. 이 결과가 어떤 상황의 경험인지 나타낸다.</summary>
    public string? Teaches { get; }

    // 동의를 받지 못해 시작하지 못한 채 끝났다. 행위자의 잘못으로 보지 않는다.
    internal bool AwaitedConsent { get; }
    // 이 결과를 낸 명령. 이름과 대상이 같은 다른 시도와 구별한다.
    internal long OrderId { get; }

    internal Deed(string actorId, Activity job, Outcome end, long version)
    {
        ActorId = actorId;
        RequesterId = job.Command == Npc.Decision.CommandResult.Accepted ? job.Order.RequesterId : null;
        ActionId = job.ActionId;
        TargetId = job.TargetId;
        Status = end.Status;
        Reason = end.Reason;
        Tick = end.Tick;
        Version = version;
        Teaches = job.Policy.Teaches;
        AwaitedConsent = job.Phase == ActionPhase.AwaitingConsent;
        OrderId = job.Order.Id;
    }
}
