using Npc.Decision;
using Samples.Cafe;
using Xunit;

namespace Autonomy.Tests;

public class CafeTests
{
    private readonly Worker _worker = new("c1", 54);
    private readonly Decider _decider = new();

    [Theory]
    [InlineData(59, "serve")]
    [InlineData(60, "serve")]
    [InlineData(70, "rest")]
    [InlineData(89, "rest")]
    public void RestBoundaryAndIntegerDivision(int fatigue, string selected)
    {
        var input = _worker.Observe(true, fatigue, null);
        var result = _decider.Decide(input, CafeRules.All);
        Assert.Equal(selected, result.SelectedId);
        Assert.Equal(Evaluation.Allow(70, "serve"), result.Trace.Single(t => t.Id == "serve").Evaluation);
        Assert.Equal(fatigue < 60 ? Evaluation.Block("inactive") : Evaluation.Allow(fatigue, "rest"),
            result.Trace.Single(t => t.Id == "rest").Evaluation);
    }

    [Fact]
    public void CheckStaleSnapshotAndBusyWorkerBeforeRequestingHelp()
    {
        var stale = _decider.Decide(_worker.Observe(true, 89, "serve"), CafeRules.All);
        var tired = _decider.Decide(_worker.Observe(true, 90, "serve"), CafeRules.All);
        Assert.False(_worker.TryStart(stale));
        Assert.False(_worker.TryStart(tired with { NpcId = "c2" }));
        Assert.True(_worker.TryStart(tired));
        Assert.True(_worker.RequestedHelp);
        Assert.Equal("handoff", _worker.TaskInProgress);
        Assert.False(_worker.TryStart(tired));
        var next = _decider.Decide(_worker.Observe(false, 90, null), CafeRules.All);
        Assert.False(_worker.TryStart(next));
        _worker.Finish();
        Assert.False(_worker.TryStart(next));
        Assert.False(_worker.TryStart(tired));
        Assert.True(_worker.TryStart(_decider.Decide(_worker.Observe(false, 90, null), CafeRules.All)));
        Assert.Equal("rest", _worker.TaskInProgress);
    }

    [Fact]
    public void MissingOrInvalidFactsBlockAllCandidates()
    {
        var input = _worker.Observe(true, 70, "serve");
        foreach (var key in input.Facts.Keys)
        {
            var facts = new Dictionary<string, int>(input.Facts);
            facts.Remove(key);
            var missing = _decider.Decide(input with { Facts = facts }, CafeRules.All);
            Assert.All(missing.Trace, t => Assert.Equal(Evaluation.Block("missing_fact"), t.Evaluation));
            Assert.False(_worker.TryStart(missing));
            facts[key] = 101;
            var invalid = _decider.Decide(input with { Facts = facts }, CafeRules.All);
            Assert.All(invalid.Trace, t => Assert.Equal(Evaluation.Block("invalid_fact"), t.Evaluation));
        }
    }
}
