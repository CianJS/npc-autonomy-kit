#:project ../../src/Npc.LocalLlm/Npc.LocalLlm.csproj
#:property PublishAot=false
#:property TreatWarningsAsErrors=true

using System.Diagnostics;
using System.Text.Json;
using Npc.Autonomy;
using Npc.LocalLlm;
using Npc.Memory;

// Replay the speech request after the game selected an action. Run from the repository root.
bool showTime = args.Length > 0 && args[0] == "--show-time";
if (showTime) args = args[1..];
if (args.Length is < 1 or > 3 || !int.TryParse(args[0], out int port) || port is < 1 or > 65535)
{
    Console.Error.WriteLine("Usage: dotnet run --file docs/gameplay/Replay.cs -- [--show-time] PORT [GAME [INPUT]]");
    return 2;
}

var cases = JsonSerializer.Deserialize<Scene[]>(File.ReadAllText("docs/gameplay/inputs.json"),
    new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
if (args.Length >= 2) cases = cases.Where(c => c.Game == args[1]).ToArray();
if (cases.Length == 0 || args.Length == 3 && !cases[0].ReplyToPlayer)
{
    Console.Error.WriteLine("Check the game ID. Only player conversations accept a custom line.");
    return 2;
}

using var model = new LlamaCppModel(port, singleSentence: true);
var service = new DialogueService(model, cacheCapacity: 0);
int shown = 0;
foreach (var c in cases)
{
    using var npc = new NpcAgent(c.Actor);
    var chat = new Conversation(c.Actor, "player");
    npc.Remember("incident", new Experience(1, 0, "player", c.Cause, 40, TargetId: npc.Id),
        c.TrustDelta, new EmotionChange(c.Mood, 60, 1));
    if (c.ReplyToPlayer)
    {
        try { chat.Hear("player", args.Length == 3 ? args[2] : c.Input); }
        catch (ArgumentException)
        {
            Console.Error.WriteLine("Use a short, nonempty line of plain text (up to 192 characters).");
            return 2;
        }
    }
    var scene = new SpeechScene(c.Profile, "player", c.Other, c.Situation, Intent: c.Intent)
    {
        Focus = new SpeechFocus(c.Topic, Enum.Parse<SpeechForm>(c.Form), c.FirstPerson)
    };
    var watch = showTime ? Stopwatch.StartNew() : null;
    var turn = npc.TryBeginSpeech(chat, scene, service, timeoutMilliseconds: 10_000);
    if (turn != null) await turn.Ready;
    if (turn != null && npc.TryPresentSpeech(turn, chat, scene, out var line))
    {
        string duration = watch != null ? $" {watch.ElapsedMilliseconds}ms" : "";
        Console.WriteLine($"{c.Game} {c.Action} {line!.Source}{duration}  {c.Profile.Name}  {line.Text}");
        shown++;
    }
    else Console.Error.WriteLine($"{c.Game} rejected ({turn?.Source})");
}
return shown == cases.Length ? 0 : 1;

record Scene(string Game, string Actor, string Action, string Cause, SpeechProfile Profile,
    string Other, string Input, bool ReplyToPlayer, string Situation, string Intent, string Topic,
    string Form, bool FirstPerson, string Mood, int TrustDelta);
