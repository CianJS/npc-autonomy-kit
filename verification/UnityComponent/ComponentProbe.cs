using System;
using Npc.Engine;
using Npc.Unity;
using UnityEngine;

public sealed class ComponentProbe : MonoBehaviour
{
    private static void Check(bool ok, string why)
    {
        if (!ok) throw new Exception(why);
    }

    private void Start()
    {
        try
        {
            GameplayProbe.Run(Resources.Load<TextAsset>("Games").text);
            var scene = GetComponent<AutonomousNpc>();
            Check(scene.Profile.Personality == "신중함" && scene.Profile.Memories[0].TrustDelta == -25 &&
                scene.Profile.Actions[1].NeedsConsent && scene.LastEventId == 1 && scene.NeedLevel == 40, "inspector");
            Check(scene.Step(2) && scene.ActionId == "eat" && scene.NeedLevel == 50, "need");
            Check(scene.Consent(scene.Ticket, true) && scene.Finish(scene.Ticket, true) && scene.NeedLevel == 0, "relief");
            foreach (var row in new[] { "Cafe brew wash", "Life deliver wait", "Rhythm duet count",
                "Rpg heal fetch", "Sports pass screen", "Strategy ferry cart", "Survival filter boil" })
            {
                var data = row.Split(' ');
                RunGame(data[0], data[1], data[2], scene.Board);
            }
            Debug.Log("NPC_COMPONENT_PASS games=7 inspector=true save=true stale=0");
            Application.Quit(0);
        }
        catch (Exception ex)
        {
            Debug.LogException(ex);
            Debug.LogError("NPC_COMPONENT_FAIL");
            Application.Quit(1);
        }
    }

    private static void RunGame(string game, string preferred, string alternate, NpcBoard board)
    {
        AutonomousNpc Create(string id)
        {
            var npc = new GameObject(id).AddComponent<AutonomousNpc>();
            npc.SecondsPerTick = 0;
            npc.Board = board;
            npc.Profile = new ActorConfig {
                Game = game, Id = id, Personality = "친절함",
                Actions = new[] {
                    new ActionConfig { Id = preferred, Priority = 5, Affinity = 20, Target = "shared", NeedsConsent = true },
                    new ActionConfig { Id = alternate, Priority = 15 }
                }
            };
            return npc;
        }
        var a = Create("민호");
        long request = 0, started = 0, cancelled = 0;
        int count = 0;
        a.ConsentRequested.AddListener((id, t) => { Check(id == preferred, "wrong proposal"); request = t; count++; });
        a.ActionStarted.AddListener((id, t) => started = t);
        a.ActionCancelled.AddListener((id, t) => cancelled = t);
        Check(a.Step(0) && a.Step(0) && count == 1 && request != 0 && !a.Finish(request, true), "before consent");
        var b = Create("지수");
        Check(b.Step(0) && b.ActionId == alternate && b.Finish(b.Ticket, true), "reservation");
        Check(a.Consent(request, false) && a.Step(1) && a.ActionId == alternate && a.Finish(started, true), "decline");
        Check(a.AllowRetry(preferred) && a.Step(2) && count == 2 && a.Consent(request, true), "retry");
        Check(a.Phase == ActorPhase.Running && started != request && !a.Finish(request, true), "stale consent");
        var save = a.CaptureJson();
        bool restarted = false;
        a.ActionCancelled.AddListener((_, __) => restarted = a.Step(2));
        a.enabled = false;
        Check(cancelled == started && !restarted && !a.Finish(started, true), "release on disable");
        var loaded = Create("민호");
        long resumed = 0;
        loaded.ActionStarted.AddListener((id, t) => resumed = t);
        loaded.Profile.Game = "other";
        bool rejected = false;
        try { loaded.LoadJson(save); }
        catch (System.IO.InvalidDataException) { rejected = true; }
        loaded.Profile.Game = game;
        Check(rejected && !loaded.Step(2) && loaded.Ticket == 0, "rejected save started a new actor");
        loaded.LoadJson(save);
        Check(loaded.Step(2) && resumed != 0 && resumed != started && !loaded.Finish(started, true), "load");
        Check(loaded.Finish(resumed, true, 80) && !loaded.Finish(resumed, true), "double finish");
        Check(b.Step(3) && b.ActionId == preferred && b.SetAvailable(preferred, false) && b.Ticket == 0, "withdraw target");
        AutonomousNpc Planner()
        {
            var agent = Create("planner");
            agent.Profile.FocusSearch = true;
            var finish = agent.Profile.Actions[0];
            var prepare = agent.Profile.Actions[1];
            prepare.Goal = finish.Goal = "done";
            prepare.Provides = new[] { "ready" };
            finish.Consumes = new[] { "ready" };
            finish.Provides = new[] { "done" };
            return agent;
        }
        var limited = Planner();
        limited.Profile.MaxSteps = 1;
        Check(limited.Step(0) && limited.Ticket == 0 && limited.LastPlanBlock == PlanBlock.BudgetExhausted, "depth limit");
        Destroy(limited.gameObject);
        var planner = Planner();
        Check(planner.Step(0) && planner.ActionId == alternate && planner.Finish(planner.Ticket, true), "prepare");
        Check(planner.SetFact("ready", true) && planner.Step(1) && planner.ActionId == preferred, "plan step");
        var snapshot = planner.CaptureJson();
        var old = planner.Ticket;
        Check(planner.Cancel(old), "release");
        var again = Planner();
        again.LoadJson(snapshot);
        int stopped = 0;
        again.ActionCancelled.AddListener((id, t) => { Check(id == preferred && t != old, "cancelled wrong goal"); stopped++; });
        Check(!again.Consent(old, true) && again.SetFact("ready", false) && stopped == 1 && again.Ticket == 0, "stale plan");
        Check(again.Step(2) && again.ActionId == alternate, "replan");
        Debug.Log("UNITY_GOAL_PASS " + game);
        Destroy(planner.gameObject);
        Destroy(again.gameObject);
        Destroy(a.gameObject);
        Destroy(b.gameObject);
        Destroy(loaded.gameObject);
    }
}
