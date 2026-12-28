using System;
using System.Collections.Generic;
using Npc.Autonomy;
using Npc.Decision;
using Npc.Execution;

public static class SurvivalPort
{
    public static Opportunity[] Duties(int pressure) => new Opportunity[]
    {
        new("repair-tent", "shelter", new Goal("shelter", 0), _ => Evaluation.Allow(45, "worn shelter"),
            new Npc.Execution.ActionPolicy(Duration: 3), ExperienceKey: "repair-tent"),
        new("filter-water", "pump", new Goal("water", 10), _ => pressure >= 51
            ? Evaluation.Allow(pressure, "low water") : Evaluation.Block("water available"),
            new Npc.Execution.ActionPolicy(Duration: 1), ExperienceKey: "filter-water")
    };

    public static void Main()
    {
        var scout = new ActionRunner("forager");
        int water = 0;
        var thirsty = new NpcInput("forager", scout.Observe(null, "spring"), null,
            new Dictionary<string, int> { ["thirst"] = 95 }, Array.Empty<Memory>());
        var collect = new Decider().Decide(thirsty, new IActionRule[] {
            new ActionRule("water", s => Evaluation.Allow(s.Facts["thirst"], "thirst")),
            new ActionRule("shelter", _ => Evaluation.Allow(80, "storm"))
        });
        if (collect.SelectedId != "water" || !scout.TryStart(collect, new(Duration: 3), _ => true))
            throw new Exception("Survival: expected water");
        var old = scout.CurrentToken;
        scout.AdvanceTo(1);
        scout = new ActionRunner(scout.State);
        scout.AdvanceTo(3);
        foreach (var token in new[] { old, scout.CurrentToken, scout.CurrentToken })
            if (scout.TryComplete(token, _ => true)) water++;
        if (water != 1) throw new Exception("Survival: duplicate effect");
        Console.WriteLine("Survival: filled one canteen after loading");

        var survivor = new NpcAgent("survivor");
        Opportunity[] tasks = {
            new("drink", "well", new Goal("survival", 100), s => s.Facts["safe"] > 0
                ? Evaluation.Allow(90, "thirsty") : Evaluation.Refuse("contaminated")),
            new("filter", "pump", new Goal("clean", 5), _ => Evaluation.Allow(30, "purify"))
        };
        var safe = survivor.Decide(tasks, new Dictionary<string, int> { ["safe"] = 0 }, "drink");
        if (safe.Decision.Command != CommandResult.Refused || safe.Selected?.Id != "filter"
            || !survivor.TryStart(safe, a => a.Order.TargetId == "well" && a.TargetId == "pump"))
            throw new Exception("Unsafe choice");
        survivor.TryComplete(survivor.CurrentToken, _ => true);

        var camp = new WorkBoard();
        using var first = new NpcAgent("first", board: camp);
        using var partner = new NpcAgent("partner", board: camp);
        var danger = new Dictionary<string, int> { ["safe"] = 0 };
        if (!first.TryStart(first.Decide(tasks, danger), _ => true)
            || partner.Decide(tasks, danger).Selected != null) throw new Exception("Survival: pump stolen");
        first.Stop();
        if (!partner.TryStart(partner.Decide(tasks, danger), _ => true)) throw new Exception("Pump not released");

        var finder = new NpcAgent("finder");
        var path = new Goal("route", 0);
        Opportunity[] routes = {
            new("short", "cliff", path, _ => Evaluation.Allow(80, "short"), ExperienceKey: "landslide", PreferenceKey: "climb"),
            new("long", "trail", path, _ => Evaluation.Allow(70, "sheltered"))
        };
        finder.Learn(1, "landslide", -18, 12);
        finder.Remember("cliff", new(2, 0, "scout", "rockfall", 90));
        using var careful = new NpcAgent("careful", preferences: new Dictionary<string, int> { ["climb"] = -15 });
        if (careful.Decide(routes).Selected?.Id != "long")
            throw new Exception("Survival: risk preference ignored");
        if (finder.Decide(routes).Selected?.Id != "long") throw new Exception("Forgot hazard");
        finder.AdvanceTo(12);
        if (finder.Decide(routes).Selected?.Id != "short") throw new Exception("Permanent penalty");
        if (finder.Recollections["cliff"].Latest.Kind != "rockfall" || !finder.Forget("cliff"))
            throw new Exception("Lost sighting when penalty expired");
        Console.WriteLine("Survival: temporary hazard changed the route");
        StormNight.Verify();
    }
}

#nullable enable
// A storm is coming and the tent has no roof. The camper plans the repair, gets cold, and hears a stranger outside.
// The player may forbid going out. The game only writes the Camp.
public static class StormNight
{
    private const int Storm = 12;

    private sealed class Camp : INpcWorld
    {
        // The only things that differ between two runs.
        public bool PlayerSaysYes = true, Hears = true, Gust;
        public int Cry = 75, WreckGoneAt = -1;

        public int Roof, Saved, Finished, Refused;
        public bool Soaked;
        public readonly List<string> Ledger = new List<string>();
        public NpcDriver Driver;
        private int tick, wood, cloth;
        private bool stranger, wreck = true;
        private readonly HashSet<Guid> over = new HashSet<Guid>();

        public Camp() => Driver = new NpcDriver(new NpcAgent("camper", new[] { new Need("warmth", Level: 15, Rise: 5) }), this);

        public void Next(int now)
        {
            tick = now;
            var npc = Driver.Agent;
            npc.AdvanceTo(now);
            if (now == 2)
            {
                stranger = true;
                if (Hears) npc.Observe(new Npc.Memory.Experience(1, now, "stranger", "cry", Cry, Perception: Npc.Memory.PerceptionType.Witness));
            }
            if (now == WreckGoneAt) wreck = false;
            if (now == Storm) Soaked = Roof == 0;
            var before = npc.CurrentToken;
            if (npc.Execution.Current is { Phase: ActionPhase.AwaitingConsent })
            {
                if (PlayerSaysYes ? !Driver.TryApprove(before) : !npc.TryCancel(before, "too dangerous")) throw new Exception("Storm: the answer got lost");
            }
            if (Gust && npc.Execution.Current is { ActionId: "patch", Remaining: 0, Phase: ActionPhase.Running })
            {
                Gust = false;
                if (!Driver.TryFail(before, "gust") || Roof != 0) throw new Exception("Storm: a torn sheet became a roof");
            }
            Driver.Step(now);
            if (before != Guid.Empty && before != npc.CurrentToken) over.Add(before);
            foreach (var token in over)
            {
                if (Driver.TryFinish(token) || Driver.TryApprove(token) || Driver.TryFail(token, "again")) throw new Exception("Storm: an old token worked");
                Refused++;
            }
        }

        public IReadOnlyList<Opportunity> Options(NpcAgent npc)
        {
            Opportunity Job(string id, int ticks, bool open, int score) => new Opportunity(id, id, new Goal("camp", 0),
                _ => open ? Evaluation.Allow(score, "open") : Evaluation.Block("closed"), new ActionPolicy(ticks, Cooldown: 0));
            var roof = new Goal("roof", 0) { Aim = new Aim(new[] { new FactRange("roof") }) };
            Opportunity Step(string id, int ticks, bool open, FactRange[] needs, FactChange change) =>
                Job(id, ticks, open, 50) with { Goal = roof, Step = new PlanStep(needs, new[] { change }, ticks) };
            return new[]
            {
                Step("cut-wood", 1, true, Array.Empty<FactRange>(), new FactChange("wood", 1)),
                Step("take-cloth", 2, wreck, Array.Empty<FactRange>(), new FactChange("cloth", 1)),
                Step("weave-reeds", 3, true, Array.Empty<FactRange>(), new FactChange("cloth", 1)),
                Step("patch", 2, true, new[] { new FactRange("wood"), new FactRange("cloth") }, new FactChange("roof", 1))
                    with { Policy = new ActionPolicy(2, Cooldown: 0, MaxRetries: 1) },
                Job("campfire", 1, npc.Needs[0].Level >= 50, 10) with { Policy = new ActionPolicy(1, Cooldown: 0) { Serves = new Relief("warmth", 70) } },
                Job("bring-in", 1, stranger, 0) with { Incident = new Incident(1, Within: 9), Policy = new ActionPolicy(1, Cooldown: 0, NeedsConsent: true) }
            };
        }

        public IReadOnlyDictionary<string, int>? Facts(NpcAgent npc) => new Dictionary<string, int> { ["wood"] = wood, ["cloth"] = cloth, ["roof"] = Roof };

        public bool Allows(NpcAgent npc, Activity job) => job.ActionId switch
        {
            "take-cloth" => wreck, "patch" => wood > 0 && cloth > 0, "bring-in" => stranger, _ => true
        };

        public int Apply(NpcAgent npc, Deed deed)
        {
            Finished++;
            Ledger.Add(tick + ":" + (deed.Status == EndStatus.Completed ? deed.ActionId : deed.Reason));
            if (deed.Status != EndStatus.Completed) return 0;
            switch (deed.ActionId)
            {
                case "cut-wood": wood++; break;
                case "take-cloth": case "weave-reeds": cloth++; break;
                case "patch": wood--; cloth--; Roof++; break;
                case "bring-in": stranger = false; Saved++; break;
            }
            return 0;
        }

        public void Reload()
        {
            var old = Driver;
            var token = old.Agent.CurrentToken;
            Driver = new NpcDriver(NpcAgent.Restore("camp", old.Agent.Id, PortSave.RoundTrip(old.Agent.Capture("camp"))), this);
            old.Agent.Dispose();
            if (Driver.TryFinish(token) || Driver.TryApprove(token) || old.TryFinish(token)) throw new Exception("Storm: an answer from before the load worked");
        }
    }

    private static (string Ledger, int Roof, bool Soaked, int Saved, string Mind) Run(Action<Camp> change, bool reload, out int refused)
    {
        var camp = new Camp();
        change(camp);
        for (int tick = 0; tick <= 15; tick++)
        {
            camp.Next(tick);
            if (reload) camp.Reload();
        }
        using var npc = camp.Driver.Agent;
        refused = camp.Refused;
        return (string.Join(" ", camp.Ledger), camp.Roof, camp.Soaked, camp.Saved, camp.Finished + " " + npc.Execution.Version + " " + npc.Needs[0].Level);
    }

    public static void Verify()
    {
        void Check(string what, Action<Camp> change, string ledger, int saved = 1)
        {
            var run = Run(change, false, out int refused);
            if (run.Ledger != ledger || run.Roof != 1 || run.Saved != saved || run.Soaked) throw new Exception("Storm: " + what + ": " + run);
            if (Run(change, false, out _) != run || Run(change, true, out _) != run) throw new Exception("Storm: loading or repeating changed " + what + ": " + run);
            Console.WriteLine("DRIVER_PASS Survival " + what + " [" + run.Ledger + "] roof=" + run.Roof + " dry=1 saved=" + run.Saved +
                " old_tokens_refused=" + refused + " restored=continuous");
        }
        Check("fine", _ => { }, "1:cut-wood 4:bring-in 5:take-cloth 7:patch 8:campfire");
        Check("player_says_no", c => c.PlayerSaysYes = false, "1:cut-wood 4:take-cloth 6:patch 8:campfire", saved: 0);
        Check("cry_unheard", c => c.Hears = false, "1:cut-wood 3:take-cloth 5:patch 8:campfire", saved: 0);
        // A faint cry does not stop the work, but the camper still goes once the roof is up.
        Check("faint_cry_waits", c => c.Cry = 40, "1:cut-wood 3:take-cloth 5:patch 7:bring-in 8:campfire");
        Check("wreck_gone", c => c.WreckGoneAt = 2, "1:cut-wood 4:bring-in 7:weave-reeds 8:campfire 10:patch");
        Check("gust", c => c.Gust = true, "1:cut-wood 4:bring-in 5:take-cloth 10:campfire 11:patch");
    }
}
#nullable restore
