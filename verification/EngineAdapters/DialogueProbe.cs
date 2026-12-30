using System.Text.Json;
using Npc.Autonomy;
using Npc.Engine;
using Npc.Memory;

internal static class DialogueProbe
{
    private sealed class Model : IDialogueModel
    {
        public string? Prompt;
        public readonly TaskCompletionSource<string?> Reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<string?> GenerateAsync(DialoguePrompt prompt, CancellationToken token)
        {
            Prompt = string.Join("\n", prompt.Messages!.Select(message => message.Content));
            Started.TrySetResult();
            return Reply.Task.WaitAsync(token);
        }
    }

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception("Actor speech: " + message);
    }

    private static async Task Wait(ActorSpeech speech)
    {
        using var timeout = new CancellationTokenSource(5000);
        while (!speech.Ready) await Task.Delay(1, timeout.Token);
    }

    public static async Task Run()
    {
        ActorConfig Profile(string id) => new() {
            Id = id, DisplayName = "민", Personality = "상냥한 정원사", Voice = "짧은 존댓말",
            Influences = [new() { Kind = "기쁨", IsEmotion = true, Points = 50 }],
            Actions = [new() { Id = "water", Priority = 30 }, new() { Id = "help", Partner = "guest", Priority = 15 }]
        };
        static string? Describe(Experience e) => e.Kind == "seed" ? "해바라기 씨앗을 받았다" : null;
        var profile = Profile("one");
        using var original = new EngineAgent(profile);
        using var other = new EngineAgent(Profile("two"));
        Require(original.ObserveInteraction(1, "guest", "seed", 0, "기쁨", 90, memoryKey:"gift") &&
            !original.ObserveInteraction(1, "guest", "seed", 50, "기쁨", 90), "event deduplication");
        Require(!original.ObserveInteraction(2, "stranger", "seed", 50, memoryKey:"gift") &&
            original.LastEventId == 1 && original.Speech.Context("stranger", Describe).Trust == 50,
            "conflicting long-term memory key changed state");
        Require(original.Step(1) && original.ActionId == "help" && other.Step(1) && other.ActionId == "water",
            "emotional influence or character isolation");
        Require(other.Speech.Context("guest", Describe).Memory == null &&
            original.Speech.Context("guest").Memory == null && original.Speech.Context("stranger", Describe).Emotion == null,
            "unapproved or third-party memory");
        var save = JsonSerializer.Deserialize<ActorSave>(JsonSerializer.Serialize(original.Capture()))!;
        using var loaded = new EngineAgent(profile, save:save);
        var speech = loaded.Speech;
        var context = speech.Context("guest", Describe);
        Require(context.Memory != null && context.Emotion == "기쁨" && loaded.ActionId == "help" &&
            context.Profile == new SpeechProfile("민", "상냥한 정원사", "짧은 존댓말"), "identity and memory restore");
        var chat = new Conversation(loaded.Id, "guest");
        var scene = new SpeechScene(speech.Profile, "guest", "강", "마당에서 손님과 일하는 중");
        var model = new Model();
        var service = new DialogueService(model);
        Require(!speech.TryBegin(chat, scene, service), "working without opt-in");
        scene = scene with { WhileWorking = true };
        Require(!speech.TryBegin(chat, scene with { Speaker = new("위조", "다름", "반말") }, service), "wrong speaker");
        Require(speech.TryBegin(chat, scene, service, Describe) && !speech.TryBegin(chat, scene, service), "begin once");
        await model.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var display = new DialogueDisplaySettings();
        Require(speech.GetDisplay(display).Indicator == ModelIndicator.Generating &&
            model.Prompt!.Contains(context.Memory!) && model.Prompt.Contains("기쁨") && model.Prompt.Contains("정원사"),
            "model did not receive same character");
        model.Reply.SetResult("오늘은 제가 도와드릴게요.");
        await Wait(speech);
        Require(speech.TryPresent(scene, out var line) && line!.Text == "오늘은 제가 도와드릴게요." &&
            !speech.TryPresent(scene, out _) && chat.Lines.Count == 1 && loaded.ActionId == "help", "present once");
        display.ShowModelIndicator = false;
        display.ShowResponseTime = true;
        Require(speech.GetDisplay(display) is { Indicator: ModelIndicator.Hidden, ResponseMilliseconds: not null }, "display settings");

        var stale = new Conversation(loaded.Id, "guest");
        Require(speech.TryBegin(stale, scene, service, Describe), "begin stale response");
        await Wait(speech);
        Require(loaded.Observe(2, "guest", 40) && !speech.TryPresent(scene, out _) && stale.Lines.Count == 0,
            "relationship changed while waiting");
        var delayed = new Model();
        Require(speech.TryBegin(stale, scene, new DialogueService(delayed)), "begin before interrupt");
        await delayed.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Require(loaded.Cancel(loaded.Ticket) && !speech.Pending && !speech.TryPresent(scene, out _) &&
            speech.GetDisplay(display) == default, "interrupted line");
        var quiet = Profile("quiet");
        quiet.RecordInteractions = false;
        quiet.LearnFromResults = false;
        using var off = new EngineAgent(quiet);
        Require(!off.Observe(1, "guest", 50) && off.Step(1) && off.Finish(off.Ticket, true, 80) &&
            off.Capture().Agent.Lessons?.Count is null or 0, "per-actor opt out");
        using var speaker = new EngineAgent(new ActorConfig { Id = "host", EnableActions = false, RecordEmotions = false });
        Require(speaker.Step(1) && speaker.Ticket == 0 && speaker.ObserveInteraction(1, "guest", "gift", 10, "기쁨", 90) &&
            speaker.Speech.Context("guest") is { Emotion: null, Trust: 60 }, "dialogue only");
        var exchange = speaker.Speech;
        var lobby = new SpeechScene(exchange.Profile, "guest", "손님", "여관 앞");
        var hidden = new Model();
        Require(exchange.Request(lobby, "공개하지 않은 이야기", new DialogueService(hidden)), "start cancelled entry");
        await hidden.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        exchange.CancelPending();
        var accepted = new Model();
        Require(exchange.Request(lobby, "안녕하세요?", new DialogueService(accepted)), "restart after cancellation");
        await accepted.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Require(accepted.Prompt!.Contains("안녕하세요?") && !accepted.Prompt.Contains("공개하지 않은 이야기"),
            "unpresented history");
        accepted.Reply.SetResult("반갑습니다.");
        await Wait(exchange);
        Require(exchange.TryPresent(lobby, out _), "simple exchange");
        var next = new Model();
        Require(exchange.Request(lobby, "좋은 방이 있나요?", new DialogueService(next)), "follow-up question");
        await next.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Require(next.Prompt!.Contains("반갑습니다."), "accepted reply not retained");
        speaker.EndConversation();
        Require(!exchange.Pending && exchange.Turn == null, "end");
        Console.WriteLine("ACTOR_SPEECH_PASS shared=true isolated=true stale=0 restored=true offline=true");
    }
}
