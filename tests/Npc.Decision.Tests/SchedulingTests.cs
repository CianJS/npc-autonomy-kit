using System.Text.Json;
using Npc.Autonomy;
using Npc.Decision;
using Npc.Execution;
using Npc.Memory;
using Xunit;

namespace Tests;

public sealed class SchedulingTests
{
    private static Opportunity Job(string id, int score, long ticks = 2, string? target = null, string? serves = null, Evaluation? answer = null,
        long? deadline = null, bool consent = false) => new(id, target, new(id, 0, Until: deadline), _ => answer ?? Evaluation.Allow(score, "open"),
            new ActionPolicy(ticks, NeedsConsent: consent) { Serves = serves == null ? null : new Relief(serves, 80) });

    // 온천은 피로를 풀고 장터는 배고픔을 던다. 규칙 점수는 장터가 조금 높다.
    private static readonly Opportunity Spa = Job("spa", 20, serves: "tired"), Market = Job("market", 25, serves: "hungry");
    private static readonly Opportunity[] Known = [Spa, Market, Job("sweep", 30, 9, "yard")];

    private static NpcAgent Nuri(int tired = 0, int hungry = 0, WorkBoard? board = null, int spaTaste = 0) =>
        new("nuri", [new Need("tired", Level: tired), new Need("hungry", Level: hungry)], board: board,
            preferences: new Dictionary<string, int> { ["spa"] = spaTaste });

    private static object Work(NpcAgent npc) => (npc.Execution, npc.CurrentToken, npc.SuspendedToken, npc.LastDeed, npc.CurrentGoal);
    private static string Json(SharedAgenda agenda) => JsonSerializer.Serialize(agenda.Capture());

    [Theory]
    [InlineData(80, 0, 0, "spa")]
    [InlineData(0, 80, 0, "market")]
    [InlineData(0, 0, 0, "market")]
    [InlineData(0, 0, 10, "spa")]
    [InlineData(80, 90, 0, "market")]
    public void TheSameOffersBecomeDifferentPlans(int tired, int hungry, int spaTaste, string chosen)
    {
        var agenda = new SharedAgenda();
        using var nuri = Nuri(tired, hungry, spaTaste: spaTaste);
        PlanSlot[] slots = [new(Spa, 12, 16), new(Market, 6, 10), new(Spa, 6, 10), new(Market, 12, 16)];
        var (work, plans) = (Work(nuri), Json(agenda));
        var choice = nuri.ChoosePlan(agenda, slots);
        Assert.Equal((chosen, 6L), (choice.Selected!.Slot.Activity.Id, choice.Selected.Slot.StartsAt));
        Assert.Equal(choice.Selected, nuri.ChoosePlan(agenda, slots.Reverse().ToArray()).Selected);
        Assert.Equal((work, plans), (Work(nuri), Json(agenda)));   // 고르기만 하고 예약하지 않는다.

        // 그 시간에 다른 일이 잡혀 있으면 같은 활동을 다음 시간에 한다.
        Assert.True(agenda.TryPlan(1, "clinic", "nuri", 9, 11));
        choice = nuri.ChoosePlan(agenda, slots);
        Assert.Equal((chosen, 12L), (choice.Selected!.Slot.Activity.Id, choice.Selected.Slot.StartsAt));
        Assert.Equal(2, choice.Options.Count(o => o is { Reason: "occupied", Score: null }));
    }

    [Theory]
    [InlineData(5, 12)]    // 12에 처음 급해진다. 더 미뤄도 점수는 같으므로 가장 이른 때를 고른다.
    [InlineData(10, 6)]
    [InlineData(1, null)]  // 그날은 배고파지지 않는다.
    public void AFutureNeedDecidesTheHour(int rise, int? expected)
    {
        using var npc = new NpcAgent("npc", [new Need("food", Rise: rise)]);
        var meal = Job("meal", 0, serves: "food");
        var choice = npc.ChoosePlan(new SharedAgenda(), [new(meal, 3, 6), new(meal, 18, 21), new(meal, 12, 15), new(meal, 6, 9)]);
        Assert.Equal(expected, choice.Selected?.Slot.StartsAt);
        Assert.Equal("no_motive", choice.Options[0].Reason);
    }

    [Fact]
    public void EveryRejectedHourSaysWhy()
    {
        var agenda = new SharedAgenda(3);
        using var npc = new NpcAgent("npc", 3);
        Assert.True(agenda.TryPlan(1, "nap", "npc", 20, 24));
        Assert.True(npc.TryStart(npc.Decide([Job("fetch", 10, 5)], request: "fetch", requester: "chief"), _ => true));
        var window = Job("bath", 10) with { Goal = new Goal("bath", 0, 10, 14) };
        var choice = npc.ChoosePlan(agenda, [new(Job("a", 10), 2, 9), new(window, 11, 15), new(window, 9, 13), new(Job("b", 10, 4), 10, 14),
            new(Job("nap", 90), 30, 34), new(Job("c", 10), 7, 10), new(Job("d", -5), 10, 14), new(Job("e", 9, answer: Evaluation.Block("closed")), 10, 14),
            new(Job("f", 9, answer: Evaluation.Refuse("afraid")), 10, 14), new(Job("g", 10), 8, 11), new(Job("h", 10), 22, 30)]);
        Assert.Equal(["past", "goal_window", "goal_window", "too_short", "planned", "committed", "no_motive", "closed", "afraid", "open", "occupied"],
            choice.Options.Select(o => o.Reason));
        Assert.Equal("g", choice.Selected!.Slot.Activity.Id);
        Assert.Throws<ArgumentException>(() => npc.ChoosePlan(agenda, [new(Job("x", 1), 9, 9)]));
        Assert.Throws<ArgumentException>(() => npc.ChoosePlan(agenda, [new(Job("x", 1) with { Incident = new(1, 5) }, 9, 12)]));
        Assert.Throws<ArgumentException>(() => npc.ChoosePlan(new SharedAgenda(), []));   // 시각이 다르다.
    }

    // 온천 일정은 피로 80과 규칙 20으로 100점이다. 부탁은 규칙 점수에 급한 정도와 신뢰를 더한다.
    [Theory]
    [InlineData(80, 40, 0, 0, RequestAnswer.Defer, "own_plan")]
    [InlineData(80, 40, 70, 0, RequestAnswer.Accept, "outweighs")]
    [InlineData(80, 40, 69, 0, RequestAnswer.Defer, "own_plan")]
    [InlineData(80, 40, 40, 30, RequestAnswer.Accept, "outweighs")]
    [InlineData(80, 40, 70, -1, RequestAnswer.Defer, "own_plan")]
    [InlineData(0, 40, 0, 0, RequestAnswer.Accept, "outweighs")]     // 피곤하지 않으면 온천은 20점이다.
    [InlineData(0, 40, 0, -45, RequestAnswer.Decline, "unwilling")]
    [InlineData(0, -60, 50, 0, RequestAnswer.Decline, "unwilling")]  // 위험한 일이다.
    [InlineData(0, -60, 100, 0, RequestAnswer.Accept, "outweighs")]
    public void NeedRiskUrgencyAndTrustDecideTogether(int tired, int rule, int urgency, int trust, RequestAnswer answer, string reason)
    {
        var agenda = new SharedAgenda(1);
        var nuri = Nuri(tired);
        nuri.Observe(new(1, 1, "player", "past", 10), trust);
        Assert.True(agenda.TryPlan(1, "spa", "nuri", 6, 12));
        var request = new AgendaRequest(Job("storage", rule, 8), "player", urgency);
        var (work, plans) = (Work(nuri), Json(agenda));
        var decision = nuri.WeighRequest(agenda, request, Known);
        Assert.Equal((answer, reason, answer == RequestAnswer.Defer ? 12L : null), (decision.Answer, decision.Reason, decision.RetryAt));
        Assert.Equal((rule, urgency, trust, (long)rule + urgency + trust), (decision.Score!.Rule, decision.Score.Urgency, decision.Score.Bond, decision.Total));
        Assert.Equal(("spa", 1L, 20L + tired, tired), (decision.Held[0].ActionId, decision.Held[0].ActivityId, decision.Held[0].Total, decision.Held[0].Score!.Need));

        // 되풀이해 묻는 것은 이유가 되지 않는다. 저장하고 불러와도 같은 근거로 같은 답을 한다.
        for (int i = 0; i < 5; i++)
        {
            Assert.Equal(answer == RequestAnswer.Accept, nuri.TryAnswer(agenda, request, Known, _ => false, out var again) || again.Reason == "invalid");
            if (answer != RequestAnswer.Accept) Assert.Equal((work, answer, reason), (Work(nuri), again.Answer, again.Reason));
        }
        Assert.Equal(plans, Json(agenda));
        var saved = JsonSerializer.Deserialize<AgentSnapshot>(JsonSerializer.Serialize(nuri.Capture("inn")))!;
        nuri.Dispose();
        using var loaded = NpcAgent.Restore("inn", "nuri", saved);
        agenda = SharedAgenda.Restore(JsonSerializer.Deserialize<SharedAgendaSnapshot>(plans)!);
        var after = loaded.WeighRequest(agenda, request, Known);
        Assert.Equal(decision with { Held = after.Held }, after);
        Assert.Equal(decision.Held, after.Held);
        Assert.Equal(answer == RequestAnswer.Accept, loaded.TryAnswer(agenda, request, Known, _ => true, out _));
        Assert.Equal((answer == RequestAnswer.Accept ? "storage" : null, answer != RequestAnswer.Accept),
            (loaded.Execution.Current?.ActionId, agenda.Find(1) != null));
    }

    [Fact]
    public void ADeferredRequestIsAcceptedOnceTheNeedIsMet()
    {
        var agenda = new SharedAgenda();
        using var nuri = Nuri(tired: 80);
        Assert.True(agenda.TryPlan(1, "spa", "nuri", 0, 5));
        var request = new AgendaRequest(Job("storage", 40, 3), "player");
        Assert.True(nuri.TryStart(nuri.Decide([Spa]), _ => true));
        Assert.False(nuri.TryAnswer(agenda, request, Known, _ => true, out var decision));
        Assert.Equal((RequestAnswer.Defer, 5L, 2), (decision.Answer, decision.RetryAt, decision.Held.Count));   // 하던 온천과 그 일정이다.
        nuri.AdvanceTo(2);
        agenda.AdvanceTo(2);
        Assert.True(nuri.TryComplete(nuri.CurrentToken, _ => true) && agenda.TryComplete(1, _ => true));
        Assert.True(nuri.TryAnswer(agenda, request, Known, _ => true, out decision));
        Assert.Equal((RequestAnswer.Accept, "free"), (decision.Answer, decision.Reason));
    }

    [Theory]
    [InlineData(null, RequestAnswer.Defer)]
    [InlineData(16L, RequestAnswer.Decline)]   // 미루면 16에 끝나는데 기한에 맞춰 완료할 수 없다.
    [InlineData(17L, RequestAnswer.Defer)]
    [InlineData(4L, RequestAnswer.Unavailable)]
    public void ADeadlineTurnsLaterIntoNo(long? deadline, RequestAnswer answer)
    {
        var agenda = new SharedAgenda();
        using var nuri = Nuri(tired: 80);
        Assert.True(agenda.TryPlan(1, "spa", "nuri", 2, 6) && agenda.TryPlan(2, "market", "nuri", 8, 12));
        var decision = nuri.WeighRequest(agenda, new(Job("storage", 40, 4, deadline: deadline), "player"), Known);
        Assert.Equal((answer, answer == RequestAnswer.Unavailable ? "too_late" : "own_plan", answer == RequestAnswer.Defer ? 12L : null),
            (decision.Answer, decision.Reason, decision.RetryAt));   // 6에서 8 사이는 네 틱에 모자란다.
    }

    private static AgendaRequest Alarm(int score, long ticks, long within, int urgency) =>
        new(Job("rescue", score, ticks) with { Incident = new(1, within) }, "player", urgency);

    // 본 사건에 나서는 부탁은 사건이 유효하고 기억에 남아 있는 동안에만 마칠 수 있다.
    [Theory]
    [InlineData(2, null, 2, false)]
    [InlineData(9, 2L, 2, false)]
    [InlineData(3, null, 2, true)]
    [InlineData(9, 3L, 2, true)]
    [InlineData(1, null, 0, true)]   // 바로 끝나는 일은 그 자리에서 마칠 수 있다.
    public void AnEmergencyThatCannotFinishDisplacesNothing(long within, long? lifetime, long ticks, bool possible)
    {
        var agenda = new SharedAgenda();
        using var nuri = Nuri();
        nuri.Observe(new(1, 0, "guard", "alarm", 10, Lifetime: lifetime, Perception: PerceptionType.Witness));
        Assert.True(nuri.TryStart(nuri.Decide([Known[2]]), _ => true) && agenda.TryPlan(1, "spa", "nuri", 0, 9));
        var (work, plans) = (Work(nuri), Json(agenda));
        Assert.Equal(possible, nuri.TryAnswer(agenda, Alarm(100, ticks, within, 100), Known, _ => true, out var decision, new(EmergencyAt: 90)));
        Assert.Equal(possible ? (RequestAnswer.Accept, "emergency") : (RequestAnswer.Unavailable, "too_late"), (decision.Answer, decision.Reason));
        if (!possible)
        {
            Assert.Equal((work, plans), (Work(nuri), Json(agenda)));
            return;
        }
        nuri.AdvanceTo(ticks);
        Assert.True(nuri.TryComplete(nuri.CurrentToken, job => job.ActionId == "rescue"));
        Assert.Null(agenda.Find(1));
    }

    [Theory]
    [InlineData(6, null, false)]
    [InlineData(9, 6L, false)]
    [InlineData(7, null, true)]
    [InlineData(9, 7L, true)]
    public void ARetryIsOfferedOnlyWhileTheEventLasts(long within, long? lifetime, bool possible)
    {
        var agenda = new SharedAgenda();
        using var nuri = Nuri(tired: 80);
        nuri.Observe(new(1, 0, "guard", "alarm", 10, Lifetime: lifetime, Perception: PerceptionType.Witness));
        Assert.True(agenda.TryPlan(1, "spa", "nuri", 0, 4));
        var request = Alarm(40, 2, within, 0);
        var decision = nuri.WeighRequest(agenda, request, Known);
        Assert.Equal((possible ? RequestAnswer.Defer : RequestAnswer.Decline, "own_plan", possible ? 4L : null), (decision.Answer, decision.Reason, decision.RetryAt));
        if (!possible) return;
        nuri.AdvanceTo(4);
        agenda.AdvanceTo(4);
        Assert.True(nuri.TryAnswer(agenda, request, Known, _ => true, out _));
        nuri.AdvanceTo(6);
        Assert.True(nuri.TryComplete(nuri.CurrentToken, _ => true));
    }

    [Theory]
    [InlineData("unknown plan", long.MaxValue, 3, null, "committed")]
    [InlineData("own plan", long.MaxValue, 3, null, "own_plan")]
    [InlineData("own plan", long.MaxValue - 3, 4, null, "own_plan")]
    [InlineData("own plan", long.MaxValue - 3, 3, long.MaxValue - 3, "own_plan")]
    [InlineData("order", 0, 3, null, "committed")]
    [InlineData("two jobs", 0, 3, null, "committed")]
    public void AnEndlessObligationLeavesNoLaterHour(string what, long until, long ticks, long? retryAt, string reason)
    {
        var agenda = new SharedAgenda(1);
        using var nuri = Nuri(tired: 80);
        nuri.AdvanceTo(1);
        var endless = Job("sweep", 30, long.MaxValue, "yard");
        if (what.EndsWith("plan")) Assert.True(agenda.TryPlan(1, what == "own plan" ? "spa" : "secret", "nuri", 1, until));
        else
        {
            if (what == "two jobs")
                Assert.True(nuri.TryStart(nuri.Decide([Job("mop", 9, long.MaxValue)], request: "mop", requester: "chief"), _ => true) && nuri.TryPause(nuri.CurrentToken));
            Assert.True(nuri.TryStart(nuri.Decide([endless], request: "sweep", requester: "chief"), _ => true));
            Assert.Equal("committed", nuri.ChoosePlan(agenda, [new(Spa, 5, long.MaxValue)]).Options[0].Reason);
        }
        var (work, plans) = (Work(nuri), Json(agenda));
        Assert.False(nuri.TryAnswer(agenda, new(Job("storage", 40, ticks), "player"), Known, _ => true, out var decision));
        Assert.Equal((retryAt == null ? RequestAnswer.Decline : RequestAnswer.Defer, reason, retryAt), (decision.Answer, decision.Reason, decision.RetryAt));
        Assert.Equal((work, plans), (Work(nuri), Json(agenda)));
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(3, false)]
    [InlineData(long.MaxValue, false)]
    public void TheLastHoursAcceptOnlyWhatFits(long ticks, bool fits)
    {
        const long now = long.MaxValue - 2;
        using var npc = new NpcAgent("npc", now);
        var work = Work(npc);
        Assert.Equal(fits, npc.TryAnswer(new SharedAgenda(now), new(Job("storage", 40, ticks), "player"), Known, _ => true, out var decision));
        Assert.Equal(fits ? (RequestAnswer.Accept, "free") : (RequestAnswer.Unavailable, "too_late"), (decision.Answer, decision.Reason));
        if (!fits) Assert.Equal(work, Work(npc));
    }

    [Fact]
    public void AnUnpairedAimOrStepIsRejectedBeforeWeighing()
    {
        var agenda = new SharedAgenda();
        using var npc = Nuri();
        var aim = new Aim([new FactRange("clean")]);
        var aimed = Job("tidy", 10) with { Goal = new Goal("tidy", 0) { Aim = aim } };
        var step = new PlanStep([], [new FactChange("clean", 1)]);
        Assert.Throws<ArgumentException>(() => npc.ChoosePlan(agenda, [new(aimed, 1, 9)]));
        Assert.Throws<ArgumentException>(() => npc.WeighRequest(agenda, new(aimed, "player"), Known));
        Assert.Throws<ArgumentException>(() => npc.WeighRequest(agenda, new(Job("tidy", 10) with { Step = step }, "player"), Known));
        Assert.Equal(RequestAnswer.Accept, npc.WeighRequest(agenda, new(aimed with { Step = step }, "player"), Known).Answer);
    }

    [Theory]
    [InlineData("order")]
    [InlineData("unknown job")]
    [InlineData("unknown plan")]
    public void CommittedWorkYieldsOnlyToAnAllowedEmergency(string what)
    {
        var agenda = new SharedAgenda();
        using var nuri = Nuri();
        if (what == "order") Assert.True(nuri.TryStart(nuri.Decide([Known[2]], request: "sweep", requester: "chief"), _ => true));
        else if (what == "unknown job") Assert.True(nuri.TryStart(nuri.Decide([Job("guard", 1, 9)]), _ => true));
        else Assert.True(agenda.TryPlan(1, "secret", "nuri", 1, 9));
        var urgent = new AgendaRequest(Job("rescue", 100, 2), "stranger", 95);
        foreach (var tuning in new[] { null, new RequestTuning(EmergencyAt: 96) })
        {
            var kept = nuri.WeighRequest(agenda, urgent, Known, tuning);
            Assert.Equal((RequestAnswer.Defer, "committed", 9L, (long?)null), (kept.Answer, kept.Reason, kept.RetryAt, kept.Held.Single().Total));
        }
        Assert.True(nuri.TryAnswer(agenda, urgent, Known, _ => true, out var decision, new(EmergencyAt: 95)));
        Assert.Equal((RequestAnswer.Accept, "emergency", "rescue"), (decision.Answer, decision.Reason, nuri.Execution.Current!.ActionId));
        Assert.Null(agenda.Find(1));
    }

    [Theory]
    [InlineData("refused", RequestAnswer.Decline, "sacred")]
    [InlineData("conflict", RequestAnswer.Decline, "conflict")]
    [InlineData("locked", RequestAnswer.Unavailable, "locked")]
    [InlineData("reserved", RequestAnswer.Unavailable, "reserved")]
    [InlineData("awaiting", RequestAnswer.Unavailable, "busy")]
    [InlineData("same", RequestAnswer.Unavailable, "busy")]
    [InlineData("consent", RequestAnswer.Unavailable, "consent_first")]
    [InlineData("invalid", RequestAnswer.Unavailable, "invalid")]
    [InlineData("taken late", RequestAnswer.Unavailable, "invalid")]
    [InlineData("throws", null, null)]
    public void NoEmergencySkipsADenialAndNothingIsLost(string why, RequestAnswer? answer, string? reason)
    {
        var board = new WorkBoard();
        var agenda = new SharedAgenda(1);
        using var nuri = Nuri(tired: 80, board: board);
        nuri.AdvanceTo(1);
        Assert.True(agenda.TryPlan(1, "spa", "nuri", 2, 9) && agenda.TryInviteGuest(1, "nuri", "dami") && agenda.TryRespond(1, "dami", true));
        Assert.True(nuri.TryStart(nuri.Decide([Job("mop", 9, 9, "hall")]), _ => true) && nuri.TryPause(nuri.CurrentToken));
        var current = why == "awaiting" ? Job("deal", 9, 9, "yard", consent: true) : Job("sweep", 9, 9, "yard");
        Assert.True(nuri.TryStart(nuri.Decide([current]), _ => true));
        if (why == "reserved") Assert.NotNull(board.TryReserve("gate", "guard"));
        if (why == "conflict")
        {
            using var player = new NpcAgent("player");
            player.AdvanceTo(1);
            Assert.True(player.TryStart(player.Decide([Job("fetch", 10)], request: "fetch", requester: "nuri"), _ => true) && player.TryFail(player.CurrentToken, "forgot"));
            Assert.Equal(DeedEffect.Broken, nuri.ObserveDeed(1, player.LastDeed!, 50));
        }
        var order = why switch
        {
            "refused" => Job("rescue", 90, 2, "gate", answer: Evaluation.Refuse("sacred")),
            "locked" => Job("rescue", 90, 2, "gate", answer: Evaluation.Block("locked")),
            "conflict" => Job("rescue", -50, 2, "gate"),
            "consent" => Job("rescue", 90, 2, "gate", consent: true),
            "same" => current,
            _ => Job("rescue", 90, 2, "gate")
        };
        // 완료 직전에 다른 사람이 문을 맡는 경우는 valid가 거부하는 것과 같은 결과여야 한다.
        bool Valid(Activity _) => why switch { "invalid" => false, "throws" => throw new InvalidOperationException(), _ => true };
        if (why == "taken late")
        {
            int calls = 0;
            order = order with { Evaluate = _ => { if (++calls == 2) board.TryReserve("gate", "guard"); return Evaluation.Allow(90, "open"); } };
        }
        var (tokens, jobs, last, plans) = ((nuri.CurrentToken, nuri.SuspendedToken), (nuri.Execution.Current, nuri.Execution.Suspended), nuri.LastDeed, Json(agenda));
        var request = new AgendaRequest(order, "player", 99);
        if (answer == null) Assert.Throws<InvalidOperationException>(() => nuri.TryAnswer(agenda, request, Known, Valid, out _, new(EmergencyAt: 90)));
        else
        {
            Assert.False(nuri.TryAnswer(agenda, request, Known, Valid, out var decision, new(EmergencyAt: 90)));
            Assert.Equal((answer, reason), (decision.Answer, decision.Reason));
        }
        Assert.Equal((tokens, jobs, last, plans), ((nuri.CurrentToken, nuri.SuspendedToken), (nuri.Execution.Current, nuri.Execution.Suspended), nuri.LastDeed, Json(agenda)));
        Assert.Equal(("nuri", why is "reserved" or "taken late" ? "guard" : null), (board.OwnerOf("yard"), board.OwnerOf("gate")));
    }

    [Fact]
    public void AcceptingLeavesOnlyTheOverlappingPromises()
    {
        var agenda = new SharedAgenda();
        using var nuri = Nuri();
        Assert.True(agenda.TryInvite(1, "market", "doyun", 0, 4, "nuri", "dami") && agenda.TryRespond(1, "nuri", true) && agenda.TryRespond(1, "dami", true));
        Assert.True(agenda.TryPlan(2, "spa", "nuri", 4, 8) && agenda.TryPlan(3, "spa", "nuri", 8, 12) && agenda.TryPlan(4, "spa", "dami", 4, 8));
        // 도윤이 기다리는 장터는 25 + 약속 20이다. 혼자 가는 온천은 20이다.
        var request = new AgendaRequest(Job("storage", 54, 8), "player");
        var kept = nuri.WeighRequest(agenda, request, Known);
        Assert.Equal((RequestAnswer.Defer, 12L), (kept.Answer, kept.RetryAt));
        Assert.Equal([(1L, 45L, 20), (2L, 20L, 0)], kept.Held.Select(h => (h.ActivityId!.Value, h.Total!.Value, h.Promise)));
        Assert.True(nuri.TryAnswer(agenda, request, Known, _ => true, out _, new(Promise: 0)));
        Assert.Equal([1L, 3L, 4L], agenda.Capture().Activities.Select(a => a.Id));
        Assert.False(agenda.Find(1)!.Includes("nuri"));
        Assert.True(agenda.Find(1)!.Includes("dami"));
    }

    [Fact]
    public void AnHourSetAsideForTheRequestIsNotAnObstacle()
    {
        var agenda = new SharedAgenda();
        using var nuri = Nuri(tired: 80);
        Assert.True(agenda.TryPlan(1, "spa", "nuri", 0, 4));
        var request = new AgendaRequest(Job("storage", 40, 3), "player");
        long later = nuri.WeighRequest(agenda, request, Known).RetryAt!.Value;
        Assert.True(agenda.TryPlan(2, "storage", "nuri", later, later + 4));
        nuri.AdvanceTo(later);
        agenda.AdvanceTo(later);
        Assert.True(nuri.TryAnswer(agenda, request, Known, _ => true, out var decision));
        Assert.Equal((0, "free", true), (decision.Held.Count, decision.Reason, agenda.Find(2) != null));
    }

    [Fact]
    public void BadInputIsRejectedBeforeAnythingChanges()
    {
        var agenda = new SharedAgenda();
        using var nuri = Nuri();
        var fine = new AgendaRequest(Job("storage", 40), "player");
        var work = Work(nuri);
        Assert.Throws<ArgumentOutOfRangeException>(() => nuri.WeighRequest(agenda, fine with { Urgency = 101 }, Known));
        Assert.Throws<ArgumentException>(() => nuri.WeighRequest(agenda, fine with { Requester = " " }, Known));
        Assert.Throws<ArgumentOutOfRangeException>(() => nuri.WeighRequest(agenda, fine, Known, new(Margin: -1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => nuri.WeighRequest(agenda, fine, Known, new(EmergencyAt: 0)));
        Assert.Throws<ArgumentException>(() => nuri.WeighRequest(new SharedAgenda(4), fine, Known));
        Assert.Throws<ArgumentNullException>(() => nuri.TryAnswer(agenda, fine, Known, null!, out _));
        Assert.Equal(work, Work(nuri));
    }
}
