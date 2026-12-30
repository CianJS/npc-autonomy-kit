using Npc.Autonomy;
using Npc.Decision;
using Npc.Memory;
using Xunit;

namespace Tests;

public sealed class SpeechSchedulerTests
{
    private static readonly SpeechScene Scene = new(new("누리", "수줍음", "존댓말"), "player", "민호", "정원에서 꽃을 본다");

    // 취소를 무시하고 시험이 답을 줄 때까지 슬롯을 차지한다.
    private sealed class Model : IDialogueModel
    {
        private readonly object _sync = new();
        private readonly List<(DialoguePrompt Prompt, TaskCompletionSource<string?> Gate, CancellationToken Token)> _calls = new();
        private int _active;
        public bool Overlapped { get; private set; }
        public int Started { get { lock (_sync) return _calls.Count; } }

        public async Task<string?> GenerateAsync(DialoguePrompt prompt, CancellationToken token)
        {
            var gate = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_sync)
            {
                if (++_active > 1) Overlapped = true;
                _calls.Add((prompt, gate, token));
            }
            try { return await gate.Task; }
            finally { lock (_sync) _active--; }
        }

        private (DialoguePrompt Prompt, TaskCompletionSource<string?> Gate, CancellationToken Token) Call(int index)
        {
            lock (_sync) return _calls[index];
        }

        public IReadOnlyList<SpeechMessage> Messages(int index) => Call(index).Prompt.Messages!;
        public bool Cancelled(int index) => Call(index).Token.IsCancellationRequested;
        public void Answer(int index, string? line) => Call(index).Gate.SetResult(line);
        public void Fail(int index) => Call(index).Gate.SetException(new IOException("offline"));
    }

    private static async Task Until(Func<bool> done)
    {
        for (int i = 0; i < 1000 && !done(); i++) await Task.Delay(5);
        Assert.True(done());
    }

    private static Task Frames(SpeechScheduler scheduler, Func<bool> done) => Until(() =>
    {
        scheduler.Pump();
        return done();
    });

    private static string? Fact(Experience e) => e.Kind switch { "gift" => "들꽃 선물", "book" => "빌린 책", _ => null };

    [Fact]
    public async Task PredictionLeavesNoTraceMatchesADirectPromptAndIsUsedOnce()
    {
        using var npc = new NpcAgent("npc");
        npc.Observe(new(1, 0, "player", "gift", 30), 5, new("기쁨", 80, 1));
        var chat = new Conversation("npc", "player");
        var model = new Model();
        using var scheduler = new SpeechScheduler(new DialogueService(model));
        var (execution, journal, trust, emotions) = (npc.Execution, npc.Journal, npc.Trust, npc.Emotions);

        Assert.True(scheduler.Prefetch(npc, chat, Scene, describe: Fact));
        await Frames(scheduler, () => model.Started == 1);
        Assert.True(scheduler.Prefetch(npc, chat, Scene, describe: Fact));
        Assert.Same(execution, npc.Execution);
        Assert.Same(journal, npc.Journal);
        Assert.Same(trust, npc.Trust);
        Assert.Same(emotions, npc.Emotions);
        Assert.Null(npc.LastSpokeAt);
        Assert.Empty(chat.Lines);

        // 예측 중에도 NPC는 다른 발화를 시작할 수 있고, 두 경로의 모델 입력은 같다.
        var reference = new Model();
        var direct = npc.TryBeginSpeech(chat, Scene, new DialogueService(reference), Fact);
        Assert.NotNull(direct);
        await Until(() => reference.Started == 1);
        Assert.Equal(reference.Messages(0), model.Messages(0));
        reference.Answer(0, null);
        npc.Invalidate();

        model.Answer(0, "들꽃이 참 고마웠어요.");
        var turn = scheduler.Request(npc, chat, Scene, describe: Fact)!;
        await Frames(scheduler, () => turn.Ready.IsCompleted);
        Assert.Empty(chat.Lines);
        Assert.True(npc.TryPresentSpeech(turn, chat, Scene, out var line));
        Assert.Equal(new DialogueResult("들꽃이 참 고마웠어요.", DialogueSource.Model), line);
        Assert.False(npc.TryPresentSpeech(turn, chat, Scene, out _));
        Assert.Equal(1, model.Started);

        chat.Hear("player", "또 보고 싶어?");
        Assert.NotNull(scheduler.Request(npc, chat, Scene, describe: Fact));
        await Frames(scheduler, () => model.Started == 2);
        Assert.False(model.Overlapped);
    }

    [Theory]
    [InlineData("scene")]
    [InlineData("personality")]
    [InlineData("history")]
    [InlineData("trust")]
    [InlineData("mood")]
    [InlineData("memory")]
    [InlineData("outcome")]
    [InlineData("conversation")]
    [InlineData("restored")]
    public async Task ChangedContextWaitsForTheOldGenerationAndUsesAFreshPrompt(string change)
    {
        var npc = new NpcAgent("npc");
        npc.Observe(new(1, 0, "player", "gift", 30));
        var chat = new Conversation("npc", "player");
        var scene = Scene;
        var model = new Model();
        using var scheduler = new SpeechScheduler(new DialogueService(model));
        Assert.True(scheduler.Prefetch(npc, chat, scene, describe: Fact));
        await Frames(scheduler, () => model.Started == 1);

        switch (change)
        {
            case "scene": scene = scene with { Situation = "비를 피해 처마 밑에 있다" }; break;
            case "personality": scene = scene with { Speaker = scene.Speaker with { Personality = "대담함" } }; break;
            case "history": chat.Hear("player", "이 꽃 이름이 뭐야?"); break;
            case "trust": npc.Observe(new(2, 0, "player", "help", 20), 30); break;
            case "mood": npc.Observe(new(2, 0, "player", "lost", 20), 0, new("슬픔", 90, 1)); break;
            case "memory": npc.Observe(new(2, 0, "player", "book", 90)); break;
            case "outcome": scene = scene with { RequestOutcome = CommandResult.Accepted }; break;
            case "conversation": chat = Conversation.Restore("npc", "player", chat.Capture()); break;
            case "restored":
                var saved = npc.Capture("garden");
                npc.Dispose();
                npc = NpcAgent.Restore("garden", "npc", saved);
                break;
        }
        using var current = npc;
        var turn = scheduler.Request(npc, chat, scene, describe: Fact)!;
        await Frames(scheduler, () => model.Cancelled(0));
        Assert.Equal(1, model.Started);
        Assert.False(turn.Ready.IsCompleted);

        model.Answer(0, "예전 상황의 말이에요.");
        await Frames(scheduler, () => model.Started == 2);
        Assert.Equal(change is "conversation" or "restored", model.Messages(0).SequenceEqual(model.Messages(1)));
        model.Answer(1, "지금 상황의 말이에요.");
        await Frames(scheduler, () => turn.Ready.IsCompleted);
        Assert.True(npc.TryPresentSpeech(turn, chat, scene, out var line));
        Assert.Equal("지금 상황의 말이에요.", line!.Text);
        Assert.DoesNotContain(chat.Lines, l => l.Text == "예전 상황의 말이에요.");
        Assert.False(model.Overlapped);
    }

    [Theory]
    [InlineData(90, 1)]
    [InlineData(66, 2)]
    public async Task NaturalDecayReusesThePredictionOnlyWhileTheMoodWordingIsTheSame(int intensity, int generations)
    {
        using var npc = new NpcAgent("npc");
        npc.Observe(new(1, 0, "player", "gift", 10), 0, new("기쁨", intensity, 1));
        var chat = new Conversation("npc", "player");
        var model = new Model();
        using var scheduler = new SpeechScheduler(new DialogueService(model));
        Assert.True(scheduler.Prefetch(npc, chat, Scene));
        await Frames(scheduler, () => model.Started == 1);
        npc.AdvanceTo(2);
        var turn = scheduler.Request(npc, chat, Scene)!;
        model.Answer(0, "첫 번째 말이에요.");
        await Frames(scheduler, () => turn.Ready.IsCompleted || model.Started == 2);
        if (generations == 2) model.Answer(1, "두 번째 말이에요.");
        await Frames(scheduler, () => turn.Ready.IsCompleted);
        Assert.Equal(generations, model.Started);
        Assert.True(npc.TryPresentSpeech(turn, chat, Scene, out var line));
        Assert.Equal(generations == 1 ? "첫 번째 말이에요." : "두 번째 말이에요.", line!.Text);
    }

    [Fact]
    public async Task PlayerThenNearbyThenBackgroundThenPredictionsRunInArrivalOrder()
    {
        string[] names = ["하나", "두리", "세찬", "네오", "다온", "예나"];
        var npcs = names.Select(n => new NpcAgent(n)).ToArray();
        var chats = names.Select(n => new Conversation(n, "player")).ToArray();
        SpeechScene SceneOf(int i) => Scene with { Speaker = Scene.Speaker with { Name = names[i] } };
        var model = new Model();
        using var scheduler = new SpeechScheduler(new DialogueService(model));

        var first = scheduler.Request(npcs[0], chats[0], SceneOf(0), SpeechPriority.Background)!;
        await Frames(scheduler, () => model.Started == 1);
        Assert.True(scheduler.Prefetch(npcs[1], chats[1], SceneOf(1), SpeechPriority.Player));
        Assert.NotNull(scheduler.Request(npcs[2], chats[2], SceneOf(2), SpeechPriority.Background));
        Assert.NotNull(scheduler.Request(npcs[3], chats[3], SceneOf(3), SpeechPriority.Nearby));
        Assert.NotNull(scheduler.Request(npcs[4], chats[4], SceneOf(4), SpeechPriority.Player));
        Assert.NotNull(scheduler.Request(npcs[5], chats[5], SceneOf(5), SpeechPriority.Nearby));

        for (int i = 0; i < names.Length; i++)
        {
            await Frames(scheduler, () => model.Started == i + 1);
            model.Answer(i, "반가워요.");
        }
        var order = Enumerable.Range(0, names.Length).Select(i =>
            names.Single(n => model.Messages(i)[0].Content.Contains($"당신은 {n} 입니다")));
        Assert.Equal(new[] { "하나", "다온", "네오", "예나", "세찬", "두리" }, order);
        // 이미 시작한 실제 요청은 플레이어 요청이 와도 취소하지 않는다.
        Assert.True(npcs[0].TryPresentSpeech(first, chats[0], SceneOf(0), out _));
        Assert.False(model.Overlapped);
        foreach (var npc in npcs) npc.Dispose();
    }

    [Fact]
    public async Task ConstrainedCpuStartsNearbyRealTurnsButDefersPredictionsAndBackground()
    {
        using var predicted = new NpcAgent("a");
        using var nearby = new NpcAgent("b");
        using var distant = new NpcAgent("c");
        var model = new Model();
        using var scheduler = new SpeechScheduler(new DialogueService(model));
        Assert.True(scheduler.Prefetch(predicted, new("a", "player"), Scene, SpeechPriority.Player));
        var far = scheduler.Request(distant, new("c", "player"), Scene, SpeechPriority.Background)!;
        var chat = new Conversation("b", "player");
        chat.Hear("player", "옆에 있어요?");
        var close = scheduler.Request(nearby, chat, Scene, SpeechPriority.Nearby)!;
        bool StartedOrReady()
        {
            scheduler.Pump(SpeechPriority.Nearby, allowPredictions: false);
            return model.Started == 1;
        }
        await Until(StartedOrReady);
        Assert.Equal("옆에 있어요?", model.Messages(0)[^1].Content);
        model.Answer(0, "네, 여기 있어요.");
        await Until(() => StartedOrReady() && close.Ready.IsCompleted);
        Assert.True(nearby.TryPresentSpeech(close, chat, Scene, out _));
        Assert.False(far.Ready.IsCompleted);
        await Frames(scheduler, () => model.Started == 2);
        Assert.Throws<ArgumentOutOfRangeException>(() => scheduler.Pump((SpeechPriority)10, false));
    }

    [Fact]
    public async Task ScenesShareOneOffThreadSpeechInitialization()
    {
        var load = NpcAgent.WarmUpSpeechAsync();
        Assert.Same(load, NpcAgent.WarmUpSpeechAsync());
        await load;
    }

    [Fact]
    public async Task BusyFramesStartOnlyPlayerRequests()
    {
        using var predicted = new NpcAgent("a");
        using var nearby = new NpcAgent("b");
        using var asked = new NpcAgent("c");
        var model = new Model();
        using var scheduler = new SpeechScheduler(new DialogueService(model));
        Assert.True(scheduler.Prefetch(predicted, new("a", "player"), Scene, SpeechPriority.Player));
        Assert.NotNull(scheduler.Request(nearby, new("b", "player"), Scene, SpeechPriority.Nearby));
        for (int i = 0; i < 5; i++) scheduler.Pump(spareTime: false);
        var chat = new Conversation("c", "player");
        chat.Hear("player", "지금 바빠?");
        var turn = scheduler.Request(asked, chat, Scene)!;
        await Until(() =>
        {
            scheduler.Pump(spareTime: false);
            return model.Started == 1;
        });
        Assert.Equal("지금 바빠?", model.Messages(0)[^1].Content);
        model.Answer(0, "아니요, 괜찮아요.");
        await Until(() =>
        {
            scheduler.Pump(spareTime: false);
            return turn.Ready.IsCompleted;
        });
        Assert.True(asked.TryPresentSpeech(turn, chat, Scene, out _));
        Assert.Equal(1, model.Started);
        await Frames(scheduler, () => model.Started == 2);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedPredictionIsRetriedOnceButAFailedRequestIsReported(bool offline)
    {
        using var npc = new NpcAgent("npc");
        var chat = new Conversation("npc", "player");
        var model = new Model();
        using var scheduler = new SpeechScheduler(new DialogueService(model));
        Assert.True(scheduler.Prefetch(npc, chat, Scene));
        await Frames(scheduler, () => model.Started == 1);
        var turn = scheduler.Request(npc, chat, Scene)!;
        for (int i = 0; i < 2; i++)
        {
            await Frames(scheduler, () => model.Started == i + 1);
            if (offline) model.Fail(i);
            else model.Answer(i, "<b>보상</b>");
        }
        await Frames(scheduler, () => turn.Ready.IsCompleted);
        Assert.Equal(offline ? DialogueSource.Unavailable : DialogueSource.Invalid, turn.Source);
        Assert.False(npc.TryPresentSpeech(turn, chat, Scene, out _));
        Assert.Empty(chat.Lines);
        Assert.Null(npc.LastSpokeAt);
        for (int i = 0; i < 5; i++) scheduler.Pump();
        Assert.Equal(2, model.Started);
        Assert.NotNull(scheduler.Request(npc, chat, Scene));
    }

    [Fact]
    public async Task ExpiredPredictionIsNotReused()
    {
        using var npc = new NpcAgent("npc");
        var chat = new Conversation("npc", "player");
        var model = new Model();
        using var scheduler = new SpeechScheduler(new DialogueService(model), lifetimeMilliseconds: 1000);
        Assert.True(scheduler.Prefetch(npc, chat, Scene));
        await Frames(scheduler, () => model.Started == 1);
        model.Answer(0, "오래된 말이에요.");
        await Task.Delay(1200);
        Assert.NotNull(scheduler.Request(npc, chat, Scene));
        await Frames(scheduler, () => model.Started == 2);
    }

    [Fact]
    public async Task WaitingIsBoundedAndReleasesTheNpc()
    {
        using var busy = new NpcAgent("busy");
        using var npc = new NpcAgent("npc");
        var chat = new Conversation("npc", "player");
        var model = new Model();
        var service = new DialogueService(model);
        Assert.NotNull(busy.TryBeginSpeech(new("busy", "player"), Scene, service));
        using var scheduler = new SpeechScheduler(service, lifetimeMilliseconds: 50);
        var turn = scheduler.Request(npc, chat, Scene)!;
        await Task.Delay(100);
        scheduler.Pump();
        Assert.True(turn.Ready.IsCompletedSuccessfully);
        Assert.Equal(DialogueSource.Timeout, turn.Source);
        Assert.False(npc.TryPresentSpeech(turn, chat, Scene, out _));
        Assert.NotNull(npc.TryBeginSpeech(chat, Scene, new DialogueService()));
    }

    private static readonly SpeechScene Working = Scene with { WhileWorking = true };

    private static void Work(NpcAgent npc) => Assert.True(npc.TryStart(npc.Decide([new("water", "bed", new("garden", 1),
        _ => Evaluation.Allow(1, "ok"), new Npc.Execution.ActionPolicy(9, 0))]), _ => true));

    private static void Change(NpcAgent npc, string how)
    {
        if (how == "cancel") Assert.True(npc.TryCancel(npc.CurrentToken));
        else Assert.True(npc.TryPause(npc.CurrentToken) && npc.TryResume(npc.SuspendedToken, _ => true));
    }

    [Theory]
    [InlineData("cancel", false)]
    [InlineData("cancel", true)]
    [InlineData("resume", false)]
    [InlineData("resume", true)]
    public async Task WorkThatChangedWhileWaitingDropsTheTurnBeforeGeneration(string how, bool generating)
    {
        using var npc = new NpcAgent("npc");
        using var other = new NpcAgent("other");
        var chat = new Conversation("npc", "player");
        var model = new Model();
        using var scheduler = new SpeechScheduler(new DialogueService(model), capacity: 1);
        Work(npc);
        var turn = scheduler.Request(npc, chat, Working)!;
        if (generating) await Frames(scheduler, () => model.Started == 1);
        Change(npc, how);
        scheduler.Pump();
        Assert.True(turn.Ready.IsCanceled);
        if (generating) await Until(() => model.Cancelled(0));
        // 자리와 NPC를 모두 돌려준다.
        Assert.NotNull(scheduler.Request(other, new("other", "player"), Scene));
        Assert.NotNull(npc.TryBeginSpeech(chat, Working, new DialogueService()));
        Assert.False(npc.TryPresentSpeech(turn, chat, Working, out _));
        await Task.Delay(30);
        Assert.Equal(generating ? 1 : 0, model.Started);
        Assert.Empty(chat.Lines);
        Assert.Null(npc.LastSpokeAt);
    }

    [Theory]
    [InlineData("cancel")]
    [InlineData("resume")]
    public async Task AStaleTurnDoesNotBlockTheNextPrefetchOrRequest(string how)
    {
        using var npc = new NpcAgent("npc");
        var chat = new Conversation("npc", "player");
        var model = new Model();
        using var scheduler = new SpeechScheduler(new DialogueService(model), capacity: 1);
        Work(npc);
        var stale = scheduler.Request(npc, chat, Working)!;
        Change(npc, how);
        Assert.True(scheduler.Prefetch(npc, chat, Working));
        Assert.True(stale.Ready.IsCanceled);
        await Frames(scheduler, () => model.Started == 1);
        stale = scheduler.Request(npc, chat, Working)!;
        if (how == "cancel") Work(npc);
        else Change(npc, how);
        var next = scheduler.Request(npc, chat, Working)!;
        Assert.True(stale.Ready.IsCanceled);
        await Until(() => model.Cancelled(0));
        model.Answer(0, "예전 일을 하며 만든 말이에요.");
        await Frames(scheduler, () => model.Started == 2);
        model.Answer(1, "지금 일을 하며 만든 말이에요.");
        await Frames(scheduler, () => next.Ready.IsCompleted);
        Assert.True(npc.TryPresentSpeech(next, chat, Working, out var line));
        Assert.Equal("지금 일을 하며 만든 말이에요.", line!.Text);
    }

    // Pump가 턴을 살펴본 뒤 공개 함수가 행동을 바꿔도 새 행동에 붙이지 않는다.
    [Theory]
    [InlineData("cancel")]
    [InlineData("resume")]
    public async Task WorkChangedWhileGenerationIsStartingDropsTheTurn(string how)
    {
        using var npc = new NpcAgent("npc");
        npc.Observe(new(1, 0, "player", "gift", 30));
        var chat = new Conversation("npc", "player");
        var model = new Model();
        using var scheduler = new SpeechScheduler(new DialogueService(model));
        Work(npc);
        bool late = false;
        var turn = scheduler.Request(npc, chat, Working, describe: e =>
        {
            if (late) { late = false; Change(npc, how); }
            return Fact(e);
        })!;
        late = true;
        scheduler.Pump();
        Assert.False(late);
        Assert.True(turn.Ready.IsCanceled);
        Assert.False(npc.TryPresentSpeech(turn, chat, Working, out _));
        await Task.Delay(30);
        Assert.Equal(0, model.Started);
        Assert.Empty(chat.Lines);
    }

    [Fact]
    public async Task UnchangedWorkKeepsTheTurnAndRefreshesItsContext()
    {
        using var npc = new NpcAgent("npc");
        var chat = new Conversation("npc", "player");
        var model = new Model();
        using var scheduler = new SpeechScheduler(new DialogueService(model));
        Work(npc);
        var turn = scheduler.Request(npc, chat, Working, describe: Fact)!;
        npc.Observe(new(1, 1, "player", "gift", 30));
        await Frames(scheduler, () => model.Started == 1);
        Assert.Contains("들꽃 선물", model.Messages(0)[0].Content);
        model.Answer(0, "들꽃이 참 고마웠어요.");
        await Frames(scheduler, () => turn.Ready.IsCompleted);
        Assert.True(npc.TryPresentSpeech(turn, chat, Working, out _));
    }

    [Theory]
    [InlineData("late frame")]
    [InlineData("slow approval")]
    [InlineData("in time")]
    public async Task AReadyReplyCannotBeShownAfterItsLifetimeEvenWithoutAPump(string when)
    {
        using var npc = new NpcAgent("npc", [new Need("food", Level: 90)]);
        npc.Decide([]);
        var chat = new Conversation("npc", "player");
        var scene = Scene with { Motive = _ => "배가 고프다" };
        var model = new Model();
        using var scheduler = new SpeechScheduler(new DialogueService(model), lifetimeMilliseconds: when == "in time" ? 30000 : 1000);
        var turn = scheduler.Request(npc, chat, scene)!;
        await Frames(scheduler, () => model.Started == 1);
        model.Answer(0, "점심을 못 먹어서 배고파요.");
        await Frames(scheduler, () => turn.Ready.IsCompleted);
        Assert.Equal((DialogueSource.Model, SpeechCueKind.Goal), (turn.Source, turn.Cue!.Kind));

        if (when == "late frame") await Task.Delay(1200);
        bool asked = false;
        bool shown = npc.TryPresentSpeech(turn, chat, scene, out var line, _ =>
        {
            asked = true;
            if (when == "slow approval") Thread.Sleep(1200);
            return true;
        });
        Assert.Equal((when == "in time", when != "late frame"), (shown, asked));
        Assert.Equal(shown, line != null);
        Assert.Equal((shown ? 1 : 0, shown ? 0L : null, shown ? 1 : 0), (chat.Lines.Count, npc.LastSpokeAt, npc.UsedMotives.Count));
        // 기한이 지난 답은 NPC를 붙잡지 않고, 직접 요청한 대사에는 이 기한이 없다.
        if (shown) return;
        var direct = npc.TryBeginSpeech(chat, scene, new DialogueService(new Instant()))!;
        await direct.Ready;
        if (when == "late frame") await Task.Delay(1200);
        Assert.True(npc.TryPresentSpeech(direct, chat, scene, out _));
    }

    private sealed class Instant : IDialogueModel
    {
        public Task<string?> GenerateAsync(DialoguePrompt prompt, CancellationToken token) => Task.FromResult<string?>("점심 먹으러 갈까요?");
    }

    [Fact]
    public async Task TheDisplayLifetimeStartsWhenTheReplyIsReady()
    {
        using var npc = new NpcAgent("npc");
        var chat = new Conversation("npc", "player");
        var model = new Model();
        using var scheduler = new SpeechScheduler(new DialogueService(model), lifetimeMilliseconds: 1500);
        var turn = scheduler.Request(npc, chat, Scene)!;
        await Frames(scheduler, () => model.Started == 1);
        await Task.Delay(900);
        model.Answer(0, "이제 생각났어요.");
        await Frames(scheduler, () => turn.Ready.IsCompleted);
        await Task.Delay(900);
        Assert.True(npc.TryPresentSpeech(turn, chat, Scene, out _));
    }

    [Fact]
    public async Task ATimedOutGenerationDoesNotTurnTheNextRequestIntoBusy()
    {
        using var npc = new NpcAgent("npc");
        var chat = new Conversation("npc", "player");
        var model = new Model();
        using var scheduler = new SpeechScheduler(new DialogueService(model), timeoutMilliseconds: 500);
        var late = scheduler.Request(npc, chat, Scene)!;
        await Frames(scheduler, () => late.Ready.IsCompleted);
        Assert.Equal(DialogueSource.Timeout, late.Source);
        Assert.False(npc.TryPresentSpeech(late, chat, Scene, out _));
        await Until(() => model.Started == 1);

        var next = scheduler.Request(npc, chat, Scene)!;
        for (int i = 0; i < 20; i++)
        {
            scheduler.Pump();
            await Task.Delay(5);
        }
        Assert.False(next.Ready.IsCompleted);
        Assert.Equal(1, model.Started);
        model.Answer(0, "늦은 말이에요.");
        await Frames(scheduler, () => model.Started == 2);
        Assert.False(model.Overlapped);
        Assert.Empty(chat.Lines);
    }

    [Fact]
    public async Task ApprovalStillDecidesAndMayRequestAReplacement()
    {
        using var npc = new NpcAgent("npc");
        var chat = new Conversation("npc", "player");
        var model = new Model();
        using var scheduler = new SpeechScheduler(new DialogueService(model));
        Assert.True(scheduler.Prefetch(npc, chat, Scene));
        await Frames(scheduler, () => model.Started == 1);
        var turn = scheduler.Request(npc, chat, Scene)!;
        model.Answer(0, "어서 오세요.");
        await Frames(scheduler, () => turn.Ready.IsCompleted);

        SpeechTurn? next = null;
        Assert.False(npc.TryPresentSpeech(turn, chat, Scene, out _, _ =>
        {
            chat.Hear("player", "잠깐만!");
            next = scheduler.Request(npc, chat, Scene);
            scheduler.Pump();
            return true;
        }));
        Assert.Equal("player", Assert.Single(chat.Lines).Speaker);
        Assert.NotNull(next);
        await Frames(scheduler, () => model.Started == 2);
        model.Answer(1, "네, 기다릴게요.");
        await Frames(scheduler, () => next.Ready.IsCompleted);
        Assert.False(npc.TryPresentSpeech(next, chat, Scene, out _, _ => false));
        Assert.Null(npc.LastSpokeAt);
        Assert.Single(chat.Lines);
    }

    [Theory]
    [InlineData("cancel")]
    [InlineData("history")]
    [InlineData("invalidate")]
    [InlineData("action")]
    [InlineData("npc")]
    [InlineData("scheduler")]
    public async Task AbandonedRequestIsCancelledAndNeverRecorded(string reason)
    {
        using var npc = new NpcAgent("npc");
        using var cancel = new CancellationTokenSource();
        var chat = new Conversation("npc", "player");
        var model = new Model();
        using var scheduler = new SpeechScheduler(new DialogueService(model));
        var turn = scheduler.Request(npc, chat, Scene, cancellationToken: cancel.Token)!;
        await Frames(scheduler, () => model.Started == 1);
        switch (reason)
        {
            case "cancel": cancel.Cancel(); break;
            case "history": chat.Hear("player", "아니야."); break;
            case "invalidate": npc.Invalidate(); break;
            case "action":
                var plan = npc.Decide([new("act", null, new("goal", 1), _ => Evaluation.Allow(1, "ok"))]);
                Assert.True(npc.TryStart(plan, _ => true));
                break;
            case "npc": npc.Dispose(); break;
            case "scheduler": scheduler.Dispose(); break;
        }
        await Frames(scheduler, () => model.Cancelled(0));
        Assert.True(turn.Ready.IsCanceled);
        model.Answer(0, "이미 늦었어요.");
        Assert.False(npc.TryPresentSpeech(turn, chat, Scene, out _));
        Assert.DoesNotContain(chat.Lines, l => l.Speaker == "npc");
        Assert.Null(npc.LastSpokeAt);
        if (reason == "action") Assert.True(npc.TryComplete(npc.CurrentToken, _ => true));
        if (reason == "scheduler")
        {
            Assert.False(scheduler.Prefetch(npc, chat, Scene));
            Assert.Null(scheduler.Request(npc, chat, Scene));
        }
    }

    [Fact]
    public async Task DescribeCannotReenterOrRepeatAFailureEveryFrame()
    {
        using var npc = new NpcAgent("npc");
        npc.Observe(new(1, 0, "player", "gift", 30));
        var chat = new Conversation("npc", "player");
        var model = new Model();
        var scheduler = new SpeechScheduler(new DialogueService(model));
        bool fail = false;
        var turn = scheduler.Request(npc, chat, Scene, describe: e =>
        {
            Assert.Null(scheduler.Request(npc, chat, Scene));
            Assert.False(scheduler.Prefetch(npc, chat, Scene));
            scheduler.Pump();
            return fail ? throw new InvalidOperationException("fact") : Fact(e);
        })!;
        fail = true;
        Assert.Throws<InvalidOperationException>(() => scheduler.Pump());
        Assert.True(turn.Ready.IsCanceled);
        scheduler.Pump();

        Assert.Null(scheduler.Request(npc, chat, Scene, describe: e =>
        {
            scheduler.Dispose();
            return Fact(e);
        }));
        Assert.NotNull(npc.TryBeginSpeech(chat, Scene, new DialogueService()));
        await Task.Delay(50);
        Assert.Equal(0, model.Started);
    }

    [Fact]
    public async Task PlayerRequestReplacesTheSameNpcsLowerPriorityRequest()
    {
        using var npc = new NpcAgent("npc");
        var gossip = new Conversation("npc", "friend");
        var chat = new Conversation("npc", "player");
        var model = new Model();
        using var scheduler = new SpeechScheduler(new DialogueService(model));
        var small = scheduler.Request(npc, gossip, Scene with { Listener = "friend" }, SpeechPriority.Background)!;
        await Frames(scheduler, () => model.Started == 1);
        chat.Hear("player", "잠깐 시간 있어?");
        var turn = scheduler.Request(npc, chat, Scene);
        Assert.NotNull(turn);
        Assert.True(small.Ready.IsCanceled);
        Assert.Null(scheduler.Request(npc, chat, Scene));
        model.Answer(0, "소문 들었어요?");
        await Frames(scheduler, () => model.Started == 2);
        model.Answer(1, "네, 말씀하세요.");
        await Frames(scheduler, () => turn.Ready.IsCompleted);
        Assert.True(npc.TryPresentSpeech(turn, chat, Scene, out _));
        Assert.Empty(gossip.Lines);
    }

    [Fact]
    public void CapacityKeepsPlayerRequestsAndAutomaticLimitStillApplies()
    {
        using var a = new NpcAgent("a");
        using var b = new NpcAgent("b");
        using var scheduler = new SpeechScheduler(new DialogueService(new Model()), capacity: 1);
        var first = new Conversation("a", "player");
        var second = new Conversation("b", "player");
        Assert.True(scheduler.Prefetch(a, first, Scene));
        Assert.False(scheduler.Prefetch(b, second, Scene));
        var background = scheduler.Request(a, first, Scene, SpeechPriority.Background)!;
        Assert.NotNull(scheduler.Request(b, second, Scene));
        Assert.True(background.Ready.IsCanceled);
        Assert.Null(scheduler.Request(a, first, Scene));
        Assert.NotNull(a.TryBeginSpeech(first, Scene, new DialogueService()));

        using var tired = new NpcAgent("npc");
        var finished = Conversation.Restore("npc", "player", new("npc", "player",
            [new("npc", "안녕하세요."), new("player", "반가워요."), new("npc", "또 봐요."), new("player", "그래요.")], 4));
        Assert.False(scheduler.Prefetch(tired, finished, Scene));
        Assert.Null(scheduler.Request(tired, finished, Scene));
    }
}
