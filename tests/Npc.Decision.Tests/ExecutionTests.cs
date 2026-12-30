using System.Text.Json.Nodes;
using Npc.Decision;
using Npc.Execution;
using Npc.Persistence;
using Samples.Cafe;
using Samples.Rpg;
using Xunit;

namespace Autonomy.Tests;

public class ExecutionTests
{
    private static Companion Crossing()
    {
        var npc = new Companion("A");
        Assert.True(npc.TryStart(npc.Plan("cross")));
        return npc;
    }

    internal static Companion Proposal()
    {
        var ally = new Companion("A");
        ally.Receive(new(1, 1, "left", "player", [], TargetId: "A"));
        Assert.True(ally.TryStart(ally.Plan("cross")));
        return ally;
    }

    [Fact]
    public void RestoredProposalRequiresFreshApprovalAndTwoTicks()
    {
        var old = Proposal();
        var before = old.Runner.CurrentToken;
        var npc = Companion.Load(old.Save());
        Assert.NotEqual(old.Runner.Generation, npc.Runner.Generation);
        Assert.Equal(old.Runner.State.Version, npc.Runner.State.Version);
        Assert.Equal(old.Runner.State.Current, npc.Runner.State.Current);
        var job = npc.Runner.State.Current!;
        Assert.Equal(("cross", "player", "bridge"), (job.Order.RequestedId, job.Order.RequesterId, job.Order.TargetId));
        Assert.Equal((CommandResult.Refused, "suggest", "left_behind", "E1"),
            (job.Command, job.ActionId, job.Reason, job.EvidenceId));
        npc.AdvanceTo(21);
        var consent = npc.Runner.CurrentToken;
        Assert.True(npc.AwaitingConsent);
        Assert.False(npc.TryComplete(consent));
        Assert.False(npc.TryPause(consent));
        Assert.False(npc.TryApprove(before));
        Assert.True(npc.TryApprove(consent));
        Assert.False(npc.TryApprove(consent));
        Assert.False(npc.AwaitingConsent);
        var running = npc.Runner.CurrentToken;
        npc.AdvanceTo(22);
        Assert.False(npc.TryComplete(running));
        npc.AdvanceTo(23);
        Assert.False(npc.TryComplete(consent));
        Assert.True(npc.TryComplete(running));
        Assert.False(npc.TryComplete(running));
        Assert.Equal(EndStatus.Completed, npc.Runner.State.Last!.Status);
        Assert.Single(npc.Actor.Recall("player", "left"));
    }

    [Fact]
    public void CancellingHandoffDoesNotServeOrApprove()
    {
        var worker = new Worker("A", 80);
        Assert.True(worker.TryStart(worker.Plan(true, 90, "serve")));
        var restored = Worker.Load(worker.Save());
        Assert.True(restored.RequestedHelp);
        var token = restored.Runner.CurrentToken;
        Assert.False(restored.TryComplete(token));
        Assert.True(restored.TryCancel(token));
        Assert.False(restored.TryApprove(token));
        Assert.False(restored.TryCancel(token));
        Assert.Null(restored.TaskInProgress);
        Assert.Equal(EndStatus.Cancelled, restored.Runner.State.Last!.Status);
        Assert.Equal("rest", restored.Plan(true, 90, "serve").SelectedId);
    }

    [Fact]
    public void TargetMustStillExistOnApprovalAndCompletion()
    {
        var npc = Proposal();
        npc.SetBridge(false);
        Assert.False(npc.TryApprove(npc.Runner.CurrentToken));
        Assert.Equal("target_unavailable", npc.Runner.State.Last!.Reason);
        var employee = new Worker("A", 80);
        Assert.True(employee.TryStart(employee.Plan(true, 90, "serve")));
        Assert.True(employee.TryApprove(employee.Runner.CurrentToken));
        employee.SetCustomer(false);
        Assert.False(employee.TryComplete(employee.Runner.CurrentToken));
        Assert.Equal(EndStatus.Failed, employee.Runner.State.Last!.Status);
        Assert.Null(employee.TaskInProgress);
    }

    [Fact]
    public void InterruptedWorkSurvivesAnotherActionAndSave()
    {
        var npc = Crossing();
        var first = npc.Runner.CurrentToken;
        npc.AdvanceTo(1);
        Assert.True(npc.TryPause(first));
        var oldPause = npc.Runner.SuspendedToken;
        var other = npc.Plan("cross");
        Assert.Equal(CommandResult.Unavailable, other.Command);
        Assert.Equal("suspended", other.Reason);
        Assert.Equal("follow", other.SelectedId);
        Assert.True(npc.TryStart(other));
        Assert.False(npc.TryPause(npc.Runner.CurrentToken));
        Assert.False(npc.TryResume(oldPause));
        var loaded = Companion.Load(npc.Save());
        loaded.AdvanceTo(12);
        Assert.Equal(2, loaded.Runner.State.Suspended!.Remaining);
        Assert.True(loaded.TryComplete(loaded.Runner.CurrentToken));
        Assert.False(loaded.TryResume(oldPause));
        Assert.True(loaded.TryResume(loaded.Runner.SuspendedToken));
        Assert.Equal("cross", loaded.ActiveAction);
        Assert.False(loaded.TryComplete(loaded.Runner.CurrentToken));
        loaded.AdvanceTo(14);
        Assert.False(loaded.TryComplete(first));
        Assert.True(loaded.TryComplete(loaded.Runner.CurrentToken));
    }

    [Fact]
    public void ClosedBridgeBlocksResumeAndClearsInterruptedWork()
    {
        var npc = Crossing();
        Assert.True(npc.TryPause(npc.Runner.CurrentToken));
        npc.SetBridge(false);
        Assert.False(npc.TryResume(npc.Runner.SuspendedToken));
        Assert.Null(npc.Runner.State.Suspended);
        Assert.Equal(EndStatus.Failed, npc.Runner.State.Last!.Status);
    }

    [Fact]
    public void RetryDelayAndBudgetSurviveReloadAndTerminalFailure()
    {
        var npc = Crossing();
        var attempt = npc.Runner.CurrentToken;
        Assert.True(npc.TryFail(attempt, "path_changed"));
        Assert.False(npc.TryFail(attempt, "again"));
        Assert.False(npc.TryRetry(npc.Runner.CurrentToken));
        npc.AdvanceTo(1);
        var loaded = Companion.Load(npc.Save());
        Assert.Equal(1, loaded.Runner.State.Current!.RetryIn);
        Assert.Equal("path_changed", loaded.Runner.State.Current.LastFailure);
        Assert.False(loaded.TryRetry(loaded.Runner.CurrentToken));
        loaded.AdvanceTo(2);
        Assert.False(loaded.TryRetry(npc.Runner.CurrentToken));
        Assert.True(loaded.TryRetry(loaded.Runner.CurrentToken));
        var final = Companion.Load(loaded.Save());
        Assert.Equal(1, final.Runner.State.Current!.Retries);
        Assert.Equal(3, final.Runner.State.Current.Remaining);
        Assert.True(final.TryFail(final.Runner.CurrentToken, "still_blocked"));
        Assert.Null(final.ActiveAction);
        Assert.Equal((EndStatus.Failed, "still_blocked"),
            (final.Runner.State.Last!.Status, final.Runner.State.Last.Reason));
        Assert.Equal("cooldown", final.Plan("cross").Reason);
        final.AdvanceTo(4);
        Assert.Equal("cross", final.Plan("cross").SelectedId);
    }

    [Fact]
    public void RetryChecksTheLiveTarget()
    {
        var npc = Crossing();
        Assert.True(npc.TryFail(npc.Runner.CurrentToken, "busy"));
        npc.AdvanceTo(2);
        npc.SetBridge(false);
        Assert.False(npc.TryRetry(npc.Runner.CurrentToken));
        Assert.Equal("target_unavailable", npc.Runner.State.Last!.Reason);
    }

    [Fact]
    public void TenDecisionsCannotRepeatHelpDuringCooldownButOtherTargetsRemainEligible()
    {
        var worker = new Worker("A", 50);
        worker.Receive(new(1, 1, "covered", "B", [], TargetId: "A"));
        worker.Receive(new(2, 1, "covered", "C", [], TargetId: "A"));
        Assert.True(worker.TryStart(worker.PlanHelp("B")));
        Assert.Equal("help", worker.TaskInProgress);
        Assert.Null(worker.PlanHelp("B").SelectedId);
        worker.AdvanceTo(2);
        Assert.True(worker.TryComplete(worker.Runner.CurrentToken));
        var loaded = Worker.Load(worker.Save());
        for (int i = 0; i < 10; i++)
        {
            var next = loaded.PlanHelp("B");
            Assert.Equal("rest", next.SelectedId);
            Assert.Equal(Evaluation.Block("cooldown"), next.Trace.Single(t => t.Id == "help").Evaluation);
        }
        Assert.Equal("help", loaded.PlanHelp("C").SelectedId);
        loaded.AdvanceTo(5);
        Assert.False(loaded.Runner.Available("help", "B"));
        loaded.AdvanceTo(6);
        Assert.True(loaded.Runner.Available("help", "B"));
        Assert.Empty(loaded.Runner.State.Cooldowns);
    }

    [Fact]
    public void RestoringPendingInputPreservesLogicalIdAndForcesNewDecision()
    {
        var npc = new Companion("A");
        var old = npc.Plan("cross");
        var loaded = Companion.Load(npc.Save());
        Assert.False(loaded.TryStart(old));
        var first = loaded.Reevaluate();
        var second = loaded.Reevaluate();
        Assert.NotEqual(old.Revision, first.Revision);
        Assert.NotEqual(first.Revision, second.Revision);
        Assert.False(loaded.TryStart(first));
        Assert.True(loaded.TryStart(second));
        Assert.Equal(npc.Runner.State.Pending, loaded.Runner.State.Current!.Order);
        Assert.Null(loaded.Runner.State.Pending);
        Assert.Throws<InvalidOperationException>(() => loaded.Reevaluate());
    }

    [Fact]
    public void WorldAndObservedEventChangesInvalidatePendingInput()
    {
        var npc = new Companion("A");
        var old = npc.Plan("cross");
        npc.SetBridge(false);
        Assert.False(npc.TryStart(old));
        var pending = npc.Plan("cross");
        npc.Receive(new(1, 0, "left", "player", [], TargetId: "A"));
        Assert.False(npc.TryStart(pending));
        var next = npc.Plan("talk");
        Assert.True(npc.TryStart(next));
        Assert.Equal("E1", npc.Runner.State.Current!.EvidenceId);
        Assert.Equal("cool_off", npc.ActiveAction);
    }

    [Fact]
    public void TimeCanJumpButCannotReverseOrTriggerAnEffectTwice()
    {
        var npc = Crossing();
        npc.AdvanceTo(long.MaxValue);
        Assert.Throws<ArgumentOutOfRangeException>(() => npc.AdvanceTo(1));
        Assert.Equal(long.MaxValue, npc.Actor.Journal.Tick);
        var token = npc.Runner.CurrentToken;
        Assert.True(npc.TryComplete(token));
        Assert.False(npc.TryComplete(token));
        Assert.Equal(long.MaxValue, npc.Runner.State.Last!.Tick);
    }

    [Fact]
    public void AnotherCustomerCannotReceiveTheOldServiceEvenAfterLoading()
    {
        var a = new Worker("A", 60);
        Assert.True(a.TryStart(a.Plan(true, 10, "serve", "order-1")));
        a.SetCustomer(false);
        a.SetCustomer(true, "order-2");
        var loaded = Worker.Load(a.Save());
        loaded.AdvanceTo(2);
        Assert.False(loaded.TryComplete(loaded.Runner.CurrentToken));
        Assert.Equal("target_unavailable", loaded.Runner.State.Last!.Reason);
        Assert.True(loaded.TryStart(loaded.Plan(true, 10, "serve", "order-2")));
        Assert.Equal("order-2", loaded.Runner.State.Current!.TargetId);
    }

    [Fact]
    public void FallbackChoiceBindsTheSelectedActionsActualTarget()
    {
        var worker = new Worker("A", 80);
        worker.SetCustomer(true, "customer-77");
        Assert.True(worker.TryStart(worker.PlanHelp("B", 10)));
        var active = Worker.Load(worker.Save()).Runner.State.Current!;
        Assert.Equal("B", active.Order.TargetId);
        Assert.Equal("serve", active.ActionId);
        Assert.Equal("customer-77", active.TargetId);
    }

    [Fact]
    public void RepeatedWorldStateDoesNotInvalidateAnOtherwiseFreshDecision()
    {
        var npc = new Companion("A");
        npc.SetBridge(false);
        var decision = npc.Plan("cross");
        Assert.Equal("blocked_path", decision.Reason);
        npc.SetBridge(false);
        Assert.True(npc.TryStart(decision));
        Assert.Equal("follow", npc.ActiveAction);
    }

    public sealed record Doors(string Id, long Tick) : INpcState;

    private static bool DoorExists(Activity job) => job.TargetId is "door-A" or "door-B";

    private static readonly ActionRule Open = new("open", _ => Evaluation.Allow(1, "allowed"));

    [Fact]
    public void AmbiguousExecutionEvidenceIsRejectedWithoutSpendingTheObservation()
    {
        var (runner, plan) = OpenDoorA(Open);
        var duplicate = plan with { Trace = [.. plan.Trace, new("open", Evaluation.Block("locked"))] };
        Assert.False(runner.TryStart(duplicate, new ActionPolicy(), DoorExists));
        Assert.True(runner.TryStart(plan, new ActionPolicy(), DoorExists));
    }

    private static (ActionRunner Runner, Npc.Decision.Decision Plan) OpenDoorA(params IActionRule[] rules)
    {
        var runner = new ActionRunner("npc");
        var revision = runner.Observe("open", "door-A", "player");
        var plan = new Decider().Decide(new NpcInput("npc", revision, "open", new Dictionary<string, int>(), []), rules);
        return (runner, plan);
    }

    // "npc"는 실행자 자신이다. 다른 대상에게 쓰라고 수락한 행동을 자신에게 돌리는 경우도 막는다.
    [Theory]
    [InlineData("door-B")]
    [InlineData("npc")]
    public void AcceptedOrderCannotStartOnAnotherTarget(string other)
    {
        var (runner, plan) = OpenDoorA(Open);
        Assert.Equal(CommandResult.Accepted, plan.Command);
        Assert.False(runner.TryStart(plan, new ActionPolicy(), _ => true, _ => other));
        Assert.Null(runner.State.Current);
        Assert.True(runner.TryStart(plan, new ActionPolicy(), DoorExists, _ => "door-A"));
        Assert.Equal("door-A", runner.State.Current!.TargetId);
    }

    [Theory]
    [InlineData(false, "door-B")]
    [InlineData(true, "door-B")]
    [InlineData(false, "npc")]
    [InlineData(true, "npc")]
    public void SavedAcceptedOrderCannotMoveToAnotherTarget(bool suspended, string other)
    {
        var (runner, plan) = OpenDoorA(Open);
        Assert.True(runner.TryStart(plan, new ActionPolicy(), DoorExists, _ => "door-A"));
        if (suspended) Assert.True(runner.TryPause(runner.CurrentToken));
        var saved = Checkpoint<Doors>.Save("doors", new("npc", 0), runner);
        var root = JsonNode.Parse(saved)!;
        root["Execution"]![suspended ? "Suspended" : "Current"]!["TargetId"] = other;
        Assert.Throws<InvalidDataException>(() => Checkpoint<Doors>.Load("doors", root.ToJsonString()));
        var state = runner.State;
        var moved = suspended ? state with { Suspended = state.Suspended! with { TargetId = other } }
            : state with { Current = state.Current! with { TargetId = other } };
        Assert.Throws<InvalidDataException>(() => new ActionRunner(moved));

        var loaded = new ActionRunner(Checkpoint<Doors>.Load("doors", saved).Execution);
        if (suspended) Assert.True(loaded.TryResume(loaded.SuspendedToken, DoorExists));
        Assert.Equal("door-A", loaded.State.Current!.TargetId);
        Assert.True(loaded.TryComplete(loaded.CurrentToken, DoorExists));
    }

    [Fact]
    public void RefusedOrderMayStillChooseAnotherTarget()
    {
        var (runner, plan) = OpenDoorA(new ActionRule("open", _ => Evaluation.Refuse("locked")),
            new ActionRule("wait", _ => Evaluation.Allow(1, "safe")));
        Assert.Equal((CommandResult.Refused, "wait"), (plan.Command, plan.SelectedId));
        Assert.True(runner.TryStart(plan, new ActionPolicy(), DoorExists, _ => "door-B"));
        var loaded = new ActionRunner(Checkpoint<Doors>.Load("doors",
            Checkpoint<Doors>.Save("doors", new("npc", 0), runner)).Execution);
        Assert.Equal("door-B", loaded.State.Current!.TargetId);
        Assert.True(loaded.TryComplete(loaded.CurrentToken, DoorExists));
    }

    [Theory]
    [InlineData("rest")]
    [InlineData("tidy")]
    [InlineData("serve")]
    public void CafeSelfCareAndServiceStillCompleteAfterLoading(string request)
    {
        var worker = new Worker("barista", 70);
        Assert.True(worker.TryStart(worker.Plan(true, 70, request, "order-17")));
        var loaded = Worker.Load(worker.Save());
        var job = loaded.Runner.State.Current!;
        var target = request == "serve" ? "order-17" : "barista";
        Assert.Equal((CommandResult.Accepted, request), (job.Command, job.ActionId));
        Assert.Equal((target, target), (job.Order.TargetId, job.TargetId));
        Assert.Equal("order-17", loaded.World.CustomerId);
        loaded.AdvanceTo(2);
        Assert.True(loaded.TryComplete(loaded.Runner.CurrentToken));
    }

    // 0.5 카페 저장본은 휴식·정리 명령의 대상을 손님 주문으로 기록했다.
    [Theory]
    [InlineData("rest", false)]
    [InlineData("tidy", false)]
    [InlineData("rest", true)]
    public void Cafe05SelfCareSaveStillLoadsAndCompletes(string request, bool suspended)
    {
        var worker = new Worker("barista", 70);
        Assert.True(worker.TryStart(worker.Plan(true, 70, request, "order-17")));
        if (suspended) Assert.True(worker.TryPause(worker.Runner.CurrentToken));
        var root = JsonNode.Parse(worker.Save())!;
        root["Execution"]![suspended ? "Suspended" : "Current"]!["Order"]!["TargetId"] = "order-17";
        var loaded = Worker.Load(root.ToJsonString());
        if (suspended) Assert.True(loaded.TryResume(loaded.Runner.SuspendedToken));
        var job = loaded.Runner.State.Current!;
        Assert.Equal(("barista", "barista"), (job.Order.TargetId, job.TargetId));
        loaded.AdvanceTo(2);
        Assert.True(loaded.TryComplete(loaded.Runner.CurrentToken));
    }

    [Fact]
    public void Cafe05PendingSelfCareRequestStillLoads()
    {
        var worker = new Worker("barista", 70);
        worker.Plan(true, 70, "rest", "order-17");
        var root = JsonNode.Parse(worker.Save())!;
        root["Execution"]!["Pending"]!["TargetId"] = "order-17";
        var loaded = Worker.Load(root.ToJsonString());
        Assert.Equal("barista", loaded.Runner.State.Pending!.TargetId);
        Assert.True(loaded.TryStart(loaded.Reevaluate()));
        Assert.Equal(("rest", "barista"), (loaded.TaskInProgress, loaded.Runner.State.Current!.Order.TargetId));
    }

    [Theory]
    [InlineData("other-order")]
    [InlineData(null)]
    public void Cafe05PendingMigrationRequiresCurrentCustomer(string? target)
    {
        var worker = new Worker("barista", 70);
        worker.Plan(true, 70, "rest", "order-17");
        var root = JsonNode.Parse(worker.Save())!;
        root["Execution"]!["Pending"]!["TargetId"] = target;
        Assert.Throws<InvalidDataException>(() => Worker.Load(root.ToJsonString()));
    }

    [Theory]
    [InlineData("serve", "TargetId", "order-99")]
    [InlineData("rest", "TargetId", "order-17")]
    [InlineData("rest", "OrderTargetId", "order-99")]
    public void CafeLegacyReadDoesNotAcceptOtherMovedTargets(string request, string field, string value)
    {
        var worker = new Worker("barista", 70);
        Assert.True(worker.TryStart(worker.Plan(true, 70, request, "order-17")));
        var root = JsonNode.Parse(worker.Save())!;
        var current = root["Execution"]!["Current"]!;
        if (field == "TargetId") current["TargetId"] = value;
        else
        {
            // 일반 저장본의 주문 대상만 바꾸면 0.5 형식과 같다. 실제 대상까지 바꾸면 거부해야 한다.
            current["Order"]!["TargetId"] = value;
            current["TargetId"] = "someone";
        }
        Assert.Throws<InvalidDataException>(() => Worker.Load(root.ToJsonString()));
    }

    [Fact]
    public void ReplacingAColleaguePreventsCompletion()
    {
        var worker = new Worker("A", 50);
        worker.Receive(new(1, 1, "covered", "B", [], TargetId: "A"));
        Assert.True(worker.TryStart(worker.PlanHelp("B")));
        worker.SetColleague("C");
        worker.AdvanceTo(2);
        Assert.False(worker.TryComplete(worker.Runner.CurrentToken));
        Assert.Equal(EndStatus.Failed, worker.Runner.State.Last!.Status);
    }
}
