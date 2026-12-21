using System;
using System.Collections.Generic;
using Npc.Autonomy;
using Npc.Decision;
using Npc.Execution;
using Npc.Relationship;

public static class RpgPort
{
    public static Opportunity[] Duties(int pressure) => new Opportunity[]
    {
        new("catalogue", "archive", new Goal("research", 0), _ => Evaluation.Allow(51, "codex"),
            new Npc.Execution.ActionPolicy(Duration: 3), ExperienceKey: "catalogue"),
        new("translate", "traveler:1", new Goal("interpret", 10), _ => pressure >= 63
            ? Evaluation.Allow(pressure, "language barrier") : Evaluation.Block("no visitor"),
            new Npc.Execution.ActionPolicy(Duration: 1), ExperienceKey: "translate")
    };

    public static void Main()
    {
        var runner = new ActionRunner("medic");
        var trust = new TrustMap().Apply("leader", 1, -30);
        var order = runner.Observe("rush", "gate", "leader");
        var scene = new NpcInput("medic", order, "rush", new Dictionary<string, int> { ["wounded"] = 1 }, Array.Empty<Memory>());
        var action = new Decider().Decide(scene, new IActionRule[] {
            new ActionRule("rush", _ => trust.Get("leader") < 40 ? Evaluation.Refuse("unsafe") : Evaluation.Allow(75, "obey")),
            new ActionRule("heal", s => s.Facts["wounded"] > 0 ? Evaluation.Allow(60, "wounded") : Evaluation.Block("fine"))
        });
        if (action.Command != CommandResult.Refused || action.SelectedId != "heal" ||
            !runner.TryStart(action, new(), a => a.TargetId == "scout", _ => "scout") ||
            !runner.TryComplete(runner.CurrentToken, _ => true)) throw new Exception("RPG: expected treatment");
        Console.WriteLine("RPG: risky order refused, treated the wounded scout");

        var medic = new NpcAgent("field-medic");
        var rescue = new Goal("rescue", 45, Until: 5);
        Opportunity[] offers = {
            new("heal-a", "fighter", rescue, s => Evaluation.Allow(s.Facts["fighter"], "injury")),
            new("heal-b", "archer", rescue, s => Evaluation.Allow(s.Facts["archer"], "injury")),
            new("defend", "gate", new Goal("defense", 0), _ => Evaluation.Allow(90, "threat"))
        };
        var injuries = new Dictionary<string, int> { ["fighter"] = 20, ["archer"] = 70 };
        var plan = medic.Decide(offers, injuries);
        if (plan.Selected?.TargetId != "archer" || !medic.TryStart(plan, _ => true)
            || !medic.TryComplete(medic.CurrentToken, _ => true)) throw new Exception("Triage failed");
        medic.AdvanceTo(5);
        if (medic.Decide(offers, injuries).Selected?.Id != "defend") throw new Exception("Expired rescue");

        var party = new WorkBoard();
        using var healer = new NpcAgent("healer", board: party);
        using var ranger = new NpcAgent("ranger", board: party);
        var support = ranger.Decide(offers, injuries);
        if (!healer.TryStart(healer.Decide(offers, injuries), _ => true) || ranger.TryStart(support, _ => true)
            || ranger.Decide(offers, injuries).Selected?.Id != "defend")
            throw new Exception("RPG: redundant rescue");

        var career = new NpcAgent("knight");
        var duty = new Goal("escort", 0);
        var training = new[] {
            new Opportunity("shield", "ally", duty, _ => Evaluation.Allow(40, "shield"), ExperienceKey: "escort:ally"),
            new Opportunity("pursue", "enemy", duty, _ => Evaluation.Allow(50, "pursue"))
        };
        if (career.Decide(training).Selected?.Id != "pursue") throw new Exception("Untrained choice");
        career.Learn(1, "escort:ally", 20, 100);
        for (int id = 2; id <= 8; id++)
            career.Remember("leader:left", new(id, 0, "leader", "left", 30, TargetId: "knight"));
        var save = PortSave.RoundTrip(career.Capture("rpg"));
        var knight = NpcAgent.Restore("rpg", "knight", save);
        if (knight.Remember("leader:left", new(8, 0, "leader", "left", 30, TargetId: "knight"))
            || knight.Recollections["leader:left"].Count != 7) throw new Exception("Wrong refusal count");
        knight.AdvanceTo(10);
        if (knight.Decide(training).Selected?.Id != "shield") throw new Exception("Forgot escort");
        Console.WriteLine("RPG: past escort improved shielding priority");

        // Same order, same trust. The host decides which risk a companion will accept.
        Plan Cross(NpcAgent ally) => ally.Decide(new Opportunity[] {
            new("cross", "bridge", new Goal("advance", 0), _ =>
                ally.Trust.Get("leader") + ally.PreferenceFor("risk") >= 55
                    ? Evaluation.Allow(60, "confident") : Evaluation.Refuse("needs_cover"), PreferenceKey: "risk"),
            new("together", "leader", new Goal("support", 0), _ => Evaluation.Allow(50, "pair"))
        }, request: "cross", requester: "leader");
        using var brave = new NpcAgent("brave", preferences: new Dictionary<string, int> { ["risk"] = 10 });
        using var wary = new NpcAgent("wary", preferences: new Dictionary<string, int> { ["risk"] = -10 });
        var counter = Cross(wary);
        if (Cross(brave).Decision.Command != CommandResult.Accepted ||
            counter.Decision.Command != CommandResult.Refused || counter.Selected?.Id != "together")
            throw new Exception("RPG: preferences lost");
        Console.WriteLine("RPG: one crossed, one proposed going together");
    }
}
