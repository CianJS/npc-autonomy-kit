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
    }
}
