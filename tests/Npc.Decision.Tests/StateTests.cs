using Npc.Emotion;
using Npc.Relationship;
using Xunit;

namespace Autonomy.Tests;

public class StateTests
{
    [Fact]
    public void UnmetActorsHaveNoEdgeAndTrustIsDirectional()
    {
        var a = new TrustMap(40);
        var b = new TrustMap(20);
        Assert.Equal(40, a.Get("B"));
        Assert.Empty(a.Links);
        var changed = a.Apply("B", 1, 25);
        Assert.Equal(65, changed.Get("B"));
        Assert.Equal(40, changed.Get("b"));
        Assert.Equal(20, b.Get("A"));
        Assert.Empty(a.Links);
        Assert.Single(changed.Links);
    }

    [Fact]
    public void TrustIsClampedAndReplayIsIgnoredPerTarget()
    {
        var map = new TrustMap().Apply("B", 2, int.MaxValue).Apply("C", 2, int.MinValue);
        Assert.Equal(100, map.Get("B"));
        Assert.Equal(0, map.Get("C"));
        Assert.Same(map, map.Apply("B", 2, -20));
        Assert.Same(map, map.Apply("C", 1, 30));
        Assert.Equal(80, map.Apply("B", 3, -20).Get("B"));
    }

    [Fact]
    public void RejectsInvalidRelationshipChanges()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new TrustMap(101));
        Assert.Throws<ArgumentException>(() => new TrustMap().Apply(" ", 1, 5));
        Assert.Throws<ArgumentOutOfRangeException>(() => new TrustMap().Apply("B", 0, 5));
    }

    [Fact]
    public void EmotionChangesOnlyWhenGameTimeMoves()
    {
        var start = new EmotionState().Apply(1, 12, "B", "joy", 90, 15);
        Assert.Same(start, start.AdvanceTo(12));
        Assert.Equal(75, start.AdvanceTo(13).Get("B", "joy"));
        Assert.Equal(15, start.AdvanceTo(17).Get("B", "joy"));
        Assert.Empty(start.AdvanceTo(18).Active);
        Assert.Equal(90, start.Get("B", "joy"));
        Assert.Throws<ArgumentOutOfRangeException>(() => start.AdvanceTo(11));
    }

    [Fact]
    public void SameTickImpulsesStaySeparateByKindAndTarget()
    {
        var state = new EmotionState().Apply(1, 3, "B", "joy", 10, 1)
            .Apply(2, 3, "C", "joy", 40, 2)
            .Apply(3, 3, "B", "fear", 50, 10)
            .Apply(4, 4, "B", "joy", 20, 5).AdvanceTo(5);
        Assert.Equal(24, state.Get("B", "joy"));
        Assert.Equal(36, state.Get("C", "joy"));
        Assert.Equal(30, state.Get("B", "fear"));
    }

    [Fact]
    public void SaturationNegativeImpulsesAndReplayWorkAfterDecay()
    {
        var state = new EmotionState().Apply(1, 10, "B", "fear", int.MaxValue, 100);
        Assert.Equal(100, state.Get("B", "fear"));
        Assert.Empty(state.Apply(2, 10, "B", "fear", -120, 10).Active);
        var later = state.AdvanceTo(long.MaxValue);
        Assert.Empty(later.Active);
        Assert.Same(later, later.Apply(1, 10, "B", "fear", 10, 10));
    }

    [Fact]
    public void DecayIsInvariantToFrameSubdivision()
    {
        var state = new EmotionState().Apply(1, 1, "B", "fear", 90, 2);
        var steps = state;
        for (int t = 2; t <= 30; ++t) steps = steps.AdvanceTo(t);
        Assert.Equal(steps.Active.ToArray(), state.AdvanceTo(30).Active.ToArray());
    }

    [Fact]
    public void InvalidDecayAndDuplicateActiveKeysAreRejected()
    {
        var joy = new Feeling("person", "joy", 30, 5);
        Assert.Throws<ArgumentException>(() => new EmotionState(5, 1, [joy, joy]));
        Assert.Throws<ArgumentOutOfRangeException>(() => new EmotionState().Apply(1, 1, "B", "joy", 10, 0));
    }
}
