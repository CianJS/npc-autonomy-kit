using Inn;
using Npc.Autonomy;
#if LOCAL_DIALOGUE
using Npc.LocalLlm;
#endif

bool greet = args.Contains("--greet");
bool share = args.Contains("--share");
bool verify = args.Contains("--verify");
if (args.Contains("--promise"))
{
    foreach (bool outgoing in new[] { false, true })
    foreach (var end in new[] { DealEnd.Kept, DealEnd.Broken, DealEnd.Excused })
    {
        var result = PromiseShift.Play("Inn", "혼자 서빙", "함께 서빙", "홀", outgoing, end, reload: true);
        Console.WriteLine($"{(outgoing ? "협업 선호" : "혼자 선호")} {end}  {result.Before} → {result.After}  신뢰 {result.Trust}  완료 {result.Effects}회");
    }
    return;
}
int port = Array.IndexOf(args, "--model");
#if LOCAL_DIALOGUE
using var local = port < 0 ? null : new LlamaCppModel(int.Parse(args[port + 1]));
IDialogueModel? model = local;
#else
if (port >= 0) throw new ArgumentException("모델 연결에는 -p:WithDialogue=true 빌드가 필요합니다.");
IDialogueModel? model = null;
#endif
if (!verify)
{
    bool play = args.Contains("--play");
    int shown = 0;
    void Present(IReadOnlyList<string> lines)
    {
        while (shown < lines.Count) Console.WriteLine(lines[shown++]);
    }
    bool Answer(IReadOnlyList<string> lines)
    {
        Present(lines);
        return Choose("장부부터 마친다", "지금 함께 나른다");
    }
    if (play)
    {
        Console.WriteLine("장날 아침입니다. 여관 주인 고담이 되어 먼저 할 일을 고르세요.");
        greet = Choose("음식을 나른다", "손님을 맞는다");
    }
    var scene = await InnScenes.RunAsync(new DialogueService(model), greet, share, play ? Answer : null);
    Present(scene.Lines);
    return;
}

int answers = 0;
var changeOfMind = await InnScenes.RunAsync(new DialogueService(), false, false, lines =>
{
    if (!lines[^1].StartsWith("누리: ", StringComparison.Ordinal)) throw new Exception("Unspoken request");
    return ++answers == 2;
});
if (answers != 2 || changeOfMind.Refusals != 1 || changeOfMind.GiftMentions != 1 ||
    changeOfMind.Served < 1 || changeOfMind.Lines.Any(s => s.Contains("계산대")))
    throw new Exception("Second answer was ignored");
Console.WriteLine("INN_INPUT_PASS responses=2 refusals=1");

// Keep the game input identical. Only the optional expression provider changes.
foreach (bool playerGreets in new[] { false, true })
foreach (bool playerHelps in new[] { false, true })
{
    var baseline = await InnScenes.RunAsync(new DialogueService(), playerGreets, playerHelps);
    if (baseline.FirstJob != (playerGreets ? "tidy" : "greet") ||
        (playerHelps ? baseline.Refusals != 0 : baseline.Refusals < 2) ||
        baseline.GiftMentions != 1 || baseline.Served < 1 || baseline.Sources.Length < 3 ||
        baseline.Sources.Any(s => s != DialogueSource.Disabled) || string.IsNullOrEmpty(baseline.State))
        throw new Exception("Unexpected inn outcome");
    Console.WriteLine($"INN_PASS first={baseline.FirstJob} share={playerHelps} refusals={baseline.Refusals} served={baseline.Served} trust={baseline.Trust} gifts={baseline.GiftMentions}");
    if (playerGreets || playerHelps) continue;

    async Task Check(DialogueService service, DialogueSource expected)
    {
        var replay = await InnScenes.RunAsync(service, playerGreets, playerHelps);
        if (baseline.State != replay.State || baseline.FirstJob != replay.FirstJob || baseline.Served != replay.Served ||
            baseline.Refusals != replay.Refusals || baseline.Trust != replay.Trust || baseline.GiftMentions != replay.GiftMentions ||
            baseline.Sources.Length != replay.Sources.Length || !replay.Sources.Contains(expected) ||
            replay.Sources.Any(source => source != expected && !(expected == DialogueSource.Timeout && source == DialogueSource.Busy)))
            throw new Exception($"Different game state or source for {expected}: {string.Join(",", replay.Sources)}");
        Console.WriteLine($"INN_REPLAY_PASS mode={expected} state_equal=true lines={replay.Sources.Length}");
    }

    if (model == null)
    {
        await Check(new DialogueService(new Stalled(), timeoutMilliseconds: 20), DialogueSource.Timeout);
        await Check(new DialogueService(new Disconnected()), DialogueSource.Unavailable);
    }
    else
    {
        var live = new DialogueService(model, timeoutMilliseconds: 5000);
        await Check(live, args.Contains("--disconnected") ? DialogueSource.Unavailable : DialogueSource.Model);
        if (!args.Contains("--disconnected")) await Check(live, DialogueSource.Cache);
    }
}

static bool Choose(string first, string second)
{
    Console.WriteLine($"  1. {first}    2. {second}");
    for (;;)
    {
        var answer = Console.ReadLine();
        if (answer is "1" or "2") return answer == "2";
        if (answer == null) throw new EndOfStreamException("입력이 끝났습니다.");
        Console.WriteLine("1 또는 2를 입력하세요.");
    }
}

sealed class Stalled : IDialogueModel
{
    public async Task<string?> GenerateAsync(DialoguePrompt prompt, CancellationToken cancellationToken)
    {
        await Task.Delay(Timeout.Infinite, cancellationToken);
        return null;
    }
}

sealed class Disconnected : IDialogueModel
{
    public Task<string?> GenerateAsync(DialoguePrompt prompt, CancellationToken cancellationToken) =>
        Task.FromException<string?>(new HttpRequestException("No local server"));
}
