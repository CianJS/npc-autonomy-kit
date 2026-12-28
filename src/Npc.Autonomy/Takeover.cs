using Npc.Decision;
using Npc.Execution;

namespace Npc.Autonomy;

public sealed partial class NpcAgent
{
    /// <summary>
    /// 하던 일과 멈춰 둔 일을 모두 거두고 부탁받은 일을 시작한다. 두 일은 새 일의 시작이 확정될 때만 "ordered"로 취소된다.
    /// 거절·불가이거나 valid가 거부하면 false이고 두 일과 토큰, 예약, LastDeed는 그대로다. 이유는 plan의 Decision에 있다.
    /// Command가 Accepted인데 false이면 valid나 예약에 막힌 것이다. 승인이나 재시도를 기다리는 일은 거두지 않고 busy로 답한다.
    /// 평가 함수와 valid는 아직 하던 일을 거두기 전에 부른다. 예외가 나도 두 일을 그대로 두고 전파한다.
    /// plan은 판단 근거이며 시작에 다시 쓸 수 없다.
    /// </summary>
    public bool TryTakeOver(Opportunity order, string? requester, Func<Activity, bool> valid, out Plan plan,
        IReadOnlyDictionary<string, int>? facts = null)
    {
        EnsureAlive();
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(valid);
        bool started = false;
        try
        {
            plan = Decide(new[] { order }, facts, order.Id, requester, held: null,
                replacing: Execution.Current is null or { Phase: ActionPhase.Running });
            if (plan.Decision.Command == CommandResult.Accepted)
                started = Execution is { Current: null, Suspended: null } ? TryStart(plan, valid) : Replace(plan, order, requester, valid);
            return started;
        }
        finally
        {
            // 시작하지 못한 부탁이 남으면 스스로 할 일을 고르지 못한다.
            if (!started) InvalidatePlan();
        }
    }

    // 실행기의 사본에서 취소와 시작을 마친 뒤 통째로 바꾼다. 도중에 거부되거나 예외가 나면 사본만 버린다.
    private bool Replace(Plan plan, Opportunity order, string? requester, Func<Activity, bool> valid)
    {
        var next = new ActionRunner(Execution);
        // 마지막에 끝난 일은 하던 일로 남긴다.
        next.TryCancel(next.SuspendedToken, "ordered");
        next.TryCancel(next.CurrentToken, "ordered");
        var decision = plan.Decision with { Revision = next.Observe(order.Id, order.TargetId, requester) };
        bool Start() => next.TryStart(decision, order.Policy ?? DefaultPolicy, valid, _ => order.TargetId,
            Deadline(order), order.Incident?.EventId);

        // 하던 일과 대상이 같으면 예약을 이어 쓴다. 다르면 새 예약을 얻은 뒤에 이전 예약을 반환한다.
        var (old, tools) = (_claim, _tools);
        bool same = old != null && Execution.Current?.TargetId == order.TargetId;
        // 하던 일에 함께 쓰던 물건이 새 일의 대상이면 그 예약을 대상의 예약으로 바꿔 쓴다.
        IDisposable? tool = null;
        if (!same && order.TargetId != null) tools?.TryGetValue(order.TargetId, out tool);
        if (!(same || tool != null ? Start() : Reserve(order.Id, order.TargetId, Start))) return false;
        if (!same)
        {
            old?.Dispose();
            if (_claim == old) _claim = tool;
        }
        if (tools != null)
        {
            if (tool != null) tools.Remove(order.TargetId!);
            Release(tools);
            if (_tools == tools) _tools = null;
        }
        _runner = next;
        _last = null;
        Began(order);
        return true;
    }
}
