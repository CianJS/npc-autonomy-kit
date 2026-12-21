using System.Text.Json;
using Npc.Autonomy;
using Npc.Memory;
using Xunit;

namespace Tests;

public sealed class SpeechContextTests
{
    private static readonly SpeechProfile Profile = new("누리", "부지런하고 다정하다", "밝은 존댓말");

    private static readonly Dictionary<string, string> Facts = new()
    {
        ["gift"] = "향주머니를 선물해 줬다",
        ["helped"] = "무거운 짐을 함께 들어 줬다",
        ["joked"] = "점심때 농담을 건넸다",
        ["apology"] = "지난 일을 사과했다",
        ["quarrel"] = "말다툼을 했다"
    };

    private static AgentSnapshot Copy(AgentSnapshot s) =>
        JsonSerializer.Deserialize<AgentSnapshot>(JsonSerializer.Serialize(s))!;

    private static string? Describe(Experience e) => Facts.TryGetValue(e.Kind, out var text) ? text : null;

    [Fact]
    public void TrustAndStrongestFeelingBelongToTheListener()
    {
        using var a = new NpcAgent("a");
        a.Observe(new(1, 0, "p", "gift", 30, 50, TargetId: "a"), 10, new EmotionChange("joy", 40, 1));
        a.Observe(new(2, 0, "p", "tease", 20, 50, TargetId: "a"), 0, new EmotionChange("anger", 40, 1));
        a.Observe(new(3, 0, "q", "insult", 20, 50, TargetId: "a"), -5, new EmotionChange("rage", 90, 1));

        var p = a.DescribeForSpeech("p", Profile);
        Assert.Equal(new SpeechContext(Profile, 60, "anger", 40, null, null), p); // 동점은 Ordinal 순
        Assert.Equal(new SpeechContext(Profile, 45, "rage", 90, null, null), a.DescribeForSpeech("q", Profile));
        Assert.Equal(new SpeechContext(Profile, 50, null, 0, null, null), a.DescribeForSpeech("stranger", Profile));
    }

    [Fact]
    public void OnlyDirectUnresolvedLiveMemoriesOfTheListenerReachTheCallback()
    {
        using var a = new NpcAgent("a");
        a.Observe(new(1, 0, "p", "witnessed", 90, 50, TargetId: "b", Perception: PerceptionType.Witness));
        a.Observe(new(2, 0, "q", "helped", 90, 50, TargetId: "a"));
        Assert.True(a.Learn(3, "p", 80, 50));
        a.Observe(new(4, 0, "p", "quarrel", 90, 50, TargetId: "a"));
        a.Observe(new(5, 1, "p", "apology", 10, 50, TargetId: "a"), resolves: 4);
        a.Observe(new(6, 1, "p", "short", 95, 2, TargetId: "a"));
        a.Observe(new(7, 1, "p", "helped", 40, 50, TargetId: "a"));
        a.AdvanceTo(3);
        a.Remember("seen", new(8, 3, "p", "gift", 99, TargetId: "b", Perception: PerceptionType.Hearsay));

        var passed = new List<long>();
        var c = a.DescribeForSpeech("p", Profile, e => { passed.Add(e.Id); return Describe(e); });
        Assert.Equal(new long[] { 5, 7 }, passed.OrderBy(id => id));
        Assert.Equal((7L, "무거운 짐을 함께 들어 줬다"), (c.MemoryId!.Value, c.Memory!));

        var hidden = a.DescribeForSpeech("p", Profile, e => e.Id == 7 ? null : Describe(e));
        Assert.Equal((5L, "지난 일을 사과했다"), (hidden.MemoryId!.Value, hidden.Memory!));
        var none = a.DescribeForSpeech("p", Profile, _ => "   ");
        Assert.Null(none.Memory);
        Assert.Null(none.MemoryId);
    }

    [Fact]
    public void TopicBeatsImportanceForLongTermMemoryAndSurvivesReloadWithoutChangingState()
    {
        using var a = new NpcAgent("a");
        a.Remember("sachet", new(1, 0, "p", "gift", 10, TargetId: "a"));
        a.Observe(new(2, 1, "p", "helped", 60, 100, TargetId: "a"));
        a.Observe(new(3, 2, "p", "joked", 60, 100, TargetId: "a"));
        for (long i = 4; i <= 80; i++) a.Observe(new(i, 3, "crowd", "news", 40, 100));
        Assert.DoesNotContain(a.Journal.History, row => row.Event.Id == 1);

        var before = a.Capture("g");
        var plain = a.DescribeForSpeech("p", Profile, Describe);
        var asked = a.DescribeForSpeech("p", Profile, Describe, "그 향주머니 아직 있어?");
        var unrelated = a.DescribeForSpeech("p", Profile, Describe, "오늘 날씨");
        Assert.Equal(before, a.Capture("g"));

        Assert.Equal(3, plain.MemoryId);       // 같은 중요도에서는 최근 사건
        Assert.Equal(1, asked.MemoryId);       // 주제와 겹치면 중요도가 낮아도 우선
        Assert.Equal("향주머니를 선물해 줬다", asked.Memory);
        Assert.Equal(plain, unrelated);

        var copy = JsonSerializer.Deserialize<AgentSnapshot>(JsonSerializer.Serialize(before))!;
        using var b = NpcAgent.Restore("g", "a", copy);
        Assert.Equal(asked, b.DescribeForSpeech("p", Profile, Describe, "그 향주머니 아직 있어?"));
        b.Dispose();
        Assert.Throws<ObjectDisposedException>(() => b.DescribeForSpeech("p", Profile));
    }

    [Fact]
    public void ResolvedLongTermMemoryStaysClosedAfterBothProofsAreEvictedAndReloaded()
    {
        using var a = new NpcAgent("a");
        Assert.True(a.Remember("quarrel", new(1, 0, "p", "quarrel", 10, TargetId: "a")));
        Assert.True(a.TryMarkMentioned("quarrel", 1));
        Assert.True(a.Observe(new(2, 1, "p", "apology", 10, 50, TargetId: "a"), resolves: 1));
        for (long i = 3; i <= 80; i++) a.Observe(new(i, 2, "crowd", "news", 40, 100));
        Assert.DoesNotContain(a.Journal.History, row => row.Event.Id is 1 or 2 || row.Resolves == 1);

        var closed = a.Recollections["quarrel"];
        Assert.Equal((1L, 1L, 0L, 2L), (closed.Latest.Id, closed.Count, closed.MentionedAt!.Value, closed.ResolvedBy!.Value));
        Assert.Null(a.DescribeForSpeech("p", Profile, Describe).Memory);

        using var b = NpcAgent.Restore("g", "a", Copy(a.Capture("g")));
        Assert.Equal(closed, b.Recollections["quarrel"]);
        Assert.Null(b.DescribeForSpeech("p", Profile, Describe).MemoryId);

        // 같은 일이 실제로 다시 일어나면 새 사건으로 말할 수 있다.
        Assert.True(b.Remember("quarrel", new(81, 3, "p", "quarrel", 10, TargetId: "a")));
        var again = b.Recollections["quarrel"];
        Assert.Equal((81L, 2L), (again.Latest.Id, again.Count));
        Assert.Null(again.MentionedAt);
        Assert.Null(again.ResolvedBy);
        Assert.Equal(81, b.DescribeForSpeech("p", Profile, Describe).MemoryId);
    }

    [Fact]
    public void EvictingTheCauseDoesNotAllowAnotherPersonsEventToResolveIt()
    {
        using var npc = new NpcAgent("a");
        npc.Remember("gift", new(1, 0, "p", "gift", 20, TargetId: "a"));
        npc.Observe(new(2, 1, "p", "apology", 30, TargetId: "a"), resolves: 1);
        var saved = npc.Capture("g");
        var proof = saved.Journal.History.Single(row => row.Event.Id == 2);
        AgentSnapshot Evicted(Entry row) => saved with { Journal = new MemoryJournal(1, 2, 1, new[] { row }) };
        using var restored = NpcAgent.Restore("g", "a", Evicted(proof));
        Assert.Null(restored.DescribeForSpeech("p", Profile, e => e.Kind == "gift" ? "선물" : null).Memory);
        foreach (var row in new[] { proof with { Resolves = null },
            proof with { Event = proof.Event with { SubjectId = "other" } },
            proof with { Event = proof.Event with { TargetId = null } } })
            Assert.Throws<InvalidDataException>(() => NpcAgent.Restore("g", "a", Evicted(row)));
    }

    [Fact]
    public void EarlierSaveInheritsSurvivingProofAndCorruptResolutionIsRejected()
    {
        using var a = new NpcAgent("a");
        a.Remember("quarrel", new(1, 0, "p", "quarrel", 10, TargetId: "a"));
        a.Observe(new(2, 1, "p", "apology", 10, 50, TargetId: "a"), resolves: 1);
        a.Observe(new(3, 1, "p", "helped", 40, 50, TargetId: "a"));
        var data = Copy(a.Capture("g"));
        var closed = data.Recollections!["quarrel"];
        Assert.Equal(2, closed.ResolvedBy);

        AgentSnapshot With(Recollection memory) =>
            data with { Recollections = new Dictionary<string, Recollection> { ["quarrel"] = memory } };
        using var earlier = NpcAgent.Restore("g", "a", With(closed with { ResolvedBy = null }));
        Assert.Equal(closed, earlier.Recollections["quarrel"]);
        Assert.Equal(3, earlier.DescribeForSpeech("p", Profile, Describe).MemoryId);

        foreach (long wrong in new long[] { 1, 3, 4 })
            Assert.Throws<InvalidDataException>(() => NpcAgent.Restore("g", "a", With(closed with { ResolvedBy = wrong })));

        using var open = new NpcAgent("a");
        open.Remember("quarrel", new(1, 0, "p", "quarrel", 10, TargetId: "a"));
        open.Observe(new(2, 1, "p", "helped", 40, 50, TargetId: "a"));
        var unresolved = open.Capture("g");
        Assert.Throws<InvalidDataException>(() => NpcAgent.Restore("g", "a", unresolved with
        {
            Recollections = new Dictionary<string, Recollection>
                { ["quarrel"] = unresolved.Recollections!["quarrel"] with { ResolvedBy = 2 } }
        }));
    }
}
