using System.Diagnostics;
using Npc.Decision;

namespace Npc.Autonomy;

public enum StrategyOutcome
{
    Pending,
    /// <summary>형식이 맞는 순서를 받았다. 실제로 할 수 있는지는 아직 확인하지 않았다.</summary>
    Proposed,
    /// <summary>모델이나 계획기가 방법을 제안하지 않았다.</summary>
    NoIdea,
    Invalid, Timeout, Cancelled, Unavailable
}

/// <summary>추가 행동을 조합한 CPU 탐색에서 제안이 나오지 않은 이유. 모델의 사양과 구분한다.</summary>
public enum StrategySearchFailure
{
    /// <summary>허용된 후보로 더 살펴볼 상태가 없다.</summary>
    NoRoute,
    /// <summary>상태 수나 단계 수 한도에 닿았다. 해법이 없다고 단정할 수 없다.</summary>
    BudgetExhausted,
    /// <summary>찾은 경로가 모든 효과와 단계의 필요성 검사를 통과하지 못했다.</summary>
    InvalidPath
}

/// <summary>보낸 요청 하나. 결과는 읽기만 하는 자료이며 NPC의 행동이나 상태를 바꾸지 않는다.</summary>
public sealed class StrategyRequest
{
    internal sealed record Answer(StrategyOutcome Outcome, IReadOnlyList<StrategyPrimitive> Steps, StrategySearchFailure? Failure = null);
    private readonly TaskCompletionSource<Answer> _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private bool _used;

    internal StrategyRequest(StrategyProblem problem, NpcAgent agent, IReadOnlyDictionary<string, OrdinaryStep> ordinary,
        StrategyMemory? memory = null, string? character = null, LearnedStrategy? recalled = null) =>
        (Problem, Agent, Ordinary, Memory, Character, Recalled) = (problem, agent, ordinary, memory, character, recalled);

    public StrategyProblem Problem { get; }

    /// <summary>모델에 묻지 않고 StrategyMemory에서 꺼낸 순서다. 만들 때부터 Proposed이며 새 제안과 똑같이 Follow로 확인한다.</summary>
    public bool FromMemory => Recalled != null;
    /// <summary>추론 여유가 없어 새로 제공된 행동을 기존 계획기가 조합했다. 모델을 호출하지 않는다.</summary>
    public bool FromPlanner { get; internal init; }

    /// <summary>Follow의 결과를 남길 곳. 넘기지 않았으면 null이다.</summary>
    internal StrategyMemory? Memory { get; }
    internal LearnedStrategy? Recalled { get; }

    /// <summary>물을 때의 성향. 답을 기다리는 사이 성격이 바뀌면 이 제안을 따르지도 배우지도 않는다. Memory가 있을 때만 적는다.</summary>
    internal string? Character { get; }

    /// <summary>물은 NPC 객체. 불러온 NPC는 ID가 같아도 이 제안을 따르지 않는다. 모델에는 넘기지 않는다.</summary>
    internal NpcAgent Agent { get; }

    /// <summary>물을 때 게임의 평소 후보에 이미 있던 기본 행동. ID로 찾는다.</summary>
    internal IReadOnlyDictionary<string, OrdinaryStep> Ordinary { get; }

    /// <summary>제안 하나는 한 번만 확인한다. 게임 스레드에서만 부른다.</summary>
    internal bool TryUse() => !_used && (_used = true);

    /// <summary>기다리지 않고 읽는다. 한 번 정해지면 바뀌지 않는다.</summary>
    public StrategyOutcome Outcome => _answer.Task.IsCompleted ? _answer.Task.Result.Outcome : StrategyOutcome.Pending;

    /// <summary>CPU 탐색이 NoIdea로 끝난 이유. 처음 막힌 평소 계획의 Problem.Impasse와 다를 수 있다. 그 외에는 null.</summary>
    public StrategySearchFailure? SearchFailure => _answer.Task.IsCompleted ? _answer.Task.Result.Failure : null;

    /// <summary>제안한 순서. Problem.Primitives에 있는 것뿐이며 Proposed가 아니면 비어 있다.</summary>
    public IReadOnlyList<StrategyPrimitive> Steps => _answer.Task.IsCompleted ? _answer.Task.Result.Steps : Array.Empty<StrategyPrimitive>();

    /// <summary>결과가 정해지면 끝난다. 실패해도 예외를 던지지 않는다.</summary>
    public Task Ready => _answer.Task;

    /// <summary>NPC가 사라지거나 장면이 바뀌어 답이 필요 없을 때 부른다. 기다리지 않으며 이미 정해진 결과는 그대로다.</summary>
    public void Cancel() => Finish(new(StrategyOutcome.Cancelled, []));

    internal void Finish(Answer answer) => _answer.TrySetResult(answer);
}

/// <summary>
/// 선택 사항. 길을 찾지 못한 목표에 대해서만 모델에 기본 행동의 순서를 묻는다. 한 세계의 NPC가 하나를 공유한다.
/// 게임 스레드에서 부르며 기다리지 않는다. 한 번에 하나만 보내고 줄을 세우지 않는다. 제안은 실행하지 않는다.
/// 게임이 원하면 NpcDriver.Follow가 지금의 세계에서 다시 확인하고 따른다.
/// </summary>
public sealed class StrategyAdvisor : IDisposable
{
    private const int MaxRemembered = 32;
    private static readonly Lazy<Task> Preparation = new(() => Task.Run(PrepareCoreAsync));

    /// <summary>
    /// 로딩 중 선택적으로 한 번 호출한다. 첫 판단과 요청에 쓰는 코드를 별도 스레드에서 미리 실행한다.
    /// 같은 런타임의 호출은 작업 하나를 공유한다. 게임 객체와 모델, 실제 요청의 대기 시간에는 영향을 주지 않는다.
    /// </summary>
    public static Task PrepareAsync() => Preparation.Value;

    private static async Task PrepareCoreAsync()
    {
        // 준비 전용 세계에서 실제 공개 경로를 통과한다. 게임의 콜백이나 추론 서버를 호출하지 않는다.
        using var npc = new NpcAgent("prepare");
        using var advisor = new StrategyAdvisor(planWhenDeferred: true);
        var goal = new Goal("prepare", 1) { Aim = new([new("done")]) };
        var finish = new PlanStep([new("ready")], [new("done", 1)]);
        var job = new Opportunity("finish", null, goal, _ => Evaluation.Allow(1, "ready")) { Step = finish };
        var plan = npc.Decide([job], new Dictionary<string, int> { ["ready"] = 0, ["done"] = 0 });
        var request = advisor.TryRequest(npc, plan, goal.Id,
            [new("start", null, "start", new([], [new("ready", 1)])), new(job.Id, null, "finish", finish)],
            fact => fact, spareTime: false, memory: new StrategyMemory("prepare", npc.Id))
            ?? throw new InvalidOperationException("Could not start strategy preparation.");
        await request.Ready.ConfigureAwait(false);
        if (request.Outcome != StrategyOutcome.Proposed)
            throw new InvalidOperationException("Strategy preparation failed: " + request.Outcome);
    }

    private readonly IStrategyModel? _model;
    private readonly bool _planWhenDeferred;
    internal int PlannerStates { get; init; } = 64;
    private readonly DialogueService? _dialogue;
    private readonly int _timeout, _cooldown, _rest;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly object _gate = new();
    // 최근에 물은 장면과 다시 물을 수 있는 시각. 오래된 것부터 지운다.
    private readonly List<(string Scene, bool Planner, long Until)> _asked = new();
    private StrategyRequest? _running;
    private long _restUntil;
    private bool _disposed;

    /// <param name="model">없으면 기본적으로 기억한 순서만 꺼낼 수 있다. 해제는 게임이 맡는다.</param>
    /// <param name="timeoutMilliseconds">답을 기다리는 한도. 지나도 모델이 실제로 멈출 때까지 다음 요청은 보내지 않는다.</param>
    /// <param name="cooldownMilliseconds">같은 NPC의 같은 장면을 다시 묻기까지의 시간. 요청이 끝난 때부터 잰다.</param>
    /// <param name="restMilliseconds">장면과 관계없이 한 요청이 끝난 뒤 쉬는 시간.</param>
    /// <param name="dialogue">대화와 서버를 함께 쓸 때 지정한다. 대사를 준비하거나 생성하는 동안에는 새로 묻지 않는다.</param>
    /// <param name="planWhenDeferred">모델이 없거나 spareTime이 false면 추가 행동을 포함해 최대 64개 상태를 별도 스레드에서 탐색한다.</param>
    public StrategyAdvisor(IStrategyModel? model = null, int timeoutMilliseconds = 20000, int cooldownMilliseconds = 30000,
        int restMilliseconds = 5000, DialogueService? dialogue = null, bool planWhenDeferred = false)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(timeoutMilliseconds);
        ArgumentOutOfRangeException.ThrowIfNegative(cooldownMilliseconds);
        ArgumentOutOfRangeException.ThrowIfNegative(restMilliseconds);
        (_model, _dialogue) = (model, dialogue);
        _planWhenDeferred = planWhenDeferred;
        (_timeout, _cooldown, _rest) = (timeoutMilliseconds, cooldownMilliseconds, restMilliseconds);
    }

    /// <summary>모델이나 계획기가 아직 일하고 있다. 시간을 넘기거나 취소한 요청도 작업이 멈출 때까지는 참이다.</summary>
    public bool IsBusy
    {
        get { lock (_gate) return _running != null; }
    }

    /// <summary>
    /// 방금 내린 판단에서 goalId가 막혔을 때만 순서를 묻는다. 보내지 않았으면 null이다. 매번 불러도 되지만 줄을 서지 않는다.
    /// 모델이 없거나 바쁠 때, 쉬는 중일 때, 같은 장면을 최근에 물었을 때, 목표를 이미 이뤘을 때, 제안을 따르는 중에는 보내지 않는다.
    /// 판단한 뒤 이 NPC가 다시 판단했거나 시각, 하던 일, 기억이 바뀌었을 때도 보내지 않는다.
    /// memory에 같은 장면에서 확인한 순서가 있으면 모델 대신 그 순서를 곧바로 돌려준다. 모델이 없거나, 바쁘거나, 부하가 커도 된다.
    /// 꺼낸 순서가 중단되거나 취소되면 cooldownMilliseconds 동안 같은 순서를 다시 꺼내지 않는다. 실패로 판명된 순서는 잊는다.
    /// </summary>
    /// <param name="agent">판단한 NPC 객체. 불러온 NPC는 ID가 같아도 다시 판단해야 한다.</param>
    /// <param name="plan">이 NPC의 가장 최근 판단. Pursue가 돌려준 Plan도 된다.</param>
    /// <param name="goalId">막힌 목표의 ID.</param>
    /// <param name="offered">지금 이 NPC에게 허용된 기본 행동. 목표와 무관한 것이 섞여 있어도 되고 순서는 쓰지 않는다.</param>
    /// <param name="factLabel">사실 ID를 모델에 보여 줄 짧은 이름으로 바꾼다. 사실마다 달라야 한다. 이 호출 안에서만 부른다.</param>
    /// <param name="spareTime">false면 모델에 새로 묻지 않는다. planWhenDeferred를 켰다면 짧은 탐색을 허용한다. 이미 보낸 요청은 멈추지 않는다.</param>
    /// <param name="memory">선택 사항. 이 NPC의 기억. 넘기면 Follow의 결과도 여기에 남고, 통하지 않은 까닭을 다음 요청에 싣는다.</param>
    public StrategyRequest? TryRequest(NpcAgent agent, Plan plan, string goalId, IReadOnlyList<StrategyPrimitive> offered,
        Func<string, string> factLabel, bool spareTime = true, StrategyMemory? memory = null)
    {
        ArgumentNullException.ThrowIfNull(agent);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentException.ThrowIfNullOrWhiteSpace(goalId);
        ArgumentNullException.ThrowIfNull(offered);
        ArgumentNullException.ThrowIfNull(factLabel);
        if (plan.Decision.NpcId != agent.Id) throw new ArgumentException("Wrong NPC.", nameof(plan));
        if (memory != null)
        {
            if (memory.NpcId != agent.Id) throw new ArgumentException("Wrong NPC.", nameof(memory));
            StrategyProblem.CheckId(goalId);
        }
        // 장면을 복사하기 전에 값싼 조건부터 본다.
        if (offered.Count == 0 || agent.Following != null || !plan.Impasses.TryGetValue(goalId, out var impasse) ||
            plan.Stuck is not { } stuck || !agent.IsStuckOn(plan)) return null;
        bool planner = _planWhenDeferred && (_model == null || !spareTime);
        bool canAsk = (planner || _model != null && spareTime) && CanStart();
        if (!canAsk && memory?.IsAwake(goalId) != true) return null;
        // 게임이 적어 주지 않았어도 평소 후보의 상대는 안다.
        StepPartner PartnerOf(StrategyPrimitive p) => p.Partner != null ? new(true, p.Partner)
            : stuck.Options.TryGetValue(p.Id, out var option) ? new(true, option.Partner) : default;
        var problem = new StrategyProblem(agent.Id, goalId, impasse, agent.Tick, stuck.Aims[goalId], stuck.Facts, offered, factLabel, PartnerOf,
            agent.Persona?.Profile.Personality, memory?.Setbacks);
        // 판단한 뒤 게임이 사실을 바꿨거나, factLabel이 판단을 무효로 만들었다.
        if (problem.IsMet || !agent.IsStuckOn(plan) || IsClosed) return null;
        var ordinary = problem.Primitives.Select(p => p.Id).Distinct().Where(stuck.Options.ContainsKey).ToDictionary(id => id, id =>
        {
            var option = stuck.Options[id];
            return new OrdinaryStep(option.TargetId, option.Goal.Id, option.Step is not { } step ? null
                : step with { Requires = step.Requires.ToArray(), Effects = step.Effects.ToArray() }, option.Partner);
        }, StringComparer.Ordinal);
        var character = memory == null ? null : StrategyMemory.Character(agent);
        if (memory != null)
        {
            if (memory.Recall(problem, character!, PartnerOf, _cooldown, out bool resting) is { } known)
            {
                var recalled = new StrategyRequest(problem, agent, ordinary, memory, character, known.Strategy);
                recalled.Finish(new(StrategyOutcome.Proposed, Array.AsReadOnly(known.Steps)));
                return recalled;
            }
            if (resting) return null;
        }
        if (!canAsk) return null;

        StrategyRequest request;
        lock (_gate)
        {
            // factLabel이 그사이 다른 요청을 시작했거나 서비스를 닫았을 수 있다.
            if (!CanStart()) return null;
            long now = _clock.ElapsedMilliseconds;
            _asked.RemoveAll(a => a.Until <= now);
            if (_asked.Exists(a => a.Planner == planner && a.Scene == problem.Scene)) return null;
            _running = request = new(problem, agent, ordinary, memory, character) { FromPlanner = planner };
        }
        memory?.CountShown(problem);
        long started = _clock.ElapsedMilliseconds;
        _ = Task.Run(() => RunAsync(request, started));
        return request;
    }

    /// <summary>세계를 닫거나 불러올 때 부른다. 진행 중인 요청을 취소하고 더 받지 않는다. 기다리지 않는다.</summary>
    public void Dispose()
    {
        StrategyRequest? running;
        lock (_gate) (_disposed, running) = (true, _running);
        running?.Cancel();
    }

    private bool IsClosed
    {
        get { lock (_gate) return _disposed; }
    }

    private bool CanStart()
    {
        lock (_gate)
            if (_disposed || _running != null || _clock.ElapsedMilliseconds < _restUntil) return false;
        return _dialogue is not { } dialogue || !dialogue.IsBusy && !dialogue.IsPreparing;
    }

    // 스레드 풀에서만 돈다. 모델이 동기식이거나 멈추지 않아도 게임 스레드는 결과만 읽는다.
    private async Task RunAsync(StrategyRequest request, long started)
    {
        using var stop = new CancellationTokenSource();
        try
        {
            int left = (int)Math.Max(0, _timeout - (_clock.ElapsedMilliseconds - started));
            var work = Task.Run(() => AskAsync(request, started, stop.Token));
            using (var timer = new CancellationTokenSource())
            {
                await Task.WhenAny(work, request.Ready, Task.Delay(left, timer.Token)).ConfigureAwait(false);
                timer.Cancel();
            }
            if (!work.IsCompleted || _clock.ElapsedMilliseconds - started >= _timeout) request.Finish(new(StrategyOutcome.Timeout, []));
            else request.Finish(await work.ConfigureAwait(false));
            if (!work.IsCompleted) await Task.Run(() => Stop(stop)).ConfigureAwait(false);
            await work.ConfigureAwait(false);
        }
        finally
        {
            if (!request.Ready.IsCompleted) request.Finish(new(StrategyOutcome.Unavailable, []));
            lock (_gate)
            {
                long now = _clock.ElapsedMilliseconds;
                if (_asked.Count == MaxRemembered) _asked.RemoveAt(0);
                _asked.Add((request.Problem.Scene, request.FromPlanner, now + _cooldown));
                _restUntil = now + _rest;
                _running = null;
            }
        }
    }

    // 모델의 취소 콜백은 Cancel을 부른 스레드에서 돈다. 게임 스레드로 이어지지 않게 따로 부른다.
    private static void Stop(CancellationTokenSource stop)
    {
        try { stop.Cancel(); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { }
    }

    // 모델이 돌려준 번호는 여기서 이 요청의 기본 행동으로만 바뀐다. 하나라도 벗어나면 전부 버린다.
    private async Task<StrategyRequest.Answer> AskAsync(StrategyRequest request, long started, CancellationToken token)
    {
        try
        {
            // 이 작업이 스레드 풀에서 기다리는 동안 끝난 요청은 모델을 부르지 않는다.
            // token은 나중에 따로 취소되므로 요청의 결과와 기한을 직접 본다.
            if (request.Outcome != StrategyOutcome.Pending || token.IsCancellationRequested ||
                _clock.ElapsedMilliseconds - started >= _timeout) return new(StrategyOutcome.Timeout, []);
            var problem = request.Problem;
            if (request.FromPlanner) return NpcAgent.PlanPrimitives(problem, PlannerStates, token);
            var order = await _model!.ProposeAsync(problem, token).ConfigureAwait(false);
            if (order == null || order.Count > StrategyProblem.MaxSteps) return new(StrategyOutcome.Invalid, []);
            if (order.Count == 0) return new(StrategyOutcome.NoIdea, []);
            var steps = new StrategyPrimitive[order.Count];
            for (int i = 0; i < steps.Length; i++)
            {
                int at = order[i];
                if (!problem.Candidates.Contains(at)) return new(StrategyOutcome.Invalid, []);
                steps[i] = problem.Primitives[at];
            }
            return new(StrategyOutcome.Proposed, Array.AsReadOnly(steps));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return new(StrategyOutcome.Unavailable, []);
        }
    }
}
