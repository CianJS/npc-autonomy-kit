using System.Text.Json;
using Npc.Decision;
using Samples.Cafe;
using Samples.Rpg;
using Samples.Shared;
using Xunit;

namespace Autonomy.Tests;

public class StoryTests
{
    private static readonly WorldEvent Left = new(1, 1, "left", "player", ["ally"]);
    private static readonly WorldEvent Peace = new(2, 26, "reconciled", "player", ["ally"], 1);
    private static readonly WorldEvent Covered = new(1, 1, "covered", "B", ["A"]);
    private static Actor Ally() => RpgStory.Observe(new Actor("ally"), Left);

    [Fact]
    public void UnknownEventIsNotEvenInterpretedByAnUninformedActor()
    {
        var other = new Actor("other", initialTrust: 30);
        Assert.Same(other, other.Observe(Left, _ => throw new InvalidOperationException()));
        Assert.Empty(other.Journal.History);
        Assert.Empty(other.Trust.Links);
        Assert.Empty(other.Emotions.Active);
        Assert.Equal(CommandResult.Accepted, RpgStory.Choose(other, 1, "cross").Command);
    }

    [Fact]
    public void DisagreementIsTemporaryButDistrustSurvivesOvernightSave()
    {
        var actor = Ally();
        var angry = RpgStory.Choose(actor, 1, "talk");
        Assert.Equal((CommandResult.Refused, "cool_off", "angry"), (angry.Command, angry.SelectedId, angry.Reason));
        Assert.Equal(90, actor.Emotions.Get("player", "anger"));
        var nextDay = Actor.Load(actor.Save()).AdvanceTo(25);
        Assert.Equal(0, nextDay.Emotions.Get("player", "anger"));
        Assert.Equal(30, nextDay.Trust.Get("player"));
        Assert.Equal(CommandResult.Accepted, RpgStory.Choose(nextDay, 2, "talk").Command);
        var crossing = RpgStory.Choose(nextDay, 3, "cross");
        Assert.Equal((CommandResult.Refused, "suggest", "left_behind"),
            (crossing.Command, crossing.SelectedId, crossing.Reason));
        Assert.Equal("E1", crossing.Trace.Single(x => x.Id == "cross").Evaluation.EvidenceId);
    }

    [Fact]
    public void ReconciliationPreservesTheRecordAndEndsItsEffectAtSameTrust()
    {
        var before = Ally().AdvanceTo(25);
        var after = Actor.Load(RpgStory.Observe(before, Peace).Save());
        Assert.Equal(before.Trust.Get("player"), after.Trust.Get("player"));
        Assert.Equal(CommandResult.Refused, RpgStory.Choose(before, 1, "cross").Command);
        Assert.Equal(CommandResult.Accepted, RpgStory.Choose(after, 2, "cross").Command);
        Assert.Empty(after.Recall("player", "left"));
        Assert.Equal(2, after.Journal.History[0].ResolvedBy);
        var later = after.AdvanceTo(100);
        Assert.Equal("left", Assert.Single(later.Journal.History).Event.Kind);
        Assert.Equal(CommandResult.Accepted, RpgStory.Choose(later, 3, "cross").Command);
        var newBreach = RpgStory.Observe(later, Left with { Id = 3, Tick = 101 });
        Assert.Equal("E3", RpgStory.Choose(newBreach, 4, "cross")
            .Trace.Single(t => t.Id == "cross").Evaluation.EvidenceId);
    }

    [Fact]
    public void TrustCanRecoverBeforeResolvingTheMemory()
    {
        var actor = RpgStory.Observe(Ally(), new(2, 25, "waited", "player", ["ally"]));
        Assert.Equal(45, actor.Trust.Get("player"));
        Assert.Single(actor.Recall("player", "left"));
        Assert.Equal(CommandResult.Accepted, RpgStory.Choose(actor, 1, "cross").Command);
    }

    [Fact]
    public void RepeatedIncidentsStayBoundedAndDoNotRefireAfterExpiry()
    {
        var actor = new Actor("ally", capacity: 4);
        for (int i = 1; i <= 100; ++i)
            actor = RpgStory.Observe(actor, Left with { Id = i, Tick = i });
        Assert.Equal(4, actor.Journal.History.Count);
        Assert.Equal("E100", RpgStory.Choose(actor, 1, "cross").Trace.Single(x => x.Id == "cross").Evaluation.EvidenceId);
        var expired = Actor.Load(actor.AdvanceTo(268).Save());
        Assert.Empty(expired.Journal.History);
        Assert.Same(expired, RpgStory.Observe(expired, Left));
        Assert.Equal(CommandResult.Accepted, RpgStory.Choose(expired, 2, "cross").Command);
    }

    [Fact]
    public void AClosedBridgeCannotBeOverriddenByAProposalOrAnEmotion()
    {
        var result = RpgStory.Choose(Ally(), 1, "cross", open: false);
        Assert.Equal((CommandResult.Unavailable, "blocked_path", "follow"),
            (result.Command, result.Reason, result.SelectedId));
    }

    [Fact]
    public void DuplicateEventsAndDecisionsDoNotApplyConsequencesTwice()
    {
        var actor = Actor.Load(Ally().Save());
        Assert.Same(actor, RpgStory.Observe(actor, Left));
        var first = RpgStory.Choose(actor, 1, "cross");
        var repeat = RpgStory.Choose(actor, 1, "cross");
        Assert.Equal(first.Trace.ToArray(), repeat.Trace.ToArray());
        Assert.Equal(30, actor.Trust.Get("player"));
        Assert.Equal(90, actor.Emotions.Get("player", "anger"));
        Assert.Single(actor.Journal.History);
    }

    [Fact]
    public void InvalidReactionDoesNotPartiallyChangeAnActor()
    {
        var actor = Ally();
        var before = actor.Save();
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            actor.Observe(Left with { Id = 2 }, _ => new(60, -15, new("anger", 10, 0))));
        Assert.Throws<ArgumentException>(() => RpgStory.Observe(actor, Peace with { SubjectId = "other" }));
        Assert.Equal(before, actor.Save());
        Assert.Equal(2, RpgStory.Observe(actor, Peace).Journal.LastId);
    }

    [Fact]
    public void SaveAndContinuousPlayHaveIdenticalLaterDecisions()
    {
        var first = Ally();
        Actor Continue(Actor a) => RpgStory.Observe(a.AdvanceTo(25), Peace).AdvanceTo(31);
        var uninterrupted = Continue(first);
        var restored = Continue(Actor.Load(first.Save()));
        Assert.Equal(uninterrupted.Save(), restored.Save());
        Assert.Equal(RpgStory.Choose(uninterrupted, 3, "cross").Trace.ToArray(),
            RpgStory.Choose(restored, 3, "cross").Trace.ToArray());
    }

    [Fact]
    public void CafeHelpsTheCorrectColleagueOnlyWhenAble()
    {
        var employee = CafeStory.Observe(new Actor("A"), Covered);
        var decision = CafeStory.Choose(employee, 1, "B");
        Assert.Equal(("help", CommandResult.None), (decision.SelectedId, decision.Command));
        Assert.Equal(new Evaluation(Eligibility.Allowed, 85, "return_favor", "E1"),
            decision.Trace.Single(x => x.Id == "help").Evaluation);
        Assert.Equal("rest", CafeStory.Choose(employee, 2, "C").SelectedId);
        Assert.Equal("rest", CafeStory.Choose(employee, 3, "B", 90).SelectedId);
        Assert.Equal(50, employee.Trust.Get("C"));
        Assert.Empty(CafeStory.Observe(new Actor("B"), Covered).Trust.Links);
    }

    [Fact]
    public void DecayAndForgettingHaveDistinctEffectsAndDoNotUndoTrust()
    {
        var employee = CafeStory.Observe(new Actor("A"), Covered);
        var calm = Actor.Load(employee.Save()).AdvanceTo(7);
        var help = CafeStory.Choose(calm, 2, "B").Trace.Single(x => x.Id == "help");
        Assert.Equal(55, help.Evaluation.Score);
        Assert.Equal("E1", help.Evaluation.EvidenceId);
        Assert.Empty(calm.Emotions.Active);
        var later = Actor.Load(calm.AdvanceTo(25).Save());
        Assert.Empty(later.Journal.History);
        Assert.Equal("no_recent_help", CafeStory.Choose(later, 3, "B").Trace.Single(x => x.Id == "help").Evaluation.Reason);
        Assert.Same(later, CafeStory.Observe(later, Covered));
        Assert.Equal(65, later.Trust.Get("B"));
    }

    [Fact]
    public void MissingAShiftCanOutweighGratitude()
    {
        var employee = CafeStory.Observe(new Actor("A"), Covered);
        employee = CafeStory.Observe(employee, new(2, 2, "missed_shift", "B", ["A"]));
        Assert.Equal(35, employee.Trust.Get("B"));
        Assert.Equal(50, employee.Emotions.Get("B", "gratitude"));
        Assert.Equal("low_trust", CafeStory.Choose(employee, 1, "B").Trace.Single(x => x.Id == "help").Evaluation.Reason);
    }

    [Fact]
    public void UnknownSaveVersionAndCorruptWatermarksAreRejected()
    {
        var json = Ally().Save();
        Assert.Throws<InvalidDataException>(() => Actor.Load(json.Replace("\"Version\":1", "\"Version\":2")));
        Assert.Throws<JsonException>(() => Actor.Load("{}"));
        Assert.ThrowsAny<ArgumentException>(() => Actor.Load(json.Replace("\"LastEventId\":1", "\"LastEventId\":20")));
    }
}
