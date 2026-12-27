using System.Text.Json;
using Npc.Autonomy;
using Npc.Decision;
using Npc.Execution;
using Xunit;

namespace Tests;

public sealed class TakeoverTests
{
    private static Opportunity Job(string id, string? target, Evaluation? answer = null, ActionPolicy? policy = null) =>
        new(id, target, new(id, 0), _ => answer ?? Evaluation.Allow(50, "free"), policy ?? new ActionPolicy(9));

    // 복도 일을 멈춰 두고 마당 일을 하는 중이다. 멈춘 일은 예약을 쥐지 않는다.
    private static NpcAgent Working(WorkBoard board)
    {
        var npc = new NpcAgent("a", board: board);
        Assert.True(npc.TryStart(npc.Decide([Job("mop", "hall")]), _ => true));
        Assert.True(npc.TryPause(npc.CurrentToken));
        Assert.True(npc.TryStart(npc.Decide([Job("sweep", "yard")]), _ => true));
        return npc;
    }

    private static (Activity?, Activity?, Guid, Guid, Outcome?, Deed?, int) Work(NpcAgent npc) => (npc.Execution.Current, npc.Execution.Suspended,
        npc.CurrentToken, npc.SuspendedToken, npc.Execution.Last, npc.LastDeed, npc.Execution.Cooldowns.Count());

    [Theory]
    [InlineData("refused", CommandResult.Refused, "no")]
    [InlineData("blocked", CommandResult.Unavailable, "locked")]
    [InlineData("reserved", CommandResult.Unavailable, "reserved")]
    [InlineData("taken late", CommandResult.Accepted, "free")]
    [InlineData("vetoed", CommandResult.Accepted, "free")]
    [InlineData("current", CommandResult.Unavailable, "busy")]
    [InlineData("suspended", CommandResult.Unavailable, "suspended")]
    public void AnOrderThatDoesNotStartChangesNoWorkOrClaim(string why, CommandResult command, string reason)
    {
        var board = new WorkBoard();
        using var npc = Working(board);
        if (why == "reserved") Assert.NotNull(board.TryReserve("gate", "b"));
        var order = why switch
        {
            "refused" => Job("guard", "gate", Evaluation.Refuse("no")),
            "blocked" => Job("guard", "gate", Evaluation.Block("locked")),
            "taken late" => Job("guard", "gate") with { Evaluate = _ => { board.TryReserve("gate", "b"); return Evaluation.Allow(50, "free"); } },
            "current" => Job("sweep", "yard"),
            "suspended" => Job("mop", "hall"),
            _ => Job("guard", "gate")
        };
        var work = Work(npc);
        Assert.False(npc.TryTakeOver(order, "b", _ => why != "vetoed", out var plan));
        Assert.Equal((command, reason), (plan.Decision.Command, plan.Decision.Reason));
        Assert.Equal(work, Work(npc));
        Assert.Null(npc.Execution.Pending);
        Assert.False(npc.TryStart(plan, _ => true));
        Assert.Equal(("a", null, why is "reserved" or "taken late" ? "b" : null), (board.OwnerOf("yard"), board.OwnerOf("hall"), board.OwnerOf("gate")));
    }

    [Theory]
    [InlineData("evaluate")]
    [InlineData("valid")]
    [InlineData("policy")]
    public void AnExceptionChangesNoWorkOrClaim(string where)
    {
        var board = new WorkBoard();
        using var npc = Working(board);
        var work = Work(npc);
        var order = Job("guard", "gate", policy: new ActionPolicy(where == "policy" ? -1 : 9));
        if (where == "evaluate") order = order with { Evaluate = _ => throw new InvalidOperationException() };
        Assert.ThrowsAny<Exception>(() => npc.TryTakeOver(order, "b", _ => where == "valid" ? throw new InvalidOperationException() : true, out _));
        Assert.Equal(work, Work(npc));
        Assert.Null(npc.Execution.Pending);
        Assert.Equal(("a", null), (board.OwnerOf("yard"), board.OwnerOf("gate")));
    }

    [Theory]
    [InlineData("gate")]
    [InlineData("yard")]
    [InlineData(null)]
    public void AnAcceptedOrderReplacesBothJobsAndTheirClaim(string? target)
    {
        var board = new WorkBoard();
        using var npc = Working(board);
        var (current, suspended) = (npc.CurrentToken, npc.SuspendedToken);
        Assert.True(npc.TryTakeOver(Job("guard", target), "b", job =>
        {
            Assert.Equal((target, "b", "sweep"), (job.TargetId, job.Order.RequesterId, npc.Execution.Current?.ActionId));
            return true;   // 확정되기 전에는 하던 일과 예약이 남아 있다.
        }, out var plan));
        Assert.Equal(CommandResult.Accepted, plan.Decision.Command);
        Assert.Equal(("guard", CommandResult.Accepted, (long)9), (npc.Execution.Current!.ActionId, npc.Execution.Current.Command, npc.Execution.Current.Remaining));
        Assert.Null(npc.Execution.Suspended);
        Assert.Equal(("sweep", EndStatus.Cancelled, "ordered"), (npc.LastDeed!.ActionId, npc.LastDeed.Status, npc.LastDeed.Reason));
        Assert.False(npc.TryCancel(current) || npc.TryCancel(suspended));
        Assert.Equal((target == "yard" ? "a" : null, target == "gate" ? "a" : null), (board.OwnerOf("yard"), board.OwnerOf("gate")));

        var saved = JsonSerializer.Deserialize<AgentSnapshot>(JsonSerializer.Serialize(npc.Capture("inn")))!;
        using var loaded = NpcAgent.Restore("inn", "a", saved, new WorkBoard());
        Assert.Equal(npc.Execution.Current, loaded.Execution.Current);

        npc.AdvanceTo(9);
        Assert.True(npc.TryComplete(npc.CurrentToken, _ => true));
        Assert.Equal("b", npc.LastDeed.RequesterId);
        Assert.Null(board.OwnerOf("yard") ?? board.OwnerOf("gate"));
    }
}
