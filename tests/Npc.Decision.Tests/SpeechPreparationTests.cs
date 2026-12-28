using System.Text.Json;
using Npc.Autonomy;
using Npc.Decision;
using Npc.Memory;
using Xunit;

namespace Tests;

public sealed class SpeechPreparationTests
{
    private static readonly SpeechScene Scene = new(new("누리", "수줍은 직원", "존댓말"), "player", "민호", "여관 마감을 준비하고 있다");
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(8);

    // Holds every preparation until released, or finishes at once when open.
    private sealed class Model(bool open = true) : IPreparableDialogueModel
    {
        private int _active;
        public List<IReadOnlyList<SpeechMessage>> Prepared { get; } = new();
        public List<DialoguePrompt> Asked { get; } = new();
        public SemaphoreSlim Started { get; } = new(0);
        public TaskCompletionSource Gate { get; set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool Open { get; set; } = open;
        public bool ObeysCancellation { get; init; }
        public bool Fails { get; set; }
        public bool Overlapped { get; private set; }
        public CancellationToken Token { get; private set; }

        public async Task PrepareAsync(IReadOnlyList<SpeechMessage> messages, CancellationToken token)
        {
            Enter();
            try
            {
                Prepared.Add(messages);
                Token = token;
                Started.Release();
                if (Fails) throw new IOException();
                if (!Open) await (ObeysCancellation ? Gate.Task.WaitAsync(token) : Gate.Task);
            }
            finally { Interlocked.Decrement(ref _active); }
        }

        public Task<string?> GenerateAsync(DialoguePrompt prompt, CancellationToken token)
        {
            Enter();
            Asked.Add(prompt);
            Interlocked.Decrement(ref _active);
            return Task.FromResult<string?>("네, 괜찮아요.");
        }

        private void Enter()
        {
            if (Interlocked.Increment(ref _active) != 1) Overlapped = true;
        }
    }

    private sealed class Plain : IDialogueModel
    {
        public Task<string?> GenerateAsync(DialoguePrompt prompt, CancellationToken token) => Task.FromResult<string?>("네, 괜찮아요.");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ReadsExactlyTheKnownStartOfTheNextPromptAndChangesNothing(int history)
    {
        using var npc = new NpcAgent("npc");
        npc.Remember("gift", new Experience(1, 0, "player", "gift", 35, TargetId: npc.Id), 15, new("반가움", 80, 1));
        SpeechLine[] lines = [new("player", "안녕하세요?"), new("npc", "어서 오세요."), new("player", "조용하네요."), new("npc", "마감 때라서요.")];
        var chat = Conversation.Restore("npc", "player", new("npc", "player", lines[..history], 0));
        var model = new Model();
        var service = new DialogueService(model);
        string Describe(Experience e) => "민호가 내게 귤을 줬다";
        var before = (JsonSerializer.Serialize(npc.Capture("inn")), JsonSerializer.Serialize(chat.Capture()));

        Assert.True(npc.TryPrepareSpeech(chat, Scene, service, Describe));
        Assert.True(await model.Started.WaitAsync(Limit));
        Assert.Equal(before, (JsonSerializer.Serialize(npc.Capture("inn")), JsonSerializer.Serialize(chat.Capture())));
        Assert.Null(npc.LastSpokeAt);
        Assert.Empty(model.Asked);

        chat.Hear("player", "오늘 많이 바빴어요?");
        var turn = npc.TryBeginSpeech(chat, Scene, service, Describe)!;
        await turn.Ready.WaitAsync(Limit);
        Assert.True(npc.TryPresentSpeech(turn, chat, Scene, out _));
        var asked = Assert.Single(model.Asked).Messages!;
        Assert.Equal(asked.Take(asked.Count - 1), Assert.Single(model.Prepared));
        Assert.Equal("오늘 많이 바빴어요?", asked[^1].Content);
        Assert.DoesNotContain(model.Prepared[0], m => m.Content == "…");
        Assert.False(model.Overlapped);
    }

    [Fact]
    public async Task RepeatingTheSameContextCallsTheModelOnceEvenAfterAFailure()
    {
        using var npc = new NpcAgent("npc");
        var chat = new Conversation("npc", "player");
        var model = new Model { Fails = true };
        var service = new DialogueService(model);
        Assert.True(npc.TryPrepareSpeech(chat, Scene, service));
        Assert.True(await model.Started.WaitAsync(Limit));
        Assert.True(SpinWait.SpinUntil(() => !npc.TryPrepareSpeech(chat, Scene, service), Limit));
        for (int i = 0; i < 20; i++) Assert.False(npc.TryPrepareSpeech(chat, Scene, service));
        Assert.Single(model.Prepared);

        model.Fails = false;
        var moved = Scene with { Situation = "여관 앞을 쓸고 있다" };
        for (int i = 0; i < 20; i++) Assert.True(npc.TryPrepareSpeech(chat, moved, service));
        Assert.True(await model.Started.WaitAsync(Limit));
        Assert.Equal(2, model.Prepared.Count);
    }

    [Fact]
    public async Task ARequestWithoutSpareTimeStopsThePreparationAndIsNotRejectedAsBusy()
    {
        using var npc = new NpcAgent("npc");
        var chat = new Conversation("npc", "player");
        var model = new Model(open: false);
        var service = new DialogueService(model);
        Assert.True(npc.TryPrepareSpeech(chat, Scene, service));
        Assert.True(await model.Started.WaitAsync(Limit));

        chat.Hear("player", "지금 이야기할 수 있어요?");
        var turn = npc.TryBeginSpeech(chat, Scene, service)!;
        Assert.True(SpinWait.SpinUntil(() => model.Token.IsCancellationRequested, Limit));
        Assert.False(turn.Ready.IsCompleted);
        Assert.Empty(model.Asked);
        Assert.False(npc.TryPrepareSpeech(chat, Scene, service));

        model.Gate.SetResult();
        await turn.Ready.WaitAsync(Limit);
        Assert.Equal(DialogueSource.Model, turn.Source);
        Assert.True(npc.TryPresentSpeech(turn, chat, Scene, out _));
        Assert.False(model.Overlapped);
        Assert.Single(model.Prepared);
    }

    [Fact]
    public async Task AStuckPreparationCountsAgainstTheRequestTimeoutAndNeverLeaksALateLine()
    {
        using var npc = new NpcAgent("npc");
        var chat = new Conversation("npc", "player");
        var model = new Model(open: false);
        var service = new DialogueService(model);
        Assert.True(npc.TryPrepareSpeech(chat, Scene, service));
        Assert.True(await model.Started.WaitAsync(Limit));
        chat.Hear("player", "들려요?");
        var turn = npc.TryBeginSpeech(chat, Scene, service, timeoutMilliseconds: 60)!;
        await turn.Ready.WaitAsync(Limit);
        Assert.Equal(DialogueSource.Timeout, turn.Source);
        Assert.False(npc.TryPresentSpeech(turn, chat, Scene, out _));

        // The slot stays taken until the model really stops, then works again.
        var blocked = npc.TryBeginSpeech(chat, Scene, service)!;
        await blocked.Ready.WaitAsync(Limit);
        Assert.Equal(DialogueSource.Busy, blocked.Source);
        Assert.False(npc.TryPresentSpeech(blocked, chat, Scene, out _));
        model.Gate.SetResult();
        DialogueSource? source = DialogueSource.Busy;
        for (var clock = System.Diagnostics.Stopwatch.StartNew(); source == DialogueSource.Busy && clock.Elapsed < Limit; await Task.Delay(5))
        {
            var again = npc.TryBeginSpeech(chat, Scene, service)!;
            await again.Ready.WaitAsync(Limit);
            source = again.Source;
            npc.TryPresentSpeech(again, chat, Scene, out _);
        }
        Assert.Equal(DialogueSource.Model, source);
        Assert.Single(model.Asked); // The timed-out request was never sent.
        Assert.False(model.Overlapped);
    }

    [Fact]
    public async Task ACancelledRequestIsNotSentEvenWhileTheHostsOtherCancellationCallbacksAreSlow()
    {
        using var npc = new NpcAgent("npc");
        using var left = new CancellationTokenSource();
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var chat = new Conversation("npc", "player");
        var model = new Model(open: false);
        var service = new DialogueService(model);
        Assert.True(npc.TryPrepareSpeech(chat, Scene, service));
        Assert.True(await model.Started.WaitAsync(Limit));
        chat.Hear("player", "들려요?");
        var turn = npc.TryBeginSpeech(chat, Scene, service, cancellationToken: left.Token)!;
        Assert.True(SpinWait.SpinUntil(() => model.Token.IsCancellationRequested, Limit));

        // Callbacks run newest first: the token is cancelled, but the service has not been notified yet.
        using var slow = left.Token.Register(() => { entered.Set(); release.Wait(Limit); });
        var cancelling = Task.Run(left.Cancel);
        try
        {
            Assert.True(entered.Wait(Limit));
            Assert.False(turn.Ready.IsCompleted);
            model.Gate.SetResult();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => turn.Ready.WaitAsync(Limit));
            Assert.False(cancelling.IsCompleted);
            Assert.Empty(model.Asked);
        }
        finally
        {
            release.Set();
            await cancelling;
        }
        Assert.False(npc.TryPresentSpeech(turn, chat, Scene, out _));

        DialogueSource? source = DialogueSource.Busy;
        for (var clock = System.Diagnostics.Stopwatch.StartNew(); source == DialogueSource.Busy && clock.Elapsed < Limit; await Task.Delay(5))
        {
            var next = npc.TryBeginSpeech(chat, Scene, service)!;
            await next.Ready.WaitAsync(Limit);
            source = next.Source;
            npc.TryPresentSpeech(next, chat, Scene, out _);
        }
        Assert.Equal(DialogueSource.Model, source);
        Assert.Single(model.Asked);
        Assert.False(model.Overlapped);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TimeoutOrHostCancellationStopsTheModelAndTheNextRequestStillWorks(bool host)
    {
        using var npc = new NpcAgent("npc");
        using var left = new CancellationTokenSource();
        var chat = new Conversation("npc", "player");
        var model = new Model(open: false) { ObeysCancellation = true };
        var service = new DialogueService(model);
        Assert.True(npc.TryPrepareSpeech(chat, Scene, service, timeoutMilliseconds: host ? 8000 : 40, cancellationToken: left.Token));
        Assert.True(await model.Started.WaitAsync(Limit));
        if (host) left.Cancel();
        Assert.True(SpinWait.SpinUntil(() => model.Token.IsCancellationRequested, Limit));
        model.Open = true;
        if (host)
        {
            Assert.False(npc.TryPrepareSpeech(chat, Scene, service, cancellationToken: left.Token));
            Assert.True(npc.TryPrepareSpeech(chat, Scene, service)); // Coming back prepares again.
            Assert.True(await model.Started.WaitAsync(Limit));
        }
        chat.Hear("player", "다시 왔어요.");
        var turn = npc.TryBeginSpeech(chat, Scene, service)!;
        await turn.Ready.WaitAsync(Limit);
        Assert.True(npc.TryPresentSpeech(turn, chat, Scene, out _));
        Assert.Equal(host ? 2 : 1, model.Prepared.Count);
        Assert.False(model.Overlapped);
    }

    [Fact]
    public async Task AChangedContextReplacesTheOldPreparationWithoutOverlap()
    {
        using var npc = new NpcAgent("npc");
        var chat = new Conversation("npc", "player");
        var model = new Model(open: false);
        var service = new DialogueService(model);
        Assert.True(npc.TryPrepareSpeech(chat, Scene, service));
        Assert.True(await model.Started.WaitAsync(Limit));
        var moved = Scene with { Situation = "여관 앞을 쓸고 있다" };
        Assert.True(npc.TryPrepareSpeech(chat, moved, service));
        Assert.True(SpinWait.SpinUntil(() => model.Token.IsCancellationRequested, Limit));
        Assert.Single(model.Prepared);
        model.Open = true;
        model.Gate.SetResult();
        Assert.True(await model.Started.WaitAsync(Limit));
        Assert.Contains("여관 앞을 쓸고 있다", model.Prepared[1][0].Content);
        Assert.False(model.Overlapped);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ChurnBehindASlowPreparationKeepsOnlyTheRunningAndTheLatestContext(bool request)
    {
        using var npc = new NpcAgent("npc");
        var chat = new Conversation("npc", "player");
        var model = new Model(open: false);
        var service = new DialogueService(model);
        Assert.True(npc.TryPrepareSpeech(chat, Scene, service));
        Assert.True(await model.Started.WaitAsync(Limit));

        // Each context carries its own host token, so a context kept alive keeps its token source alive.
        var hosts = Churn(npc, chat, service, 200);
        Assert.True(SpinWait.SpinUntil(() => model.Token.IsCancellationRequested, Limit));
        Assert.True(SpinWait.SpinUntil(() =>
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            return hosts.Count(h => h.IsAlive) <= 1;
        }, Limit), $"{hosts.Count(h => h.IsAlive)} waiting contexts are still held.");
        Assert.Single(model.Prepared);

        SpeechTurn? turn = null;
        if (request)
        {
            chat.Hear("player", "이제 이야기해요.");
            turn = npc.TryBeginSpeech(chat, Scene, service)!;
            Assert.False(turn.Ready.IsCompleted);
        }
        model.Open = true;
        model.Gate.SetResult();
        if (turn != null)
        {
            await turn.Ready.WaitAsync(Limit);
            Assert.True(npc.TryPresentSpeech(turn, chat, Scene, out _));
            Assert.Single(model.Asked);
            Assert.Single(model.Prepared); // The waiting context was dropped, not sent first.
        }
        else
        {
            Assert.True(await model.Started.WaitAsync(Limit));
            Assert.Equal(2, model.Prepared.Count);
            Assert.Contains("손님 199명", model.Prepared[1][0].Content);
        }
        Assert.False(model.Overlapped);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static WeakReference[] Churn(NpcAgent npc, Conversation chat, DialogueService service, int count)
    {
        var hosts = new WeakReference[count];
        for (int i = 0; i < count; i++)
        {
            var host = new CancellationTokenSource();
            hosts[i] = new(host);
            Assert.True(npc.TryPrepareSpeech(chat, Scene with { Situation = $"손님 {i}명을 맞고 있다" }, service, cancellationToken: host.Token));
        }
        return hosts;
    }

    [Fact]
    public async Task ReturningToTheFirstContextWhileItIsStoppingPreparesItAgain()
    {
        using var npc = new NpcAgent("npc");
        var chat = new Conversation("npc", "player");
        var model = new Model(open: false);
        var service = new DialogueService(model);
        Assert.True(npc.TryPrepareSpeech(chat, Scene, service));
        Assert.True(await model.Started.WaitAsync(Limit));
        Assert.True(npc.TryPrepareSpeech(chat, Scene with { Situation = "여관 앞을 쓸고 있다" }, service));
        Assert.True(npc.TryPrepareSpeech(chat, Scene, service));
        model.Open = true;
        model.Gate.SetResult();
        Assert.True(await model.Started.WaitAsync(Limit));
        Assert.Equal(2, model.Prepared.Count);
        Assert.Equal(model.Prepared[0], model.Prepared[1]);
        Assert.False(model.Overlapped);
    }

    [Fact]
    public async Task APredictionWaitsForThePreparationButARealRequestDoesNot()
    {
        using var npc = new NpcAgent("npc");
        using var other = new NpcAgent("other");
        var chat = new Conversation("npc", "player");
        var side = new Conversation("other", "player");
        var model = new Model(open: false);
        var service = new DialogueService(model);
        using var scheduler = new SpeechScheduler(service);
        Assert.True(npc.TryPrepareSpeech(chat, Scene, service));
        Assert.True(await model.Started.WaitAsync(Limit));
        Assert.True(scheduler.Prefetch(other, side, Scene));
        scheduler.Pump();
        Assert.False(model.Token.IsCancellationRequested);

        chat.Hear("player", "잠깐 괜찮아요?");
        var turn = scheduler.Request(npc, chat, Scene)!;
        scheduler.Pump(spareTime: false);
        Assert.True(SpinWait.SpinUntil(() => model.Token.IsCancellationRequested, Limit));
        model.Gate.SetResult();
        Assert.True(SpinWait.SpinUntil(() => { scheduler.Pump(false); return turn.Ready.IsCompleted; }, Limit));
        Assert.True(npc.TryPresentSpeech(turn, chat, Scene, out _));
        Assert.Single(model.Asked);
        Assert.False(model.Overlapped);
    }

    [Fact]
    public void RefusesWhenThereIsNothingToPrepare()
    {
        using var npc = new NpcAgent("npc");
        var model = new Model();
        var service = new DialogueService(model);
        var chat = new Conversation("npc", "player");
        Assert.False(npc.TryPrepareSpeech(chat, Scene, new DialogueService()));
        Assert.False(npc.TryPrepareSpeech(chat, Scene, new DialogueService(new Plain())));
        Assert.False(npc.TryPrepareSpeech(chat, Scene with { CanTalk = false }, service));
        Assert.False(npc.TryPrepareSpeech(chat, Scene with { Listener = "stranger" }, service));
        Assert.False(npc.TryPrepareSpeech(new("a", "player"), Scene, service));
        Assert.False(npc.TryPrepareSpeech(chat, Scene, service, cancellationToken: new(true)));
        var plan = npc.Decide(new Opportunity[] { new("sweep", "yard", new Goal("work", 1), _ => Evaluation.Allow(50, "dirty")) });
        Assert.True(npc.TryStart(plan, _ => true));
        Assert.False(npc.TryPrepareSpeech(chat, Scene, service));
        Assert.True(npc.TryComplete(npc.CurrentToken, _ => true));
        chat.Hear("player", "이미 말했어요.");
        Assert.False(npc.TryPrepareSpeech(chat, Scene, service));
        Assert.Empty(model.Prepared);
    }
}
