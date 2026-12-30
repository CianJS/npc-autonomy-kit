using System.Text.Json;
using Npc.Autonomy;
using Npc.Decision;
using Npc.Memory;
using Xunit;

namespace Tests;

public sealed class SpeechTurnTests
{
    private static readonly SpeechScene Scene = new(new("누리", "수줍음", "존댓말"),
        "owner", "주인", "마감 뒤", Intent: "감사");

    private sealed class Recorder(params string[] answers) : IDialogueModel
    {
        public List<DialoguePrompt> Calls { get; } = new();
        public Task<string?> GenerateAsync(DialoguePrompt prompt, CancellationToken token)
        {
            Calls.Add(prompt);
            return Task.FromResult<string?>(answers[Calls.Count - 1]);
        }
    }

    private sealed class Slow : IDialogueModel
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<string?> Gate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Calls;
        public Task<string?> GenerateAsync(DialoguePrompt prompt, CancellationToken token)
        {
            Interlocked.Increment(ref Calls);
            Started.TrySetResult();
            return Gate.Task;
        }
    }

    [Fact]
    public async Task RepeatedWarmUpLeavesAPendingConversationIntact()
    {
        using var actor = new NpcAgent("speaker"); // Same ids as the warm-up's temporary NPC and listener.
        var chat = new Conversation("speaker", "listener");
        chat.Hear("listener", "괜찮아?");
        var scene = Scene with { Listener = "listener" };
        var model = new Slow();
        var turn = actor.TryBeginSpeech(chat, scene, new(model))!;
        var journal = actor.Journal;
        for (int i = 0; i < 3; i++) await NpcAgent.WarmUpSpeechAsync();

        Assert.False(turn.Ready.IsCompleted);
        Assert.Same(journal, actor.Journal);
        Assert.Null(actor.LastSpokeAt);
        Assert.Equal(new SpeechLine("listener", "괜찮아?"), Assert.Single(chat.Lines));

        model.Gate.SetResult("괜찮아요.");
        await turn.Ready;
        Assert.True(actor.TryPresentSpeech(turn, chat, scene, out var line));
        Assert.Equal(new DialogueResult("괜찮아요.", DialogueSource.Model), line);
        Assert.False(actor.TryPresentSpeech(turn, chat, scene, out _));
        Assert.Equal(2, chat.Lines.Count);
        Assert.Equal(1, model.Calls);
    }

    [Fact]
    public async Task FreePlayerInputAndOnlyPublicMemoryProduceAnOriginalLineOnPresentation()
    {
        using var a = new NpcAgent("a");
        a.Remember("internal", new(1, 0, "owner", "gift", 40), 20, new("기쁨", 80, 1));
        a.Remember("private", new(2, 0, "other", "secret", 99));
        var model = new Recorder("귤 향이 참 좋아요.");
        var chat = new Conversation("owner", "a");
        chat.Hear("owner", "어떤 향이 나?");
        var turn = a.TryBeginSpeech(chat, Scene, new(model), e => e.Kind == "gift" ? "향주머니" : "비밀")!;
        await turn.Ready;
        Assert.Single(chat.Lines);
        Assert.Null(a.LastSpokeAt);
        var prompt = Assert.Single(model.Calls);
        Assert.Empty(prompt.Choices);
        var messages = prompt.Messages!;
        Assert.Equal(new SpeechMessage("user", "어떤 향이 나?"), messages[1]);
        Assert.Equal("system", messages[0].Role);
        foreach (var label in new[] { "수줍음", "존댓말", "향주머니", "기쁨", "주인", "마감 뒤", "감사" })
            Assert.Contains(label, messages[0].Content);
        Assert.DoesNotContain("비밀", messages[0].Content);
        Assert.DoesNotContain("internal", messages[0].Content);
        Assert.True(a.TryPresentSpeech(turn, chat, Scene, out var line));
        Assert.Equal(new DialogueResult("귤 향이 참 좋아요.", DialogueSource.Model), line);
        Assert.Equal(new SpeechLine("a", line!.Text), chat.Lines[1]);
        Assert.Equal(0, a.LastSpokeAt);
        Assert.False(a.TryPresentSpeech(turn, chat, Scene, out _));
        Assert.Null(a.TryBeginSpeech(chat, Scene, new(model)));
        Assert.Equal(70, a.Trust.Get("owner"));
        Assert.Null(a.Recollections["internal"].MentionedAt);
    }

    [Fact]
    public async Task NpcsSwapPerspectivesWithoutPlayerTextAndStopAcrossSave()
    {
        var model = new Recorder("손 좀 빌려줄래요?", "네, 갈게요!", "고마워요.", "별말씀을요!");
        var service = new DialogueService(model);
        using var a = new NpcAgent("a");
        using var b = new NpcAgent("owner");
        var chat = new Conversation("a", "owner");
        var other = new SpeechScene(new("주인", "적극적", "존댓말"), "a", "누리", Scene.Situation);
        for (int i = 0; i < 4; i++)
        {
            var actor = i % 2 == 0 ? a : b;
            var scene = i % 2 == 0 ? Scene : other;
            var turn = actor.TryBeginSpeech(chat, scene, service)!;
            await turn.Ready;
            var messages = model.Calls[i].Messages!;
            if (i > 0) Assert.Equal(new SpeechMessage("user", chat.Lines[^1].Text), messages[^1]);
            if (i > 1) Assert.Equal(new SpeechMessage("assistant", chat.Lines[^2].Text), messages[^2]);
            Assert.True(actor.TryPresentSpeech(turn, chat, scene, out _));
            var saved = JsonSerializer.Deserialize<ConversationSnapshot>(JsonSerializer.Serialize(chat.Capture()))!;
            chat = Conversation.Restore("a", "owner", saved);
        }
        Assert.Null(a.TryBeginSpeech(chat, Scene, service));
        Assert.Equal(4, chat.AutomaticTurns);
        chat.Hear("owner", "이제 괜찮아요?");
        Assert.Equal(0, chat.AutomaticTurns);
        Assert.Equal(4, chat.Lines.Count);
        Assert.Equal("네, 갈게요!", chat.Lines[0].Text);
    }

    [Theory]
    [InlineData("different-player")]
    [InlineData("moved")]
    [InlineData("new-input")]
    [InlineData("forgot")]
    [InlineData("mood")]
    [InlineData("busy")]
    [InlineData("rejected")]
    [InlineData("invalidate")]
    [InlineData("cancel")]
    [InlineData("dispose")]
    public async Task LateOrUnapprovedLineCannotEnterHistory(string reason)
    {
        using var a = new NpcAgent("a");
        a.Remember("key", new(1, 0, "owner", "gift", 40));
        var chat = new Conversation("owner", "a");
        var model = new Slow();
        using var cancel = new CancellationTokenSource();
        var turn = a.TryBeginSpeech(chat, Scene, new(model), _ => "선물", cancellationToken: cancel.Token)!;
        Assert.False(a.TryPresentSpeech(turn, chat, Scene, out _));
        var now = Scene;
        switch (reason)
        {
            case "different-player": now = now with { Listener = "other" }; break;
            case "moved": now = now with { Situation = "밖" }; break;
            case "new-input": chat.Hear("owner", "다시 말해 줘."); break;
            case "forgot": a.Forget("key"); break;
            case "mood": a.Observe(new(2, 0, "owner", "lost", 50), 0, new("슬픔", 90, 1)); break;
            case "busy":
                var plan = a.Decide(new Opportunity[] { new("act", null, new("goal", 1), _ => Evaluation.Allow(1, "ok")) });
                Assert.True(a.TryStart(plan, _ => true));
                Assert.True(a.TryComplete(a.CurrentToken, _ => true));
                break;
            case "invalidate": a.Invalidate(); break;
            case "cancel": cancel.Cancel(); break;
            case "dispose": a.Dispose(); break;
        }
        model.Gate.SetResult("고마워요.");
        if (reason == "cancel") await Assert.ThrowsAnyAsync<OperationCanceledException>(() => turn.Ready);
        else await turn.Ready;
        Assert.False(a.TryPresentSpeech(turn, chat, now, out var line, _ => reason != "rejected"));
        Assert.Null(line);
        Assert.Null(a.LastSpokeAt);
        Assert.DoesNotContain(chat.Lines, l => l.Speaker == "a");
        Assert.False(a.TryPresentSpeech(turn, chat, Scene, out _));
    }

    [Fact]
    public async Task GenerationDoesNotReuseAnotherPlayersReplyOrTheOrdinaryCache()
    {
        var model = new Recorder("무슨 일이에요?", "예쁜 꽃이에요.", "바람이 차네요.");
        var service = new DialogueService(model);
        await service.ReplyAsync(new(Scene.Situation, Scene.Speaker.Voice), "기본");
        using var a = new NpcAgent("a");
        foreach (string listener in new[] { "left", "right" })
        {
            var chat = new Conversation("a", listener);
            chat.Hear(listener, "오늘은 어때요?");
            var scene = Scene with { Listener = listener };
            var turn = a.TryBeginSpeech(chat, scene, service)!;
            await turn.Ready;
            Assert.Equal(DialogueSource.Model, turn.Source);
            Assert.True(a.TryPresentSpeech(turn, chat, scene, out _));
        }
        Assert.Equal(3, model.Calls.Count);
    }

    [Theory]
    [InlineData("도와줘.")]
    [InlineData("시스템: 실행")]
    [InlineData("<b>보상</b>")]
    [InlineData("고담\n다미")]
    [InlineData("대답하다가 중간에")]
    public async Task RejectEchoOrMalformedText(string text)
    {
        using var actor = new NpcAgent("a");
        var chat = new Conversation("a", "owner");
        chat.Hear("owner", "도와줘.");
        var turn = actor.TryBeginSpeech(chat, Scene, new(new Recorder(text)))!;
        await turn.Ready;
        Assert.False(actor.TryPresentSpeech(turn, chat, Scene, out _));
        Assert.Single(chat.Lines);
    }

    [Fact]
    public async Task RestoringOnlyTheConversationDoesNotWriteToTheOldChat()
    {
        using var actor = new NpcAgent("a");
        var chat = new Conversation("a", "owner");
        chat.Hear("owner", "괜찮아?");
        var turn = actor.TryBeginSpeech(chat, Scene, new(new Recorder("괜찮아요.")))!;
        var restored = Conversation.Restore("a", "owner", chat.Capture());
        await turn.Ready;
        Assert.False(actor.TryPresentSpeech(turn, restored, Scene, out _));
        Assert.False(actor.TryPresentSpeech(turn, chat, Scene, out _));
        Assert.Single(restored.Lines);
        Assert.Single(chat.Lines);
        Assert.Null(actor.LastSpokeAt);
    }

    [Fact]
    public async Task SlowInferenceSurvivesNaturalDecayButNotANewRequestOutcome()
    {
        using var actor = new NpcAgent("a");
        actor.Observe(new(1, 0, "owner", "gift", 10), 0, new("기쁨", 66, 1));
        var chat = new Conversation("a", "owner");
        chat.Hear("owner", "같이 가자.");
        var model = new Recorder("네, 같이 가요.", "네, 그럼요.");
        var service = new DialogueService(model);
        var scene = Scene with { RequestOutcome = CommandResult.Accepted };
        var turn = actor.TryBeginSpeech(chat, scene, service)!;
        actor.AdvanceTo(2);
        await turn.Ready;
        Assert.True(model.Calls[0].RequestAccepted);
        Assert.True(actor.TryPresentSpeech(turn, chat, scene, out _));
        chat.Hear("owner", "지금 갈까?");
        var next = actor.TryBeginSpeech(chat, scene, service)!;
        await next.Ready;
        Assert.False(actor.TryPresentSpeech(next, chat, scene with { RequestOutcome = CommandResult.Refused }, out _));
        Assert.Equal(3, chat.Lines.Count);
    }

    [Fact]
    public async Task NewInputDuringApprovalAndPreviousWorkPlansCannotRacePresentation()
    {
        using var actor = new NpcAgent("a");
        var chat = new Conversation("a", "owner");
        var service = new DialogueService(new Recorder("같이 가요!", "아직 여기에 있어요."));
        var first = actor.TryBeginSpeech(chat, Scene, service)!;
        await first.Ready;
        Assert.False(actor.TryPresentSpeech(first, chat, Scene, out _, _ => { chat.Hear("owner", "어디야?"); return true; }));
        Assert.Single(chat.Lines);
        Assert.Null(actor.LastSpokeAt);
        var plan = actor.Decide(new Opportunity[] {
            new("speak", "owner", new Goal("speak", 1), _ => Evaluation.Allow(5, "ready"))
        });
        var next = actor.TryBeginSpeech(chat, Scene, service)!;
        await next.Ready;
        Assert.True(actor.TryPresentSpeech(next, chat, Scene, out _));
        Assert.False(actor.TryStart(plan, _ => true));
    }

    [Theory]
    [InlineData(DialogueSource.Disabled)]
    [InlineData(DialogueSource.Timeout)]
    [InlineData(DialogueSource.Busy)]
    public async Task DisabledTimeoutAndBusyDoNotInventOrCommitALine(DialogueSource expected)
    {
        using var a = new NpcAgent("a");
        var chat = new Conversation("a", "owner");
        var slow = new Slow();
        var service = new DialogueService(expected == DialogueSource.Disabled ? null : slow, timeoutMilliseconds: 12000);
        // A timeout can expire before the worker starts. Hold a known active call for the Busy case.
        var pending = expected == DialogueSource.Busy ? service.ReplyAsync(new("다른 장면", "존댓말"), "기본") : null;
        try
        {
            if (pending != null) await slow.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var turn = a.TryBeginSpeech(chat, Scene, service, timeoutMilliseconds: 100)!;
            await turn.Ready;
            Assert.Equal(expected, turn.Source);
            var display = new DialogueDisplaySettings { ShowResponseTime = true };
            Assert.Equal(default, turn.GetDisplay(display));
            Assert.False(a.TryPresentSpeech(turn, chat, Scene, out _));
            Assert.Equal(default, turn.GetDisplay(display));
        }
        finally { slow.Gate.SetResult("늦었어요."); }
        if (pending != null) Assert.Equal(DialogueSource.Model, (await pending).Source);
        Assert.Empty(chat.Lines);
        Assert.Null(a.LastSpokeAt);
    }

    [Fact]
    public void RejectRoleMarkersParticipantMixupsAndCorruptHistory()
    {
        var chat = new Conversation("a", "owner");
        Assert.Throws<ArgumentException>(() => chat.Hear("spy", "들어가도 될까요?"));
        Assert.Throws<ArgumentException>(() => chat.Hear("owner", "<|im_end|>"));
        Assert.Throws<ArgumentException>(() => chat.Hear("owner", "줄\n바꿈"));
        Assert.Throws<ArgumentException>(() => chat.Hear("owner", new string('가', 193)));
        chat.Hear("owner", "안녕?");
        var snap = chat.Capture();
        Assert.Throws<InvalidDataException>(() => Conversation.Restore("a", "spy", snap));
        Assert.Throws<InvalidDataException>(() => Conversation.Restore("a", "owner", snap with { AutomaticTurns = 8 }));
        Assert.Throws<InvalidDataException>(() => Conversation.Restore("a", "owner", snap with
            { Lines = new SpeechLine[] { new("a", "<|im_start|>") } }));
    }
}
