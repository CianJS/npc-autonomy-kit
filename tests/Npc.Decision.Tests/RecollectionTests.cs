using System.Text.Json;
using Npc.Autonomy;
using Npc.Decision;
using Npc.Memory;
using Xunit;

namespace Tests;

public sealed class RecollectionTests
{
    private static readonly Experience Gift = new(1, 0, "friend", "flower", 20, TargetId: "a");
    private static AgentSnapshot Copy(AgentSnapshot s) =>
        JsonSerializer.Deserialize<AgentSnapshot>(JsonSerializer.Serialize(s))!;

    [Fact]
    public void SevenRefusalsAndAGiftSurviveEvictionReplaysAndReload()
    {
        using var a = new NpcAgent("a");
        for (int i = 1; i <= 7; i++)
        {
            var refusal = Gift with { Id = i, Tick = i, Kind = "declined" };
            Assert.True(a.Remember("friend-left", refusal, -1));
            Assert.False(a.Remember("friend-left", refusal, -1));
        }
        a.Remember("spring", Gift with { Id = 8, Tick = 8 }, 5, new("joy", 15, 1));
        for (int i = 9; i <= 80; i++) a.Observe(new(i, i, "town", "news", 90));
        Assert.Empty(a.Journal.Recall("friend"));
        using var copy = NpcAgent.Restore("g", "a", Copy(a.Capture("g")));
        Assert.Equal(48, copy.Trust.Get("friend"));
        Assert.Equal(7, copy.Recollections["friend-left"].Count);
        Assert.Equal(8, copy.Recollections["spring"].Latest.Id);
        Assert.False(copy.Remember("spring", Gift));
        Assert.Equal(1, copy.Recollections["spring"].Count);
        Assert.True(copy.Forget("spring"));
        Assert.False(copy.Forget("spring"));
        Assert.Single(copy.Recollections);
        Assert.False(copy.Remember("spring", Gift));
    }

    [Fact]
    public void MentionMatchesLatestEventAndEarlierSaveStaysImmutable()
    {
        using var a = new NpcAgent("a");
        a.Remember("gift", Gift);
        var before = a.Capture("g");
        Assert.True(a.TryMarkMentioned("gift", 1));
        Assert.False(a.TryMarkMentioned("gift", 1));
        Assert.Null(before.Recollections!["gift"].MentionedAt);
        using var b = NpcAgent.Restore("g", "a", Copy(a.Capture("g")));
        Assert.False(b.TryMarkMentioned("gift", 1));
        b.Remember("gift", Gift with { Id = 2, Tick = 5 });
        Assert.False(b.TryMarkMentioned("gift", 1));
        Assert.True(b.TryMarkMentioned("gift", 2));
        Assert.Equal(5, b.Recollections["gift"].MentionedAt);
        Assert.Equal(2, b.Recollections["gift"].Count);
    }

    [Fact]
    public void MemoryKeyAndObserverCannotCrossPeopleOrPerspectives()
    {
        using var a = new NpcAgent("a");
        a.Remember("gift", Gift);
        var before = a.Capture("g");
        foreach (var wrong in new[] {
            Gift with { SubjectId = "other" }, Gift with { TargetId = "other", Perception = PerceptionType.Witness },
            Gift with { Lifetime = 20 }, Gift with { Kind = "debt" }, Gift with { ObserverId = "other" } })
            Assert.Throws<ArgumentException>(() => a.Remember("gift", wrong with { Id = 2, Tick = 10 }, 20));
        Assert.Equal(before, a.Capture("g"));
    }

    [Fact]
    public void CorruptRecollectionsAreRejectedBeforeReservation()
    {
        using var a = new NpcAgent("a");
        a.Remember("spring", Gift);
        var work = new Opportunity("water","rose",new("garden",0),_=>Evaluation.Allow(1,"dry"));
        Assert.True(a.TryStart(a.Decide([work]), _ => true));
        var data = a.Capture("g");
        var m = a.Recollections["spring"];
        var board = new WorkBoard();
        foreach (var bad in new[] { m with { Count = 0 }, m with { Count = 2 }, m with { MentionedAt = 20 },
            m with { Latest = m.Latest with { ObserverId = "b" } }, m with { Latest = m.Latest with { Kind = "fake" } } })
            Assert.Throws<InvalidDataException>(() => NpcAgent.Restore("g", "a",
                data with { Recollections = new Dictionary<string, Recollection> { ["spring"] = bad } }, board));
        Assert.Throws<InvalidDataException>(() => NpcAgent.Restore("g", "a", data with { Recollections = null }, board));
        Assert.Throws<InvalidDataException>(() => NpcAgent.Restore("g", "a", data with { Version = 1 }, board));
        Assert.Null(board.OwnerOf("rose"));
    }

    [Fact]
    public void PromisePrecedesMoreRecentUnpinnedMemories()
    {
        using var a = new NpcAgent("a");
        a.Observe(Gift with { Kind = "promise", Pinned = true });
        for (int i = 2; i <= 10; i++) a.Observe(new(i, 0, "crowd", "noise", 100));
        var job = new Opportunity("go", null, new("duty",0), s =>
            s.Memories.Count == 8 && s.Memories.First().Kind == "promise"
                ? Evaluation.Refuse("promise") : Evaluation.Allow(1, "ok"));
        Assert.Equal(CommandResult.Refused, a.Decide([job], request: "go").Decision.Command);
    }

    [Fact]
    public void LoadsActual040SaveAndWritesCurrentSchema()
    {
        var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "agent-v1.json"));
        var legacy = JsonSerializer.Deserialize<AgentSnapshot>(text)!;
        var board = new WorkBoard();
        using var a = NpcAgent.Restore("village", "ariel", legacy, board);
        Assert.Empty(a.Recollections);
        Assert.Equal("ariel", board.OwnerOf("gate"));
        Assert.Equal(60, a.Trust.Get("player"));
        Assert.Equal(20, a.Emotions.Get("player","joy"));
        Assert.Equal(2, a.Journal.History.Count);
        var current = Copy(a.Capture("village"));
        Assert.Equal(2, current.Version);
        using var b = NpcAgent.Restore("village", "ariel", current, new WorkBoard());
        b.AdvanceTo(2);
        Assert.True(b.TryComplete(b.CurrentToken, _ => true));
    }
}
