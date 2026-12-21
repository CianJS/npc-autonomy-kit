using System;
using System.Collections.Generic;
using System.Linq;
using Npc.Autonomy;
using Npc.Decision;
using Npc.Emotion;
using Npc.Execution;
using Npc.Memory;

public static class CafePort
{
    public static Opportunity[] Duties(int pressure) => new Opportunity[]
    {
        new("wash-cups", "rack", new Goal("clean-counter", 0), _ => Evaluation.Allow(40, "closing"),
            new Npc.Execution.ActionPolicy(Duration: 3), ExperienceKey: "wash-cups"),
        new("greet", "guest:3", new Goal("welcome", 10), _ => pressure >= 60
            ? Evaluation.Allow(pressure, "waiting guest") : Evaluation.Block("counter clear"),
            new Npc.Execution.ActionPolicy(Duration: 1), ExperienceKey: "greet")
    };

    public static void Main()
    {
        var barista = new ActionRunner("barista");
        var memory = new MemoryJournal().Record(new Experience(1, 0, "cook", "covered", 80, Lifetime: 12));
        var thanks = new EmotionState().Apply(1, 0, "cook", "thanks", 30, 5);
        var help = new ActionRule("help", _ => memory.Recall("cook", "covered").Count > 0
            ? Evaluation.Allow(40 + thanks.Get("cook", "thanks"), "return_help") : Evaluation.Block("unknown"));
        var own = new ActionRule("serve", _ => Evaluation.Allow(60, "customer"));
        var result = new Decider().Decide(new("barista", barista.Observe(null, "counter"), null,
            new Dictionary<string, int>(), Array.Empty<Memory>()), new IActionRule[] { own, help });
        if (result.SelectedId != "help" || !barista.TryStart(result, new(Duration: 2), _ => true))
            throw new Exception("Cafe: expected help");
        barista.AdvanceTo(2);
        if (!barista.TryComplete(barista.CurrentToken, _ => true) || memory.AdvanceTo(12).Recall().Count != 0)
            throw new Exception("Cafe: completion or expiry failed");
        Console.WriteLine("Cafe: helped the cook and expired the memory");

        var clerk = new NpcAgent("clerk");
        Opportunity[] tasks = {
            new("brew", "ticket", new Goal("rush", 25, StartsAt: 1), _ => Evaluation.Allow(60, "order")),
            new("wash", "cup", new Goal("hygiene", 0), _ => Evaluation.Allow(75, "dirty"))
        };
        if (clerk.Decide(tasks).Selected?.Id != "wash") throw new Exception("Rush started early");
        using var cleaner = new NpcAgent("cleaner", 1, preferences: new Dictionary<string, int> { ["hygiene"] = 15 });
        if (cleaner.Decide(tasks).Selected?.Id != "wash") throw new Exception("Cafe: ignored hygiene");
        clerk.AdvanceTo(1);
        var rush = clerk.Decide(tasks);
        if (rush.Selected?.Id != "brew" || !clerk.TryStart(rush, _ => true)
            || !clerk.TryComplete(clerk.CurrentToken, _ => true)) throw new Exception("Ticket not served");

        var shift = new WorkBoard();
        using var waiter = new NpcAgent("waiter", 1, shift);
        using (shift.TryReserve("ticket", "player"))
        {
            if (waiter.Decide(tasks).Selected?.Id != "wash") throw new Exception("Cafe: duplicate order");
        }
        if (!waiter.TryStart(waiter.Decide(tasks), _ => true) || !waiter.TryPause(waiter.CurrentToken)
            || shift.OwnerOf("ticket") != null) throw new Exception("Cafe: paused job still reserved");

        var cashier = new NpcAgent("cashier");
        cashier.Remember("cover", new Experience(1, 0, "cook", "covered", 80), 15, new EmotionChange("thanks", 20, 4));
        for (int id = 2; id <= 9; id++) cashier.Learn(id, "till", 100, 30);
        var options = new[] {
            new Opportunity("assist", "cook", new Goal("team", 0), s =>
                s.Memories.Any(m => m.Kind == "covered") && cashier.Trust.Get("cook") >= 60
                    ? Evaluation.Allow(30 + cashier.Emotions.Get("cook", "thanks"), "gratitude")
                    : Evaluation.Block("unknown")),
            new Opportunity("till", null, new Goal("service", 0), _ => Evaluation.Allow(40, "queue"))
        };
        if (cashier.Decide(options).Selected?.Id != "assist") throw new Exception("No help");
        cashier.AdvanceTo(5);
        if (cashier.Recollections["cover"].Latest.SubjectId != "cook") throw new Exception("Lost shift history");
        if (cashier.Decide(options).Selected?.Id != "till") throw new Exception("Stale feeling");
        Console.WriteLine("Cafe: assisted the cook, later returned to till");
    }
}
