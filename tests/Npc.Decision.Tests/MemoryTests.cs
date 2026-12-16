using Npc.Memory;
using Xunit;

namespace Autonomy.Tests;

public class MemoryTests
{
    private static readonly Experience Original = new(1, 1, "player", "left", 90);

    [Fact]
    public void FiltersBeforeRankingAndReturnsChronologicalEvidence()
    {
        var book = new MemoryJournal().Record(Original)
            .Record(new(2, 2, "other", "left", 100))
            .Record(new(3, 2, "player", "given", 100))
            .Record(new(4, 2, "player", "left", 20))
            .Record(new(5, 2, "player", "left", 95));
        Assert.Equal(new long[] { 1, 5 }, book.Recall("player", "left", 2).Select(e => e.Id));
        Assert.Empty(book.Recall(limit: 0));
        Assert.Equal(5, book.History.Count);
    }

    [Fact]
    public void StrengthDecaysByGameTimeAndReadsDoNotRefreshIt()
    {
        var book = new MemoryJournal().Record(Original with { Lifetime = 10 })
            .Record(new(2, 2, "player", "left", 50));
        Assert.Equal(1, Assert.Single(book.Recall(limit: 1)).Id);
        var later = book.AdvanceTo(6);
        Assert.Equal(2, Assert.Single(later.Recall(limit: 1)).Id);
        Assert.Equal(2, later.AdvanceTo(10).History.Count);
        Assert.Equal(2, Assert.Single(later.AdvanceTo(11).History).Event.Id);
        Assert.Equal(1, Assert.Single(book.Recall(limit: 1)).Id);
    }

    [Fact]
    public void CapacityEvictsOldestTieAndCanDiscardNewWeakerMemory()
    {
        var book = new MemoryJournal(2).Record(Original).Record(Original with { Id = 2 })
            .Record(Original with { Id = 3 }).Record(Original with { Id = 4, Importance = 5 });
        Assert.Equal(new long[] { 2, 3 }, book.History.Select(x => x.Event.Id));
        Assert.Equal(4, book.LastId);
        Assert.Same(book, book.Record(Original));
    }

    [Fact]
    public void ResolvingOnlyOneIncidentRetainsHistoryAndOtherEvidence()
    {
        var book = new MemoryJournal().Record(Original).Record(Original with { Id = 2 })
            .Record(new(3, 2, "player", "made_up", 40), resolves: 2);
        Assert.Equal(1, Assert.Single(book.Recall("player", "left")).Id);
        Assert.Equal(3, book.History[1].ResolvedBy);
        Assert.Throws<ArgumentException>(() => book.Record(Original with { Id = 4, Tick = 3 }, 2));
    }

    [Fact]
    public void ResolutionCannotMatchAnUnrelatedOrExpiredEvent()
    {
        var book = new MemoryJournal().Record(Original with { Lifetime = 2 });
        Assert.Throws<ArgumentException>(() => book.Record(new(2, 2, "other", "sorry", 70), 1));
        Assert.Throws<ArgumentException>(() => book.Record(new(2, 3, "player", "sorry", 70), 1));
        Assert.Null(Assert.Single(book.History).ResolvedBy);
    }

    [Fact]
    public void ProtectedMemoryRequiresExplicitResolutionToFreeSlot()
    {
        var pin = Original with { Pinned = true };
        var full = new MemoryJournal(1).Record(pin).Record(new(2, 3, "player", "gift", 100));
        Assert.Equal(pin, Assert.Single(full.Recall()));
        Assert.Throws<InvalidOperationException>(() => full.Record(pin with { Id = 3, Tick = 4 }));
        var resolved = full.Record(new(3, 4, "player", "reconciled", 1), 1);
        Assert.Equal("reconciled", Assert.Single(resolved.Recall()).Kind);
    }

    [Fact]
    public void ExpiryDoesNotResetTheReplayGuard()
    {
        var expired = new MemoryJournal().Record(Original with { Lifetime = 1 }).AdvanceTo(long.MaxValue);
        Assert.Empty(expired.History);
        Assert.Same(expired, expired.Record(Original));
        Assert.Throws<ArgumentOutOfRangeException>(() => expired.AdvanceTo(10));
        Assert.Throws<ArgumentOutOfRangeException>(() => expired.Record(Original with { Id = 2 }));
    }

    [Fact]
    public void SnapshotRejectsMalformedHistoryAndCopiesMutableInput()
    {
        var entries = new[] { new Entry(Original) };
        var loaded = new MemoryJournal(4, 1, 1, entries);
        entries[0] = new(Original with { Id = 2 });
        Assert.Equal(Original, Assert.Single(loaded.History).Event);
        Assert.Throws<ArgumentException>(() => new MemoryJournal(4, 1, 1, entries));
        Assert.Throws<ArgumentException>(() => new MemoryJournal(4, 2, 1, [entries[0], entries[0]]));
        Assert.Throws<ArgumentException>(() => new MemoryJournal(4, 1, 1, [new(Original, 1)]));
    }

    [Theory]
    [InlineData(0, 1, 50, 1)]
    [InlineData(1, -1, 50, 1)]
    [InlineData(1, 1, -1, 1)]
    [InlineData(1, 1, 101, 1)]
    [InlineData(1, 1, 50, 0)]
    public void RejectsInvalidEvents(long id, long tick, int importance, long lifetime)
    {
        Assert.ThrowsAny<ArgumentException>(() => new MemoryJournal().Record(
            new(id, tick, "person", "event", importance, lifetime)));
    }
}
