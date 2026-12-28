using System;
using System.Collections.Generic;
using Npc.Engine;
#if UNITY_5_3_OR_NEWER
using Newtonsoft.Json;
using Npc.Unity;
using UnityEngine;
#else
using System.Text.Json;
#endif

// Each host uses the same profile, world change and expected transition.
public static class GameplayProbe
{
    public static void Run(string cases)
    {
        var games = new HashSet<string>();
        foreach (string line in cases.Split(new[] { '\r','\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = line.Split('\t');
            string first = fields[2], next = fields[3];
#if UNITY_5_3_OR_NEWER
            var config = JsonConvert.DeserializeObject<ActorConfig>(fields[4]);
            var npc = new GameObject(config.Game).AddComponent<AutonomousNpc>();
            npc.SecondsPerTick = 0;
            npc.Profile = config;
#else
            var config = JsonSerializer.Deserialize<ActorConfig>(fields[4], new JsonSerializerOptions { IncludeFields = true })!;
            using var npc = new EngineAgent(config);
#endif
            if (!games.Add(config.Game) || config.Actions[int.Parse(fields[1])].Id != first ||
                !npc.Step(0) || npc.ActionId != first) throw new Exception("Wrong initial action in " + config.Game);
            var token = npc.Ticket;
            bool change = fields[0] switch
            {
                "withdraw" => npc.SetAvailable(first, false) && !npc.Finish(token, true),
                "trust" => npc.Cancel(token) && npc.Observe(1, "player", -30),
                "cue" => npc.Cancel(token) && npc.SetPriority(next, 50),
                "decline" => npc.Consent(token, false),
                "failure" => npc.Finish(token, false, -80),
                "cooldown" => npc.Finish(token, true),
                "need" => npc.Cancel(token) && npc.Step(1) && npc.ActionId == first && npc.Cancel(npc.Ticket),
                _ => throw new Exception("Unknown test change")
            };
            if (!change || !npc.Step(2) || npc.ActionId != next || !npc.Finish(npc.Ticket, true))
                throw new Exception(config.Game + " failed to switch to " + next);
            string report = $"TRANSITION_PASS {config.Game} {first} -> {next} cause={fields[0]}";
#if UNITY_5_3_OR_NEWER
            Debug.Log(report);
            UnityEngine.Object.Destroy(npc.gameObject);
#else
            Console.WriteLine(report);
#endif
        }
        if (games.Count != 7) throw new Exception("Missing games.");
    }
}
