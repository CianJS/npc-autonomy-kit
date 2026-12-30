using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Npc.Autonomy;
using Npc.Decision;

// 입력 파일의 장면 하나. 키트의 형식을 그대로 읽으므로 새 장면은 자료만 추가한다. 정답이나 예상 순서를 적는 자리는 없다.
// Duties는 평소에 하던 일, Extras는 물건과 관계없이 지금 할 수 있는 일이다. Names는 사실과 성질의 이름이다.
internal sealed record Case(string Name, string Goal, Aim Aim, IReadOnlyDictionary<string, int> Facts,
    IReadOnlyDictionary<string, string> Names, IReadOnlyList<StrategyPrimitive> Duties, IReadOnlyList<Affordance> Verbs,
    IReadOnlyList<WorldObject> Objects)
{
    public IReadOnlyList<StrategyPrimitive> Extras { get; init; } = [];
    public Perturbation? Perturb { get; init; }
    /// <summary>쓸 만한 물건이 없어 풀리지 않아야 하는 장면. 기본 계획이 길을 찾으면 자료가 틀린 것이다. 모델에는 알리지 않는다.</summary>
    public bool NoSolutionExpected { get; init; }
    public string? Personality { get; init; }

    private static readonly JsonSerializerOptions Strict = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true
    };

    public static Case[] Load(string path) => JsonSerializer.Deserialize<Case[]>(File.ReadAllText(path), Strict) ?? [];
}

// 시작하기 전에 장면을 바꾼다. 같은 ID의 사실과 물건은 대신하고 없던 것은 더한다.
internal sealed record Perturbation
{
    public IReadOnlyDictionary<string, int> Facts { get; init; } = new Dictionary<string, int>();
    public IReadOnlyList<WorldObject> Objects { get; init; } = [];
}

internal sealed record Asked(Plan Plan, StrategyRequest? Request, double DecideUs, double EnqueueUs);

// 묻는 순간의 장면. 끝까지 바뀌지 않는다. 제안을 실행하며 바뀌는 상태는 여기서 복사해 간 World에만 있다.
internal sealed class Scene
{
    // 자료에서 장면의 주인공을 가리키는 이름. 세계마다 실제 ID는 다르다.
    private const string Self = "npc";

    private readonly Case _case;
    private readonly Goal _goal;
    private readonly AffordanceBinding _bound;
    private readonly Dictionary<string, int> _facts;
    private readonly StrategyPrimitive[] _offered;

    public string Name => _case.Name;
    public string Actor { get; }
    public int Objects => Things.Length;
    public Opportunity[] Regular { get; }

    /// <summary>바꾸기까지 마친 시작 상태. 같은 장면을 다른 NPC로 다시 만들 때 쓴다.</summary>
    public Case Initial { get; }
    public WorldObject[] Things { get; }
    public Affordances Verbs { get; }
    public string GoalId => _goal.Id;

    public Scene(Case item, bool perturbed, string actor)
    {
        (_case, Actor) = (item, actor);
        _goal = new(item.Goal, 0) { Aim = item.Aim };
        _facts = new(item.Facts, StringComparer.Ordinal);
        var things = item.Objects;
        if (perturbed && item.Perturb is { } change)
        {
            foreach (var pair in change.Facts) _facts[pair.Key] = pair.Value;
            things = [.. things.Where(t => change.Objects.All(o => o.Id != t.Id)), .. change.Objects];
        }
        Initial = item with { Facts = new Dictionary<string, int>(_facts, StringComparer.Ordinal), Objects = things, Perturb = null };
        Things = things.Select(t => t.Owner == Self ? t with { Owner = actor } : t).ToArray();
        if (!Affordances.AddFacts(_facts, Things)) throw new ArgumentException("Too many objects.");
        Verbs = new(item.Verbs);
        _bound = Verbs.Bind(actor, Things);
        if (_bound.Overflow) throw new ArgumentException("Too many bound actions or facts.");
        Regular = item.Duties.Select(d => Option(d.Id, d)).ToArray();
        _offered = [.. item.Duties, .. _bound.Primitives, .. item.Extras];
    }

    public NpcAgent NewAgent(AgentSnapshot? saved = null)
    {
        var npc = saved == null ? new NpcAgent(Actor) : NpcAgent.Restore(Name, Actor, saved);
        if (_case.Personality is { } description) npc.Persona = new("작업자", "존댓말", new Trait(description));
        return npc;
    }

    // 평소의 판단이 NoRoute가 아니면 그 까닭. 이미 풀리는 장면은 모델의 성과로 세지 않는다.
    public static string? WhyNotStuck(Plan plan, string goal) =>
        plan.Impasses.TryGetValue(goal, out var impasse) ? impasse == PlanImpasse.NoRoute ? null : impasse.ToString()
        : plan.Routes.ContainsKey(goal) ? "already_solved" : "met_or_not_searched";

    public string? WhyNotStuck()
    {
        using var npc = NewAgent();
        return WhyNotStuck(npc.Decide(Regular, _facts), _goal.Id);
    }

    public Plan Decide(NpcAgent npc, Opportunity[] options) => npc.Decide(options, _facts);

    public StrategyInput Inspect(NpcAgent npc) => new(Decide(npc, Regular), GoalId, _offered,
        f => _bound.LabelOf(f, name => _case.Names[name]));

    public Asked Ask(NpcAgent npc, Opportunity[] options, StrategyAdvisor advisor, bool spareTime = true, StrategyMemory? memory = null)
    {
        long begin = Stopwatch.GetTimestamp();
        var plan = Decide(npc, options);
        long decided = Stopwatch.GetTimestamp();
        var request = advisor.TryRequest(npc, plan, _goal.Id, _offered, f => _bound.LabelOf(f, name => _case.Names[name]), spareTime, memory);
        return new(plan, request, Stopwatch.GetElapsedTime(begin, decided).TotalMicroseconds, Stopwatch.GetElapsedTime(decided).TotalMicroseconds);
    }

    // 모델이 받은 것과 같은 행동 전체를 기본 계획에 넘기는 비교용 후보. ID는 기록의 map에 적는 기호와 같다.
    public Opportunity[] Everything(StrategyProblem problem) => problem.Primitives.Select((p, i) => Option(Symbol(i), p)).ToArray();

    /// <summary>허용된 행동 전부로 기본 계획이 길을 찾는지. 모델에 묻기 전에 정해야 하는 대조에만 쓴다.</summary>
    public bool Solvable()
    {
        using var npc = NewAgent();
        return RouteOf(Decide(npc, _offered.Select((p, i) => Option(Symbol(i), p)).ToArray())) != null;
    }

    public string? RouteOf(Plan plan) => plan.Routes.TryGetValue(_goal.Id, out var route) ? string.Join(' ', route) : null;
    public string? ImpasseOf(Plan plan) => plan.Impasses.TryGetValue(_goal.Id, out var impasse) ? impasse.ToString() : null;

    // 기록에서만 쓰는 기호. 모델에는 보내지 않는다.
    public static string Symbol(int index) => ((char)('A' + index)).ToString();
    public static StrategyPrimitive[] StepsOf(string route, StrategyProblem problem) =>
        route.Split(' ').Select(s => problem.Primitives[s[0] - 'A']).ToArray();

    public Opportunity Option(string id, StrategyPrimitive p) => new(id, p.TargetId, _goal, _ => Evaluation.Allow(1, "free"))
        { Step = p.Step, Partner = p.Partner };
}

// 모델의 답을 고치지 않고 적어 두기만 한다.
internal sealed class Recorder(IStrategyModel inner) : IStrategyModel
{
    internal sealed record Answer(IReadOnlyList<int>? Order, string? Error, double Milliseconds);

    private int _calls;
    public int Calls => Volatile.Read(ref _calls);
    public Answer? Last { get; private set; } // StrategyAdvisor.IsBusy가 거짓이 된 뒤에 읽는다.

    public async Task<IReadOnlyList<int>?> ProposeAsync(StrategyProblem problem, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _calls);
        Last = null;
        long begin = Stopwatch.GetTimestamp();
        double Elapsed() => Stopwatch.GetElapsedTime(begin).TotalMilliseconds;
        try
        {
            // 제품과 같은 취소를 넘긴다. 시간을 넘기면 보낸 요청의 응답만 받고 더 묻지 않으며, 여기에는 취소 예외로 남는다.
            // 이미 취소됐는지도 어댑터가 확인한다. 그래야 LastTrace에 앞 장면의 기록이 남지 않는다.
            var order = await inner.ProposeAsync(problem, cancellationToken).ConfigureAwait(false);
            Last = new(order, null, Elapsed());
            return order;
        }
        catch (Exception ex)
        {
            Last = new(null, ex.GetType().Name, Elapsed());
            throw;
        }
    }
}

// 이미 정해진 순서를 그대로 돌려준다. 모델이 아니며 서버를 부르지 않는다. 같은 행동이 하나라도 없으면 답하지 않는다.
internal sealed class Replay(IReadOnlyList<StrategyPrimitive> steps) : IStrategyModel
{
    public Task<IReadOnlyList<int>?> ProposeAsync(StrategyProblem problem, CancellationToken cancellationToken)
    {
        var known = problem.Primitives.Select(p => (p.Id, p.TargetId)).ToList();
        var order = steps.Select(s => known.IndexOf((s.Id, s.TargetId))).ToArray();
        return Task.FromResult<IReadOnlyList<int>?>(order.Contains(-1) ? null : order);
    }
}

// 서버 없이 코드만 데울 때 쓴다. 제안하지 않는다.
internal sealed class Silent : IStrategyModel
{
    public Task<IReadOnlyList<int>?> ProposeAsync(StrategyProblem problem, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<int>?>(null);
}
