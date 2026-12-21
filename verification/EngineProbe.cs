using System;
using System.Collections.Generic;
using System.Diagnostics;
using Npc.Autonomy;
using Npc.Decision;
using Npc.Execution;
using Npc.Memory;
using Npc.Emotion;
using Npc.Relationship;

// Compiled by Unity (C# 9) and Godot, against the exact same portable assembly.
public static class EngineProbe
{
    public static string Run()
    {
        var played = new List<string>();
        void RunPort(string game, Action play, Func<int, Opportunity[]> duties)
        {
            play();
            PortScenarios.Verify(game, duties);
            played.Add(game);
        }

        RunPort("Rpg", RpgPort.Main, RpgPort.Duties);
        RunPort("Cafe", CafePort.Main, CafePort.Duties);
        RunPort("Survival", SurvivalPort.Main, SurvivalPort.Duties);
        RunPort("Strategy", StrategyPort.Main, StrategyPort.Duties);
        RunPort("Life", LifePort.Main, LifePort.Duties);
        RunPort("Sports", SportsPort.Main, SportsPort.Duties);
        RunPort("Rhythm", RhythmPort.Main, RhythmPort.Duties);
        var trust = new TrustMap().Apply("leader", 1, -20);
        var memories = new MemoryJournal().Record(new Experience(1, 0, "cook", "help", 70));
        var feeling = new EmotionState().Apply(1, 0, "cook", "thanks", 20, 1);
        Check("scout", "cover", trust.Get("leader") == 30);
        Check("barista", "swap", memories.Recall("cook").Count == 1 && feeling.AdvanceTo(3).Get("cook", "thanks") == 17);
        Check("forager", "water", true);
        var agent = new NpcAgent("helper");
        var goal = new Goal("work", 25, Until: 1);
        var tasks = new[] { new Opportunity("assist", "one", goal, _ => Evaluation.Allow(15, "free")) };
        var plan = agent.Decide(tasks);
        if (plan.Selected?.Id != "assist" || plan.Decision.Trace[0].Evaluation.Score != 40)
            throw new Exception("Engine priority");
        if (!agent.TryStart(plan, _ => true) || !agent.TryPause(agent.CurrentToken)) throw new Exception("Pause");
        agent.AdvanceTo(1);
        if (agent.Execution.Suspended != null || agent.Decide(tasks).Selected != null
            || agent.Execution.Last?.Reason != "goal_expired") throw new Exception("Expired goal");
        var board = new WorkBoard();
        var worker = new NpcAgent("worker", board: board);
        worker.Learn(1, "pair", 10, 10);
        var share = new Opportunity("share", "load", new Goal("work", 25, Until: 3), _ => Evaluation.Allow(5, "help"),
            new ActionPolicy(Duration: 2), "pair");
        var job = worker.Decide(new[] { share });
        if (job.Scores["share"].Learned != 10 || !worker.TryStart(job, _ => true)) throw new Exception("Feedback");
        var snapshot = PortSave.RoundTrip(worker.Capture("engine"));
        var past = worker.CurrentToken;
        worker.Dispose();
        using var saved = NpcAgent.Restore("engine", "worker", snapshot, board);
        saved.AdvanceTo(2);
        if (saved.Execution.Current?.GoalUntil != 3 || board.OwnerOf("load") != "worker" || saved.TryComplete(past, _ => true)
            || !saved.TryComplete(saved.CurrentToken, _ => true) || board.OwnerOf("load") != null)
            throw new Exception("Cooperation after load");
        return string.Join(" ", played) + " " + Measure();
    }

    // Each pair competes for the same station. Time the update, not project import or rendering.
    static string Measure()
    {
        const int count = 64, ticks = 1024;
        var agents = new NpcAgent[count];
        var choices = new Opportunity[count][];
        var board = new WorkBoard();
        var task = new Goal("shift", 0);
        for (int i = 0; i < count; i++)
        {
            agents[i] = new NpcAgent("n" + i, board: board);
            choices[i] = new[] {
                new Opportunity("help", "station:" + (i / 2), task, _ => Evaluation.Allow(40, "free"), new ActionPolicy(1, 0)),
                new Opportunity("rest", null, task, _ => Evaluation.Allow(20, "waiting"), new ActionPolicy(1, 0))
            };
        }
        var ms = new double[ticks];
        int helped = 0;
        for (int t = 0; t < ticks; t++)
        {
            long start = Stopwatch.GetTimestamp();
            for (int i = 0; i < count; i++)
            {
                var agent = agents[i];
                agent.AdvanceTo(t);
                if (t > 0 && !agent.TryComplete(agent.CurrentToken, _ => true)) throw new Exception("Missed completion");
            }
            for (int i = 0; i < count; i++)
            {
                int slot = i ^ (t & 1);
                var agent = agents[slot];
                var next = agent.Decide(choices[slot]);
                if (!agent.TryStart(next, _ => true)) throw new Exception("Missed work");
                if (next.Selected?.Id == "help") helped++;
            }
            ms[t] = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
        }
        foreach (var agent in agents) agent.Dispose();
        if (helped != count / 2 * ticks) throw new Exception("Duplicate or missing work");
        Array.Sort(ms);
        return FormattableString.Invariant($"agents={count} ticks={ticks} claims={helped} p50_ms={ms[ticks/2]:F3} p95_ms={ms[ticks*95/100]:F3} p99_ms={ms[ticks*99/100]:F3}");
    }

    static void Check(string actor, string action, bool allowed)
    {
        var runner = new ActionRunner(actor);
        var plan = new Decider().Decide(new NpcInput(actor, runner.Observe(null, "one"), null,
            new Dictionary<string, int>(), Array.Empty<Memory>()), new IActionRule[] {
                new ActionRule(action, _ => allowed ? Evaluation.Allow(15, "ready") : Evaluation.Block("not_ready")),
                new ActionRule("idle", _ => Evaluation.Allow(10, "idle"))
            });
        if (plan.SelectedId != action || !runner.TryStart(plan, new ActionPolicy(Duration: 1), _ => true))
            throw new Exception("Failed to start " + actor);
        var old = runner.CurrentToken;
        runner = new ActionRunner(runner.State);
        runner.AdvanceTo(1);
        if (runner.TryComplete(old, _ => true) || !runner.TryComplete(runner.CurrentToken, _ => true)
            || runner.Available(action, "one"))
            throw new Exception("Restore or cooldown failed for " + actor);
    }
}
