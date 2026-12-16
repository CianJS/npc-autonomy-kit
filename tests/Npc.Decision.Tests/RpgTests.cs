using Npc.Decision;
using Samples.Rpg;
using Xunit;

namespace Autonomy.Tests;

public class RpgTests
{
    private readonly Decider _decider = new();
    private readonly Companion _npc = new("ally");
    private static readonly Memory Abandoned = new("evt", "left", "player");

    [Fact]
    public void RefusalIsAProposalOnlyAndReevaluationDoesNotReduceTrust()
    {
        var input = _npc.Observe(true, 30, 60, "cross", Abandoned);
        var result = _decider.Decide(input, RpgRules.All);
        var again = _decider.Decide(input, RpgRules.All);
        Assert.Equal(30, input.Facts["trust"]);
        Assert.Equal(result.Trace.ToArray(), again.Trace.ToArray());
        Assert.Equal(4, result.Trace.Count);
        Assert.Equal(Evaluation.Refuse("left_behind", "evt"), result.Trace[0].Evaluation);
        Assert.Equal(Evaluation.Allow(40, "follow"), result.Trace[1].Evaluation);
        Assert.Equal(Evaluation.Allow(60, "rest"), result.Trace[2].Evaluation);
        Assert.Equal(Evaluation.Allow(120, "suggest"), result.Trace[3].Evaluation);
        Assert.True(_npc.TryStart(result));
        Assert.True(_npc.AwaitingConsent);
        Assert.Equal("suggest", _npc.ActiveAction);
    }

    [Fact]
    public void StaleSnapshotAndWrongNpcCannotStart()
    {
        var old = _decider.Decide(_npc.Observe(true, 50, 20, "cross"), RpgRules.All);
        var current = _decider.Decide(_npc.Observe(false, 50, 20, "cross"), RpgRules.All);
        Assert.False(_npc.TryStart(old));
        Assert.False(_npc.TryStart(current with { NpcId = "other" }));
        Assert.False(_npc.TryStart(current with { Revision = current.Revision + 1 }));
        Assert.True(_npc.TryStart(current));
        Assert.Equal("follow", _npc.ActiveAction);
    }

    [Fact]
    public void RepeatedAndBusyStartsAreBlockedUntilFreshObservation()
    {
        var first = _decider.Decide(_npc.Observe(true, 30, 20, null), RpgRules.All);
        Assert.True(_npc.TryStart(first));
        Assert.False(_npc.TryStart(first));
        var busy = _decider.Decide(_npc.Observe(true, 30, 90, null), RpgRules.All);
        Assert.False(_npc.TryStart(busy));
        _npc.Finish();
        Assert.False(_npc.TryStart(first));
        Assert.False(_npc.TryStart(busy));
        Assert.True(_npc.TryStart(_decider.Decide(_npc.Observe(true, 30, 90, null), RpgRules.All)));
    }

    [Fact]
    public void MissingAndOutOfRangeFactsAreNotDefaulted()
    {
        var input = _npc.Observe(true, 0, 10, "cross");
        foreach (var key in input.Facts.Keys)
        {
            var facts = new Dictionary<string, int>(input.Facts);
            facts.Remove(key);
            var missing = _decider.Decide(input with { Facts = facts }, RpgRules.All);
            Assert.All(missing.Trace, t => Assert.Equal(Evaluation.Block("missing_fact"), t.Evaluation));
            Assert.False(_npc.TryStart(missing));
            facts[key] = -1;
            var invalid = _decider.Decide(input with { Facts = facts }, RpgRules.All);
            Assert.All(invalid.Trace, t => Assert.Equal(Evaluation.Block("invalid_fact"), t.Evaluation));
        }
    }

    [Fact]
    public void MemoryOfAnotherKindCannotCauseRefusalOrTriggerUnsolicitedProposal()
    {
        var input = _npc.Observe(true, 5, 59, "cross", new Memory("1", "arrived", "player"));
        Assert.Equal(CommandResult.Accepted, _decider.Decide(input, RpgRules.All).Command);
        var free = _decider.Decide(_npc.Observe(true, 5, 59, null, Abandoned), RpgRules.All);
        Assert.Equal("follow", free.SelectedId);
        Assert.Equal(2, free.Trace.Count(t => t.Id is "cross" or "suggest" && t.Evaluation.Status == Eligibility.Blocked));
    }
}
