using System.Text.Json;
using Npc.Autonomy;
using Npc.Decision;
using Npc.Execution;
using Npc.Memory;
using Xunit;

namespace Tests;

// 동기를 말해 달라고 한 첫마디가 장면 설명뿐이면 표시하지 않는다. 확실하지 않으면 전처럼 표시한다.
public sealed class SceneEchoTests
{
    private const string Fog = "등대에 안개가 끼고 있다", FogLine = "등대에 안개가 끼고 있어요.", Missed = "배를 놓쳐서 집에 가고 싶다", Told = "배를 놓쳐서 집에 가고 싶어요.";

    private sealed class Model(params string[] lines) : IDialogueModel
    {
        private int _calls;
        public int Calls => Volatile.Read(ref _calls);
        public string Sent = "";
        public Task<string?> GenerateAsync(DialoguePrompt prompt, CancellationToken token)
        {
            Sent = string.Join("\n", prompt.Messages!.Select(m => m.Content));
            return Task.FromResult<string?>(lines[Math.Min(Interlocked.Increment(ref _calls), lines.Length) - 1]);
        }
    }

    private static Opportunity Job(string id) =>
        new(id, null, new Goal("work", 0), _ => Evaluation.Allow(10, "free"), new ActionPolicy(0, 0));

    // 목표가 하나 있고, 원하면 상대에게 바람맞은 NPC.
    private static NpcAgent Speaker(bool letDown = false)
    {
        var npc = new NpcAgent("a", [new("wish", Level: 60)]);
        if (letDown)
        {
            using var other = new NpcAgent("b");
            Assert.True(other.TryStart(other.Decide([Job("errand")], request: "errand", requester: "a"), _ => true));
            Assert.True(other.TryCancel(other.CurrentToken));
            Assert.Equal(DeedEffect.Broken, npc.ObserveDeed(1, other.LastDeed!, 30));
        }
        npc.Decide([Job("idle")]);
        return npc;
    }

    private static SpeechScene Scene(string situation = Fog, string? motive = Missed, string listener = "선장") =>
        new(new("나래", "차분함", "존댓말"), "b", listener, situation) { OnlyNewMotive = true, Motive = _ => motive };

    private static async Task<bool> Shown(SpeechScene scene, string line, string? heard = null)
    {
        using var npc = Speaker();
        var chat = new Conversation("a", "b");
        if (heard != null) chat.Hear("b", heard);
        var turn = npc.TryBeginSpeech(chat, scene, new DialogueService(new Model(line)))!;
        await turn.Ready;
        Assert.Equal(DialogueSource.Model, turn.Source);
        bool shown = npc.TryPresentSpeech(turn, chat, scene, out var result);
        Assert.Equal(shown ? line : null, result?.Text);
        Assert.Equal(shown && scene.Motive != null ? 1 : 0, npc.UsedMotives.Count);
        return shown;
    }

    [Theory]
    [InlineData(Fog, "선장", Missed, FogLine)]
    [InlineData("온실 유리창이 깨졌다", "정원사", "잠을 설쳐서 눈을 붙이고 싶다", "온실 유리창이 깨졌습니다.")]
    [InlineData("연습실 문이 잠겨 있다", "유나", "발목을 삐어서 공연을 미루고 싶다", "문이 잠겨 있네요!")]
    [InlineData("시장에 손님이 몰려들고 있다", "상인", "밤새 짐을 옮겨 허리가 쑤신다", "손님은 시장에 몰려들고 있지요.")]
    [InlineData("다리 위에 눈이 쌓였다", "하늘", "약을 못 구해서 초조하다", "하늘아, 지금 다리 위에 눈이 쌓였어.")]
    [InlineData("창고 뒤에서 상자를 세고 있다", "반장", "동생이 걱정되어 먼저 돌아가고 싶다", "저는 창고 뒤에서 상자를 세고 있어요.")]
    [InlineData("기차 출발 직전", "역무원", "표를 잃어버려 난처하다", "기차 출발 직전이에요.")]
    [InlineData("우물에 물이 없다", "이장", "발을 헛디뎌 창피하다", "우물에 물이 없어요.")]
    // 실제 모델에서 관찰한 말. 표시하지 않아도 여섯 사례 검사에서는 여전히 실패다.
    [InlineData("성문이 공격받고 있다", "카라", "늑대에게 물려서 잠시 몸을 피하고 싶다", "성문이 공격받고 있어.")]
    public async Task ALineThatOnlyRepeatsTheSceneIsWithheld(string situation, string listener, string motive, string line) =>
        Assert.False(await Shown(Scene(situation, motive, listener), line));

    [Theory]
    [InlineData(Fog, Missed, Told)]
    [InlineData(Fog, Missed, "안개가 끼고 있으니 집에 가고 싶어요.")]
    [InlineData(Fog, Missed, "등대에 안개가 끼고 있어서 무서워요.")]
    [InlineData(Fog, Missed, "등대에 안개가 끼고 있지 않아요.")]
    [InlineData(Fog, Missed, "등대에 안개가 끼고 있어요?")]
    [InlineData(Fog, Missed, "안개가 끼면 곤란해요.")]
    [InlineData(Fog, Missed, "마지막 배가 떠나 버렸어요.")]
    [InlineData("온실 유리창이 깨졌다", "잠을 설쳐서 눈을 붙이고 싶다", "온실 유리창이 깨졌으니 도와주세요.")]
    [InlineData("눈이 와서 춥다", "옷이 젖어 추워서 들어가고 싶다", "눈이 와서 춥다.")]
    [InlineData("다리가 아프다", "오래 걸어 발목이 아파서 앉고 싶다", "다리가 아프네요.")]
    [InlineData("사냥개가 짖고 있다", "사냥개가 무서워서 숨고 싶다", "사냥개가 짖고 있어요.")]
    [InlineData("민호가 우유를 쏟았다", "옷을 버려서 속상하다", "제가 우유를 쏟았어요.")]
    [InlineData("3번 문이 열렸다", "길을 잃어서 불안하다", "5번 문이 열렸어요.")]
    [InlineData("우물에 물이 없다", "발을 헛디뎌 창피하다", "우물에 물이 있어요.")]
    [InlineData("금고 문이 잠겨 있지 않다", "발을 헛디뎌 창피하다", "금고 문이 잠겨 있어요.")]
    [InlineData("종이 안 울렸다", "발을 헛디뎌 창피하다", "종이 울렸어요.")]
    // 이전 실제 모델 기록에서 뜻이 맞았던 다섯 줄.
    [InlineData("가게 뒷문에서 잠깐 쉬고 있다", "준이 우유를 가져온다고 해 놓고 그냥 가 버려서 서운하다", "준이 우유를 가져온다고 해 놓고 약속을 지키지 않아서 서운해요.")]
    [InlineData("가게 뒷문에서 잠깐 쉬고 있다", "점심을 아직 못 먹어서 배가 고프다", "점심을 아직 못 먹어서 배가 고프네요.")]
    [InlineData("울타리 옆 화단에 있다", "보가 물을 길어 온다고 해 놓고 오지 않아 속상하다", "보가 약속한 대로 물을 가져오지 않아서 속상해요.")]
    [InlineData("울타리 옆 화단에 있다", "축제 소식을 듣고 나니 사람들과 어울리고 싶다", "축제 소식을 듣고 나니 사람들과 어울리고 싶어졌어요.")]
    [InlineData("성문이 공격받고 있다", "카라가 옆을 맡겠다고 해 놓고 달아나서 화가 난다", "카라야, 옆 지켜준다고 해 놓고 달아나면 어떻게 하냐?")]
    public async Task ALineThatMaySayMoreThanTheSceneIsShown(string situation, string motive, string line) =>
        Assert.True(await Shown(Scene(situation, motive), line));

    // 장면을 말하는 것 자체가 알맞은 차례다.
    [Fact]
    public async Task DescribingTheSceneIsFineWhenTheMotiveWasNotTheOnlyThingAskedFor()
    {
        Assert.True(await Shown(Scene(), FogLine, heard: "바깥은 어때요?"));
        Assert.True(await Shown(Scene() with { Intent = "날씨를 알린다" }, FogLine));
        Assert.True(await Shown(Scene() with { Focus = new SpeechFocus("안개") }, FogLine));
        Assert.True(await Shown(Scene() with { RequestOutcome = CommandResult.Refused }, FogLine));
        Assert.True(await Shown(Scene() with { Motive = null, OnlyNewMotive = false }, FogLine));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AWithheldLineLeavesNoTraceAndTheMotiveCanStillBeTold(bool reload)
    {
        var npc = Speaker();
        var chat = new Conversation("a", "b");
        var model = new Model(FogLine, Told);
        var service = new DialogueService(model);
        var before = JsonSerializer.Serialize(npc.Capture("g"));
        long version = npc.Execution.Version;

        var turn = npc.TryBeginSpeech(chat, Scene(), service)!;
        await turn.Ready;
        bool asked = false;
        Assert.False(npc.TryPresentSpeech(turn, chat, Scene(), out var line, _ => asked = true));
        Assert.False(npc.TryPresentSpeech(turn, chat, Scene(), out _));
        Assert.Null(line);
        Assert.False(asked);
        Assert.Equal((1, 0, 0, version), (model.Calls, chat.Lines.Count, chat.AutomaticTurns, npc.Execution.Version));
        Assert.Equal(before, JsonSerializer.Serialize(npc.Capture("g")));

        if (reload)
        {
            npc.Dispose();
            npc = NpcAgent.Restore("g", "a", JsonSerializer.Deserialize<AgentSnapshot>(before)!);
        }
        SpeechTurn? next = null;
        for (int i = 0; i < 1000 && (next == null || next.Source == DialogueSource.Busy); i++)
        {
            // 서비스가 앞 요청의 자리를 비우는 일은 응답 뒤에 따로 끝난다.
            if (next != null) { npc.TryPresentSpeech(next, chat, Scene(), out _); await Task.Delay(1); }
            next = npc.TryBeginSpeech(chat, Scene(), service)!;
            await next.Ready;
        }
        Assert.Equal(new SpeechCue(SpeechCueKind.Goal, "wish", null, 0), next!.Cue);
        Assert.True(npc.TryPresentSpeech(next, chat, Scene(), out line));
        Assert.Equal((Told, 2), (line!.Text, model.Calls));
        Assert.Equal(new UsedMotive("b", SpeechCueKind.Goal, "wish", 0), Assert.Single(npc.UsedMotives));
        npc.Dispose();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheSchedulerDoesNotGenerateAWithheldLineAgainByItself(bool predicted)
    {
        using var npc = Speaker();
        var chat = new Conversation("a", "b");
        var model = new Model(FogLine);
        using var queue = new SpeechScheduler(new DialogueService(model));
        async Task Frames(Func<bool> done)
        {
            for (int i = 0; i < 1000 && !done(); i++) { queue.Pump(); await Task.Delay(2); }
            Assert.True(done());
        }
        if (predicted)
        {
            Assert.True(queue.Prefetch(npc, chat, Scene()));
            await Frames(() => model.Calls == 1);
        }
        var turn = queue.Request(npc, chat, Scene())!;
        await Frames(() => turn.Ready.IsCompleted);
        Assert.False(npc.TryPresentSpeech(turn, chat, Scene(), out _));
        for (int i = 0; i < 20; i++) { queue.Pump(); await Task.Delay(1); }
        Assert.Equal((1, 0, 0), (model.Calls, chat.Lines.Count, npc.UsedMotives.Count));
        Assert.NotNull(queue.Request(npc, chat, Scene())); // 게임이 다시 부탁할 수는 있다.
    }

    // 숨긴 동기는 검사에도 쓰지 않는다. 숨긴 이유와 낱말이 겹쳐 말이 살아나면 그 이유를 짐작하게 된다.
    [Fact]
    public async Task AHiddenMotiveNeitherReachesTheModelNorSavesTheLine()
    {
        const string secret = "안개를 틈타 등대에 숨어든 선장이 밉다";
        using var npc = Speaker(letDown: true);
        var scene = Scene() with { Motive = cue => cue.Kind == SpeechCueKind.Conflict ? null : Missed };
        var open = Scene() with { Motive = cue => cue.Kind == SpeechCueKind.Conflict ? secret : Missed };
        var chat = new Conversation("a", "b");
        var model = new Model(FogLine);
        var turn = npc.TryBeginSpeech(chat, scene, new DialogueService(model))!;
        await turn.Ready;
        Assert.Equal(SpeechCueKind.Goal, turn.Cue!.Kind);
        Assert.DoesNotContain(secret, model.Sent);
        Assert.False(npc.TryPresentSpeech(turn, chat, scene, out var line));
        Assert.Null(line);
        Assert.Empty(npc.UsedMotives);

        // 공개한 이유라면 겹치는 낱말만으로도 확실하지 않으므로 표시한다.
        turn = npc.TryBeginSpeech(chat, open, new DialogueService(new Model(FogLine)))!;
        await turn.Ready;
        Assert.True(npc.TryPresentSpeech(turn, chat, open, out _));
        Assert.Equal(SpeechCueKind.Conflict, Assert.Single(npc.UsedMotives).Kind);
    }
}
