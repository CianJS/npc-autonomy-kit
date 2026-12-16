using Npc.Decision;
using Xunit;

namespace Autonomy.Tests;

public class DeciderTests
{
    private readonly Decider _decider = new();
    private static NpcInput Input(string? request = null) =>
        new("agent", 87, request, new Dictionary<string, int>(), []);
    private static IActionRule Candidate(string id, int score) =>
        new ActionRule(id, _ => Evaluation.Allow(score, "can_" + id));

    [Fact]
    public void CallsEveryRuleOnceInOrdinalOrderEvenWhenRequestedActionIsFirst()
    {
        var calls = new List<string>();
        IActionRule Make(string id) => new ActionRule(id, _ =>
        {
            calls.Add(id);
            return Evaluation.Allow(10, id);
        });
        var result = _decider.Decide(Input("Z"), [Make("a"), Make("z"), Make("Z")]);
        Assert.Equal(new[] { "Z", "a", "z" }, calls);
        Assert.Equal(calls, result.Trace.Select(t => t.Id));
        Assert.Equal(CommandResult.Accepted, result.Command);
    }

    [Fact]
    public void SameScoreUsesOrdinalNotCultureOrInsertionOrder()
    {
        var result = _decider.Decide(Input(), [Candidate("a", -2), Candidate("Z", -2)]);
        Assert.Equal("Z", result.SelectedId);
        Assert.Equal("can_Z", result.Reason);
    }

    [Fact]
    public void AllowedRequestWinsRegardlessOfScore()
    {
        var result = _decider.Decide(Input("low"), [Candidate("high", int.MaxValue), Candidate("low", int.MinValue)]);
        Assert.Equal("low", result.SelectedId);
        Assert.Equal("can_low", result.Reason);
        Assert.Equal(CommandResult.Accepted, result.Command);
    }

    [Theory]
    [InlineData(null, CommandResult.None, "no_action")]
    [InlineData("not_found", CommandResult.Unavailable, "unknown_request")]
    public void NoCandidates(string? request, CommandResult command, string reason)
    {
        var result = _decider.Decide(Input(request), []);
        Assert.Null(result.SelectedId);
        Assert.Equal(command, result.Command);
        Assert.Equal(reason, result.Reason);
        Assert.Empty(result.Trace);
    }

    [Fact]
    public void UnknownRequestIsCaseSensitiveAndFallsBack()
    {
        var result = _decider.Decide(Input("MOVE"), [Candidate("move", 1)]);
        Assert.Equal("move", result.SelectedId);
        Assert.Equal(CommandResult.Unavailable, result.Command);
        Assert.Equal("unknown_request", result.Reason);
    }

    [Theory]
    [InlineData(Eligibility.Blocked, CommandResult.Unavailable)]
    [InlineData(Eligibility.Refused, CommandResult.Refused)]
    public void IneligibleRequestsPreserveReasonEvenWithoutAnAlternative(
        Eligibility status, CommandResult expected)
    {
        var result = _decider.Decide(Input("ask"),
        [
            new ActionRule("ask", _ => new Evaluation(status, 0, "cannot", "m1")),
            new ActionRule("other", _ => Evaluation.Block("inactive"))
        ]);
        Assert.Null(result.SelectedId);
        Assert.Equal(expected, result.Command);
        Assert.Equal("cannot", result.Reason);
        Assert.Equal("m1", result.Trace[0].Evaluation.EvidenceId);
    }

    [Fact]
    public void ExcludedActionsNeverWinAgainstANegativeScore()
    {
        var result = _decider.Decide(Input("locked"),
        [
            new ActionRule("locked", _ => Evaluation.Block("closed")),
            new ActionRule("never", _ => Evaluation.Refuse("unwilling")),
            Candidate("wait", int.MinValue)
        ]);
        Assert.Equal("wait", result.SelectedId);
        Assert.Equal("closed", result.Reason);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("dup")]
    public void InvalidOrDuplicateIdFailsBeforeAnyEvaluation(string id)
    {
        var called = false;
        var rule = new ActionRule("dup", _ => { called = true; return Evaluation.Allow(1, "ok"); });
        Assert.Throws<ArgumentException>(() => _decider.Decide(Input(), [rule, Candidate(id, 1)]));
        Assert.False(called);
    }

    [Fact]
    public void InvalidEvaluationDoesNotSilentlyBecomeAnAutonomousDecision()
    {
        var bad = new ActionRule("broken", _ => new Evaluation((Eligibility)99, 0, "bad"));
        Assert.Throws<InvalidOperationException>(() => _decider.Decide(Input(), [bad]));
    }

    [Fact]
    public void RejectsMissingInputCollectionsAndIds()
    {
        Assert.Throws<ArgumentNullException>(() => _decider.Decide(Input() with { Facts = null! }, []));
        Assert.Throws<ArgumentNullException>(() => _decider.Decide(Input() with { Memories = null! }, []));
        Assert.Throws<ArgumentException>(() => _decider.Decide(Input() with { NpcId = " " }, []));
    }
}
