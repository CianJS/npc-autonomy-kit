using Npc.Autonomy;
using Npc.Decision;
using Npc.Execution;
using Xunit;

namespace Tests;

// 반말 화자의 욕구를 모델에 어떻게 넘기는지 본다. 모의 모델이므로 실제 모델이 동기를 말하는지는 증명하지 않는다.
public sealed class CasualMotiveTests
{
    private const string Wish = "빵 반죽을 망쳐서 처음부터 다시 만들고 싶다", Reply = "반죽을 망쳐서 다시 만들고 싶어.";
    private const string Setting = "빵집 오븐이 데워지고 있다", SettingLine = "빵집 오븐이 데워지고 있어.";

    private sealed class Model(string? line) : IDialogueModel
    {
        private int _calls;
        public int Calls => Volatile.Read(ref _calls);
        public DialoguePrompt? Prompt;
        public Task<string?> GenerateAsync(DialoguePrompt prompt, CancellationToken token)
        {
            Prompt = prompt;
            Interlocked.Increment(ref _calls);
            return Task.FromResult(line);
        }
    }

    private static Opportunity Job(string id, long duration = 0) =>
        new(id, null, new Goal("work", 0), _ => Evaluation.Allow(10, "free"), new ActionPolicy(duration, 0));

    private static NpcAgent Speaker(bool working = false, int wish = 60, bool letDown = false)
    {
        var npc = new NpcAgent("a", [new("wish", Level: wish)]);
        if (letDown)
        {
            using var other = new NpcAgent("b");
            Assert.True(other.TryStart(other.Decide([Job("errand")], request: "errand", requester: "a"), _ => true));
            Assert.True(other.TryCancel(other.CurrentToken));
            Assert.Equal(DeedEffect.Broken, npc.ObserveDeed(1, other.LastDeed!, 30));
        }
        var plan = npc.Decide([Job("chore", 5)]);
        if (working) Assert.True(npc.TryStart(plan, _ => true));
        Assert.Equal(working, npc.Execution.Current?.Phase == ActionPhase.Running);
        return npc;
    }

    private static SpeechScene Scene(string voice = "반말", string? motive = Wish) =>
        new(new("보리", "덜렁대는 제빵사", voice), "b", "단비", Setting) { WhileWorking = true, Motive = _ => motive };

    private static async Task<(SpeechCue? Cue, bool Shown, IReadOnlyList<SpeechMessage> Sent)> Talk(NpcAgent npc, SpeechScene scene,
        string? line = Reply, string? heard = null)
    {
        var chat = new Conversation("a", scene.Listener);
        if (heard != null) chat.Hear(scene.Listener, heard);
        var model = new Model(line);
        var turn = npc.TryBeginSpeech(chat, scene, new DialogueService(model))!;
        await turn.Ready;
        bool shown = npc.TryPresentSpeech(turn, chat, scene, out var result);
        // 표시한 말은 모델이 만든 그대로이고, 한 번 부탁한 말은 한 번만 만든다.
        Assert.Equal(shown ? line : null, result?.Text);
        Assert.Equal(shown ? 1 : 0, chat.Lines.Count(l => l.Speaker == "a"));
        Assert.Equal(1, model.Calls);
        return (turn.Cue, shown, model.Prompt!.Messages!);
    }

    private static int Times(string text, string part) => text.Split(part).Length - 1;

    [Theory]
    [InlineData("모루", "느긋한 어부", "털털한 반말", "해나", "선착장에 갈매기가 모여 있다", "그물을 밤새 손질해서 낮잠을 자고 싶다", false)]
    [InlineData("모루", "느긋한 어부", "털털한 반말", "해나", "선착장에 갈매기가 모여 있다", "그물을 밤새 손질해서 낮잠을 자고 싶다", true)]
    [InlineData("세아", "호기심 많은 학생", "친구에게 쓰는 반말", "이든", "도서관 창가에 햇볕이 든다", "이든이 추천한 책을 다 읽어서 다음 권을 빌리고 싶다", false)]
    [InlineData("다온", "무뚝뚝한 기관사", "짧은 반말", "나루", "역에 막차가 들어왔다", "딸이 보낸 편지를 잃어버려서 되찾고 싶다", true)]
    [InlineData("라미", "소심한 화가", "조용한 반말", "가온", "전시실 조명이 꺼져 있다", "그림을 아무에게도 보여 주지 않아서 의견이 궁금하다", false)]
    [InlineData("한솔", "장난스러운 농부", "말투가 편함", "별이", "밭에 비가 내리고 있다", "내가 씨앗을 엎어서 이웃에게 사과하고 싶다", true)]
    public async Task ACasualSpeakersOwnWishIsTheLastThingTheModelReads(string name, string personality, string voice,
        string listener, string situation, string motive, bool working)
    {
        using var npc = Speaker(working);
        var scene = new SpeechScene(new(name, personality, voice), "b", listener, situation) { WhileWorking = working, Motive = _ => motive };

        var (cue, shown, sent) = await Talk(npc, scene, line: "그랬어.");

        Assert.Equal((SpeechCueKind.Goal, true), (cue!.Kind, shown));
        Assert.Equal(["system", "user"], sent.Select(m => m.Role));
        Assert.Equal($"한국어 일상 대화. 너는 {name}.\n[나] {name} ({personality}). 반드시 {voice}.\n[대화 상대] {listener} (보통)\n[내 기분] 평온\n" +
            $"[내 상황] {situation}\n[내 속마음] {motive}\n사실과 명칭을 바꾸지 말고 짧게 대답해.", sent[0].Content);
        Assert.Equal($"너는 {name} 본인이야. {listener}에게 직접 말해. 말투는 {voice}.\n" +
            $"아래 속마음은 {listener}의 것이 아니라 {name} 자신의 것이고, 빠진 주어는 ‘나’야. 주변 장면 말고 이 속마음을 내가 하는 말로 바꿔. " +
            "누가 무엇을 했는지, 원인, 상태, 바람을 그대로 담아 자연스러운 대사 한 문장만 말해. 없는 일은 지어내지 마. 인사, 설명, 군말 생략.\n" +
            $"‘나’({name})의 속마음: {motive}", sent[1].Content);
        Assert.All(sent, m => Assert.Equal(1, Times(m.Content, motive)));
        Assert.DoesNotContain(situation, sent[1].Content);
    }

    // 잘 되던 요청은 그대로 둔다. 존댓말의 욕구, 반말의 다툼과 일은 예전 문장을 쓴다.
    [Theory]
    [InlineData("존댓말", SpeechCueKind.Goal)]
    [InlineData("반말", SpeechCueKind.Conflict)]
    [InlineData("반말", SpeechCueKind.Work)]
    public async Task OtherOpeningsKeepTheirWording(string voice, SpeechCueKind kind)
    {
        using var npc = Speaker(working: kind == SpeechCueKind.Work, wish: kind == SpeechCueKind.Work ? 0 : 60, letDown: kind == SpeechCueKind.Conflict);
        var (cue, _, sent) = await Talk(npc, Scene(voice));
        Assert.Equal(kind, cue!.Kind);
        Assert.Equal($"단비에게 직접 하는 말로 속마음 바꾸기. 말하는 사람은 보리 본인, 말투는 {voice}.\n속마음: {Wish}\n" +
            (kind != SpeechCueKind.Goal ? "" : "이 상태와 바람은 단비의 것이 아니라 보리 자신의 것. 주어가 없으면 모두 보리 자신이므로 1인칭으로 말하기. " +
                "적힌 원인, 상태, 바람을 그대로 담고, 없는 행위자를 지어내거나 원인을 주변 상황으로 바꾸지 않기.\n") +
            "누가 무엇을 했고 하지 않았는지, 어떤 감정인지 뜻을 그대로 담아 자연스러운 대사 한 문장만. 인사, 설명, 군말 생략.", sent[1].Content);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RepliesAndChosenPurposesKeepTheirWording(bool working)
    {
        async Task<string> Asked(SpeechScene scene, string? heard = null)
        {
            using var npc = Speaker(working);
            return (await Talk(npc, scene, heard: heard)).Sent[^1].Content;
        }
        const string turn = "(보리의 차례. 단비에게 먼저 말 걸기. ";
        Assert.Equal("뭐 하고 있어?", await Asked(Scene(), "뭐 하고 있어?"));
        Assert.Equal(turn + "가게 문을 닫는다)", await Asked(Scene() with { Intent = "가게 문을 닫는다" }));
        foreach (var outcome in new[] { CommandResult.Accepted, CommandResult.Refused, CommandResult.Unavailable })
            Assert.Equal(turn + "속마음에서 우러난 말)", await Asked(Scene() with { RequestOutcome = outcome }));
        Assert.Equal("내 입장에서 ‘반죽’을 넣어 대사 한 문장만. 인사와 소개 생략.", await Asked(Scene() with { Focus = new SpeechFocus("반죽") }));
        Assert.Equal(turn + ")", await Asked(Scene() with { Motive = null }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AHiddenWishLeavesNoTraceInTheRequest(bool working)
    {
        using var npc = Speaker(working);
        var hidden = Scene() with { Motive = cue => cue.Kind == SpeechCueKind.Goal ? null : "반죽을 치대고 있다" };
        var (cue, _, sent) = await Talk(npc, hidden);
        Assert.Equal(working ? SpeechCueKind.Work : null, cue?.Kind);
        Assert.All(sent, m => Assert.DoesNotContain(Wish, m.Content));
        Assert.DoesNotContain("빠진 주어", sent[1].Content);
        Assert.DoesNotContain(npc.UsedMotives, u => u.Kind == SpeechCueKind.Goal);

        // 만드는 동안 숨기면 이미 온 말도 쓰지 않는다.
        var chat = new Conversation("a", "b");
        using var other = Speaker(working);
        var turn = other.TryBeginSpeech(chat, Scene(), new DialogueService(new Model(Reply)))!;
        await turn.Ready;
        Assert.False(other.TryPresentSpeech(turn, chat, Scene(motive: null), out var line));
        Assert.Null(line);
        Assert.Empty(other.UsedMotives);
    }

    // 모델이 동기를 말하지 못하면 조용히 끝난다. 대신할 말을 만들거나 다시 부탁하지 않는다.
    [Theory]
    [InlineData(SettingLine, false)]
    [InlineData(SettingLine, true)]
    [InlineData(null, false)]
    [InlineData(null, true)]
    public async Task AFailedLineIsNeitherReplacedNorRetried(string? line, bool working)
    {
        using var npc = Speaker(working);
        var (cue, shown, _) = await Talk(npc, Scene(), line);
        Assert.Equal((SpeechCueKind.Goal, false), (cue!.Kind, shown));
        Assert.Empty(npc.UsedMotives);
        Assert.True((await Talk(npc, Scene())).Shown);
        Assert.Equal(SpeechCueKind.Goal, Assert.Single(npc.UsedMotives).Kind);
    }
}
