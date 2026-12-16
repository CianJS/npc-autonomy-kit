using System.Text.Json.Nodes;
using Npc.Decision;
using Samples.Cafe;
using Samples.Rpg;
using Samples.Shared;
using Xunit;

namespace Autonomy.Tests;

public class RegressionTests
{
    [Fact]
    public void RecreatedCompanionCannotStartPreviousCrossing()
    {
        var old = new Companion("A");
        var stale = new Decider().Decide(old.Observe(true, 50, 20, "cross"), RpgRules.All);
        var fresh = new Companion("A");
        var current = new Decider().Decide(fresh.Observe(false, 50, 20, "cross"), RpgRules.All);
        Assert.Equal(CommandResult.Unavailable, current.Command);
        Assert.False(fresh.TryStart(stale));
        Assert.True(fresh.TryStart(current));
    }

    [Fact]
    public void RecreatedWorkerCannotServeADepartedCustomer()
    {
        var old = new Worker("staff", 50);
        var stale = new Decider().Decide(old.Observe(true, 20, "serve"), CafeRules.All);
        var fresh = new Worker("staff", 50);
        var current = new Decider().Decide(fresh.Observe(false, 20, "serve"), CafeRules.All);
        Assert.Equal(CommandResult.Unavailable, current.Command);
        Assert.False(fresh.TryStart(stale));
        Assert.True(fresh.TryStart(current));
    }

    [Fact]
    public void UnrelatedEventInSaveCannotCloseAnIncident()
    {
        var hurt = RpgStory.Observe(new Actor("A"), new(1, 1, "left", "player", ["A"]));
        var more = RpgStory.Observe(hurt, new(2, 2, "waited", "other", ["A"]));
        var edited = JsonNode.Parse(more.Save())!;
        edited["State"]!["Journal"]!["History"]![0]!["ResolvedBy"] = 2;
        Assert.ThrowsAny<ArgumentException>(() => Actor.Load(edited.ToJsonString()));
    }

    [Fact]
    public void LateObserverCanLearnOfPeaceWithoutPriorIncident()
    {
        var late = RpgStory.Observe(new Actor("B"), new(2, 2, "reconciled", "player", ["B"], 1));
        Assert.Empty(late.Recall("player", "left"));
        Assert.Equal(50, late.Trust.Get("player"));
        Assert.Empty(late.Emotions.Active);
        Assert.Equal(2, late.Journal.LastId);
    }
}
