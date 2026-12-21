using System.Text.Json;
using System.Text.Json.Nodes;
using Npc.Autonomy;
using Npc.Decision;
using Npc.Execution;
using Npc.Memory;
using Npc.Relationship;
using Xunit;

namespace Tests;

public sealed class IntegrityTests
{
    private static Opportunity Job(string target = "door") =>
        new("help", target, new Goal("team", 0), _ => Evaluation.Allow(1, "open"));

    private static NpcAgent Working()
    {
        var a = new NpcAgent("worker");
        a.Observe(new(1, 0, "friend", "helped", 60), 20, new("thanks", 30, 1));
        a.Learn(2, "assist", 15, 50);
        Assert.True(a.TryStart(a.Decide([Job()], request: "help"), _ => true));
        return a;
    }

    [Theory]
    [InlineData("Journal", "History")]
    [InlineData("Trust", "Links")]
    [InlineData("Emotions", "Active")]
    [InlineData("Trust", "Initial")]
    [InlineData("Journal", "Capacity")]
    public void MissingAndNullStateCannotSilentlyEraseData(string part, string field)
    {
        using var a = Working();
        var board = new WorkBoard();
        foreach (var missing in new[] { false, true })
        {
            var copy = JsonSerializer.SerializeToNode(a.Capture("game"))!;
            var obj = copy[part]!.AsObject();
            if (missing) Assert.True(obj.Remove(field));
            else obj[field] = null;
            var failure = Record.Exception(() =>
            {
                var state = copy.Deserialize<AgentSnapshot>()!;
                using var unexpected = NpcAgent.Restore("game", "worker", state, board);
            });
            Assert.True(failure is InvalidDataException or ArgumentNullException or JsonException, failure?.ToString());
            Assert.Null(board.OwnerOf("door"));
        }
        using var empty = new NpcAgent("empty");
        using var valid = NpcAgent.Restore("game", "empty",
            JsonSerializer.Deserialize<AgentSnapshot>(JsonSerializer.Serialize(empty.Capture("game")))!);
        Assert.Empty(valid.Journal.History);
        Assert.Empty(valid.Trust.Links);
        Assert.Empty(valid.Emotions.Active);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(50)]
    public void SavedInitialTrustIsKeptExactly(int initial)
    {
        using var a = Working();
        var data = a.Capture("game");
        data = data with { Trust = new TrustMap(initial, data.Trust.Links) };
        var board = new WorkBoard();
        using var restored = NpcAgent.Restore("game", "worker",
            JsonSerializer.Deserialize<AgentSnapshot>(JsonSerializer.Serialize(data))!, board);
        Assert.Equal(initial, restored.Trust.Get("stranger"));
        Assert.Equal(70, restored.Trust.Get("friend"));
        Assert.Equal("worker", board.OwnerOf("door"));
    }

    [Theory]
    [InlineData("Trust")]
    [InlineData("Emotions")]
    public void TrustAndFeelingMustBelongToTheSubjectOfTheirEvent(string part)
    {
        using var a = Working();
        var copy = JsonSerializer.SerializeToNode(a.Capture("game"))!;
        if (part == "Trust")
        {
            var links = copy["Trust"]!["Links"]!.AsObject();
            var friend = links["friend"]!;
            Assert.True(links.Remove("friend"));
            links["visitor"] = friend;
        }
        else copy["Emotions"]!["Active"]![0]!["SubjectId"] = "visitor";
        var board = new WorkBoard();
        Assert.Throws<InvalidDataException>(() =>
            NpcAgent.Restore("game", "worker", copy.Deserialize<AgentSnapshot>()!, board));
        Assert.Null(board.OwnerOf("door"));
    }

    [Fact]
    public void TrustAndFeelingSurviveWhenTheirEventExpiredNormally()
    {
        using var a = new NpcAgent("worker");
        a.Observe(new(1, 0, "friend", "helped", 60, Lifetime: 2), 20, new("thanks", 30, 1));
        a.AdvanceTo(5);
        Assert.Empty(a.Journal.History);
        var text = JsonSerializer.Serialize(a.Capture("game"));
        using var restored = NpcAgent.Restore("game", "worker", JsonSerializer.Deserialize<AgentSnapshot>(text)!);
        Assert.Equal(70, restored.Trust.Get("friend"));
        Assert.Equal(25, restored.Emotions.Get("friend", "thanks"));
    }

    [Fact]
    public void LongTermMemoryCannotContradictAKeptResolution()
    {
        using var a = new NpcAgent("worker");
        a.Observe(new(1, 0, "friend", "insult", 60));
        a.Observe(new(2, 1, "friend", "apology", 50, Lifetime: 2), resolves: 1);
        a.AdvanceTo(5);
        var data = a.Capture("game");
        Assert.Equal(2, data.Journal.History.Single().Resolution!.Id);
        var fake = new Experience(2, 1, "friend", "gift", 50, ObserverId: "worker");
        var bad = data with { Recollections = new Dictionary<string, Recollection> { ["gift"] = new(fake, 1) } };
        Assert.Throws<InvalidDataException>(() => NpcAgent.Restore("game", "worker", bad));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AcceptedTargetCheckedBeforeReservationEvenIfSuspended(bool suspended)
    {
        using var a = Working();
        if (suspended) Assert.True(a.TryPause(a.CurrentToken));
        var data = a.Capture("game");
        var state = data.Execution;
        var bad = (state.Current ?? state.Suspended!) with { TargetId = "other" };
        var board = new WorkBoard();
        var altered = data with { Execution = suspended ? state with { Suspended = bad } : state with { Current = bad } };
        Assert.Throws<InvalidDataException>(() => NpcAgent.Restore("game", "worker", altered, board));
        Assert.Null(board.OwnerOf("other"));
    }

    [Fact]
    public void RefusalCanStillReserveAnAlternativeAfterLoad()
    {
        using var a = new NpcAgent("worker");
        var refusal = Job() with { Evaluate = _ => Evaluation.Refuse("unsafe") };
        var alternative = Job("garden") with { Id = "wait" };
        Assert.True(a.TryStart(a.Decide([refusal, alternative], request: "help"), _ => true));
        var board = new WorkBoard();
        using var restored = NpcAgent.Restore("game", "worker", a.Capture("game"), board);
        Assert.Equal("worker", board.OwnerOf("garden"));
        Assert.Null(board.OwnerOf("door"));
    }

    [Theory]
    [InlineData(int.MaxValue, 1)]
    [InlineData(int.MinValue, -1)]
    public void OnlyTheFinalScoreMustFit(int points, int priority)
    {
        using var a = new NpcAgent("worker", preferences: new Dictionary<string, int> { ["team"] = -priority });
        var job = Job() with { Evaluate = _ => Evaluation.Allow(points, "ok"), Goal = new("team", priority) };
        Assert.Equal(points, a.Decide([job]).Decision.Trace.Single().Evaluation.Score);
        Assert.Throws<OverflowException>(() => a.Decide([job with { PreferenceKey = "other" }]));
    }

    [Fact]
    public void TerminalVersionRejectedBeforeTakingTheBoard()
    {
        using var a = Working();
        var snap = a.Capture("game");
        var board = new WorkBoard();
        var bad = snap with { Execution = snap.Execution with { Version = long.MaxValue - 1 } };
        Assert.Throws<InvalidDataException>(() => NpcAgent.Restore("game", "worker", bad, board));
        Assert.Null(board.OwnerOf("door"));
    }

    [Fact]
    public void ContentionCanYieldToOtherWorkOnlyWhenRetryIsReady()
    {
        var board = new WorkBoard();
        using var a = new NpcAgent("worker", board: board);
        var retry = Job() with { Policy = new(MaxRetries: 1) };
        Assert.True(a.TryStart(a.Decide([retry]), _ => true));
        Assert.True(a.TryFail(a.CurrentToken, "path"));
        using var claim = board.TryReserve("door", "player");
        var token = a.CurrentToken;
        Assert.False(a.TryRetry(token, _ => true, cancelIfReserved: true));
        a.AdvanceTo(1);
        Assert.False(a.TryRetry(Guid.NewGuid(), _ => true, cancelIfReserved: true));
        Assert.Equal(ActionPhase.RetryWait, a.Execution.Current!.Phase);
        Assert.False(a.TryRetry(token, _ => true, cancelIfReserved: true));
        Assert.Equal("player", board.OwnerOf("door"));
        Assert.Null(a.Execution.Current);
        Assert.Equal("reserved", a.Execution.Last!.Reason);
        Assert.NotNull(a.Decide([Job("other")]).Selected);
    }

    [Fact]
    public void ExhaustedVersionDoesNotPreventRelease()
    {
        using var a = Working();
        var snapshot = a.Capture("game");
        var board = new WorkBoard();
        var near = snapshot with { Execution = snapshot.Execution with { Version = long.MaxValue - 2 } };
        using var copy = NpcAgent.Restore("game", "worker", near, board);
        copy.AdvanceTo(1);
        Assert.Throws<InvalidDataException>(() => copy.Capture("game"));
        copy.Dispose();
        Assert.Null(board.OwnerOf("door"));
    }

    [Fact]
    public void DisposedAgentDoesNotChangeStateOrCompleteLateWork()
    {
        using var a = Working();
        var tok = a.CurrentToken;
        a.Dispose();
        a.Dispose();
        Assert.False(a.TryComplete(tok, _ => true));
        Assert.Throws<ObjectDisposedException>(() => a.Learn(3, "assist", 5, 20));
        Assert.Throws<ObjectDisposedException>(() => a.Observe(new(3, 2, "friend", "thanks", 60)));
        Assert.Throws<ObjectDisposedException>(() => a.AdvanceTo(5));
        Assert.Throws<ObjectDisposedException>(() => a.Capture("game"));
    }

    [Fact]
    public void GameObservationCannotImpersonateLearning()
    {
        using var a = new NpcAgent("worker");
        Assert.Throws<ArgumentException>(() => a.Observe(new(1, 0, "friend", "npc.feedback.negative", 80,
            Lifetime: 10, TargetId: "worker")));
        Assert.Equal(0, a.Journal.LastId);
        Assert.True(a.Learn(1, "friend", -80, 10));
        Assert.Equal(-80, a.Decide([Job() with { ExperienceKey = "friend" }]).Scores["help"].Learned);
    }

    [Fact]
    public void LearnedScoresDoNotConsumeAllEightDecisionMemories()
    {
        using var a = new NpcAgent("worker");
        a.Observe(new(1, 0, "ally", "covered", 80));
        for (int i = 2; i <= 9; i++) a.Learn(i, "assist", 100, 1000);
        var job = Job() with { ExperienceKey = "assist", Evaluate = s => s.Memories.Single().Kind == "covered"
            ? Evaluation.Allow(5, "yes") : Evaluation.Block("no") };
        var plan = a.Decide([job]);
        Assert.Equal("help", plan.Selected?.Id);
        Assert.Equal(100, plan.Scores["help"].Learned);
    }

    [Fact]
    public void EarlierSuspendedDeadlineGivesSameCooldownOrderWhenSkipped()
    {
        static ExecutionState Expire(bool jump)
        {
            using var a = new NpcAgent("worker");
            Opportunity Timed(string key, int until) => Job(key) with
                { Id = key, Goal = new(key, 1, Until: until), Policy = new(Cooldown: 10) };
            Assert.True(a.TryStart(a.Decide([Timed("earlier", 2)]), _ => true));
            Assert.True(a.TryPause(a.CurrentToken));
            Assert.True(a.TryStart(a.Decide([Timed("later", 4)]), _ => true));
            if (!jump) for (int t = 1; t < 6; t++) a.AdvanceTo(t);
            a.AdvanceTo(6);
            return a.Execution;
        }
        var fast = Expire(true);
        var slow = Expire(false);
        Assert.Equal(slow.Last, fast.Last);
        Assert.Equal(slow.Cooldowns.ToArray(), fast.Cooldowns.ToArray());
    }
}
