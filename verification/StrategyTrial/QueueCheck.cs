using Npc.Autonomy;
using Npc.LocalLlm;

internal static class QueueCheck
{
    private sealed class ObservedLine(IDialogueModel? model = null) : IDialogueModel
    {
        public readonly TaskCompletionSource<Task<string?>> Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource<string?> Line = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<string?> GenerateAsync(DialoguePrompt prompt, CancellationToken token)
        {
            var pending = model?.GenerateAsync(prompt, token) ?? Line.Task.WaitAsync(token);
            Started.SetResult(pending);
            return pending;
        }
    }

    public static async Task<int> Run(string folder, int? port = null)
    {
        var sample = Case.Load(Path.Combine(folder, "genres.json"));
        var greenhouse = Case.Load(Path.Combine(folder, "limits.json")).Single(c => c.Goal == "open");
        if (sample.Select(c => c.Name).Distinct().Count() != 7) return 2;
        var held = new ObservedLine();
        var dialogue = new DialogueService(held, timeoutMilliseconds: 12000);
        var line = dialogue.ReplyAsync(new("인사", "반말"), "기본");
        try
        {
            await held.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await Verify(sample, 64, dialogue, true);
            var exhaustive = greenhouse with { Aim = greenhouse.Aim with { FocusSearch = false } };
            await Verify([exhaustive], 64, dialogue, false, "exhaustive");
            await Verify([exhaustive], 128, dialogue, true, "exhaustive");
            await Verify([greenhouse], 1, dialogue, false);
            await Verify([greenhouse], 64, dialogue, true);
            await Verify([greenhouse], 128, dialogue, true);
            if (line.IsCompleted) return 1;
        }
        finally { held.Line.TrySetResult("반가워!"); }
        if ((await line).Source != DialogueSource.Model) return 1;
        if (port == null) return 0;

        using var model = new LlamaCppModel(port.Value);
        var live = new ObservedLine(model);
        var service = new DialogueService(live);
        using var speaker = new NpcAgent("guest");
        var chat = new Conversation(speaker.Id, "player");
        chat.Hear("player", "지금 무엇을 마시고 계세요?");
        var scene = new SpeechScene(new("연우", "호기심 많은 여행자", "짧고 자연스러운 존댓말"),
            "player", "민호", "비 오는 저녁 여관 창가에서 따뜻한 보리차를 마시고 있다");
        var turn = speaker.TryBeginSpeech(chat, scene, service) ?? throw new Exception("Dialogue not started");
        var pending = await live.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Verify(sample, 64, service, true, "live");
        bool overlapped = !pending.IsCompleted;
        await turn.Ready;
        bool clue = speaker.TryPresentSpeech(turn, chat, scene, out var answer) && turn.Source == DialogueSource.Model &&
            answer!.Text.Contains("보리차", StringComparison.Ordinal);
        Console.WriteLine($"QUEUE_SPEECH overlap={overlapped} clue={clue} source={turn.Source}");
        return overlapped && clue ? 0 : 1;
    }

    private static async Task Verify(Case[] games, int limit, DialogueService dialogue, bool expected, string held = "mock")
    {
        using var queue = new CpuStrategyQueue(maxStates: limit);
        using var shared = new StrategyAdvisor(dialogue: dialogue, planWhenDeferred: true);
        var scenes = games.Select((item, i) => new Scene(item, false, "actor" + i)).ToArray();
        var cast = scenes.Select(s => s.NewAgent()).ToArray();
        try
        {
            foreach (var (scene, npc) in scenes.Zip(cast))
            {
                if (scene.Ask(npc, scene.Regular, shared, spareTime: false).Request != null ||
                    !queue.TryEnqueue(npc, () => scene.Inspect(npc))) throw new Exception("Unexpected admission");
            }
            int completed = 0;
            for (int i = 0; i < cast.Length; i++)
            {
                var request = queue.Step(i, spareCpu: true) ?? throw new Exception("Starved " + i);
                await request.Ready.WaitAsync(TimeSpan.FromSeconds(5));
                if (!SpinWait.SpinUntil(() => !queue.IsBusy, 5000) || !request.FromPlanner ||
                    request.Problem.NpcId != cast[i].Id || queue.Step(i, true) != null) throw new Exception("Order or budget");
                var run = Follower.Run(new World(scenes[i]), cast[i], request, Control.Live);
                if (run is not { Sound: true } || run.Success != expected ||
                    !expected && (request.SearchFailure != StrategySearchFailure.BudgetExhausted || run.World.Events != 0))
                    throw new Exception($"Unexpected {scenes[i].Name} {request.Outcome} {request.SearchFailure}");
                if (run.Success) completed++;
            }
            Console.WriteLine($"QUEUE_PASS held={held} actors={cast.Length} limit={limit} confirmed={completed} shared=0");
        }
        finally { foreach (var npc in cast) npc.Dispose(); }
    }
}
