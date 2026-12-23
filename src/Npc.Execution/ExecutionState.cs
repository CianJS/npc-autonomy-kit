#if !NETSTANDARD2_1
using System.Collections.Immutable;
#endif
using Npc.Decision;

namespace Npc.Execution;

public enum ActionPhase { AwaitingConsent, Running, RetryWait }
public enum EndStatus { Completed, Failed, Cancelled }

/// <summary>욕구 하나와 완료 시 덜어 낼 양(1~100). 그 욕구가 없는 NPC에게는 영향이 없다.</summary>
public sealed record Relief(string Need, int Amount);

public sealed record ActionPolicy(long Duration = 0, long Cooldown = 1, int MaxRetries = 0,
    long RetryDelay = 1, bool NeedsConsent = false)
{
    /// <summary>이 행동이 돕는 욕구. 진행 중인 행동과 함께 저장되며 완료가 확인될 때만 한 번 반영된다.</summary>
#if !NETSTANDARD2_1
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
#endif
    public Relief? Serves { get; init; }

    /// <summary>이 행동으로 경험을 쌓을 상황. 같은 행동도 상황이 다르면 다른 이름을 준다. 진행 중인 행동과 함께 저장된다.</summary>
#if !NETSTANDARD2_1
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
#endif
    public string? Teaches { get; init; }

    internal void Validate()
    {
        if (Duration < 0 || Cooldown < 0 || MaxRetries < 0 || RetryDelay < 1)
            throw new ArgumentException("Invalid duration, cooldown or retry policy.");
        if (Serves != null && (string.IsNullOrWhiteSpace(Serves.Need) || Serves.Amount is < 1 or > 100))
            throw new ArgumentException("Invalid relief.");
        if (Teaches != null) ArgumentException.ThrowIfNullOrWhiteSpace(Teaches);
    }
}

// 명령이 없어도 관찰 번호를 할당한다. 동일한 행동의 다른 대상은 서로 독립적이다.
public sealed record Intent(long Id, string? RequestedId, string? TargetId, string? RequesterId);
public sealed record Activity(Intent Order, string ActionId, string? TargetId, CommandResult Command, string Reason,
    ActionPolicy Policy, ActionPhase Phase, long Remaining, int Retries, long RetryIn, string? LastFailure,
    bool ConsentGranted, string? EvidenceId)
{
#if !NETSTANDARD2_1
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
#endif
    public long? GoalUntil { get; init; }

    /// <summary>이 시도를 시작하게 한 사건의 순번. 끝날 때까지 바뀌지 않으며 사건과 무관한 일이면 없다.</summary>
#if !NETSTANDARD2_1
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
#endif
    public long? CauseEventId { get; init; }
}
public sealed record Cooldown(string ActionId, string? TargetId, long Remaining);
public sealed record Outcome(long OrderId, string ActionId, EndStatus Status, string Reason, long Tick);

/// <summary>게임이 저장할 논리 상태. 실행 중에 발급한 토큰은 포함하지 않는다.</summary>
public sealed record ExecutionState(string NpcId, long Tick, long Version, Intent? Pending,
#if NETSTANDARD2_1
    Activity? Current, Activity? Suspended, IReadOnlyList<Cooldown> Cooldowns, Outcome? Last)
#else
    Activity? Current, Activity? Suspended, ImmutableArray<Cooldown> Cooldowns, Outcome? Last)
#endif
{
    public void Validate()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(NpcId);
#if NETSTANDARD2_1
        if (Cooldowns == null) throw new ArgumentException("Missing cooldowns.");
#else
        if (Cooldowns.IsDefault) throw new ArgumentException("Missing cooldowns.");
#endif
        if (Tick < 0 || Version < 0 || Version == long.MaxValue)
            throw new ArgumentException("Invalid execution clock.");
        var ids = new HashSet<long>();
        var keys = new HashSet<(string, string?)>();
        void CheckId(long id)
        {
            if (id <= 0 || id > Version || !ids.Add(id)) throw new ArgumentException("Invalid order ID.");
        }
        void CheckOrder(Intent order)
        {
            ArgumentNullException.ThrowIfNull(order);
            CheckId(order.Id);
            if (order.RequestedId != null) ArgumentException.ThrowIfNullOrWhiteSpace(order.RequestedId);
            if (order.RequesterId != null) ArgumentException.ThrowIfNullOrWhiteSpace(order.RequesterId);
            if (order.TargetId != null) ArgumentException.ThrowIfNullOrWhiteSpace(order.TargetId);
        }
        void CheckKey(string action, string? target)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(action);
            if (target != null) ArgumentException.ThrowIfNullOrWhiteSpace(target);
            if (!keys.Add((action, target))) throw new ArgumentException("Action state conflict.");
        }
        void CheckActivity(Activity job)
        {
            CheckOrder(job.Order);
            CheckKey(job.ActionId, job.TargetId);
            ArgumentNullException.ThrowIfNull(job.Policy);
            job.Policy.Validate();
            ArgumentException.ThrowIfNullOrWhiteSpace(job.Reason);
            var policy = job.Policy;
            if (job.GoalUntil <= Tick || job.CauseEventId <= 0 || !Enum.IsDefined(job.Phase) || !Enum.IsDefined(job.Command)
                || (job.Order.RequestedId == null) != (job.Command == CommandResult.None)
                || (job.Order.RequestedId == job.ActionId) != (job.Command == CommandResult.Accepted)
                || job.ConsentGranted != (policy.NeedsConsent && job.Phase != ActionPhase.AwaitingConsent)
                || job.Remaining < 0 || job.Remaining > policy.Duration
                || job.Retries < 0 || job.Retries > policy.MaxRetries
                || job.RetryIn < 0 || job.RetryIn > policy.RetryDelay
                || job.Phase != ActionPhase.RetryWait && job.RetryIn != 0
                || job.Phase == ActionPhase.RetryWait && (job.Retries >= policy.MaxRetries || job.Remaining != policy.Duration)
                || job.Phase == ActionPhase.AwaitingConsent && (!policy.NeedsConsent || job.Retries != 0 || job.Remaining != policy.Duration)
                || (job.Phase == ActionPhase.RetryWait || job.Retries > 0) != (job.LastFailure != null))
                throw new ArgumentException("Invalid activity.");
            if (job.LastFailure != null) ArgumentException.ThrowIfNullOrWhiteSpace(job.LastFailure);
        }
        if (Pending != null)
        {
            CheckOrder(Pending);
            if (Pending.Id != Version) throw new ArgumentException("Obsolete pending observation.");
        }
        if (Current != null) CheckActivity(Current);
        if (Suspended != null)
        {
            if (Suspended.Phase != ActionPhase.Running) throw new ArgumentException("Invalid interruption.");
            CheckActivity(Suspended);
        }
        foreach (var item in Cooldowns)
        {
            ArgumentNullException.ThrowIfNull(item);
            CheckKey(item.ActionId, item.TargetId);
            if (item.Remaining <= 0) throw new ArgumentException("Invalid cooldown.");
        }
        if (Last != null)
        {
            CheckId(Last.OrderId);
            ArgumentException.ThrowIfNullOrWhiteSpace(Last.ActionId);
            ArgumentException.ThrowIfNullOrWhiteSpace(Last.Reason);
            if (Last.Tick < 0 || Last.Tick > Tick || !Enum.IsDefined(Last.Status))
                throw new ArgumentException("Invalid outcome.");
        }
        if (TargetMoved(Current) || TargetMoved(Suspended))
            throw new InvalidDataException("Accepted order applied to another target.");
    }

    // 대상을 지정해 수락한 명령은 그 대상에만 적용한다. 거절 뒤 대안과 대상 없는 명령은 제외한다.
    internal bool TargetMoved(Activity? job) =>
        job is { Command: CommandResult.Accepted, Order.TargetId: { } requested } && job.TargetId != requested;
}
