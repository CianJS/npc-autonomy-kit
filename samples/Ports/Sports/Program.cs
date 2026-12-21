using System;
using Npc.Autonomy;
using Npc.Decision;
using Npc.Execution;

public static class SportsPort
{
    public static Opportunity[] Duties(int pressure) => new Opportunity[]
    {
        new("mark", "lane:3", new Goal("shape", 0), _ => Evaluation.Allow(62, "cover lane"),
            new Npc.Execution.ActionPolicy(Duration: 3), ExperienceKey: "mark"),
        new("intercept", "pass:1", new Goal("possess", 10), _ => pressure >= 78
            ? Evaluation.Allow(pressure, "loose pass") : Evaluation.Block("ball safe"),
            new Npc.Execution.ActionPolicy(Duration: 1), ExperienceKey: "intercept")
    };

    public static void Main()
    {
        var team = new WorkBoard();
        using var wing = new NpcAgent("wing", board: team);
        using var back = new NpcAgent("back", board: team);
        var turn = new Goal("possession", 0, Until: 3);
        Opportunity[] actions = {
            new("chase", "ball:1", turn, _ => Evaluation.Allow(80, "loose"), new ActionPolicy(Duration: 1)),
            new("cover", "lane:left", turn, _ => Evaluation.Allow(50, "unmarked"))
        };
        if (!wing.TryStart(wing.Decide(actions), _ => true)) throw new Exception("Wing stayed idle");
        var support = back.Decide(actions);
        if (support.Selected?.Id != "cover" || !back.TryStart(support, _ => true))
            throw new Exception("Both players chased the same ball");

        // A whistle stops this possession. No delayed animation may award it after the restart.
        var stale = wing.CurrentToken;
        if (!wing.TryPause(stale)) throw new Exception("Whistle ignored");
        var paused = wing.SuspendedToken;
        wing.AdvanceTo(3);
        back.AdvanceTo(3);
        if (wing.TryResume(paused, _ => true) || back.Execution.Current != null ||
            team.OwnerOf("ball:1") != null || team.OwnerOf("lane:left") != null)
            throw new Exception("Old possession survived the whistle");

        bool loose = true;
        var chase = new Opportunity("chase", "ball:2", new Goal("restart", 0),
            _ => loose ? Evaluation.Allow(80, "loose") : Evaluation.Block("claimed"));
        if (!wing.TryStart(wing.Decide(new[] { chase }), _ => loose)) throw new Exception("Restart blocked");
        var token = wing.CurrentToken;
        if (wing.TryComplete(stale, _ => true) || !wing.TryComplete(token, _ => loose))
            throw new Exception("Wrong possession");
        loose = false;
        wing.Remember("support", new(1, 3, "back", "covered-lane", 60));
        if (wing.Recollections["support"].Count != 1 || back.Recollections.Count != 0)
            throw new Exception("Cover credited to the wrong player");
        if (wing.TryComplete(token, _ => true) || back.Decide(new[] { chase }).Selected != null)
            throw new Exception("Unexpected possession count");
        Console.WriteLine("Sports: chase and cover, whistle expired both jobs, one gain on restart");
    }
}
