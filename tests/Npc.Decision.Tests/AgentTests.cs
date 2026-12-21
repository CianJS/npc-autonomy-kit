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
