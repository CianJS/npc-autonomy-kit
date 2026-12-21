using System.Text.Json;
using Npc.Autonomy;
using Npc.Decision;
using Npc.Execution;
using Npc.Memory;
using Xunit;

namespace Tests;

public sealed class ExperienceTests
{
    private readonly Opportunity _help = new("help", "door", new Goal("team", 5),
        _ => Evaluation.Allow(40, "free"), new ActionPolicy(Duration: 3, Cooldown: 5), "shift:a");
    private readonly Opportunity _wait = new("wait", null, new Goal("rest", 0),
        _ => Evaluation.Allow(50, "tired"));

    private static AgentSnapshot RoundTrip(NpcAgent npc) =>
        JsonSerializer.Deserialize<AgentSnapshot>(JsonSerializer.Serialize(npc.Capture("test")))!;

    [Fact]
    public void SameSituationDifferentHistoryFadesAndCannotOverrideHardRules()
    {
        var a = new NpcAgent("a");
        var b = new NpcAgent("b");
        Assert.Equal(_wait, a.Decide([_help, _wait]).Selected);
        Assert.True(a.Learn(1, "shift:a", 20, 10));
        Assert.False(a.Learn(1, "shift:a", 20, 10));
        Assert.True(a.Learn(2, "shift:b", -80, 10));
        var learned = a.Decide([_help, _wait]);
        Assert.Equal(_help, learned.Selected);
        Assert.Equal(new long[] { 1 }, learned.Scores["help"].ExperienceIds);
        Assert.Equal(_wait, b.Decide([_help, _wait]).Selected);
        Assert.Equal(_wait, a.Decide([_help with { Evaluate = _ => Evaluation.Block("occupied") }, _wait]).Selected);
        Assert.Equal(_wait, a.Decide([_help, _wait], request: "wait").Selected);
        a.AdvanceTo(5);
        Assert.Equal(10, a.Decide([_help, _wait]).Scores["help"].Learned);
        a.AdvanceTo(10);
        Assert.Equal(_wait, a.Decide([_help, _wait]).Selected);
        Assert.False(a.Learn(1, "shift:a", 20, 10));
    }

    [Fact]
    public void SameScenarioUsesIndividualPreferencesAndRestoresThemWithEvidence()
    {
        var profile = new Dictionary<string, int> { ["team"] = 7, ["cautious"] = -30 };
        using var a = new NpcAgent("a", preferences: profile);
        using var b = new NpcAgent("b");
        profile.Clear();
        Assert.Equal(_help, a.Decide([_help, _wait]).Selected);
        Assert.Equal(_wait, b.Decide([_help, _wait]).Selected);
        a.Learn(1, "shift:a", 10, 20);
        using var loaded = NpcAgent.Restore("test", "a", RoundTrip(a));
        var later = loaded.Decide([_help, _wait]);
        Assert.Equal(7, later.Scores["help"].Preference);
        Assert.Equal(10, later.Scores["help"].Learned);
        Assert.Equal(62, later.Decision.Trace.Single(t => t.Id == "help").Evaluation.Score);
        Assert.Equal(_wait, loaded.Decide([_help with { PreferenceKey = "cautious" }, _wait]).Selected);
        Assert.Equal(_wait, loaded.Decide([_help, _wait], request: "wait").Selected);
        Assert.Equal(_wait, loaded.Decide([_help with { Evaluate = _ => Evaluation.Refuse("unsafe") }, _wait]).Selected);
        Assert.Throws<ArgumentException>(() => new NpcAgent("x", preferences: new Dictionary<string, int> { [" "] = 1 }));
    }

    [Fact]
    public void NewInformationInvalidatesDecisionsAndInvalidEmotionIsAtomic()
    {
        var npc = new NpcAgent("a");
        var initial = npc.Decide([_wait]);
        var help = new Experience(1, 0, "friend", "helped", 70, TargetId: "a");
        Assert.True(npc.Observe(help, 15, new("thanks", 60, 5)));
        Assert.False(npc.TryStart(initial, _ => true));
        Assert.False(npc.Observe(help, 15, new("thanks", 60, 5)));
        Assert.Equal(65, npc.Trust.Get("friend"));
        var state = npc.Capture("test");
        Assert.Throws<ArgumentOutOfRangeException>(() => npc.Observe(help with { Id = 2, Tick = 1 }, -10, new("x", 1, 0)));
        Assert.Throws<ArgumentException>(() => npc.Observe(help with { Id = 2, ObserverId = "other" }));
        Assert.Equal(state, npc.Capture("test"));
    }

    [Fact]
    public void SnapshotRestoresDurationClaimTrustEmotionAndFeedbackButNotCallback()
    {
        var board = new WorkBoard();
        var npc = new NpcAgent("a", board: board);
        npc.Observe(new Experience(1, 0, "b", "helped", 60), 5, new("joy", 30, 2));
        npc.Learn(2, "shift:a", 20, 100);
        Assert.True(npc.TryStart(npc.Decide([_help, _wait]), _ => true));
        npc.AdvanceTo(1);
        var old = npc.CurrentToken;
        var data = RoundTrip(npc);
        Assert.Throws<InvalidDataException>(() => NpcAgent.Restore("test", "a", data, board));
        npc.Dispose();
        using var loaded = NpcAgent.Restore("test", "a", data, board);
        Assert.Equal("a", board.OwnerOf("door"));
        Assert.False(loaded.Observe(new Experience(1, 0, "b", "helped", 60), 5, new("joy", 30, 2)));
        Assert.False(loaded.Learn(2, "shift:a", 20, 100));
        Assert.Equal(2, loaded.Journal.LastId);
        Assert.Equal(2, loaded.Execution.Current!.Remaining);
        Assert.Equal(55, loaded.Trust.Get("b"));
        Assert.Equal(28, loaded.Emotions.Get("b", "joy"));
        loaded.AdvanceTo(3);
        Assert.False(loaded.TryComplete(old, _ => true));
        Assert.True(loaded.TryComplete(loaded.CurrentToken, _ => true));
        Assert.Null(board.OwnerOf("door"));
        loaded.AdvanceTo(10);
        Assert.Equal(_help, loaded.Decide([_wait, _help]).Selected);
    }

    [Fact]
    public void CorruptOrForeignSnapshotsAreRejectedBeforeReservations()
    {
        var a = new NpcAgent("a");
        a.Learn(1, "shift:a", 4, 20);
        Assert.True(a.TryStart(a.Decide([_help]), _ => true));
        var data = RoundTrip(a);
        var board = new WorkBoard();
        foreach (var invalid in new[] {
            data with { Version = data.Version + 1 }, data with { Game = "other" },
            data with { Execution = data.Execution with { NpcId = "other" } },
            data with { Execution = data.Execution with { Tick = 5 } },
            data with { Trust = data.Trust.Apply("x", 50, 1) },
            data with { Journal = new MemoryJournal().Record(new Experience(1, 0, "x", "event", 1, ObserverId: "b")) }
        })
            Assert.Throws<InvalidDataException>(() => NpcAgent.Restore("test", "a", invalid, board));
        Assert.Null(board.OwnerOf("door"));
    }

    [Fact]
    public void EvidenceIsBoundedAndNegativeExperienceAlsoChangesTheDecision()
    {
        var npc = new NpcAgent("a");
        for (int i = 1; i <= 80; i++) npc.Learn(i, "shift:a", -90, 70);
        var plan = npc.Decide([_help, _wait]);
        Assert.Equal(-100, plan.Scores["help"].Learned);
        Assert.Equal(64, npc.Journal.History.Count);
        Assert.Equal(_wait, plan.Selected);
        var blocked = _help with { Evaluate = _ => Evaluation.Refuse("unsafe") };
        Assert.Equal(CommandResult.Refused, npc.Decide([blocked, _wait], request: "help").Decision.Command);
        Assert.Throws<ArgumentOutOfRangeException>(() => npc.Learn(81, "bad", 0, 5));
    }
}
