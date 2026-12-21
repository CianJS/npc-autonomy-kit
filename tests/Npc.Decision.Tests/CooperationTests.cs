using Npc.Autonomy;
using Npc.Decision;
using Npc.Execution;
using Xunit;

namespace Tests;

public sealed class CooperationTests
{
    // 요청 행동의 대상은 도움을 청할 상대의 ID다. 보드는 같은 상대에게 두 명이 동시에 묻지 못하게 한다.
    private static Opportunity AskFor(string helper, int score = 70) =>
        new("ask:" + helper, helper, new Goal("hall", 10), _ => Evaluation.Allow(score, "short-handed"),
            new ActionPolicy(Duration: 1, Cooldown: 3));

    private static readonly Opportunity Serve =
        new("serve", "table:1", new Goal("hall", 10), _ => Evaluation.Allow(50, "guests waiting"));

    private static Opportunity[] HelperDuties(Func<NpcInput, Evaluation>? help = null, string table = "table:2",
        ActionPolicy? policy = null) =>
    [
        new("help", table, new Goal("hall", 10), help ?? (_ => Evaluation.Allow(20, "free hands")), policy),
        new("rest", null, new Goal("rest", 0), _ => Evaluation.Allow(10, "tired"))
    ];

    // 요청 행동을 시작하고 완료할 차례까지 진행한다.
    private static Guid Ready(NpcAgent asker, string helper)
    {
        Assert.True(asker.TryStart(asker.Decide([AskFor(helper)]), _ => true));
        asker.AdvanceTo(asker.Tick + 1);
        return asker.CurrentToken;
    }

    private static Handoff Help(NpcAgent asker, Guid token, NpcAgent helper, Opportunity[]? duties = null,
        string request = "help", string? target = "table:2", Func<Activity, bool>? valid = null) =>
        asker.Ask(token, "ask:" + helper.Id, helper, duties ?? HelperDuties(), request, target, valid ?? (_ => true));

    [Fact]
    public void AcceptedRequestStartsExactTargetOnceAndAskerMovesOn()
    {
        var board = new WorkBoard();
        using var mira = new NpcAgent("mira", board: board);
        using var tobin = new NpcAgent("tobin", board: board);
        Assert.Equal(PursuitStep.Started, mira.Pursue([AskFor("tobin"), Serve], _ => true).Step);
        Assert.Equal("mira", board.OwnerOf("tobin"));
        mira.AdvanceTo(1);
        var token = mira.CurrentToken;

        var handoff = Help(mira, token, tobin);
        Assert.Equal(HandoffStatus.Accepted, handoff.Status);
        Assert.True(handoff.Delivered);
        var job = tobin.Execution.Current!;
        Assert.Equal(("help", "table:2", "table:2", "mira", CommandResult.Accepted, ActionPhase.Running),
            (job.ActionId, job.TargetId, job.Order.TargetId, job.Order.RequesterId, job.Command, job.Phase));
        Assert.Equal("tobin", board.OwnerOf("table:2"));
        Assert.Null(board.OwnerOf("tobin"));
        Assert.Null(mira.Execution.Current);
        Assert.Equal(EndStatus.Completed, mira.Execution.Last!.Status);

        var started = tobin.CurrentToken;
        Assert.Equal(HandoffStatus.Rejected, Help(mira, token, tobin).Status);
        Assert.Equal(started, tobin.CurrentToken);
        Assert.Equal(PursuitStep.Busy, tobin.Pursue(HelperDuties(), _ => true).Step);

        // 완료한 요청의 쿨다운 동안에는 같은 상대에게 다시 묻지 않고 다른 일을 고른다.
        var next = mira.Pursue([AskFor("tobin"), Serve], _ => true);
        Assert.Equal(("serve", "cooldown"), (next.Plan!.Selected!.Id,
            next.Plan.Decision.Trace.Single(t => t.Id == "ask:tobin").Evaluation.Reason));
    }

    [Fact]
    public void AcceptanceOfConsentJobWaitsForApprovalAndTargetlessJobNeedsExplicitNull()
    {
        var board = new WorkBoard();
        using var mira = new NpcAgent("mira", board: board);
        using var tobin = new NpcAgent("tobin", board: board);
        var consent = HelperDuties(policy: new ActionPolicy(NeedsConsent: true));
        Assert.Equal(HandoffStatus.Accepted, Help(mira, Ready(mira, "tobin"), tobin, consent).Status);
        Assert.Equal(ActionPhase.AwaitingConsent, tobin.Execution.Current!.Phase);
        Assert.True(tobin.TryApprove(tobin.CurrentToken, _ => true));
        Assert.Equal(ActionPhase.Running, tobin.Execution.Current!.Phase);

        using var lark = new NpcAgent("lark", board: board);
        Assert.Equal(HandoffStatus.Moved, Help(mira, Ready(mira, "lark"), lark, request: "rest").Status);
        Assert.Null(lark.Execution.Current);
        mira.AdvanceTo(mira.Tick + 3); // 취소된 요청의 쿨다운이 끝난 뒤 다시 묻는다.
        Assert.Equal(HandoffStatus.Accepted, Help(mira, Ready(mira, "lark"), lark, request: "rest", target: null).Status);
        Assert.Equal(("rest", null), (lark.Execution.Current!.ActionId, lark.Execution.Current.TargetId));
    }

    [Fact]
    public void ChangedOrMissingTargetCancelsTheRequestWithoutTouchingTheHelper()
    {
        var board = new WorkBoard();
        using var mira = new NpcAgent("mira", board: board);
        using var tobin = new NpcAgent("tobin", board: board);
        var plan = tobin.Decide(HelperDuties());
        var token = Ready(mira, "tobin");
        var moved = Help(mira, token, tobin, HelperDuties(table: "table:3"));
        Assert.Equal((HandoffStatus.Moved, false), (moved.Status, moved.Delivered));
        Assert.Null(tobin.Execution.Current);
        Assert.Null(board.OwnerOf("table:3"));
        Assert.True(tobin.TryStart(plan, _ => true));
        Assert.Null(mira.Execution.Current);
        Assert.Equal(("ask:tobin", EndStatus.Cancelled, "target_moved"),
            (mira.Execution.Last!.ActionId, mira.Execution.Last.Status, mira.Execution.Last.Reason));
        Assert.Equal(HandoffStatus.Rejected, Help(mira, token, tobin).Status);

        using var lark = new NpcAgent("lark", board: board);
        Assert.Equal(HandoffStatus.Moved, Help(mira, Ready(mira, "lark"), lark, request: "sweep").Status);
        Assert.Null(lark.Execution.Pending);
    }

    [Fact]
    public void RuleOrPolicyErrorsLeaveNoPendingOrderOrClaimAndKeepTheRequest()
    {
        var board = new WorkBoard();
        using var mira = new NpcAgent("mira", board: board);
        using var tobin = new NpcAgent("tobin", board: board);
        var token = Ready(mira, "tobin");

        var broken = HelperDuties(_ => throw new InvalidOperationException("rule"));
        Assert.Throws<InvalidOperationException>(() => Help(mira, token, tobin, broken));
        var badPolicy = HelperDuties(policy: new ActionPolicy(Duration: -1));
        Assert.Throws<ArgumentException>(() => Help(mira, token, tobin, badPolicy));
        Assert.Throws<FormatException>(() =>
            Help(mira, token, tobin, valid: a => a.ActionId == "help" ? throw new FormatException() : true));
        Assert.Throws<FormatException>(() =>
            Help(mira, token, tobin, valid: a => a.ActionId == "ask:tobin" ? throw new FormatException() : true));
        Assert.Null(tobin.Execution.Pending);
        Assert.Null(tobin.Execution.Current);
        Assert.Null(board.OwnerOf("table:2"));
        Assert.Equal(token, mira.CurrentToken);
        Assert.Equal("mira", board.OwnerOf("tobin"));
        Assert.Equal(HandoffStatus.Accepted, Help(mira, token, tobin).Status);
    }

    [Fact]
    public void AskerValidityIsFixedBeforeTheHelperStarts()
    {
        var board = new WorkBoard();
        using var mira = new NpcAgent("mira", board: board);
        using var tobin = new NpcAgent("tobin", board: board);
        var token = Ready(mira, "tobin");
        int calls = 0;
        // 요청할 때 상대가 비어 있어야 한다는 읽기 전용 규칙. 상대가 수락해 시작한 일로 요청이 실패하면 안 된다.
        var handoff = Help(mira, token, tobin,
            valid: a => a.ActionId != "ask:tobin" || (++calls > 0 && tobin.Execution.Current == null));
        Assert.Equal((HandoffStatus.Accepted, 1), (handoff.Status, calls));
        Assert.Equal(EndStatus.Completed, mira.Execution.Last!.Status);
        Assert.Equal("help", tobin.Execution.Current!.ActionId);
        Assert.Empty(tobin.Execution.Cooldowns);
    }

    [Fact]
    public void RefusedOrBlockedRequestStartsNothingAndHelperCanChooseAnotherJob()
    {
        var board = new WorkBoard();
        using var mira = new NpcAgent("mira", board: board);
        using var tobin = new NpcAgent("tobin", board: board);
        var duties = HelperDuties(_ => Evaluation.Refuse("too tired"));
        var refused = Help(mira, Ready(mira, "tobin"), tobin, duties);
        Assert.Equal((HandoffStatus.Refused, true), (refused.Status, refused.Delivered));
        Assert.Equal("rest", refused.Plan!.Selected!.Id);
        Assert.Null(tobin.Execution.Current);
        Assert.Null(tobin.Execution.Pending);
        Assert.False(tobin.TryStart(refused.Plan, _ => true));
        Assert.Equal(PursuitStep.Started, tobin.Pursue(duties, _ => true).Step);
        Assert.Equal("rest", tobin.Execution.Current!.ActionId);

        using var lark = new NpcAgent("lark", board: board);
        using (board.TryReserve("table:2", "player"))
        {
            var taken = Help(mira, Ready(mira, "lark"), lark);
            Assert.Equal((HandoffStatus.Unavailable, "reserved"), (taken.Status, taken.Plan!.Decision.Reason));
        }
        Assert.Null(lark.Execution.Current);

        // 수락했어도 게임이 그 일을 허용하지 않으면 시작하지 않는다. 요청 행동은 전달된 것으로 끝난다.
        using var sena = new NpcAgent("sena", board: board);
        var vetoed = Help(mira, Ready(mira, "sena"), sena, valid: job => job.ActionId != "help");
        Assert.Equal((HandoffStatus.Unavailable, true), (vetoed.Status, vetoed.Delivered));
        Assert.Null(sena.Execution.Current);
        Assert.Null(sena.Execution.Pending);
        Assert.Null(board.OwnerOf("table:2"));
        Assert.Null(mira.Execution.Current);
    }

    [Fact]
    public void BusySuspendedPendingOrLeftHelpersAreNeverOverwritten()
    {
        var board = new WorkBoard();
        using var mira = new NpcAgent("mira", board: board);
        using var tobin = new NpcAgent("tobin", board: board);
        Assert.True(tobin.TryStart(tobin.Decide([HelperDuties()[1]]), _ => true));
        var resting = tobin.CurrentToken;
        var busy = Help(mira, Ready(mira, "tobin"), tobin);
        Assert.Equal((HandoffStatus.Busy, true), (busy.Status, busy.Delivered));
        Assert.Null(busy.Plan);
        Assert.Equal(resting, tobin.CurrentToken);
        Assert.Equal("rest", tobin.Execution.Current!.ActionId);

        using var pausing = new NpcAgent("pausing", board: board);
        Assert.True(pausing.TryStart(pausing.Decide([HelperDuties(table: "table:9", policy: new(Duration: 3))[0]]), _ => true));
        Assert.True(pausing.TryPause(pausing.CurrentToken));
        var paused = pausing.SuspendedToken;
        Assert.Equal(HandoffStatus.Busy, Help(mira, Ready(mira, "pausing"), pausing).Status);
        Assert.Null(pausing.Execution.Current);
        Assert.Equal(paused, pausing.SuspendedToken);

        using var lark = new NpcAgent("lark", board: board);
        var order = lark.Decide(HelperDuties(), request: "rest", requester: "player");
        Assert.Equal(HandoffStatus.Busy, Help(mira, Ready(mira, "lark"), lark).Status);
        Assert.True(lark.TryStart(order, _ => true));
        Assert.Equal(("rest", "player"), (lark.Execution.Current!.ActionId, lark.Execution.Current.Order.RequesterId));

        var sena = new NpcAgent("sena", board: board);
        var token = Ready(mira, "sena");
        sena.Dispose();
        var gone = Help(mira, token, sena);
        Assert.Equal((HandoffStatus.Gone, false), (gone.Status, gone.Delivered));
        Assert.Null(mira.Execution.Current);
        Assert.Equal(("ask:sena", EndStatus.Cancelled, "helper_gone"),
            (mira.Execution.Last!.ActionId, mira.Execution.Last.Status, mira.Execution.Last.Reason));
        Assert.Null(board.OwnerOf("sena"));
    }

    [Fact]
    public void StaleSwappedOrForeignRequestsChangeNothing()
    {
        var board = new WorkBoard();
        using var mira = new NpcAgent("mira", board: board);
        using var tobin = new NpcAgent("tobin", board: board);
        using var lark = new NpcAgent("lark", board: board);
        using var stranger = new NpcAgent("tobin", board: new WorkBoard());
        var token = Ready(mira, "tobin");
        var duties = HelperDuties();

        Assert.Equal(HandoffStatus.Rejected, mira.Ask(token, "ask:tobin", lark, duties, "help", "table:2", _ => true).Status);
        Assert.Equal(HandoffStatus.Rejected, mira.Ask(token, "serve", tobin, duties, "help", "table:2", _ => true).Status);
        Assert.Equal(HandoffStatus.Rejected, mira.Ask(token, "ask:tobin", stranger, duties, "help", "table:2", _ => true).Status);
        Assert.Equal(HandoffStatus.Rejected, mira.Ask(Guid.NewGuid(), "ask:tobin", tobin, duties, "help", "table:2", _ => true).Status);
        Assert.Equal(HandoffStatus.Rejected, mira.Ask(token, "ask:tobin", tobin, duties, "help", "table:2", _ => false).Status);
        Assert.Equal(HandoffStatus.Rejected, mira.Ask(token, "ask:tobin", mira, duties, "help", "table:2", _ => true).Status);
        Assert.Throws<ArgumentException>(() => mira.Ask(token, "ask:tobin", tobin, duties, " ", "table:2", _ => true));
        Assert.Throws<ArgumentException>(() => mira.Ask(token, "ask:tobin", tobin, duties, "help", " ", _ => true));
        Assert.Equal(token, mira.CurrentToken);
        Assert.Null(tobin.Execution.Current);
        Assert.Null(lark.Execution.Current);

        // 완료할 차례가 아닌 요청 행동은 전달하지 않는다.
        using var early = new NpcAgent("early", board: board);
        Assert.True(early.TryStart(early.Decide([AskFor("lark") with { Policy = new ActionPolicy(Duration: 2) }]), _ => true));
        Assert.Equal(HandoffStatus.Rejected, Help(early, early.CurrentToken, lark).Status);

        Assert.True(mira.TryCancel(token));
        Assert.Equal(HandoffStatus.Rejected, Help(mira, token, tobin).Status);
        Assert.Null(tobin.Execution.Current);
    }

    [Fact]
    public void OnlyOneAskerHoldsAHelperAndAnotherNpcTakesOverWhenTheHelperLeaves()
    {
        var board = new WorkBoard();
        using var mira = new NpcAgent("mira", board: board);
        using var sena = new NpcAgent("sena", board: board);
        var tobin = new NpcAgent("tobin", board: board);
        Assert.Equal(PursuitStep.Started, mira.Pursue([AskFor("tobin"), Serve], _ => true).Step);
        var second = sena.Decide([AskFor("tobin"), Serve with { TargetId = "table:3" }]);
        Assert.Equal("serve", second.Selected!.Id);
        Assert.Equal("reserved", second.Decision.Trace.Single(t => t.Id == "ask:tobin").Evaluation.Reason);

        mira.AdvanceTo(1);
        Assert.Equal(HandoffStatus.Accepted, Help(mira, mira.CurrentToken, tobin).Status);
        var old = tobin.CurrentToken;
        tobin.Dispose();
        Assert.Null(board.OwnerOf("table:2"));
        Assert.False(tobin.TryComplete(old, _ => true));

        using var lark = new NpcAgent("lark", board: board);
        Assert.Equal(PursuitStep.Started, lark.Pursue(HelperDuties(), _ => true).Step);
        Assert.Equal(("help", "lark"), (lark.Execution.Current!.ActionId, board.OwnerOf("table:2")));
        Assert.True(lark.TryComplete(lark.CurrentToken, _ => true));
    }
}
