using Npc.Decision;
using Npc.Execution;

namespace Npc.Autonomy;

/// <summary>게임이 내놓은 활동 하나와 비워 둘 시간. 같은 활동도 시간이 여럿이면 하나씩 준다. 시작을 포함하고 끝을 제외한다.</summary>
public sealed record PlanSlot(Opportunity Activity, long StartsAt, long Until);

/// <summary>Slot을 견준 결과. Score가 없으면 Reason 때문에 견주지 않았다. Total은 내역의 합이다.</summary>
public sealed record PlanOption(PlanSlot Slot, string Reason, Score? Score = null, long Total = 0);

/// <summary>고른 일정과 모든 후보의 근거. Selected가 null이면 일정을 세울 마음이 없다. 예약은 게임이 TryPlan이나 TryInvite로 한다.</summary>
public sealed record PlanChoice(PlanOption? Selected, IReadOnlyList<PlanOption> Options);

/// <summary>Requester가 지금 바로 해 달라고 청한 일. Urgency는 0~100이며 점수에 더한다. 끝내야 할 시각은 Order.Goal.Until에 적는다.</summary>
public sealed record AgendaRequest(Opportunity Order, string Requester, int Urgency = 0);

/// <summary>
/// 부탁을 견주는 기준. Margin은 하던 일이나 일정을 접으려면 앞서야 하는 점수, Promise는 다른 사람이 함께하는 일정에 더하는 점수다.
/// EmergencyAt을 주면 Urgency가 그 이상인 부탁은 점수와 약속을 따지지 않고 먼저 한다. 게임의 금지와 거절, 동의 절차는 넘지 못한다.
/// </summary>
public sealed record RequestTuning(int Margin = 10, int Promise = 20, int? EmergencyAt = null);

/// <summary>
/// Accept: 따른다. Defer: RetryAt에 다시 물으면 다른 일과 겹치지 않는다. Decline: 거절한다.
/// Unavailable: 지금 상태로는 할 수 없다. 거절이 아니다.
/// </summary>
public enum RequestAnswer { Accept, Defer, Decline, Unavailable }

/// <summary>
/// 부탁을 따르면 접어야 하는 일. ActivityId가 있으면 일정이고 없으면 하던 일이나 멈춰 둔 일이다.
/// Total이 null이면 이미 맡은 일이거나 값을 알 수 없어 견주지 않는다. Promise는 Total에 들어 있다.
/// </summary>
public sealed record HeldWork(string ActionId, long? ActivityId, long? Total, Score? Score, string Reason, int Promise = 0)
{
    // 하던 일이나 부탁받아 비운 시간이면 그 일의 대상, 순번, 부탁한 사람이다. 같은 ActionId의 다른 일과 구별한다.
    internal string? TargetId { get; init; }
    internal long? OrderId { get; init; }
    internal string? RequesterId { get; init; }
}

/// <summary>답과 근거. Score와 Total은 부탁받은 일의 점수이고, Held는 그 때문에 접어야 하는 일이다.</summary>
public sealed record RequestDecision(RequestAnswer Answer, string Reason, long Total, Score? Score,
    IReadOnlyList<HeldWork> Held, long? RetryAt = null)
{
    // TryAnswer가 이 답으로 시작한 일. 같은 부탁을 취소하고 다시 받은 일과 구별한다.
    internal (string Npc, long Order)? Started { get; init; }
    // 그때 실제로 거둔 일. 공개된 Held는 게임이 바꿔 쓸 수 있으므로 약속을 어긴 근거로 쓰지 않는다.
    internal DroppedWork? Dropped { get; init; }
}

internal sealed record DroppedWork(NpcAgent Worker, SharedAgenda Agenda, IReadOnlyList<HeldWork> Work);

public sealed partial class NpcAgent
{
    /// <summary>
    /// 게임이 내놓은 활동과 시간 가운데 지금의 욕구, 선호, 신뢰와 경험으로 하나를 고른다. 겹치는 시간은 피하고, 합계가 0 이하이면 고르지 않는다.
    /// 읽기만 한다. 점수가 같으면 이른 시간, 짧은 시간, ID의 Ordinal 순이다.
    /// </summary>
    public PlanChoice ChoosePlan(SharedAgenda agenda, IReadOnlyList<PlanSlot> slots, IReadOnlyDictionary<string, int>? facts = null)
    {
        EnsureSameTime(agenda);
        ArgumentNullException.ThrowIfNull(slots);
        var input = Read(0, null, facts);
        var mine = agenda.Capture().Activities.Where(a => a.Includes(Id)).ToArray();
        // 맡은 일은 스스로 멈출 수 없으므로 그동안에는 새 일정을 넣지 않는다.
        var (current, paused) = (Execution.Current, Execution.Suspended);
        long busyUntil = Promised(paused) ? After(After(Tick, Left(current)), Left(paused)) : Promised(current) ? After(Tick, Left(current)) : Tick;
        var options = new List<PlanOption>(slots.Count);
        foreach (var slot in slots)
        {
            ArgumentNullException.ThrowIfNull(slot);
            Check(slot.Activity, nameof(slots));
            var (option, goal) = (slot.Activity, slot.Activity.Goal);
            if (slot.StartsAt < 0 || slot.Until <= slot.StartsAt) throw new ArgumentException("Invalid slot.", nameof(slots));
            if (option.Incident != null || option.Step != null || goal.Aim != null)
                throw new ArgumentException($"'{option.Id}' depends on the present and cannot be planned ahead.", nameof(slots));
            string? closed = slot.StartsAt < Tick ? "past"
                : slot.StartsAt < goal.StartsAt || slot.Until > goal.Until ? "goal_window"
                : (option.Policy ?? DefaultPolicy).Duration >= slot.Until - slot.StartsAt ? "too_short"
                : mine.Any(a => a.ActionId == option.Id) ? "planned"
                : mine.Any(a => a.StartsAt < slot.Until && slot.StartsAt < a.Until) ? "occupied"
                : slot.StartsAt < busyUntil ? "committed" : null;
            if (closed != null)
            {
                options.Add(new(slot, closed));
                continue;
            }
            var (evaluation, score, total) = Appraise(option, input, slot.StartsAt, option.Partner);
            options.Add(new(slot, score != null && total <= 0 ? "no_motive" : evaluation.Reason, score, total));
        }
        var best = options.Where(o => o.Score != null && o.Total > 0).OrderByDescending(o => o.Total)
            .ThenBy(o => o.Slot.StartsAt).ThenBy(o => o.Slot.Until)
            .ThenBy(o => o.Slot.Activity.Id, StringComparer.Ordinal).ThenBy(o => o.Slot.Activity.TargetId, StringComparer.Ordinal).FirstOrDefault();
        return new(best, options.AsReadOnly());
    }

    /// <summary>
    /// 부탁을 따를지, 하던 일과 겹치는 일정을 지킬지 견준다. 읽기만 하므로 몇 번을 불러도 상태가 같으면 답도 같다.
    /// known에는 하던 일과 일정에 해당하는 후보를 준다. 일정은 ActionId로, 하던 일은 대상까지 맞춰 찾는다. 없으면 견주지 않고 지킨다.
    /// known의 평가 함수는 지금 시작할 수 있는지가 아니라 그 일이 아직 유효한지 답한다.
    /// </summary>
    public RequestDecision WeighRequest(SharedAgenda agenda, AgendaRequest request, IReadOnlyList<Opportunity> known,
        RequestTuning? tuning = null, IReadOnlyDictionary<string, int>? facts = null)
    {
        CheckRequest(agenda, request, known, tuning ??= new());

        var order = request.Order;
        // 시작할 때와 같은 기준으로 짝이 맞지 않는 단계와 목표를 미리 거른다.
        if (order.Step != null || order.Goal.Aim != null) new Planning().Add(order);
        long duration = (order.Policy ?? DefaultPolicy).Duration, ticks = Math.Max(1, duration);
        // 실행기가 쓰는 기한이다. 나설 사건의 유효 시간과 기억하는 시간도 들어 있다.
        var deadline = Deadline(order);
        // 기한과 같은 시각에 끝나는 일은 완료하기 전에 취소된다. 시계의 끝을 넘는 시간은 비울 수 없다.
        bool Fits(long start) => start <= long.MaxValue - ticks && (deadline is not { } end || duration < end - start);
        var none = Array.Empty<HeldWork>();
        // 동의나 재시도를 기다리는 일은 TryTakeOver도 거두지 않는다.
        var blocked = Execution.Current is { Phase: not ActionPhase.Running } ? "busy" : Occupied(order.Id, order.TargetId, null);
        if (blocked != null) return new(RequestAnswer.Unavailable, blocked, 0, null, none);
        var evaluation = Gate(Pressed(request), Read(0, order.Id, facts), request.Requester);
        if (evaluation.Status != Eligibility.Allowed)
            return new(evaluation.Status == Eligibility.Refused ? RequestAnswer.Decline : RequestAnswer.Unavailable, evaluation.Reason, 0, null, none);
        if (!Fits(Tick)) return new(RequestAnswer.Unavailable, "too_late", 0, null, none);

        var (score, total) = Weight(request, evaluation, Tick);
        var held = Holding(agenda, request, Tick + ticks, known, tuning, Read(0, null, facts));
        RequestDecision Answer(RequestAnswer answer, string reason, long? retryAt = null) => new(answer, reason, total, score, held, retryAt);

        // 동의를 받기 전에 하던 일과 일정을 먼저 잃지 않게 한다.
        if (order.Policy is { NeedsConsent: true } && held.Count != 0) return Answer(RequestAnswer.Unavailable, "consent_first");
        if (request.Urgency >= tuning.EmergencyAt) return Answer(RequestAnswer.Accept, "emergency");
        if (total <= 0) return Answer(RequestAnswer.Decline, "unwilling");
        if (held.Count == 0) return Answer(RequestAnswer.Accept, "free");
        bool committed = held.Any(h => h.Total == null);
        // 하던 일이 곧 그 일정일 수 있으므로 더하지 않고 가장 값진 것 하나와 견준다.
        var top = held.OrderByDescending(h => h.Total).First();
        if (!committed && total >= top.Total + tuning.Margin) return Answer(RequestAnswer.Accept, "outweighs");

        var why = committed ? "committed" : top.ActivityId != null ? "own_plan" : "own_work";
        long free = Math.Max(After(Tick, 1), After(After(Tick, Left(Execution.Current)), Left(Execution.Suspended)));
        while (Fits(free) && agenda.FindConflict(Id, free, free + ticks) is { } next) free = next.Until;
        return Fits(free) ? Answer(RequestAnswer.Defer, why, free) : Answer(RequestAnswer.Decline, why);
    }

    /// <summary>
    /// 지금 다시 견주어 Accept일 때만 TryTakeOver로 부탁받은 일을 시작하고, 그 뒤에 겹친 일정에서 빠진다. 주인이면 일정을 취소한다.
    /// false이면 하던 일과 멈춰 둔 일, 토큰, 예약, 일정이 그대로다. valid가 마지막에 거부하면 Unavailable과 "invalid"다.
    /// true일 때 decision.Held에서 ActivityId가 있는 것이 접은 일정이다.
    /// </summary>
    public bool TryAnswer(SharedAgenda agenda, AgendaRequest request, IReadOnlyList<Opportunity> known, Func<Activity, bool> valid,
        out RequestDecision decision, RequestTuning? tuning = null, IReadOnlyDictionary<string, int>? facts = null)
    {
        ArgumentNullException.ThrowIfNull(valid);
        decision = WeighRequest(agenda, request, known, tuning, facts);
        if (decision.Answer != RequestAnswer.Accept) return false;
        if (!TryTakeOver(Pressed(request), request.Requester, valid, out var plan, facts))
        {
            decision = NotStarted(decision, plan);
            return false;
        }
        var dropped = new List<HeldWork>();
        foreach (var lost in decision.Held)
            if (lost.ActivityId is not { } id || agenda.Find(id) is { } item && (item.Organizer == Id ? agenda.TryCancel(id) : agenda.TryWithdraw(id, Id)))
                dropped.Add(lost);
        if (Execution.Current is { } started)
            decision = decision with { Started = (Id, started.Order.Id), Dropped = new(this, agenda, dropped) };
        return true;
    }

    private static RequestDecision NotStarted(RequestDecision decision, Plan plan)
    {
        var command = plan.Decision.Command;
        return decision with { Answer = command == CommandResult.Refused ? RequestAnswer.Decline : RequestAnswer.Unavailable,
            Reason = command == CommandResult.Accepted ? "invalid" : plan.Decision.Reason };
    }

    private void CheckRequest(SharedAgenda agenda, AgendaRequest request, IReadOnlyList<Opportunity> known, RequestTuning tuning)
    {
        EnsureSameTime(agenda);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(known);
        Check(request.Order, nameof(request));
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Requester);
        if (request.Urgency is < 0 or > 100) throw new ArgumentOutOfRangeException(nameof(request));
        if (tuning.Margin < 0 || tuning.Promise < 0 || tuning.EmergencyAt is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(tuning));
        foreach (var option in known) Check(option, nameof(known));
    }

    // 직접 겪은 경향은 다른 명령과 같이 부탁을 따를지 정하는 데 쓰지 않는다.
    private (Score Score, long Total) Weight(AgendaRequest request, Evaluation evaluation, long at)
    {
        var (score, total) = Rate(request.Order, evaluation, null, request.Requester);
        int need = NeedAt(request.Order, at);
        return (score with { Rule = evaluation.Score - request.Urgency, Urgency = score.Urgency + request.Urgency, Need = need, Lesson = 0 },
            total + need - score.Lesson);
    }

    private void EnsureSameTime(SharedAgenda agenda)
    {
        EnsureAlive();
        ArgumentNullException.ThrowIfNull(agenda);
        if (agenda.Tick != Tick) throw new ArgumentException("Advance the agenda and the agent to the same tick first.", nameof(agenda));
    }

    // 다툼이 있어도 급한 부탁은 들을 수 있도록, 시작할 때도 견줄 때와 같은 점수로 판단하게 한다.
    private static Opportunity Pressed(AgendaRequest request)
    {
        var (order, urgency) = (request.Order, request.Urgency);
        return order with
        {
            Evaluate = input =>
            {
                var evaluation = order.Evaluate(input);
                return evaluation is { Status: Eligibility.Allowed } ? evaluation with { Score = checked(evaluation.Score + urgency) } : evaluation!;
            }
        };
    }

    private static bool Promised(Activity? job) => job?.Command == CommandResult.Accepted;
    private static long Left(Activity? job) => job?.Remaining ?? 0;
    private static long After(long tick, long span) => span > long.MaxValue - tick ? long.MaxValue : tick + span;

    private IReadOnlyList<HeldWork> Holding(SharedAgenda agenda, AgendaRequest request, long until, IReadOnlyList<Opportunity> known,
        RequestTuning tuning, NpcInput input)
    {
        var held = new List<HeldWork>();
        void Add(string action, long? id, Opportunity? option, long at, string? partner, int promise)
        {
            if (option == null)
            {
                held.Add(new(action, id, null, null, "committed"));
                return;
            }
            // 더는 할 수 없는 일정은 지킬 값이 없다.
            var (evaluation, score, total) = Appraise(option, input, at, partner);
            held.Add(score == null ? new(action, id, 0, null, evaluation.Reason) : new(action, id, total + promise, score, evaluation.Reason, promise));
        }
        // 부탁을 받아 하는 일은 처음 부탁이 얼마나 급했는지 남아 있지 않으므로 값을 매기지 않는다.
        foreach (var job in new[] { Execution.Current, Execution.Suspended })
            if (job != null && (Promised(job) ? null : Find(known, job)) is var option)
            {
                Add(job.ActionId, null, option, Tick, option?.Partner, 0);
                held[^1] = held[^1] with { TargetId = job.TargetId, OrderId = job.Order.Id, RequesterId = Promised(job) ? job.Order.RequesterId : null };
            }
        foreach (var item in agenda.Capture().Activities)
        {
            if (item.StartsAt >= until || item.Until <= Tick || !item.Includes(Id)) continue;
            // 이 부탁을 위해 비워 둔 시간이 되었다. 다른 사람이나 다른 대상에 한 약속은 이름이 같아도 다른 일이다.
            var order = request.Order;
            if (item.ActionId == order.Id && item.StartsAt <= Tick &&
                (item.PromisedTo == null || item.PromisedTo == request.Requester && item.TargetId == order.TargetId)) continue;
            bool host = item.Organizer == Id;
            var option = known.FirstOrDefault(o => o.Id == item.ActionId && (item.PromisedTo == null || o.TargetId == item.TargetId));
            Add(item.ActionId, item.Id, option, Math.Max(Tick, item.StartsAt), option?.Partner ?? (host ? item.PromisedTo : item.Organizer),
                !host || item.PromisedTo != null || item.Guests.Keys.Any(item.Includes) ? tuning.Promise : 0);
            if (item.PromisedTo != null) held[^1] = held[^1] with { TargetId = item.TargetId, RequesterId = item.PromisedTo };
        }
        return held.AsReadOnly();
    }

    // 스스로 고를 일의 값. 허용되지 않으면 점수가 없다.
    private (Evaluation Evaluation, Score? Score, long Total) Appraise(Opportunity option, NpcInput input, long at, string? partner)
    {
        var evaluation = option.Evaluate(input) ?? throw new InvalidOperationException("Missing evaluation.");
        if (evaluation.Status != Eligibility.Allowed) return (evaluation, null, 0);
        var (score, total) = Rate(option, evaluation, null, partner);
        int need = NeedAt(option, at);
        return (evaluation, score with { Need = need }, total + need);
    }

    // 지금도 그때도 급하면 지금의 수준, 그때 비로소 급하면 기준값으로 센다. 미룰수록 점수가 오르지 않게 한다.
    private int NeedAt(Opportunity option, long at)
    {
        int want = 0;
        foreach (var need in Needs)
            if (Helps(option, need.Id) && need.AdvanceTo(at).Pressing)
                want = Math.Max(want, need.Pressing ? need.Level : need.Threshold);
        return want;
    }
}
