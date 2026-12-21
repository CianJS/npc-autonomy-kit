using Npc.Autonomy;
using Npc.LocalLlm;
using System.Diagnostics;

var offline = args.Contains("--offline");
var verify = args.Contains("--verify");
var free = args.Contains("--free");
var port = args.Length > 0 && int.TryParse(args[0], out var value) ? value : 18083;
using var model = offline ? null : new LlamaCppModel(port);
var service = verify ? new DialogueService(model, timeoutMilliseconds: 5000) : new DialogueService(model);
foreach (var scene in DialogueExamples.All())
{
    var timer = Stopwatch.StartNew();
    var reply = free
        ? await service.ReplyAsync(new DialoguePrompt(scene.Prompt.Scene, scene.Prompt.Voice), scene.Prompt.Choices[0])
        : await scene.SpeakAsync(service);
    timer.Stop();
    if (verify && !free)
    {
        var again = await scene.SpeakAsync(service);
        if (reply.Source != (offline ? DialogueSource.Disabled : DialogueSource.Model) ||
            again.Source != (offline ? DialogueSource.Disabled : DialogueSource.Cache) ||
            reply.Text != again.Text) throw new Exception($"{scene.Genre} {reply.Source}/{again.Source}");
    }
    Console.WriteLine($"{scene.Genre} {timer.ElapsedMilliseconds}ms {reply.Source} {reply.Text}");
}
