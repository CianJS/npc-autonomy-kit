using System.Diagnostics;
using System.Text.Json;
using Npc.Autonomy;
using Npc.Decision;
using Npc.Execution;
using Npc.Memory;

if (args is ["--social"])
{
    SocialLoad.Run();
    return;
}

int actors = args.Length > 0 ? int.Parse(args[0]) : 128;
int ticks = args.Length > 1 ? int.Parse(args[1]) : 8192;
if (actors < 2 || ticks < 256) throw new ArgumentException("Use at least 2 actors and 256 ticks");
var baseline = new List<byte[]>();
Simulate(8, 512, false, trace: baseline);
Simulate(8, 512, true, trace: baseline);
#if LOCAL_DIALOGUE
using var load = new DialogueLoad(int.Parse(args[2]), args.Contains("--conversation"));
Simulate(actors, ticks, true, report: true, update: load.Tick);
load.Verify();
#else
if (args.Length > 2) throw new ArgumentException("Build with -p:WithDialogue=true to run live dialogue.");
Simulate(actors, ticks, true, report: true);
#endif

static void Simulate(int count, int steps, bool save, bool report = false, List<byte[]>? trace = null,
    Action? update = null)
{
    var board = new WorkBoard();
    var crew = Enumerable.Range(0, count).Select(i => new NpcAgent("npc-" + i, board: board)).ToArray();
    var options = new Opportunity[count][];
    var urgent = new Opportunity[count][];
    string[] duties = ["treat", "serve", "collect", "defend", "tend"];
    for (int i = 0; i < count; i++)
    {
        var duty = duties[i % duties.Length];
        var target = "station-" + (i / 2);
        options[i] = [
            new(duty, target, new Goal("work", 15), _ => Evaluation.Allow(55, "team"), new(2, 2, 1, 2), duty),
            new("inspect", "plot-" + i, new Goal("routine", 0), _ => Evaluation.Allow(40, "own"), new(1, 2)),
            new("rest", null, new Goal("recover", 0), _ => Evaluation.Allow(25, "free"), new(1, 1))
        ];
        urgent[i] = [.. options[i],
            new("warn", null, new Goal("urgent", 100), _ => Evaluation.Allow(100, "alarm"), new(1, 0))];
        crew[i].Observe(new Experience(1, 0, "ally", "help", 25, Lifetime: 100), 1, new("thanks", 40, 1));
    }

    var targets = options.SelectMany(x => x).Select(x => x.TargetId).OfType<string>().Distinct().ToArray();
    void NoLeaks()
    {
        foreach (string target in targets)
            if (board.OwnerOf(target) != null) throw new Exception("Leaked reservation");
    }
    var times = new double[steps];
    long completed = 0, failed = 0, pauses = 0, decisions = 0, restored = 0, switches = 0, resumed = 0;
    double restoreMs = 0;
    long before = GC.GetTotalAllocatedBytes(true);
    var timer = Stopwatch.StartNew();
    for (int step = 1; step <= steps; step++)
    {
        var start = Stopwatch.GetTimestamp();
        update?.Invoke();
        for (int i = 0; i < count; i++)
        {
            var n = crew[i];
            int phase = i + step;
            n.AdvanceTo(step);
            if (n.Execution.Current is { } job)
            {
                var token = n.CurrentToken;
                if (job.TargetId != null && job.Phase != ActionPhase.RetryWait && board.OwnerOf(job.TargetId) != n.Id)
                    throw new Exception("Lost reservation");
                if (job.Phase == ActionPhase.RetryWait)
                {
                    if (job.RetryIn == 0 && !n.TryRetry(token, _ => true)) n.TryCancel(token);
                }
                else if (phase % 113 == 0) { n.Stop("scene"); }
                else if (phase % 71 == 0 && n.TryPause(token)) pauses++;
                else if (phase % 43 == 0 && n.TryFail(token, "blocked")) failed++;
                else if (job.Remaining == 0)
                {
                    bool exists = phase % 37 != 0;
                    if (n.TryComplete(token, _ => exists) != exists || n.TryComplete(token, _ => true))
                        throw new Exception("Repeated or missing effect");
                    if (exists)
                    {
                        completed++;
                        if (phase % 17 == 0) n.Learn(n.Journal.LastId + 1, duties[i % duties.Length], 6, 128);
                    }
                    else failed++;
                }
            }
            if (phase % 13 == 0 && n.Execution.Current is { Phase: ActionPhase.Running, Remaining: > 0 } &&
                n.Execution.Suspended == null)
            {
                var old = n.CurrentToken;
                if (n.Pursue(urgent[i], _ => true).Step != PursuitStep.Interrupted ||
                    n.TryCancel(old)) throw new Exception("Interrupted action still active");
                switches++;
                decisions++;
            }
            if (n.Execution.Current == null && n.Execution.Suspended != null && phase % 2 == 0)
            {
                if (n.Pursue(options[i], _ => true).Step == PursuitStep.Resumed) resumed++;
                decisions++;
            }
            else if (n.Execution.Current == null && n.Execution.Suspended != null && phase % 3 != 0)
            {
                var token = n.SuspendedToken;
                if (!n.TryResume(token, _ => true)) n.TryCancel(token);
            }
            if (n.Execution.Current == null)
            {
                var plan = n.Decide(options[i]);
                decisions++;
                if (plan.Selected != null && !n.TryStart(plan, _ => true)) throw new Exception("Uncontested start lost");
            }
            if (n.Journal.History.Count > 64 || n.Execution.Cooldowns.Count > options[i].Length)
                throw new Exception("Unbounded state");
        }
        times[step-1] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        if (save && step % 128 == 0)
        {
            var checkpoint = Stopwatch.GetTimestamp();
            var states = JsonSerializer.SerializeToUtf8Bytes(crew.Select(n => n.Capture("soak")).ToArray());
            var loaded = JsonSerializer.Deserialize<AgentSnapshot[]>(states)!;
            var fresh = new WorkBoard();
            for (int i = 0; i < count; i++)
            {
                var old = crew[i];
                var copy = NpcAgent.Restore("soak", old.Id, loaded[i], fresh);
                if (copy.TryComplete(old.CurrentToken, _ => true) || copy.TryCancel(old.SuspendedToken))
                    throw new Exception("Stale callback after load");
                old.Dispose();
                crew[i] = copy;
                restored++;
            }
            NoLeaks();
            board = fresh;
            restoreMs += Stopwatch.GetElapsedTime(checkpoint).TotalMilliseconds;
        }
        if (trace != null)
        {
            var frame = JsonSerializer.SerializeToUtf8Bytes(crew.Select(n => n.Capture("soak")).ToArray());
            if (!save) trace.Add(frame);
            else if (!frame.AsSpan().SequenceEqual(trace[step - 1]))
                throw new Exception($"Restored state differs from uninterrupted run at tick {step}");
        }
    }
    timer.Stop();
    var bytes = GC.GetTotalAllocatedBytes(true) - before;
    foreach (var n in crew) n.Dispose();
    NoLeaks();
    if (trace != null && (switches == 0 || resumed == 0)) throw new Exception("No automatic switching exercised");
    if (report)
    {
        Array.Sort(times);
        Console.WriteLine(FormattableString.Invariant($"SOAK_PASS runtime={Environment.Version} agents={count} ticks={steps} updates={(long)count * steps} decisions={decisions} completed={completed} failuresInjected={failed} paused={pauses} switched={switches} resumed={resumed} restored={restored}"));
        Console.WriteLine(FormattableString.Invariant($"total_s={timer.Elapsed.TotalSeconds:F3} save_ms={restoreMs:F1} tick_p50_ms={times[steps/2]:F3} tick_p95_ms={times[steps*95/100]:F3} tick_p99_ms={times[steps*99/100]:F3} allocated_B_per_update={bytes / ((long)count * steps)}"));
    }
}
