using System;
using System.Threading.Tasks;
using Npc.Autonomy;
using Npc.LocalLlm;

public static class EngineDialogueProbe
{
    public static async Task<string> Run(int port)
    {
        var mainThread = Environment.CurrentManagedThreadId;
        var off = new DialogueService();
        using var model = new LlamaCppModel(port);
        var service = new DialogueService(model, timeoutMilliseconds: 5000);
        int count = 0;
        foreach (var scene in DialogueExamples.All())
        {
            var basic = await scene.SpeakAsync(off);
            var first = await scene.SpeakAsync(service);
            var cached = await scene.SpeakAsync(service);
            if (basic.Source != DialogueSource.Disabled || first.Source != DialogueSource.Model ||
                cached.Source != DialogueSource.Cache || cached.Text != first.Text ||
                Environment.CurrentManagedThreadId != mainThread)
                throw new Exception($"{scene.Genre} {basic.Source}/{first.Source}/{cached.Source} or wrong thread");
            count++;
        }
        if (count != 6) throw new Exception("Missing genre");
        return "DIALOGUE_ENGINE_PASS genres=6 offline=6 model=6 cache=6 main_thread=true";
    }
}
