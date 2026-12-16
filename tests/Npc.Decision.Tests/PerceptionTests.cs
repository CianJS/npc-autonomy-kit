using System.Text.Json.Nodes;
using Npc.Decision;
using Npc.Memory;
using Samples.Cafe;
using Samples.Rpg;
using Samples.Shared;
using Xunit;

namespace Autonomy.Tests;

public class PerceptionTests
{
    private static readonly WorldEvent Left = new(1, 1, "left", "player", ["A", "B"],
        TargetId: "A", Listeners: ["A", "B", "C"], LocationId: "bridge");
    private static readonly WorldEvent Peace = new(2, 2, "reconciled", "player", ["B", "D"], 1,
        TargetId: "A", Listeners: ["C"], LocationId: "inn");

    [Theory]
    [InlineData("A", PerceptionType.Direct, 30, 90, CommandResult.Refused)]
    [InlineData("B", PerceptionType.Witness, 45, 15, CommandResult.Accepted)]
    [InlineData("C", PerceptionType.Hearsay, 50, 0, CommandResult.Accepted)]
    public void SameIncidentProducesDistinctMemories(string id, PerceptionType role, int trust, int anger, CommandResult result)
    {
        var actor = Actor.Load(RpgStory.Observe(new Actor(id), Left).Save());
        var item = Assert.Single(actor.Journal.History).Event;
        Assert.Equal((id, "player", "A", "bridge", role),
            (item.ObserverId, item.ActorId, item.TargetId, item.LocationId, item.Perception));
        Assert.Equal(trust, actor.Trust.Get("player"));
        Assert.Equal(anger, actor.Emotions.Get("player", "anger"));
        Assert.Equal(result, RpgStory.Choose(actor, 1, "cross").Command);
        Assert.Equal(role == PerceptionType.Direct ? 1 : 0, actor.Recall("player", "left").Length);
    }

    [Fact]
    public void LowTrustDoesNotTurnWatchingSomeoneElseIntoPersonalExperience()
    {
        var witness = RpgStory.Observe(new Actor("B", initialTrust: 10), Left);
        Assert.Equal(CommandResult.Accepted, RpgStory.Choose(witness, 1, "cross").Command);
        var later = RpgStory.Observe(witness, Peace);
        Assert.Equal(2, later.Journal.History[0].ResolvedBy);
        Assert.Empty(later.Journal.Recall(kind: "left"));
        Assert.Equal(5, later.Trust.Get("player"));
    }

    [Fact]
    public void UnknownAndExpiredCausesCreateOnlyANewsRecord()
    {
        var other = new Actor("D");
        Assert.Same(other, RpgStory.Observe(other, Left));
        var late = RpgStory.Observe(other, Peace);
        var row = Assert.Single(late.Journal.History);
        Assert.Equal((PerceptionType.Witness, 1L, "inn"),
            (row.Event.Perception, row.Event.SourceEventId, row.Event.LocationId));
        Assert.Null(row.Resolves);
        Assert.Equal(50, late.Trust.Get("player"));
        var expired = RpgStory.Observe(RpgStory.Observe(new Actor("A"), Left), Peace with { Tick = 169 });
        Assert.Null(Assert.Single(expired.Journal.History).Resolves);
        Assert.Equal(30, expired.Trust.Get("player"));
        Assert.Empty(expired.Emotions.Active);
    }

    [Fact]
    public void ReportingAnOlderEventUsesANewSequenceAndPreservesItsSource()
    {
        var actor = RpgStory.Observe(new Actor("C"), Left with
            { Id = 5, Tick = 9, SourceEventId = 1, Witnesses = [] });
        Assert.Equal(5, actor.Journal.LastId);
        Assert.Equal(1, Assert.Single(actor.Journal.History).Event.SourceEventId);
        Assert.Same(actor, RpgStory.Observe(actor, Left));
        Assert.Empty(actor.Trust.Links);
    }

    [Fact]
    public void CafeBystanderCannotClaimAnotherEmployeesFavor()
    {
        var actor = CafeStory.Observe(new Actor("C", 80),
            new(1, 1, "covered", "B", ["C"], TargetId: "A"));
        Assert.Equal("no_recent_help", CafeStory.Choose(actor, 1, "B").Trace.Single(t => t.Id == "help").Evaluation.Reason);
        Assert.Empty(actor.Emotions.Active);
        Assert.Equal(80, actor.Trust.Get("B"));
    }

    [Fact]
    public void AResolutionCannotBeRedirectedToAnUnrelatedTargetOrSource()
    {
        var actor = RpgStory.Observe(new Actor("B"), Left);
        Assert.Throws<ArgumentException>(() => RpgStory.Observe(actor, Peace with { TargetId = "C" }));
        Assert.Throws<ArgumentException>(() => RpgStory.Observe(actor, Peace with { SourceEventId = 9 }));
        Assert.Null(Assert.Single(actor.Journal.History).ResolvedBy);
    }

    [Fact]
    public void ProofSurvivesExpiryOfTheShorterLivedReconciliation()
    {
        var actor = RpgStory.Observe(RpgStory.Observe(new Actor("A"), Left), Peace).AdvanceTo(50);
        var restored = Actor.Load(actor.Save());
        Assert.Equal("reconciled", Assert.Single(restored.Journal.History).Resolution!.Kind);
        Assert.Empty(restored.Recall("player", "left"));
        Assert.Empty(restored.AdvanceTo(169).Journal.History);
    }

    [Fact]
    public void BothSidesOfTheLinkMustAgreeEvenForTheSameActor()
    {
        var root = JsonNode.Parse(RpgStory.Observe(RpgStory.Observe(new Actor("A"), Left), Peace).Save())!;
        var rows = root["State"]!["Journal"]!["History"]!;
        rows[1]!["Resolves"] = null;
        Assert.ThrowsAny<ArgumentException>(() => Actor.Load(root.ToJsonString()));
        rows[1]!["Resolves"] = 1;
        rows[0]!["Resolution"]!["Kind"] = "waited";
        rows[1]!["Event"]!["Kind"] = "waited";
        Assert.ThrowsAny<ArgumentException>(() => Actor.Load(root.ToJsonString()));
    }

    [Fact]
    public void EmotionalEvidenceDoesNotPointAtAnotherPersonsLatestEvent()
    {
        var actor = RpgStory.Observe(new Actor("A"), Left);
        actor = RpgStory.Observe(actor, Left with { Id = 2, SubjectId = "other" });
        var decision = RpgStory.Choose(Actor.Load(actor.Save()), 3, "talk");
        Assert.Equal("E1", decision.Trace.Single(x => x.Id == "talk").Evaluation.EvidenceId);
    }
}
