using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Npc.Autonomy;
using Npc.Decision;
using Npc.Emotion;
using Npc.Execution;
using Npc.Memory;
using Xunit;

namespace Tests;

// 게임이 고르는 짧은 저장. 기본 호출의 모양은 AgentTests가 빌드별로 고정하므로 여기서는 게임 쪽 옵션만 바꾼다.
// 단일 DLL에도 같은 파일을 컴파일해 두 빌드가 같은 글자를 쓰고 읽는지 본다.
public sealed class CompactSaveTests
{
    // docs/integration-1.0.md에 적은 설정 그대로다.
    private static readonly JsonSerializerOptions Compact = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
    private static readonly string[] Autonomy = ["Needs", "CurrentGoal", "HandledEvents", "Bonds", "Lessons", "UsedMotives"];

    private static string Full(NpcAgent npc) => JsonSerializer.Serialize(npc.Capture("g"));
    private static string Short(NpcAgent npc) => JsonSerializer.Serialize(npc.Capture("g"), Compact);
    // 읽을 때는 기본 설정이다. 옵션을 모르는 기존 불러오기 코드가 그대로 읽어야 한다.
    private static NpcAgent Load(string json) => NpcAgent.Restore("g", "a", JsonSerializer.Deserialize<AgentSnapshot>(json)!);

    private sealed class Reply : IDialogueModel
    {
        public Task<string?> GenerateAsync(DialoguePrompt prompt, CancellationToken token) => Task.FromResult<string?>("약속을 어겨서 서운해요.");
    }

    private static Opportunity Job(string id, ActionPolicy? policy = null) =>
        new(id, null, new Goal("work", 0), _ => Evaluation.Allow(10, "free"), policy ?? new(0, 0));

    // 선택 필드 여섯 개와 진행 중인 일의 선택 필드 네 개가 모두 값을 가진다.
    private static async Task<NpcAgent> Busy()
    {
        var npc = new NpcAgent("a", [new("rest", Level: 70, Rise: 1, Every: 4)], preferences: new Dictionary<string, int> { ["tidy"] = 5 });
        using (var other = new NpcAgent("b"))
        {
            Assert.True(other.TryStart(other.Decide([Job("errand")], request: "errand", requester: "a"), _ => true));
            Assert.True(other.TryCancel(other.CurrentToken));
            Assert.Equal(DeedEffect.Broken, npc.ObserveDeed(1, other.LastDeed!, 30));
        }
        Assert.True(npc.TryStart(npc.Decide([Job("grind", new(0, 3) { Teaches = "mill" })]), _ => true));
        Assert.True(npc.TryComplete(npc.CurrentToken, _ => true));
        Assert.True(npc.LearnFrom(npc.LastDeed!, -60));
        Assert.True(npc.Observe(new(2, 0, "guest", "spill", 70), feeling: new("worry", 20, 1)));
        var mop = Job("mop", new(Duration: 3, Cooldown: 2) { Serves = new("rest", 30), Teaches = "floor" }) with { Incident = new(2, Within: 9) };
        Assert.True(npc.TryStart(npc.Decide([mop]), _ => true));

        var scene = new SpeechScene(new("나래", "차분함", "존댓말"), "b", "보라", "가게 안") { WhileWorking = true, Motive = _ => "약속을 어겨서 서운하다" };
        var chat = new Conversation("a", "b");
        var turn = npc.TryBeginSpeech(chat, scene, new DialogueService(new Reply()))!;
        await turn.Ready;
        Assert.True(npc.TryPresentSpeech(turn, chat, scene, out _));
        return npc;
    }

    [Fact]
    public void AnEmptyCompactSaveHasOneShapeInBothBuildsAndLoadsWithDefaultOptions()
    {
        using var npc = new NpcAgent("a");
        var json = Short(npc);
        Assert.Equal("{\"Version\":2,\"Game\":\"g\",\"Execution\":{\"NpcId\":\"a\",\"Tick\":0,\"Version\":0,\"Cooldowns\":[]}," +
            "\"Journal\":{\"Capacity\":64,\"LastId\":0,\"Tick\":0,\"History\":[]},\"Trust\":{\"Initial\":50,\"Links\":{}}," +
            "\"Emotions\":{\"Tick\":0,\"LastId\":0,\"Active\":[]},\"Preferences\":{},\"Recollections\":{}}", json);
        using var loaded = Load(json);
        Assert.Equal(Full(npc), Full(loaded));
        Assert.Equal(json, Short(loaded));
        using var old = Load(Full(npc)); // null이 적힌 기존 저장도 그대로 읽고 짧게 다시 쓸 수 있다.
        Assert.Equal(json, Short(old));
    }

    [Fact]
    public async Task AnActiveCompactSaveKeepsEverythingAndBehavesTheSameAfterwards()
    {
        using var npc = await Busy();
        var full = Full(npc);
        var json = Short(npc);
        var root = JsonNode.Parse(json)!.AsObject();
        Assert.All(Autonomy, key => Assert.NotNull(root[key]));
        var job = root["Execution"]!["Current"]!;
        Assert.All(new[] { job["GoalUntil"], job["CauseEventId"], job["Policy"]!["Serves"], job["Policy"]!["Teaches"] }, Assert.NotNull);
        Assert.Equal(3, (int)root["Version"]!);
        Assert.DoesNotContain(":null", json);

        static string Finish(NpcAgent npc)
        {
            npc.AdvanceTo(3);
            Assert.True(npc.TryComplete(npc.CurrentToken, _ => true));
            Assert.True(npc.LearnFrom(npc.LastDeed!, 80));
            npc.AdvanceTo(20);
            return Full(npc);
        }
        using var fromShort = Load(json);
        using var fromFull = Load(full);
        Assert.Equal(full, Full(fromShort));
        Assert.Equal(json, Short(fromFull));
        var after = Finish(npc);
        Assert.Equal(after, Finish(fromShort));
        Assert.Equal(after, Finish(fromFull));
    }

    // null만 빼는 설정이다. 0이나 빈 목록까지 빼면 필수 값을 잃는다.
    [Fact]
    public void ZeroAndEmptyValuesStayAndMissingRequiredOnesAreStillRejected()
    {
        using var npc = new NpcAgent("a", needs: [new("rest", Level: 0)]);
        var json = Short(npc);
        Assert.Contains("\"Level\":0", json);
        Assert.DoesNotContain("CurrentGoal", json);
        Assert.Equal(0, Assert.Single(Load(json).Needs).Level);
        foreach (var (owner, key) in new[] { ("Journal", "Capacity"), ("Journal", "History"), ("Trust", "Initial"), ("Trust", "Links"), ("Emotions", "Active"), ("Execution", "Cooldowns") })
        {
            var broken = JsonNode.Parse(json)!;
            Assert.True(broken[owner]!.AsObject().Remove(key));
            Assert.ThrowsAny<Exception>(() => Load(broken.ToJsonString()));
        }
    }
}
