using Npc.Autonomy;
using Npc.Decision;
using Npc.Execution;
using Xunit;

namespace Tests;

public sealed class AgentTests
{
    private static readonly Goal Routine = new("routine", 0);

    private static Opportunity Job(string id = "job", string? target = "bench", int score = 1,
        ActionPolicy? policy = null) => new(id, target, Routine, _ => Evaluation.Allow(score, "valid"), policy);

    [Fact]
    public void StartRechecksSharedTargetAndLoserCanPickAlternative()
    {
        var board = new WorkBoard();
        using var a = new NpcAgent("a", board: board);
        using var b = new NpcAgent("b", board: board);
        var options = new[] { Job(score: 20), Job("other", "second") };
        var planA = a.Decide(options);
        var planB = b.Decide(options);
        Assert.True(a.TryStart(planA, _ => true));
        Assert.False(b.TryStart(planB, _ => true));
        Assert.False(b.TryStart(planB, _ => true));
        var alternative = b.Decide(options, request: "job");
        Assert.Equal("reserved", alternative.Decision.Reason);
        Assert.True(b.TryStart(alternative, _ => true));
        Assert.Equal("a", board.OwnerOf("bench"));
        Assert.Equal("b", board.OwnerOf("second"));
        Assert.True(a.TryComplete(a.CurrentToken, _ => true));
        Assert.Null(board.OwnerOf("bench"));
        Assert.False(b.TryComplete(b.CurrentToken, _ => false));
        Assert.Null(board.OwnerOf("second"));
    }

    [Fact]
    public void ReservationSurvivesNeitherFailedStartNorObsoletePlayerRelease()
    {
        var board = new WorkBoard();
        var player = board.TryReserve("bench", "player")!;
        using var a = new NpcAgent("a", board: board);
        Assert.Null(a.Decide([Job()]).Selected);
        player.Dispose();
        Assert.False(a.TryStart(a.Decide([Job()]), _ => false));
        Assert.Throws<FormatException>(() => a.TryStart(a.Decide([Job()]), _ => throw new FormatException()));
        Assert.Null(board.OwnerOf("bench"));
        Assert.True(a.TryStart(a.Decide([Job()]), _ => true));
        player.Dispose();
        Assert.Equal("a", board.OwnerOf("bench"));
        a.Dispose();
        Assert.Null(board.OwnerOf("bench"));
        Assert.Throws<ObjectDisposedException>(() => a.Decide([Job()]));
    }

    [Fact]
    public void PauseAndRetryYieldThenReacquireWithoutStealing()
    {
        var board = new WorkBoard();
        using var a = new NpcAgent("a", board: board);
        var task = Job(policy: new(MaxRetries: 1));
        Assert.True(a.TryStart(a.Decide([task]), _ => true));
        Assert.True(a.TryPause(a.CurrentToken));
        var paused = a.SuspendedToken;
        Assert.Null(board.OwnerOf("bench"));
        using (board.TryReserve("bench", "player"))
            Assert.False(a.TryResume(paused, _ => true));
        Assert.True(a.TryResume(paused, _ => true));
        Assert.True(a.TryFail(a.CurrentToken, "blocked"));
        Assert.Null(board.OwnerOf("bench"));
        var retry = a.CurrentToken;
        a.AdvanceTo(1);
        using (board.TryReserve("bench", "player"))
            Assert.False(a.TryRetry(retry, _ => true));
        Assert.True(a.TryRetry(retry, _ => true));
        Assert.Equal("a", board.OwnerOf("bench"));
        Assert.True(a.TryFail(a.CurrentToken, "blocked"));
        Assert.Null(board.OwnerOf("bench"));
    }

    [Fact]
    public void ScriptStopDiscardsBothSlotsAndInvalidatesOldCallbacks()
    {
        var board = new WorkBoard();
        using var a = new NpcAgent("a", board: board);
        Assert.True(a.TryStart(a.Decide([Job()]), _ => true));
        Assert.True(a.TryPause(a.CurrentToken));
        var old = a.SuspendedToken;
        Assert.True(a.TryStart(a.Decide([Job("talk", "visitor", policy: new(NeedsConsent: true))]), _ => true));
        var consent = a.CurrentToken;
        a.Stop("cutscene");
        Assert.Null(board.OwnerOf("visitor"));
        Assert.Null(a.Execution.Suspended);
        Assert.Null(a.Execution.Current);
        Assert.False(a.TryApprove(consent, _ => true));
        Assert.False(a.TryResume(old, _ => true));
    }

    [Fact]
    public void GoalWindowsRespectWorldClockAndTrace()
    {
        var npc = new NpcAgent("a");
        int calls = 0;
        var rush = new Opportunity("rush", "door", new("priority", 10, 3, 6),
            s => { calls++; return Evaluation.Allow(s.Facts["queue"], "waiting"); });
        var list = new[] { Job(score: 15), rush };
        var facts = new Dictionary<string, int> { ["queue"] = 6 };
        var early = npc.Decide(list, facts, "rush");
        Assert.Equal(CommandResult.Unavailable, early.Decision.Command);
        Assert.Equal("goal_pending", early.Decision.Reason);
        Assert.Equal("job", early.Selected!.Id);
        Assert.Equal(0, calls);
        npc.AdvanceTo(3);
        var ready = npc.Decide(list, facts);
        Assert.Equal(rush, ready.Selected);
        Assert.Equal(new Score("priority", 6, 10), ready.Scores["rush"]);
        Assert.Equal(16, ready.Decision.Trace.Single(t => t.Id == "rush").Evaluation.Score);
        npc.AdvanceTo(6);
        Assert.False(npc.TryStart(ready, _ => true));
        Assert.Equal("goal_expired", npc.Decide(list, facts, "rush").Decision.Reason);
        Assert.Equal(1, calls);
    }

    [Fact]
    public void PlayerFinishingPausedJobAndReusingAnIdCannotDuplicateEffects()
    {
        var board = new WorkBoard();
        using var first = new NpcAgent("a", board: board);
        Assert.True(first.TryStart(first.Decide([Job()]), _ => true));
        var old = first.CurrentToken;
        Assert.True(first.TryPause(old));
        var paused = first.SuspendedToken;
        using (board.TryReserve("bench", "player"))
            Assert.False(first.TryResume(paused, _ => true));
        Assert.False(first.TryResume(paused, _ => false));
        Assert.Null(first.Execution.Suspended);
        Assert.Null(board.OwnerOf("bench"));
        first.Dispose();
        using var next = new NpcAgent("a", board: board);
        Assert.True(next.TryStart(next.Decide([Job()]), _ => true));
        Assert.False(next.TryComplete(old, _ => true));
        Assert.False(first.TryCancel(paused));
        Assert.Equal("a", board.OwnerOf("bench"));
        Assert.True(next.TryComplete(next.CurrentToken, _ => true));
        Assert.Null(board.OwnerOf("bench"));
    }

    [Theory]
    [InlineData("running")]
    [InlineData("consent")]
    [InlineData("retry")]
    [InlineData("paused")]
    public void DeadlineCancelsAcrossSaveAndClockJumpWithoutHoldingTargets(string phase)
    {
        var board = new WorkBoard();
        using var npc = new NpcAgent("a", board: board);
        var task = Job(policy: new(Cooldown: 4, MaxRetries: 1, NeedsConsent: phase == "consent"))
            with { Goal = new Goal("rush", 0, Until: 5) };
        Assert.True(npc.TryStart(npc.Decide([task]), _ => true));
        if (phase == "paused") Assert.True(npc.TryPause(npc.CurrentToken));
        if (phase == "retry") Assert.True(npc.TryFail(npc.CurrentToken, "blocked"));
        var json = System.Text.Json.JsonSerializer.Serialize(npc.Capture("test"));
        npc.Dispose();
        using var restored = NpcAgent.Restore("test", "a",
            System.Text.Json.JsonSerializer.Deserialize<AgentSnapshot>(json)!, board);
        var current = restored.CurrentToken;
        var paused = restored.SuspendedToken;
        restored.AdvanceTo(7);
        Assert.Null(restored.Execution.Current);
        Assert.Null(restored.Execution.Suspended);
        Assert.Null(board.OwnerOf("bench"));
        Assert.Equal(new Outcome(1, "job", EndStatus.Cancelled, "goal_expired", 5), restored.Execution.Last);
        Assert.Equal(2, Assert.Single(restored.Execution.Cooldowns).Remaining);
        Assert.False(restored.TryApprove(current, _ => true));
        Assert.False(restored.TryRetry(current, _ => true));
        Assert.False(restored.TryComplete(current, _ => true));
        Assert.False(restored.TryResume(paused, _ => true));
        restored.AdvanceTo(9);
        Assert.Empty(restored.Execution.Cooldowns);
    }

    [Fact]
    public void JumpingPastBothDeadlinesMatchesSteppingAndDoesNotRevokeAnotherOwner()
    {
        static ExecutionState Run(bool step)
        {
            var board = new WorkBoard();
            using var npc = new NpcAgent("a", board: board);
            var first = Job() with { Goal = new Goal("first", 0, Until: 2) };
            var next = Job("serve", "tray", policy: new(Cooldown: 5)) with { Goal = new Goal("second", 0, Until: 4) };
            Assert.True(npc.TryStart(npc.Decide([first]), _ => true));
            Assert.True(npc.TryPause(npc.CurrentToken));
            using var player = board.TryReserve("bench", "player");
            Assert.True(npc.TryStart(npc.Decide([next]), _ => true));
            if (step) for (int i = 1; i <= 6; i++) npc.AdvanceTo(i);
            else npc.AdvanceTo(6);
            Assert.Equal("player", board.OwnerOf("bench"));
            Assert.Null(board.OwnerOf("tray"));
            Assert.Null(npc.Execution.Current);
            Assert.Null(npc.Execution.Suspended);
            return npc.Execution;
        }
        var stepped = Run(true);
        var jump = Run(false);
        Assert.Equal(stepped.Last, jump.Last);
        Assert.Equal("serve", jump.Last!.ActionId);
        Assert.Equal(Assert.Single(stepped.Cooldowns), Assert.Single(jump.Cooldowns));
    }

    [Fact]
    public void NewObservationExpiresOnlyTheOlderSlotAtItsBoundary()
    {
        var board = new WorkBoard();
        using var npc = new NpcAgent("a", board: board);
        var task = Job() with { Goal = new Goal("rush", 0, Until: 5) };
        Assert.True(npc.TryStart(npc.Decide([task]), _ => true));
        Assert.True(npc.TryPause(npc.CurrentToken));
        Assert.True(npc.TryStart(npc.Decide([Job("other", "table")]), _ => true));
        var current = npc.CurrentToken;
        Assert.True(npc.Observe(new Npc.Memory.Experience(1, 5, "friend", "done", 20)));
        Assert.Null(npc.Execution.Suspended);
        Assert.Equal("a", board.OwnerOf("table"));
        Assert.True(npc.TryComplete(current, _ => true));
    }

    [Fact]
    public void ReversedTargetsKeepStableTieAndRequestedTarget()
    {
        var npc = new NpcAgent("a");
        var a = Job("pick:a", "a");
        var b = Job("pick:b", "b");
        var first = npc.Decide([b, a]);
        Assert.Equal(a, first.Selected);
        Assert.Equal(a, npc.Decide([a, b]).Selected);
        var requested = npc.Decide([a, b], request: "pick:b", requester: "leader");
        Assert.Equal(b, requested.Selected);
        Assert.False(npc.TryStart(first, _ => true));
        Assert.True(npc.TryStart(requested, x => x.Order.RequesterId == "leader" && x.TargetId == "b"));
        Assert.False(npc.TryStart(requested, _ => true));
    }

    [Fact]
    public void EmptyMissingStaleAndForeignPlansCannotRun()
    {
        var npc = new NpcAgent("a");
        var other = new NpcAgent("a");
        Assert.Null(npc.Decide([]).Selected);
        var plan = npc.Decide([Job()]);
        Assert.False(other.TryStart(plan, _ => true));
        Assert.False(npc.TryStart(plan, _ => false));
        Assert.False(npc.TryStart(plan, _ => true));
        plan = npc.Decide([Job()]);
        npc.Invalidate();
        Assert.False(npc.TryStart(plan, _ => true));
        Assert.Null(npc.Execution.Current);
    }

    // 게임은 손님 대기 수만 사실로 주고 두 일을 매번 후보로 준다.
    private static Opportunity[] Shift(Func<int> queue) =>
    [
        new("clean", "bowls", new Goal("tidy", 0), _ => Evaluation.Allow(40, "dirty"), new ActionPolicy(Duration: 4)),
        new("greet", "guest:1", new Goal("welcome", 0), _ => queue() > 0
            ? Evaluation.Allow(30 + queue(), "waiting") : Evaluation.Block("no guest"), new ActionPolicy(Duration: 1))
    ];

    [Fact]
    public void PursueKeepsWorkOnSmallChangesInterruptsForUrgencyAndResumesRemainingTime()
    {
        var board = new WorkBoard();
        using var rose = new NpcAgent("rose", board: board);
        int queue = 0;
        var duties = Shift(() => queue);
        Assert.Equal(PursuitStep.Started, rose.Pursue(duties, _ => true).Step);
        var cleaning = rose.CurrentToken;
        rose.AdvanceTo(2);
        queue = 15;
        var version = rose.Execution.Version;
        var calm = rose.Pursue(duties, _ => true);
        Assert.Equal(PursuitStep.Kept, calm.Step);
        Assert.Equal(version, rose.Execution.Version);
        Assert.Null(rose.Execution.Pending);
        Assert.False(rose.TryStart(calm.Plan!, _ => true));
        Assert.Equal(45, calm.Plan!.Decision.Trace.Single(t => t.Id == "greet").Evaluation.Score);
        Assert.Equal(cleaning, rose.CurrentToken);
        Assert.Equal("rose", board.OwnerOf("bowls"));

        queue = 40;
        Assert.Equal(PursuitStep.Interrupted, rose.Pursue(duties, _ => true).Step);
        Assert.Equal("greet", rose.Execution.Current!.ActionId);
        Assert.Equal(2, rose.Execution.Suspended!.Remaining);
        Assert.Null(board.OwnerOf("bowls"));
        Assert.Equal("rose", board.OwnerOf("guest:1"));
        Assert.False(rose.TryComplete(cleaning, _ => true));
        Assert.Empty(rose.Execution.Cooldowns);

        rose.AdvanceTo(3);
        Assert.True(rose.TryComplete(rose.CurrentToken, _ => true));
        queue = 0;
        Assert.Equal(PursuitStep.Resumed, rose.Pursue(duties, _ => true).Step);
        Assert.Equal(("clean", 2L), (rose.Execution.Current!.ActionId, rose.Execution.Current.Remaining));
        Assert.Equal("rose", board.OwnerOf("bowls"));
        rose.AdvanceTo(5);
        Assert.True(rose.TryComplete(rose.CurrentToken, _ => true));
        Assert.Equal(PursuitStep.Idle, rose.Pursue(duties, _ => true).Step);
    }

    [Fact]
    public void PursueLeavesRequestsConsentAndUnlistedWorkUntouched()
    {
        int queue = 90;
        var duties = Shift(() => queue);
        using var pending = new NpcAgent("p");
        var command = pending.Decide(duties, request: "clean", requester: "player");
        Assert.Equal(PursuitStep.Busy, pending.Pursue(duties, _ => true).Step);
        Assert.True(pending.TryStart(command, _ => true));
        Assert.Equal(("clean", CommandResult.Accepted),
            (pending.Execution.Current!.ActionId, pending.Execution.Current.Command));

        using var ordered = new NpcAgent("a");
        Assert.Throws<ArgumentOutOfRangeException>(() => ordered.Pursue(duties, _ => true, margin: 0));
        Assert.True(ordered.TryStart(ordered.Decide(duties, request: "clean", requester: "player"), _ => true));
        var token = ordered.CurrentToken;
        Assert.Equal(PursuitStep.Busy, ordered.Pursue(duties, _ => true).Step);
        Assert.Equal(token, ordered.CurrentToken);
        Assert.Equal(CommandResult.Accepted, ordered.Execution.Current!.Command);

        using var asking = new NpcAgent("b");
        Assert.Equal(PursuitStep.Started,
            asking.Pursue([duties[1] with { Policy = new ActionPolicy(NeedsConsent: true) }], _ => true).Step);
        var consent = asking.CurrentToken;
        Assert.Equal(PursuitStep.Busy, asking.Pursue(duties, _ => true).Step);
        Assert.True(asking.TryApprove(consent, _ => true));

        using var own = new NpcAgent("c");
        Assert.True(own.TryStart(own.Decide([duties[0]]), _ => true));
        var mine = own.CurrentToken;
        Assert.Equal(PursuitStep.Busy, own.Pursue([duties[1]], _ => true).Step);
        Assert.Equal(mine, own.CurrentToken);
    }

    [Fact]
    public void PursueChoosesAnotherJobWhenTargetIsTakenGoneOrRejected()
    {
        int queue = 40;
        var duties = Shift(() => queue);
        var board = new WorkBoard();
        using var taken = new NpcAgent("a", board: board);
        using (board.TryReserve("guest:1", "player"))
            Assert.Equal("clean", taken.Pursue(duties, _ => true).Plan!.Selected!.Id);
        Assert.Equal("clean", taken.Execution.Current!.ActionId);

        using var refused = new NpcAgent("b");
        Assert.Equal(PursuitStep.Started, refused.Pursue(duties, job => job.ActionId != "greet").Step);
        Assert.Equal("clean", refused.Execution.Current!.ActionId);

        using var left = new NpcAgent("c");
        Assert.Equal(PursuitStep.Started, left.Pursue(duties, _ => true).Step);
        Assert.Equal("greet", left.Execution.Current!.ActionId);
        queue = 0;
        Assert.Equal(PursuitStep.Started, left.Pursue(duties, _ => true).Step);
        Assert.Equal("clean", left.Execution.Current!.ActionId);
        Assert.Equal(("greet", EndStatus.Cancelled, "no guest"),
            (left.Execution.Last!.ActionId, left.Execution.Last.Status, left.Execution.Last.Reason));

        var shared = new WorkBoard();
        using var waiting = new NpcAgent("d", board: shared);
        Assert.Equal(PursuitStep.Started, waiting.Pursue(duties, _ => true).Step);
        queue = 40;
        Assert.Equal(PursuitStep.Interrupted, waiting.Pursue(duties, _ => true).Step);
        using var player = shared.TryReserve("bowls", "player");
        waiting.AdvanceTo(1);
        Assert.True(waiting.TryComplete(waiting.CurrentToken, _ => true));
        queue = 0;
        Assert.Equal(PursuitStep.Idle, waiting.Pursue(duties, _ => true).Step);
        Assert.Null(waiting.Execution.Suspended);
        Assert.Equal(("clean", "reserved"), (waiting.Execution.Last!.ActionId, waiting.Execution.Last.Reason));
        Assert.Equal("player", shared.OwnerOf("bowls"));
    }

    [Fact]
    public void PursueDropsUnlistedWorkThatValidRejectsInEitherSlot()
    {
        int queue = 0;
        var duties = Shift(() => queue);
        var board = new WorkBoard();
        using var moved = new NpcAgent("a", board: board);
        Assert.Equal(PursuitStep.Started, moved.Pursue(duties, _ => true).Step);
        queue = 40;
        Assert.Equal(PursuitStep.Started, moved.Pursue([duties[1]], job => job.TargetId != "bowls").Step);
        Assert.Equal("greet", moved.Execution.Current!.ActionId);
        Assert.Null(board.OwnerOf("bowls"));
        Assert.Equal(("clean", EndStatus.Cancelled, "invalid"),
            (moved.Execution.Last!.ActionId, moved.Execution.Last.Status, moved.Execution.Last.Reason));

        // 중단된 일이 사라져도 현재 일을 막지 않는다.
        queue = 0;
        using var paused = new NpcAgent("b");
        Assert.Equal(PursuitStep.Started, paused.Pursue(duties, _ => true).Step);
        queue = 40;
        Assert.Equal(PursuitStep.Interrupted, paused.Pursue(duties, _ => true).Step);
        var greeting = paused.CurrentToken;
        Assert.Equal(PursuitStep.Kept, paused.Pursue([duties[1]], job => job.ActionId != "clean").Step);
        Assert.Null(paused.Execution.Suspended);
        Assert.Equal(greeting, paused.CurrentToken);
        Assert.Equal(("clean", "invalid"), (paused.Execution.Last!.ActionId, paused.Execution.Last.Reason));
    }

    [Fact]
    public void PursueResumesTheSameWayAfterSaveAndRestore()
    {
        static Activity Run(bool save)
        {
            var board = new WorkBoard();
            int queue = 0;
            var duties = Shift(() => queue);
            var npc = new NpcAgent("rose", board: board);
            Assert.Equal(PursuitStep.Started, npc.Pursue(duties, _ => true).Step);
            npc.AdvanceTo(1);
            queue = 50;
            Assert.Equal(PursuitStep.Interrupted, npc.Pursue(duties, _ => true).Step);
            if (save)
            {
                var json = System.Text.Json.JsonSerializer.Serialize(npc.Capture("inn"));
                npc.Dispose();
                board = new WorkBoard();
                npc = NpcAgent.Restore("inn", "rose",
                    System.Text.Json.JsonSerializer.Deserialize<AgentSnapshot>(json)!, board);
            }
            using (npc)
            {
                Assert.Equal(PursuitStep.Kept, npc.Pursue(duties, _ => true).Step);
                npc.AdvanceTo(2);
                Assert.True(npc.TryComplete(npc.CurrentToken, _ => true));
                queue = 0;
                Assert.Equal(PursuitStep.Resumed, npc.Pursue(duties, _ => true).Step);
                Assert.Equal("rose", board.OwnerOf("bowls"));
                return npc.Execution.Current!;
            }
        }
        var restored = Run(true);
        Assert.Equal(Run(false), restored);
        Assert.Equal(3, restored.Remaining);
    }

    [Fact]
    public void BadGoalOrDuplicateOptionFailsBeforeGameRulesRun()
    {
        var npc = new NpcAgent("a");
        var job = Job() with { Evaluate = _ => throw new InvalidOperationException("rule ran") };
        Assert.Throws<ArgumentException>(() => npc.Decide([job, job]));
        Assert.Throws<ArgumentException>(() => npc.Decide([job with { Goal = new("a", 20, 5, 5) }]));
        Assert.Throws<OverflowException>(() => npc.Decide([Job(score: int.MaxValue) with { Goal = new("g", 1) }]));
        Assert.Null(npc.Execution.Current);
    }
}

// 이 파일은 verify-genres.sh가 배포용 단일 DLL로도 실행한다.
public sealed class NeedTests
{
    private static Opportunity Do(string id, int score, string? serves = null, int relief = 100, string? target = null,
        ActionPolicy? policy = null, Func<Evaluation>? rule = null) =>
        new(id, target, new Goal("daily", 0), _ => rule?.Invoke() ?? Evaluation.Allow(score, "ready"),
            (policy ?? new ActionPolicy(Cooldown: 0)) with { Serves = serves == null ? null : new Relief(serves, relief) });

    private static Opportunity[] Day() => [Do("work", 50), Do("eat", 20, "food"), Do("sleep", 20, "rest")];

    private static AgentSnapshot Copy(AgentSnapshot state) => System.Text.Json.JsonSerializer
        .Deserialize<AgentSnapshot>(System.Text.Json.JsonSerializer.Serialize(state))!;

    private static int Level(NpcAgent npc, string need) => npc.Needs.Single(n => n.Id == need).Level;

    [Fact]
    public void SameChoicesWithDifferentNeedsStartDifferentWork()
    {
        var day = Day();
        using var hungry = new NpcAgent("a", [new Need("food", Level: 60), new Need("rest", Level: 10)]);
        using var tired = new NpcAgent("a", [new Need("food", Level: 10), new Need("rest", Level: 60)]);
        using var plain = new NpcAgent("a");
        var plan = hungry.Pursue(day, _ => true).Plan!;
        tired.Pursue(day, _ => true);
        plain.Pursue(day, _ => true);
        Assert.Equal(("eat", "sleep", "work"), (hungry.Execution.Current!.ActionId,
            tired.Execution.Current!.ActionId, plain.Execution.Current!.ActionId));
        Assert.Equal((new NeedGoal("food", 0), new NeedGoal("rest", 0)), (hungry.CurrentGoal, tired.CurrentGoal));
        Assert.Null(plain.CurrentGoal);
        Assert.Equal((20, 60, 0), (plan.Scores["eat"].Rule, plan.Scores["eat"].Need, plan.Scores["sleep"].Need));
    }

    [Fact]
    public void TimeAloneFormsTheGoalAndChangesTheChoice()
    {
        using var npc = new NpcAgent("a", [new Need("food", Rise: 5)]);
        Assert.Equal("work", npc.Decide(Day()).Selected!.Id);
        npc.AdvanceTo(9);
        Assert.Equal("work", npc.Decide(Day()).Selected!.Id);
        Assert.Null(npc.CurrentGoal);
        npc.AdvanceTo(10);
        Assert.Equal("eat", npc.Decide(Day()).Selected!.Id);
        npc.AdvanceTo(12);
        Assert.Equal("eat", npc.Decide(Day()).Selected!.Id);
        Assert.Equal(new NeedGoal("food", 10), npc.CurrentGoal);
    }

    [Fact]
    public void ObservedEventsMoveOnlySensitiveNpcsAndOnlyOnce()
    {
        var kinds = new Dictionary<string, int> { ["alarm"] = 60, ["calm"] = -25 };
        var needs = new[] { new Need("safety", Triggers: kinds) };
        using var wary = new NpcAgent("wary", needs);
        using var numb = new NpcAgent("numb", [new Need("safety")]);
        kinds["alarm"] = 1;
        var alarm = new Npc.Memory.Experience(1, 0, "bell", "alarm", 10);
        Assert.True(wary.Observe(alarm));
        Assert.False(wary.Observe(alarm));
        Assert.True(numb.Observe(alarm));
        Assert.Equal((60, 0), (Level(wary, "safety"), Level(numb, "safety")));
        Assert.True(wary.Learn(2, "alarm", 50, 10));
        Assert.True(wary.Observe(new(3, 0, "bell", "noise", 10)));
        Assert.Equal(60, Level(wary, "safety"));
        Assert.Equal("hide", wary.Decide([Do("work", 50), Do("hide", 0, "safety")]).Selected!.Id);
        Assert.True(wary.Remember("calm", new(4, 0, "bell", "calm", 10)));
        Assert.Equal(35, Level(wary, "safety"));
        Assert.Null(wary.CurrentGoal);
    }

    [Theory]
    [InlineData(7, 3, 0)]
    [InlineData(-3, 4, 90)]
    [InlineData(100, 1, 5)]
    [InlineData(1, 60, 49)]
    [InlineData(0, 1, 70)]
    public void OneJumpAndManyStepsReachTheSameNeeds(int rise, long every, int level)
    {
        Need[] needs = [new("food", Level: level, Rise: rise, Every: every)];
        using var jump = new NpcAgent("a", needs, 5);
        using var steps = new NpcAgent("a", needs, 5);
        for (int tick = 6; tick <= 66; tick++)
        {
            steps.AdvanceTo(tick);
            steps.AdvanceTo(tick);
        }
        jump.AdvanceTo(66);
        Assert.Equal(steps.Needs.ToArray(), jump.Needs.ToArray());
        Assert.Equal(Math.Clamp(level + 61 / every * rise, 0, 100), Level(jump, "food"));
        jump.AdvanceTo(long.MaxValue);
        Assert.Equal(rise > 0 ? 100 : rise < 0 ? 0 : level, Level(jump, "food"));
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("blocked")]
    [InlineData("refused")]
    [InlineData("pending")]
    [InlineData("reserved")]
    [InlineData("rejected")]
    public void AGoalThatCannotBeServedStaysWhileOtherWorkContinues(string why)
    {
        var board = new WorkBoard();
        using var npc = new NpcAgent("a", [new Need("food", Level: 70)], board: board);
        var eat = Do("eat", 20, "food", target: "table");
        var closed = why switch
        {
            "blocked" => eat with { Evaluate = _ => Evaluation.Block("closed") },
            "refused" => eat with { Evaluate = _ => Evaluation.Refuse("no") },
            "pending" => eat with { Goal = new Goal("daily", 0, StartsAt: 9) },
            _ => eat
        };
        var work = Do("work", 50);
        using (why == "reserved" ? board.TryReserve("table", "player") : null)
        {
            Assert.Equal(PursuitStep.Idle, npc.Pursue([], _ => true).Step);
            Assert.Equal(new NeedGoal("food", 0), npc.CurrentGoal);
            npc.AdvanceTo(1);
            Assert.Equal(PursuitStep.Started, npc.Pursue(why == "missing" ? [work] : [work, closed],
                a => why != "rejected" || a.ActionId != "eat").Step);
            Assert.Equal("work", npc.Execution.Current!.ActionId);
            Assert.Equal(70, Level(npc, "food"));
        }
        npc.AdvanceTo(2);
        Assert.Equal(PursuitStep.Interrupted, npc.Pursue([work, eat], _ => true).Step);
        Assert.Equal("eat", npc.Execution.Current!.ActionId);
        Assert.Equal(new NeedGoal("food", 0), npc.CurrentGoal);
    }

    [Fact]
    public void AnotherPressingNeedIsServedWhileTheFirstIsClosedAndTheFirstReturns()
    {
        bool open = false;
        Opportunity[] day = [Do("work", 50), Do("sleep", 20, "rest"),
            Do("eat", 20, "food", rule: () => open ? Evaluation.Allow(20, "open") : Evaluation.Block("closed"))];
        using var npc = new NpcAgent("a", [new Need("food", Level: 90), new Need("rest", Level: 55)]);
        npc.Pursue(day, _ => true);
        Assert.Equal(("sleep", "rest"), (npc.Execution.Current!.ActionId, npc.CurrentGoal!.Need));
        Assert.True(npc.TryComplete(npc.CurrentToken, _ => true));
        Assert.Equal((90, 0), (Level(npc, "food"), Level(npc, "rest")));
        Assert.Null(npc.CurrentGoal);
        open = true;
        npc.Pursue(day, _ => true);
        Assert.Equal(("eat", "food"), (npc.Execution.Current!.ActionId, npc.CurrentGoal!.Need));
    }

    [Fact]
    public void GoalChangesOnlyWhenAnotherNeedLeadsByTheMargin()
    {
        var kinds = new Dictionary<string, int> { ["late"] = 79, ["later"] = 1 };
        NpcAgent Start() => new("a", [new Need("food", Level: 60), new Need("rest", Triggers: kinds)]);
        using var npc = Start();
        npc.Decide(Day());
        npc.Observe(new(1, 0, "night", "late", 10));
        Assert.Equal("eat", npc.Decide(Day()).Selected!.Id);
        npc.Observe(new(2, 0, "night", "later", 10));
        Assert.Equal("sleep", npc.Decide(Day()).Selected!.Id);
        Assert.Equal("rest", npc.CurrentGoal!.Need);

        // 게임이 정한 margin은 시작할 때의 목표 선택에도 적용된다.
        using var steady = Start();
        steady.Decide(Day());
        steady.Observe(new(1, 0, "night", "late", 10));
        steady.Observe(new(2, 0, "night", "later", 10));
        steady.Pursue(Day(), _ => true, margin: 40);
        Assert.Equal(("eat", "food"), (steady.Execution.Current!.ActionId, steady.CurrentGoal!.Need));
    }

    [Fact]
    public void AnUrgentInterruptionDoesNotReplaceAReachableGoal()
    {
        bool night = false;
        Opportunity[] day = [Do("work", 50), Do("eat", 0, "food"),
            Do("sleep", 75, "rest", rule: () => night ? Evaluation.Allow(75, "night") : Evaluation.Block("day"))];
        using var npc = new NpcAgent("a", [new Need("food", Triggers: new Dictionary<string, int> { ["dusk"] = 60 }),
            new Need("rest", Triggers: new Dictionary<string, int> { ["dusk"] = 55 })]);
        npc.Pursue(day, _ => true);
        night = true;
        npc.Observe(new(1, 0, "sky", "dusk", 10));
        Assert.Equal(PursuitStep.Interrupted, npc.Pursue(day, _ => true).Step);
        Assert.Equal(("sleep", "food"), (npc.Execution.Current!.ActionId, npc.CurrentGoal!.Need));
    }

    [Fact]
    public void OnlyAConfirmedCompletionRelievesTheNeedAndOnlyOnce()
    {
        var policy = new ActionPolicy(Duration: 1, Cooldown: 0, MaxRetries: 1);
        Opportunity[] eat = [Do("eat", 20, "food", 60, policy: policy)];
        using var npc = new NpcAgent("a", [new Need("food", Level: 80), new Need("rest", Level: 40)]);
        void Same(string step) => Assert.True(Level(npc, "food") == 80 && npc.CurrentGoal == new NeedGoal("food", 0), step);

        npc.Pursue(eat, _ => true);
        Assert.False(npc.TryComplete(npc.CurrentToken, _ => true));
        Same("too early");
        Assert.True(npc.TryFail(npc.CurrentToken, "spilled"));
        Same("retry");
        npc.AdvanceTo(1);
        Assert.True(npc.TryRetry(npc.CurrentToken, _ => true));
        Assert.True(npc.TryFail(npc.CurrentToken, "spilled"));
        Assert.Equal(EndStatus.Failed, npc.Execution.Last!.Status);
        Same("failed");
        npc.Pursue(eat, _ => true);
        Assert.True(npc.TryCancel(npc.CurrentToken));
        Same("cancelled");
        npc.Pursue(eat, _ => true);
        npc.Stop("scene");
        Same("stopped");
        npc.Pursue(eat, _ => true);
        npc.AdvanceTo(2);
        Assert.False(npc.TryComplete(npc.CurrentToken, _ => false));
        Same("rejected");
        npc.Pursue([eat[0] with { Goal = new Goal("daily", 0, Until: 3) }], _ => true);
        npc.AdvanceTo(3);
        Assert.Equal("goal_expired", npc.Execution.Last!.Reason);
        Same("expired");

        npc.Pursue(eat, _ => true);
        npc.AdvanceTo(4);
        var token = npc.CurrentToken;
        Assert.True(npc.TryComplete(token, _ => true));
        Assert.False(npc.TryComplete(token, _ => true));
        Assert.Equal((20, 40), (Level(npc, "food"), Level(npc, "rest")));
        Assert.Null(npc.CurrentGoal);
    }

    [Fact]
    public void PartialReliefKeepsPursuingTheSameGoal()
    {
        Opportunity[] day = [Do("work", 50), Do("snack", 20, "food", 30)];
        using var npc = new NpcAgent("a", [new Need("food", Level: 95)]);
        for (int tick = 0; tick < 2; tick++)
        {
            npc.AdvanceTo(tick);
            npc.Pursue(day, _ => true);
            Assert.Equal("snack", npc.Execution.Current!.ActionId);
            Assert.Equal(new NeedGoal("food", 0), npc.CurrentGoal);
            Assert.True(npc.TryComplete(npc.CurrentToken, _ => true));
        }
        Assert.Equal(35, Level(npc, "food"));
        Assert.Null(npc.CurrentGoal);
        npc.Pursue(day, _ => true);
        Assert.Equal("work", npc.Execution.Current!.ActionId);
    }

    [Theory]
    [InlineData("running")]
    [InlineData("paused")]
    [InlineData("retry")]
    [InlineData("unserved")]
    public void SavingInTheMiddleOfAGoalContinuesLikeAnUninterruptedRun(string phase)
    {
        string Run(bool save) => RunGoal(phase, save, 90).Trace;
        var continuous = Run(false);
        Assert.Equal(continuous, Run(false));
        Assert.Equal(continuous, Run(true));
        Assert.Contains("Truesleep", continuous);
        Assert.Equal(phase != "unserved", continuous.Contains("Trueeat"));
    }

    // 같은 준비로 60틱에서 멈추면 rest가 기준 50 바로 아래인 49라 아직 자지 않는다.
    [Theory]
    [InlineData("running")]
    [InlineData("paused")]
    [InlineData("retry")]
    [InlineData("unserved")]
    public void TheSameRunEndsJustBelowTheSleepThresholdAtTick60(string phase)
    {
        var continuous = RunGoal(phase, false, 60);
        Assert.Equal(49, continuous.RestLevel);
        Assert.DoesNotContain("Truesleep", continuous.Trace);
        Assert.Equal(continuous, RunGoal(phase, true, 60));
    }

    private static (string Trace, int RestLevel) RunGoal(string phase, bool save, int last)
    {
        var board = new WorkBoard();
        bool fire = false;
        Opportunity[] day = [
            Do("work", 50, policy: new(Duration: 2, Cooldown: 0)),
            Do("eat", 20, "food", 60, "table", new(Duration: 3, Cooldown: 2, MaxRetries: 1, RetryDelay: 2),
                phase == "unserved" ? () => Evaluation.Block("closed") : null),
            Do("sleep", 20, "rest", 60, "bed", new(Duration: 2, Cooldown: 2)),
            Do("douse", 200, policy: new(Duration: 1), rule: () => fire ? Evaluation.Allow(200, "fire") : Evaluation.Block("safe"))];
        var npc = new NpcAgent("a", [new Need("rest", Rise: 2, Every: 3, Triggers: new Dictionary<string, int> { ["fire"] = 9 }),
            new Need("food", Level: 45, Rise: 7, Every: 2)], board: board);
        var trace = new List<string>();
        for (int tick = 0; tick <= last; tick++)
        {
            npc.AdvanceTo(tick);
            if (tick == 4)
            {
                if (phase == "retry") Assert.True(npc.TryFail(npc.CurrentToken, "dropped"));
                if (phase == "paused") fire = true;
            }
            if (tick == 5) fire = false;
            if (tick == 4) npc.Observe(new(1, 4, "hall", "fire", 10));
            if (npc.Execution.Current is { Phase: ActionPhase.RetryWait, RetryIn: 0 }) Assert.True(npc.TryRetry(npc.CurrentToken, _ => true));
            else if (npc.Execution.Current is { Phase: ActionPhase.Running, Remaining: 0 } done)
                trace.Add(npc.TryComplete(npc.CurrentToken, _ => true) + done.ActionId);
            var step = npc.Pursue(day, _ => true).Step;
            trace.Add($"{tick} {step} {npc.CurrentGoal} {npc.Execution.Current?.ActionId}");
            if (tick == 4)
            {
                Assert.Equal("food", npc.CurrentGoal!.Need);
                Assert.Equal(phase == "paused" ? "eat" : null, npc.Execution.Suspended?.ActionId);
                Assert.Equal(phase switch { "paused" => "douse", "unserved" => "work", _ => "eat" }, npc.Execution.Current!.ActionId);
                Assert.Equal(phase == "retry" ? ActionPhase.RetryWait : ActionPhase.Running, npc.Execution.Current.Phase);
            }
            if (!save || tick < 4) continue;
            var old = npc.CurrentToken;
            var state = Copy(npc.Capture("inn"));
            Assert.Equal(3, state.Version);
            npc.Dispose();
            board = new WorkBoard();
            npc = NpcAgent.Restore("inn", "a", state, board);
            Assert.False(npc.TryComplete(old, _ => true));
        }
        trace.Add(System.Text.Json.JsonSerializer.Serialize(npc.Capture("inn")));
        int rest = Level(npc, "rest");
        npc.Dispose();
        return (string.Join("\n", trace), rest);
    }

    [Fact]
    public void AgentsWithoutNeedsAndOlderSavesAreUnchanged()
    {
        using var plain = new NpcAgent("a");
        plain.Pursue(Day(), _ => true);
        var state = Copy(plain.Capture("inn"));
        Assert.Equal(2, state.Version);
        Assert.Null(state.Needs);
        using var restored = NpcAgent.Restore("inn", "a", state);
        Assert.Empty(restored.Needs);
        Assert.True(restored.TryComplete(restored.CurrentToken, _ => true));
        Assert.Equal(0, restored.Decide([Do("eat", 20, "food")]).Scores["eat"].Need);

        using var none = new NpcAgent("a", needs: []);
        Assert.Equal(2, none.Capture("inn").Version);
        var old = Copy(System.Text.Json.JsonSerializer.Deserialize<AgentSnapshot>(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "agent-v1.json")))!);
        using var first = NpcAgent.Restore("village", "ariel", old);
        Assert.Empty(first.Needs);
        Assert.Null(first.CurrentGoal);
    }

    [Fact]
    public void ACommandAndAFailingRuleLeaveTheGoalAlone()
    {
        using var npc = new NpcAgent("a", [new Need("food", Level: 70), new Need("rest", Level: 99)]);
        Opportunity[] meals = [Do("work", 50), Do("eat", 20, "food")];
        npc.Decide(meals);
        var order = npc.Decide(Day(), request: "work", requester: "player");
        Assert.Equal((CommandResult.Accepted, "work"), (order.Decision.Command, order.Selected!.Id));
        Assert.Equal(new NeedGoal("food", 0), npc.CurrentGoal);
        Assert.Equal(PursuitStep.Busy, npc.Pursue(Day(), _ => true).Step);
        Assert.True(npc.TryStart(order, _ => true));
        Assert.True(npc.TryComplete(npc.CurrentToken, _ => true));

        Opportunity[] broken = [.. Day(), Do("zzz", 1, rule: () => throw new FormatException())];
        Assert.Throws<FormatException>(() => npc.Decide(broken));
        Assert.Equal(new NeedGoal("food", 0), npc.CurrentGoal);
        Assert.Equal(new[] { 70, 99 }, npc.Needs.Select(n => n.Level));
    }

    [Fact]
    public void InvalidNeedsReliefAndSavesAreRejectedBeforeReservation()
    {
        foreach (var bad in new Need[] { new(" "), new("a", 0), new("a", 101), new("a", Level: 101), new("a", Level: -1),
            new("a", Rise: 101), new("a", Every: 0), new("a", Triggers: new Dictionary<string, int> { ["x"] = 101 }) })
            Assert.Throws<ArgumentException>(() => new NpcAgent("a", [bad]));
        Assert.Throws<ArgumentException>(() => new NpcAgent("a", [new Need("a"), new Need("a")]));
        Assert.Throws<ArgumentNullException>(() => new NpcAgent("a", [null!]));
        using var npc = new NpcAgent("a", [new Need("food", Level: 60, Rise: 1, Every: 5), new Need("rest")]);
        Assert.Throws<ArgumentException>(() => npc.Pursue([Do("eat", 20, "food", 0)], _ => true));
        npc.AdvanceTo(7);
        npc.Pursue([Do("eat", 20, "food", target: "table")], _ => true);
        var state = npc.Capture("inn");
        var food = state.Needs![0];
        Assert.Equal(5, food.Since);
        var board = new WorkBoard();
        AgentSnapshot With(Need need) => state with { Needs = [need] };
        foreach (var bad in new[] { state with { Version = 2 }, state with { Needs = null }, state with { Needs = [] },
            state with { Version = 4 }, state with { CurrentGoal = new("rest", 0) }, state with { CurrentGoal = new("other", 0) },
            state with { CurrentGoal = new("food", 8) }, With(food with { Level = 101 }), With(food with { Since = 8 }),
            With(food with { Since = 2 }), With(food with { Every = 0 }), With(food with { Threshold = 0 }),
            state with { Needs = [food, food] }, state with { Needs = [null!] } })
        {
            var failure = Record.Exception(() => NpcAgent.Restore("inn", "a", bad, board));
            Assert.True(failure is InvalidDataException or ArgumentException, failure?.ToString() ?? "accepted");
            Assert.Null(board.OwnerOf("table"));
        }
        using var valid = NpcAgent.Restore("inn", "a", Copy(state), board);
        Assert.Equal("a", board.OwnerOf("table"));
    }
}

// 요청 없이 관찰한 사건에 나서는 경우와 나서지 않는 경우.
public sealed class InterventionTests
{
    private static readonly Opportunity Work = new("work", "bench", new Goal("daily", 0), _ => Evaluation.Allow(40, "ready"),
        new ActionPolicy(Duration: 9, Cooldown: 0));

    private static Opportunity Help(long id = 1, long within = 5, int score = 0, ActionPolicy? policy = null, string name = "help") =>
        new(name, "player", new Goal("assist", 0), _ => Evaluation.Allow(score, "in reach"), policy ?? new ActionPolicy(Duration: 2, Cooldown: 0))
            { Incident = new(id, within) };

    private static Npc.Memory.Experience Seen(long id = 1, long tick = 0, int importance = 80, string kind = "stuck") =>
        new(id, tick, "player", kind, importance, Perception: Npc.Memory.PerceptionType.Witness);

    private static AgentSnapshot Copy(AgentSnapshot state) => System.Text.Json.JsonSerializer
        .Deserialize<AgentSnapshot>(System.Text.Json.JsonSerializer.Serialize(state))!;

    private static string Why(Plan? plan, string id = "help") => plan!.Decision.Trace.Single(t => t.Id == id).Evaluation.Reason;

    // 사건을 보고 하던 일을 멈춘 뒤 나선 상태로 만든다.
    private static NpcAgent Helping(ActionPolicy? policy = null, long within = 5)
    {
        var npc = new NpcAgent("a", board: new WorkBoard());
        npc.Pursue([Work, Help(within: within, policy: policy)], _ => true);
        npc.Observe(Seen());
        Assert.Equal(PursuitStep.Interrupted, npc.Pursue([Work, Help(within: within, policy: policy)], _ => true).Step);
        Assert.Equal("help", npc.Execution.Current!.ActionId);
        return npc;
    }

    private static void BackToWork(NpcAgent npc, long remaining)
    {
        Assert.Equal(("work", remaining), (npc.Execution.Current!.ActionId, npc.Execution.Current.Remaining));
        for (int i = 0; i < 3; i++)
        {
            var again = npc.Pursue([Work, Help()], _ => true);
            Assert.Equal((PursuitStep.Kept, "event_handled"), (again.Step, Why(again.Plan)));
        }
    }

    [Theory]
    [InlineData("witness", true)]
    [InlineData("direct", true)]
    [InlineData("hearsay", false)]
    [InlineData("unaware", false)]
    [InlineData("resolved", false)]
    public void SameChoicesMoveOnlyAnNpcThatObservedAnOpenEvent(string how, bool acts)
    {
        using var npc = new NpcAgent("a");
        var seen = how == "direct" ? Seen() with { TargetId = "a", Perception = Npc.Memory.PerceptionType.Direct }
            : how == "hearsay" ? Seen() with { Perception = Npc.Memory.PerceptionType.Hearsay } : Seen();
        if (how != "unaware") Assert.True(npc.Observe(seen));
        if (how == "resolved") Assert.True(npc.Observe(Seen(2, kind: "solved"), resolves: 1));
        var plan = npc.Pursue([Work, Help()], _ => true).Plan!;
        Assert.Equal(acts ? "help" : "work", npc.Execution.Current!.ActionId);
        Assert.Equal(acts ? "in reach" : "event_unnoticed", Why(plan));
        if (acts) Assert.Equal((0, 80), (plan.Scores["help"].Rule, plan.Scores["help"].Urgency));
    }

    [Fact]
    public void AnEventIsUsableOnlyInsideItsWindow()
    {
        using var npc = new NpcAgent("a", 2);
        npc.Observe(Seen(tick: 2));
        npc.AdvanceTo(4);
        Assert.Equal("help", npc.Decide([Work, Help(within: 3)]).Selected!.Id);
        Assert.Equal("help", npc.Decide([Work, Help(within: long.MaxValue)]).Selected!.Id);
        npc.AdvanceTo(5);
        var late = npc.Decide([Work, Help(within: 3)]);
        Assert.Equal(("work", "event_stale"), (late.Selected!.Id, Why(late)));
    }

    [Theory]
    [InlineData("running")]
    [InlineData("paused")]
    [InlineData("consent")]
    public void AnInterventionEndsAtItsDeadlineWithoutAnEffect(string phase)
    {
        using var npc = Helping(new(Duration: 9, Cooldown: 0, NeedsConsent: phase == "consent"));
        var token = npc.CurrentToken;
        if (phase == "paused")
        {
            // 한 칸뿐인 중단 자리를 비우려고 원래 일을 먼저 끝낸다.
            Assert.True(npc.TryCancel(npc.SuspendedToken));
            Assert.True(npc.TryPause(token));
            token = npc.SuspendedToken;
        }
        npc.AdvanceTo(5);
        Assert.Equal(("help", EndStatus.Cancelled, "goal_expired", 5L), (npc.Execution.Last!.ActionId,
            npc.Execution.Last.Status, npc.Execution.Last.Reason, npc.Execution.Last.Tick));
        Assert.False(npc.TryApprove(token, _ => true) || npc.TryResume(token, _ => true) || npc.TryComplete(token, _ => true));
        npc.Pursue([Work, Help()], _ => true);
        Assert.Equal("work", npc.Execution.Current!.ActionId);

        using var goal = new NpcAgent("b");
        goal.Observe(Seen());
        goal.Pursue([Help() with { Goal = new Goal("assist", 0, Until: 3) }], _ => true);
        Assert.Equal(3, goal.Execution.Current!.GoalUntil);
    }

    [Fact]
    public void OneEventStartsOneInterventionHoweverOftenItIsRepeated()
    {
        using var npc = Helping();
        Opportunity[] all = [Work, Help(), Help(name: "help-again"), Help(2, name: "help-next")];
        var token = npc.CurrentToken;
        for (int tick = 0; tick < 10; tick++)
        {
            npc.AdvanceTo(tick);
            Assert.False(npc.Observe(Seen()));
            if (tick == 2) Assert.True(npc.TryComplete(token, _ => true));
            var plan = npc.Pursue(all, _ => true).Plan;
            Assert.Equal(tick < 2 ? "help" : "work", npc.Execution.Current!.ActionId);
            if (tick == 2) Assert.Equal("event_handled", Why(plan, "help-again"));
        }
        Assert.False(npc.TryComplete(token, _ => true));
        Assert.True(npc.Observe(Seen(2, 9)));
        npc.Pursue(all, _ => true);
        Assert.Equal("help-next", npc.Execution.Current!.ActionId);
    }

    [Fact]
    public void UrgencyAndPersonalityDecideWhetherItIsWorthStepping()
    {
        PursuitStep During(int importance)
        {
            using var npc = new NpcAgent("a");
            npc.Pursue([Work, Help()], _ => true);
            npc.Observe(Seen(importance: importance));
            return npc.Pursue([Work, Help()], _ => true).Step;
        }
        Assert.Equal((PursuitStep.Interrupted, PursuitStep.Kept), (During(60), During(59)));

        Pursuit Idle(int like)
        {
            using var npc = new NpcAgent("a", preferences: new Dictionary<string, int> { ["assist"] = like });
            npc.Observe(Seen(importance: 30));
            return npc.Pursue([Help()], _ => true);
        }
        Assert.Equal((PursuitStep.Idle, "no_motive"), (Idle(-30).Step, Why(Idle(-30).Plan)));
        Assert.False(Idle(-30).Plan!.Scores.ContainsKey("help"));
        Assert.Equal(PursuitStep.Started, Idle(-29).Step);
    }

    [Fact]
    public void APressingNeedIsAMotiveEvenWhileAnotherNeedIsTheGoal()
    {
        var help = Help(score: -30, policy: new ActionPolicy { Serves = new Relief("company", 60) });
        Pursuit Run(int company)
        {
            using var npc = new NpcAgent("a", [new Need("company", Level: company), new Need("food", Level: 70)]);
            npc.Decide([]);
            Assert.Equal("food", npc.CurrentGoal!.Need);
            npc.Observe(Seen(importance: 10));
            return npc.Pursue([help], _ => true);
        }
        Assert.Equal((PursuitStep.Idle, "no_motive"), (Run(49).Step, Why(Run(49).Plan)));
        var lonely = Run(50);
        Assert.Equal((PursuitStep.Started, 50), (lonely.Step, lonely.Plan!.Scores["help"].Need));
    }

    [Fact]
    public void AVetoBeforeTheStartLeavesTheEventAvailable()
    {
        using var npc = new NpcAgent("a", board: new WorkBoard());
        bool allowed = false;
        bool Valid(Activity a) => allowed || a.ActionId != "help";
        npc.Pursue([Work, Help()], Valid);
        npc.Observe(Seen());
        npc.AdvanceTo(1);
        npc.Pursue([Work, Help()], Valid);
        Assert.Equal(("work", 8L), (npc.Execution.Current!.ActionId, npc.Execution.Current.Remaining));
        Assert.Null(npc.Capture("inn").HandledEvents);
        allowed = true;
        Assert.Equal(PursuitStep.Interrupted, npc.Pursue([Work, Help()], Valid).Step);
        Assert.Equal(new long[] { 1 }, npc.Capture("inn").HandledEvents!);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void AuthorityRevokedBeforeTheEffectStopsItForGood(int revokedAt)
    {
        using var npc = Helping();
        var token = npc.CurrentToken;
        npc.AdvanceTo(revokedAt);
        bool Revoked(Activity a) => a.ActionId != "help";
        if (revokedAt == 2) Assert.False(npc.TryComplete(token, Revoked));
        npc.Pursue([Work, Help()], Revoked);
        Assert.False(npc.TryComplete(token, _ => true));
        BackToWork(npc, 9);
    }

    [Fact]
    public void AnEventResolvedBeforeOrDuringTheInterventionStopsIt()
    {
        var solved = Seen(2, kind: "solved");
        using var before = new NpcAgent("a");
        before.Observe(Seen());
        var plan = before.Decide([Help()]);
        before.Observe(solved, resolves: 1);
        Assert.False(before.TryStart(plan, _ => true));

        using var during = Helping();
        during.Observe(solved, resolves: 1);
        Assert.Equal(PursuitStep.Resumed, during.Pursue([Work, Help()], _ => true).Step);
        Assert.Equal(("help", EndStatus.Cancelled), (during.Execution.Last!.ActionId, during.Execution.Last.Status));
        Assert.Equal("work", during.Execution.Current!.ActionId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACancelledOrDeclinedInterventionIsNotOfferedAgain(bool consent)
    {
        using var npc = Helping(new(Duration: 2, Cooldown: 0, NeedsConsent: consent));
        var token = npc.CurrentToken;
        Assert.Equal(consent ? ActionPhase.AwaitingConsent : ActionPhase.Running, npc.Execution.Current!.Phase);
        Assert.Equal(consent ? PursuitStep.Busy : PursuitStep.Kept, npc.Pursue([Work, Help()], _ => true).Step);
        Assert.True(npc.TryCancel(token, "no thanks"));
        Assert.False(npc.TryApprove(token, _ => true) || npc.TryComplete(token, _ => true));
        npc.Pursue([Work, Help()], _ => true);
        BackToWork(npc, 9);
    }

    [Fact]
    public void OnlyTheRetryPolicyRepeatsAnAttempt()
    {
        using var npc = Helping(new(Duration: 0, Cooldown: 0, MaxRetries: 1));
        Assert.True(npc.TryFail(npc.CurrentToken, "slipped"));
        npc.AdvanceTo(1);
        Assert.True(npc.TryRetry(npc.CurrentToken, _ => true));
        var token = npc.CurrentToken;
        Assert.True(npc.TryComplete(token, _ => true));
        Assert.False(npc.TryComplete(token, _ => true));
        npc.Pursue([Work, Help()], _ => true);
        BackToWork(npc, 9);
    }

    [Fact]
    public void APlayerCommandIsNotAbandonedForAnEvent()
    {
        using var npc = new NpcAgent("a");
        Assert.True(npc.TryStart(npc.Decide([Work], request: "work", requester: "player"), _ => true));
        var token = npc.CurrentToken;
        npc.Observe(Seen(importance: 100));
        Assert.Equal(PursuitStep.Busy, npc.Pursue([Work, Help()], _ => true).Step);
        Assert.Equal(token, npc.CurrentToken);
    }

    [Theory]
    [InlineData("complete")]
    [InlineData("consent")]
    [InlineData("cancel")]
    [InlineData("revoke")]
    [InlineData("expire")]
    [InlineData("retry")]
    [InlineData("paused")]
    public void SavingAtEveryTickMatchesTheContinuousRun(string story)
    {
        string Run(bool save)
        {
            var help = Help(within: 6, policy: new(Duration: story == "expire" ? 9 : 2, Cooldown: 0,
                MaxRetries: story == "retry" ? 1 : 0, NeedsConsent: story == "consent"));
            // 한가할 때 나선 개입을 더 급한 일이 잠시 멈춘다.
            bool alarm = false;
            var other = story != "paused" ? Work : new Opportunity("alarm", "door", new Goal("daily", 0),
                _ => alarm ? Evaluation.Allow(200, "ringing") : Evaluation.Block("quiet"), new ActionPolicy(Duration: 1));
            var npc = new NpcAgent("a", board: new WorkBoard());
            var trace = new List<string>();
            int effects = 0, starts = 0;
            for (int tick = 0; tick <= 14; tick++)
            {
                bool Valid(Activity a) => a.ActionId != "help" || story != "revoke" || tick < 3;
                npc.AdvanceTo(tick);
                if (tick >= 2) Assert.Equal(tick == 2, npc.Observe(Seen(tick: 2)));
                if (tick == 3 && story == "consent") Assert.True(npc.TryApprove(npc.CurrentToken, Valid));
                if (tick == 3 && story == "cancel") Assert.True(npc.TryCancel(npc.CurrentToken));
                if (tick == 3 && story == "retry") Assert.True(npc.TryFail(npc.CurrentToken, "slipped"));
                if (tick == 4 && story == "retry") Assert.True(npc.TryRetry(npc.CurrentToken, Valid));
                alarm = tick == 3;
                if (npc.Execution.Current is { Remaining: 0 } done && npc.TryComplete(npc.CurrentToken, Valid) && done.ActionId == "help") effects++;
                var step = npc.Pursue([other, help], Valid);
                if (tick == 3 && story == "retry") Assert.Equal(ActionPhase.RetryWait, npc.Execution.Current!.Phase);
                if (tick == 3 && story == "paused") Assert.Equal(("alarm", "help"), (npc.Execution.Current!.ActionId, npc.Execution.Suspended!.ActionId));
                if (npc.Execution.Current?.ActionId == "help" && step.Step is PursuitStep.Started or PursuitStep.Interrupted) starts++;
                trace.Add($"{tick} {step.Step} {npc.Execution.Current} {npc.Execution.Suspended}");
                if (!save) continue;
                var old = npc.CurrentToken;
                var state = Copy(npc.Capture("inn"));
                Assert.Equal(tick < 2 ? 2 : 3, state.Version);
                npc.Dispose();
                npc = NpcAgent.Restore("inn", "a", state, new WorkBoard());
                Assert.False(npc.TryComplete(old, _ => true));
            }
            trace.Add(System.Text.Json.JsonSerializer.Serialize(npc.Capture("inn")));
            npc.Dispose();
            Assert.Equal((1, story is "cancel" or "revoke" or "expire" ? 0 : 1), (starts, effects));
            return string.Join("\n", trace);
        }
        var continuous = Run(false);
        Assert.Equal(continuous, Run(false));
        Assert.Equal(continuous, Run(true));
    }

    [Fact]
    public void SavesKeepHandledEventsOnlyWhileRememberedAndRejectCorruptOnes()
    {
        using var plain = new NpcAgent("a");
        plain.Observe(Seen());
        plain.Pursue([Work], _ => true);
        Assert.Equal(2, plain.Capture("inn").Version);
        Assert.Null(plain.Capture("inn").HandledEvents);

        using var npc = new NpcAgent("a");
        npc.Observe(Seen() with { Lifetime = 3 });
        npc.Pursue([Help()], _ => true);
        var state = Copy(npc.Capture("inn"));
        Assert.Equal((3, 1L), (state.Version, Assert.Single(state.HandledEvents!)));
        Assert.Null(state.Needs);
        var board = new WorkBoard();
        foreach (var bad in new[] { state with { Version = 2 }, state with { HandledEvents = null }, state with { HandledEvents = [] },
            state with { HandledEvents = [1, 1] }, state with { HandledEvents = [2] }, state with { HandledEvents = [0] } })
        {
            Assert.Throws<InvalidDataException>(() => NpcAgent.Restore("inn", "a", bad, board));
            Assert.Null(board.OwnerOf("player"));
        }
        npc.AdvanceTo(3);
        Assert.Equal(2, npc.Capture("inn").Version);
        Assert.Null(npc.Capture("inn").HandledEvents);

        Assert.Throws<ArgumentException>(() => npc.Decide([Help(0)]));
        Assert.Throws<ArgumentException>(() => npc.Decide([Help(within: 0)]));
    }

    // 게임의 검증 함수가 항상 허용하고 Pursue를 부르지 않아도, 원인이 사라진 시도는 효과를 내지 못한다. none은 대조군이다.
    [Theory]
    [InlineData("running", "none")]
    [InlineData("consent", "none")]
    [InlineData("paused", "none")]
    [InlineData("retry", "none")]
    [InlineData("running", "resolved")]
    [InlineData("consent", "resolved")]
    [InlineData("paused", "resolved")]
    [InlineData("retry", "resolved")]
    [InlineData("running", "evicted")]
    [InlineData("consent", "evicted")]
    [InlineData("paused", "evicted")]
    [InlineData("retry", "evicted")]
    public void AnAttemptEndsWithItsCauseWithoutAnotherPursue(string phase, string loss)
    {
        foreach (bool saved in new[] { false, true })
        {
            var policy = new ActionPolicy(Duration: 2, Cooldown: 0, MaxRetries: phase == "retry" ? 1 : 0, NeedsConsent: phase == "consent")
                { Serves = new Relief("company", 60) };
            Opportunity[] choices = [Work, Help(within: 9, policy: policy)];
            var board = new WorkBoard();
            var npc = new NpcAgent("a", [new Need("company", Level: 60)], board: board);
            npc.Pursue(choices, _ => true);
            npc.Observe(Seen());
            Assert.Equal(PursuitStep.Interrupted, npc.Pursue(choices, _ => true).Step);
            if (phase == "paused") Assert.True(npc.TryCancel(npc.SuspendedToken) && npc.TryPause(npc.CurrentToken));
            if (phase == "retry") Assert.True(npc.TryFail(npc.CurrentToken, "slipped"));
            npc.AdvanceTo(2);
            if (saved)
            {
                var state = Copy(npc.Capture("inn"));
                npc.Dispose();
                npc = NpcAgent.Restore("inn", "a", state, board = new WorkBoard());
            }

            var token = phase == "paused" ? npc.SuspendedToken : npc.CurrentToken;
            if (loss == "resolved") Assert.True(npc.Observe(Seen(2, 2, kind: "solved"), resolves: 1));
            if (loss == "evicted") for (int id = 2; id <= 65; id++) Assert.True(npc.Observe(Seen(id, 2, 90, "noise")));
            var owner = board.OwnerOf("player");
            bool acted = phase switch
            {
                "consent" => npc.TryApprove(token, _ => true),
                "paused" => npc.TryResume(token, _ => true),
                "retry" => npc.TryRetry(token, _ => true),
                _ => npc.TryComplete(token, _ => true)
            };
            Assert.Equal(loss == "none", acted);
            if (loss == "none")
            {
                if (phase != "running")
                {
                    npc.AdvanceTo(4);
                    token = npc.CurrentToken;
                    Assert.True(npc.TryComplete(token, _ => true));
                }
                Assert.False(npc.TryComplete(token, _ => true));
            }
            else
            {
                Assert.Null(owner);
                Assert.Equal(("help", EndStatus.Cancelled, "event_unnoticed", 2L), (npc.Execution.Last!.ActionId,
                    npc.Execution.Last.Status, npc.Execution.Last.Reason, npc.Execution.Last.Tick));
            }
            Assert.Equal(loss == "none" ? 0 : 60, Assert.Single(npc.Needs).Level);
            for (int i = 0; i < 3; i++)
            {
                npc.Pursue(choices, _ => true);
                Assert.Equal("work", npc.Execution.Current!.ActionId);
            }
            npc.Dispose();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AForgottenCauseEndsTheAttemptAtItsOwnTimeHoweverTheClockMoves(bool step)
    {
        using var npc = new NpcAgent("a", board: new WorkBoard());
        npc.Observe(Seen() with { Lifetime = 3 });
        npc.Pursue([Help(within: 9, policy: new(Duration: 6, Cooldown: 10))], _ => true);
        for (int tick = step ? 1 : 8; tick <= 8; tick++) npc.AdvanceTo(tick);
        Assert.Equal(("help", EndStatus.Cancelled, "goal_expired", 3L), (npc.Execution.Last?.ActionId,
            npc.Execution.Last!.Status, npc.Execution.Last.Reason, npc.Execution.Last.Tick));
        Assert.Equal(5, Assert.Single(npc.Execution.Cooldowns).Remaining);
    }

    [Fact]
    public void ANewEventDoesNotTakeOverTheAttemptOfAResolvedOne()
    {
        using var npc = Helping();
        npc.AdvanceTo(1);
        var old = npc.CurrentToken;
        npc.Observe(Seen(2, 1, kind: "solved"), resolves: 1);
        npc.Observe(Seen(3, 1));
        npc.Pursue([Work, Help(3)], _ => true);
        var token = npc.CurrentToken;
        Assert.Equal(("help", 2L), (npc.Execution.Current!.ActionId, npc.Execution.Current.Remaining));
        Assert.NotEqual(old, token);
        Assert.Equal(new long[] { 1, 3 }, npc.Capture("inn").HandledEvents!);
        npc.AdvanceTo(2);
        Assert.False(npc.TryComplete(old, _ => true) || npc.TryComplete(token, _ => true));
        npc.AdvanceTo(3);
        Assert.True(npc.TryComplete(token, _ => true));
        for (int i = 0; i < 3; i++)
        {
            Assert.Equal("event_handled", Why(npc.Pursue([Work, Help(3)], _ => true).Plan));
            Assert.Equal(("work", 9L), (npc.Execution.Current!.ActionId, npc.Execution.Current.Remaining));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnOpenAttemptIsJudgedOnItsOwnCauseAndTheNextEventWaits(bool paused)
    {
        using var npc = Helping(new(Duration: 4, Cooldown: 0), within: 9);
        npc.AdvanceTo(3);
        if (paused) Assert.True(npc.TryCancel(npc.SuspendedToken) && npc.TryPause(npc.CurrentToken));
        npc.Observe(Seen(2, 3, importance: 60));
        Opportunity[] next = [Work, Help(2, within: 3, policy: new(Duration: 1, Cooldown: 0))];
        var token = npc.CurrentToken;
        var step = npc.Pursue(next, _ => true);
        Assert.Equal((paused ? PursuitStep.Resumed : PursuitStep.Kept, "help", 1L),
            (step.Step, npc.Execution.Current!.ActionId, npc.Execution.Current.Remaining));
        if (!paused) Assert.Equal(token, npc.CurrentToken);
        Assert.Equal(80, step.Plan!.Scores["help"].Urgency);
        Assert.Equal(new long[] { 1 }, npc.Capture("inn").HandledEvents!);

        npc.AdvanceTo(4);
        Assert.True(npc.TryComplete(npc.CurrentToken, _ => true));
        Assert.Equal(PursuitStep.Started, npc.Pursue(next, _ => true).Step);
        Assert.Equal(("help", 1L), (npc.Execution.Current!.ActionId, npc.Execution.Current.Remaining));
        npc.AdvanceTo(5);
        Assert.True(npc.TryComplete(npc.CurrentToken, _ => true));
        for (int i = 0; i < 3; i++)
        {
            Assert.Equal("event_handled", Why(npc.Pursue(next, _ => true).Plan));
            Assert.Equal("work", npc.Execution.Current!.ActionId);
        }
    }

    [Fact]
    public void OrdinaryWorkIsNotTurnedIntoAnIntervention()
    {
        using var npc = new NpcAgent("a", board: new WorkBoard());
        npc.Pursue([Help(score: 40) with { Incident = null }], _ => true);
        var token = npc.CurrentToken;
        npc.Observe(Seen(importance: 90));
        var step = npc.Pursue([Help(score: 40)], _ => true);
        Assert.Equal((PursuitStep.Kept, token, 0), (step.Step, npc.CurrentToken, step.Plan!.Scores["help"].Urgency));
        Assert.Null(npc.Capture("inn").HandledEvents);
        npc.AdvanceTo(2);
        Assert.True(npc.TryComplete(token, _ => true));
        Assert.Equal(PursuitStep.Started, npc.Pursue([Help(score: 40)], _ => true).Step);
        Assert.Equal(new long[] { 1 }, npc.Capture("inn").HandledEvents!);
    }

    [Fact]
    public void LosingTheCauseIsTheSameWithASaveAtEveryTick()
    {
        string Run(bool save)
        {
            Opportunity[] choices = [Work, Help(within: 9, policy: new(Duration: 3, Cooldown: 0))];
            var npc = new NpcAgent("a", board: new WorkBoard());
            var trace = new List<string>();
            for (int tick = 0; tick <= 14; tick++)
            {
                npc.AdvanceTo(tick);
                if (tick == 1) Assert.True(npc.Observe(Seen(tick: 1)));
                if (tick == 3) Assert.True(npc.Observe(Seen(2, 3, kind: "solved"), resolves: 1));
                if (npc.Execution.Current is { Remaining: 0 } job && npc.TryComplete(npc.CurrentToken, _ => true)) trace.Add("done " + job.ActionId);
                // 게임이 한동안 Pursue를 부르지 않는다.
                if (tick is < 2 or > 5) npc.Pursue(choices, _ => true);
                trace.Add($"{tick} {npc.Execution.Current} {npc.Execution.Suspended}");
                if (!save) continue;
                var state = Copy(npc.Capture("inn"));
                npc.Dispose();
                npc = NpcAgent.Restore("inn", "a", state, new WorkBoard());
            }
            trace.Add(System.Text.Json.JsonSerializer.Serialize(npc.Capture("inn")));
            npc.Dispose();
            Assert.Equal(["done work"], trace.Where(t => t.StartsWith("done")));
            return string.Join("\n", trace);
        }
        Assert.Equal(Run(false), Run(true));
    }

    [Fact]
    public void ASavedAttemptNamesItsCauseAndACorruptCauseIsRejected()
    {
        using var npc = new NpcAgent("a", board: new WorkBoard());
        npc.Observe(Seen() with { Lifetime = 7 });
        npc.Observe(Seen(2));
        long? asked = null;
        Assert.True(npc.TryStart(npc.Decide([Help(within: 9)]), a => (asked = a.CauseEventId) != null));
        Assert.Equal(1, asked);
        Assert.Equal(7, npc.Execution.Current!.GoalUntil);
        Assert.True(npc.TryPause(npc.CurrentToken));
        Assert.True(npc.TryStart(npc.Decide([Help(2) with { Id = "other", TargetId = "door" }]), _ => true));

        var state = Copy(npc.Capture("inn"));
        var (current, paused) = (state.Execution.Current!, state.Execution.Suspended!);
        Assert.Equal(2, current.CauseEventId);
        Assert.Equal(1, paused.CauseEventId);
        AgentSnapshot With(Activity? now, Activity? held) => state with { Execution = state.Execution with { Current = now, Suspended = held } };
        var closed = state.Journal.Record(Seen(3, kind: "solved") with { ObserverId = "a" }, resolves: 1);
        var board = new WorkBoard();
        foreach (var bad in new[]
        {
            With(current with { CauseEventId = 0 }, paused), With(current with { CauseEventId = 3 }, paused),
            With(current with { CauseEventId = 1 }, paused), With(current with { GoalUntil = null }, paused),
            With(current, paused with { GoalUntil = 8 }), state with { HandledEvents = [2] }, state with { Journal = closed }
        })
        {
            var failure = Record.Exception(() => NpcAgent.Restore("inn", "a", bad, board));
            Assert.True(failure is InvalidDataException or ArgumentException, failure?.ToString() ?? "accepted");
            Assert.Null(board.OwnerOf("door"));
        }
        using var valid = NpcAgent.Restore("inn", "a", state, board);
        Assert.Equal("a", board.OwnerOf("door"));
        Assert.Equal((current, paused), (valid.Execution.Current!, valid.Execution.Suspended!));

        // 원인을 적지 않던 저장은 그대로 읽는다. 어느 사건이었는지 추정하지 않는다.
        using var older = NpcAgent.Restore("inn", "a", With(current with { CauseEventId = null }, null), new WorkBoard());
        Assert.Null(older.Execution.Current!.CauseEventId);
        older.AdvanceTo(2);
        Assert.True(older.TryComplete(older.CurrentToken, _ => true));
    }
}

// 게임은 행동의 조건과 예상 결과만 준다. 순서는 키트가 찾고, 세계는 완료가 확인된 뒤 게임만 바꾼다.
public sealed class PlanningTests
{
    private static readonly Goal Camp = new("camp", 10) { Aim = new([new("warm")]) };
    private static readonly Opportunity TakeAxe = Do("take-axe", [new("shed_axe")], [new("axe", 1), new("shed_axe", -1)]);
    private static readonly Opportunity DropAxe = Do("drop-axe", [new("axe")], [new("axe", -1), new("shed_axe", 1)]);
    private static readonly Opportunity Chop = Do("chop", [new("axe")], [new("wood", 1)]);
    private static readonly Opportunity BuyWood = Do("buy-wood", [new("coin", 5)], [new("wood", 2), new("coin", -5)], 5);
    private static readonly Opportunity Light = Do("light", [new("wood", 2), new("match")], [new("warm", 1), new("wood", -2), new("match", -1)]);
    private static readonly Opportunity[] All = [Light, DropAxe, Chop, BuyWood, TakeAxe];
    private static readonly Opportunity Work = new("work", "bench", new Goal("daily", 0), _ => Evaluation.Allow(40, "ready"),
        new ActionPolicy(Duration: 9, Cooldown: 0));

    private static Opportunity Do(string id, FactRange[] needs, FactChange[] effects, int cost = 1) =>
        new(id, id, Camp, _ => Evaluation.Allow(0, "ready"), new ActionPolicy(Duration: 1, Cooldown: 0)) { Step = new(needs, effects, cost) };

    private static Opportunity Lasting(Opportunity option, long duration, long cooldown = 0) =>
        option with { Policy = new ActionPolicy(duration, cooldown) };

    private static Opportunity[] Toward(Aim aim, params Opportunity[] options) =>
        [.. options.Select(o => o with { Goal = Camp with { Aim = aim } })];

    private static Dictionary<string, int> World(int coin = 5, int shed = 1, int match = 1, int axe = 0, int wood = 0) => new()
        { ["coin"] = coin, ["shed_axe"] = shed, ["match"] = match, ["axe"] = axe, ["wood"] = wood, ["warm"] = 0 };

    private static void Apply(Dictionary<string, int> world, IEnumerable<Opportunity> options, string id)
    {
        foreach (var change in options.Single(o => o.Id == id).Step!.Effects)
            world[change.Fact] = change.Set ? change.Value : world[change.Fact] + change.Value;
    }

    private static string Why(Plan? plan, string id) => plan!.Decision.Trace.Single(t => t.Id == id).Evaluation.Reason;

    private static string Route(Plan? plan) => plan!.Routes.TryGetValue("camp", out var route) ? string.Join(" ", route) : "";

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void TheKitFindsTheOrderAndOnlyConfirmedCompletionsMoveIt(int order)
    {
        var options = order == 0 ? All : order == 1 ? All.Reverse().ToArray() : All.Skip(2).Concat(All.Take(2)).ToArray();
        var world = World();
        var seen = new System.Collections.ObjectModel.ReadOnlyDictionary<string, int>(world);
        using var npc = new NpcAgent("a", board: new WorkBoard());
        var done = new List<string>();
        var plan = npc.Pursue(options, _ => true, seen).Plan;
        Assert.Equal("take-axe chop chop light", Route(plan));
        Assert.Equal("not_next", Why(plan, "chop"));
        for (int tick = 1; world["warm"] == 0; tick++)
        {
            var before = string.Join(",", world);
            var token = npc.CurrentToken;
            Assert.Equal((PursuitStep.Kept, token), (npc.Pursue(options, _ => true, seen).Step, npc.CurrentToken));
            npc.AdvanceTo(tick);
            Assert.Equal(before, string.Join(",", world));
            var id = npc.Execution.Current!.ActionId;
            Assert.True(npc.TryComplete(token, _ => true));
            Assert.False(npc.TryComplete(token, _ => true));
            Apply(world, options, id);
            done.Add(id);
            npc.Pursue(options, _ => true, seen);
        }
        Assert.Equal(["take-axe", "chop", "chop", "light"], done);
        Assert.Null(npc.Execution.Current);
        Assert.Equal("goal_met", Why(npc.Decide(options, seen), "take-axe"));
    }

    [Fact]
    public void APredictedEffectNeverCountsAsDone()
    {
        var world = World();
        using var npc = new NpcAgent("a");
        for (int tick = 0; tick < 3; tick++)
        {
            npc.Pursue(All, _ => true, world);
            Assert.Equal("take-axe", npc.Execution.Current!.ActionId);
            npc.AdvanceTo(tick * 2 + 1);
            var late = npc.Pursue(All, _ => true, world);
            Assert.Equal((PursuitStep.Kept, "take-axe chop chop light"), (late.Step, Route(late.Plan)));
            // 완료했지만 관찰한 사실은 그대로다.
            Assert.True(npc.TryComplete(npc.CurrentToken, _ => true));
            npc.AdvanceTo(tick * 2 + 2);
        }
    }

    [Theory]
    [InlineData(5, "buy-wood", "buy-wood light")]
    [InlineData(0, null, "")]
    public void AFailedStepIsReplannedFromWhatIsLeft(int coin, string? next, string route)
    {
        var world = World(coin, shed: 0, axe: 1);
        using var npc = new NpcAgent("a");
        npc.Pursue(All, _ => true, world);
        Assert.Equal("chop", npc.Execution.Current!.ActionId);
        npc.AdvanceTo(1);
        Assert.True(npc.TryFail(npc.CurrentToken, "axe broke"));
        world["axe"] = 0;
        var step = npc.Pursue(All, _ => true, world);
        Assert.Equal((next, route), (npc.Execution.Current?.ActionId, Route(step.Plan)));
        if (next == null) Assert.Equal("no_route", Why(step.Plan, "chop"));
    }

    [Theory]
    [InlineData("blocked")]
    [InlineData("refused")]
    [InlineData("reserved")]
    [InlineData("cooling")]
    [InlineData("vetoed")]
    public void AnUnavailableStepIsReplacedInTheSameCallAndNotTriedAgain(string how)
    {
        var world = World();
        var board = new WorkBoard();
        using var npc = new NpcAgent("a", board: board);
        var take = how == "blocked" ? TakeAxe with { Evaluate = _ => Evaluation.Block("locked") }
            : how == "refused" ? TakeAxe with { Evaluate = _ => Evaluation.Refuse("not mine") } : Lasting(TakeAxe, 1, 20);
        Opportunity[] options = [take, DropAxe, Chop, Lasting(BuyWood, 5), Light];
        bool Valid(Activity a) => how != "vetoed" || a.ActionId != "take-axe";
        if (how == "reserved") Assert.NotNull(board.TryReserve("take-axe", "player"));
        if (how == "cooling")
        {
            npc.Pursue(options, Valid, world);
            Assert.True(npc.TryCancel(npc.CurrentToken));
        }
        var step = npc.Pursue(options, Valid, world);
        Assert.Equal((PursuitStep.Started, "buy-wood", "buy-wood light"), (step.Step, npc.Execution.Current!.ActionId, Route(step.Plan)));
        var token = npc.CurrentToken;
        for (int tick = 1; tick <= 5; tick++)
        {
            npc.AdvanceTo(tick);
            Assert.Equal(PursuitStep.Kept, npc.Pursue(options, Valid, world).Step);
        }
        Assert.True(npc.TryComplete(token, Valid));
    }

    [Fact]
    public void ARunningStepIsDroppedWhenItIsNoLongerNeededOrPossible()
    {
        var world = World();
        using var gift = new NpcAgent("a");
        Opportunity[] slow = [Lasting(TakeAxe, 3), Lasting(Chop, 2), DropAxe, BuyWood, Light];
        gift.Pursue(slow, _ => true, world);
        gift.AdvanceTo(1);
        world["wood"] = 2;
        gift.Pursue(slow, _ => true, world);
        Assert.Equal(("light", "take-axe", EndStatus.Cancelled, "not_next"), (gift.Execution.Current!.ActionId,
            gift.Execution.Last!.ActionId, gift.Execution.Last.Status, gift.Execution.Last.Reason));

        world = World(axe: 1, shed: 0);
        using var lost = new NpcAgent("b");
        lost.Pursue(slow, _ => true, world);
        Assert.Equal("chop", lost.Execution.Current!.ActionId);
        lost.AdvanceTo(1);
        world["axe"] = 0;
        lost.Pursue(slow, _ => true, world);
        Assert.Equal(("buy-wood", "chop", EndStatus.Cancelled), (lost.Execution.Current!.ActionId,
            lost.Execution.Last!.ActionId, lost.Execution.Last.Status));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AWaitingStepIsWithdrawnWhenTheWorldMovesOn(bool consent)
    {
        var world = World(shed: consent ? 1 : 0, axe: consent ? 0 : 1);
        Opportunity[] options = [TakeAxe with { Policy = new ActionPolicy(1, 0, NeedsConsent: true) }, DropAxe, BuyWood, Light,
            Chop with { Policy = new ActionPolicy(1, 0, MaxRetries: 1, RetryDelay: 1) }];
        using var npc = new NpcAgent("a", board: new WorkBoard());
        npc.Pursue(options, _ => true, world);
        if (!consent) Assert.True(npc.TryFail(npc.CurrentToken, "slipped"));
        var token = npc.CurrentToken;
        npc.AdvanceTo(1);
        Assert.Equal(consent ? ActionPhase.AwaitingConsent : ActionPhase.RetryWait, npc.Execution.Current!.Phase);
        // 아직 필요하면 답이나 다음 시도를 계속 기다린다.
        Assert.Equal((PursuitStep.Busy, token), (npc.Pursue(options, _ => true, world).Step, npc.CurrentToken));
        if (consent) world["wood"] = 2;
        else world["axe"] = 0;
        npc.Pursue(options, _ => true, world);
        Assert.Equal((consent ? "light" : "buy-wood", EndStatus.Cancelled), (npc.Execution.Current!.ActionId, npc.Execution.Last!.Status));
        Assert.False(npc.TryApprove(token, _ => true) || npc.TryRetry(token, _ => true));
    }

    [Theory]
    [InlineData(0, "chop")]
    [InlineData(4, "buy-wood")]
    public void ACheaperRouteWinsUnlessTheRunningStepIsNearlyDone(int elapsed, string expected)
    {
        Opportunity[] options = [TakeAxe, DropAxe, Chop, Lasting(BuyWood, 5), Light];
        var world = World(shed: 0);
        using var npc = new NpcAgent("a");
        npc.Pursue(options, _ => true, world);
        Assert.Equal("buy-wood", npc.Execution.Current!.ActionId);
        npc.AdvanceTo(elapsed);
        world["axe"] = 1;
        npc.Pursue(options, _ => true, world);
        Assert.Equal(expected, npc.Execution.Current!.ActionId);
    }

    [Fact]
    public void AnEquallyGoodRouteDoesNotReplaceTheRunningStep()
    {
        Opportunity[] options = [Do("a-way", [new("a_open")], [new("warm", 1)]), Do("b-way", [], [new("warm", 1)])];
        var world = World();
        world["a_open"] = 0;
        using var npc = new NpcAgent("a");
        npc.Pursue(options, _ => true, world);
        world["a_open"] = 1;
        Assert.Equal(PursuitStep.Kept, npc.Pursue(options, _ => true, world).Step);
        Assert.Equal("b-way", npc.Execution.Current!.ActionId);
        using var fresh = new NpcAgent("b");
        Assert.Equal("a-way", fresh.Decide(options, world).Selected!.Id);
    }

    [Theory]
    [InlineData(false, false, 20, "slow", "no_motive")]
    [InlineData(false, false, 80, "quick", "ready")]
    [InlineData(false, true, 20, "fetch slow", "no_motive")]
    [InlineData(false, true, 80, "open-box quick", "not_next")]
    [InlineData(true, false, 20, "slow", "no_motive")]
    [InlineData(true, false, 80, "quick", "ready")]
    [InlineData(true, true, 20, "fetch slow", "no_motive")]
    [InlineData(true, true, 80, "open-box quick", "not_next")]
    public void AnInterventionWithoutAMotiveIsLeftOutOfTheRoute(bool pursue, bool later, int importance, string route, string why)
    {
        var quick = Do("quick", later ? [new("kit")] : [], [new("warm", 1)]) with
            { Evaluate = _ => Evaluation.Allow(-60, "ready"), Incident = new Incident(1, Within: 9) };
        Opportunity[] options = later
            ? [Do("open-box", [new("kit", 0, 0)], [new("kit", 1)]), quick, Do("fetch", [new("tool", 0, 0)], [new("tool", 1)], 2), Do("slow", [new("tool")], [new("warm", 1)], 2)]
            : [quick, Do("slow", [], [new("warm", 1)], 3)];
        var world = new Dictionary<string, int> { ["kit"] = 0, ["tool"] = 0, ["warm"] = 0 };
        using var npc = new NpcAgent("a");
        npc.Observe(new Npc.Memory.Experience(1, 0, "guest", "shiver", importance));
        if (!pursue)
        {
            var plan = npc.Decide(options, world);
            Assert.Equal((route, route.Split(' ')[0], why), (Route(plan), plan.Selected?.Id, Why(plan, "quick")));
            return;
        }

        var done = new List<string>();
        for (int tick = 1; world["warm"] == 0 && tick < 9; tick++)
        {
            npc.Pursue(options, _ => true, world);
            npc.AdvanceTo(tick);
            if (npc.Execution.Current is not { } job) continue;
            Assert.True(npc.TryComplete(npc.CurrentToken, _ => true));
            Apply(world, options, job.ActionId);
            done.Add(job.ActionId);
        }
        Assert.Equal((route, 1), (string.Join(" ", done), world["warm"]));
    }

    private static Opportunity On(long eventId, Opportunity option) => option with { Incident = new Incident(eventId, Within: 10) };

    private static NpcAgent Witness(params long[] events)
    {
        var npc = new NpcAgent("a");
        foreach (long id in events) npc.Observe(new Npc.Memory.Experience(id, 0, "guest", "alarm", 50));
        return npc;
    }

    // 사건 하나에는 한 번만 나설 수 있으므로 한 경로도 같은 사건을 두 번 쓰지 못한다.
    [Theory]
    [InlineData(1, "call")]
    [InlineData(2, "grab save")]
    public void ARouteUsesEachIncidentOnce(long grabEvent, string route)
    {
        Opportunity[] options = [On(grabEvent, Do("grab", [], [new("key", 1, true)])),
            On(1, Do("save", [new("key")], [new("warm", 1, true)])), On(1, Do("call", [], [new("warm", 1, true)], 3))];
        var world = new Dictionary<string, int> { ["key"] = 0, ["warm"] = 0 };
        using var npc = Witness(1, 2);
        var step = npc.Pursue(options, _ => true, world);
        Assert.Equal((PursuitStep.Started, route), (step.Step, Route(step.Plan)));

        var done = new List<string>();
        for (int tick = 1; world["warm"] == 0 && npc.Execution.Current is { } job; tick++)
        {
            npc.AdvanceTo(tick);
            Assert.True(npc.TryComplete(npc.CurrentToken, _ => true));
            Apply(world, options, job.ActionId);
            done.Add(job.ActionId);
            npc.Pursue(options, _ => true, world);
        }
        Assert.Equal((route, 1), (string.Join(" ", done), world["warm"]));
    }

    [Fact]
    public void ADearerWayToTheSameFactsIsKeptWhenItLeavesTheIncidentUnused()
    {
        Opportunity[] options = [On(1, Do("grab", [], [new("key", 1, true)])), On(2, Do("borrow", [], [new("key", 1, true)], 2)),
            On(1, Do("call", [new("key")], [new("warm", 1)], 5))];
        using var npc = Witness(1, 2);
        Assert.Equal("borrow call", Route(npc.Decide(options, new Dictionary<string, int> { ["key"] = 0, ["warm"] = 0 })));
    }

    [Theory]
    [InlineData(false, "gather gather light")]
    [InlineData(true, "")]
    public void AStepWithAnIncidentIsNotRepeated(bool incident, string route)
    {
        var gather = Do("gather", [], [new("wood", 1)]);
        Opportunity[] options = [incident ? On(1, gather) : gather, Do("light", [new("wood", 2)], [new("warm", 1)])];
        using var npc = Witness(1);
        var plan = npc.Decide(options, new Dictionary<string, int> { ["wood"] = 0, ["warm"] = 0 });
        Assert.Equal(route, Route(plan));
        if (incident) Assert.Equal((null, "no_route"), (plan.Selected?.Id, Why(plan, "gather")));
    }

    // 하던 일은 이미 쓴 사건으로 이어 가고, 되풀이하려면 아직 쓰지 않은 사건이 필요하다.
    [Theory]
    [InlineData(1, 1, true, "gather light")]
    [InlineData(1, 2, true, "")]
    [InlineData(2, 2, true, "gather gather light")]
    [InlineData(3, 2, true, "")] // 보지 못한 사건
    [InlineData(0, 2, true, "gather gather light")]
    [InlineData(1, 2, false, "gather gather light")] // 사건 없이 시작한 뒤 붙은 사건은 새것이다.
    [InlineData(1, 3, false, "")]
    public void ARunningStepContinuesButNeedsAnotherIncidentToRepeat(long offered, int wood, bool caused, string route)
    {
        var gather = Do("gather", [], [new("wood", 1)]);
        var light = Do("light", [new("wood", wood)], [new("warm", 1)]);
        var world = new Dictionary<string, int> { ["wood"] = 0, ["warm"] = 0 };
        using var npc = Witness(1, 2);
        Opportunity[] first = [caused ? On(1, gather) : gather, Do("light", [new("wood")], [new("warm", 1)])];
        Assert.Equal(PursuitStep.Started, npc.Pursue(first, _ => true, world).Step);
        Assert.Equal(caused ? 1L : null, npc.Execution.Current!.CauseEventId);

        var token = npc.CurrentToken;
        var step = npc.Pursue([offered == 0 ? gather : On(offered, gather), light], _ => true, world);
        if (route != "") Assert.Equal((PursuitStep.Kept, route, token), (step.Step, Route(step.Plan), npc.CurrentToken));
        else Assert.Equal((EndStatus.Cancelled, "no_route"), (npc.Execution.Last!.Status, npc.Execution.Last.Reason));
    }

    // 사건을 헛되이 쓴 상태는 따로 펼치지 않는다. 그러지 않으면 무관한 개입의 조합이 한도를 채운다.
    [Fact]
    public void UselessIncidentsDoNotUseUpTheStateBudget()
    {
        var aim = new Aim([new("warm")], MaxSteps: 12, MaxStates: 3);
        var options = Toward(aim, [Do("cut", [], [new("wood", 1, true)], 2), Do("light", [new("wood")], [new("warm", 1)], 2),
            .. Enumerable.Range(1, 10).Select(i => On(i, Do("fuss-" + i, [], [new("noise", 1)])))]);
        using var npc = Witness([.. Enumerable.Range(1, 10).Select(i => (long)i)]);
        Assert.Equal("cut light", Route(npc.Decide(options, new Dictionary<string, int> { ["wood"] = 0, ["warm"] = 0 })));
    }

    [Fact]
    public void RandomIncidentProblemsMatchTryingEverySequence()
    {
        var random = new Random(7);
        int solved = 0, changed = 0;
        for (int round = 0; round < 400; round++)
        {
            string Fact() => "f" + random.Next(3);
            var world = Enumerable.Range(0, 3).ToDictionary(i => "f" + i, _ => random.Next(2));
            var aim = new Aim([new(Fact(), 2, 3), new(Fact(), 1, 3)], MaxSteps: 4, MaxStates: 100000);
            var options = Toward(aim, [.. Enumerable.Range(0, 5).Select(i =>
            {
                var step = Do("s" + i, [new(Fact(), random.Next(2), 3)], [new(Fact(), 1), new(Fact(), random.Next(3) - 1)], 1 + random.Next(4));
                int cause = random.Next(4);
                return cause == 0 ? step : On(cause, step);
            })]);

            bool Met(IEnumerable<FactRange> ranges, Dictionary<string, int> state) => ranges.All(r => state[r.Fact] >= r.Min && state[r.Fact] <= r.Max);
            IEnumerable<(int Cost, string[] Path)> Ways(Dictionary<string, int> state, int cost, string[] path, long[] spent, bool once)
            {
                if (Met(aim.Done, state)) return [(cost, path)];
                return path.Length == 4 ? [] : options.Where(o => Met(o.Step!.Requires, state) &&
                    !(once && o.Incident is { } used && spent.Contains(used.EventId))).SelectMany(o =>
                {
                    var next = new Dictionary<string, int>(state);
                    Apply(next, options, o.Id);
                    return Ways(next, cost + o.Step!.Cost, [.. path, o.Id], o.Incident is { } i ? [.. spent, i.EventId] : spent, once);
                });
            }
            string? Best(bool once) => Ways(world, 0, [], [], once).OrderBy(w => w.Cost).ThenBy(w => w.Path.Length)
                .ThenBy(w => string.Join(" ", w.Path), StringComparer.Ordinal).Select(w => string.Join(" ", w.Path)).FirstOrDefault();

            using var npc = Witness(1, 2, 3);
            var expected = Best(once: true);
            Assert.Equal(expected ?? "", Route(npc.Decide(options, world)));
            if (!string.IsNullOrEmpty(expected)) solved++;
            if (expected != Best(once: false)) changed++;
        }
        Assert.True(solved >= 50 && changed >= 50, $"{solved} {changed}");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EqualRoutesFollowTheirIdsAndNotTheOrderOfTheSearch(bool reversed)
    {
        Opportunity[] options = [Do("a", [new("open")], [new("a_done", 1)], 2), Do("a-end", [new("a_done")], [new("warm", 1)], 1),
            Do("b", [], [new("b_done", 1)], 1), Do("b-end", [new("b_done")], [new("warm", 1)], 2)];
        if (reversed) options = [.. options.Reverse()];
        var world = new Dictionary<string, int> { ["open"] = 1, ["a_done"] = 0, ["b_done"] = 0, ["warm"] = 0 };
        using var npc = new NpcAgent("a");
        Assert.Equal("a a-end", Route(npc.Decide(options, world)));
        Assert.Equal("z", Route(npc.Decide([.. options, Do("z", [], [new("warm", 1)], 3)], world)));

        world["open"] = 0;
        npc.Pursue(options, _ => true, world);
        Assert.Equal("b", npc.Execution.Current!.ActionId);
        world["open"] = 1;
        var kept = npc.Pursue(options, _ => true, world);
        Assert.Equal((PursuitStep.Kept, "b b-end"), (kept.Step, Route(kept.Plan)));
    }

    [Theory]
    [InlineData(false, "no_route")]
    [InlineData(true, "plan_budget")]
    public void CyclesEndTheSearchAndOtherWorkGoesOn(bool endless, string reason)
    {
        int asked = 0;
        var take = TakeAxe with { Evaluate = _ => { asked++; return Evaluation.Allow(0, "ready"); } };
        Opportunity[] options = endless ? [take, DropAxe, Light, Work, Chop] : [take, DropAxe, Light, Work];
        using var npc = new NpcAgent("a");
        var step = npc.Pursue(options, _ => true, World(coin: 0, match: 0));
        Assert.Equal((PursuitStep.Started, "work", reason), (step.Step, npc.Execution.Current!.ActionId, Why(step.Plan, "take-axe")));
        Assert.Empty(step.Plan!.Routes);
        Assert.InRange(asked, 1, 2);
    }

    [Theory]
    [InlineData(0, 4, 512, "take-axe chop chop light")]
    [InlineData(0, 3, 512, "")]
    [InlineData(0, 4, 2, "")]
    [InlineData(5, 3, 512, "buy-wood light")]
    public void ARouteOutsideTheBudgetIsNotStarted(int coin, int steps, int states, string route)
    {
        using var npc = new NpcAgent("a");
        var options = Toward(new([new("warm")], MaxSteps: steps, MaxStates: states), All);
        var plan = npc.Pursue(options, _ => true, World(coin)).Plan;
        Assert.Equal(route, Route(plan));
        if (route == "") Assert.Equal((null, "plan_budget"), (npc.Execution.Current, Why(plan, "take-axe")));
    }

    [Theory]
    [InlineData("no match", PlanImpasse.NoRoute)]
    [InlineData("unknown match", PlanImpasse.NoRoute)]
    [InlineData("shortcut forbidden", PlanImpasse.NoRoute)]
    [InlineData("endless", PlanImpasse.BudgetExhausted)]
    [InlineData("too few steps", PlanImpasse.BudgetExhausted)]
    [InlineData("too few states", PlanImpasse.BudgetExhausted)]
    public void ASearchedGoalTellsWhyItIsStuck(string how, PlanImpasse expected)
    {
        var world = World(coin: how is "no match" or "unknown match" ? 5 : 0, match: how is "no match" or "endless" ? 0 : 1);
        if (how == "unknown match") world.Remove("match");
        Opportunity[] options = how switch
        {
            "endless" => All,
            "too few steps" => Toward(new([new("warm")], MaxSteps: 3), All),
            "too few states" => Toward(new([new("warm")], MaxStates: 2), All),
            "shortcut forbidden" => [TakeAxe with { Evaluate = _ => Evaluation.Block("locked") }, Chop, BuyWood, Light],
            _ => [BuyWood, Light]
        };
        // 막힌 목표가 있어도 다른 일은 그대로 고르고, 다른 목표까지 막혔다고 하지 않는다.
        var tea = new Goal("tea", 0) { Aim = new([new("tea")]) };
        world["tea"] = 0;
        var brew = Do("brew", [], [new("tea", 1)]) with { Goal = tea };
        using var npc = new NpcAgent("a");
        var plan = npc.Decide([.. options, Work, brew], world);
        Assert.Equal(("work", "camp", expected), (plan.Selected!.Id, Assert.Single(plan.Impasses).Key, plan.Impasses["camp"]));
        Assert.Equal("tea", Assert.Single(plan.Routes).Key);
        Assert.True(npc.TryStart(plan, _ => true));
        npc.AdvanceTo(1);
        var kept = npc.Pursue([.. options, Work, brew], _ => true, world);
        Assert.Equal((PursuitStep.Kept, expected), (kept.Step, Assert.Single(kept.Plan!.Impasses).Value));
    }

    [Theory]
    [InlineData("ordinary")]
    [InlineData("reachable")]
    [InlineData("achieved")]
    [InlineData("quiet need")]
    [InlineData("forbidden")]
    [InlineData("refused by host")]
    [InlineData("expired")]
    [InlineData("ordered")]
    [InlineData("busy")]
    public void OnlyASearchedGoalCanBeStuck(string how)
    {
        // 찾아보면 길이 없는 세계에서 까닭만 바꾼다.
        var world = how == "reachable" ? World() : World(coin: 5, match: 0);
        if (how == "achieved") world["warm"] = 1;
        Opportunity[] options = how switch
        {
            "ordinary" => [Work],
            "quiet need" => ForNeed(),
            "forbidden" => [.. All.Select(o => o with { Evaluate = _ => Evaluation.Block("closed") })],
            "expired" => [.. All.Select(o => o with { Goal = Camp with { Until = 1 } })],
            "refused by host" => [BuyWood],
            _ => [BuyWood, Light]
        };
        using var npc = new NpcAgent("a");
        npc.AdvanceTo(1);
        if (how == "busy") Assert.True(npc.TryStart(npc.Decide([Work]), _ => true));
        var plan = how == "refused by host" ? npc.Pursue(options, _ => false, world).Plan!
            : npc.Decide(options, world, how == "ordered" ? "light" : null, how == "ordered" ? "player" : null);
        Assert.Empty(plan.Impasses);
        if (how == "ordered") Assert.Equal((CommandResult.Unavailable, "no_route"), (plan.Decision.Command, Why(plan, "buy-wood")));
        // 막힌 목표가 없으면 같은 빈 결과를 돌려 쓴다.
        using var other = new NpcAgent("b");
        Assert.Same(other.Decide([Work]).Impasses, plan.Impasses);
    }

    [Theory]
    [InlineData("suspended")]
    [InlineData("cooldown")]
    [InlineData("reserved")]
    [InlineData("pending")]
    public void AStepThatOnlyHasToWaitIsNotAnImpasse(string how)
    {
        var board = new WorkBoard();
        var buy = Lasting(BuyWood, 5, how == "cooldown" ? 3 : 0);
        if (how == "pending") buy = buy with { Goal = Camp with { StartsAt = 3 } };
        Opportunity[] options = [buy, Light];
        using var npc = new NpcAgent("a", board: board);
        if (how is "suspended" or "cooldown")
        {
            npc.Pursue(options, _ => true, World());
            Assert.True(how == "suspended" ? npc.TryPause(npc.CurrentToken) : npc.TryCancel(npc.CurrentToken));
        }
        var claim = how == "reserved" ? board.TryReserve(buy.TargetId!, "player") : null;
        var plan = npc.Decide(options, World());
        Assert.Equal("no_route", Why(plan, "light"));
        Assert.Empty(plan.Impasses);

        claim?.Dispose();
        npc.AdvanceTo(3);
        var next = npc.Pursue(options, _ => true, World());
        Assert.Equal(("buy-wood", "buy-wood light"), (npc.Execution.Current!.ActionId, Route(next.Plan)));
        Assert.Empty(next.Plan!.Impasses);
    }

    [Theory]
    [InlineData(4, "walk-1 walk-2 walk-3 enter")]
    [InlineData(3, "jump enter")]
    public void ADearShortWayIsKeptWhenTheCheapOneIsTooLong(int steps, string route)
    {
        var options = Toward(new([new("in")], MaxSteps: steps),
            Do("walk-1", [new("at", 0, 0), new("door", 0, 0)], [new("at", 1, true)]), Do("walk-2", [new("at", 1, 1)], [new("at", 2, true)]),
            Do("walk-3", [new("at", 2, 2)], [new("at", 0, true), new("door", 1, true)]),
            Do("jump", [new("at", 0, 0), new("door", 0, 0)], [new("door", 1, true)], 5), Do("enter", [new("door")], [new("in", 1, true)]));
        using var npc = new NpcAgent("a");
        Assert.Equal(route, Route(npc.Decide(options, new Dictionary<string, int> { ["at"] = 0, ["door"] = 0, ["in"] = 0 })));
    }

    [Fact]
    public void AFactNobodyObservedIsNotAssumed()
    {
        using var npc = new NpcAgent("a");
        var world = World();
        world.Remove("match");
        Assert.Equal((null, "no_route"), (npc.Decide([BuyWood, Light], world).Selected, Why(npc.Decide([BuyWood, Light], world), "light")));
        Assert.Null(npc.Decide([BuyWood, Light]).Selected);

        Opportunity[] dry = [BuyWood, Light with { Step = Light.Step! with { Requires = [.. Light.Step.Requires, new("rain", 0, 0)] } }];
        world = World();
        Assert.Null(npc.Decide(dry, world).Selected);
        // 모르는 양에 더한다고 아는 양이 되지는 않는다.
        Assert.Null(npc.Decide([.. dry, Do("dry-off", [], [new("rain", -1)])], world).Selected);
        world["rain"] = 0;
        Assert.Equal("buy-wood", npc.Decide(dry, world).Selected!.Id);
    }

    [Fact]
    public void UniqueProducersMatchFullCostSearchEvenWhenPrerequisitesOverlap()
    {
        var random = new Random(526);
        for (int round = 0; round < 96; round++)
        {
            var ids = Enumerable.Range(0, 7).ToArray();
            random.Shuffle(ids);
            var facts = ids.ToDictionary(i => $"p{i}", i => i >= 4 ? 0 : random.Next(2));
            var options = ids.Select((id, i) => Do($"s{id}",
                [.. Enumerable.Range(0, i).Where(_ => random.Next(2) == 0).Select(k => new FactRange($"p{k}"))],
                [new($"p{i}", 1, true)], random.Next(1, 10))).ToArray();
            random.Shuffle(options);
            var aim = new Aim([new("p4"), new("p5"), new("p6")]);
            using var all = new NpcAgent("full");
            using var focused = new NpcAgent("focused");
            var expected = Route(all.Decide(Toward(aim with { FocusSearch = false }, options), facts));
            Assert.NotEmpty(expected);
            Assert.Equal(expected, Route(focused.Decide(Toward(aim, options), facts)));
        }
    }

    // 처음 정한 300개는 풀리는 문제가 50개보다 적어 원래 기준을 채우지 못한다. 그 수를 그대로 고정하고, 기준은 따로 센 600개에만 적용한다.
    [Theory]
    [InlineData(300)]
    [InlineData(600)]
    public void RandomProblemsMatchTryingEverySequence(int rounds)
    {
        var random = new Random(3);
        int solved = 0, unsolved = 0;
        for (int round = 0; round < rounds; round++)
        {
            string Fact() => "f" + random.Next(4);
            FactRange Range() { int low = random.Next(3); return new(Fact(), low, low + random.Next(2)); }
            var world = Enumerable.Range(0, 4).ToDictionary(i => "f" + i, _ => random.Next(3));
            var aim = new Aim(Enumerable.Range(0, 1 + random.Next(2)).Select(_ => Range()).ToArray(), MaxSteps: 4, MaxStates: 100000)
                { FocusSearch = false };
            var options = Toward(aim, [.. Enumerable.Range(0, 5).Select(i => Do("s" + i,
                [.. Enumerable.Range(0, 1 + random.Next(2)).Select(_ => Range())],
                [.. Enumerable.Range(0, 1 + random.Next(2)).Select(_ => random.Next(2) == 0 ? new FactChange(Fact(), random.Next(3), true)
                    : new FactChange(Fact(), random.Next(2) * 2 - 1))], 1 + random.Next(4)))]);

            bool Met(IEnumerable<FactRange> ranges, Dictionary<string, int> state) => ranges.All(r => state[r.Fact] >= r.Min && state[r.Fact] <= r.Max);
            int Best(Dictionary<string, int> state, int left)
            {
                if (Met(aim.Done, state)) return 0;
                int best = int.MaxValue;
                if (left == 0) return best;
                foreach (var option in options.Where(o => Met(o.Step!.Requires, state)))
                {
                    var next = new Dictionary<string, int>(state);
                    Apply(next, options, option.Id);
                    int rest = Best(next, left - 1);
                    if (rest != int.MaxValue) best = Math.Min(best, rest + option.Step!.Cost);
                }
                return best;
            }

            // 비용, 단계 수, ID 순으로 가장 앞선 경로.
            IEnumerable<(int Cost, string[] Path)> Ways(Dictionary<string, int> state, int cost, string[] path)
            {
                if (Met(aim.Done, state)) return [(cost, path)];
                return path.Length == 4 ? [] : options.Where(o => Met(o.Step!.Requires, state)).SelectMany(o =>
                {
                    var next = new Dictionary<string, int>(state);
                    Apply(next, options, o.Id);
                    return Ways(next, cost + o.Step!.Cost, [.. path, o.Id]);
                });
            }

            using var npc = new NpcAgent("a");
            var plan = npc.Decide(options, world);
            int cheapest = Best(world, 4);
            using var focused = new NpcAgent("a");
            var reduced = focused.Decide(Toward(aim with { FocusSearch = true }, options), world);
            Assert.Equal(Route(plan), Route(reduced));
            Assert.Equal(plan.Selected?.Id, reduced.Selected?.Id);
            if (cheapest is 0 or int.MaxValue)
            {
                Assert.Null(plan.Selected);
                foreach (var option in options)
                    Assert.Contains(Why(plan, option.Id), cheapest == 0 ? ["goal_met"] : new[] { "no_route", "plan_budget" });
                if (cheapest != 0) unsolved++;
                continue;
            }
            solved++;
            var route = plan.Routes["camp"];
            Assert.Equal(Ways(world, 0, []).OrderBy(w => w.Cost).ThenBy(w => w.Path.Length)
                .ThenBy(w => string.Join(" ", w.Path), StringComparer.Ordinal).First().Path, route);
            Assert.Equal(route[0], plan.Selected!.Id);
            int cost = 0;
            foreach (var id in route)
            {
                var step = options.Single(o => o.Id == id).Step!;
                Assert.True(Met(step.Requires, world));
                Apply(world, options, id);
                cost += step.Cost;
            }
            Assert.True(Met(aim.Done, world));
            Assert.Equal(cheapest, cost);
        }
        if (rounds == 300) Assert.Equal((45, 170, 85), (solved, unsolved, rounds - solved - unsolved));
        else Assert.True(solved >= 50 && unsolved >= 50, $"{solved} {unsolved}");
    }

    private static Opportunity[] ForNeed() => Toward(new([new("warm")], Need: "cold"),
        [TakeAxe, DropAxe, Chop, BuyWood, Light with { Policy = Light.Policy! with { Serves = new Relief("cold", 80) } }]);

    [Fact]
    public void APressingNeedDrivesEveryStepAndIsRelievedOnceAtTheEnd()
    {
        using var content = new NpcAgent("a", [new Need("cold", Level: 40)]);
        Assert.Equal((PursuitStep.Idle, "need_quiet"), (content.Pursue(ForNeed(), _ => true, World()).Step, Why(content.Decide(ForNeed(), World()), "take-axe")));
        using var plain = new NpcAgent("b");
        Assert.Null(plain.Decide(ForNeed(), World()).Selected);

        // 하던 일을 멈추고 네 단계를 모두 마친 뒤 돌아온다.
        using var npc = new NpcAgent("c", [new Need("cold", Triggers: new Dictionary<string, int> { ["wind"] = 60 })], board: new WorkBoard());
        Opportunity[] options = [Work, .. ForNeed()];
        var world = World();
        npc.Pursue(options, _ => true, world);
        npc.AdvanceTo(1);
        Assert.Equal("work", npc.Execution.Current!.ActionId);
        npc.Observe(new Npc.Memory.Experience(1, 1, "sky", "wind", 10));
        var done = new List<string>();
        for (int tick = 1; tick <= 4; tick++)
        {
            var step = npc.Pursue(options, _ => true, world);
            var id = npc.Execution.Current!.ActionId;
            Assert.Equal((tick == 1 ? PursuitStep.Interrupted : PursuitStep.Started, 60, 60, "cold", 8L), (step.Step, step.Plan!.Scores[id].Need,
                npc.Needs[0].Level, npc.CurrentGoal!.Need, npc.Execution.Suspended!.Remaining));
            npc.AdvanceTo(tick + 1);
            Assert.True(npc.TryComplete(npc.CurrentToken, _ => true));
            Apply(world, options, id);
            done.Add(id);
        }
        Assert.Equal(["take-axe", "chop", "chop", "light"], done);
        Assert.Equal((0, null), (npc.Needs[0].Level, npc.CurrentGoal));
        Assert.Equal(PursuitStep.Resumed, npc.Pursue(options, _ => true, world).Step);
        Assert.Equal(("work", 8L), (npc.Execution.Current!.ActionId, npc.Execution.Current.Remaining));
    }

    [Fact]
    public void ACommandedStepNeedsOnlyItsOwnRequirements()
    {
        using var npc = new NpcAgent("a");
        var early = npc.Decide(All, World(), request: "light", requester: "player");
        Assert.Equal((CommandResult.Unavailable, "precondition", "take-axe"), (early.Decision.Command, early.Decision.Reason, early.Selected!.Id));
        var world = World(axe: 1, wood: 2);
        Assert.Equal("light", npc.Decide(All, world).Selected!.Id);
        Assert.True(npc.TryStart(npc.Decide(All, world, request: "chop", requester: "player"), _ => true));
        Assert.Equal(CommandResult.Accepted, npc.Execution.Current!.Command);
        Assert.Equal(PursuitStep.Busy, npc.Pursue(All, _ => true, world).Step);
    }

    [Fact]
    public void AGoalDeadlineEndsTheRunningStepAndTheRoute()
    {
        using var npc = new NpcAgent("a");
        var options = All.Select(o => Lasting(o, 5) with { Goal = Camp with { Until = 2 } }).ToArray();
        npc.Pursue(options, _ => true, World());
        npc.AdvanceTo(2);
        Assert.Equal((null, "goal_expired"), (npc.Execution.Current, npc.Execution.Last!.Reason));
        var step = npc.Pursue(options, _ => true, World());
        Assert.Equal((PursuitStep.Idle, "goal_expired"), (step.Step, Why(step.Plan, "chop")));
    }

    [Theory]
    [InlineData("smooth", "take-axe chop chop light")]
    [InlineData("axe", "take-axe buy-wood light")]
    [InlineData("gift", "take-axe light")]
    [InlineData("alarm", "take-axe alarm chop chop light")]
    [InlineData("veto", "buy-wood light")]
    public void SavingAtEveryTickMatchesTheContinuousRun(string story, string expected)
    {
        string Run(bool save)
        {
            int tick = 0;
            var alarm = new Opportunity("alarm", "door", new Goal("daily", 0),
                _ => story == "alarm" && tick == 2 ? Evaluation.Allow(200, "ringing") : Evaluation.Block("quiet"), new ActionPolicy(Duration: 1));
            Opportunity[] options = [alarm, TakeAxe, DropAxe, Lasting(Chop, 2), Lasting(BuyWood, 3, 4), Light];
            bool Valid(Activity a) => story != "veto" || a.ActionId != "take-axe";
            var world = World();
            var npc = new NpcAgent("a", board: new WorkBoard());
            var done = new List<string>();
            var trace = new List<string>();
            bool broken = false;
            for (; tick <= 12; tick++)
            {
                npc.AdvanceTo(tick);
                if (story == "gift" && tick == 2) world["wood"] = 2;
                if (npc.Execution.Current is { Remaining: 0 } job)
                {
                    if (story == "axe" && job.ActionId == "chop" && !broken)
                    {
                        broken = npc.TryFail(npc.CurrentToken, "axe broke");
                        world["axe"] = 0;
                    }
                    else if (npc.TryComplete(npc.CurrentToken, Valid))
                    {
                        done.Add(job.ActionId);
                        if (job.ActionId != "alarm") Apply(world, options, job.ActionId);
                    }
                }
                var step = npc.Pursue(options, Valid, world);
                trace.Add($"{tick} {step.Step} {npc.Execution.Current} {npc.Execution.Suspended} {Route(step.Plan)} {string.Join(",", world)}");
                if (!save) continue;
                var state = System.Text.Json.JsonSerializer.Deserialize<AgentSnapshot>(System.Text.Json.JsonSerializer.Serialize(npc.Capture("inn")))!;
                Assert.Equal(2, state.Version);
                npc.Dispose();
                npc = NpcAgent.Restore("inn", "a", state, new WorkBoard());
            }
            trace.Add(System.Text.Json.JsonSerializer.Serialize(npc.Capture("inn")));
            npc.Dispose();
            Assert.Equal(expected, string.Join(" ", done));
            return string.Join("\n", trace);
        }
        var continuous = Run(false);
        Assert.Equal(continuous, Run(false));
        Assert.Equal(continuous, Run(true));
    }

    [Fact]
    public void IncompleteOrContradictoryPlansFailBeforeGameRulesRun()
    {
        using var npc = new NpcAgent("a");
        var ok = Do("ok", [], [new("warm", 1)]) with { Evaluate = _ => throw new FormatException() };
        Opportunity Aiming(Aim? aim) => ok with { Id = "bad", Goal = Camp with { Aim = aim } };
        foreach (var bad in new[]
        {
            ok with { Id = "bad", Step = null }, Aiming(null), Aiming(new([])), Aiming(new(null!)), Aiming(new([null!])), Aiming(new([new(" ")])),
            Aiming(new([new("warm", 2, 1)])), Aiming(new([new("warm")], Need: " ")), Aiming(new([new("warm")], MaxSteps: 0)),
            Aiming(new([new("warm")], MaxStates: 0)), Aiming(new([new("warm", 2)])), Aiming(new([new("warm")], MaxSteps: 5)),
            ok with { Id = "bad", Step = new(null!, []) }, ok with { Id = "bad", Step = new([], null!) }, ok with { Id = "bad", Step = new([], [null!]) },
            ok with { Id = "bad", Step = new([], [new("", 1)]) }, ok with { Id = "bad", Step = new([], [], 0) }
        })
        {
            Assert.Throws<ArgumentException>(() => npc.Decide([ok, bad], World()));
            Assert.Throws<ArgumentException>(() => npc.Pursue([ok, bad], _ => true, World()));
        }
        // 값이 같은 목표는 후보마다 따로 만들어도 된다.
        Assert.Throws<FormatException>(() => npc.Decide([ok, Aiming(new([new("warm")]))], World()));
        Assert.Empty(npc.Decide([Work]).Routes);
    }
}

// 약속을 지키거나 어긴 실제 결과가 이후의 협력, 거절, 화해를 바꾸는 경우와 바꾸지 않는 경우.
public sealed class RelationshipTests
{
    private static Opportunity Job(string id = "fetch", string target = "crate", int score = 30, int priority = 0) =>
        new(id, target, new Goal("day", priority), _ => Evaluation.Allow(score, "free"), new ActionPolicy(Duration: 1, Cooldown: 0));

    private static Opportunity AskFor(string partner, long duration = 0) => new("ask-" + partner, partner, new Goal("team", 0),
        _ => Evaluation.Allow(40, "could share"), new ActionPolicy(Duration: duration, Cooldown: 0)) { Partner = partner };

    private static readonly Opportunity Alone = Job("alone", "own-bench", 35);

    private static AgentSnapshot Copy(AgentSnapshot state) => System.Text.Json.JsonSerializer
        .Deserialize<AgentSnapshot>(System.Text.Json.JsonSerializer.Serialize(state))!;

    private static string Why(Plan? plan, string id) => plan!.Decision.Trace.Single(t => t.Id == id).Evaluation.Reason;

    private sealed class Crew : IDisposable
    {
        private readonly Dictionary<string, NpcAgent> _npcs = [];
        public WorkBoard Board { get; private set; } = new();
        public long LastId { get; set; }

        public Crew(params string[] ids) { foreach (var id in ids) _npcs.Add(id, new(id, board: Board)); }
        public NpcAgent this[string id] => _npcs[id];

        public Handoff Request(string from, string to, Opportunity job, params Opportunity[] others)
        {
            // 부탁하라는 것은 게임의 지시다. 받아들일지는 상대가 정한다.
            Assert.True(this[from].TryStart(this[from].Decide([AskFor(to)], request: "ask-" + to), _ => true));
            return this[from].Ask(this[from].CurrentToken, "ask-" + to, this[to], [job, .. others], job.Id, job.TargetId, _ => true);
        }

        public Deed End(string id, bool done)
        {
            foreach (var npc in _npcs.Values) npc.AdvanceTo(npc.Tick + 1);
            Assert.True(done ? this[id].TryComplete(this[id].CurrentToken, _ => true) : this[id].TryFail(this[id].CurrentToken, "dropped"));
            return this[id].LastDeed!;
        }

        public Deed Promised(string to, string by, bool done, Opportunity? job = null)
        {
            Assert.Equal(HandoffStatus.Accepted, Request(to, by, job ?? Job()).Status);
            return End(by, done);
        }

        public Deed Unasked(string by, bool done = true, Opportunity? job = null)
        {
            Assert.Equal(PursuitStep.Started, this[by].Pursue([job ?? Job()], _ => true).Step);
            return End(by, done);
        }

        public DeedEffect Tell(string observer, Deed deed, int importance = 45) => this[observer].ObserveDeed(++LastId, deed, importance);

        public string Save(string id) => System.Text.Json.JsonSerializer.Serialize(this[id].Capture("inn"));

        public void Reload()
        {
            var states = _npcs.Select(p => (p.Key, State: Copy(p.Value.Capture("inn")))).ToArray();
            Dispose();
            Board = new();
            foreach (var (id, state) in states) _npcs[id] = NpcAgent.Restore("inn", id, state, Board);
        }

        public void Dispose() { foreach (var npc in _npcs.Values) npc.Dispose(); }
    }

    private static Crew LetDown(int importance = 45)
    {
        var crew = new Crew("a", "b", "c");
        Assert.Equal(DeedEffect.Broken, crew.Tell("a", crew.Promised("a", "b", done: false), importance));
        return crew;
    }

    [Theory]
    [InlineData("p", "ask-p")]
    [InlineData("q", "ask-q")]
    [InlineData("neither", "alone")]
    public void TwoPartnersWithDifferentHistoriesAreTreatedDifferently(string reliable, string expected)
    {
        using var crew = new Crew("a", "p", "q");
        foreach (var partner in new[] { "p", "q", "p", "q" })
            Assert.Equal(partner == reliable ? DeedEffect.Kept : DeedEffect.Broken, crew.Tell("a", crew.Promised("a", partner, partner == reliable)));

        var plan = crew["a"].Pursue([Alone, AskFor("p"), AskFor("q")], _ => true).Plan!;
        Assert.Equal(expected, plan.Selected!.Id);
        foreach (var partner in new[] { "p", "q" })
        {
            Assert.Equal(partner == reliable ? "could share" : "conflict", Why(plan, "ask-" + partner));
            Assert.Equal(partner == reliable ? 100 : 0, crew["a"].Trust.Get(partner));
            // 한쪽의 경험은 상대의 마음에 새지 않는다.
            Assert.Equal((50, 0), (crew[partner].Trust.Get("a"), crew[partner].Bonds.Count));
        }
        if (reliable != "neither") Assert.Equal((40, 50), (plan.Scores[expected].Rule, plan.Scores[expected].Bond));
    }

    [Theory]
    [InlineData(0, "alone")]
    [InlineData(3, "ask-b")]
    public void TheSameBreachWeighsLessAfterAGoodPast(int kept, string expected)
    {
        using var crew = new Crew("a", "b");
        for (int i = 0; i < kept; i++) Assert.Equal(DeedEffect.Kept, crew.Tell("a", crew.Promised("a", "b", true), 20));
        crew.Tell("a", crew.Promised("a", "b", false));
        Assert.Single(crew["a"].Bonds[0].Open);
        Assert.Equal(expected, crew["a"].Decide([Alone, AskFor("b")]).Selected!.Id);
    }

    [Theory]
    [InlineData("b", 0, HandoffStatus.Refused)]
    [InlineData("b", 100, HandoffStatus.Accepted)]
    [InlineData("c", 0, HandoffStatus.Accepted)]
    [InlineData("b blocked", 100, HandoffStatus.Unavailable)]
    public void OnlyAPettyRequestFromTheOffenderIsRefused(string from, int priority, HandoffStatus expected)
    {
        using var crew = LetDown();
        var carry = Job("carry", "pots", 30, priority);
        if (from == "b blocked") carry = carry with { Evaluate = _ => Evaluation.Block("too heavy") };
        var weed = Job("weed", "bed", 20);
        var answer = crew.Request(from[..1], "a", carry, weed);
        Assert.Equal(expected, answer.Status);
        Assert.Equal(expected == HandoffStatus.Accepted ? "a" : null, crew.Board.OwnerOf("pots"));
        if (expected != HandoffStatus.Refused) return;

        var refusal = answer.Plan!.Decision.Trace.Single(t => t.Id == "carry").Evaluation;
        Assert.Equal(("conflict", "1"), (refusal.Reason, refusal.EvidenceId));
        // 거절한 쪽은 자기 일을, 부탁한 쪽은 그 일을 직접 한다. 같은 대상을 둘이 맡지 않는다.
        Assert.Equal("weed", crew["a"].Pursue([carry with { TargetId = "other-pots" }, weed], a => a.ActionId != "carry").Plan!.Selected!.Id);
        Assert.Equal(PursuitStep.Started, crew["b"].Pursue([carry], _ => true).Step);
        Assert.Equal(PursuitStep.Idle, crew["c"].Pursue([carry], _ => true).Step);
        Assert.Equal((50, 0), (crew["b"].Trust.Get("a"), crew["b"].Bonds.Count));
    }

    [Theory]
    [InlineData("player")]
    [InlineData(null)]
    public void AnOrderFromSomeoneElseIsNotAffectedByTheConflict(string? requester)
    {
        using var crew = LetDown();
        var plan = crew["a"].Decide([AskFor("b"), Alone], request: "ask-b", requester: requester);
        Assert.Equal((CommandResult.Accepted, "ask-b"), (plan.Decision.Command, plan.Selected!.Id));
        // 관계가 게임의 거부를 넘어서지는 않는다.
        Assert.False(crew["a"].TryStart(plan, _ => false));
    }

    [Theory]
    [InlineData("b", CommandResult.Refused, "weed")]
    [InlineData("c", CommandResult.Accepted, "carry")]
    [InlineData("player", CommandResult.Accepted, "carry")]
    [InlineData(null, CommandResult.Accepted, "carry")]
    public void TheSameJobIsRefusedOnlyWhenTheOffenderOrdersIt(string? requester, CommandResult expected, string started)
    {
        using var crew = LetDown();
        var plan = crew["a"].Decide([Job("carry", "pots"), Job("weed", "bed", 20)], request: "carry", requester: requester);
        var carry = plan.Decision.Trace.Single(t => t.Id == "carry").Evaluation;
        Assert.Equal((expected, started), (plan.Decision.Command, plan.Selected!.Id));
        Assert.Equal(expected == CommandResult.Refused ? ("conflict", "1") : ("free", null), (carry.Reason, carry.EvidenceId));
        Assert.True(crew["a"].TryStart(plan, _ => true));
        Assert.Equal((started, expected == CommandResult.Accepted ? "a" : null), (crew["a"].Execution.Current!.ActionId, crew.Board.OwnerOf("pots")));
        // 누가 시켰든 다툼 자체는 그대로다.
        Assert.Equal((5, 1), (crew["a"].Trust.Get("b"), crew["a"].Bonds[0].Open.Count));
    }

    [Theory]
    [InlineData("nothing")]
    [InlineData("apology")]
    [InlineData("claimed resolved")]
    [InlineData("another actor")]
    [InlineData("another action")]
    [InlineData("another target")]
    [InlineData("for a third")]
    [InlineData("before the breach")]
    [InlineData("tried and failed")]
    [InlineData("told to someone else")]
    public void OnlyTheMatchingDeedSettlesAConflict(string evidence)
    {
        using var crew = new Crew("a", "b", "c");
        var early = crew.Unasked("b");
        Assert.Equal(DeedEffect.Broken, crew.Tell("a", crew.Promised("a", "b", done: false)));
        var a = crew["a"];
        var bonds = System.Text.Json.JsonSerializer.Serialize(a.Bonds);
        var words = new Npc.Memory.Experience(crew.LastId + 1, a.Tick, "b", "sorry", 90, TargetId: "a");
        if (evidence == "apology") Assert.True(a.Observe(words));
        else if (evidence == "claimed resolved") Assert.Throws<ArgumentException>(() => a.Observe(words, resolves: 1));
        else if (evidence == "told to someone else") Assert.Equal(DeedEffect.None, crew.Tell("c", crew.Unasked("b")));
        else if (evidence != "nothing")
        {
            var deed = evidence switch
            {
                "another actor" => crew.Unasked("c"),
                "another action" => crew.Unasked("b", job: Job(id: "wash")),
                "another target" => crew.Unasked("b", job: Job(target: "barrel")),
                "for a third" => crew.Promised("c", "b", true),
                "tried and failed" => crew.Unasked("b", done: false),
                _ => early
            };
            var before = crew.Save("a");
            Assert.Equal(DeedEffect.None, crew.Tell("a", deed));
            Assert.Equal(before, crew.Save("a"));
        }
        Assert.Equal((bonds, 5), (System.Text.Json.JsonSerializer.Serialize(a.Bonds), a.Trust.Get("b")));
        var plan = a.Decide([Alone, AskFor("b")]);
        Assert.Equal(("alone", "conflict"), (plan.Selected!.Id, Why(plan, "ask-b")));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void ActuallyDoingTheJobRestoresCooperationOnce(bool asked, bool reload)
    {
        using var crew = LetDown();
        var deed = asked ? crew.Promised("a", "b", true) : crew.Unasked("b");
        Assert.Equal(DeedEffect.Repaired, crew.Tell("a", deed));
        Assert.Equal((50, 0), (crew["a"].Trust.Get("b"), crew["a"].Bonds[0].Open.Count));
        Assert.Equal(2, crew["a"].Journal.History.Single(row => row.Event.Id == 1).ResolvedBy);
        if (reload) crew.Reload();

        var before = crew.Save("a");
        Assert.Equal(DeedEffect.None, crew.Tell("a", deed));
        Assert.Equal(DeedEffect.None, crew["a"].ObserveDeed(1, deed, 45));
        Assert.Equal(before, crew.Save("a"));
        Assert.Equal("ask-b", crew["a"].Decide([Alone, AskFor("b")]).Selected!.Id);
        // 화해한 상대의 부탁도 다시 들어준다.
        Assert.Equal(HandoffStatus.Accepted, crew.Request("b", "a", Job("carry", "pots")).Status);
    }

    [Fact]
    public void OneDeedSettlesOnlyTheOldestOfTwoBreaches()
    {
        using var crew = LetDown(20);
        crew.Tell("a", crew.Promised("a", "b", false), 25);
        Assert.Equal(new[] { new Conflict(1, "fetch", "crate", 20), new Conflict(2, "fetch", "crate", 25) }, crew["a"].Bonds[0].Open);
        Assert.Equal(DeedEffect.Repaired, crew.Tell("a", crew.Unasked("b")));
        Assert.Equal((2L, 25), (Assert.Single(crew["a"].Bonds[0].Open).EventId, crew["a"].Trust.Get("b")));
        Assert.Equal(DeedEffect.Repaired, crew.Tell("a", crew.Unasked("b")));
        Assert.Equal((0, 50), (crew["a"].Bonds[0].Open.Count, crew["a"].Trust.Get("b")));
        Assert.Equal(DeedEffect.None, crew.Tell("a", crew.Unasked("b")));
    }

    [Fact]
    public void RepairReturnsOnlyTheTrustThatWasLostEvenAfterTheEventIsForgotten()
    {
        using var crew = new Crew("a", "b");
        crew["a"].Observe(new(++crew.LastId, 0, "b", "insult", 10, TargetId: "a"), trustDelta: -40);
        crew.Tell("a", crew.Promised("a", "b", false));
        Assert.Equal((0, 10), (crew["a"].Trust.Get("b"), crew["a"].Bonds[0].Open[0].Cost));
        for (int i = 0; i < 70; i++) crew["a"].Observe(new(++crew.LastId, crew["a"].Tick, "crowd", "news", 80));
        Assert.DoesNotContain(crew["a"].Journal.History, row => row.Event.Id == 2);
        crew.Reload();
        Assert.Single(crew["a"].Bonds[0].Open);
        Assert.Equal(DeedEffect.Repaired, crew.Tell("a", crew.Unasked("b")));
        Assert.Equal((10, 0), (crew["a"].Trust.Get("b"), crew["a"].Bonds[0].Open.Count));
    }

    [Fact]
    public void AConflictStopsRunningCooperationAndOpensAnotherRoute()
    {
        using var crew = new Crew("a", "b");
        var a = crew["a"];
        var tidy = new Goal("tidy", 0) { Aim = new([new("tidy")]) };
        Opportunity[] steps = [
            Job("together", "hall", 10) with { Goal = tidy, Partner = "b", Step = new([], [new("tidy", 1)]) },
            Job("solo", "broom", 10) with { Goal = tidy, Step = new([], [new("tidy", 1)], 3) }
        ];
        var facts = new Dictionary<string, int> { ["tidy"] = 0 };
        Assert.Equal("together", a.Decide(steps, facts).Selected!.Id);

        Assert.Equal(HandoffStatus.Accepted, crew.Request("a", "b", Job()).Status);
        Assert.Equal("ask-b", a.Pursue([Alone, AskFor("b", 3)], _ => true).Plan!.Selected!.Id);
        crew.Tell("a", crew.End("b", false));
        Assert.Equal("alone", a.Pursue([Alone, AskFor("b", 3)], _ => true).Plan!.Selected!.Id);
        Assert.Equal(("ask-b", EndStatus.Cancelled, "conflict"), (a.Execution.Last!.ActionId, a.Execution.Last.Status, a.Execution.Last.Reason));
        Assert.Null(crew.Board.OwnerOf("b"));

        a.Stop();
        var plan = a.Decide(steps, facts);
        Assert.Equal(("solo", "conflict", "solo"), (plan.Selected!.Id, Why(plan, "together"), Assert.Single(plan.Routes["tidy"])));
    }

    [Fact]
    public void SavingAtEveryStepOfAConflictChangesNothing()
    {
        string Run(bool save)
        {
            using var crew = new Crew("a", "b", "c");
            var trace = new List<string>();
            void Step(string what)
            {
                if (save) crew.Reload();
                trace.Add(what + " " + crew["a"].Decide([Alone, AskFor("b")]).Selected!.Id);
                trace.AddRange(new[] { "a", "b", "c" }.Select(crew.Save));
                if (save) crew.Reload();
            }
            void Act(bool asked, bool done)
            {
                if (asked) Assert.Equal(HandoffStatus.Accepted, crew.Request("a", "b", Job()).Status);
                else crew["b"].Pursue([Job()], _ => true);
                if (save) crew.Reload();
                Step(crew.Tell("a", crew.End("b", done), 45).ToString());
            }
            Act(true, true);
            Act(true, false);
            Act(true, false);
            Step(crew.Request("b", "a", Job("carry", "pots")).Status.ToString());
            Act(false, false);
            Act(false, true);
            Act(false, true);
            return string.Join("\n", trace);
        }
        var continuous = Run(false);
        Assert.Equal(["Kept ask-b", "Broken ask-b", "Broken alone", "Refused alone", "None alone", "Repaired ask-b", "Repaired ask-b"],
            continuous.Split('\n').Where(line => !line.StartsWith('{')));
        Assert.Equal(continuous, Run(true));
    }

    [Fact]
    public void CorruptBondsAreRejected()
    {
        using var crew = LetDown();
        var state = crew["a"].Capture("inn");
        Assert.Equal(3, state.Version);
        var bond = state.Bonds![0];
        var open = bond.Open[0];
        AgentSnapshot With(params Bond[] bonds) => state with { Bonds = bonds };
        foreach (var bad in new[]
        {
            state with { Version = 2 }, state with { Bonds = null }, With(), With(null!), With(bond, bond), With(bond with { PartnerId = " " }),
            With(bond with { PartnerId = "a" }), With(bond with { PartnerId = "c" }), With(bond with { LastDeed = 0 }), With(bond with { Open = null! }),
            With(bond with { Open = [null!] }), With(bond with { Open = [open, open] }), With(bond with { Open = [open with { EventId = 0 }] }),
            With(bond with { Open = [open with { EventId = 2 }] }), With(bond with { Open = [open with { Cost = 101 }] }),
            With(bond with { Open = [open with { ActionId = "" }] }), With(bond with { Open = [open with { TargetId = " " }] }),
            state with { Trust = new() }
        })
            Assert.Throws<InvalidDataException>(() => NpcAgent.Restore("inn", "a", bad));
        using var ok = NpcAgent.Restore("inn", "a", Copy(state));
        Assert.Equal(open, ok.Bonds[0].Open[0]);
    }

    [Fact]
    public void NothingChangesUntilADeedIsObserved()
    {
        using var crew = new Crew("a", "b");
        var plan = crew["a"].Decide([Alone, AskFor("b")]);
        Assert.Equal(("ask-b", 40, 0), (plan.Selected!.Id, plan.Decision.Trace.Single(t => t.Id == "ask-b").Evaluation.Score, plan.Scores["ask-b"].Bond));
        var broken = crew.Promised("a", "b", false);
        Assert.Equal((2, 50), (crew["a"].Capture("inn").Version, crew["a"].Trust.Get("b")));
        Assert.Null(crew["a"].Capture("inn").Bonds);
        // 스스로 한 일의 평가와 아직 일어나지 않은 일의 관찰은 받지 않는다.
        Assert.Equal(DeedEffect.None, crew["b"].ObserveDeed(1, broken, 45));
        using var behind = new NpcAgent("late");
        Assert.Throws<ArgumentException>(() => behind.ObserveDeed(1, broken, 45));
        Assert.Throws<ArgumentOutOfRangeException>(() => crew["a"].ObserveDeed(1, broken, 0));
        Assert.Throws<ArgumentException>(() => crew["a"].Decide([Alone with { Partner = " " }]));
    }
}

// 직접 겪은 결과가 사건을 잊은 뒤에도 같은 상황의 선택을 바꾸는 경우와 아무것도 배우지 않는 경우.
public sealed class LearningTests
{
    private static Opportunity Job(string id, int score, string? teaches = null, int retries = 0) => new(id, id, new Goal("day", 0),
        _ => Evaluation.Allow(score, "free"), new ActionPolicy(Duration: 1, Cooldown: 0, MaxRetries: retries) { Teaches = teaches });

    private static readonly Opportunity Risky = Job("risky", 50, "risky:rain");
    private static readonly Opportunity Safe = Job("safe", 30);
    private static readonly Opportunity[] Both = [Risky, Safe];

    private static string Save(NpcAgent npc) => System.Text.Json.JsonSerializer.Serialize(npc.Capture("inn"));

    private static NpcAgent Load(string json, WorkBoard? board = null) =>
        NpcAgent.Restore("inn", "a", System.Text.Json.JsonSerializer.Deserialize<AgentSnapshot>(json)!, board);

    private static NpcAgent Reload(NpcAgent npc)
    {
        var json = Save(npc);
        npc.Dispose();
        return Load(json);
    }

    // 게임이 시킨 일 하나를 끝낸다. 결과를 배우는 것은 별도다.
    private static Deed Finish(NpcAgent npc, Opportunity job, bool works = true)
    {
        Assert.True(npc.TryStart(npc.Decide([job], request: job.Id), _ => true));
        npc.AdvanceTo(npc.Tick + 1);
        Assert.True(works ? npc.TryComplete(npc.CurrentToken, _ => true) : npc.TryFail(npc.CurrentToken, "slipped"));
        return npc.LastDeed!;
    }

    private static int Live(NpcAgent npc, int result, Opportunity? job = null, bool works = true)
    {
        Assert.True(npc.LearnFrom(Finish(npc, job ?? Risky, works), result));
        return npc.Lessons.Single(l => l.Key == (job ?? Risky).Policy!.Teaches).Level;
    }

    [Theory]
    [InlineData(0, "risky", 0, false)]
    [InlineData(60, "risky", 27, false)]
    [InlineData(-60, "safe", -27, false)]
    [InlineData(-60, "safe", -27, true)]
    public void AForgottenOutcomeStillDecidesTheSameSituationMuchLater(int result, string expected, int level, bool reload)
    {
        var npc = new NpcAgent("a");
        if (result != 0) { Live(npc, result); Live(npc, result); }
        else { Finish(npc, Risky); Finish(npc, Risky); }
        npc.Observe(new(1, npc.Tick, "weather", "what-happened", 40));
        for (int id = 2; id <= 71; id++) npc.Observe(new(id, npc.Tick, "crowd", "news", 80));
        npc.AdvanceTo(10_000);
        if (reload) npc = Reload(npc);
        Assert.DoesNotContain(npc.Journal.History, row => row.Event.Kind == "what-happened");

        var plan = npc.Decide(Both);
        Assert.Equal((expected, level, 0), (plan.Selected!.Id, plan.Scores["risky"].Lesson, plan.Scores["safe"].Lesson));
        Assert.Equal(50 + level, plan.Decision.Trace.Single(t => t.Id == "risky").Evaluation.Score);
        npc.Dispose();
    }

    [Fact]
    public void TheTimedLearnCallKeepsFading()
    {
        using var npc = new NpcAgent("a");
        var keyed = Risky with { ExperienceKey = "rain" };
        Assert.True(npc.Learn(1, "rain", -27, 100));
        Assert.Equal(("safe", -27, 0), (npc.Decide([keyed, Safe]).Selected!.Id, npc.Decide([keyed, Safe]).Scores["risky"].Learned, npc.Lessons.Count));
        Assert.Equal(2, npc.Capture("inn").Version);
        npc.AdvanceTo(10_000);
        Assert.Equal(("risky", 0), (npc.Decide([keyed, Safe]).Selected!.Id, npc.Decide([keyed, Safe]).Scores["risky"].Learned));
    }

    [Fact]
    public void ContraryEvidenceWinsQuicklyAndLevelsStayBounded()
    {
        using var npc = new NpcAgent("a");
        Assert.Equal([15, 27, 36, 42, 47, 51, 54, 56, 57, 58, 59, 60], Enumerable.Range(0, 12).Select(_ => Live(npc, 60)));
        Assert.Equal([30, 7, -10], Enumerable.Range(0, 3).Select(_ => Live(npc, -60)));

        // 같은 증거라도 나중 것이 더 무겁다.
        using var soured = new NpcAgent("b");
        using var improved = new NpcAgent("c");
        foreach (int result in new[] { 60, 60, 60, -60, -60, -60 }) { Live(soured, result); Live(improved, -result); }
        Assert.Equal((-20, 20), (soured.Lessons[0].Level, improved.Lessons[0].Level));

        using var extreme = new NpcAgent("d");
        var up = Enumerable.Range(0, 40).Select(_ => Live(extreme, 100)).ToArray();
        var down = Enumerable.Range(0, 60).Select(_ => Live(extreme, -100)).ToArray();
        Assert.Equal((100, -100), (up[^1], down[^1]));
        Assert.All(up.Concat(down), level => Assert.InRange(level, -100, 100));
    }

    [Theory]
    [InlineData("someone else's")]
    [InlineData("older")]
    [InlineData("twice")]
    [InlineData("before the load")]
    [InlineData("next job running")]
    [InlineData("next job retrying")]
    [InlineData("cancelled")]
    [InlineData("expired")]
    [InlineData("vetoed at the end")]
    [InlineData("vetoed on resume")]
    [InlineData("failed but praised")]
    [InlineData("teaches nothing")]
    public void OnlyAFreshOwnFinishedOutcomeTeaches(string what)
    {
        var npc = new NpcAgent("a");
        using var other = new NpcAgent("b");
        var deed = Finish(npc, Risky);
        int result = 60;
        void Begin(Opportunity job) => Assert.True(npc.TryStart(npc.Decide([job], request: job.Id), _ => true));
        switch (what)
        {
            case "someone else's": deed = Finish(other, Risky); break;
            case "older": Finish(npc, Safe); break;
            case "twice": Assert.True(npc.LearnFrom(deed, result)); break;
            case "before the load": npc = Reload(npc); Assert.Null(npc.LastDeed); break;
            case "next job running": Begin(Risky); break;
            case "next job retrying":
                Begin(Job("risky", 50, "risky:rain", retries: 1));
                npc.AdvanceTo(npc.Tick + 1);
                Assert.True(npc.TryFail(npc.CurrentToken, "slipped"));
                Assert.Same(deed, npc.LastDeed);
                break;
            case "cancelled": Begin(Risky); Assert.True(npc.TryCancel(npc.CurrentToken)); break;
            case "expired": Begin(Risky with { Goal = new Goal("day", 0, Until: npc.Tick + 1) }); npc.AdvanceTo(npc.Tick + 1); break;
            case "vetoed at the end": Begin(Risky); npc.AdvanceTo(npc.Tick + 1); Assert.False(npc.TryComplete(npc.CurrentToken, _ => false)); break;
            case "vetoed on resume": Begin(Risky); npc.TryPause(npc.CurrentToken); Assert.False(npc.TryResume(npc.SuspendedToken, _ => false)); break;
            case "failed but praised": deed = Finish(npc, Risky, works: false); break;
            case "teaches nothing": deed = Finish(npc, Safe); break;
        }
        if (what is "cancelled" or "expired" || what.StartsWith("vetoed"))
        {
            Assert.NotSame(deed, npc.LastDeed);
            deed = npc.LastDeed!;
            Assert.Equal("risky:rain", deed.Teaches);
            Assert.False(npc.LearnFrom(deed, -60));
        }
        var before = Save(npc);
        Assert.False(npc.LearnFrom(deed, result));
        Assert.Equal(before, Save(npc));
        Assert.Equal(what == "twice" ? 1 : 0, npc.Lessons.Count);
        Assert.Empty(other.Lessons);
        npc.Dispose();
    }

    [Theory]
    [InlineData(true, 60, 15)]
    [InlineData(false, -60, -15)]
    public void ARetriedJobTeachesOnlyItsFinalOutcome(bool works, int result, int expected)
    {
        using var npc = new NpcAgent("a");
        Assert.True(npc.TryStart(npc.Decide([Job("risky", 50, "risky:rain", retries: 1)]), _ => true));
        npc.AdvanceTo(1);
        Assert.True(npc.TryFail(npc.CurrentToken, "slipped"));
        Assert.Null(npc.LastDeed);
        npc.AdvanceTo(2);
        Assert.True(npc.TryRetry(npc.CurrentToken, _ => true));
        npc.AdvanceTo(3);
        Assert.True(works ? npc.TryComplete(npc.CurrentToken, _ => true) : npc.TryFail(npc.CurrentToken, "slipped"));
        Assert.True(npc.LearnFrom(npc.LastDeed!, result));
        Assert.False(npc.LearnFrom(npc.LastDeed!, result));
        Assert.Equal(new Lesson("risky:rain", expected, 3), Assert.Single(npc.Lessons));
    }

    // 게임의 거부와 실제 실패는 사유의 글자가 아니라 어떻게 끝났는지로 구별한다.
    [Theory]
    [InlineData("complete", 0)]
    [InlineData("approve", 0)]
    [InlineData("resume", 0)]
    [InlineData("retry", 0)]
    [InlineData("fail", -15)]
    [InlineData("fail after a veto", -15)]
    public void OnlyARealFailureTeachesWhateverItsReasonSays(string how, int level)
    {
        using var npc = new NpcAgent("a");
        void Begin(int retries = 0, bool consent = false) => Assert.True(npc.TryStart(npc.Decide([Risky with
            { Policy = new ActionPolicy(1, 0, retries, NeedsConsent: consent) { Teaches = "risky:rain" } }]), _ => true));
        switch (how)
        {
            case "complete": Begin(); npc.AdvanceTo(1); Assert.False(npc.TryComplete(npc.CurrentToken, _ => false)); break;
            case "approve": Begin(consent: true); Assert.False(npc.TryApprove(npc.CurrentToken, _ => false)); break;
            case "resume": Begin(); Assert.True(npc.TryPause(npc.CurrentToken)); Assert.False(npc.TryResume(npc.SuspendedToken, _ => false)); break;
            case "retry":
                Begin(retries: 1);
                Assert.True(npc.TryFail(npc.CurrentToken, "target_unavailable"));
                npc.AdvanceTo(1);
                Assert.False(npc.TryRetry(npc.CurrentToken, _ => false));
                break;
            case "fail after a veto":
                Begin();
                npc.AdvanceTo(1);
                Assert.False(npc.TryComplete(npc.CurrentToken, _ => false));
                goto default;
            default: Begin(); Assert.True(npc.TryFail(npc.CurrentToken, "target_unavailable")); break;
        }
        Assert.Equal((EndStatus.Failed, "target_unavailable"), (npc.LastDeed!.Status, npc.LastDeed.Reason));
        Assert.False(npc.LearnFrom(npc.LastDeed, 60));
        Assert.Equal(level != 0, npc.LearnFrom(npc.LastDeed, -60));
        Assert.Equal(level, npc.Lessons.Sum(l => l.Level));
    }

    [Fact]
    public void AMildFailureDoesNotCountAsImprovement()
    {
        using var npc = new NpcAgent("a");
        for (int i = 0; i < 3; i++) Live(npc, -60);
        Assert.Equal(-36, Live(npc, -10, works: false));
        Assert.Equal(-29, Live(npc, -10));
        Assert.Throws<ArgumentOutOfRangeException>(() => npc.LearnFrom(npc.LastDeed!, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => npc.LearnFrom(npc.LastDeed!, 101));
        Assert.Throws<ArgumentException>(() => npc.TryStart(npc.Decide([Job("risky", 1, " ")]), _ => true));
    }

    [Fact]
    public void AnotherSituationIsNotAffected()
    {
        using var npc = new NpcAgent("a");
        Live(npc, -60);
        Live(npc, -60);
        var sunny = npc.Decide([Risky with { Policy = Risky.Policy! with { Teaches = "risky:sun" } }, Safe]);
        Assert.Equal(("risky", 0), (sunny.Selected!.Id, sunny.Scores["risky"].Lesson));
        Assert.Equal("safe", npc.Decide(Both).Selected!.Id);
        // 다른 행동이라도 같은 상황으로 묶으면 경험을 함께 쓴다.
        Assert.Equal(-27, npc.Decide([Job("other", 50, "risky:rain")]).Scores["other"].Lesson);
    }

    [Fact]
    public void TheGameKeepsTheLastWord()
    {
        var board = new WorkBoard();
        using var fond = new NpcAgent("a", board: board);
        for (int i = 0; i < 10; i++) Live(fond, 100);
        Assert.Equal("safe", fond.Decide([Risky with { Evaluate = _ => Evaluation.Block("shut") }, Safe]).Selected!.Id);
        var refused = fond.Decide([Risky with { Evaluate = _ => Evaluation.Refuse("unsafe") }, Safe], request: "risky", requester: "player");
        Assert.Equal((CommandResult.Refused, "safe"), (refused.Decision.Command, refused.Selected!.Id));
        using (board.TryReserve("risky", "player")) Assert.Equal("safe", fond.Decide(Both).Selected!.Id);
        Assert.Equal("risky", fond.Decide(Both).Selected!.Id);
        fond.Pursue(Both, job => job.ActionId != "risky");
        Assert.Equal("safe", fond.Execution.Current!.ActionId);

        using var burned = new NpcAgent("b");
        for (int i = 0; i < 10; i++) Live(burned, -100);
        Assert.Equal("safe", burned.Decide(Both).Selected!.Id);
        var order = burned.Decide(Both, request: "risky", requester: "player");
        Assert.Equal((CommandResult.Accepted, "risky"), (order.Decision.Command, order.Selected!.Id));
        Assert.True(burned.TryStart(order, _ => true));
    }

    [Theory]
    [InlineData(false, "free")]
    [InlineData(true, "no_motive")]
    public void ABadExperienceCanStopAnUnaskedIntervention(bool burned, string expected)
    {
        using var npc = new NpcAgent("a");
        if (burned) Live(npc, -60);
        npc.AdvanceTo(5);
        npc.Observe(new(1, 5, "guest", "stumbled", 10));
        var help = Job("help", 0, "risky:rain") with { Incident = new Incident(1, Within: 10) };
        Assert.Equal(expected, npc.Pursue([help], _ => true).Plan!.Decision.Trace[0].Evaluation.Reason);
        Assert.Equal(!burned, npc.Execution.Current != null);
    }

    [Fact]
    public void OnlyTheMostRecentlyUsedLessonsAreKept()
    {
        using var npc = new NpcAgent("a");
        string Key(int i) => "place:" + i.ToString("00");
        for (int i = 0; i < 60; i++) Live(npc, -60, Job("go", 1, Key(i)));
        Live(npc, -60, Job("go", 1, Key(0)));
        for (int i = 60; i < 70; i++) Live(npc, -60, Job("go", 1, Key(i)));
        Assert.Equal(new[] { 0 }.Concat(Enumerable.Range(7, 63)).Select(Key), npc.Lessons.Select(l => l.Key));
        Assert.Equal(-27, npc.Lessons[0].Level);
        using var loaded = Load(Save(npc));
        Assert.Equal(npc.Lessons, loaded.Lessons);
    }

    [Fact]
    public void APlanMadeBeforeLearningCannotBeStarted()
    {
        using var npc = new NpcAgent("a");
        var deed = Finish(npc, Risky);
        var plan = npc.Decide(Both);
        Assert.True(npc.LearnFrom(deed, -60));
        Assert.False(npc.TryStart(plan, _ => true));
        Assert.True(npc.TryStart(npc.Decide(Both), _ => true));
    }

    [Fact]
    public void SavingAtEveryStepChangesNothing()
    {
        string Run(bool save)
        {
            var npc = new NpcAgent("a");
            var trace = new List<string>();
            void Step()
            {
                if (save) npc = Reload(npc);
                trace.Add(Save(npc));
            }
            // 바깥 결과는 NPC의 선택과 무관하게 정해 둔다. 비가 그치면 위험한 길도 괜찮아진다.
            for (int day = 0; day < 12; day++)
            {
                bool blocked = day == 6;
                npc.Pursue(blocked ? [Risky] : Both, _ => true);
                var job = npc.Execution.Current!.ActionId;
                trace.Add("pick " + job);
                Step();
                Assert.Equal(job == "risky" ? 3 : npc.Lessons.Count > 0 ? 3 : 2, npc.Capture("inn").Version);
                npc.AdvanceTo(npc.Tick + 1);
                Step();
                Assert.True(day == 0 ? npc.TryFail(npc.CurrentToken, "slipped") : npc.TryComplete(npc.CurrentToken, _ => true));
                Assert.Equal(job == "risky", npc.LearnFrom(npc.LastDeed!, day < 5 ? -60 : 60));
                Step();
                npc.AdvanceTo(npc.Tick + 100);
                Step();
            }
            npc.Dispose();
            return string.Join("\n", trace);
        }
        var continuous = Run(false);
        Assert.Equal("risky risky safe safe safe safe risky risky risky risky risky risky",
            string.Join(" ", continuous.Split('\n').Where(line => line.StartsWith("pick ")).Select(line => line[5..])));
        Assert.Equal(continuous, Run(true));
    }

    [Fact]
    public void CorruptLessonsAreRejectedAndOlderSavesLoadUnchanged()
    {
        using var npc = new NpcAgent("a");
        using (var working = new NpcAgent("a"))
        {
            Assert.Equal(PursuitStep.Started, working.Pursue([Safe], _ => true).Step);
            var plain = Save(working);
            Assert.Equal((2, null), (working.Capture("inn").Version, working.Capture("inn").Lessons));
            // 단일 DLL은 빈 값을 null로 적는다. 이전 저장에는 두 이름이 아예 없다.
            var before = plain.Replace(",\"Lessons\":null", "").Replace(",\"Teaches\":null", "");
            Assert.DoesNotContain("Lessons", before);
            Assert.DoesNotContain("Teaches", before);
            using var old = Load(before);
            Assert.Empty(old.Lessons);
            Assert.Equal(plain, Save(old));
        }
        Live(npc, 60);
        var state = npc.Capture("inn");
        Assert.Equal(3, state.Version);
        var lesson = state.Lessons![0];
        AgentSnapshot With(params Lesson[] lessons) => state with { Lessons = lessons };
        foreach (var bad in new[]
        {
            state with { Version = 2 }, state with { Lessons = null }, With(), With(null!), With(lesson, lesson), With(lesson with { Key = " " }),
            With(lesson with { Level = 101 }), With(lesson with { Level = -101 }), With(lesson with { LearnedAt = -1 }), With(lesson with { LearnedAt = 2 }),
            With(Enumerable.Range(0, 65).Select(i => lesson with { Key = "k" + i }).ToArray())
        })
            Assert.Throws<InvalidDataException>(() => NpcAgent.Restore("inn", "a", bad));
        using var ok = Load(Save(npc));
        Assert.Equal(lesson, Assert.Single(ok.Lessons));
    }

    private static void Begin(NpcAgent npc, Opportunity job) =>
        Assert.True(npc.TryStart(npc.Decide([job], request: job.Id), _ => true));

    // 늦게 온 결과는 그사이 시작한 일의 결과일 수 있다. 그 일을 다시 멈춰 두어도 마찬가지다.
    [Theory]
    [InlineData("started and paused")]
    [InlineData("started, paused and saved")]
    [InlineData("resumed and paused")]
    public void AnOutcomeReportedAfterAnotherJobBeganTeachesNothing(string what)
    {
        var npc = new NpcAgent("a");
        bool resumed = what == "resumed and paused";
        if (resumed) { Begin(npc, Safe); Assert.True(npc.TryPause(npc.CurrentToken)); }
        var deed = Finish(npc, Risky);
        if (resumed) Assert.True(npc.TryResume(npc.SuspendedToken, _ => true));
        else Begin(npc, Safe);
        Assert.True(npc.TryPause(npc.CurrentToken));
        Assert.Same(deed, npc.LastDeed);
        if (what == "started, paused and saved") npc = Reload(npc);
        Assert.Null(npc.Execution.Current);
        Assert.Equal("safe", npc.Execution.Suspended!.ActionId);

        var before = Save(npc);
        Assert.False(npc.LearnFrom(deed, 60));
        Assert.False(npc.LearnFrom(deed, -60));
        Assert.Equal(before, Save(npc));
        npc.Stop();
        Assert.False(npc.LearnFrom(deed, 60));
        Assert.Equal(15, Live(npc, 60));
        npc.Dispose();
    }

    [Fact]
    public void AnOlderPausedJobDoesNotSpoilAFreshOutcome()
    {
        string Run(bool save)
        {
            var npc = new NpcAgent("a");
            Begin(npc, Job("guard", 10) with { Policy = new ActionPolicy(Duration: 3, Cooldown: 0) });
            npc.AdvanceTo(1);
            Assert.True(npc.TryPause(npc.CurrentToken));
            if (save) npc = Reload(npc);
            var deed = Finish(npc, Risky);
            Assert.True(npc.LearnFrom(deed, 60));
            Assert.False(npc.LearnFrom(deed, 60));
            Assert.Equal((15, 2L), (Assert.Single(npc.Lessons).Level, npc.Execution.Suspended!.Remaining));
            var saved = Save(npc);
            if (save) npc = Reload(npc);
            Assert.True(npc.TryResume(npc.SuspendedToken, _ => true));
            npc.AdvanceTo(4);
            var token = npc.CurrentToken;
            Assert.True(npc.TryComplete(token, _ => true));
            Assert.False(npc.TryComplete(token, _ => true));
            Assert.False(npc.LearnFrom(npc.LastDeed!, 60));
            Assert.False(npc.LearnFrom(deed, 60));
            saved += Save(npc);
            npc.Dispose();
            return saved;
        }
        Assert.Equal(Run(false), Run(true));
    }

    [Theory]
    [InlineData("vetoed start")]
    [InlineData("old plan")]
    [InlineData("wrong token")]
    [InlineData("reserved target")]
    public void AJobThatDidNotBeginLeavesTheOutcomeUsable(string what)
    {
        var board = new WorkBoard();
        using var npc = new NpcAgent("a", board: board);
        if (what is "wrong token" or "reserved target") { Begin(npc, Safe); Assert.True(npc.TryPause(npc.CurrentToken)); }
        var old = npc.Decide([Safe]);
        var deed = Finish(npc, Risky);
        using (what == "reserved target" ? board.TryReserve("safe", "player") : null)
            Assert.False(what switch
            {
                "vetoed start" => npc.TryStart(npc.Decide([Safe]), _ => false),
                "old plan" => npc.TryStart(old, _ => true),
                "wrong token" => npc.TryResume(Guid.NewGuid(), _ => true),
                _ => npc.TryResume(npc.SuspendedToken, _ => true)
            });
        Assert.True(npc.LearnFrom(deed, 60));
        Assert.Equal(15, Assert.Single(npc.Lessons).Level);
    }

    // b가 45만큼 어긴 뒤라 b의 부탁은 45를 넘어야 들어준다. 경험은 어느 쪽으로도 그 문턱을 옮기지 않는다.
    [Theory]
    [InlineData(46, "b", 0, 0, CommandResult.Accepted, "free")]
    [InlineData(46, "b", -60, 1, CommandResult.Accepted, "free")]
    [InlineData(46, "b", -100, 10, CommandResult.Accepted, "free")]
    [InlineData(46, "b", 60, 1, CommandResult.Accepted, "free")]
    [InlineData(45, "b", 0, 0, CommandResult.Refused, "conflict")]
    [InlineData(45, "b", -60, 1, CommandResult.Refused, "conflict")]
    [InlineData(45, "b", -100, 10, CommandResult.Refused, "conflict")]
    [InlineData(45, "b", 60, 1, CommandResult.Refused, "conflict")]
    [InlineData(30, "c", -100, 10, CommandResult.Accepted, "free")]
    [InlineData(30, "player", -100, 10, CommandResult.Accepted, "free")]
    [InlineData(30, null, -100, 10, CommandResult.Accepted, "free")]
    [InlineData(46, "b", -60, 1, CommandResult.Unavailable, "shut")]
    [InlineData(46, "b", -60, 1, CommandResult.Refused, "unsafe")]
    public void ExperienceNeverDecidesWhetherAnOrderIsFollowed(int score, string? requester, int result, int times, CommandResult expected, string reason)
    {
        foreach (bool save in new[] { false, true })
        {
            var npc = new NpcAgent("a");
            using var b = new NpcAgent("b");
            Assert.True(b.TryStart(b.Decide([Job("fetch", 30)], request: "fetch", requester: "a"), _ => true));
            Assert.True(b.TryFail(b.CurrentToken, "dropped"));
            Assert.Equal(DeedEffect.Broken, npc.ObserveDeed(1, b.LastDeed!, 45));
            for (int i = 0; i < times; i++) Live(npc, result);
            int level = npc.Lessons.Count == 0 ? 0 : npc.Lessons[0].Level;
            if (save) npc = Reload(npc);

            var carry = Job("carry", score, "risky:rain");
            if (reason == "shut") carry = carry with { Evaluate = _ => Evaluation.Block("shut") };
            if (reason == "unsafe") carry = carry with { Evaluate = _ => Evaluation.Refuse("unsafe") };
            var plan = npc.Decide([carry, Job("weed", 20)], request: "carry", requester: requester);
            var row = plan.Decision.Trace.Single(t => t.Id == "carry").Evaluation;
            Assert.Equal((expected, reason, reason == "conflict" ? "1" : null), (plan.Decision.Command, row.Reason, row.EvidenceId));
            Assert.Equal(expected == CommandResult.Accepted ? "carry" : "weed", plan.Selected!.Id);
            if (expected == CommandResult.Accepted) Assert.Equal(level, plan.Scores["carry"].Lesson);
            Assert.True(npc.TryStart(plan, _ => true));
            Assert.Equal((5, 1), (npc.Trust.Get("b"), npc.Bonds[0].Open.Count));
            npc.Dispose();
        }
    }

    [Theory]
    [InlineData(0, -60, CommandResult.Accepted, "free")]
    [InlineData(-10, 60, CommandResult.Unavailable, "no_motive")]
    public void ExperienceNeverDecidesWhetherAnOrderedInterventionIsFollowed(int score, int result, CommandResult expected, string reason)
    {
        foreach (bool save in new[] { false, true })
        {
            var npc = new NpcAgent("a");
            Live(npc, result);
            npc.Observe(new(1, npc.Tick, "guest", "stumbled", 10));
            if (save) npc = Reload(npc);
            var help = Job("help", score, "risky:rain") with { Incident = new Incident(1, Within: 10) };
            var plan = npc.Decide([help], request: "help", requester: "player");
            Assert.Equal((expected, reason), (plan.Decision.Command, plan.Decision.Reason));
            Assert.Equal(expected == CommandResult.Accepted, npc.TryStart(plan, _ => true));
            npc.Dispose();
        }
    }
}

public sealed class DriverTests
{
    private static Opportunity Job(string id, int score, long duration = 1, long cooldown = 0, int retries = 0) => new(id, id, new Goal("day", 0),
        _ => Evaluation.Allow(score, "free"), new ActionPolicy(duration, cooldown, retries) { Serves = new Relief("food", 80), Teaches = id });

    private static readonly Opportunity Other = Job("other", 5) with { Policy = new ActionPolicy(1, 0) };

    private sealed class World(params Opportunity[] options) : INpcWorld
    {
        public Func<NpcAgent, IReadOnlyList<Opportunity>> Offer = _ => options;
        public Func<NpcAgent, Activity, bool> May = (_, _) => true;
        public Func<NpcAgent, Deed, int> Effect = (_, _) => 0;
        public Func<IReadOnlyDictionary<string, int>?> Known = () => null;
        public List<string> Log { get; } = [];

        public IReadOnlyList<Opportunity> Options(NpcAgent npc) => Offer(npc);
        public IReadOnlyDictionary<string, int>? Facts(NpcAgent npc) => Known();
        public bool Allows(NpcAgent npc, Activity job) => May(npc, job);
        public int Apply(NpcAgent npc, Deed deed)
        {
            Assert.Equal((npc.Id, npc.Tick), (deed.ActorId, deed.Tick));
            Log.Add($"{npc.Tick}:{npc.Id}.{deed.ActionId}/{deed.Status}");
            return Effect(npc, deed);
        }
    }

    private static NpcAgent Hungry(WorkBoard? board = null) => new("a", [new Need("food", Level: 90)], board: board);

    [Fact]
    public void RepeatedStepsAndCallbacksApplyAndTeachOnce()
    {
        using var npc = Hungry();
        var world = new World(Job("job", 50, cooldown: 100)) { Effect = (_, _) => 60 };
        var driver = new NpcDriver(npc, world);
        Assert.Equal(PursuitStep.Started, driver.Step(0).Step);
        var token = npc.CurrentToken;
        for (int i = 0; i < 3; i++) driver.Step(1);
        Assert.False(driver.TryFinish(token));
        Assert.False(driver.TryFail(token, "late"));
        Assert.Equal(["1:a.job/Completed"], world.Log);
        Assert.Equal((15, 10), (Assert.Single(npc.Lessons).Level, npc.Needs[0].Level));
    }

    [Fact]
    public void ACallbackFromBeforeAnInterruptionIsRefused()
    {
        using var npc = new NpcAgent("a");
        bool urgent = false;
        var world = new World();
        world.Offer = _ => urgent ? [Job("wash", 40, 4), Job("help", 90)] : [Job("wash", 40, 4)];
        world.Effect = (_, deed) => { if (deed.ActionId == "help") urgent = false; return 0; };
        var driver = new NpcDriver(npc, world, finishOnTime: false);
        driver.Step(0);
        var first = npc.CurrentToken;
        urgent = true;
        Assert.Equal(PursuitStep.Interrupted, driver.Step(1).Step);
        npc.AdvanceTo(2);
        Assert.True(driver.TryFinish(npc.CurrentToken));
        Assert.Equal(PursuitStep.Resumed, driver.Step(2).Step);
        var second = npc.CurrentToken;
        npc.AdvanceTo(5);
        Assert.False(driver.TryFinish(first));
        Assert.True(driver.TryFinish(second));
        Assert.False(driver.TryFinish(second));
        Assert.Equal(["2:a.help/Completed", "5:a.wash/Completed"], world.Log);
    }

    [Fact]
    public void PermissionWithdrawnAtTheLastMomentLeavesNoTrace()
    {
        using var npc = Hungry();
        var world = new World(Job("job", 50), Other) { Effect = (_, _) => 60 };
        world.May = (who, job) => job.ActionId != "job" || who.Tick == 0;
        var driver = new NpcDriver(npc, world);
        driver.Step(0);
        Assert.Equal("job", npc.Execution.Current!.ActionId);
        Assert.Equal(PursuitStep.Started, driver.Step(1).Step);
        Assert.Equal(("other", "target_unavailable"), (npc.Execution.Current!.ActionId, npc.LastDeed!.Reason));
        Assert.Empty(world.Log);
        Assert.Empty(npc.Lessons);
        Assert.Equal(90, npc.Needs[0].Level);
    }

    [Fact]
    public void WithoutFinishOnTimeOnlyTheCallbackFinishes()
    {
        using var npc = new NpcAgent("a");
        var world = new World(Job("job", 50));
        var driver = new NpcDriver(npc, world, finishOnTime: false);
        driver.Step(0);
        var token = npc.CurrentToken;
        Assert.False(driver.TryFinish(token));
        Assert.Equal(PursuitStep.Kept, driver.Step(5).Step);
        Assert.Empty(world.Log);
        Assert.True(driver.TryFinish(token));
        Assert.Equal(["5:a.job/Completed"], world.Log);
    }

    [Theory]
    [InlineData(true, "3:a.job/Completed", 15)]
    [InlineData(false, "3:a.job/Failed", -15)]
    public void ARetriedJobIsAppliedWhenItIsReallyOver(bool works, string expected, int level)
    {
        using var npc = new NpcAgent("a");
        var world = new World(Job("job", 50, retries: 1)) { Effect = (_, deed) => deed.Status == EndStatus.Completed ? 60 : -60 };
        var driver = new NpcDriver(npc, world);
        driver.Step(0);
        npc.AdvanceTo(1);
        Assert.True(driver.TryFail(npc.CurrentToken, "slipped"));
        Assert.Equal(PursuitStep.Busy, driver.Step(1).Step);
        Assert.Equal(PursuitStep.Kept, driver.Step(2).Step);
        Assert.Equal(1, npc.Execution.Current!.Retries);
        Assert.Empty(world.Log);
        npc.AdvanceTo(3);
        if (!works) Assert.True(driver.TryFail(npc.CurrentToken, "slipped"));
        driver.Step(3);
        Assert.Equal([expected], world.Log);
        Assert.Equal(level, Assert.Single(npc.Lessons).Level);
    }

    [Theory]
    [InlineData("slipped")]
    [InlineData("target_unavailable")]
    public void AReportedFailureIsAppliedAndTaughtWhateverItsReasonSays(string reason)
    {
        using var npc = new NpcAgent("a");
        var world = new World(Job("job", 50)) { Effect = (_, _) => -60 };
        var driver = new NpcDriver(npc, world);
        driver.Step(0);
        Assert.True(driver.TryFail(npc.CurrentToken, reason));
        Assert.Equal(["0:a.job/Failed"], world.Log);
        Assert.Equal((reason, -15), (npc.LastDeed!.Reason, Assert.Single(npc.Lessons).Level));
    }

    [Fact]
    public void ARetryDoesNotWaitForATargetSomeoneElseTook()
    {
        var board = new WorkBoard();
        using var npc = new NpcAgent("a", board: board);
        var world = new World(Job("job", 50, retries: 1), Other);
        var driver = new NpcDriver(npc, world);
        driver.Step(0);
        npc.AdvanceTo(1);
        Assert.True(driver.TryFail(npc.CurrentToken, "slipped"));
        using var taken = board.TryReserve("job", "player");
        Assert.Equal(PursuitStep.Started, driver.Step(2).Step);
        Assert.Equal(("other", "reserved"), (npc.Execution.Current!.ActionId, npc.LastDeed!.Reason));
        Assert.Empty(world.Log);
    }

    [Fact]
    public void AnEffectThatThrowsIsNotRunAgain()
    {
        using var npc = new NpcAgent("a");
        var world = new World(Job("job", 50, cooldown: 100), Other)
            { Effect = (_, deed) => deed.ActionId == "job" ? throw new InvalidDataException("game bug") : 0 };
        var driver = new NpcDriver(npc, world);
        driver.Step(0);
        Assert.Throws<InvalidDataException>(() => driver.Step(1));
        driver.Step(1);
        driver.Step(2);
        Assert.Equal(["1:a.job/Completed", "2:a.other/Completed"], world.Log);
    }

    [Theory]
    [InlineData("Options")]
    [InlineData("Facts")]
    [InlineData("Allows")]
    [InlineData("Apply")]
    public void TheWorldCannotCallBackIntoTheDriver(string place)
    {
        using var npc = new NpcAgent("a");
        var world = new World();
        NpcDriver driver = null!;
        bool reenter = true;
        void Enter(string where) { if (reenter && where == place) driver.Step(1); }
        world.Offer = _ => { Enter("Options"); return [Job("job", 50)]; };
        world.Known = () => { Enter("Facts"); return null; };
        world.May = (_, _) => { Enter("Allows"); return true; };
        world.Effect = (_, _) => { Enter("Apply"); return 0; };
        driver = new NpcDriver(npc, world);
        Assert.Throws<InvalidOperationException>(() => { driver.Step(0); driver.Step(1); });
        reenter = false;
        driver.Step(2);
        driver.Step(3);
        Assert.Contains("3:a.job/Completed", world.Log);
    }

    [Fact]
    public void AnNpcMayLeaveTheWorldThroughItsOwnEffect()
    {
        var npc = new NpcAgent("a");
        var world = new World(Job("leave", 50)) { Effect = (who, _) => { who.Dispose(); return 60; } };
        var driver = new NpcDriver(npc, world);
        driver.Step(0);
        var token = npc.CurrentToken;
        Assert.Equal(PursuitStep.Idle, driver.Step(1).Step);
        Assert.False(driver.TryFinish(token));
        Assert.Equal(["1:a.leave/Completed"], world.Log);
    }

    [Fact]
    public void AWithdrawnActionHasNoEffect()
    {
        using var npc = new NpcAgent("a");
        var world = new World(Job("job", 50));
        var driver = new NpcDriver(npc, world);
        driver.Step(0);
        world.Offer = _ => [];
        Assert.Equal(PursuitStep.Idle, driver.Step(1).Step);
        Assert.Equal((EndStatus.Cancelled, "not_offered"), (npc.LastDeed!.Status, npc.LastDeed.Reason));
        Assert.Empty(world.Log);
    }

    private static NpcAgent Reload(NpcAgent npc, WorkBoard? board = null)
    {
        var json = System.Text.Json.JsonSerializer.Serialize(npc.Capture("inn"));
        npc.Dispose();
        return NpcAgent.Restore("inn", npc.Id, System.Text.Json.JsonSerializer.Deserialize<AgentSnapshot>(json)!, board);
    }

    public static TheoryData<string, int, bool> Withdrawals()
    {
        var rows = new TheoryData<string, int, bool>();
        foreach (var how in new[] { "none", "Allows", "Options" })
            foreach (var retries in new[] { 0, 1 })
                foreach (var reload in new[] { false, true }) rows.Add(how, retries, reload);
        return rows;
    }

    [Theory]
    [MemberData(nameof(Withdrawals))]
    public void AFailureReportedForAWithdrawnJobLeavesNoTrace(string how, int retries, bool reload)
    {
        var board = new WorkBoard();
        var npc = Hungry(board);
        bool withdrawn = false;
        var world = new World { Effect = (_, _) => -60 };
        world.Offer = _ => withdrawn && how == "Options" ? [Other] : [Job("job", 50, retries: retries), Other];
        world.May = (_, job) => !(withdrawn && how == "Allows" && job.ActionId == "job");
        var driver = new NpcDriver(npc, world);
        driver.Step(0);
        Assert.Equal(("job", "a"), (npc.Execution.Current!.ActionId, board.OwnerOf("job")));
        npc.AdvanceTo(1);
        if (reload)
        {
            var old = npc.CurrentToken;
            npc = Reload(npc, board = new WorkBoard());
            driver = new NpcDriver(npc, world);
            Assert.False(driver.TryFail(old, "slipped"));
        }
        withdrawn = true;
        var token = npc.CurrentToken;
        bool reported = driver.TryFail(token, "slipped");
        if (how != "none") Assert.Equal((false, "", 0, null),
            (reported, string.Join(" ", world.Log), npc.Lessons.Sum(l => l.Level), npc.Execution.Current?.Phase));
        Assert.Equal(how == "none", reported);
        Assert.Null(board.OwnerOf("job"));
        Assert.Equal(90, npc.Needs[0].Level);
        long version = npc.Execution.Version;
        Assert.False(driver.TryFail(token, "slipped"));
        Assert.False(driver.TryFinish(token));
        Assert.Equal(version, npc.Execution.Version);
        if (how != "none")
        {
            Assert.Empty(world.Log);
            Assert.Empty(npc.Lessons);
            Assert.Null(npc.Execution.Current);
            Assert.Equal(Guid.Empty, npc.CurrentToken);
            Assert.Equal((EndStatus.Cancelled, how == "Allows" ? "invalid" : "not_offered"), (npc.LastDeed!.Status, npc.LastDeed.Reason));
            Assert.Equal(PursuitStep.Started, driver.Step(1).Step);
            Assert.Equal("other", npc.Execution.Current!.ActionId);
        }
        else if (retries == 0)
        {
            Assert.Equal(["1:a.job/Failed"], world.Log);
            Assert.Equal(-15, Assert.Single(npc.Lessons).Level);
        }
        else
        {
            Assert.Equal((ActionPhase.RetryWait, 1L), (npc.Execution.Current!.Phase, npc.Execution.Current.RetryIn));
            Assert.Empty(world.Log);
            Assert.Empty(npc.Lessons);
        }
        npc.Dispose();
    }

    [Theory]
    [InlineData("Options")]
    [InlineData("Allows")]
    [InlineData("offered again")]
    public void ADueRetryNeedsTheJobToBeStillThere(string how)
    {
        var board = new WorkBoard();
        using var npc = new NpcAgent("a", board: board);
        bool withdrawn = false;
        var world = new World();
        world.Offer = _ => withdrawn && how != "Allows" ? [Other] : [Job("job", 50, retries: 1), Other];
        world.May = (_, job) => !(withdrawn && how == "Allows" && job.ActionId == "job");
        var driver = new NpcDriver(npc, world);
        driver.Step(0);
        npc.AdvanceTo(1);
        Assert.True(driver.TryFail(npc.CurrentToken, "slipped"));
        withdrawn = true;
        Assert.Equal(PursuitStep.Busy, driver.Step(1).Step);
        withdrawn = how != "offered again";
        var step = driver.Step(2).Step;
        if (withdrawn)
        {
            Assert.Equal(PursuitStep.Started, step);
            Assert.Equal("other", npc.Execution.Current!.ActionId);
            Assert.Null(board.OwnerOf("job"));
            Assert.Empty(world.Log);
            return;
        }
        Assert.Equal((PursuitStep.Kept, "job", 1), (step, npc.Execution.Current!.ActionId, npc.Execution.Current.Retries));
        driver.Step(3);
        Assert.Equal(["3:a.job/Completed"], world.Log);
    }

    [Theory]
    [InlineData("Observe", 0)]
    [InlineData("Observe", 1)]
    [InlineData("Allows", 0)]
    [InlineData("Allows", 1)]
    [InlineData("Options", 0)]
    [InlineData("Options", 1)]
    [InlineData("Observe while waiting", 1)]
    public void AnInterventionThatIsNoLongerNeededCannotFail(string how, int retries)
    {
        var board = new WorkBoard();
        using var npc = new NpcAgent("a", board: board);
        bool settled = false;
        var world = new World { Effect = (_, _) => -60 };
        world.Offer = _ => settled && how == "Options" ? [Other] : [Job("help", 10, retries: retries) with { Incident = new Incident(1, Within: 10) }, Other];
        world.May = (_, job) => !(settled && how == "Allows" && job.ActionId == "help");
        var driver = new NpcDriver(npc, world);
        npc.Observe(new(1, 0, "guest", "fell", 70));
        driver.Step(0);
        Assert.Equal(1L, npc.Execution.Current!.CauseEventId);
        npc.AdvanceTo(1);
        if (how == "Observe while waiting") Assert.True(driver.TryFail(npc.CurrentToken, "slipped"));
        settled = true;
        var token = npc.CurrentToken;
        if (how.StartsWith("Observe")) npc.Observe(new(2, 1, "guest", "stood up", 10), resolves: 1);
        Assert.False(driver.TryFail(token, "slipped"));
        Assert.Null(npc.Execution.Current);
        Assert.Null(board.OwnerOf("help"));
        Assert.Equal(EndStatus.Cancelled, npc.LastDeed!.Status);
        for (int tick = 1; tick <= 4; tick++) driver.Step(tick);
        Assert.DoesNotContain(world.Log, line => line.Contains("help"));
        Assert.Empty(npc.Lessons);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AFailureThatIsNotAboutTheRunningJobChangesNothing(bool consent)
    {
        using var npc = new NpcAgent("a");
        bool shut = false;
        var world = new World(Job("job", 50) with { Policy = new ActionPolicy(1, 100, NeedsConsent: consent) }) { May = (_, _) => !shut };
        var driver = new NpcDriver(npc, world);
        driver.Step(0);
        shut = true;
        var (token, before) = (npc.CurrentToken, npc.Execution);
        Assert.False(driver.TryFail(consent ? token : Guid.NewGuid(), "slipped"));
        Assert.Equal((token, before), (npc.CurrentToken, npc.Execution));
        shut = false;
        Assert.Equal(consent, driver.TryApprove(token));
        driver.Step(1);
        Assert.Equal(["1:a.job/Completed"], world.Log);
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void AForbiddenFavourIsNotABrokenPromise(bool allowed, int broken)
    {
        var board = new WorkBoard();
        using var a = new NpcAgent("a", board: board);
        using var b = new NpcAgent("b", board: board);
        var world = new World { Offer = npc => npc == a ? [Ask(b)] : [Job("fetch", 20) with { TargetId = "crate" }] };
        world.May = (npc, _) => npc == a || allowed || npc.Tick < 2;
        world.Effect = (_, deed) => { if (deed.RequesterId == "a") a.ObserveDeed(1, deed, 60); return 0; };
        NpcDriver first = new(a, world), second = new(b, world);
        first.Step(0);
        first.Step(1);
        Assert.Equal(HandoffStatus.Accepted, first.LastAnswer!.Status);
        b.AdvanceTo(2);
        a.AdvanceTo(2);
        Assert.Equal(allowed, second.TryFail(b.CurrentToken, "dropped"));
        Assert.Equal(broken, a.Bonds.Sum(bond => bond.Open.Count));
        Assert.Equal(broken, world.Log.Count(line => line.Contains("fetch")));
        Assert.Null(b.Execution.Current);
    }

    [Fact]
    public void NothingRunsBeforeConsent()
    {
        using var npc = new NpcAgent("a");
        var world = new World(Job("job", 50) with { Policy = new ActionPolicy(1, 100, NeedsConsent: true) });
        var driver = new NpcDriver(npc, world);
        driver.Step(0);
        var asked = npc.CurrentToken;
        Assert.Equal(PursuitStep.Busy, driver.Step(5).Step);
        Assert.True(driver.TryApprove(asked));
        Assert.False(driver.TryApprove(asked));
        driver.Step(5);
        Assert.Empty(world.Log);
        driver.Step(6);
        Assert.Equal(["6:a.job/Completed"], world.Log);
    }

    private static Opportunity Ask(NpcAgent helper, string? target = null) =>
        new("ask", target ?? helper.Id, new Goal("day", 0), _ => Evaluation.Allow(50, "queue"), new ActionPolicy(1, 100))
            { Partner = helper.Id, Asks = new Errand(helper, "fetch", "crate") };

    [Theory]
    [InlineData("accepted", HandoffStatus.Accepted, 1)]
    [InlineData("refused", HandoffStatus.Refused, 1)]
    [InlineData("unavailable", HandoffStatus.Unavailable, 1)]
    [InlineData("busy", HandoffStatus.Busy, 1)]
    [InlineData("moved", HandoffStatus.Moved, 0)]
    [InlineData("gone", HandoffStatus.Gone, 0)]
    [InlineData("asker vetoed", HandoffStatus.Rejected, 0)]
    [InlineData("helper vetoed", HandoffStatus.Unavailable, 1)]
    public void AnErrandIsDeliveredOnceWithItsRealAnswer(string what, HandoffStatus expected, int applied)
    {
        var board = new WorkBoard();
        using var a = new NpcAgent("a", board: board);
        using var b = new NpcAgent("b", board: board);
        var fetch = Job("fetch", 20) with { TargetId = what == "moved" ? "other crate" : "crate" };
        if (what == "refused") fetch = fetch with { Evaluate = _ => Evaluation.Refuse("no") };
        if (what == "unavailable") fetch = fetch with { Evaluate = _ => Evaluation.Block("shut") };
        var ask = Ask(b);
        var world = new World();
        world.Offer = npc => npc == a ? [ask] : [fetch];
        world.May = (npc, job) =>
        {
            Assert.Equal(job.ActionId == "ask" ? "a" : "b", npc.Id);
            return what != (npc == a ? "asker vetoed" : "helper vetoed") || npc.Tick == 0;
        };
        var driver = new NpcDriver(a, world);
        driver.Step(0);
        if (what == "busy") Assert.True(b.TryStart(b.Decide([Other]), _ => true));
        if (what == "gone") b.Dispose();
        driver.Step(1);
        driver.Step(2);
        Assert.Equal(expected, driver.LastAnswer!.Status);
        Assert.Equal(Enumerable.Repeat("1:a.ask/Completed", applied), world.Log);
        Assert.Null(a.Execution.Current);
        Assert.Equal(expected == HandoffStatus.Accepted, b.Execution.Current?.ActionId == "fetch");
    }

    [Fact]
    public void AHelperSteppedLaterStillTakesTheFullTime()
    {
        var board = new WorkBoard();
        using var a = new NpcAgent("a", board: board);
        using var b = new NpcAgent("b", board: board);
        var world = new World();
        var fetch = Job("fetch", 20, duration: 2, cooldown: 100) with { TargetId = "crate" };
        world.Offer = npc => npc == a ? [Ask(b)] : [fetch with { Evaluate = i => i.RequestedId == "fetch" ? Evaluation.Allow(20, "sure") : Evaluation.Block("not_asked") }];
        NpcDriver first = new(a, world), second = new(b, world);
        for (int tick = 0; tick <= 4; tick++) { first.Step(tick); second.Step(tick); }
        Assert.Equal(["1:a.ask/Completed", "3:b.fetch/Completed"], world.Log);
    }

    [Theory]
    [InlineData("wrong target")]
    [InlineData("itself")]
    [InlineData("another board")]
    public void AWrongErrandIsReportedBeforeAnythingStarts(string what)
    {
        var board = new WorkBoard();
        using var a = new NpcAgent("a", board: board);
        using var b = new NpcAgent("b", board: what == "another board" ? new WorkBoard() : board);
        var driver = new NpcDriver(a, new World(what == "itself" ? Ask(a) : Ask(b, what == "wrong target" ? "crate" : null)));
        Assert.Throws<ArgumentException>(() => driver.Step(0));
        Assert.Null(a.Execution.Current);
    }

    [Fact]
    public void AnOrderStartedWithTheOldCallsIsFinishedByStep()
    {
        using var npc = new NpcAgent("a");
        var world = new World(Job("job", 1, cooldown: 100), Job("better", 90, cooldown: 100));
        var driver = new NpcDriver(npc, world);
        Assert.True(npc.TryStart(npc.Decide(world.Options(npc), request: "job", requester: "player"), _ => true));
        Assert.Equal(PursuitStep.Busy, driver.Step(0).Step);
        Assert.Equal(PursuitStep.Started, driver.Step(1).Step);
        Assert.Equal(["1:a.job/Completed"], world.Log);
    }

    // docs/ports.md의 예제와 같은 코드다.
    private sealed class Kitchen : INpcWorld
    {
        public int Soups, Meals;
        public IReadOnlyList<Opportunity> Options(NpcAgent npc) => new[] {
            new Opportunity("cook", "stove", new Goal("work", 0), _ => Evaluation.Allow(40, "order"),
                new ActionPolicy(2, Cooldown: 0) { Teaches = "cook:stove" }),
            new Opportunity("eat", "table", new Goal("work", 0), _ => Evaluation.Allow(10, "free"),
                new ActionPolicy(1, Cooldown: 0) { Serves = new Relief("food", 80) })
        };
        public IReadOnlyDictionary<string, int>? Facts(NpcAgent npc) => null;
        public bool Allows(NpcAgent npc, Activity job) => job.ActionId != "eat" || Soups > 0;
        public int Apply(NpcAgent npc, Deed deed)
        {
            if (deed.ActionId == "eat") { Soups--; Meals++; return 0; }
            Soups++;
            return 60;
        }
    }

    [Fact]
    public void TheDocumentedAdapterWorks()
    {
        var kitchen = new Kitchen();
        using var cook = new NpcAgent("cook", new[] { new Need("food", Rise: 5) }, board: new WorkBoard());
        var driver = new NpcDriver(cook, kitchen);
        for (int tick = 0; tick <= 30; tick++) driver.Step(tick);
        Assert.True(kitchen is { Meals: > 0, Soups: > 0 }, $"{kitchen.Meals} meals, {kitchen.Soups} soups");
        Assert.True(Assert.Single(cook.Lessons).Level > 0);
    }

    // 같은 하루를 기존 API로 직접 돌린 것, 창구로 돌린 것, 매 틱 저장하고 불러온 것이 바이트까지 같아야 한다.
    [Fact]
    public void TheDriverChangesNothingComparedWithTheHandWrittenLoop()
    {
        static (string Log, string Save) Day(string mode)
        {
            int wood = 0, fire = 0;
            var warm = new Goal("warm", 0) { Aim = new Aim([new FactRange("fire")]) };
            var help = Job("help", 0, 3, 0) with { Incident = new Incident(1, Within: 10), Policy = new ActionPolicy(3, 0) };
            var plain = new[] { Job("risky", 50, 2), Job("safe", 40, 2) }.Select(o => o with { Policy = o.Policy! with { Serves = null } });
            var world = new World([.. plain, Job("eat", 10), help,
                new("get", "wood", warm, _ => Evaluation.Allow(60, "cold"), new ActionPolicy(1, 0)) { Step = new PlanStep([], [new FactChange("wood", 1)]) },
                new("light", "stove", warm, _ => Evaluation.Allow(60, "cold"), new ActionPolicy(1, 0)) { Step = new PlanStep([new FactRange("wood")], [new FactChange("fire", 1)]) }]);
            world.Known = () => new Dictionary<string, int> { ["wood"] = wood, ["fire"] = fire };
            world.May = (npc, job) => job.ActionId != "safe" || npc.Tick != 8;
            world.Effect = (_, deed) =>
            {
                if (deed.ActionId == "get") wood++;
                if (deed.ActionId == "light") { wood--; fire++; }
                return deed.ActionId == "risky" ? -60 : 0;
            };
            var npc = new NpcAgent("a", [new Need("food", Rise: 5)]);
            var driver = new NpcDriver(npc, world);
            for (int tick = 0; tick <= 40; tick++)
            {
                npc.AdvanceTo(tick);
                if (tick == 5) npc.Observe(new(1, tick, "guest", "fell", 70));
                if (tick == 20) fire = 0;
                if (mode == "by hand")
                {
                    bool Valid(Activity job) => world.Allows(npc, job);
                    if (npc.Execution.Current is { Phase: ActionPhase.Running, Remaining: 0 } && npc.TryComplete(npc.CurrentToken, Valid))
                    {
                        int result = world.Apply(npc, npc.LastDeed!);
                        if (result != 0) npc.LearnFrom(npc.LastDeed!, result);
                    }
                    npc.Pursue(world.Options(npc), Valid, world.Facts(npc));
                }
                else driver.Step(tick);
                if (mode != "reloaded") continue;
                var json = System.Text.Json.JsonSerializer.Serialize(npc.Capture("inn"));
                npc.Dispose();
                npc = NpcAgent.Restore("inn", "a", System.Text.Json.JsonSerializer.Deserialize<AgentSnapshot>(json)!);
                driver = new NpcDriver(npc, world);
            }
            var save = System.Text.Json.JsonSerializer.Serialize(npc.Capture("inn"));
            npc.Dispose();
            return (string.Join(" ", world.Log), save);
        }
        var byHand = Day("by hand");
        foreach (var job in new[] { "risky", "safe", "eat", "help", "get", "light" }) Assert.Contains($"a.{job}/", byHand.Log);
        Assert.Equal(byHand, Day("driven"));
        Assert.Equal(byHand, Day("reloaded"));
    }
}

public sealed class SpeechMotiveTests
{
    private const string Sorry = "약속을 어겨서 서운하다", Hungry = "배가 고프다", Tired = "잠시 쉬고 싶다", Mopping = "바닥을 닦고 있다";

    private static string? Say(SpeechCue cue) => cue.Kind switch
    {
        SpeechCueKind.Conflict => Sorry,
        SpeechCueKind.Goal => cue.Id == "food" ? Hungry : Tired,
        _ => Mopping
    };

    private static readonly SpeechScene Plain = new(new("누리", "수줍음", "존댓말"), "owner", "주인", "마감 뒤");
    private static readonly SpeechScene Scene = Plain with { Motive = Say, OnlyNewMotive = true };

    // 시험이 답을 줄 때까지 기다리고 받은 프롬프트를 남긴다.
    private sealed class Model : IDialogueModel
    {
        private readonly List<DialoguePrompt> _prompts = new();
        private readonly TaskCompletionSource<string?> _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Calls { get { lock (_prompts) return _prompts.Count; } }
        public IReadOnlyList<SpeechMessage> Messages(int call) { lock (_prompts) return _prompts[call].Messages!; }
        public void Answer(string line) => _gate.TrySetResult(line);
        public Task<string?> GenerateAsync(DialoguePrompt prompt, CancellationToken token)
        {
            lock (_prompts) _prompts.Add(prompt);
            return _gate.Task;
        }
    }

    private static Opportunity Job(string id, long duration = 0) =>
        new(id, null, new Goal("work", 0), _ => Evaluation.Allow(10, "free"), new ActionPolicy(duration, 0));

    // 배가 고프고, 원하면 상대에게 바람맞은 NPC. 밥 냄새를 맡으면 곧바로 허기가 가신다.
    private static NpcAgent Worker(bool letDown = false, int hunger = 60)
    {
        var npc = new NpcAgent("a", [new("food", Level: hunger, Triggers: new Dictionary<string, int> { ["meal"] = -60, ["smell"] = 60 }),
            new("rest", Triggers: new Dictionary<string, int> { ["fall"] = 95 })]);
        if (letDown) Assert.Equal(DeedEffect.Broken, npc.ObserveDeed(1, Favour(done: false), 30));
        npc.Decide([Job("mop")]);
        return npc;
    }

    private static Deed Favour(bool done, int times = 1)
    {
        using var owner = new NpcAgent("owner");
        for (int i = 0; i < times; i++)
        {
            Assert.True(owner.TryStart(owner.Decide([Job("milk")], request: "milk", requester: "a"), _ => true));
            Assert.True(done && i == times - 1 ? owner.TryComplete(owner.CurrentToken, _ => true) : owner.TryCancel(owner.CurrentToken));
        }
        return owner.LastDeed!;
    }

    private static async Task<(SpeechCue? Cue, bool Shown, string? System, string? User)> Talk(NpcAgent npc, SpeechScene scene, string? heard = null, Action? during = null)
    {
        var model = new Model();
        var chat = new Conversation("a", scene.Listener);
        if (heard != null) chat.Hear(scene.Listener, heard);
        var turn = npc.TryBeginSpeech(chat, scene, new DialogueService(model));
        if (turn == null) return default;
        during?.Invoke();
        model.Answer("그랬군요.");
        await turn.Ready;
        bool shown = npc.TryPresentSpeech(turn, chat, scene, out _);
        Assert.Equal(shown, chat.Lines.Any(l => l.Speaker == "a"));
        return (turn.Cue, shown, model.Messages(0)[0].Content, model.Messages(0)[1].Content);
    }

    [Fact]
    public async Task WithoutMotiveThePromptIsTheOldOneAndWithItOnlyTheMotiveIsAdded()
    {
        const string old = "한국어 일상 대화. 당신은 누리 입니다.\n[나] 누리 (수줍음). 반드시 존댓말.\n[대화 상대] 주인 (보통)\n[내 기분] 평온\n[내 상황] 마감 뒤" +
            "\n[내 결정] 감사\n사실과 명칭을 바꾸지 말고 존댓말로 짧게 답하세요.";
        using var npc = Worker();
        var thanks = Plain with { Intent = "감사" };
        Assert.Equal((null, true, old, "(누리의 차례. 주인에게 먼저 말 걸기. 감사)"), await Talk(npc, thanks));
        Assert.Equal("(누리의 차례. 주인에게 먼저 말 걸기. )", (await Talk(npc, Plain)).User);
        Assert.Empty(npc.UsedMotives);

        var told = await Talk(npc, thanks with { Motive = Say });
        Assert.Equal(new SpeechCue(SpeechCueKind.Goal, "food", null, 0), told.Cue);
        Assert.Equal((old.Replace("\n[내 결정]", $"\n[내 속마음] {Hungry}\n[내 결정]"), "(누리의 차례. 주인에게 먼저 말 걸기. 감사)"), (told.System, told.User));
        Assert.Equal(new UsedMotive("owner", SpeechCueKind.Goal, "food", 0), Assert.Single(npc.UsedMotives));

        using var focused = Worker();
        var asked = await Talk(focused, Scene with { Focus = new SpeechFocus("그랬군요") });
        Assert.EndsWith($"\n내 속마음은 {Hungry}", asked.System);
    }

    // 실제 모델은 속마음이 시스템 글에만 있으면 인사나 잡담으로 말을 걸었다.
    [Theory]
    [InlineData("도윤이 망원경 덮개를 닫지 않아 렌즈가 젖어서 속상하다")]
    [InlineData("내가 망원경 덮개를 닫지 않아 렌즈가 젖어서 미안하다")]
    public async Task AnOpeningAsksForTheMotiveItselfInTheSpeakersOwnWords(string motive)
    {
        var plain = new SpeechScene(new("소라", "차분한 관측원", "반말"), "owner", "도윤", "천문대 옥상에 있다");
        var scene = plain with { Motive = _ => motive };
        async Task<(string? System, string? User)> Ask(SpeechScene now, string? heard = null)
        {
            using var npc = Worker();
            var line = await Talk(npc, now, heard);
            Assert.Equal((now.Motive != null, true), (line.Cue != null, line.Shown));
            return (line.System, line.User);
        }
        var (system, user) = await Ask(scene);
        Assert.Contains(motive, user);
        Assert.Contains("도윤에게 직접", user);
        Assert.Contains("소라 본인", user);
        Assert.Contains("반말", user);
        Assert.Contains("한 문장만", user);
        Assert.Contains("인사, 설명, 군말 생략", user);
        Assert.DoesNotContain(user!, char.IsAsciiLetter);
        Assert.Equal("한국어 일상 대화. 너는 소라.\n[나] 소라 (차분한 관측원). 반드시 반말.\n[대화 상대] 도윤 (보통)\n[내 기분] 평온\n[내 상황] 천문대 옥상에 있다" +
            $"\n[내 속마음] {motive}\n사실과 명칭을 바꾸지 말고 짧게 대답해.", system);

        // 게임이 할 말을 따로 정했거나 상대에게 대답할 때는 그대로다.
        Assert.Equal("(소라의 차례. 도윤에게 먼저 말 걸기. )", (await Ask(plain)).User);
        Assert.Equal("(소라의 차례. 도윤에게 먼저 말 걸기. 별자리 이야기)", (await Ask(scene with { Intent = "별자리 이야기" })).User);
        Assert.Equal("(소라의 차례. 도윤에게 먼저 말 걸기. 속마음에서 우러난 말)", (await Ask(scene with { RequestOutcome = CommandResult.Refused })).User);
        Assert.Equal("내 입장에서 ‘그랬군요’을 넣어 대사 한 문장만. 인사와 소개 생략.", (await Ask(scene with { Focus = new SpeechFocus("그랬군요") })).User);
        Assert.Equal("오늘 별이 잘 보여?", (await Ask(scene, "오늘 별이 잘 보여?")).User);
    }

    // 실제 모델은 주어가 없는 욕구를 상대의 것으로 말하거나 원인을 배경 상황으로 바꿨다.
    [Theory]
    [InlineData(SpeechCueKind.Goal)]
    [InlineData(SpeechCueKind.Conflict)]
    [InlineData(SpeechCueKind.Work)]
    public async Task AnOpeningAboutOnesOwnNeedSaysWhoseNeedItIs(SpeechCueKind kind)
    {
        const string motive = "전시 개막이 늦어져 종일 서 있었더니 다리가 아파서 앉고 싶다";
        const string own = "이 상태와 바람은 하린의 것이 아니라 지오 자신의 것. 주어가 없으면 모두 지오 자신이므로 1인칭으로 말하기. " +
            "적힌 원인, 상태, 바람을 그대로 담고, 없는 행위자를 지어내거나 원인을 주변 상황으로 바꾸지 않기.\n";
        using var npc = Worker(letDown: kind == SpeechCueKind.Conflict, hunger: kind == SpeechCueKind.Work ? 0 : 60);
        if (kind == SpeechCueKind.Work) Assert.True(npc.TryStart(npc.Decide([Job("guide", 5)]), _ => true));
        var scene = new SpeechScene(new("지오", "싹싹한 안내원", "존댓말"), "owner", "하린", "미술관 입구에 관람객이 줄을 서 있다") { WhileWorking = true, Motive = _ => motive };

        var line = await Talk(npc, scene);

        Assert.Equal((kind, true), (line.Cue!.Kind, line.Shown));
        Assert.Equal($"하린에게 직접 하는 말로 속마음 바꾸기. 말하는 사람은 지오 본인, 말투는 존댓말.\n속마음: {motive}\n" + (kind == SpeechCueKind.Goal ? own : "") +
            "누가 무엇을 했고 하지 않았는지, 어떤 감정인지 뜻을 그대로 담아 자연스러운 대사 한 문장만. 인사, 설명, 군말 생략.", line.User);
        Assert.Equal($"한국어 일상 대화. 당신은 지오 입니다.\n[나] 지오 (싹싹한 안내원). 반드시 존댓말.\n[대화 상대] 하린 ({(kind == SpeechCueKind.Conflict ? "경계" : "보통")})\n[내 기분] 평온\n[내 상황] 미술관 입구에 관람객이 줄을 서 있다" +
            $"\n[내 속마음] {motive}\n사실과 명칭을 바꾸지 말고 존댓말로 짧게 답하세요.", line.System);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    public async Task AHiddenMotiveIsNeitherSentNorUsed(string? text)
    {
        using var npc = Worker(letDown: true);
        var secret = Scene with { Motive = cue => cue.Kind == SpeechCueKind.Conflict ? text : Say(cue) };
        var line = await Talk(npc, secret);
        Assert.Equal((SpeechCueKind.Goal, true), (line.Cue!.Kind, line.Shown));
        Assert.DoesNotContain(Sorry, line.System);
        Assert.Equal(default, await Talk(npc, secret));
        Assert.Equal((null, true), ((await Talk(npc, secret with { OnlyNewMotive = false })).Cue, true));
        Assert.Equal(SpeechCueKind.Goal, Assert.Single(npc.UsedMotives).Kind);
    }

    [Theory]
    [InlineData("goal met")]
    [InlineData("goal replaced")]
    [InlineData("repaired")]
    [InlineData("reworded")]
    [InlineData("job replaced")]
    [InlineData("new goal beside it")]
    public async Task ALineIsDroppedOnlyWhenItsOwnMotiveIsGone(string change)
    {
        using var npc = Worker(letDown: change is "repaired" or "new goal beside it", hunger: change is "job replaced" or "new goal beside it" ? 0 : 60);
        var scene = Scene;
        string goal = Hungry;
        if (change == "reworded") scene = scene with { Motive = _ => goal };
        if (change == "job replaced")
        {
            scene = scene with { WhileWorking = true };
            Assert.True(npc.TryStart(npc.Decide([Job("mop", 5)]), _ => true));
        }
        var line = await Talk(npc, scene, during: () =>
        {
            switch (change)
            {
                case "goal met": npc.Observe(new(2, 0, "cook", "meal", 10)); break;
                case "goal replaced": npc.Observe(new(2, 0, "wall", "fall", 10)); npc.Decide([Job("mop")]); break;
                case "repaired": Assert.Equal(DeedEffect.Repaired, npc.ObserveDeed(2, Favour(done: true, times: 2), 30)); break;
                case "reworded": goal = Tired; break;
                case "job replaced":
                    Assert.True(npc.TryCancel(npc.CurrentToken));
                    Assert.True(npc.TryStart(npc.Decide([Job("mop", 5)]), _ => true));
                    break;
                default: npc.Observe(new(2, 0, "cook", "smell", 10)); npc.Decide([Job("mop")]); break;
            }
        });
        bool kept = change == "new goal beside it";
        Assert.NotNull(line.Cue);
        Assert.Equal(kept, line.Shown);
        Assert.Equal(kept ? 1 : 0, npc.UsedMotives.Count);
        if (kept) Assert.Equal((SpeechCueKind.Goal, true), ((await Talk(npc, scene)).Cue!.Kind, true));
    }

    [Fact]
    public async Task APredictionFollowsTheMotiveAndAFreshLambdaDoesNotBreakIt()
    {
        static async Task Frames(SpeechScheduler queue, Func<bool> done)
        {
            for (int i = 0; i < 1000 && !done(); i++) { queue.Pump(); await Task.Delay(5); }
            Assert.True(done());
        }
        // 게임이 프레임마다 지역 변수를 담은 새 함수를 만들어도 같은 장면이다.
        static SpeechScene Now() { var end = ""; return Scene with { Motive = cue => Say(cue) + end }; }
        Assert.NotEqual(Now(), Now());

        using var npc = Worker(letDown: true);
        var model = new Model();
        using var queue = new SpeechScheduler(new DialogueService(model));
        var chat = new Conversation("a", "owner");
        Assert.True(queue.Prefetch(npc, chat, Now()));
        Assert.True(queue.Prefetch(npc, chat, Now()));
        await Frames(queue, () => model.Calls == 1);
        Assert.True(queue.Prefetch(npc, chat, Now()));
        model.Answer("서운했어요.");
        var turn = queue.Request(npc, chat, Now())!;
        await Frames(queue, () => turn.Ready.IsCompleted);
        Assert.Empty(npc.UsedMotives);
        Assert.True(npc.TryPresentSpeech(turn, chat, Now(), out _));
        Assert.Equal((1, SpeechCueKind.Conflict), (model.Calls, Assert.Single(npc.UsedMotives).Kind));

        // 약속 이야기는 했으므로 다음 예측은 허기다. 밥을 먹으면 그 예측도 쓰지 않고 새로 꺼낼 말도 없다.
        chat = new Conversation("a", "owner");
        Assert.True(queue.Prefetch(npc, chat, Now()));
        await Frames(queue, () => model.Calls == 2);
        Assert.Contains(Hungry, model.Messages(1)[0].Content);
        npc.Observe(new(2, 0, "cook", "meal", 10));
        Assert.Null(queue.Request(npc, chat, Now()));
        Assert.False(queue.Prefetch(npc, chat, Now()));
        npc.Observe(new(3, 0, "wall", "fall", 10));
        npc.Decide([Job("mop")]);
        Assert.NotNull(queue.Request(npc, chat, Now()));
        await Frames(queue, () => model.Calls == 3);
        Assert.Contains(Tired, model.Messages(2)[0].Content);
    }

    [Fact]
    public async Task AToldMotiveIsNotOpenedAgainAfterALoadUnlessItIsAskedAboutOrHappensAnew()
    {
        static AgentSnapshot Json(NpcAgent npc) =>
            System.Text.Json.JsonSerializer.Deserialize<AgentSnapshot>(System.Text.Json.JsonSerializer.Serialize(npc.Capture("g")))!;
        using var before = Worker(letDown: true);
        await Talk(before, Scene);
        await Talk(before, Scene);
        var saved = Json(before);
        using var npc = NpcAgent.Restore("g", "a", saved);
        Assert.Equal(before.UsedMotives, npc.UsedMotives);
        Assert.Equal(2, npc.UsedMotives.Count);
        Assert.Equal(default, await Talk(npc, Scene));
        Assert.Equal(SpeechCueKind.Conflict, (await Talk(npc, Scene, "그 약속 때문에 그래?")).Cue!.Kind);
        Assert.Equal(SpeechCueKind.Goal, (await Talk(npc, Scene, "배 안 고프지?")).Cue!.Kind);
        Assert.Equal((null, true), ((await Talk(npc, Scene, "오늘 덥네.")).Cue, true));
        Assert.Equal(SpeechCueKind.Goal, (await Talk(npc, Scene with { Listener = "guest" })).Cue!.Kind);

        npc.Observe(new(2, 0, "cook", "meal", 10));
        npc.AdvanceTo(1);
        npc.Observe(new(3, 1, "cook", "smell", 10));
        npc.Decide([Job("mop")]);
        Assert.Equal(1, (await Talk(npc, Scene)).Cue!.Since);
        Assert.Equal([new("owner", SpeechCueKind.Conflict, "milk", 1), new("owner", SpeechCueKind.Goal, "food", 1)], npc.UsedMotives);

        var used = saved.UsedMotives![0];
        foreach (var bad in new UsedMotive?[] { null, used, used with { Listener = " " }, used with { Listener = "a" }, used with { Id = "" }, used with { Since = -1 },
            used with { Since = 99 }, used with { Kind = (SpeechCueKind)9 }, new("owner", SpeechCueKind.Goal, "rest", 5), new("owner", SpeechCueKind.Work, "mop", 99) })
            Assert.Throws<InvalidDataException>(() => NpcAgent.Restore("g", "a", saved with { UsedMotives = [used, bad!] }));
    }

    [Fact]
    public async Task AnNpcThatTellsNoMotiveKeepsItsOldSave()
    {
        using var npc = new NpcAgent("a");
        await Talk(npc, Plain);
        await Talk(npc, Plain with { Motive = Say });
        // 저장된 필드 이름은 RegressionTests.SaveWithoutNeedsHasNoNewFields가 모듈 빌드에서 검사한다.
        var data = npc.Capture("g");
        Assert.Equal(2, data.Version);
        Assert.Null(data.UsedMotives);
        Assert.True(npc.TryStart(npc.Decide([Job("mop", 5)]), _ => true));
        Assert.Equal(SpeechCueKind.Work, (await Talk(npc, Scene with { WhileWorking = true })).Cue!.Kind);
        Assert.Equal(3, npc.Capture("g").Version);
    }

    [Theory]
    [InlineData("situation")]
    [InlineData("outcome")]
    [InlineData("focus")]
    [InlineData("motive")]
    public void AWrongSceneIsReportedBeforeAnythingIsGenerated(string what)
    {
        using var npc = Worker();
        using var queue = new SpeechScheduler(new DialogueService());
        var chat = new Conversation("a", "owner");
        var scene = what switch
        {
            "situation" => Scene with { Situation = "마감\n뒤" },
            "outcome" => Scene with { RequestOutcome = (CommandResult)9 },
            "focus" => Scene with { RequestOutcome = CommandResult.Refused, Focus = new SpeechFocus("약속") },
            _ => Scene with { Motive = _ => new string('가', 121) }
        };
        Assert.ThrowsAny<ArgumentException>(() => queue.Prefetch(npc, chat, scene));
        Assert.ThrowsAny<ArgumentException>(() => queue.Request(npc, chat, scene));
        Assert.ThrowsAny<ArgumentException>(() => npc.TryBeginSpeech(chat, scene, new DialogueService()));
        Assert.True(queue.Prefetch(npc, chat, Scene));
    }

    // 문자열을 만들지 않는 비교가 예전 방식과 같은 기억을 고르는지 무작위 문장으로 맞춰 본다.
    [Fact]
    public void TopicMatchingPicksTheSameMemoryAsTheOldStringComparison()
    {
        static int Old(string topic, string text)
        {
            var words = topic[..Math.Min(topic.Length, 200)].ToLowerInvariant();
            var keys = new HashSet<string>();
            for (int i = 1; i < words.Length; i++)
                if (char.IsLetterOrDigit(words[i - 1]) && char.IsLetterOrDigit(words[i])) keys.Add(words.Substring(i - 1, 2));
            return keys.Count(key => text.ToLowerInvariant().Contains(key, StringComparison.Ordinal));
        }
        using var npc = new NpcAgent("a");
        for (int i = 1; i <= 5; i++) npc.Observe(new(i, 0, "owner", "m", 10 * i, TargetId: "a"));
        var random = new Random(7);
        const string letters = "가나다라AaBbİıÉé1 ,?\uD83D\uDE00";
        string Text(int length) => string.Concat(Enumerable.Range(0, length).Select(_ => letters[random.Next(letters.Length)]));
        int matched = 0;
        for (int round = 0; round < 2000; round++)
        {
            var texts = Enumerable.Range(0, 5).Select(_ => "가" + Text(12) + "가").ToArray();
            var topic = Text(random.Next(4) == 0 ? 230 : 8);
            int best = Enumerable.Range(0, 5).OrderByDescending(i => Old(topic, texts[i])).ThenByDescending(i => i).First();
            if (Old(topic, texts[best]) > 0) matched++;
            Assert.Equal(best + 1, npc.DescribeForSpeech("owner", Plain.Speaker, e => texts[e.Id - 1], topic).MemoryId);
        }
        Assert.True(matched > 1000);
    }
}

// 기다리는 동안 게임이 공개를 거두거나, 같은 틱에 목표가 끝나고 다시 생긴 경우.
public sealed class SpeechPermissionTests
{
    private const string Sorry = "약속을 어겨서 서운하다", Hungry = "배가 고프다", Tired = "잠시 쉬고 싶다";

    private static readonly SpeechScene Plain = new(new("누리", "수줍음", "존댓말"), "owner", "주인", "마감 뒤") { OnlyNewMotive = true };

    // 부를 때마다 새 함수를 만든다. null이면 그 동기를 숨긴다.
    private static SpeechScene Telling(string? conflict = Sorry, string? food = Hungry) =>
        Plain with { Motive = cue => cue.Kind == SpeechCueKind.Conflict ? conflict : cue.Id == "food" ? food : Tired };

    // 취소를 무시하고, 붙잡아 두었으면 놓아줄 때까지 답하지 않는다.
    private sealed class Model : IDialogueModel
    {
        private readonly List<string> _sent = new();
        private readonly TaskCompletionSource _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Model(bool held = false) { if (!held) _gate.SetResult(); }
        public string[] Sent { get { lock (_sent) return _sent.ToArray(); } }
        public void Release() => _gate.TrySetResult();
        public async Task<string?> GenerateAsync(DialoguePrompt prompt, CancellationToken token)
        {
            lock (_sent) _sent.Add(string.Join("\n", prompt.Messages!.Select(m => m.Content)));
            await _gate.Task;
            return "그랬군요.";
        }
    }

    private static async Task Frames(SpeechScheduler queue, Func<bool> done)
    {
        for (int i = 0; i < 1000 && !done(); i++) { queue.Pump(); await Task.Delay(5); }
        Assert.True(done());
    }

    private static Opportunity Job(string id) =>
        new(id, null, new Goal("work", 0), _ => Evaluation.Allow(10, "free"), new ActionPolicy(0, 0));

    private static NpcAgent Worker(string id = "a", bool letDown = false)
    {
        var npc = new NpcAgent(id, [new("food", Level: 60, Triggers: new Dictionary<string, int> { ["meal"] = -60, ["smell"] = 60 }),
            new("rest", Triggers: new Dictionary<string, int> { ["fall"] = 95, ["nap"] = -95 })]);
        if (letDown)
        {
            using var owner = new NpcAgent("owner");
            Assert.True(owner.TryStart(owner.Decide([Job("milk")], request: "milk", requester: id), _ => true));
            Assert.True(owner.TryCancel(owner.CurrentToken));
            Assert.Equal(DeedEffect.Broken, npc.ObserveDeed(1, owner.LastDeed!, 30));
        }
        npc.Decide([Job("mop")]);
        return npc;
    }

    private static void Happen(NpcAgent npc, string kinds)
    {
        foreach (var kind in kinds.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            Assert.True(npc.Observe(new(npc.Journal.LastId + 1, 0, "someone", kind, 10)));
            npc.Decide([Job("mop")]);
        }
    }

    private static async Task<SpeechTurn> Ready(string path, NpcAgent npc, Conversation chat, SpeechScheduler queue, Model model)
    {
        SpeechTurn? turn;
        if (path == "direct") turn = npc.TryBeginSpeech(chat, Telling(), new DialogueService(model));
        else
        {
            if (path == "predicted")
            {
                Assert.True(queue.Prefetch(npc, chat, Telling()));
                await Frames(queue, () => model.Sent.Length == 1);
            }
            turn = queue.Request(npc, chat, Telling());
        }
        Assert.NotNull(turn);
        await Frames(queue, () => turn.Ready.IsCompleted);
        Assert.Single(model.Sent);
        return turn;
    }

    private static async Task<(SpeechCue? Cue, bool Shown)> Open(NpcAgent npc)
    {
        var chat = new Conversation(npc.Id, "owner");
        var turn = npc.TryBeginSpeech(chat, Telling(), new DialogueService(new Model()));
        if (turn == null) return default;
        await turn.Ready;
        return (turn.Cue, npc.TryPresentSpeech(turn, chat, Telling(), out _));
    }

    private static AgentSnapshot Json(NpcAgent npc) =>
        System.Text.Json.JsonSerializer.Deserialize<AgentSnapshot>(System.Text.Json.JsonSerializer.Serialize(npc.Capture("g")))!;

    [Theory]
    [InlineData("direct", "fresh", true)]
    [InlineData("direct", "secret", false)]
    [InlineData("direct", "gone", false)]
    [InlineData("direct", "reworded", false)]
    [InlineData("direct", "other cue reworded", true)]
    [InlineData("request", "fresh", true)]
    [InlineData("request", "secret", false)]
    [InlineData("request", "gone", false)]
    [InlineData("request", "reworded", false)]
    [InlineData("request", "other cue reworded", true)]
    [InlineData("predicted", "fresh", true)]
    [InlineData("predicted", "secret", false)]
    [InlineData("predicted", "gone", false)]
    [InlineData("predicted", "reworded", false)]
    [InlineData("predicted", "other cue reworded", true)]
    public async Task TheSceneOfTheMomentDecidesWhetherAMotiveMayBeShown(string path, string change, bool kept)
    {
        using var npc = Worker(letDown: true);
        var model = new Model();
        using var queue = new SpeechScheduler(new DialogueService(model));
        var chat = new Conversation("a", "owner");
        var turn = await Ready(path, npc, chat, queue, model);
        var now = change switch
        {
            "fresh" => Telling(),
            "secret" => Telling(conflict: null),
            "gone" => Plain,
            "reworded" => Telling(conflict: Tired),
            _ => Telling(food: Tired)
        };
        Assert.Equal(kept, npc.TryPresentSpeech(turn, chat, now, out var line));
        Assert.Equal((kept, kept ? 1 : 0, kept ? 0L : null), (line != null, chat.Lines.Count, npc.LastSpokeAt));
        if (kept) Assert.Equal(SpeechCueKind.Conflict, Assert.Single(npc.UsedMotives).Kind);
        else
        {
            Assert.Empty(npc.UsedMotives);
            Assert.Equal((new SpeechCue(SpeechCueKind.Conflict, "milk", null, 1), true), await Open(npc));
        }
    }

    [Theory]
    [InlineData("prefetch", false)]
    [InlineData("request", false)]
    [InlineData("prefetch", true)]
    [InlineData("request", true)]
    public async Task HidingAMotiveTakesBackItsPredictionAndNoOther(string call, bool generating)
    {
        using var npc = Worker(letDown: true);
        using var other = Worker("b");
        var model = new Model(held: true);
        using var queue = new SpeechScheduler(new DialogueService(model));
        var chat = new Conversation("a", "owner");
        Assert.True(queue.Prefetch(npc, chat, Telling()));
        if (generating) await Frames(queue, () => model.Sent.Length == 1);
        Assert.True(queue.Prefetch(npc, new Conversation("a", "guest"), Telling(food: Tired) with { Listener = "guest" }));
        Assert.True(queue.Prefetch(other, new Conversation("b", "owner"), Telling()));

        var hidden = Telling(null, null);
        if (call == "prefetch") Assert.False(queue.Prefetch(npc, chat, hidden));
        else Assert.Null(queue.Request(npc, chat, hidden));
        model.Release();
        int before = generating ? 1 : 0;
        await Frames(queue, () => model.Sent.Length == before + 2);
        for (int i = 0; i < 20; i++) { queue.Pump(); await Task.Delay(1); }
        var rest = model.Sent[before..];
        Assert.Equal(2, rest.Length);
        Assert.DoesNotContain(rest, s => s.Contains(Sorry));
        Assert.Contains(Tired, rest[0]);
        Assert.Contains(Hungry, rest[1]);

        var turn = queue.Request(npc, chat, Telling())!;
        await Frames(queue, () => turn.Ready.IsCompleted);
        Assert.Equal(before + 3, model.Sent.Length);
        Assert.True(npc.TryPresentSpeech(turn, chat, Telling(), out _));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task APredictionFollowsTheSceneWhileTheNpcAwaitsAnotherLine(bool hide)
    {
        using var npc = Worker(letDown: true);
        using var other = Worker("b");
        var model = new Model();
        using var queue = new SpeechScheduler(new DialogueService(model));
        var chat = new Conversation("a", "owner");
        Assert.True(queue.Prefetch(npc, chat, Telling()));
        Assert.NotNull(npc.TryBeginSpeech(new Conversation("a", "guest"), Plain with { Listener = "guest", OnlyNewMotive = false }, new DialogueService(new Model(held: true))));
        Assert.False(queue.Prefetch(npc, chat, hide ? Telling(null, null) : Telling()));
        Assert.True(queue.Prefetch(other, new Conversation("b", "owner"), Telling()));
        await Frames(queue, () => model.Sent.Length > 0);
        Assert.Contains(hide ? Hungry : Sorry, model.Sent[0]);
    }

    [Fact]
    public async Task AQueuedPredictionWithTheSameWordsIsSentOnce()
    {
        using var npc = Worker(letDown: true);
        var model = new Model();
        using var queue = new SpeechScheduler(new DialogueService(model));
        var chat = new Conversation("a", "owner");
        Assert.True(queue.Prefetch(npc, chat, Telling()));
        Assert.True(queue.Prefetch(npc, chat, Telling()));
        var turn = queue.Request(npc, chat, Telling())!;
        await Frames(queue, () => turn.Ready.IsCompleted);
        Assert.Contains(Sorry, Assert.Single(model.Sent));
        Assert.True(npc.TryPresentSpeech(turn, chat, Telling(), out _));
    }

    [Theory]
    [InlineData("", false, false)]
    [InlineData("", false, true)]
    [InlineData("smell", false, false)]
    [InlineData("smell", false, true)]
    [InlineData("meal smell", true, false)]
    [InlineData("meal smell", true, true)]
    [InlineData("fall nap", true, false)]
    [InlineData("fall nap", true, true)]
    public async Task AGoalFormedAnewInTheSameTickMayBeToldAgain(string kinds, bool anew, bool reload)
    {
        var npc = Worker();
        void Load()
        {
            if (!reload) return;
            var saved = Json(npc);
            npc.Dispose();
            npc = NpcAgent.Restore("g", "a", saved);
        }
        var hunger = new SpeechCue(SpeechCueKind.Goal, "food", null, 0);
        Assert.Equal((hunger, true), await Open(npc));
        Load();
        Assert.Equal(default, await Open(npc));
        foreach (var kind in kinds.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            Assert.True(npc.Observe(new(npc.Journal.LastId + 1, 0, "someone", kind, 10)));
            Load();
            npc.Decide([Job("mop")]);
            Load();
        }
        Assert.Equal(new NeedGoal("food", 0), npc.CurrentGoal);
        Assert.Equal(anew ? (hunger, true) : default, await Open(npc));
        Load();
        Assert.Equal(default, await Open(npc));
        Assert.Equal(new UsedMotive("owner", SpeechCueKind.Goal, "food", 0), Assert.Single(npc.UsedMotives));
        npc.Dispose();
    }

    [Theory]
    [InlineData("direct", "meal smell", false)]
    [InlineData("direct", "fall nap", false)]
    [InlineData("direct", "smell", true)]
    [InlineData("request", "meal smell", false)]
    [InlineData("request", "smell", true)]
    [InlineData("predicted", "meal smell", false)]
    [InlineData("predicted", "smell", true)]
    public async Task ALineForAnEndedGoalDoesNotSpeakForTheNextOne(string path, string kinds, bool kept)
    {
        using var npc = Worker();
        var model = new Model();
        using var queue = new SpeechScheduler(new DialogueService(model));
        var chat = new Conversation("a", "owner");
        var turn = await Ready(path, npc, chat, queue, model);
        Happen(npc, kinds);
        Assert.Equal(kept, npc.TryPresentSpeech(turn, chat, Telling(), out _));
        Assert.Equal(kept ? 1 : 0, npc.UsedMotives.Count);
        Assert.Equal(!kept, (await Open(npc)).Shown);
    }

    [Theory]
    [InlineData("meal smell", 2)]
    [InlineData("smell", 1)]
    public async Task APredictionForAnEndedGoalIsNotInherited(string kinds, int calls)
    {
        using var npc = Worker();
        var model = new Model(held: true);
        using var queue = new SpeechScheduler(new DialogueService(model));
        var chat = new Conversation("a", "owner");
        Assert.True(queue.Prefetch(npc, chat, Telling()));
        await Frames(queue, () => model.Sent.Length == 1);
        Happen(npc, kinds);
        var turn = queue.Request(npc, chat, Telling())!;
        model.Release();
        await Frames(queue, () => turn.Ready.IsCompleted);
        Assert.Equal(calls, model.Sent.Length);
        Assert.True(npc.TryPresentSpeech(turn, chat, Telling(), out _));
    }

    // 이전 빌드는 목표가 끝난 뒤에도 그 목표로 한 말을 저장에 남겼다.
    [Fact]
    public async Task AnOlderSaveThatStillListsAnEndedGoalDoesNotSilenceTheNextOne()
    {
        using var before = Worker();
        await Open(before);
        var told = before.UsedMotives;
        before.Observe(new(1, 0, "cook", "meal", 10));
        var old = Json(before) with { UsedMotives = told };
        Assert.Null(old.CurrentGoal);
        using var npc = NpcAgent.Restore("g", "a", old);
        Assert.Equal(told, npc.UsedMotives);
        Happen(npc, "smell");
        Assert.Equal((new SpeechCue(SpeechCueKind.Goal, "food", null, 0), true), await Open(npc));
    }

    // 단일 DLL은 직렬화 특성을 참조하지 않아 쓰지 않는 필드도 null로 적는다. 빠진다고 약속하지 않도록 두 빌드의 모양을 그대로 고정한다.
    [Fact]
    public void ASaveWithoutAutonomyHasOneExactShapePerBuild()
    {
        const string omitted = "\"LastSpokeAt\":null}", nulls =
            "\"LastSpokeAt\":null,\"Needs\":null,\"CurrentGoal\":null,\"HandledEvents\":null,\"Bonds\":null,\"Lessons\":null,\"UsedMotives\":null}";
        bool portable = typeof(NpcAgent).Assembly.GetCustomAttributes(typeof(System.Runtime.Versioning.TargetFrameworkAttribute), false)
            .Cast<System.Runtime.Versioning.TargetFrameworkAttribute>().Single().FrameworkName.StartsWith(".NETStandard", StringComparison.Ordinal);
        using var npc = new NpcAgent("a");
        var json = System.Text.Json.JsonSerializer.Serialize(npc.Capture("g"));
        var written = portable ? nulls : omitted;
        Assert.StartsWith("{\"Version\":2,\"Game\":\"g\",", json);
        Assert.EndsWith(written, json);
        Assert.Equal(portable, json.Contains("UsedMotives"));
        foreach (var form in new[] { omitted, nulls })
        {
            using var loaded = NpcAgent.Restore("g", "a", System.Text.Json.JsonSerializer.Deserialize<AgentSnapshot>(json[..^written.Length] + form)!);
            Assert.Equal(json, System.Text.Json.JsonSerializer.Serialize(loaded.Capture("g")));
        }
    }
}
