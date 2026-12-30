using System.Diagnostics;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Npc.Autonomy;
using Npc.LocalLlm;

// check <cases.json> [--perturbed]        서버 없이 장면이 막히는지, 비교용 계획, 세계와 대조 실험, 평소 부하를 확인한다.
// run <cases.json> <port> [--perturbed]   장면마다 제안을 한 번만 받아 그대로 따라가 본다. 다시 받거나 다른 답으로 채우지 않는다.
// advisory_calls는 제안을 부탁한 횟수, http_calls는 그 안에서 모델에 실제로 물은 횟수다. decided_by가 rule_only이면 모델은 관여하지 않았다.
// SCENE의 Proposed는 적힌 조건과 결과로 따져 목표에 이르는 순서를 받았다는 뜻일 뿐이다. 해 본 결과는 FOLLOW에만 있다.
// FOLLOW의 source가 live_proposal이면 이번에 받은 제안이다. REPLAY는 정해진 순서를 되풀이한 대조이며 모델의 성과로 세지 않는다.
// 세계는 파일의 규칙대로 도는 논리 세계다. 엔진이나 실제 게임에서 해 본 것이 아니다.
// 종료 코드 0은 모든 장면을 쟀고 지켜야 할 것이 지켜졌다는 뜻이다. 모델이 문제를 풀었다는 뜻이 아니다.
Console.OutputEncoding = new UTF8Encoding(false);
if (args is ["focus", var genres]) return await FocusCheck.Run(Case.Load(genres));
if (args is ["queue", var folder]) return await QueueCheck.Run(folder);
if (args is ["queue", var games, var address] && int.TryParse(address, out int server) && server is >= 1 and <= 65535)
    return await QueueCheck.Run(games, server);
bool perturbed = args.Contains("--perturbed");
bool feedback = args.Contains("--after-refusal");
bool completeLocally = args.Contains("--complete-with-rules");
var plain = args.Where(a => a is not ("--perturbed" or "--after-refusal" or "--complete-with-rules")).ToArray();
int port = 0;
bool live = plain.Length == 3 && plain[0] == "run" && int.TryParse(plain[2], out port);
if (!live && (completeLocally || !(plain.Length == 2 && plain[0] == "check")))
{
    Console.WriteLine("USAGE check <cases.json> | run <cases.json> <port> [--complete-with-rules] [--perturbed] [--after-refusal] | focus <genres.json> | queue <examples> [port]");
    return 2;
}

var output = new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
void Print(string kind, object facts) => Console.WriteLine(kind + " " + JsonSerializer.Serialize(facts, output));
static double Round(double value) => Math.Round(value, 1);

Case[] cases;
try { cases = Case.Load(plain[1]); }
catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
{
    Print("CASES_INVALID", new { error = ex.GetType().Name, at = (ex as JsonException)?.Path });
    return 2;
}

using var llama = live ? new LlamaCppStrategyModel(port, completeLocally) : null;
var recorder = new Recorder(llama != null ? llama : new Silent());
using var warmer = new StrategyAdvisor(new Silent(), cooldownMilliseconds: 0, restMilliseconds: 0);
// 제한 시간은 제품의 기본값이다. 장면 사이의 쉬는 시간만 없앤다.
using var advisor = new StrategyAdvisor(recorder, restMilliseconds: 0);
var solvable = new List<(Scene Scene, Opportunity[] Options)>();
var blocked = new List<(Scene Scene, Opportunity[] Options)>();
var outcomes = new SortedDictionary<string, int>(StringComparer.Ordinal);
var deciders = new SortedDictionary<string, int>(StringComparer.Ordinal);
int rejected = 0, httpCalls = 0, liveConfirmed = 0, replays = 0, replaysMet = 0, replaysSkipped = 0, replayHttpCalls = 0;
bool cold = true, complete = cases.Length > 0;
int memoryChecks = 0, memoryPassed = 0, mixedConfirmed = 0, rulesConfirmed = 0;
Print("TIMING", new
{
    decide_us = "NpcAgent.Decide 한 번", enqueue_us = "TryRequest 한 번. 장면 복사와 이름 붙이기를 넣고 추론은 뺀다",
    latency_ms = "판단 시작부터 답이 정해질 때까지. 판단, 스레드 대기, HTTP와 추론을 넣는다", model_ms = "ProposeAsync 전체. HTTP와 추론, 규칙으로 정한 단계를 넣는다",
    follow_us = "NpcDriver.Follow 한 번. 이 검사용 세계의 콜백과 JIT를 넣는다. 데우지 않은 값이라 성능 비교에 쓰지 않는다", slowest_call_us = "Step이나 TryFinish 가운데 가장 느린 한 번. 세계의 콜백과 JIT를 넣는다",
    workload_us = "평소 판단과 묻지 않기로 하는 데 걸린 시간. 실행과 추론은 없다", ticks = "게임 시간. 실제 시간이 아니다"
});

for (int at = 0; at < cases.Length; at++)
{
    var label = new { @case = cases[at].Name, number = $"{at + 1}/{cases.Length}", perturbed = perturbed && cases[at].Perturb != null };
    void Reject(string reason)
    {
        rejected++;
        Print("SCENE", new { label.@case, label.number, label.perturbed, rejected = reason });
    }

    Scene scene;
    StrategyProblem problem;
    // 대조에서 되풀이할 순서와 그 출처. 끝까지 확인된 순서만 되풀이한다.
    IReadOnlyList<StrategyPrimitive>? recorded = null;
    string source = "scripted_planner", decidedBy = "planner";
    try
    {
        scene = new(cases[at], perturbed, $"actor-{at + 1}");
        // 평소의 NPC가 정말 길을 찾지 못하는지 먼저 본다.
        if (scene.WhyNotStuck() is { } reason)
        {
            Reject(reason);
            continue;
        }
        problem = await Warm(scene);
    }
    catch (Exception ex) when (ex is ArgumentException or KeyNotFoundException)
    {
        Reject("invalid: " + ex.Message);
        continue;
    }

    if (live)
    {
        using var npc = scene.NewAgent();
        var memory = new StrategyMemory(scene.Name, scene.Actor);
        int before = recorder.Calls;
        long begin = Stopwatch.GetTimestamp();
        var asked = scene.Ask(npc, scene.Regular, advisor, memory: memory);
        if (asked.Request is not { } request)
        {
            Reject("not_sent");
            continue;
        }
        problem = request.Problem;
        var answered = request.Ready.ContinueWith(_ => Stopwatch.GetElapsedTime(begin).TotalMilliseconds,
            CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        // 게임 루프처럼 기다리지 않고 틱마다 평소의 판단을 계속한다.
        int ticks = 0;
        while (request.Outcome == StrategyOutcome.Pending)
        {
            Thread.Sleep(16);
            npc.AdvanceTo(++ticks);
            scene.Decide(npc, scene.Regular);
        }
        double latency = await answered;
        // 시간을 넘긴 요청도 서버가 비어야 다음 장면을 공정하게 잰다. 어댑터는 60초 안에 끝난다.
        bool idle = await Idle(advisor, 90_000);
        // 모델까지 가지 못했으면 앞 장면의 기록을 읽지 않는다.
        bool reached = idle && recorder.Calls > before;
        var answer = reached ? recorder.Last : null;
        var trace = reached ? llama!.LastTrace : null;
        var outcome = request.Outcome.ToString();
        outcomes[outcome] = outcomes.GetValueOrDefault(outcome) + 1;
        var decider = request.Outcome != StrategyOutcome.Proposed || trace == null ? "failure"
            : trace.Calls == 0 ? "rule_only" : trace.Forced == 0 ? "model_only" : "mixed";
        deciders[decider] = deciders.GetValueOrDefault(decider) + 1;
        httpCalls += trace?.Calls ?? 0;
        Print("SCENE", new
        {
            label.@case, label.number, label.perturbed, impasse = scene.ImpasseOf(asked.Plan),
            duties = scene.Regular.Length, objects = scene.Objects, actions = problem.Primitives.Count, facts = problem.FactLabels.Count,
            map = Map(problem), outcome, order_checked = false,
            proposal = answer?.Order == null ? null : string.Join(' ', answer.Order.Select(Scene.Symbol)),
            // 시간을 넘기면 순서는 버려지고 error에 취소가 남는다. late는 취소가 닿기 직전에 순서가 완성된 드문 경우다.
            late = request.Outcome == StrategyOutcome.Timeout && answer?.Order != null, error = answer?.Error,
            // 모델이 사양했으면 trace_result가 Declined, 답이 어긋났으면 Rejected다.
            decided_by = decider, trace_result = trace?.Result.ToString(), advisory_calls = recorder.Calls - before,
            http_calls = trace?.Calls, rule_steps = trace?.Forced,
            // eligible과 chosen은 map에 적은 기호, position은 보기에서 몇 번째인지(0부터)다. 모델의 선택을 받지 못했으면 둘 다 null이다.
            decisions = trace?.Steps.Select(s => new
            {
                by = s.Asked ? "model" : s.Planned ? "planner" : "rule", eligible = string.Join(' ', s.Eligible.Select(Scene.Symbol)), position = s.Position,
                chosen = s.Position is { } p ? Scene.Symbol(s.Eligible[p]) : null
            }),
            ticks, decide_us = Round(asked.DecideUs), enqueue_us = Round(asked.EnqueueUs),
            latency_ms = Round(latency), model_ms = answer == null ? (double?)null : Round(answer.Milliseconds),
            // 첫 호출에는 연결과 공통 안내문을 읽는 시간이 들어간다. 뒤 장면은 서버의 앞부분 캐시를 쓸 수 있다.
            first_call = before == 0
        });
        complete &= request.Outcome != StrategyOutcome.Unavailable;
        // 사양했거나 어긋난 답도 그대로 창구에 넘겨, 받지 않은 까닭과 세계가 그대로인지 적는다.
        var followed = Follower.Run(new World(scene), npc, request, Control.Live)!;
        PrintFollowed("FOLLOW", label.@case, "live_proposal", decider, followed, memory);
        complete &= followed.Sound && memory.Count == (followed.Success ? 1 : 0);
        if (cases[at].NoSolutionExpected)
            complete &= !followed.Reached && followed.World.Events == 0 && memory.Count == 0;
        if (followed.Success)
        {
            liveConfirmed++;
            if (trace is { Calls: > 0 } && followed.Completed >= 2) mixedConfirmed++;
            if (trace is { Calls: 0 }) rulesConfirmed++;
            CheckMemory(scene, npc, memory, followed, "live_proposal");
            (recorded, source, decidedBy) = (request.Steps, "replay_of_live_proposal", decider);
        }
        if (!idle)
        {
            Print("STOPPED", new { reason = "model_still_busy" });
            complete = false;
            break;
        }
    }
    else Print("SCENE", new
    {
        label.@case, label.number, label.perturbed, impasse = nameof(PlanImpasse.NoRoute), duties = scene.Regular.Length,
        objects = scene.Objects, actions = problem.Primitives.Count, facts = problem.FactLabels.Count, map = Map(problem), asked = false
    });

    // 모델의 답이 정해진 뒤 다른 NPC가 같은 행동 전체로 기본 계획을 세운다. 결과는 어디에도 넘기지 않는다.
    using var other = new NpcAgent("control");
    var everything = scene.Everything(problem);
    var control = scene.Decide(other, everything);
    var route = scene.RouteOf(control);
    bool expected = !cases[at].NoSolutionExpected || route == null;
    Print("CONTROL", new { label.@case, label.perturbed, route, impasse = scene.ImpasseOf(control), no_solution_expected = cases[at].NoSolutionExpected, as_expected = expected });
    complete &= expected;
    blocked.Add((scene, scene.Regular));
    if (route != null) solvable.Add((scene, everything));
    if (!live) await Deferred(scene, cases[at].NoSolutionExpected);

    // 서버가 없으면 기본 계획의 순서로 세계와 대조가 제대로 도는지만 본다.
    if (!live && route != null) recorded = Scene.StepsOf(route, problem);
    if (recorded == null) Print("REPLAY", new { label.@case, skipped = live ? "live_order_not_confirmed" : "no_order" });
    else
        foreach (var change in Control.All)
            if (!await Again(scene, change, recorded, source, decidedBy) && ReferenceEquals(change, Control.All[0])) break;
    await WithoutItems(scene);
    if (feedback && recorded != null) await AfterRefusal(scene, recorded);
}

if (await Idle(advisor, 0))
{
    // 길이 있으면 여유가 있어도 묻지 않고, 부하가 크면 막혔어도 묻지 않아야 한다.
    complete &= await Quiet("ordinary", solvable, spareTime: true);
    complete &= await Quiet("high_load", blocked, spareTime: false);
}
complete &= rejected == 0;
Print("SUMMARY", new { mode = live ? "run" : "check", cases = cases.Length, rejected, advisory_calls = live ? recorder.Calls : 0,
    http_calls = httpCalls, outcomes, decided_by = deciders,
    // 받은 제안을 그대로 따라가 논리 세계에서 목표까지 확인한 장면 수. 규칙만으로 정한 것도 들어가므로 decided_by와 함께 읽는다.
    live_confirmed = live ? liveConfirmed : (int?)null, model_involved_multistep = mixedConfirmed, rule_only_confirmed = rulesConfirmed,
    memory_checks = memoryChecks, memory_passed = memoryPassed, world = "logical",
    // 대조는 모델의 결과가 아니다. replay_http_calls는 쓸 물건이 없는 대조에서 물으려 한 횟수이며, 할 만한 행동이 없으면 0이다.
    replays, replays_met = replaysMet, replays_skipped = replaysSkipped, replay_http_calls = replayHttpCalls, complete });
return complete ? 0 : 1;

void PrintFollowed(string kind, string name, string source, string decidedBy, Followed f, StrategyMemory memory, Control? change = null, bool? met = null) => Print(kind, new
{
    @case = name, source, decided_by = decidedBy, control = change?.Name, met,
    on_follow = f.OnFollow.ToString(), state = f.State.ToString(), reason = f.Reason, goal_reached = f.Reached, success = f.Success, sound = f.Sound,
    steps = f.Proposed, completed = f.Completed, ticks = f.Ticks,
    // by가 ordinary이면 게임의 평소 후보, proposed이면 제안에서만 나온 행동이다. changes는 전후로 새로 읽은 값이다.
    performed = f.Steps.Select(s => new { step = s.Step, by = s.By, target = s.Target, from = s.From, to = s.To, finished = s.Finished, changes = s.Changes }),
    events = f.World.Events, fact_changes = f.World.Changes, withheld = f.World.Withheld, refused_events = f.World.Refused,
    // 완료나 동의를 알리는 데 쓴 토큰 수(모델의 토큰이 아니다)와, 되풀이하거나 늦게 온 알림이 받아들여진 횟수.
    consents = f.Consents, callback_tokens = f.Tokens, stale_accepted = f.StaleAccepted, late_changes = f.LateChanges, reuse = f.Reuse.ToString(),
    // ungated는 확인 없이 가르쳤다면 키트가 받아들였을지다. 참이면 게임이 직접 막아야 한다.
    lessons = f.Lessons, strategies = memory.Count, setbacks = memory.Setbacks.Select(s => s.Cause.ToString()), ungated_lesson_accepted = f.UngatedLesson,
    initial = f.Initial, final = f.Final, follow_us = Round(f.FollowUs), slowest_call_us = Round(f.SlowestUs)
});

// 정해진 순서를 새 NPC와 새 세계에서 되풀이한다. 서버는 부르지 않는다.
async Task<bool> Again(Scene origin, Control change, IReadOnlyList<StrategyPrimitive> steps, string source, string decidedBy)
{
    var scene = new Scene(origin.Initial, false, $"{origin.Actor}-{change.Name}");
    var world = new World(scene) { AsksConsent = change.Consent, WithholdAt = !change.Withhold ? null : change.AtLast ? steps.Count - 1 : 0 };
    using var npc = scene.NewAgent();
    using var again = new StrategyAdvisor(new Replay(steps), cooldownMilliseconds: 0, restMilliseconds: 0);
    var memory = new StrategyMemory(scene.Name, scene.Actor);
    var request = scene.Ask(npc, scene.Regular, again, memory: memory).Request;
    if (request != null) await request.Ready;
    var followed = request == null ? null : Follower.Run(world, npc, request, change);
    if (followed == null)
    {
        replaysSkipped++;
        complete &= request != null; // 바꿀 물건이 없는 대조는 건너뛰지만, 같은 장면을 묻지 못한 것은 잘못이다.
        Print("REPLAY", new { @case = origin.Name, source, control = change.Name, skipped = request == null ? "not_sent" : "no_object_in_steps" });
        return false;
    }
    bool met = followed.Proposed == steps.Count && followed.Meets(change) && memory.Count == (change.Succeeds ? 1 : 0);
    replays++;
    if (met) replaysMet++;
    complete &= met;
    PrintFollowed("REPLAY", origin.Name, source, decidedBy, followed, memory, change, met);
    if (met && !live && change == Control.All[0]) CheckMemory(scene, npc, memory, followed, source);
    return met;
}

// 목표와 평소 일의 대상만 남기고 물건을 모두 거둔다. 할 만한 행동이 없으면 실제 어댑터도 모델에 묻지 않아야 한다.
async Task WithoutItems(Scene origin)
{
    const string name = "no_usable_item", source = "adapter_without_items";
    void Skip(string reason)
    {
        replaysSkipped++;
        Print("REPLAY", new { @case = origin.Name, source, control = name, skipped = reason });
    }
    var item = origin.Initial;
    bool Kept(WorldObject o) => item.Duties.Any(d => d.TargetId == o.Id) || item.Aim.Done.Any(r => r.Fact.StartsWith(o.Id + "#", StringComparison.Ordinal));
    var scene = new Scene(item with { Objects = item.Objects.Select(o => Kept(o) ? o : o with { Available = false }).ToArray() }, false, $"{origin.Actor}-{name}");
    if (item.Objects.All(Kept)) { Skip("nothing_to_withdraw"); return; }
    if (scene.WhyNotStuck() is { } reason) { Skip(reason); return; }
    if (scene.Solvable()) { Skip("still_solvable"); return; }
    // check에서는 아무도 듣지 않는 포트를 준다. 묻지 않는 것이 맞으므로 연결할 일이 없고, 물으려 했으면 http_calls에 남는다.
    using var adapter = new LlamaCppStrategyModel(live ? port : 1);
    using var asker = new StrategyAdvisor(adapter, cooldownMilliseconds: 0, restMilliseconds: 0);
    using var npc = scene.NewAgent();
    var memory = new StrategyMemory(scene.Name, scene.Actor);
    if (scene.Ask(npc, scene.Regular, asker, memory: memory).Request is not { } request)
    {
        complete = false;
        Skip("not_sent");
        return;
    }
    await request.Ready;
    bool idle = await Idle(asker, 90_000);
    var trace = idle ? adapter.LastTrace : null;
    replayHttpCalls += trace?.Calls ?? 0;
    var followed = Follower.Run(new World(scene), npc, request, Control.Live)!;
    // 물건 없이도 목표에 다가가 보이는 행동이 둘 이상이면 묻는 것이 정상이므로 이 대조에 맞지 않는 장면이다. 횟수는 SUMMARY에 남는다.
    if (trace is { Calls: > 0 } && followed is { Success: false, Sound: true }) { Skip("useful_actions_remain"); return; }
    bool met = memory.Count == 0 && trace is { Calls: 0, Result: StrategyTraceResult.Stalled } && followed is { Sound: true, Reached: false, State: StrategyState.NotProposed, World.Events: 0 };
    replays++;
    if (met) replaysMet++;
    complete &= met;
    Print("REPLAY", new { @case = origin.Name, source, control = name, met, trace_result = trace?.Result.ToString(), http_calls = trace?.Calls, rule_steps = trace?.Forced,
        state = followed.State.ToString(), goal_reached = followed.Reached, events = followed.World.Events, lessons = followed.Lessons, strategies = memory.Count });
}

// 새 NPC에서 실제 요청 창구로 탐색한다. 기본 계획 대조의 순서를 넘기지 않는다.
async Task Deferred(Scene scene, bool noSolution)
{
    using var npc = scene.NewAgent();
    var memory = new StrategyMemory(scene.Name, scene.Actor);
    var inactive = new Recorder(new Silent());
    using var local = new StrategyAdvisor(inactive, planWhenDeferred: true);
    long start = Stopwatch.GetTimestamp();
    var asked = scene.Ask(npc, scene.Regular, local, spareTime: false, memory: memory);
    var request = asked.Request;
    if (request != null) await request.Ready;
    double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    var followed = request == null ? null : Follower.Run(new World(scene), npc, request, Control.Live);
    bool met = request is { FromPlanner: true, FromMemory: false, Outcome: StrategyOutcome.Proposed or StrategyOutcome.NoIdea }
        && inactive.Calls == 0 && followed is { Sound: true } && memory.Count == (followed.Success ? 1 : 0)
        && (!noSolution || !followed.Reached && followed.World.Events == 0);
    complete &= met;
    Print("PLAN_ONLY", new { @case = scene.Name, met, confirmed = followed?.Success == true, outcome = request?.Outcome.ToString(),
        latency_ms = Round(elapsed), enqueue_us = Round(asked.EnqueueUs), provider_calls = inactive.Calls, steps = request?.Steps.Select(p => p.Label),
        events = followed?.World.Events, memory = memory.Count });
}

// 거절 뒤에도 게임은 같은 행동 목록을 준다. 요청에서 해당 번호가 제외되고 실제 제안에도 없는지 검사한다.
async Task AfterRefusal(Scene scene, IReadOnlyList<StrategyPrimitive> steps)
{
    using var npc = scene.NewAgent();
    var memory = new StrategyMemory(scene.Name, scene.Actor);
    using var replay = new StrategyAdvisor(new Replay(steps));
    var request = scene.Ask(npc, scene.Regular, replay, memory: memory).Request!;
    await request.Ready;
    var veto = new Control("deny_first", StrategyState.Vetoed) { Consent = true, Deny = true };
    var world = new World(scene) { AsksConsent = true };
    var denied = Follower.Run(world, npc, request, veto)!;
    bool safe = denied.Meets(veto) && memory.Count == 0 && memory.Setbacks.SingleOrDefault()?.Cause == StrategyCause.Refused;
    var beforeRetry = memory.Capture();
    using var next = new StrategyAdvisor(llama != null ? llama : new Silent());
    var retry = scene.Ask(npc, scene.Regular, next, memory: memory).Request;
    if (retry != null) await retry.Ready;
    // Ready는 결과가 정해진 순간이다. check에서도 작업 스레드가 슬롯을 반납한 뒤에 종료를 판정한다.
    bool idle = retry != null && await Idle(next, live ? 90_000 : 5_000);
    var trace = live && idle ? llama!.LastTrace : null;
    bool informed = retry is { FromMemory: false } && retry.Problem.Setbacks.Any(pair =>
        pair.Value == StrategyCause.Refused && retry.Problem.Primitives[pair.Key].Id == steps[0].Id &&
        retry.Problem.Primitives[pair.Key].TargetId == steps[0].TargetId && !retry.Problem.Candidates.Contains(pair.Key));
    bool cameBack = retry?.Steps.Any(p => (p.Id, p.TargetId) == (steps[0].Id, steps[0].TargetId)) == true;
    var first = retry?.Steps.FirstOrDefault();
    bool changed = first != null && (first.Id, first.TargetId) != (steps[0].Id, steps[0].TargetId);
    var tried = !cameBack && retry is { Outcome: StrategyOutcome.Proposed }
        ? Follower.Run(world, npc, retry, Control.All[1]) : null;
    bool met = safe && informed && !cameBack && idle && retry?.Outcome != StrategyOutcome.Unavailable &&
        (tried == null || tried.Sound && changed && tried.Consents == tried.Completed) && memory.Count == (tried?.Success == true ? 1 : 0);
    complete &= met;
    Print("AFTER_REFUSAL", new { @case = scene.Name, met, informed, declined = steps[0].Label, new_choice = first?.Label,
        changed, repeated = cameBack, idle, outcome = retry?.Outcome.ToString(), http_calls = trace?.Calls ?? 0, confirmed = tried?.Success == true,
        events = world.Events, consent = tried?.Consents ?? 0 });

    // 같은 거절 기록만 옮겨, 게임이 추론을 보류하고 새 행동마다 동의를 받는 경우를 따로 측정한다.
    using var other = scene.NewAgent();
    var restored = StrategyMemory.Restore(scene.Name, scene.Actor, beforeRetry);
    var inactive = new Recorder(new Silent());
    using var local = new StrategyAdvisor(inactive, planWhenDeferred: true);
    var proposal = scene.Ask(other, scene.Regular, local, spareTime: false, memory: restored).Request;
    if (proposal != null) await proposal.Ready;
    bool repeated = proposal?.Steps.Any(p => (p.Id, p.TargetId) == (steps[0].Id, steps[0].TargetId)) == true;
    var alternative = !repeated && proposal is { Outcome: StrategyOutcome.Proposed }
        ? Follower.Run(new World(scene) { AsksConsent = true }, other, proposal, Control.All[1]) : null;
    bool kept = safe && !repeated && inactive.Calls == 0 && proposal is { FromPlanner: true }
        && (proposal.Outcome == StrategyOutcome.NoIdea && restored.Count == 0 ||
            alternative != null && alternative.Meets(Control.All[1]) && alternative.Consents == alternative.Completed && restored.Count == 1);
    complete &= kept;
    Print("PLAN_AFTER_REFUSAL", new { @case = scene.Name, met = kept, repeated, declined = steps[0].Label, provider_calls = inactive.Calls,
        outcome = proposal?.Outcome.ToString(), steps = proposal?.Steps.Select(p => p.Label), confirmed = alternative?.Success == true,
        consent = alternative?.Consents ?? 0 });
}

// 같은 일이 다시 생긴 새 세계에 저장본만 옮긴다. 정답 순서는 요청이나 실행기에 주지 않는다.
void CheckMemory(Scene scene, NpcAgent first, StrategyMemory learned, Followed reference, string source)
{
    memoryChecks++;
    var body = JsonSerializer.SerializeToUtf8Bytes(first.Capture(scene.Name));
    var book = JsonSerializer.SerializeToUtf8Bytes(learned.Capture());
    long start = Stopwatch.GetTimestamp();
    using var npc = scene.NewAgent(JsonSerializer.Deserialize<AgentSnapshot>(body)!);
    var memory = StrategyMemory.Restore(scene.Name, scene.Actor, JsonSerializer.Deserialize<StrategyMemorySnapshot>(book)!);
    double restoreUs = Stopwatch.GetElapsedTime(start).TotalMicroseconds;
    int before = recorder.Calls;
    using var advisor = new StrategyAdvisor(recorder);
    var recall = scene.Ask(npc, scene.Regular, advisor, spareTime: false, memory: memory);
    var repeated = recall.Request is { FromMemory: true, Outcome: StrategyOutcome.Proposed } request
        ? Follower.Run(new World(scene), npc, request, Control.Live) : null;
    bool same = repeated is { Sound: true, Success: true } && repeated.World.Events == reference.World.Events &&
        repeated.Steps.Select(s => (s.Step, s.Target)).SequenceEqual(reference.Steps.Select(s => (s.Step, s.Target))) &&
        repeated.Final.Count == reference.Final.Count && repeated.Final.All(p => reference.Final.TryGetValue(p.Key, out var value) && value == p.Value);

    // 두 번째에는 꺼낸 직후 게임이 허락을 거둔다. 효과도 성공 기록도 남으면 안 된다.
    using var next = scene.NewAgent();
    var warm = scene.Ask(next, scene.Regular, advisor, spareTime: false, memory: memory);
    var denied = new World(scene) { Permits = false };
    var result = warm.Request is { FromMemory: true } retry ? new NpcDriver(next, denied).Follow(retry).State : StrategyState.NotProposed;
    int calls = recorder.Calls - before;
    bool met = same && calls == 0 && !advisor.IsBusy && result == StrategyState.Vetoed && denied.Events == 0 && !denied.Reached &&
        memory.Count == 0 && memory.Setbacks.Any(s => s.Cause == StrategyCause.Forbidden);
    if (met) memoryPassed++;
    complete &= met;
    Print("MEMORY", new { @case = scene.Name, source, met, saved_bytes = book.Length, restore_us = Round(restoreUs),
        request_us = Round(recall.EnqueueUs), warm_request_us = Round(warm.EnqueueUs), spare_time = false, same_order_and_result = same,
        events = repeated?.World.Events, advisory_calls = calls, http_calls = calls == 0 ? 0 : (int?)null,
        revoked = result.ToString(), denied_events = denied.Events, remembered_after_veto = memory.Count });
}

static Dictionary<string, string> Map(StrategyProblem problem) =>
    problem.Primitives.Select((p, i) => (p.Label, i)).ToDictionary(p => Scene.Symbol(p.i), p => p.Label);

static async Task<bool> Idle(StrategyAdvisor advisor, int milliseconds)
{
    long begin = Stopwatch.GetTimestamp();
    while (advisor.IsBusy)
    {
        if (Stopwatch.GetElapsedTime(begin).TotalMilliseconds >= milliseconds) return false;
        await Task.Delay(5);
    }
    return true;
}

// 실제 요청과 같은 코드를 서버 없이 미리 돌린다. JIT가 섞인 맨 첫 값은 COLD로 따로 적는다.
async Task<StrategyProblem> Warm(Scene scene)
{
    StrategyProblem? seen = null;
    using var npc = scene.NewAgent();
    for (int i = 0; i < 60; i++)
    {
        var asked = scene.Ask(npc, scene.Regular, warmer);
        if (asked.Request is not { } request) throw new ArgumentException("The blocked goal was not accepted as a question.");
        if (cold) Print("COLD", new { decide_us = Round(asked.DecideUs), enqueue_us = Round(asked.EnqueueUs), jit = true });
        cold = false;
        seen = request.Problem;
        await request.Ready;
        if (!await Idle(warmer, 5000)) throw new InvalidOperationException("The warm-up did not finish.");
    }
    return seen!;
}

async Task<bool> Quiet(string name, List<(Scene Scene, Opportunity[] Options)> scenes, bool spareTime)
{
    const int warmup = 300, rounds = 1000;
    if (scenes.Count == 0)
    {
        Print("WORKLOAD", new { name, rounds = 0 });
        return true;
    }
    // 앞 요청 때문에 쉬는 중이라 묻지 않은 것과 헷갈리지 않도록 새 창구를 쓴다.
    using var fresh = new StrategyAdvisor(recorder, cooldownMilliseconds: 0, restMilliseconds: 0);
    var agents = scenes.Select(s => s.Scene.NewAgent()).ToArray();
    var times = new double[rounds];
    int before = recorder.Calls, sent = 0;
    void Turn(int i, bool keep)
    {
        var (scene, options) = scenes[i % scenes.Count];
        var asked = scene.Ask(agents[i % scenes.Count], options, fresh, spareTime);
        if (asked.Request != null) sent++;
        if (keep) times[i] = asked.DecideUs + asked.EnqueueUs;
    }
    for (int i = 0; i < warmup; i++) Turn(i, false);
    await Task.Delay(300); // 최적화된 코드로 바뀔 시간을 준다.
    long bytes = GC.GetAllocatedBytesForCurrentThread();
    for (int i = 0; i < rounds; i++) Turn(i, true);
    bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
    await Idle(fresh, 90_000);
    foreach (var agent in agents) agent.Dispose();
    Array.Sort(times);
    int calls = recorder.Calls - before;
    Print("WORKLOAD", new { name, scenes = scenes.Count, warmup, rounds, sent, advisory_calls = calls, median_us = Round(times[rounds / 2]),
        p95_us = Round(times[rounds * 95 / 100]), max_us = Round(times[^1]), bytes_per_round = bytes / rounds });
    return sent == 0 && calls == 0;
}
