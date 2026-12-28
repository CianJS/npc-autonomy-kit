using System.Text.Json;
using Npc.Autonomy;
using Npc.Decision;
using Npc.Execution;
using Npc.Memory;
using Xunit;

namespace Tests;

// 욕구 없는 NPC의 일에 Serves만 있으면 스키마 2로 저장돼, 공개판 v1.0.0이 오류 없이 읽고 값을 버렸다.
// 실제 공개 DLL과 주고받는 검사는 verification/SaveCompat에 있다.
public sealed class ReleaseSaveTests
{
    private static NpcAgent Load(AgentSnapshot saved) =>
        NpcAgent.Restore("g", "a", JsonSerializer.Deserialize<AgentSnapshot>(JsonSerializer.Serialize(saved))!);

    // running, paused, retry, consent 가운데 한 상태로 멈춘 일.
    private static NpcAgent Working(string state, Relief? serves, string? teaches = null)
    {
        var npc = new NpcAgent("a");
        var policy = new ActionPolicy(Duration: 2, Cooldown: 3, MaxRetries: 1, RetryDelay: 2, NeedsConsent: state == "consent") { Serves = serves, Teaches = teaches };
        Assert.True(npc.TryStart(npc.Decide([new("mop", "floor", new("work", 0), _ => Evaluation.Allow(10, "free"), policy)]), _ => true));
        npc.AdvanceTo(1);
        if (state == "paused") Assert.True(npc.TryPause(npc.CurrentToken));
        if (state == "retry") Assert.True(npc.TryFail(npc.CurrentToken, "slipped"));
        return npc;
    }

    private static string Finish(NpcAgent npc)
    {
        if (npc.Execution.Suspended != null) Assert.True(npc.TryResume(npc.SuspendedToken, _ => true));
        if (npc.Execution.Current!.Phase == ActionPhase.AwaitingConsent) Assert.True(npc.TryApprove(npc.CurrentToken, _ => true));
        if (npc.Execution.Current!.Phase == ActionPhase.RetryWait)
        {
            npc.AdvanceTo(npc.Tick + npc.Execution.Current.RetryIn);
            Assert.True(npc.TryRetry(npc.CurrentToken, _ => true));
        }
        npc.AdvanceTo(npc.Tick + npc.Execution.Current!.Remaining);
        var token = npc.CurrentToken;
        Assert.True(npc.TryComplete(token, _ => true));
        Assert.False(npc.TryComplete(token, _ => true));
        return JsonSerializer.Serialize(npc.Capture("g"));
    }

    [Theory]
    [InlineData("running", "Execution.Current.Policy.Serves")]
    [InlineData("paused", "Execution.Suspended.Policy.Serves")]
    [InlineData("retry", "Execution.Current.Policy.Serves")]
    [InlineData("consent", "Execution.Current.Policy.Serves")]
    public void ServesAloneRaisesTheVersionAndTheOlderNumberIsStillRead(string state, string path)
    {
        using var npc = Working(state, new("rest", 30));
        var saved = npc.Capture("g");
        Assert.Equal(3, saved.Version);
        Assert.Equal([path], saved.FindV100Losses());

        // 이전 소스 빌드가 쓴 저장. 번호만 2이고 나머지는 같다.
        using var current = Load(saved);
        using var legacy = Load(saved with { Version = 2 });
        var json = JsonSerializer.Serialize(saved);
        Assert.Equal(json, JsonSerializer.Serialize(current.Capture("g")));
        Assert.Equal(json, JsonSerializer.Serialize(legacy.Capture("g")));

        var end = Finish(npc);
        Assert.Contains("\"Version\":2,\"Game\"", end); // 일이 끝나 새 값이 없으면 다시 공개판이 읽는 형식이다.
        Assert.Equal(end, Finish(current));
        Assert.Equal(end, Finish(legacy));
    }

    [Theory]
    [InlineData("running")]
    [InlineData("paused")]
    [InlineData("retry")]
    [InlineData("consent")]
    public void WorkWithoutNewValuesKeepsThePublicFormat(string state)
    {
        using var npc = Working(state, null);
        var saved = npc.Capture("g");
        Assert.Equal(2, saved.Version);
        Assert.Empty(saved.FindV100Losses());
        using var loaded = Load(saved);
        Assert.Equal(Finish(npc), Finish(loaded));
    }

    [Fact]
    public void VersionAndContentsMustMatch()
    {
        using var plain = Working("running", null);
        using var serving = Working("running", new("rest", 30));
        using var learning = Working("paused", new("rest", 30), "floor");
        using var needy = new NpcAgent("a", [new("rest", Level: 70)]);
        var (bare, serves, both, needs) = (plain.Capture("g"), serving.Capture("g"), learning.Capture("g"), needy.Capture("g"));
        Assert.Equal(["Execution.Suspended.Policy.Serves", "Execution.Suspended.Policy.Teaches"], both.FindV100Losses());
        Assert.Equal(["Needs"], needs.FindV100Losses());

        foreach (var bad in new[]
        {
            bare with { Version = 3 }, bare with { Version = 4 }, bare with { Version = 0 },
            both with { Version = 2 },    // Serves를 봐주더라도 함께 있는 Teaches까지 넘어가지 않는다.
            needs with { Version = 2 },
            serves with { Version = 2, Needs = needs.Needs },
            serves with { Version = 1, Recollections = null }
        })
            Assert.Throws<InvalidDataException>(() => NpcAgent.Restore("g", "a", bad));
        Assert.Throws<InvalidDataException>(() => NpcAgent.Restore("g", "b", serves));
        Assert.Throws<InvalidDataException>(() => NpcAgent.Restore("other", "a", serves));
    }

    [Fact]
    public void EveryValueTheReleaseDoesNotKnowIsListed()
    {
        using var npc = new NpcAgent("a", [new("rest", Level: 70)]);
        using (var other = new NpcAgent("b"))
        {
            Opportunity errand = new("errand", null, new("work", 0), _ => Evaluation.Allow(10, "free"));
            Assert.True(other.TryStart(other.Decide([errand], request: "errand", requester: "a"), _ => true));
            Assert.True(other.TryCancel(other.CurrentToken));
            Assert.Equal(DeedEffect.Broken, npc.ObserveDeed(1, other.LastDeed!, 30));
        }
        Assert.True(npc.Observe(new Experience(2, 0, "guest", "spill", 70)));
        Opportunity mop = new("mop", null, new("work", 0), _ => Evaluation.Allow(10, "free"),
            new ActionPolicy(1, Cooldown: 0) { Serves = new("rest", 30), Teaches = "floor" }) { Incident = new(2, Within: 9) };
        Assert.True(npc.TryStart(npc.Decide([mop]), _ => true));
        Assert.Equal(["Needs", "CurrentGoal", "HandledEvents", "Bonds", "Execution.Current.Policy.Serves", "Execution.Current.Policy.Teaches",
            "Execution.Current.CauseEventId"], npc.Capture("g").FindV100Losses());
        npc.AdvanceTo(1);
        Assert.True(npc.TryComplete(npc.CurrentToken, _ => true));
        Assert.True(npc.LearnFrom(npc.LastDeed!, 60));
        Assert.Equal(["Needs", "HandledEvents", "Bonds", "Lessons"], npc.Capture("g").FindV100Losses());
    }
}
