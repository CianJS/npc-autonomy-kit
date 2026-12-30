using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Npc.Engine;

internal static class CrowdProbe
{
    public static void Run()
    {
        const int population = 128, frames = 512, warmup = 64;
        foreach (int open in new[] { 0, 2, 8 })
        {
            var crowd = Enumerable.Range(0, population).Select(i => new EngineAgent(new ActorConfig
            {
                Id = "npc" + i, Need = "rest", RisePerTick = 1,
                Actions = Enumerable.Range(0, 8).Select(j => new ActionConfig
                {
                    Id = "task" + j, Available = j < open, Priority = 10 - j, Cooldown = 0,
                    Relief = j == 1 ? 40 : 0
                }).ToArray()
            })).ToArray();
            var time = new double[frames];
            var choices = new byte[frames * population];
            long bytes = 0;
            int completed = 0;
            for (int tick = 0; tick < warmup + frames; tick++)
            {
                var allocated = GC.GetAllocatedBytesForCurrentThread();
                long start = Stopwatch.GetTimestamp();
                for (int i = 0; i < crowd.Length; i++)
                {
                    var actor = crowd[i];
                    if (open == 2 && (tick + i) % 32 == 0) actor.SetAvailable("task0", (tick + i) % 64 == 0);
                    if (!actor.Step(tick) || actor.Tick != tick || (actor.Ticket != 0) != (open != 0))
                        throw new Exception("Missing tick or job");
                    if (tick >= warmup) choices[(tick - warmup) * population + i] = (byte)(actor.ActionIndex + 1);
                    if (actor.Ticket == 0) continue;
                    if (!actor.Finish(actor.Ticket, true)) throw new Exception("Completion lost");
                    if (tick >= warmup) completed++;
                }
                if (tick < warmup) continue;
                time[tick - warmup] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                bytes += GC.GetAllocatedBytesForCurrentThread() - allocated;
            }
            Array.Sort(time);
            var states = JsonSerializer.SerializeToUtf8Bytes(crowd.Select(a => a.Capture()));
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                population, frames, open, completed, p50 = time[frames / 2 - 1], p95 = time[(int)Math.Ceiling(frames * .95) - 1],
                bytesPerFrame = bytes / frames, actions = Convert.ToHexString(SHA256.HashData(choices)),
                saves = Convert.ToHexString(SHA256.HashData(states))
            }));
            foreach (var npc in crowd) npc.Dispose();
        }
    }
}
