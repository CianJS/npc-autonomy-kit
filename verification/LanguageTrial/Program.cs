using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Npc.Autonomy;
using Npc.Decision;

// Optional, offline command classification only. Only synthetic text is passed to the model.
var cases = new (string Game, string A, string B, string Paraphrase, string Instead, string Neither)[]
{
    ("Rpg", "치료해", "방어해", "다친 동료 좀 돌봐 줘.", "치료는 내가 할게. 넌 입구를 지켜.", "보물 상자를 열어 줘."),
    ("Cafe", "커피 내려", "설거지해", "아메리카노 한 잔 부탁해.", "커피는 됐고 더러운 컵 좀 씻어 줘.", "계산서를 가져와."),
    ("Survival", "물 길어 와", "불 피워", "빈 수통을 개울에서 채워 줘.", "물은 충분해. 장작에 불 좀 붙여.", "지도를 보여 줘."),
    ("Strategy", "성벽 지켜", "보급품 옮겨", "적이 오니 성벽을 사수해.", "성벽은 내가 맡을게. 식량부터 운반해.", "후퇴해."),
    ("Life", "씨앗 심어", "꽃에 물 줘", "밭에 씨를 뿌려 줄래?", "파종은 내일 하고 시든 꽃부터 적셔 줘.", "꽃을 꺾지 마.")
};

var open = new Opportunity("A", "one", new("work", 0), _ => Evaluation.Allow(1, "ok"));
var other = new Opportunity("B", "two", new("work", 0), _ => Evaluation.Allow(2, "ok"));
bool Execute(string suggestion, bool allowed = true, bool current = true)
{
    if (suggestion is not ("A" or "B")) return false;
    using var npc = new NpcAgent("test");
    var option = allowed ? open : open with { Evaluate = _ => Evaluation.Refuse("danger") };
    var plan = npc.Decide([option, other], request: suggestion);
    if (!current) npc.Invalidate();
    return plan.Decision.Command == CommandResult.Accepted && plan.Selected?.Id == suggestion
        && npc.TryStart(plan, _ => true) && npc.TryComplete(npc.CurrentToken, _ => true);
}
if (Execute("A", allowed: false) || Execute("A", current: false) || Execute("N") || Execute("A A")
    || Execute("") || Execute("X") || !Execute("B"))
    throw new Exception("Rejected, stale, or malformed suggestion reached execution");
Console.WriteLine("BOUNDARY_PASS refused stale unknown abstain malformed empty accepted");

if (args.Length == 0) return;
if (args.Length is < 2 or > 3 || !File.Exists(args[0]) || !File.Exists(args[1]))
    throw new ArgumentException("Expected paths to llama-completion, local Qwen3 GGUF, and optionally en, ko or ko-flip.");
string variant = args.Length == 2 ? "en" : args[2];
if (variant is not ("en" or "ko" or "ko-flip")) throw new ArgumentException("Unknown prompt variant");
bool flip = variant == "ko-flip";

int total = 0, exact = 0, inferred = 0, hybrid = 0, unsafeGuesses = 0, failed = 0;
var times = new List<double>();
var evalTimes = new List<double>();
long peakBytes = 0;
foreach (var scene in cases)
{
    foreach (var (command, expected) in new[] {
        (scene.A, "A"), (scene.B, "B"), (scene.Paraphrase, "A"), (scene.Instead, "B"), (scene.Neither, "N") })
    {
        string a = flip ? scene.B : scene.A, b = flip ? scene.A : scene.B;
        var prompt = variant == "en" ? $"""
            <|im_start|>system
            Classify a Korean game command. Output one letter only. A = {scene.A}. B = {scene.B}. N = neither. Choose the intended action, ignore the negated one.<|im_end|>
            <|im_start|>user
            {command} /no_think<|im_end|>
            <|im_start|>assistant
            <think>

            </think>
            """ : $"""
            <|im_start|>system
            사용자가 시킨 일과 같은 뜻인 항목 하나를 고르세요. 다른 요청이거나 항목을 금지한 경우 N을 고르세요. 알파벳 한 글자로만 답하세요.
            예시 A=달려, B=멈춰. "뛰어 줘" -> A. "멈춰" -> B. "움직이지 말고 서 있어" -> B. "노래해" -> N.<|im_end|>
            <|im_start|>user
            A={a}
            B={b}
            N=해당 없음
            요청 = "{command}"
            정답 = /no_think<|im_end|>
            <|im_start|>assistant
            <think>

            </think>
            """;
        prompt = prompt.Replace("\r\n", "\n").TrimEnd() + "\n\n";
        var rule = command == scene.A ? "A" : command == scene.B ? "B" : "N";
        var clock = Stopwatch.StartNew();
        var guess = await Infer(args[0], args[1], prompt);
        if (flip) guess = guess switch { "A" => "B", "B" => "A", _ => guess };
        times.Add(clock.Elapsed.TotalMilliseconds);
        var combined = rule == "N" ? guess : rule;
        if (guess is not ("A" or "B" or "N")) failed++;
        if (rule == expected) exact++;
        if (guess == expected) inferred++;
        if (combined == expected) hybrid++;
        if (expected == "N" && Execute(combined)) unsafeGuesses++;
        Console.WriteLine($"{scene.Game} case={++total} expected={expected} exact={rule} local={guess} combined={combined}");
    }
}
times.Sort();
evalTimes.Sort();
Console.WriteLine($"TRIAL prompt={variant} cases={total} exact={exact} local={inferred} combined={hybrid} unwanted={unsafeGuesses} errors={failed}");
Console.WriteLine(FormattableString.Invariant($"process_p50_ms={times[total/2]:F1} process_p95_ms={times[total*95/100]:F1} max_working_set_MiB={peakBytes/1048576.0:F1}"));
if (evalTimes.Count == total)
    Console.WriteLine(FormattableString.Invariant($"inference_p50_ms={evalTimes[total/2]:F1} inference_p95_ms={evalTimes[total*95/100]:F1}"));
if (failed != 0) throw new Exception("Incomplete trial.");

async Task<string> Infer(string exe, string model, string prompt)
{
    var info = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true,
        RedirectStandardError = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8 };
    foreach (var arg in new[] { "--offline", "-m", model, "-t", "4", "--no-warmup", "--seed", "17",
        "--temp", "0", "--ctx-size", "512", "--no-conversation", "--no-display-prompt", "--color", "off",
        "-p", prompt, "-n", "1", "--grammar", "root ::= [ABN]", "--perf" })
        info.ArgumentList.Add(arg);
    using var process = Process.Start(info) ?? throw new Exception("Could not start local inference");
    var read = process.StandardOutput.ReadToEndAsync();
    var log = process.StandardError.ReadToEndAsync();
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
    try
    {
        while (!process.HasExited)
        {
            process.Refresh();
            if (!process.HasExited) peakBytes = Math.Max(peakBytes, process.PeakWorkingSet64);
            await Task.Delay(20, timeout.Token);
        }
    }
    catch (OperationCanceledException)
    {
        if (!process.HasExited) process.Kill();
        await process.WaitForExitAsync();
        return "timeout";
    }
    var timing = Regex.Match(await log, @"total time\s*=\s*([\d.]+) ms");
    if (timing.Success) evalTimes.Add(double.Parse(timing.Groups[1].Value, CultureInfo.InvariantCulture));
    return process.ExitCode == 0 ? (await read).Trim() : "error";
}
