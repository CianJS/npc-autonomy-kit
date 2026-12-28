using System;
using System.Collections.Generic;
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
        FinalQuarter.Verify();
    }
}

#nullable enable
// The last quarter of a basketball game. Animations end the actions here, not the clock, and some of them report twice.
// A guard builds an attack, runs out of breath, and wants to cover for a hurt teammate, which only the coach may allow.
public static class FinalQuarter
{
    private sealed class Court : INpcWorld
    {
        // The only things that differ between two runs.
        public bool CoachAgrees = true, SeesFall = true, Misses;
        public int Pain = 80, LaneShutAt = -1;

        public int Points, Covered, Finished, Refused;
        public readonly List<string> Ledger = new List<string>();
        public NpcDriver Driver;
        private int second, ball, open;
        private bool lane = true, gap;
        private readonly HashSet<Guid> over = new HashSet<Guid>();

        public Court() => Driver = new NpcDriver(new NpcAgent("guard", new[] { new Need("breath", Level: 10, Rise: 6) }), this, finishOnTime: false);

        public void Next(int now)
        {
            second = now;
            var npc = Driver.Agent;
            npc.AdvanceTo(now);
            if (now == LaneShutAt) lane = false;
            if (now == 2)
            {
                gap = true;
                if (SeesFall) npc.Observe(new Npc.Memory.Experience(1, now, "center", "hurt", Pain, Perception: Npc.Memory.PerceptionType.Witness));
            }
            var before = npc.CurrentToken;
            if (npc.Execution.Current is { Phase: ActionPhase.AwaitingConsent })
            {
                if (Driver.TryFinish(before) || (CoachAgrees ? !Driver.TryApprove(before) : !npc.TryCancel(before, "keep your lane")))
                    throw new Exception("Final quarter: the guard left the lane without the coach");
            }
            else if (npc.Execution.Current is { Remaining: 0, Phase: ActionPhase.Running } played)
            {
                if (Misses && played.ActionId == "shoot")
                {
                    Misses = false;
                    if (!Driver.TryFail(before, "rim")) throw new Exception("Final quarter: the rebound was lost");
                }
                else Driver.TryFinish(before);
                if (Driver.TryFinish(before)) throw new Exception("Final quarter: one animation counted twice");
            }
            Driver.Step(now);
            if (before != Guid.Empty && before != npc.CurrentToken) over.Add(before);
            foreach (var token in over)
            {
                if (Driver.TryFinish(token) || Driver.TryApprove(token) || Driver.TryFail(token, "again")) throw new Exception("Final quarter: an old animation worked");
                Refused++;
            }
        }

        public IReadOnlyList<Opportunity> Options(NpcAgent npc)
        {
            Opportunity Move(string id, string target, int seconds, bool can, int score) => new Opportunity(id, target, new Goal("court", 0),
                _ => can ? Evaluation.Allow(score, "clear") : Evaluation.Block("closed"), new ActionPolicy(seconds, Cooldown: 0));
            var attack = new Goal("attack", 0) { Aim = new Aim(new[] { new FactRange("points", 4) }) };
            Opportunity Play(string id, string target, int seconds, bool can, FactRange[] needs, params FactChange[] changes) =>
                Move(id, target, seconds, can, 50) with { Goal = attack, Step = new PlanStep(needs, changes, seconds) };
            var held = new FactRange("ball");
            var free = new FactChange("open", 1, Set: true);
            return new[]
            {
                Play("steal", "ball", 1, true, new[] { new FactRange("ball", 0, 0) }, new FactChange("ball", 1, Set: true)),
                Play("drive", "lane", 1, lane, new[] { held }, free),
                Play("screen", "wing", 2, true, new[] { held }, free),
                Play("shoot", "hoop", 1, true, new[] { held, new FactRange("open") },
                    new FactChange("points", 2), new FactChange("ball", 0, Set: true), new FactChange("open", 0, Set: true))
                    with { Policy = new ActionPolicy(1, Cooldown: 0, MaxRetries: 1) },
                Move("walk", "midcourt", 1, npc.Needs[0].Level >= 50, 10) with { Policy = new ActionPolicy(1, Cooldown: 0) { Serves = new Relief("breath", 60) } },
                Move("cover", "center", 2, gap, 0) with { Incident = new Incident(1, Within: 10), Policy = new ActionPolicy(2, Cooldown: 0, NeedsConsent: true) }
            };
        }

        public IReadOnlyDictionary<string, int>? Facts(NpcAgent npc) => new Dictionary<string, int> { ["ball"] = ball, ["open"] = open, ["points"] = Points };

        public bool Allows(NpcAgent npc, Activity job) => job.ActionId switch
        {
            "steal" => ball == 0, "drive" => lane && ball > 0, "screen" => ball > 0, "shoot" => ball > 0 && open > 0, "cover" => gap, _ => true
        };

        public int Apply(NpcAgent npc, Deed deed)
        {
            Finished++;
            Ledger.Add(second + ":" + (deed.Status == EndStatus.Completed ? deed.ActionId : deed.Reason));
            if (deed.Status != EndStatus.Completed) return 0;
            switch (deed.ActionId)
            {
                case "steal": ball = 1; break;
                case "drive": case "screen": open = 1; break;
                case "shoot": (ball, open) = (0, 0); Points += 2; break;
                case "cover": gap = false; Covered++; break;
            }
            return 0;
        }

        public void Reload()
        {
            var old = Driver;
            var token = old.Agent.CurrentToken;
            Driver = new NpcDriver(NpcAgent.Restore("court", old.Agent.Id, Copy(old.Agent.Capture("court"))), this, finishOnTime: false);
            old.Agent.Dispose();
            if (Driver.TryFinish(token) || Driver.TryApprove(token) || old.TryFinish(token)) throw new Exception("Final quarter: a callback from before the load worked");
        }

        // The package check builds this file alone, so it brings its own save.
        private static AgentSnapshot Copy(AgentSnapshot state)
        {
#if UNITY_5_3_OR_NEWER
            return Newtonsoft.Json.JsonConvert.DeserializeObject<AgentSnapshot>(Newtonsoft.Json.JsonConvert.SerializeObject(state))!;
#else
            return System.Text.Json.JsonSerializer.Deserialize<AgentSnapshot>(System.Text.Json.JsonSerializer.Serialize(state))!;
#endif
        }
    }

    private static (string Ledger, int Points, int Covered, string Mind) Run(Action<Court> change, bool reload, out int refused)
    {
        var court = new Court();
        change(court);
        for (int second = 0; second <= 14; second++)
        {
            court.Next(second);
            if (reload) court.Reload();
        }
        using var npc = court.Driver.Agent;
        refused = court.Refused;
        return (string.Join(" ", court.Ledger), court.Points, court.Covered, court.Finished + " " + npc.Execution.Version + " " + npc.Needs[0].Level);
    }

    public static void Verify()
    {
        void Check(string what, Action<Court> change, string ledger, int covered = 1)
        {
            var run = Run(change, false, out int refused);
            if (run.Ledger != ledger || run.Points != 4 || run.Covered != covered) throw new Exception("Final quarter: " + what + ": " + run);
            if (Run(change, false, out _) != run || Run(change, true, out _) != run) throw new Exception("Final quarter: loading or repeating changed " + what + ": " + run);
            Console.WriteLine("DRIVER_PASS Sports " + what + " [" + run.Ledger + "] points=" + run.Points + " covered=" + run.Covered +
                " old_animations_refused=" + refused + " restored=continuous");
        }
        Check("fine", _ => { }, "1:steal 2:drive 5:cover 6:shoot 7:steal 8:walk 9:drive 10:shoot");
        Check("coach_refuses", c => c.CoachAgrees = false, "1:steal 2:drive 4:shoot 5:steal 6:drive 7:shoot 8:walk", covered: 0);
        Check("fall_unseen", c => c.SeesFall = false, "1:steal 2:drive 3:shoot 4:steal 5:drive 6:shoot 8:walk", covered: 0);
        Check("small_knock_waits", c => c.Pain = 40, "1:steal 2:drive 3:shoot 4:steal 5:drive 6:shoot 8:walk 10:cover");
        Check("lane_shut", c => c.LaneShutAt = 2, "1:steal 5:cover 7:screen 8:walk 9:shoot 10:steal 12:screen 13:shoot");
        Check("shot_missed", c => c.Misses = true, "1:steal 2:drive 5:cover 8:shoot 9:walk 10:steal 11:drive 12:shoot");
    }
}
#nullable restore
