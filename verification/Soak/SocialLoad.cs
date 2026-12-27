using System.Diagnostics;
using System.Text.Json;
using Npc.Autonomy;
using Npc.Memory;

internal static class SocialLoad
{
    private const int Count = 128, Day = 86400, Budget = 8;

    public static void Run()
    {
        var actors = Enumerable.Range(0, Count).Select(i => new NpcAgent($"npc-{i:D3}")).ToArray();
        var incident = new Experience(1, 0, "host", "performance", 30, Perception: PerceptionType.Witness);
        var options = new[] { new Reaction("cheer", 10, true) };
        var model = new Counter();
        using var audience = new ReactionScene(1);
        var wakes = new WakeSchedule();
        foreach (var actor in actors)
        {
            actor.Observe(incident);
            if (audience.Consider(actor, options) == null) throw new Exception("Missed reaction.");
            wakes.Schedule(actor.Id, Day / 4);
        }
        var first = audience.NextSpeaker(0) ?? throw new Exception("No speaker.");
        var chat = new Conversation(first.Agent.Id, "host");
        var scene = new SpeechScene(new("봄", "밝은 성격", "존댓말"), "host", "주인", "공연 중");
        var turn = audience.TryBeginSpeech(0, first, chat, scene, new DialogueService(model))!;
        turn.Ready.GetAwaiter().GetResult();
        if (!first.Agent.TryPresentSpeech(turn, chat, scene, out _) || audience.NextSpeaker(10) != null ||
            model.Calls != 1) throw new Exception("Speech budget exceeded.");
        foreach (var actor in actors) actor.Dispose();

        var saved = wakes.Capture();
        var reference = new List<WakeUp>();
        void Visit(WakeUp wake)
        {
            reference.Add(wake);
            if (wake.Tick < 3 * Day / 4) wakes.Schedule(wake.AgentId, wake.Tick + Day / 4);
        }
        Action<WakeUp> visit = Visit;
        // Warm up the idle path before sampling this thread's managed allocations.
        for (int i = 0; i < 1024; i++) wakes.AdvanceTo(0, Budget, visit);
        var start = Stopwatch.GetTimestamp();
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        for (int tick = 1; tick < Day / 4; tick++) wakes.AdvanceTo(tick, Budget, visit);
        long idleBytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
        var idle = Stopwatch.GetElapsedTime(start);
        if (reference.Count != 0) throw new Exception("Early wake-up.");
        for (int tick = Day / 4; tick <= Day; tick++) wakes.AdvanceTo(tick, Count, visit);
        if (reference.Count != Count * 3) throw new Exception("Missed wake-up.");

        wakes = WakeSchedule.Restore(saved);
        var expected = reference.ToArray();
        reference.Clear();
        int batches = 0, maximum = 0;
        do
        {
            int delivered = wakes.AdvanceTo(Day, Budget, visit);
            if (delivered is <= 0 or > Budget) throw new Exception("Invalid batch size.");
            maximum = Math.Max(maximum, delivered);
            if (++batches == 1)
            {
                var json = JsonSerializer.Serialize(wakes.Capture());
                wakes = WakeSchedule.Restore(JsonSerializer.Deserialize<WakeScheduleSnapshot>(json)!);
            }
        } while (wakes.Count != 0);
        if (!expected.SequenceEqual(reference) || wakes.Tick != Day) throw new Exception("Catch-up changed event order.");
        Console.WriteLine($"SOCIAL_LOAD_PASS actors={Count} ticks={Day} callbacks={reference.Count} batches={batches} " +
            $"max_batch={maximum} idle_ticks={Day / 4 - 1} idle_bytes={idleBytes} idle_ms={idle.TotalMilliseconds:F3} " +
            $"model=probe calls={model.Calls} restored=1");
    }

    private sealed class Counter : IDialogueModel
    {
        public int Calls { get; private set; }
        public Task<string?> GenerateAsync(DialoguePrompt prompt, CancellationToken token)
        {
            Calls++;
            return Task.FromResult<string?>("멋져요!");
        }
    }
}
