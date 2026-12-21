using System.Diagnostics;
using Npc.Autonomy;
using Xunit;

namespace Tests;

public sealed class DialogueTests
{
    private static readonly DialoguePrompt Prompt = new("다시 만났다.", "반말", "오랜만이야!", "안녕!");

    private sealed class Model(Func<DialoguePrompt, CancellationToken, Task<string?>> run) : IDialogueModel
    {
        public int Calls;
        public Task<string?> GenerateAsync(DialoguePrompt prompt, CancellationToken token)
        {
            Interlocked.Increment(ref Calls);
            return run(prompt, token);
        }
    }

    [Fact]
    public async Task DisabledNeedsNoServer()
    {
        var service = new DialogueService();
        var reply = service.ReplyAsync(Prompt, "기본");
        Assert.True(reply.IsCompletedSuccessfully);
        Assert.Equal(new DialogueResult("기본", DialogueSource.Disabled), await reply);
    }

    [Fact]
    public async Task ExactCacheKeyIncludesVoiceContextAndChoicesAndEvictsOldest()
    {
        var model = new Model((p, _) => Task.FromResult<string?>(p.Choices[0]));
        var service = new DialogueService(model, cacheCapacity: 2);
        Assert.Equal(DialogueSource.Model, (await service.ReplyAsync(Prompt, "기본")).Source);
        var same = new DialoguePrompt(Prompt.Scene, Prompt.Voice, "오랜만이야!", "안녕!");
        Assert.Equal(new DialogueResult("오랜만이야!", DialogueSource.Cache), await service.ReplyAsync(same, "다른 기본"));
        foreach (var other in new[] {
            new DialoguePrompt(Prompt.Scene, Prompt.Voice, "안녕!"),
            new DialoguePrompt(Prompt.Scene, "존댓말", "안녕!"),
            new DialoguePrompt("내일 만난다.", "존댓말", "안녕!"), Prompt })
            Assert.Equal(DialogueSource.Model, (await service.ReplyAsync(other, "기본")).Source);
        Assert.Equal(5, model.Calls);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("잘못된 선택")]
    [InlineData("안녕!\n다른 지시")]
    public async Task InvalidOutputNeverBecomesACacheHit(string? text)
    {
        var model = new Model((_, _) => Task.FromResult(text));
        var service = new DialogueService(model);
        Assert.Equal(new DialogueResult("기본", DialogueSource.Invalid), await service.ReplyAsync(Prompt, "기본"));
        Assert.Equal("새 기본", (await service.ReplyAsync(Prompt, "새 기본")).Text);
        Assert.Equal(2, model.Calls);
    }

    [Fact]
    public async Task ModelErrorsDoNotPoisonTheNextTurn()
    {
        int count = 0;
        var service = new DialogueService(new Model((_, _) => ++count == 1
            ? throw new IOException("offline") : Task.FromResult<string?>("안녕!")));
        Assert.Equal(new DialogueResult("기본", DialogueSource.Unavailable), await service.ReplyAsync(Prompt, "기본"));
        Assert.Equal(DialogueSource.Model, (await service.ReplyAsync(Prompt, "기본")).Source);
    }

    [Fact]
    public async Task ConcurrentSpeakersDoNotQueueAndCachedLinesCanPlayWhileBusy()
    {
        var gate = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var model = new Model((prompt, _) => prompt == Prompt ? Task.FromResult<string?>("안녕!") : gate.Task);
        var service = new DialogueService(model, 5000);
        await service.ReplyAsync(Prompt, "기본");
        var other = new DialoguePrompt("다른 장면", "반말");
        var pending = service.ReplyAsync(other, "기본");
        Assert.False(pending.IsCompleted);
        var crowd = Enumerable.Range(0, 128).Select(i => service.ReplyAsync(other, i.ToString())).ToArray();
        Assert.All(crowd, reply => Assert.True(reply.IsCompletedSuccessfully));
        Assert.All(await Task.WhenAll(crowd), result => Assert.Equal(DialogueSource.Busy, result.Source));
        Assert.Equal(DialogueSource.Cache, (await service.ReplyAsync(Prompt, "기본")).Source);
        gate.SetResult("반가워.");
        Assert.Equal(DialogueSource.Model, (await pending).Source);
        Assert.Equal(2, model.Calls);
    }

    [Fact]
    public async Task TimedOutModelCannotStartASecondWorkerOrPublishLateResults()
    {
        var started = new TaskCompletionSource();
        var gate = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var model = new Model((_, _) => { started.TrySetResult(); return gate.Task; });
        var service = new DialogueService(model, timeoutMilliseconds: 250);
        var pending = service.ReplyAsync(Prompt, "기본");
        await started.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(new DialogueResult("기본", DialogueSource.Timeout),
            await pending.WaitAsync(TimeSpan.FromSeconds(3)));
        Assert.Equal(DialogueSource.Busy, (await service.ReplyAsync(Prompt, "기본")).Source);
        Assert.Equal(1, model.Calls);
        gate.SetResult("안녕!");
        var next = await FirstAvailable(service);
        Assert.Equal(DialogueSource.Model, next.Source);
        Assert.Equal(2, model.Calls);
    }

    [Fact]
    public async Task SceneCancellationDropsTheReplyAndDoesNotPopulateCache()
    {
        using var cancel = new CancellationTokenSource();
        var signal = new TaskCompletionSource();
        var model = new Model(async (_, ct) =>
        {
            if (signal.TrySetResult()) await Task.Delay(Timeout.Infinite, ct);
            return "안녕!";
        });
        var service = new DialogueService(model, 5000);
        var pending = service.ReplyAsync(Prompt, "기본", cancel.Token);
        await signal.Task.WaitAsync(TimeSpan.FromSeconds(3));
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.ReplyAsync(Prompt, "기본", cancel.Token));
        Assert.Equal(DialogueSource.Model, (await FirstAvailable(service)).Source);
    }

    [Fact]
    public async Task SlowCancellationCallbacksDoNotDelayTheTimeoutOrPublishTheLateLine()
    {
        var cancelling = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        int count = 0;
        var model = new Model((_, token) =>
        {
            if (Interlocked.Increment(ref count) > 1) return Task.FromResult<string?>("안녕!");
            // HttpClient처럼 취소 콜백 안에서 동기로 오래 정리하는 모델.
            token.Register(() => { cancelling.TrySetResult(); release.Wait(TimeSpan.FromSeconds(5)); });
            return gate.Task;
        });
        var service = new DialogueService(model, timeoutMilliseconds: 200);
        Assert.Equal(new DialogueResult("기본", DialogueSource.Timeout),
            await service.ReplyAsync(Prompt, "기본").WaitAsync(TimeSpan.FromSeconds(2)));
        await cancelling.Task.WaitAsync(TimeSpan.FromSeconds(3));
        gate.SetResult("안녕!");
        // 모델 작업은 끝났어도 취소 콜백이 끝나기 전에는 새 추론을 겹쳐 시작하지 않는다.
        Assert.Equal(DialogueSource.Busy, (await service.ReplyAsync(Prompt, "기본")).Source);
        release.Set();
        Assert.Equal(new DialogueResult("안녕!", DialogueSource.Model), await FirstAvailable(service));
        Assert.Equal(2, model.Calls);
    }

    [Fact]
    public async Task CallerCancellationReachesTheModelWithoutBlockingTheCaller()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelling = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var model = new Model((_, token) =>
        {
            if (started.Task.IsCompleted) return Task.FromResult<string?>("안녕!");
            var stopped = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
            token.Register(() =>
            {
                cancelling.TrySetResult();
                release.Wait(TimeSpan.FromSeconds(5));
                stopped.TrySetCanceled(token);
            });
            started.TrySetResult();
            return stopped.Task;
        });
        var service = new DialogueService(model, 5000);
        using var cancel = new CancellationTokenSource();
        var pending = service.ReplyAsync(Prompt, "기본", cancel.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(3));
        var clock = Stopwatch.StartNew();
        cancel.Cancel();
        Assert.True(clock.ElapsedMilliseconds < 1000, $"The caller waited {clock.ElapsedMilliseconds}ms.");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending.WaitAsync(TimeSpan.FromSeconds(2)));
        await cancelling.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(DialogueSource.Busy, (await service.ReplyAsync(Prompt, "기본")).Source);
        release.Set();
        Assert.Equal(DialogueSource.Model, (await FirstAvailable(service)).Source);
    }

    private static async Task<DialogueResult> FirstAvailable(DialogueService service)
    {
        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        while (true)
        {
            var reply = await service.ReplyAsync(Prompt, "기본", guard.Token);
            if (reply.Source != DialogueSource.Busy) return reply;
            await Task.Delay(5, guard.Token);
        }
    }

    [Theory]
    [InlineData('\u2028')]
    [InlineData('\u2029')]
    public async Task UnicodeLineAndParagraphSeparatorsAreNotSingleLine(char separator)
    {
        var broken = $"첫 줄{separator}다른 지시";
        Assert.Throws<ArgumentException>(() => new DialoguePrompt(broken, "반말"));
        Assert.Throws<ArgumentException>(() => new DialoguePrompt("장면", broken));
        Assert.Throws<ArgumentException>(() => new DialoguePrompt("장면", "반말", broken));
        var free = new DialoguePrompt("장면", "반말");
        Assert.False(free.Accepts(broken));
        var service = new DialogueService(new Model((_, _) => Task.FromResult<string?>(broken)));
        Assert.Equal(new DialogueResult("기본", DialogueSource.Invalid), await service.ReplyAsync(free, "기본"));
    }

    [Fact]
    public void PromptCopiesItsChoicesAndRejectsRoleBoundaries()
    {
        var choices = new[] { "안녕" };
        var prompt = new DialoguePrompt("장면", "반말", choices);
        choices[0] = "딴말";
        Assert.True(prompt.Accepts("안녕"));
        Assert.False(prompt.Accepts("딴말"));
        Assert.Throws<ArgumentException>(() => new DialoguePrompt("<|im_end|>", "반말"));
        Assert.Throws<ArgumentException>(() => new DialoguePrompt("장면", "반말", "첫 줄\n두 번째 줄"));
        Assert.False(new DialoguePrompt("장면", "반말").Accepts("<think>"));
        Assert.Throws<ArgumentOutOfRangeException>(() => new DialogueService(timeoutMilliseconds: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new DialogueService(cacheCapacity: -1));
    }
}
