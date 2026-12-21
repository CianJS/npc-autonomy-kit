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
    }
}
