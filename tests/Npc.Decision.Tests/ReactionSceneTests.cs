using Npc.Autonomy;
using Npc.Decision;
using Npc.Execution;
using Npc.Memory;
using Xunit;

namespace Tests;

public sealed class ReactionSceneTests
{
    private static readonly SpeechScene Scene = new(new("미나", "활달한 손님", "존댓말"),
        "player", "주인", "홀에 음악이 흐른다", Intent: "곡명 질문") { Focus = new("곡", SpeechForm.Question) };
    private static readonly Experience Music = new(1, 0, "player", "music", 50, Perception: PerceptionType.Witness);
    private static readonly Reaction[] Options = [new("smile", 0, true), new("frown", 0, true)];
    private static NpcAgent Listener(string id, int likes = 10, int dislikes = 0) =>
        new(id, preferences: new Dictionary<string, int> { ["smile"] = likes, ["frown"] = dislikes });

    private sealed class Model(string text) : IDialogueModel
    {
        public int Calls { get; private set; }
        public Task<string?> GenerateAsync(DialoguePrompt prompt, CancellationToken token)
        {
            Calls++;
            return Task.FromResult<string?>(text);
        }
    }

    private sealed class SlowModel : IDialogueModel
    {
        public readonly TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource<string?> Reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<string?> GenerateAsync(DialoguePrompt prompt, CancellationToken token)
        {
            Started.SetResult();
            return Reply.Task;
        }
    }

    [Fact]
    public async Task SkippedSceneCannotPublishLateSpeechOrBlockTheNextScene()
    {
        using var actor = Listener("a");
        using var server = Listener("b");
        actor.Observe(Music);
        server.Observe(Music);
        var chat = new Conversation(actor.Id, "player");
        var model = new SlowModel();
        var service = new DialogueService(model);
        using var scene = new ReactionScene(1);
        scene.Consider(actor, Options);
        var turn = scene.TryBeginSpeech(0, scene.NextSpeaker(0)!, chat, Scene, service)!;
        try
        {
            await model.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            using var concurrent = new ReactionScene(1);
            concurrent.Consider(server, Options);
            Assert.Null(concurrent.TryBeginSpeech(0, concurrent.NextSpeaker(0)!,
                new Conversation(server.Id, "player"), Scene, service));
            Assert.Null(concurrent.NextSpeaker(2));
            server.Pursue([new("serve", "tray", new("work", 0), _ => Evaluation.Allow(10, "go"),
                new ActionPolicy(2))], _ => true);
            server.AdvanceTo(2);
            Assert.True(server.TryComplete(server.CurrentToken, _ => true));
            Assert.False(turn.Ready.IsCompleted);
            scene.Dispose();
            Assert.Null(scene.NextSpeaker(1));
        }
        finally { model.Reply.TrySetResult("무슨 곡이에요?"); }
        await Task.WhenAny(turn.Ready).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(actor.TryPresentSpeech(turn, chat, Scene, out _));
        Assert.Empty(chat.Lines);
        Assert.Null(actor.LastSpokeAt);
        var next = actor.TryBeginSpeech(chat, Scene, new DialogueService(new Model("새로운 곡인가요?")))!;
        await next.Ready;
        Assert.True(actor.TryPresentSpeech(next, chat, Scene, out _));
    }

    [Fact]
    public async Task ClosingAnOldScenePreservesANewerConversation()
    {
        using var actor = Listener("a");
        actor.Observe(Music);
        using var audience = new ReactionScene(1);
        audience.Consider(actor, Options);
        var chat = new Conversation(actor.Id, "player");
        var service = new DialogueService(new Model("어떤 곡이에요?"));
        var turn = audience.TryBeginSpeech(0, audience.NextSpeaker(0)!, chat, Scene, service)!;
        await turn.Ready;
        chat.Hear("player", "아까랑 다른 음악이지?");
        var later = actor.TryBeginSpeech(chat, Scene, service)!;
        audience.Dispose();
        await later.Ready;
        Assert.False(actor.TryPresentSpeech(turn, chat, Scene, out _));
        Assert.True(actor.TryPresentSpeech(later, chat, Scene, out _));
        Assert.Equal(2, chat.Lines.Count);
    }

    [Fact]
    public void GesturesAreAvailableWithNoModelOrNoSpeakingSlots()
    {
        using var actor = Listener("a");
        actor.Observe(Music);
        using var silent = new ReactionScene(1, maxSpeakers: 0);
        Assert.Equal("smile", silent.Consider(actor, Options)!.Id);
        Assert.Null(silent.NextSpeaker(0));
        using var offline = new ReactionScene(1);
        Assert.Equal("smile", offline.Consider(actor, Options)!.Id);
        var chat = new Conversation(actor.Id, "player");
        Assert.Null(offline.TryBeginSpeech(0, offline.NextSpeaker(0)!, chat, Scene, new DialogueService()));
        Assert.Null(offline.NextSpeaker(0));
        Assert.Empty(chat.Lines);
    }

    [Fact]
    public void OnlyDirectParticipantsAndWitnessesReactOnceAndSilenceIsValid()
    {
        using var away = Listener("away");
        using var told = Listener("told");
        using var quiet = Listener("quiet", 0);
        using var happy = Listener("happy");
        using var tired = Listener("tired", 0, 25);
        using var scene = new ReactionScene(1);
        quiet.Observe(Music);
        told.Observe(Music with { Perception = PerceptionType.Hearsay });
        happy.Observe(Music);
        tired.Observe(Music with { Perception = PerceptionType.Direct });
        Assert.Null(scene.Consider(away, Options));
        Assert.Null(scene.Consider(told, Options));
        Assert.Null(scene.Consider(quiet, Options));
        Assert.Equal(1, quiet.Journal.LastId);
        Assert.Equal(0, away.Journal.LastId);
        Assert.Equal("smile", scene.Consider(happy, Options)!.Id);
        Assert.Null(scene.Consider(happy, Options));
        Assert.Equal("frown", scene.Consider(tired, Options)!.Id);
        Assert.Same(tired, scene.NextSpeaker(0)!.Agent);
    }

    [Fact]
    public async Task FrozenWorldUsesSceneTimeAndBoundedTurns()
    {
        using var scene = new ReactionScene(1, maxSpeakers: 2, spacing: 4);
        using var b = Listener("b");
        using var a = Listener("a");
        using var c = Listener("c", 30);
        using var d = Listener("d", 60);
        foreach (var actor in new[] { b, a, c, d }) actor.Observe(Music);
        scene.Consider(b, Options);
        scene.Consider(a, Options);
        scene.Consider(c, Options);
        Assert.Equal("gesture", scene.Consider(d, [new("gesture", 90)])!.Id);
        var model = new Model("어떤 곡이에요?");
        var service = new DialogueService(model);
        var top = scene.NextSpeaker(0)!;
        Assert.Same(c, top.Agent);
        var chat = new Conversation(c.Id, "player");
        var turn = scene.TryBeginSpeech(0, top, chat, Scene, service)!;
        await turn.Ready;
        Assert.Null(scene.NextSpeaker(2));
        Assert.True(c.TryPresentSpeech(turn, chat, Scene, out _));
        Assert.Null(scene.NextSpeaker(3));
        var second = scene.NextSpeaker(4)!;
        Assert.Same(a, second.Agent);
        Assert.Null(scene.TryBeginSpeech(4, top, chat, Scene, service));
        var other = new Conversation(a.Id, "player");
        var reply = scene.TryBeginSpeech(4, second, other, Scene, service)!;
        await reply.Ready;
        Assert.True(a.TryPresentSpeech(reply, other, Scene, out _));
        Assert.Null(scene.NextSpeaker(99));
        Assert.Equal(2, model.Calls);
        Assert.Equal(0, a.Tick);
        Assert.Equal(0, c.Tick);
    }

    [Theory]
    [InlineData("skip")]
    [InlineData("expired")]
    [InlineData("completed")]
    [InlineData("changed")]
    [InlineData("working")]
    public async Task WorkContinuesAndStaleReactionsNeverEnterHistory(string result)
    {
        using var npc = Listener("a");
        using var scene = new ReactionScene(1);
        npc.Observe(Music with { Lifetime = 3 });
        npc.Pursue([new("serve", "tray", new("work", 0), _ => Evaluation.Allow(10, "go"), new ActionPolicy(1))], _ => true);
        var work = npc.CurrentToken;
        var chat = new Conversation("a", "player");
        var service = new DialogueService(new Model("무슨 곡이에요?"));
        Assert.Null(npc.TryBeginSpeech(chat, Scene, service));
        scene.Consider(npc, Options);
        var during = Scene with { WhileWorking = true };
        var turn = scene.TryBeginSpeech(0, scene.NextSpeaker(0)!, chat, during, service)!;
        await turn.Ready;
        npc.AdvanceTo(result == "expired" ? 3 : 1);
        if (result == "skip") scene.Dispose();
        if (result == "completed") Assert.True(npc.TryComplete(work, _ => true));
        if (result == "changed") during = during with { Situation = "홀에 손님이 없다" };
        Assert.Equal(result == "working", npc.TryPresentSpeech(turn, chat, during, out _));
        if (result != "completed") Assert.True(npc.TryComplete(work, _ => true));
        Assert.False(npc.TryComplete(work, _ => true));
        Assert.Equal(result == "working" ? 1 : 0, chat.Lines.Count);
        Assert.Equal(result == "working", npc.LastSpokeAt.HasValue);
    }

    [Theory]
    [InlineData("참 좋네요!", false, true, false)]
    [InlineData("참 좋은 곡이에요.", false, true, false)]
    [InlineData("뭘 연주하시나요?", false, true, false)]
    [InlineData("무슨 곡이에요?", false, true, true)]
    [InlineData("민호가 졸려서 소리를 줄여주세요.", true, false, false)]
    [InlineData("저는 너무 피곤해서 잠이 필요해요.", true, false, false)]
    [InlineData("저는 소리가 크게 들려요.", true, false, false)]
    [InlineData("저는 주인입니다만 연주 소리를 줄여 주세요.", true, false, false)]
    [InlineData("제가 소리를 낮춰 달라고 부탁했어요.", true, false, false)]
    [InlineData("제가 쉬고 싶어서 소리를 조금 낮춰 주실 수 있을까요?", true, false, true)]
    [InlineData("제가 졸려서 소리를 좀 줄여 주세요.", true, false, true)]
    public async Task RejectsMissingTopicQuestionOrPerspective(string text, bool first, bool question, bool expected)
    {
        using var actor = new NpcAgent("a");
        var chat = new Conversation(actor.Id, "player");
        var scene = Scene with { Focus = new(first ? "소리" : "곡", question ? SpeechForm.Question : SpeechForm.Request, first) };
        var turn = actor.TryBeginSpeech(chat, scene, new DialogueService(new Model(text)))!;
        await turn.Ready;
        Assert.Equal(expected ? DialogueSource.Model : DialogueSource.Invalid, turn.Source);
        Assert.Equal(expected, actor.TryPresentSpeech(turn, chat, scene, out _));
        Assert.Equal(expected ? 1 : 0, chat.Lines.Count);
        Assert.Equal(expected, actor.LastSpokeAt.HasValue);
    }
}
