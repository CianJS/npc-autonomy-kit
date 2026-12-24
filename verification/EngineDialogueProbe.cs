using System;
using System.Threading.Tasks;
using Npc.Autonomy;
using Npc.Decision;
using Npc.Execution;
using Npc.LocalLlm;
using Npc.Memory;

public static class EngineDialogueProbe
{
    public static async Task<string> Run(int port, bool conversation = false)
    {
        var mainThread = Environment.CurrentManagedThreadId;
        if (conversation)
        {
            await NpcAgent.WarmUpSpeechAsync();
            if (Environment.CurrentManagedThreadId != mainThread) throw new Exception("Speech warm-up resumed off the game thread.");
        }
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
        bool workedDuringSpeech = false;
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
            workedDuringSpeech = await CheckAudience(service, mainThread);
        }
        return $"DIALOGUE_ENGINE_PASS genres={played.Count} offline={played.Count} model={played.Count} cache={played.Count} main_thread=true generated={(conversation ? 1 : 0)} work_while_pending={workedDuringSpeech}";
    }

    private static async Task<bool> CheckAudience(DialogueService service, int mainThread)
    {
        using var guest = new NpcAgent("guest");
        using var worker = new NpcAgent("worker");
        using var audience = new ReactionScene(1);
        guest.Observe(new Experience(1, 0, "player", "music", 40, Perception: PerceptionType.Witness));
        audience.Consider(guest, new[] { new Reaction("listen", 30, true) });
        var speaker = audience.NextSpeaker(5) ?? throw new Exception("No listener.");
        var chat = new Conversation(guest.Id, "player");
        var scene = new SpeechScene(new SpeechProfile("연우", "낯선 곡을 좋아하는 호기심 많은 여행자", "짧고 자연스러운 존댓말"),
            "player", "민호", "밤이 깊은 여관 홀에서 민호가 기타를 연주하고 있다.", Intent: "연주가 마음에 들어 곡의 이름을 묻는다.")
            { Focus = new SpeechFocus("곡", SpeechForm.Question) };
        var turn = audience.TryBeginSpeech(5, speaker, chat, scene, service) ?? throw new Exception("No reaction.");
        await Task.Yield();
        if (Environment.CurrentManagedThreadId != mainThread) throw new Exception("Off the game thread.");
        var duty = new Opportunity("serve", "tray", new Goal("work", 0), _ => Evaluation.Allow(10, "ready"), new ActionPolicy(2));
        worker.Pursue(new[] { duty }, _ => true);
        var wake = new WakeSchedule();
        wake.Schedule(worker.Id, 2);
        wake.AdvanceTo(2, 1, w => worker.AdvanceTo(w.Tick));
        if (!worker.TryComplete(worker.CurrentToken, a => a.TargetId == "tray")) throw new Exception("Lost work.");
        bool concurrent = !turn.Ready.IsCompleted;
        await turn.Ready;
        if (Environment.CurrentManagedThreadId != mainThread || guest.Tick != 0 ||
            !guest.TryPresentSpeech(turn, chat, scene, out _) || turn.Source != DialogueSource.Model)
            throw new Exception($"Audience, clock or thread failure: {turn.Source}");
        return concurrent;
    }
}
