using System;
using System.Collections.Generic;
using Npc.Autonomy;
using Npc.Decision;
using Npc.Memory;

public static class LifePort
{
    public static Opportunity[] Duties(int pressure) => new Opportunity[]
    {
        new("weed", "plot:1", new Goal("garden", 0), _ => Evaluation.Allow(55, "weeds"),
            new Npc.Execution.ActionPolicy(Duration: 3), ExperienceKey: "weed"),
        new("return-book", "library:loan3", new Goal("repay", 10), _ => pressure >= 75
            ? Evaluation.Allow(pressure, "loan due") : Evaluation.Block("loan current"),
            new Npc.Execution.ActionPolicy(Duration: 1), ExperienceKey: "return-book")
    };

    public static void Main()
    {
        // A neighbor lends tools. A witness did not borrow anything and owes no favor.
        using var gardener = new NpcAgent("gardener");
        using var witness = new NpcAgent("baker", preferences: new Dictionary<string, int> { ["repay"] = 100 });
        var loan = new Experience(1, 0, "neighbor", "borrow", 90, Lifetime: 6, TargetId: "gardener");
        gardener.Observe(loan, 15, new EmotionChange("grateful", 30, 4));
        witness.Observe(new Experience(1, 0, "neighbor", "borrow", 90, Lifetime: 6, TargetId: "gardener", Perception: PerceptionType.Witness));
        var world = new Dictionary<string, int> { ["seeds"] = 1 };
        var routine = new Goal("daily", 0);
        Plan Choose(NpcAgent villager) => villager.Decide(new Opportunity[] {
            new Opportunity("give-seeds", "neighbor", new Goal("repay", 5), s =>
                s.Facts["seeds"] > 0 && villager.Journal.Recall("neighbor", "borrow", perception: PerceptionType.Direct).Count > 0
                ? Evaluation.Allow(villager.Trust.Get("neighbor") + villager.Emotions.Get("neighbor", "grateful"), "loan")
                : Evaluation.Block("no-loan"), new(Duration: 1)),
            new Opportunity("tend", "garden", routine, _ => Evaluation.Allow(75, "weeds"))
        }, world);
        if (Choose(witness).Selected?.Id != "tend") throw new Exception("Witness assumed debt");
        gardener.Remember("spring", new(2, 0, "neighbor", "wildflower", 20, TargetId: "gardener"));
        var saved = PortSave.RoundTrip(gardener.Capture("village"));
        using var resident = NpcAgent.Restore("village", "gardener", saved);
        resident.AdvanceTo(2);
        var favor = Choose(resident);
        if (favor.Selected?.Id != "give-seeds" || !resident.TryStart(favor, _ => true))
            throw new Exception("Forgot lender");
        resident.AdvanceTo(3);
        if (!resident.TryComplete(resident.CurrentToken, _ => world["seeds"] > 0)) throw new Exception("Missing gift");
        world["seeds"]--;
        resident.Observe(new Experience(3, 3, "neighbor", "returned", 75, TargetId: "gardener"), resolves: 1);
        resident.AdvanceTo(4);
        world["seeds"]++;
        if (Choose(resident).Selected?.Id != "tend" || resident.Trust.Get("neighbor") != 65)
            throw new Exception("A resolved loan must not be repaid again");
        if (!resident.TryMarkMentioned("spring", 2) || resident.TryMarkMentioned("spring", 2)
            || witness.Recollections.Count != 0) throw new Exception("Wrong memories of spring");
        Console.WriteLine("Life: only the borrower returned the favor, once, after a save");
    }
}
