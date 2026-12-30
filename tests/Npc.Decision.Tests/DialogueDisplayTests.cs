using Npc.Autonomy;
using Npc.Memory;
using Xunit;

namespace Tests;

public sealed class DialogueDisplayTests
{
    private static readonly SpeechScene Scene = new(new("단우", "신중함", "존댓말"), "player", "민호", "배가 출항했다");
    private const string Answer = "이번 짐은 마차로 보낼게요.";

    private sealed class Model : IDialogueModel
    {
        public readonly TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource<string?> Reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Calls;

        public Task<string?> GenerateAsync(DialoguePrompt prompt, CancellationToken token)
        {
            Interlocked.Increment(ref Calls);
            Started.TrySetResult();
            return Reply.Task;
        }
    }

    [Fact]
    public async Task DisplayCanChangeDuringAndAfterOneCallWithoutChangingTheConversation()
    {
        using var npc = new NpcAgent("dispatcher");
        var chat = new Conversation(npc.Id, "player");
        var model = new Model();
        var turn = npc.TryBeginSpeech(chat, Scene, new DialogueService(model))!;
        var ui = new DialogueDisplaySettings();
        var other = new DialogueDisplaySettings { ShowModelIndicator = false, ShowResponseTime = true };
        await model.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(new DialogueDisplayState(ModelIndicator.Generating, null), turn.GetDisplay(ui));
        Assert.Equal(default, turn.GetDisplay(other));
        ui.ShowModelIndicator = false;
        Assert.Equal(default, turn.GetDisplay(ui));
        model.Reply.SetResult(Answer);
        await turn.Ready;
        Assert.Equal(default, turn.GetDisplay(other)); // A ready answer is not necessarily approved.
        Assert.True(npc.TryPresentSpeech(turn, chat, Scene, out var result));
        Assert.Equal(Answer, result!.Text);
        Assert.Equal(default, turn.GetDisplay(ui));
        var timeOnly = turn.GetDisplay(other);
        Assert.Equal(ModelIndicator.Hidden, timeOnly.Indicator);
        Assert.True(timeOnly.ResponseMilliseconds >= 0);
        ui.ShowModelIndicator = true;
        Assert.Equal(new DialogueDisplayState(ModelIndicator.Generated, null), turn.GetDisplay(ui));
        ui.ShowResponseTime = true;
        Assert.Equal(timeOnly with { Indicator = ModelIndicator.Generated }, turn.GetDisplay(ui));
        Assert.Single(chat.Lines);
        Assert.Equal(1, model.Calls);
    }

    [Theory]
    [InlineData("cancel")]
    [InlineData("invalidate")]
    [InlineData("interrupted")]
    [InlineData("invalid")]
    [InlineData("rejected")]
    public async Task ADiscardedOrInvalidResponseCannotLightTheBadge(string reason)
    {
        using var npc = new NpcAgent("dispatcher");
        using var stop = new CancellationTokenSource();
        var chat = new Conversation(npc.Id, "player");
        var model = new Model();
        var turn = npc.TryBeginSpeech(chat, Scene, new DialogueService(model), cancellationToken: stop.Token)!;
        var ui = new DialogueDisplaySettings { ShowResponseTime = true };
        await model.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        if (reason == "cancel") stop.Cancel();
        if (reason == "invalidate") npc.Invalidate();
        if (reason == "interrupted") chat.Hear("player", "주문은 취소할게.");
        if (reason is "cancel" or "invalidate" or "interrupted") Assert.Equal(default, turn.GetDisplay(ui));
        model.Reply.SetResult(reason == "invalid" ? null : Answer);
        if (reason == "cancel") await Assert.ThrowsAnyAsync<OperationCanceledException>(() => turn.Ready);
        else await turn.Ready;
        Assert.False(npc.TryPresentSpeech(turn, chat, Scene, out _, _ => reason != "rejected"));
        Assert.Equal(default, turn.GetDisplay(ui));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AQueuedTurnTracksOnlyItsActualModelCall(bool prefetched)
    {
        using var npc = new NpcAgent("dispatcher");
        var chat = new Conversation(npc.Id, "player");
        var model = new Model();
        using var queue = new SpeechScheduler(new DialogueService(model));
        var ui = new DialogueDisplaySettings { ShowResponseTime = true };
        if (prefetched)
        {
            Assert.True(queue.Prefetch(npc, chat, Scene));
            queue.Pump();
            await model.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        var turn = queue.Request(npc, chat, Scene)!;
        if (!prefetched)
        {
            Assert.Equal(default, turn.GetDisplay(ui));
            queue.Pump();
            await model.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        Assert.Equal(ModelIndicator.Generating, turn.GetDisplay(ui).Indicator);
        model.Reply.SetResult(Answer);
        for (int i = 0; i < 1000 && !turn.Ready.IsCompleted; ++i)
        {
            await Task.Delay(5);
            queue.Pump();
        }
        Assert.True(turn.Ready.IsCompletedSuccessfully);
        Assert.Equal(default, turn.GetDisplay(ui));
        Assert.True(npc.TryPresentSpeech(turn, chat, Scene, out _));
        Assert.Equal(ModelIndicator.Generated, turn.GetDisplay(ui).Indicator);
        Assert.Equal(1, model.Calls);
    }

    [Fact]
    public async Task ChoiceDialogueDistinguishesModelCacheAndOffline()
    {
        var model = new Model();
        var service = new DialogueService(model, timeoutMilliseconds: 5000);
        var ui = new DialogueDisplaySettings { ShowResponseTime = true };
        DialogueTopic topic = new("parcel", "joy", "warmth", _ => new("다음 짐이에요.",
            new DialoguePrompt("운송", "존댓말", Answer, "배를 기다릴게요.")));
        foreach (var source in new[] { DialogueSource.Model, DialogueSource.Cache, DialogueSource.Disabled })
        {
            using var npc = new NpcAgent("dispatcher");
            Assert.True(npc.Remember("parcel", new Experience(1, 0, "player", "cargo", 20, TargetId: npc.Id),
                10, new("joy", 10, 1)));
            var turn = npc.TryBeginDialogue("player", true, [topic],
                source == DialogueSource.Disabled ? new DialogueService() : service)!;
            if (source == DialogueSource.Model)
            {
                await model.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.Equal(ModelIndicator.Generating, turn.GetDisplay(ui).Indicator);
                model.Reply.SetResult(Answer);
            }
            await turn.Ready;
            Assert.True(npc.TryPresentDialogue(turn, "player", true, out var result));
            Assert.Equal(source, result!.Source);
            if (source == DialogueSource.Model) Assert.Equal(ModelIndicator.Generated, turn.GetDisplay(ui).Indicator);
            else Assert.Equal(default, turn.GetDisplay(ui));
        }
        Assert.Equal(1, model.Calls);
    }
}
