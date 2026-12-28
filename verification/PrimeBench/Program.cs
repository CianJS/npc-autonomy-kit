using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Npc.Autonomy;
using Npc.LocalLlm;
using Npc.Memory;

// check                         모델 없이 장면, 시간 계산, 통과 조건을 확인한다.
// pairs <port> <pid> <rounds>   같은 서버에서 off, full, short를 비교한다.
// cold <port> <pid> off|full    막 켠 서버의 첫 대답 하나를 잰다.
string mode = args.Length > 0 ? args[0] : "";
if (mode == "check")
{
    await SelfCheck.Run();
    Console.WriteLine($"PRIME_CHECK_PASS cases={Case.All.Length} model=none");
    return 0;
}
if (args.Length != 4 || mode is not ("pairs" or "cold") || mode == "cold" && args[3] is not ("off" or "full"))
    throw new ArgumentException("check | pairs <port> <pid> <rounds> | cold <port> <pid> off|full");

int port = int.Parse(args[1]);
using var server = Process.GetProcessById(int.Parse(args[2]));
using var raw = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
    { BaseAddress = new($"http://127.0.0.1:{port}/"), Timeout = TimeSpan.FromSeconds(60) };
using var model = new LlamaCppModel(port);
bool passed = true;

if (mode == "cold")
{
    // 확인 요청이 서버를 데우지 않도록 첫 대답을 먼저 잰다. 두 서버의 문장은 measure-priming.ps1이 비교한다.
    var first = await Trial.Run(Case.All[0], args[3], model, server);
    first.Print("COLD", Case.All[0], Console.WriteLine);
    passed = first.Text != null && first.Prep == (args[3] == "off" ? "none" : "completed");
    passed &= await Step("probe", Probe);
}
else
{
    int rounds = int.Parse(args[3]);
    string[][] orders = [["off", "full", "short"], ["full", "short", "off"], ["short", "off", "full"]];
    var rows = new List<(Case, Dictionary<string, Trial>)>();
    // 토큰 하나짜리 준비가 기대대로 동작하지 않으면 준비 방식 자체를 확인할 수 없으므로 재지 않는다.
    passed = await Step("probe", Probe);
    int turn = 0;
    for (int round = 0; passed && round < rounds; round++)
        foreach (var item in Case.All)
        {
            var row = new Dictionary<string, Trial>();
            foreach (var arm in orders[turn++ % orders.Length])
            {
                // 앞 측정이 남긴 캐시를 모든 방식에서 똑같이 지운다.
                if (!(passed = await Step("reset", async () => { await Reset(); return true; }))) break;
                row[arm] = await Trial.Run(item, arm, model, server);
                row[arm].Print("TRIAL", item, Console.WriteLine);
            }
            if (!passed) break;
            rows.Add((item, row));
            foreach (var arm in new[] { "full", "short" })
                Console.WriteLine($"PAIR case={item.Name} arm={arm} verdict={Trial.Judge(item, row["off"], row[arm])}");
        }
    passed &= Trial.Report(rows, Case.All.Length * rounds, Console.WriteLine);
}
Console.WriteLine(passed ? "PRIME_DONE" : "PRIME_FAIL");
return passed ? 0 : 1;

// 측정용 요청이 실패해도 그때까지의 결과를 남긴다.
static async Task<bool> Step(string name, Func<Task<bool>> run)
{
    try { return await run(); }
    catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException)
    {
        Console.WriteLine($"STEP_FAIL step={name} outcome={Trial.Outcome(ex, false)}");
        return false;
    }
}

async Task<bool> Probe()
{
    await Reset();
    var known = string.Concat(Enumerable.Repeat("여관 마당에는 오래된 감나무가 한 그루 있다.\n", 8));
    const int limit = 1; // LlamaCppModel의 준비 조각과 같다.
    var read = await Complete(known, limit);
    var reuse = await Complete(known + "누리가 말했다.", 1);
    var (predicted, evaluated, cached) = (Number(read, "tokens_predicted"), Timing(read, "prompt_n"), Timing(reuse, "cache_n"));
    bool holds = Trial.ProbeHolds(limit, predicted, evaluated, cached);
    Console.WriteLine($"PROBE n_predict={limit} holds={holds} predicted={Show(predicted)} read={Show(evaluated)} " +
        $"next_read={Show(Timing(reuse, "prompt_n"))} next_cached={Show(cached)}");
    return holds;
}

static string Show(double? value) => value?.ToString("0") ?? "missing";
static double? Number(JsonElement json, string name) =>
    json.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetDouble() : null;
static double? Timing(JsonElement json, string name) =>
    json.TryGetProperty("timings", out var timings) && timings.ValueKind == JsonValueKind.Object ? Number(timings, name) : null;

// 슬롯이 하나이고 --cache-ram 0이므로, 앞부분이 다른 짧은 글 하나면 이전 캐시를 쓸 수 없다.
Task Reset() => Complete("측정 사이를 나누는 글.", 1);

async Task<JsonElement> Complete(string prompt, int limit)
{
    using var body = new StringContent(JsonSerializer.Serialize(new { prompt, n_predict = limit, temperature = 0, cache_prompt = true }),
        Encoding.UTF8, "application/json");
    using var response = await raw.PostAsync("completion", body);
    response.EnsureSuccessStatusCode();
    return JsonSerializer.Deserialize<JsonElement>(await response.Content.ReadAsStringAsync());
}

// 모두 지어낸 장면이다. History는 앞선 대화를 흉내 낸 고정 글이며 생성한 대사로 세지 않는다.
internal sealed record Case(string Name, SpeechProfile Profile, string Listener, string Situation, string? Memory,
    SpeechLine[] History, string Input)
{
    public SpeechScene Scene { get; } = new(Profile, "player", Listener, Situation);
    public string? Describe(Experience e) => Memory;

    public NpcAgent CreateSpeaker()
    {
        var npc = new NpcAgent("npc");
        npc.Remember("shared", new Experience(1, 0, "player", "shared", 40, TargetId: npc.Id), 15, new("반가움", 70, 1));
        return npc;
    }

    private static SpeechLine You(string text) => new("player", text);
    private static SpeechLine Npc(string text) => new("npc", text);

    public static readonly Case[] All =
    [
        new("inn", new("누리", "낯을 가리는 여관 직원", "부드러운 존댓말"), "민호", "저녁 손님을 맞으려고 식탁을 닦고 있다",
            "민호가 지난 장날에 내게 귤을 줬다", [], "비가 오는데 오늘 손님이 많이 올까요?"),
        new("garden", new("아라", "장난기 많은 정원사", "친한 친구에게 반말"), "지수", "온실에서 토마토 모종을 옮겨 심고 있다",
            null, [You("뭐 해?"), Npc("모종을 옮기는 중이야.")], "나도 도와줄까? 흙은 어디까지 채우면 돼?"),
        new("smith", new("도윤", "무뚝뚝하지만 정이 많은 대장장이", "짧은 반말"), "여행자", "화로 앞에서 부러진 낫을 고치고 있다",
            "여행자가 내 풀무를 고쳐 줬다", [You("안녕하세요."), Npc("왔어?"), You("낫이 부러졌네요."), Npc("금방 고쳐.")],
            "저도 칼을 하나 맡기고 싶은데 며칠이나 걸려요?"),
        new("library", new("서연", "차분하고 꼼꼼한 사서", "정중한 존댓말"), "하린", "반납된 책을 책장에 꽂고 있다",
            null, [], "별자리 이야기가 나오는 책을 읽고 싶어요."),
        new("harbor", new("태오", "느긋한 뱃사공", "편안한 존댓말"), "유진", "바람이 거세 배를 묶어 두고 쉬고 있다",
            "유진이 어제 내게 따뜻한 차를 줬다", [You("바람이 세네요."), Npc("그래서 쉬고 있어요.")], "그럼 섬에는 언제쯤 건너갈 수 있어요?")
    ];
}
