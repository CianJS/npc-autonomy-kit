using System.Diagnostics;
using System.Text.Json;
using Npc.Autonomy;
using Npc.LocalLlm;

if (args.Length is < 2 or > 3 || args.Length == 3 && args[2] is not ("--chain" or "--gate"))
    throw new ArgumentException("Pass a loopback port, a new results file and optionally --chain or --gate.");
using var model = new LlamaCppModel(int.Parse(args[0]));
using var output = new StreamWriter(new FileStream(args[1], FileMode.CreateNew));
var all = DialogueExamples.All().ToArray();
var scenes = all.Take(6).ToArray();
if (!scenes.Select(s => s.Genre).SequenceEqual(new[] { "Rpg", "Cafe", "Survival", "Strategy", "Life", "Sports" }) ||
    !all.Skip(6).Any(s => s.Genre == "Rhythm")) throw new Exception("Missing or reordered scenes");
var uncached = new DialogueService(model, timeoutMilliseconds: 5000, cacheCapacity: 0);
var budget = new DialogueService(model, cacheCapacity: 0);
var normal = new DialogueService(model, timeoutMilliseconds: 5000);
await Measure("cold", uncached, 1);
if (args.Contains("--chain"))
{
    await TimeoutChain.Check(budget, output);
    return;
}
if (args.Contains("--gate"))
{
    await Measure("budget", budget, 24);
    await Measure("new-port", budget, all.Length - scenes.Length);
    return;
}
await Measure("select", uncached, 24);
await Measure("budget", budget, 24);
await Measure("free", uncached, 24);
await Measure("prime", normal, 6);
await Measure("cache", normal, 24);
await Measure("disabled", new DialogueService(), 24);

var crowded = new DialogueService(model);
var first = scenes[0].SpeakAsync(crowded);
var timer = Stopwatch.StartNew();
var crowd = Enumerable.Range(0, 128).Select(i => scenes[i % scenes.Length].SpeakAsync(crowded)).ToArray();
int immediate = crowd.Count(t => t.IsCompletedSuccessfully);
var lines = await Task.WhenAll(crowd);
timer.Stop();
var initial = await first;
int busy = lines.Count(l => l.Source == DialogueSource.Busy);
Console.WriteLine(FormattableString.Invariant(
    $"BURST count=128 immediate={immediate} busy={busy} total_ms={timer.Elapsed.TotalMilliseconds:F3} first={initial.Source}"));
if (immediate != 128 || busy != 128) throw new Exception("Unexpected backlog.");

async Task Measure(string mode, DialogueService service, int count)
{
    var timings = new List<double>();
    var results = new List<DialogueSource>();
    for (int i = 0; i < count; i++)
    {
        var scene = mode == "new-port" ? all[i + scenes.Length] : scenes[i % scenes.Length];
        var started = Stopwatch.GetTimestamp();
        var reply = mode == "free"
            ? await service.ReplyAsync(new DialoguePrompt(scene.Prompt.Scene, scene.Prompt.Voice), scene.Prompt.Choices[0])
            : await scene.SpeakAsync(service);
        double ms = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        timings.Add(ms);
        results.Add(reply.Source);
        output.WriteLine(JsonSerializer.Serialize(new {
            mode, genre = scene.Genre, ms, source = reply.Source.ToString(), text = reply.Text
        }));
        if (reply.Source is DialogueSource.Timeout or DialogueSource.Busy)
            await Task.Delay(100); // Separate trials so the server can process cancellation.
    }
    output.Flush();
    int onTime = results.Where((r, i) => r == DialogueSource.Model && timings[i] <= 700).Count();
    timings.Sort();
    var sources = string.Join(" ", results.GroupBy(r => r).Select(g => $"{g.Key}={g.Count()}"));
    Console.WriteLine(FormattableString.Invariant(
        $"DIALOGUE mode={mode} n={count} mean_ms={timings.Average():F3} p50_ms={timings[(count-1)/2]:F3} p95_ms={timings[(int)Math.Ceiling(count*.95)-1]:F3} max_ms={timings[^1]:F3} model_within_700ms={onTime} {sources}"));
    if (args.Contains("--gate") && mode == "budget" && onTime != count ||
        mode == "new-port" && results.Any(r => r != DialogueSource.Model) ||
        mode == "cache" && results.Any(r => r != DialogueSource.Cache) ||
        mode == "disabled" && results.Any(r => r != DialogueSource.Disabled) ||
        mode is "cold" or "select" or "prime" && results.Any(r => r != DialogueSource.Model))
        throw new Exception("Unexpected source in " + mode);
}
