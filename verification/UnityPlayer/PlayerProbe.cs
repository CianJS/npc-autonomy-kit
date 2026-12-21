using System;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Npc.Autonomy;
using Npc.Decision;
using Npc.Memory;
using UnityEngine;

public static class PlayerProbe
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    public static async void Run()
    {
        try
        {
            Debug.Log("UNITY_PLAYER_GENRES " + EngineProbe.Run());
            using var npc = new NpcAgent("companion");
            var fact = new Experience(1, 0, "ally", "help", 60, TargetId: npc.Id);
            npc.Remember("aid", fact, 20, new EmotionChange("thanks", 30, 1));
            npc.TryMarkMentioned("aid", 1);
            npc.Learn(2, "aid", 15, 50);
            var job = new Opportunity("hold", "gate", new Goal("guard", 1), _ => Evaluation.Allow(1,"ready"));
            if (!npc.TryStart(npc.Decide(new[] { job }), _ => true)) throw new Exception("Not started");
            var original = npc.Capture("game");
            TestSave(original, true);
            TestSave(original, false);
            var args = Environment.GetCommandLineArgs();
            var index = Array.IndexOf(args, "-modelPort");
            if (index < 0) throw new ArgumentException("Missing port");
            Debug.Log(await EngineDialogueProbe.Run(int.Parse(args[index + 1]), Array.IndexOf(args, "-conversation") >= 0));
            Debug.Log("UNITY_PLAYER_PASS " + Application.unityVersion + " " + Application.platform);
            Application.Quit(0);
        }
        catch (Exception ex)
        {
            Debug.LogError("UNITY_PLAYER_ERROR " + ex);
            Application.Quit(2);
        }
    }

    private static void TestSave(AgentSnapshot original, bool newtonsoft)
    {
        var saved = newtonsoft ? JsonConvert.SerializeObject(original) : System.Text.Json.JsonSerializer.Serialize(original);
        NpcAgent Load(string payload, WorkBoard board)
        {
            var state = newtonsoft ? JsonConvert.DeserializeObject<AgentSnapshot>(payload)
                : System.Text.Json.JsonSerializer.Deserialize<AgentSnapshot>(payload);
            return NpcAgent.Restore("game", "companion", state, board);
        }
        var ok = new WorkBoard();
        using var npc = Load(saved, ok);
        if (npc.Journal.History.Count != 2 || npc.Journal.Capacity != 64 || npc.Trust.Initial != 50 ||
            npc.Trust.Get("ally") != 70 || npc.Emotions.Get("ally", "thanks") != 30 ||
            npc.Recollections["aid"].MentionedAt != 0 || npc.LastSpokeAt != 0 || ok.OwnerOf("gate") != npc.Id)
            throw new Exception("Lost state on restore.");

        var zero = JObject.Parse(saved);
        zero["Trust"]["Initial"] = 0;
        using var distrustful = Load(zero.ToString(Formatting.None), new WorkBoard());
        if (distrustful.Trust.Get("stranger") != 0) throw new Exception("Zero trust changed on restore.");

        int rejected = 0;
        foreach (var field in new[] { "Journal.History", "Trust.Links", "Emotions.Active", "Recollections", "Preferences",
                                      "LastSpokeAt", "Journal.Capacity", "Trust.Initial" })
        foreach (bool remove in new[] { true, false })
        {
            var data = JObject.Parse(saved);
            var token = data.SelectToken(field, true);
            if (remove) token.Parent.Remove();
            else token.Replace(JValue.CreateNull());
            var board = new WorkBoard();
            try
            {
                using var bad = Load(data.ToString(Formatting.None), board);
                throw new Exception("Corrupt save accepted: " + field);
            }
            catch (Exception error) when (error is InvalidDataException ||
                field == "Journal.Capacity" && error is ArgumentOutOfRangeException ||
                // Unity's Newtonsoft reader can invoke the same rejecting constructor via reflection.
                newtonsoft && field == "Journal.Capacity" &&
                error is System.Reflection.TargetInvocationException { InnerException: ArgumentOutOfRangeException } ||
                (field == "Journal.Capacity" || field == "Trust.Initial") &&
                (error is JsonException || error is System.Text.Json.JsonException))
            {
                if (board.OwnerOf("gate") != null) throw new Exception("Corrupt save reserved a target");
                rejected++;
            }
        }
        Debug.Log($"UNITY_SAVE_PASS serializer={(newtonsoft ? "Newtonsoft" : "System.Text.Json")} normal=2 rejected={rejected}");
    }
}
