using Npc.Decision;
using Npc.Execution;

namespace Npc.Autonomy;

/// <summary>
/// Busy: 미처리·수락 명령, 승인 대기, 재시도 대기, 후보에 없지만 유효한 일이 있어 손대지 않음. 경로에서 벗어난 계획 단계만 대기 중에도 거둔다. Kept: 하던 일을 유지.
/// Started: 새 일을 시작(중단한 일은 계속 대기). Interrupted: 하던 일을 중단하고 더 급한 일을 시작.
/// Resumed: 중단했던 일을 남은 시간부터 재개.
/// </summary>
public enum PursuitStep { Idle, Busy, Kept, Started, Interrupted, Resumed }

/// <summary>Pursue 한 번의 결과. Plan은 마지막 판단의 근거이며 TryStart에 다시 쓸 수 없다.</summary>
public sealed record Pursuit(PursuitStep Step, Plan? Plan);

public sealed partial class NpcAgent
{
    /// <summary>
    /// 명령 없이 후보 중 할 일을 고르고 유지·전환·복귀한다. 명령 없이 시작했고 choices에 있는 일만 관리한다.
    /// 다른 일이 margin 이상 높을 때만 하던 일을 중단한다. 하던 일이 허용되지 않으면 취소하고 대안을 고른다.
    /// 무명령 업무는 목록에 없어도 valid가 거부하면 취소한다. 미처리 명령이 있으면 Busy로 기다린다.
    /// 시작·전환·재개 뒤에는 CurrentToken을 다시 캡처한다. 완료 효과와 시간 진행은 게임이 처리한다.
    /// </summary>
    public Pursuit Pursue(IReadOnlyList<Opportunity> choices, Func<Activity, bool> valid,
        IReadOnlyDictionary<string, int>? facts = null, int margin = 20)
    {
        EnsureAlive();
        ArgumentNullException.ThrowIfNull(choices);
        ArgumentNullException.ThrowIfNull(valid);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(margin);
        // 아직 시작하지 않은 명령은 게임의 TryStart를 기다린다.
        if (Execution.Pending is { RequestedId: not null }) return new(PursuitStep.Busy, null);
        // valid가 거부한 무명령 업무는 후보 목록에 없어도 비우고 예약을 반환한다.
        Drop(Execution.Current, CurrentToken, valid);
        Drop(Execution.Suspended, SuspendedToken, valid);
        return Choose(choices, valid, facts, margin);
    }

    private void Drop(Activity? job, Guid token, Func<Activity, bool> valid)
    {
        if (job is { Command: CommandResult.None, Phase: ActionPhase.Running } && !valid(job))
            TryCancel(token, "invalid");
    }

    private Pursuit Choose(IReadOnlyList<Opportunity> choices, Func<Activity, bool> valid,
        IReadOnlyDictionary<string, int>? facts, long margin)
    {
        var current = Execution.Current;
        var paused = Execution.Suspended;
        // 동의나 재시도를 기다리던 단계도 목표에 더는 필요 없거나 할 수 없게 되면 거둔다. 계획과 무관한 일은 계속 기다린다.
        if (current is { Command: CommandResult.None, Phase: not ActionPhase.Running } && Find(choices, current)?.Step != null &&
            Weigh(choices, valid, facts, current, margin).Held is { Status: not Eligibility.Allowed } off)
        {
            TryCancel(CurrentToken, off.Reason);
            current = null;
        }
        if ((current != null && !Managed(current, choices)) || (paused != null && !Managed(paused, choices)))
            return new(PursuitStep.Busy, null);

        if (current != null)
        {
            var (plan, held, urgent) = Weigh(choices, valid, facts, current, margin);
            if (held.Status == Eligibility.Allowed)
            {
                // 중단 슬롯이 이미 차 있으면 한 단계만 중단할 수 있다.
                if (paused != null || urgent.Count == 0) return new(PursuitStep.Kept, plan);
                TryPause(CurrentToken);
                var next = StartBest(urgent, valid, facts, null, choices);
                if (next.Step == PursuitStep.Started) return next with { Step = PursuitStep.Interrupted };
                if (TryResume(SuspendedToken, valid)) return Resumed(plan);
            }
            else TryCancel(CurrentToken, held.Reason);
            paused = Execution.Suspended;
        }

        if (paused != null)
        {
            var (plan, held, urgent) = Weigh(choices, valid, facts, paused, margin);
            if (held.Status == Eligibility.Allowed)
            {
                if (urgent.Count > 0 && StartBest(urgent, valid, facts, null, choices) is { Step: PursuitStep.Started } next) return next;
                if (TryResume(SuspendedToken, valid)) return Resumed(plan);
            }
            else TryCancel(SuspendedToken, held.Reason);
        }
        return StartBest(choices, valid, facts, margin, choices);
    }

    // 급한 후보만 다시 본 판단은 버려졌다. 전체 후보로 견준 이 판단이 결과의 근거다.
    private Pursuit Resumed(Plan plan)
    {
        KeepStuck(plan);
        return new(PursuitStep.Resumed, plan);
    }

    private static Opportunity? Find(IReadOnlyList<Opportunity> choices, Activity job)
    {
        foreach (var option in choices)
            if (option != null && option.Id == job.ActionId && option.TargetId == job.TargetId) return option;
        return null;
    }

    private static bool Managed(Activity job, IReadOnlyList<Opportunity> choices) =>
        job.Command == CommandResult.None && job.Phase == ActionPhase.Running && Find(choices, job) != null;

    // 맡은 일과 나머지를 같은 점수로 비교하고 margin 이상 앞선 후보만 남긴다.
    private (Plan Plan, Evaluation Held, List<Opportunity> Urgent) Weigh(IReadOnlyList<Opportunity> choices,
        Func<Activity, bool> valid, IReadOnlyDictionary<string, int>? facts, Activity held, long margin)
    {
        var plan = Decide(choices, facts, null, null, held, margin, valid);
        var mine = plan.Decision.Trace.First(t => t.Id == held.ActionId).Evaluation;
        var urgent = new List<Opportunity>();
        if (mine.Status != Eligibility.Allowed) return (plan, mine, urgent);
        foreach (var row in plan.Decision.Trace)
            if (row.Id != held.ActionId && row.Evaluation.Status == Eligibility.Allowed
                && row.Evaluation.Score >= mine.Score + margin)
                urgent.Add(choices.First(o => o.Id == row.Id));
        return (plan, mine, urgent);
    }

    // valid나 예약에 막힌 후보를 빼고 다음 후보를 고른다.
    // margin이 null이면 후보 일부만 받은 것이므로 Weigh가 전체 후보로 세운 목표를 그대로 쓴다. 경로는 언제나 전체 후보(all)에서 찾는다.
    private Pursuit StartBest(IReadOnlyList<Opportunity> choices, Func<Activity, bool> valid,
        IReadOnlyDictionary<string, int>? facts, long? margin, IReadOnlyList<Opportunity> all)
    {
        var pool = new List<Opportunity>(choices);
        var library = new List<Opportunity>(all);
        Plan plan;
        while ((plan = Decide(pool, facts, null, null, null, margin, valid, library)).Selected is { } pick)
        {
            if (TryStart(plan, valid)) return new(PursuitStep.Started, plan);
            pool.Remove(pick);
            library.Remove(pick);
        }
        return new(PursuitStep.Idle, plan);
    }

    private IReadOnlyList<IActionRule> Hold(IActionRule[] rules, Func<string, string?> target, Activity? held)
    {
        var result = new IActionRule[rules.Length];
        for (int i = 0; i < rules.Length; i++)
        {
            var rule = rules[i];
            var reason = Occupied(rule.Id, target(rule.Id), held);
            result[i] = reason == null ? rule : new ActionRule(rule.Id, _ => Evaluation.Block(reason));
        }
        return result;
    }

    private string? Occupied(string id, string? targetId, Activity? held)
    {
        var state = Execution;
        bool Is(Activity? job) => job != null && job.ActionId == id && job.TargetId == targetId;
        return Is(held) ? null : Is(state.Current) ? "busy" : Is(state.Suspended) ? "suspended"
            : state.Cooldowns.Any(c => c.ActionId == id && c.TargetId == targetId) ? "cooldown" : null;
    }
}
