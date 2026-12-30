using System.Diagnostics;
using System.Text.Json;
using Npc.Autonomy;
using Npc.Decision;
using Npc.LocalLlm;
using Npc.Memory;

var port = args.Length > 0 && int.TryParse(args[0], out int p) ? p : 18083;
bool offline = args.Contains("--offline");
var verify = args.Contains("--verify");
bool schedule = args.Contains("--schedule");
string? workerPath;
int gpuLayers, threads;
try
{
    workerPath = Value("--paced");
    gpuLayers = Number("--gpu-layers", 33, 0, 33);
    threads = Number("--threads", 2, 1, 64);
    if (workerPath == null && (args.Contains("--gpu-layers") || args.Contains("--threads")))
        throw new ArgumentException("--gpu-layers와 --threads는 --paced와 함께 지정하세요.");
    if (workerPath != null && (offline || args.Contains("--single-sentence") || int.TryParse(args[0], out _)))
        throw new ArgumentException("--paced는 포트 번호, --offline, --single-sentence와 함께 쓸 수 없습니다.");
    if (schedule && (offline || new[] { "--social", "--own-plan", "--reasons", "--promises", "--partner", "--change", "--pair", "--compare" }.Any(f => args.Contains(f))))
        throw new ArgumentException("--schedule은 --offline이나 다른 장면과 함께 쓸 수 없습니다.");
}
catch (ArgumentException ex)
{
    Console.Error.WriteLine(ex.Message);
    Environment.ExitCode = 2;
    return;
}

if (workerPath != null) Console.WriteLine("모델 작업자를 시작합니다.");
var startup = Stopwatch.StartNew();
using var paced = workerPath == null ? null : await PacedLlamaCppModel.StartAsync(workerPath, gpuLayers, threads);
if (verify && paced != null)
    Console.WriteLine($"PACED_START ms={startup.ElapsedMilliseconds} gpu_layers={gpuLayers} threads={threads}");
// 검사가 실패해도 끝날 때 한 번 출력한다.
using var totals = verify && paced != null ? new PacedTotals(paced) : null;
using var http = paced == null ? new LlamaCppModel(port, args.Contains("--single-sentence")) : null;
IDialogueModel model = paced ?? (IDialogueModel)http!;
if (!offline)
{
    var warmup = Stopwatch.StartNew();
    await NpcAgent.WarmUpSpeechAsync();
    if (verify) Console.WriteLine($"SPEECH_WARMUP ms={warmup.ElapsedMilliseconds}");
}
if (schedule)
{
    await ScheduledScene.Run(model, verify);
    return;
}
var service = new DialogueService(offline ? null : model);
if (args.Contains("--social"))
{
    await SocialScene.Run(service, offline, verify, args.Contains("--change"));
    return;
}
if (args.Contains("--own-plan"))
{
    await OwnPlanScene.Run(service, offline, verify);
    return;
}
if (args.Contains("--reasons"))
{
    var said = await ReasonScene.Run(service, offline);
    if (verify && said.Count != (offline ? 0 : 5)) throw new Exception("Unexpected speech results.");
    return;
}
if (args.Contains("--promises"))
{
    int said = await PromiseScene.Run(service, offline);
    if (verify && said != (offline ? 0 : 4)) throw new Exception("Unexpected speech results.");
    return;
}
if (args.Contains("--partner"))
{
    // 하나만 고른다. 없으면 다미가 일을 맡은 뒤에 돕는다.
    var help = args.Contains("--early-help") ? PlayerHelp.EnRoute : args.Contains("--words-only") ? PlayerHelp.WordsOnly
        : args.Contains("--no-help") ? PlayerHelp.None : PlayerHelp.AfterHandoff;
    int said = await PartnerScene.Run(service, offline, help);
    if (verify && said != (offline ? 0 : 2)) throw new Exception("Unexpected speech results.");
    return;
}
var lines = new List<(string Stage, string Text)>();
var timings = new List<long>();
using var queue = new SpeechScheduler(service, timeoutMilliseconds: 12000, lifetimeMilliseconds: 12000);

async Task<bool> Speak(string stage, NpcAgent actor, Conversation conversation, SpeechScene scene,
    Func<Experience, string?>? describe = null)
{
    var timer = Stopwatch.StartNew();
    int limited = http?.BudgetedReplies ?? 0;
    var turn = queue.Request(actor, conversation, scene, describe: describe);
    if (turn == null) return false;
    while (!turn.Ready.IsCompleted)
    {
        queue.Pump();
        if (!turn.Ready.IsCompleted) await Task.Delay(1);
    }
    await turn.Ready;
    bool shown = actor.TryPresentSpeech(turn, conversation, scene, out var result);
    if (verify)
    {
        long elapsed = timer.ElapsedMilliseconds;
        timings.Add(elapsed);
        Console.WriteLine($"SPEECH stage={stage} source={turn.Source} shown={shown} ms={elapsed}");
        if (http?.BudgetedReplies > limited) Console.WriteLine($"BUDGET_SENTENCE stage={stage}");
    }
    if (!shown)
    {
        Console.WriteLine($"({scene.Speaker.Name}의 답을 표시하지 못했습니다. {turn.Source})");
        return false;
    }
    if (verify) lines.Add((stage, result!.Text));
    Console.WriteLine($"{scene.Speaker.Name}  {result!.Text}");
    return true;
}

async Task Pair()
{
    using var nuri = new NpcAgent("nuri");
    using var dami = new NpcAgent("dami");
    var pair = new Conversation(nuri.Id, dami.Id);
    var hall = new SpeechProfile("누리", "부지런하지만 낯을 가리는 여관 직원", "부드러운 존댓말");
    var kitchen = new SpeechProfile("다미", "시원시원한 주방 동료", "친근한 존댓말");
    nuri.Remember("together", new(1, 0, dami.Id, "help", 50, TargetId: nuri.Id), 20, new("고마움", 60, 1));
    dami.Observe(new(1, 0, nuri.Id, "rush", 40, TargetId: dami.Id), 10, new("걱정", 60, 1));
    const int orders = 4, capacity = 2;
    const string room = "손님에게 국밥 네 그릇을 내야 하는데 나 혼자서는 두 그릇만 들 수 있다";
    Console.WriteLine($"[여관] {room}.");
    var goal = new Goal("serve", 10);
    var plan = nuri.Decide(new Opportunity[] {
        new("alone", "tray", goal, _ => Evaluation.Allow(50, "solo")),
        new("ask", dami.Id, goal, _ => orders > capacity
            ? Evaluation.Allow(nuri.Trust.Get(dami.Id), "heavy") : Evaluation.Block("light"))
    });
    if (plan.Selected?.Id != "ask") throw new Exception("Expected a request for help.");
    var a = new SpeechScene(hall, dami.Id, kitchen.Name, room, Intent: "다미에게 남은 국밥 두 그릇 서빙을 부탁");
    // 대사 생성이 실패해도 게임은 같은 소유권과 완료 규칙으로 진행한다.
    if (!nuri.TryStart(plan, _ => true)) throw new Exception("Request not started.");
    var handoff = nuri.Ask(nuri.CurrentToken, "ask", dami, new Opportunity[] {
        new("accept", "tray", goal, _ => Evaluation.Allow(60, "available"))
    }, "accept", "tray", _ => true);
    if (handoff.Status != HandoffStatus.Accepted || !dami.TryComplete(dami.CurrentToken, _ => true))
        throw new Exception("Request was not accepted.");
    bool spoken = await Speak("pair", nuri, pair, a, e => e.Kind == "help" ? "어제 다미가 내 서빙을 도와줬다" : null);
    var b = new SpeechScene(kitchen, nuri.Id, hall.Name, "국밥을 나르는 동료 누리가 도움을 청했다",
        Intent: "내가 남은 두 그릇을 직접 나르겠다고 수락");
    bool answered = spoken && await Speak("pair", dami, pair, b);
    int served = 0;
    foreach (var worker in new[] { nuri, dami })
    {
        var task = worker.Decide(new Opportunity[] { new("carry", "tray", goal, _ => Evaluation.Allow(60, "ready")) });
        if (!worker.TryStart(task, _ => true) || !worker.TryComplete(worker.CurrentToken, _ => true))
            throw new Exception("Tray was not delivered.");
        served += capacity;
    }
    if (served != orders) throw new Exception("Incorrect order count.");
    if (offline)
    {
        if (pair.Lines.Count != 0 || nuri.LastSpokeAt != null) throw new Exception("Unexpected speech.");
        Console.WriteLine($"CONVERSATION_OFFLINE_PASS served={served} lines={pair.Lines.Count}");
        return;
    }
    const string done = "두 사람이 서빙을 모두 마치고 영업을 끝냈다. 이제 퇴근 시간이다";
    nuri.Remember("served", new(2, 0, dami.Id, "served", 75, TargetId: nuri.Id), 5, new("기쁨", 80, 1));
    dami.Observe(new(2, 0, nuri.Id, "served", 75, TargetId: dami.Id), 5, new("뿌듯함", 80, 1));
    if (answered && await Speak("pair", nuri, pair, a with { Situation = done, Intent = "다미의 도움에 감사" },
            e => e.Kind == "served" ? "다미가 방금 내 일을 나눠 맡아 줬다" : null))
        await Speak("pair", dami, pair, b with { Situation = done, Intent = "누리에게 퇴근 인사" });
    if (verify && pair.Lines.Count != 4) throw new Exception("Incomplete NPC conversation.");
}

async Task Compare()
{
    var common = Encounter.All[0] with
    {
        Situation = "장사를 마치고 저녁 산책을 준비하고 있다",
        Memory = "사장님이 지난 장날에 내게 파란 목도리를 선물했다"
    };
    async Task Contrast(string name, string question, Encounter first, Encounter second)
    {
        Console.WriteLine($"[{name}] {first.Player}  {question}");
        foreach (var sample in new[] { first, second })
        {
            using var actor = sample.CreateSpeaker();
            var chat = new Conversation(actor.Id, sample.Scene.Listener);
            chat.Hear(sample.Scene.Listener, question);
            await Speak(name, actor, chat, sample.Scene, sample.Describe);
        }
    }
    await Contrast("memory", common.Question, common, common with { Memory = "사장님이 지난 장날에 내게 빨간 모자를 선물했다" });
    await Contrast("emotion", "지금 기분이 어때?", common, common with { Feeling = "서운함" });
    var busy = common with { Situation = "밀린 주문이 많아 주방을 떠날 수 없다" };
    await Contrast("situation", "지금 뭐 하고 있어?", common, busy);
    await Contrast("personality", "처음 보는 손님한테 먼저 말 거는 거 좋아해?",
        common with { Profile = common.Profile with { Personality = "사람을 좋아하는 활달한 여관 직원" } },
        common with { Profile = common.Profile with { Personality = "낯을 많이 가리는 수줍은 여관 직원" } });

    // 산책 초대의 수락 여부는 모델이 아닌 실제 게임 결정에 따른다.
    foreach (var sample in new[] { common, busy })
    {
        using var actor = sample.CreateSpeaker();
        var chat = new Conversation(actor.Id, sample.Scene.Listener);
        const string input = "지금 잠깐 산책하러 갈 수 있어?";
        chat.Hear(chat.Second, input);
        var plan = actor.Decide(new Opportunity[] { new("invite", "outside", new Goal("rest", 1), _ =>
            sample == busy ? Evaluation.Refuse("orders") : Evaluation.Allow(40, "free")) },
            request: "invite", requester: chat.Second);
        bool accept = plan.Decision.Command == CommandResult.Accepted;
        if (accept != (sample == common)) throw new Exception("Bad invitation decision.");
        if (!accept) actor.Invalidate();
        else if (!actor.TryStart(plan, _ => true) || !actor.TryComplete(actor.CurrentToken, _ => true))
            throw new Exception("Invitation not processed.");
        Console.WriteLine($"[walk {plan.Decision.Command}] {sample.Player}  {input}");
        var scene = sample.Scene with { Intent = accept ? "산책 초대 수락" : "주문이 밀려 지금은 산책 초대 거절",
            RequestOutcome = plan.Decision.Command };
        await Speak("walk", actor, chat, scene, sample.Describe);
    }
}

if (offline) { await Pair(); return; }
if (verify)
{
    foreach (var sample in Encounter.All)
    {
        using var actor = sample.CreateSpeaker();
        var dialogue = new Conversation(actor.Id, sample.Scene.Listener);
        Console.WriteLine($"[{sample.Genre}] {sample.Player}  {sample.Question}");
        dialogue.Hear(sample.Scene.Listener, sample.Question);
        await Speak(sample.Genre, actor, dialogue, sample.Scene, sample.Describe);
        if (sample.Genre != "Inn") continue;
        var save = JsonSerializer.Serialize(dialogue.Capture());
        var npcSave = JsonSerializer.Serialize(actor.Capture("inn"));
        var resumed = Conversation.Restore(actor.Id, sample.Scene.Listener,
            JsonSerializer.Deserialize<ConversationSnapshot>(save)!);
        using var restored = NpcAgent.Restore("inn", actor.Id, JsonSerializer.Deserialize<AgentSnapshot>(npcSave)!);
        const string next = "그 선물은 어디에 달아 두고 싶어?";
        Console.WriteLine($"[불러오기] {sample.Player}  {next}");
        resumed.Hear(sample.Scene.Listener, next);
        await Speak("resume", restored, resumed, sample.Scene, sample.Describe);
    }
    await Pair();
    await Compare();
    if (http != null) Console.WriteLine($"SPEECH_BUDGET single={http.BudgetedReplies}");
    ConversationChecks.Check(lines);
    timings.Sort();
    Console.WriteLine($"CONVERSATION_PASS scenes={Encounter.All.Length} replies={lines.Count} selection=0 " +
        $"median_ms={timings[timings.Count/2]} p95_ms={timings[(int)Math.Ceiling(timings.Count * .95) - 1]} max_ms={timings[^1]}");
    return;
}

if (args.Contains("--pair")) { await Pair(); return; }
if (args.Contains("--compare")) { await Compare(); return; }

var game = Encounter.All.FirstOrDefault(e => args.Contains(e.Genre, StringComparer.OrdinalIgnoreCase)) ?? Encounter.All[0];
using var speaker = game.CreateSpeaker();
var talk = new Conversation(speaker.Id, game.Scene.Listener);
// PowerShell 7 파이프는 UTF-8이다. 대화형 콘솔의 입력 코드 페이지는 그대로 둔다.
using var redirected = Console.IsInputRedirected ? new StreamReader(Console.OpenStandardInput(), System.Text.Encoding.UTF8) : null;
var reader = redirected ?? Console.In;
using var left = new CancellationTokenSource();
Console.WriteLine($"[{game.Genre}] {game.Situation}. 당신은 {game.Player}입니다.");
Console.WriteLine($"{game.Profile.Name}에게 말을 걸어 보세요. 빈 줄을 입력하면 대화를 마칩니다.");
while (true)
{
    Console.Write($"{game.Player}  ");
    if (redirected == null)
        speaker.TryPrepareSpeech(talk, game.Scene, service, game.Describe, cancellationToken: left.Token);
    var input = reader.ReadLine()?.Trim();
    if (string.IsNullOrEmpty(input)) { left.Cancel(); break; }
    try { talk.Hear(game.Scene.Listener, input); }
    catch (ArgumentException) { Console.WriteLine("특수 구분자 없이 192자 이내의 한 줄로 입력하세요."); continue; }
    await Speak(game.Genre, speaker, talk, game.Scene, game.Describe);
}

string? Value(string name)
{
    int index = Array.IndexOf(args, name);
    if (index < 0) return null;
    if (Array.LastIndexOf(args, name) != index || index + 1 == args.Length || args[index + 1].StartsWith("--", StringComparison.Ordinal))
        throw new ArgumentException($"{name}은(는) 값과 함께 한 번만 지정하세요.");
    return args[index + 1];
}

int Number(string name, int fallback, int min, int max)
{
    var text = Value(name);
    if (text == null) return fallback;
    return int.TryParse(text, out int number) && number >= min && number <= max ? number
        : throw new ArgumentException($"{name}에는 {min}부터 {max}까지의 정수를 지정하세요.");
}

// 작업자가 보고한 합계다. 이 콘솔 예제는 렌더링하지 않으므로 ReportFrame을 부르지 않는다.
internal sealed class PacedTotals(PacedLlamaCppModel model) : IDisposable
{
    public void Dispose() => Console.WriteLine($"PACED_STATS requests={model.CompletedRequests} tokens={model.TotalTokens} " +
        $"steps={model.TotalSteps} waits={model.TotalWaits} wait_ms={model.TotalWaitMilliseconds:0.0} frame_reports=0");
}
