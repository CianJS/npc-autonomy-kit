using System;
using System.Collections.Generic;
using Npc.Autonomy;
using Npc.Decision;
using Npc.Execution;

public static class StrategyPort
{
    public static Opportunity[] Duties(int pressure) => new Opportunity[]
    {
        new("resupply", "warehouse", new Goal("stock", 0), _ => Evaluation.Allow(50, "supply"),
            new Npc.Execution.ActionPolicy(Duration: 3), ExperienceKey: "resupply"),
        new("reroute", "bridge:4", new Goal("traffic", 10), _ => pressure >= 72
            ? Evaluation.Allow(pressure, "blocked bridge") : Evaluation.Block("clear route"),
            new Npc.Execution.ActionPolicy(Duration: 1), ExperienceKey: "reroute")
    };

    public static void Main()
    {
        // Turn-based defense: two squads must split one threatened tower and one supply run.
        var north = new Goal("hold-line", 15);
        var convoy = new Goal("supply", 0);
        var world = new Dictionary<string, int> { ["breach"] = 1, ["crates"] = 1, ["guards"] = 0 };
        Opportunity[] moves = {
            new("guard", "north", north, s => s.Facts["breach"] != 0
                ? Evaluation.Allow(80, "front-exposed") : Evaluation.Block("secure"), new(Duration: 2)),
            new("haul", "wagon", convoy, s => s.Facts["crates"] > 0
                ? Evaluation.Allow(45, "supply-low") : Evaluation.Block("empty"), new(Duration: 1))
        };
        var board = new WorkBoard();
        using var blue = new NpcAgent("blue", board: board, preferences: new Dictionary<string, int> { ["hold-line"] = 15 });
        using var green = new NpcAgent("green", board: board);
        var early = green.Decide(moves, world);
        if (!blue.TryStart(blue.Decide(moves, world), _ => true) || green.TryStart(early, _ => true))
            throw new Exception("Both squads entered the tower");
        var fallback = green.Decide(moves, world, request: "guard", requester: "general");
        if (fallback.Decision.Command != CommandResult.Unavailable || fallback.Selected?.Id != "haul"
            || !green.TryStart(fallback, _ => true)) throw new Exception("Convoy left unattended");
        green.AdvanceTo(1);
        if (green.TryComplete(green.CurrentToken, _ => world["crates"] > 0)) world["crates"]--;
        blue.AdvanceTo(1);
        blue.Remember("north", new(1, 1, "general", "reinforce", 90, TargetId: "blue"));
        var old = blue.CurrentToken;
        var save = PortSave.RoundTrip(blue.Capture("fort"));
        blue.Dispose();
        using var restored = NpcAgent.Restore("fort", "blue", save, board);
        if (restored.Recollections["north"].Latest.TargetId != "blue" || green.Recollections.Count != 0)
            throw new Exception("Squad orders were mixed");
        if (restored.PreferenceFor("hold-line") != 15 || board.OwnerOf("north") != "blue" || green.Decide(moves, world).Selected != null)
            throw new Exception("Restored garrison was lost");
        restored.AdvanceTo(2);
        var current = restored.CurrentToken;
        foreach (var token in new[] { old, current, current })
        {
            if (!restored.TryComplete(token, _ => true)) continue;
            world["guards"]++;
            world["breach"] = 0;
        }
        if (world["guards"] != 1 || world["crates"] != 0 || board.OwnerOf("north") != null
            || restored.Decide(moves, world).Selected != null) throw new Exception("Wrong battle state");
        Console.WriteLine("Strategy: one defended tower and one delivered crate across a save");
        SupplyLine.Verify();
    }
}

#nullable enable
// Turn-based: one tick is one turn. A convoy owes the town two loads. The bridge may fall, the ford has to be scouted first,
// the crew tires, and moving a flooded village needs the general's order. The game only writes the Front.
public static class SupplyLine
{
    private sealed class Front : INpcWorld
    {
        // The only things that differ between two runs.
        public bool GeneralAgrees = true, SeesFlood = true, Mired;
        public int Alarm = 80, BridgeFallsAt = -1;

        public int Town, Moved, Finished, Refused;
        public readonly List<string> Ledger = new List<string>();
        public NpcDriver Driver;
        private int turn, crates, scouted;
        private bool bridge = true, flooded;
        private readonly HashSet<Guid> over = new HashSet<Guid>();

        public Front() => Driver = new NpcDriver(new NpcAgent("convoy", new[] { new Need("morale", Level: 10, Rise: 7) }), this);

        public void EndTurn(int now)
        {
            turn = now;
            var npc = Driver.Agent;
            npc.AdvanceTo(now);
            if (now == BridgeFallsAt) bridge = false;
            if (now == 3)
            {
                flooded = true;
                if (SeesFlood) npc.Observe(new Npc.Memory.Experience(1, now, "village", "flood", Alarm, Perception: Npc.Memory.PerceptionType.Witness));
            }
            var before = npc.CurrentToken;
            if (npc.Execution.Current is { Phase: ActionPhase.AwaitingConsent })
            {
                if (Moved != 0 || (GeneralAgrees ? !Driver.TryApprove(before) : !npc.TryCancel(before, "hold the line")))
                    throw new Exception("Supply line: the village moved without an order");
            }
            if (Mired && npc.Execution.Current is { ActionId: "ford", Remaining: 0, Phase: ActionPhase.Running })
            {
                Mired = false;
                if (!Driver.TryFail(before, "mired")) throw new Exception("Supply line: the mired wagon was lost");
            }
            Driver.Step(now);
            if (before != Guid.Empty && before != npc.CurrentToken) over.Add(before);
            foreach (var token in over)
            {
                if (Driver.TryFinish(token) || Driver.TryApprove(token) || Driver.TryFail(token, "again")) throw new Exception("Supply line: an old order worked");
                Refused++;
            }
        }

        public IReadOnlyList<Opportunity> Options(NpcAgent npc)
        {
            Opportunity Order(string id, string target, int turns, bool open, int score) => new Opportunity(id, target, new Goal("front", 0),
                _ => open ? Evaluation.Allow(score, "clear") : Evaluation.Block("cut off"), new ActionPolicy(turns, Cooldown: 0));
            var supply = new Goal("supply", 0) { Aim = new Aim(new[] { new FactRange("town", 2) }) };
            Opportunity Leg(string id, string target, int turns, bool open, FactRange[] needs, params FactChange[] changes) =>
                Order(id, target, turns, open, 50) with { Goal = supply, Step = new PlanStep(needs, changes, turns) };
            FactChange unload = new FactChange("crates", -1), fed = new FactChange("town", 1);
            var loaded = new FactRange("crates");
            return new[]
            {
                Leg("load", "depot", 1, true, Array.Empty<FactRange>(), new FactChange("crates", 1)),
                Leg("bridge", "bridge:4", 1, bridge, new[] { loaded }, unload, fed),
                Leg("scout", "river", 1, true, Array.Empty<FactRange>(), new FactChange("scouted", 1, Set: true)),
                Leg("ford", "river", 2, true, new[] { loaded, new FactRange("scouted") }, unload, fed)
                    with { Policy = new ActionPolicy(2, Cooldown: 0, MaxRetries: 1) },
                Order("camp", "meadow", 1, npc.Needs[0].Level >= 50, 10) with { Policy = new ActionPolicy(1, Cooldown: 0) { Serves = new Relief("morale", 60) } },
                Order("evacuate", "village", 2, flooded, 0) with { Incident = new Incident(1, Within: 8), Policy = new ActionPolicy(2, Cooldown: 0, NeedsConsent: true) }
            };
        }

        public IReadOnlyDictionary<string, int>? Facts(NpcAgent npc) => new Dictionary<string, int> { ["crates"] = crates, ["scouted"] = scouted, ["town"] = Town };

        public bool Allows(NpcAgent npc, Activity job) => job.ActionId switch
        {
            "bridge" => bridge && crates > 0, "ford" => scouted > 0 && crates > 0, "evacuate" => flooded, _ => true
        };

        public int Apply(NpcAgent npc, Deed deed)
        {
            Finished++;
            Ledger.Add(turn + ":" + (deed.Status == EndStatus.Completed ? deed.ActionId : deed.Reason));
            if (deed.Status != EndStatus.Completed) return 0;
            switch (deed.ActionId)
            {
                case "load": crates++; break;
                case "scout": scouted = 1; break;
                case "bridge": case "ford": crates--; Town++; break;
                case "evacuate": flooded = false; Moved++; break;
            }
            return 0;
        }

        public void Reload()
        {
            var old = Driver;
            var token = old.Agent.CurrentToken;
            Driver = new NpcDriver(NpcAgent.Restore("front", old.Agent.Id, PortSave.RoundTrip(old.Agent.Capture("front"))), this);
            old.Agent.Dispose();
            if (Driver.TryFinish(token) || Driver.TryApprove(token) || old.TryFinish(token)) throw new Exception("Supply line: an order from before the load worked");
        }
    }

    private static (string Ledger, int Town, int Moved, string Mind) Run(Action<Front> change, bool reload, out int refused)
    {
        var front = new Front();
        change(front);
        for (int turn = 0; turn <= 18; turn++)
        {
            front.EndTurn(turn);
            if (reload) front.Reload();
        }
        using var npc = front.Driver.Agent;
        refused = front.Refused;
        return (string.Join(" ", front.Ledger), front.Town, front.Moved, front.Finished + " " + npc.Execution.Version + " " + npc.Needs[0].Level);
    }

    public static void Verify()
    {
        void Check(string what, Action<Front> change, string ledger, int moved = 1)
        {
            var run = Run(change, false, out int refused);
            if (run.Ledger != ledger || run.Town != 2 || run.Moved != moved) throw new Exception("Supply line: " + what + ": " + run);
            if (Run(change, false, out _) != run || Run(change, true, out _) != run) throw new Exception("Supply line: loading or repeating changed " + what + ": " + run);
            Console.WriteLine("DRIVER_PASS Strategy " + what + " [" + run.Ledger + "] town=" + run.Town + " moved=" + run.Moved +
                " old_orders_refused=" + refused + " restored=continuous");
        }
        Check("fine", _ => { }, "1:load 2:bridge 3:load 6:evacuate 7:camp 8:bridge 16:camp");
        Check("general_refuses", f => f.GeneralAgrees = false, "1:load 2:bridge 3:load 5:bridge 7:camp 16:camp", moved: 0);
        Check("flood_unseen", f => f.SeesFlood = false, "1:load 2:bridge 3:load 4:bridge 7:camp 16:camp", moved: 0);
        Check("small_flood_waits", f => f.Alarm = 40, "1:load 2:bridge 3:load 4:bridge 7:camp 8:evacuate 16:camp");
        Check("bridge_falls", f => f.BridgeFallsAt = 2, "1:load 3:load 6:evacuate 7:camp 8:scout 10:ford 12:ford 16:camp");
        Check("ford_mired", f => (f.BridgeFallsAt, f.Mired) = (2, true), "1:load 3:load 6:evacuate 7:camp 8:scout 13:ford 15:ford 16:camp");
    }
}
#nullable restore
