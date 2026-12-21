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

    private static Plan Next(NpcAgent npc, string partner) =>
        npc.Decide(Inn.SharedShift.Duties(npc, partner, "table", 2));

    // 근무 한 번: 홀 서빙이 끝날 때까지 고른 일을 이어 한다. 요청·정리만으로는 배우지 않고,
    // TryComplete로 확정된 서빙만 그 동료와의 분담 결과로 배운다.
    private static void Shift(NpcAgent npc, string partner, bool shared)
    {
        for (int step = 0; step < 3; step++)
        {
            Assert.True(npc.TryStart(Next(npc, partner), _ => true));
            var action = npc.Execution.Current!.ActionId;
            npc.AdvanceTo(npc.Tick + 1);
            var before = npc.Journal.LastId;
            var token = npc.CurrentToken;
            Assert.True(Inn.SharedShift.Finish(npc, token, _ => true, partner, shared, before + 1));
            Assert.False(Inn.SharedShift.Finish(npc, token, _ => true, partner, shared, before + 1));
            if (action == "serve")
            {
                Assert.Equal(before + 1, npc.Journal.LastId);
                npc.AdvanceTo(npc.Tick + 1);
                return;
            }
            Assert.Equal(before, npc.Journal.LastId);
        }
        Assert.Fail("serving never finished");
    }

    // 정해진 횟수 대신 상한 안에서 선택이 바뀔 때까지 근무한다. peer는 같은 시간에 반대 경험을 한다.
    private static void WorkUntil(NpcAgent npc, string partner, bool shared, string expected, NpcAgent? peer = null)
    {
        for (int i = 0; Next(npc, partner).Selected!.Id != expected; i++)
        {
            Assert.True(i < 12, $"{npc.Id} never chose {expected}");
            Shift(npc, partner, shared);
            if (peer != null) Shift(peer, partner, !shared);
        }
    }

    [Fact]
    public void OnlyTheStaffWhoCarriedTheHallAsksForHelpUnderEqualTrust()
    {
        using var mira = new NpcAgent("mira");
        using var sena = new NpcAgent("sena");
        Assert.Equal("serve", Next(mira, "tobin").Selected!.Id);
        Assert.Equal("serve", Next(sena, "tobin").Selected!.Id);

        WorkUntil(mira, "tobin", shared: false, "ask:tobin", peer: sena);
        Assert.Equal(mira.Tick, sena.Tick);
        Assert.Equal(mira.Trust.Get("tobin"), sena.Trust.Get("tobin"));
        var tired = Next(mira, "tobin");
        var fresh = Next(sena, "tobin");
        Assert.Equal(("ask:tobin", "short-handed"), (tired.Selected!.Id, tired.Decision.Reason));
        Assert.True(tired.Scores["ask:tobin"].Learned > 0);
        Assert.NotEmpty(tired.Scores["ask:tobin"].ExperienceIds!);
        Assert.Equal("serve", fresh.Selected!.Id);
        Assert.True(fresh.Scores["ask:tobin"].Learned < 0);
    }

    [Fact]
    public void OnlyConfirmedCompletionTeachesTheSplit()
    {
        using var mira = new NpcAgent("mira");
        Assert.True(mira.TryStart(Next(mira, "tobin"), _ => true));
        mira.AdvanceTo(1);
        var token = mira.CurrentToken;
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Inn.SharedShift.Finish(mira, token, _ => true, "tobin", false, 1, lifetime: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Inn.SharedShift.Finish(mira, token, _ => true, "tobin", false, 0));
        Assert.Equal(token, mira.CurrentToken);
        Assert.False(Inn.SharedShift.Finish(mira, token, _ => false, "tobin", false, 1));
        Assert.Equal(0, mira.Journal.LastId);
        Assert.Equal(0, Next(mira, "tobin").Scores["ask:tobin"].Learned);

        // 도움 요청과 정리가 끝나도 서빙이 끝나기 전까지 분담 경험은 없다.
        using var careful = new NpcAgent("lea", preferences: new Dictionary<string, int> { ["caution"] = 20 });
        Assert.True(careful.TryStart(Next(careful, "tobin"), _ => true));
        Assert.Equal("tidy", careful.Execution.Current!.ActionId);
        careful.AdvanceTo(1);
        Assert.True(Inn.SharedShift.Finish(careful, careful.CurrentToken, _ => true, "tobin", false, 1));
        Assert.Equal(0, careful.Journal.LastId);
        Shift(careful, "tobin", shared: true);
        Assert.Equal(1, careful.Journal.LastId);
        Assert.True(Next(careful, "tobin").Scores["ask:tobin"].Learned < 0);
    }

    [Fact]
    public void NewPartnerRecoveredSplitAndForgettingReturnToServingFirst()
    {
        using var mira = new NpcAgent("mira");
        WorkUntil(mira, "tobin", shared: false, "ask:tobin");
        var other = Next(mira, "lark");
        Assert.Equal("serve", other.Selected!.Id);
        Assert.Equal(0, other.Scores["ask:lark"].Learned);

        WorkUntil(mira, "tobin", shared: true, "serve");
        Assert.True(Next(mira, "tobin").Scores["ask:tobin"].Learned < 10);

        WorkUntil(mira, "tobin", shared: false, "ask:tobin");
        mira.AdvanceTo(mira.Tick + 40);
        var later = Next(mira, "tobin");
        Assert.Equal("serve", later.Selected!.Id);
        Assert.Equal(0, later.Scores["ask:tobin"].Learned);
        Assert.Null(later.Scores["ask:tobin"].ExperienceIds);
    }

    [Fact]
    public void CautiousStaffOffersAnAlternativeWhileEagerStaffServesFirst()
    {
        using var careful = new NpcAgent("a", preferences: new Dictionary<string, int> { ["caution"] = 20 });
        using var eager = new NpcAgent("b", preferences: new Dictionary<string, int> { ["initiative"] = 10 });
        var offer = Next(careful, "tobin");
        Assert.Equal(("tidy", "clear tables"), (offer.Selected!.Id, offer.Decision.Reason));
        Assert.Equal(20, offer.Scores["tidy"].Preference);
        Assert.Equal("serve", careful.Decide(Inn.SharedShift.Duties(careful, "tobin", "table", 2, bowlsDirty: false)).Selected!.Id);
        Assert.Equal("serve", Next(eager, "tobin").Selected!.Id);

        // 같은 과중 경험을 겪으면 성향과 무관하게 이 동료에게 도움을 청하게 된다.
        WorkUntil(careful, "tobin", shared: false, "ask:tobin");
        WorkUntil(eager, "tobin", shared: false, "ask:tobin");
    }

    [Fact]
    public void RestoredStaffCitesTheSameEvidenceForTheSameChoice()
    {
        using var mira = new NpcAgent("mira");
        WorkUntil(mira, "tobin", shared: false, "ask:tobin");
        var before = Next(mira, "tobin");
        using var loaded = NpcAgent.Restore("test", "mira", RoundTrip(mira));
        var after = Next(loaded, "tobin");
        Assert.Equal(before.Selected!.Id, after.Selected!.Id);
        Assert.Equal(before.Decision.Reason, after.Decision.Reason);
        Assert.Equal(before.Scores["ask:tobin"].Learned, after.Scores["ask:tobin"].Learned);
        Assert.Equal(before.Scores["ask:tobin"].ExperienceIds!, after.Scores["ask:tobin"].ExperienceIds!);

        Shift(mira, "tobin", shared: true);
        Shift(loaded, "tobin", shared: true);
        Assert.Equal(Next(mira, "tobin").Scores["ask:tobin"].ExperienceIds!,
            Next(loaded, "tobin").Scores["ask:tobin"].ExperienceIds!);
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
