using System;
using System.Threading.Tasks;
using Npc.Autonomy;
using Npc.LocalLlm;

public static class EngineDialogueProbe
{
    public static async Task<string> Run(int port, bool conversation = false)
    {
        var mainThread = Environment.CurrentManagedThreadId;
        var off = new DialogueService();
        using var model = new LlamaCppModel(port);
        var service = new DialogueService(model, timeoutMilliseconds: 5000);
        var played = new System.Collections.Generic.HashSet<string>();
        foreach (var scene in DialogueExamples.All())
        {
            var basic = await scene.SpeakAsync(off);
            var first = await scene.SpeakAsync(service);
            var cached = await scene.SpeakAsync(service);
            if (basic.Source != DialogueSource.Disabled || first.Source != DialogueSource.Model ||
                cached.Source != DialogueSource.Cache || cached.Text != first.Text ||
                Environment.CurrentManagedThreadId != mainThread)
                throw new Exception($"{scene.Genre} {basic.Source}/{first.Source}/{cached.Source} or wrong thread");
            played.Add(scene.Genre);
        }
        if (played.Count != 7 || !played.Contains("Rhythm")) throw new Exception("Missing genre");
        if (conversation)
        {
            using var npc = new NpcAgent("gardener");
            npc.Remember("gift", new Npc.Memory.Experience(1, 0, "player", "gift", 35, TargetId: npc.Id),
                15, new EmotionChange("반가움", 95, 1));
            var chat = new Conversation(npc.Id, "player");
            chat.Hear("player", "내가 작년 봄에 준 꽃이 뭐였지?");
            var scene = new SpeechScene(new SpeechProfile("아라", "수줍은 정원사", "친한 친구에게 반말"),
                "player", "민호", "정원에서 봄꽃을 보고 있다");
            var turn = npc.TryBeginSpeech(chat, scene, service, e => e.Kind == "gift" ? "지난봄 민호가 내게 들꽃을 줬다" : null)
                ?? throw new Exception("No conversation started");
            await turn.Ready;
            if (Environment.CurrentManagedThreadId != mainThread ||
                !npc.TryPresentSpeech(turn, chat, scene, out var result) || result?.Source != DialogueSource.Model ||
                !result.Text.Contains("들꽃") || chat.Lines.Count != 2)
                throw new Exception($"Free conversation, memory or thread failure: {turn.Source}");
        }
        return $"DIALOGUE_ENGINE_PASS genres={played.Count} offline={played.Count} model={played.Count} cache={played.Count} main_thread=true generated={(conversation ? 1 : 0)}";
    }
}
