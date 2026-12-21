using Npc.Decision;
using Npc.Execution;

namespace Npc.Autonomy;

/// <summary>
/// 요청자의 토큰 처리 기준으로 나눈다.
/// Rejected: 토큰·행동·상대·보드가 맞지 않거나 valid가 거부해 아무것도 바꾸지 않음. 요청 행동은 그대로 남는다.
/// Gone: 상대가 떠남. Moved: 상대 후보에 요청한 일이 없거나 대상이 달라짐. 두 경우 요청 행동은 취소되고 상대는 그대로다.
/// 아래 네 값은 요청이 전달되어 요청 행동이 완료된 경우다.
/// Busy: 상대가 일하는 중이거나 중단한 일·명령을 가지고 있어 손대지 않음. Refused: 상대의 규칙이 거절함.
/// Unavailable: 막힌 일이거나, 수락했지만 시작하지 못함. Accepted: 상대가 요청한 일을 정확한 대상에서 시작함.
/// 시작한 일의 정책이 동의를 요구하면 상대의 Current는 AwaitingConsent이며 TryApprove 전에는 실행 중이 아니다.
/// </summary>
public enum HandoffStatus { Rejected, Gone, Moved, Busy, Refused, Unavailable, Accepted }

/// <summary>
/// 요청 한 번의 결과. Plan은 상대의 판단 근거이며 시작에 다시 쓸 수 없다.
/// Delivered이면 요청 행동이 이 호출에서 한 번 완료되었으므로 게임은 요청 행동의 효과를 한 번만 반영한다.
/// 상대가 실제로 일을 시작한 경우는 Accepted뿐이다.
/// </summary>
public sealed record Handoff(HandoffStatus Status, Plan? Plan)
{
    public bool Delivered => Status is HandoffStatus.Busy or HandoffStatus.Refused
        or HandoffStatus.Unavailable or HandoffStatus.Accepted;
}

public sealed partial class NpcAgent
{
    /// <summary>
    /// 완료할 차례가 된 요청 행동(action, 대상은 helper.Id)의 토큰을 한 번 소비해 helper에게 request를 target에서 해 달라고 요청한다.
    /// target은 요청한 일의 정확한 대상이며 대상 없는 일은 null이다. helper의 choices에서 request의 대상이 다르면 Moved다.
    /// helper는 자신의 규칙으로 Decide(request, requester: 이 NPC)를 내리고, 수락하면 그 대상에서만 시작한다.
    /// 거절·불가면 helper는 시작하지 않으며 다음 Pursue나 Decide에서 다른 일을 고른다.
    /// valid는 요청 행동에 대해 상태를 바꾸기 전 한 번, helper가 시작할 일에 대해 따로 한 번 부른다.
    /// 두 NPC는 같은 WorkBoard(또는 둘 다 없음)를 써야 한다.
    /// 규칙·정책·valid에서 예외가 나면 helper에 미처리 명령과 예약을 남기지 않고, 요청 행동을 소비하지 않은 채 전파한다.
    /// </summary>
    public Handoff Ask(Guid token, string action, NpcAgent helper, IReadOnlyList<Opportunity> choices,
        string request, string? target, Func<Activity, bool> valid, IReadOnlyDictionary<string, int>? facts = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(action);
        ArgumentNullException.ThrowIfNull(helper);
        ArgumentNullException.ThrowIfNull(choices);
        ArgumentException.ThrowIfNullOrWhiteSpace(request);
        if (target != null) ArgumentException.ThrowIfNullOrWhiteSpace(target);
        ArgumentNullException.ThrowIfNull(valid);
        if (_disposed || token == Guid.Empty || token != CurrentToken || helper == this || helper.Id == Id
            || !ReferenceEquals(_board, helper._board)
            || Execution.Current is not { Phase: ActionPhase.Running, Remaining: 0 } job
            || job.ActionId != action || job.TargetId != helper.Id)
            return new(HandoffStatus.Rejected, null);
        if (helper._disposed)
        {
            TryCancel(token, "helper_gone");
            return new(HandoffStatus.Gone, null);
        }
        // 요청 행동의 유효성은 상태를 바꾸기 전에 한 번만 확정한다. 상대가 시작한 일로 다시 판정하지 않는다.
        if (!valid(job)) return new(HandoffStatus.Rejected, null);
        Func<Activity, bool> confirmed = _ => true;

        Opportunity? asked = null;
        foreach (var option in choices)
            if (option != null && option.Id == request) { asked = option; break; }
        if (asked == null || asked.TargetId != target)
        {
            TryCancel(token, "target_moved");
            return new(HandoffStatus.Moved, null);
        }

        // 일하는 중이거나 중단한 일·명령이 있는 상대는 덮어쓰지 않는다.
        var state = helper.Execution;
        if (state.Current != null || state.Suspended != null || state.Pending is { RequestedId: not null })
            return TryComplete(token, confirmed) ? new(HandoffStatus.Busy, null) : new(HandoffStatus.Rejected, null);

        Plan plan;
        bool started;
        try
        {
            plan = helper.Decide(choices, facts, request, Id);
            started = plan.Decision.Command == CommandResult.Accepted && helper.TryStart(plan, valid);
        }
        catch
        {
            helper.InvalidatePlan();
            throw;
        }
        if (!started) helper.InvalidatePlan();

        // 상대가 시작한 뒤 확정된 요청 행동을 완료한다. 완료하지 못하면 상대의 일을 되돌린다.
        if (!TryComplete(token, confirmed))
        {
            if (started) helper.TryCancel(helper.CurrentToken, "request_withdrawn");
            return new(HandoffStatus.Rejected, null);
        }
        if (started) return new(HandoffStatus.Accepted, plan);
        return new(plan.Decision.Command == CommandResult.Refused ? HandoffStatus.Refused : HandoffStatus.Unavailable, plan);
    }
}
