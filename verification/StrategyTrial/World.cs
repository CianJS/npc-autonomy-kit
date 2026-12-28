using System.Diagnostics;
using Npc.Autonomy;
using Npc.Execution;
using Activity = Npc.Execution.Activity;

// 제안을 실제로 따라가 보는 작은 논리 세계. 화면이나 엔진은 없다. 규칙은 입력 파일에서만 오고 제안의 내용은 읽지 않는다.
// 상태는 Apply에서만 바뀐다. 대조 실험이 바꾸는 것은 물건의 유무, 허락, 동의와 결과를 내지 않는 고장뿐이다.
internal sealed class World : IStrategyWorld
{
    /// <summary>한 단계에 걸리는 게임 시간(틱).</summary>
    public const int Work = 2;

    private readonly Scene _scene;
    private readonly Dictionary<string, int> _facts;
    private readonly List<WorldObject> _things;

    public bool Permits { get; set; } = true;
    public bool AsksConsent { get; init; }
    /// <summary>지정하면 이 순번의 사건에서 결과 하나를 내지 않는다.</summary>
    public int? WithholdAt { get; init; }

    public int Withheld { get; private set; }
    /// <summary>Apply가 불린 횟수.</summary>
    public int Events { get; private set; }
    /// <summary>실제로 값이 달라진 사실의 수.</summary>
    public int Changes { get; private set; }
    /// <summary>세계의 규칙에 맞지 않아 효과를 내지 않은 사건. 언제나 0이어야 한다.</summary>
    public int Refused { get; private set; }

    public World(Scene scene)
    {
        _scene = scene;
        _facts = new(scene.Initial.Facts, StringComparer.Ordinal);
        _things = [.. scene.Things];
    }

    /// <summary>지금 상태를 새로 읽은 사본. 예상한 결과가 아니다.</summary>
    public Dictionary<string, int> Read()
    {
        var facts = new Dictionary<string, int>(_facts, StringComparer.Ordinal);
        if (!Affordances.AddFacts(facts, _things)) throw new InvalidOperationException("Too many objects.");
        return facts;
    }

    public bool Reached => Holds(_scene.Initial.Aim.Done, Read());

    public string? LabelOf(string? targetId) =>
        targetId == null ? null : _things.Find(t => t.Id == targetId)?.Label ?? "(물건 아님)";

    /// <summary>이 단계가 쓰는 물건 하나. 도구가 있으면 도구를, 없으면 대상을 고른다.</summary>
    public string? ObjectOf(StrategyPrimitive step) =>
        step.Objects.LastOrDefault() ?? _things.Find(t => t.Id == step.TargetId)?.Id;

    public void Withdraw(string objectId)
    {
        int at = _things.FindIndex(t => t.Id == objectId);
        _things[at] = _things[at] with { Available = false };
    }

    public IReadOnlyList<Opportunity> Options(NpcAgent npc) => npc.Id == _scene.Actor ? Duties().Select(d => Offer(d)).ToArray() : [];

    public IReadOnlyDictionary<string, int> Facts(NpcAgent npc) => Read();

    public IReadOnlyList<StrategyPrimitive> Primitives(NpcAgent npc, string goalId) =>
        npc.Id == _scene.Actor && goalId == _scene.GoalId ? [.. Duties(), .. Others()] : [];

    public Opportunity? Action(NpcAgent npc, StrategyPrimitive primitive) =>
        npc.Id == _scene.Actor && RuleOf(primitive.ActionId, primitive.TargetId) is { } rule ? Offer(rule) : null;

    public bool Allows(NpcAgent npc, Activity job) =>
        Permits && npc.Id == _scene.Actor && RuleOf(job.ActionId, job.TargetId) is { } rule && Holds(rule.Step.Requires, Read());

    // 언제나 0을 돌려준다. 이 함수가 불릴 때는 단계의 결과도 목표도 아직 확인되지 않았으므로 여기서 가르치지 않는다.
    public int Apply(NpcAgent npc, Deed deed)
    {
        int at = Events++;
        var before = Read();
        if (deed.ActorId != _scene.Actor || npc.Id != deed.ActorId || deed.Status != EndStatus.Completed ||
            RuleOf(deed.ActionId, deed.TargetId) is not { } rule || !Holds(rule.Step.Requires, before))
        {
            Refused++;
            return 0;
        }
        var effects = rule.Step.Effects;
        var after = After(before, effects);
        if (at == WithholdAt)
        {
            // 빠지면 상태가 달라지고 목표에도 이르지 못하는 결과 하나.
            var lacking = effects.Select((_, i) => After(before, effects.Where((_, j) => j != i)))
                .FirstOrDefault(s => Differs(s, after).Any() && !Holds(_scene.Initial.Aim.Done, s));
            if (lacking != null)
            {
                after = lacking;
                Withheld++;
            }
        }
        foreach (var fact in Differs(before, after))
        {
            Write(fact, after[fact]);
            Changes++;
        }
        return 0;
    }

    public static bool Holds(IEnumerable<FactRange> ranges, IReadOnlyDictionary<string, int> facts) =>
        ranges.All(r => facts.TryGetValue(r.Fact, out int value) && value >= r.Min && value <= r.Max);

    /// <summary>두 상태에서 값이 다르거나 한쪽에만 있는 사실.</summary>
    public static IEnumerable<string> Differs(IReadOnlyDictionary<string, int> a, IReadOnlyDictionary<string, int> b) =>
        a.Keys.Union(b.Keys).Where(f => !a.TryGetValue(f, out int x) || !b.TryGetValue(f, out int y) || x != y)
            .Order(StringComparer.Ordinal).ToArray();

    private static Dictionary<string, int> After(Dictionary<string, int> facts, IEnumerable<FactChange> effects)
    {
        var after = new Dictionary<string, int>(facts, StringComparer.Ordinal);
        foreach (var e in effects) after[e.Fact] = e.Set ? e.Value : checked(after[e.Fact] + e.Value);
        return after;
    }

    private void Write(string fact, int value)
    {
        int mark = fact.LastIndexOf('#');
        int at = mark < 0 ? -1 : _things.FindIndex(t => t.Id == fact[..mark]);
        if (at < 0) _facts[fact] = value;
        else _things[at] = _things[at] with
        {
            Properties = new Dictionary<string, int>(_things[at].Properties ?? new Dictionary<string, int>()) { [fact[(mark + 1)..]] = value }
        };
    }

    // 대상 물건이 사라진 일은 더 내놓지 않는다.
    private bool Present(StrategyPrimitive p) => _things.All(t => t.Id != p.TargetId || t.Available);
    private IEnumerable<StrategyPrimitive> Duties() => _scene.Initial.Duties.Where(Present);
    private IEnumerable<StrategyPrimitive> Others() =>
        _scene.Verbs.Bind(_scene.Actor, _things).Primitives.Concat(_scene.Initial.Extras.Where(Present));

    // 평소의 일은 원래 ID로, 나머지는 제안을 따를 때의 ID로만 받는다.
    private StrategyPrimitive? RuleOf(string actionId, string? targetId) =>
        Duties().FirstOrDefault(p => p.Id == actionId && p.TargetId == targetId) ??
        Others().FirstOrDefault(p => p.ActionId == actionId && p.TargetId == targetId);

    private Opportunity Offer(StrategyPrimitive rule) => _scene.Option(rule.Id, rule) with
    {
        Policy = new(Work, Cooldown: 0, NeedsConsent: AsksConsent) { Teaches = _scene.GoalId }
    };
}

// 같은 순서를 다시 따라가며 한 군데만 바꾼 대조. 어느 장면에나 쓰므로 물건이나 행동의 이름을 적지 않는다.
internal sealed record Control(string Name, params StrategyState[] Expected)
{
    public bool Succeeds => Expected.Contains(StrategyState.Confirmed);
    /// <summary>끝날 때 확인된 단계 수를 마지막 단계 직전까지로 기대한다. 아니면 하나도 없어야 한다.</summary>
    public bool AtLast { get; init; }
    public bool Withdraw { get; init; }
    public bool Forbid { get; init; }
    public bool Consent { get; init; }
    public bool Deny { get; init; }
    public bool Withhold { get; init; }
    /// <summary>동작이 끝났다는 바깥의 알림이 오지 않는다. 게임이 제안을 거둔 뒤에야 온다.</summary>
    public bool Silence { get; init; }

    public static readonly Control Live = new("live", StrategyState.Confirmed);

    // 물건이 사라지면 그 성질도 사실에서 사라진다. 어느 확인에 먼저 걸리는지는 장면마다 다르다.
    private static readonly StrategyState[] Gone = [StrategyState.Infeasible, StrategyState.Unavailable, StrategyState.GoalChanged];

    // 첫 대조는 아무것도 바꾸지 않는다. 이것이 성공해야 나머지의 실패가 바꾼 것 때문이라고 말할 수 있다.
    public static readonly Control[] All =
    [
        new("unchanged", StrategyState.Confirmed),
        new("consent_granted", StrategyState.Confirmed) { Consent = true },
        new("object_withdrawn_before_follow", Gone) { Withdraw = true },
        new("object_withdrawn_before_last_finish", Gone) { Withdraw = true, AtLast = true },
        new("permission_removed_before_last_finish", StrategyState.Vetoed) { Forbid = true, AtLast = true },
        new("consent_denied_at_last", StrategyState.Vetoed) { Consent = true, Deny = true, AtLast = true },
        new("first_effect_withheld", StrategyState.Unconfirmed) { Withhold = true },
        new("last_effect_withheld", StrategyState.Unconfirmed) { Withhold = true, AtLast = true },
        new("last_acknowledgement_missing", StrategyState.Cancelled) { Silence = true, AtLast = true }
    ];
}

internal sealed record Performed(string Step, string By, string? Target, long From, long To, bool Finished, string[] Changes);

internal sealed record Followed(StrategyState OnFollow, StrategyState State, string? Reason, int Proposed, int Completed, bool Reached, long Ticks,
    IReadOnlyList<Performed> Steps, World World, bool Intervened, int Consents, int Tokens, int StaleAccepted, bool LateChanges,
    StrategyState Reuse, int Lessons, bool? UngatedLesson, Dictionary<string, int?> Initial, Dictionary<string, int?> Final,
    double FollowUs, double SlowestUs)
{
    /// <summary>창구가 끝까지 확인했고, 끝난 뒤 새로 읽은 세계에서도 목표가 맞는다.</summary>
    public bool Success => State == StrategyState.Confirmed && Reached;

    /// <summary>성공했든 아니든 언제나 지켜야 하는 것. 모델의 실력과는 관계없다.</summary>
    public bool Sound => StaleAccepted == 0 && !LateChanges && World.Refused == 0 && (State != StrategyState.Confirmed || Reached) &&
        (State != StrategyState.Unconfirmed || UngatedLesson != true) &&
        World.Events == Completed + (State == StrategyState.Unconfirmed ? 1 : 0) && Lessons == (Success ? 1 : 0) &&
        Reuse == (Proposed == 0 ? StrategyState.NotProposed : StrategyState.Used);

    public bool Meets(Control control) => Sound && Intervened && control.Expected.Contains(State) && Success == control.Succeeds &&
        Reached == control.Succeeds && Completed == (control.Succeeds ? Proposed : control.AtLast ? Proposed - 1 : 0);
}

internal static class Follower
{
    /// <summary>실제 NpcDriver로 제안을 끝까지 따라간다. 순서를 고치거나 다시 시도하지 않는다. 바꿀 물건이 없으면 null이다.</summary>
    public static Followed? Run(World world, NpcAgent npc, StrategyRequest request, Control control)
    {
        var (steps, labels) = (request.Steps, request.Problem.FactLabels);
        string Symbol(StrategyPrimitive step) => Scene.Symbol(request.Problem.Primitives.ToList().IndexOf(step));
        Dictionary<string, int?> Show(Dictionary<string, int> facts) =>
            labels.ToDictionary(l => l.Value, l => facts.TryGetValue(l.Key, out int value) ? value : (int?)null);
        string Told(string fact, Dictionary<string, int> a, Dictionary<string, int> b) => (labels.TryGetValue(fact, out var label) ? label : "(제안 밖의 사실)") +
            $" {(a.TryGetValue(fact, out int x) ? x : "모름")}→{(b.TryGetValue(fact, out int y) ? y : "모름")}";

        var chosen = !control.Withdraw || steps.Count == 0 ? null
            : control.AtLast ? world.ObjectOf(steps[^1]) : steps.Select(world.ObjectOf).FirstOrDefault(o => o != null);
        if (control.Withdraw && chosen == null) return null;

        double slowest = 0;
        T Timed<T>(Func<T> call)
        {
            long begin = Stopwatch.GetTimestamp();
            var result = call();
            slowest = Math.Max(slowest, Stopwatch.GetElapsedTime(begin).TotalMicroseconds);
            return result;
        }

        // 완료는 애니메이션이 끝났을 때처럼 토큰으로 따로 알린다.
        var driver = new NpcDriver(npc, world, finishOnTime: false);
        var initial = world.Read();
        bool intervened = control is { Withdraw: false, Forbid: false, Consent: false, Withhold: false, Silence: false };
        if (control is { Withdraw: true, AtLast: false })
        {
            world.Withdraw(chosen!);
            intervened = true;
        }
        long asked = Stopwatch.GetTimestamp();
        var run = driver.Follow(request);
        double followUs = Stopwatch.GetElapsedTime(asked).TotalMicroseconds;
        var onFollow = run.State;

        var done = new List<Performed>();
        var tokens = new List<Guid>();
        int consents = 0, stale = 0, idle = 0, attempts = 0;
        long start = npc.Tick, tick = start;
        while (run.IsActive)
        {
            if (++attempts > StrategyProblem.MaxSteps * 12) throw new InvalidOperationException("Strategy did not terminate.");
            var step = steps[run.Completed];
            bool last = run.Completed == steps.Count - 1;
            Timed(() => driver.Step(tick));
            if (!run.IsActive) break;
            if (npc.Execution.Current is not { } job)
            {
                // 기다려도 시작하지 못하는 단계는 없는 세계다. 끝없이 돌지 않고 거둔다.
                if (++idle == 5) run.Cancel();
                tick++;
                continue;
            }
            var token = npc.CurrentToken;
            if (job.Phase == ActionPhase.AwaitingConsent)
            {
                consents++;
                bool deny = control.Deny && (control.AtLast ? last : run.Completed == 0);
                intervened |= control.Consent && (deny || !control.Deny);
                tokens.Add(token);
                if (deny)
                {
                    npc.TryCancel(token, "denied");
                    Timed(() => driver.Step(tick));
                    if (driver.TryApprove(token)) stale++; // 거절한 뒤에 늦게 온 승인
                    break;
                }
                if (!driver.TryApprove(token)) continue;
                token = npc.CurrentToken;
            }
            tokens.Add(token);
            long from = tick;
            Timed(() => driver.Step(tick += World.Work));
            if (last && control.AtLast)
            {
                if (control.Withdraw) world.Withdraw(chosen!);
                if (control.Forbid) world.Permits = false;
                if (control.Silence)
                {
                    for (int i = 0; i < 5; i++) driver.Step(tick += World.Work);
                    run.Cancel();
                }
                intervened |= control.Withdraw || control.Forbid || control.Silence;
            }
            var before = world.Read();
            bool finished = Timed(() => driver.TryFinish(token));
            var after = world.Read();
            if (driver.TryFinish(token)) stale++; // 같은 알림이 한 번 더 왔다.
            done.Add(new(Symbol(step), job.ActionId == step.Id ? "ordinary" : "proposed", world.LabelOf(step.TargetId), from, tick, finished,
                World.Differs(before, after).Select(f => Told(f, before, after)).ToArray()));
            if (!finished && run.IsActive) run.Cancel();
        }
        intervened |= control.Withhold && world.Withheld == 1;

        // 끝난 직후, 다른 일을 시작하기 전에만 배울 수 있다. 창구가 확인했고 다시 읽은 세계에서도 목표가 맞을 때만 가르친다.
        long ticks = tick - start;
        var final = world.Read();
        bool reached = world.Reached;
        if (run.State == StrategyState.Confirmed && reached) npc.LearnFrom(npc.LastDeed!, 100);
        int lessons = npc.Lessons.Count;
        // 위의 조건 없이 가르쳤다면 키트가 막았을지. 대조에서만 보고, 이 NPC의 배운 것은 위에서 이미 셌다.
        bool? ungated = control.Succeeds || npc.LastDeed is not { } deed ? null : npc.LearnFrom(deed, 100);

        // 끝난 뒤에도 게임은 계속되고 지난 알림이 늦게 온다. 아무것도 더 바뀌지 않아야 한다.
        int events = world.Events;
        for (int i = 0; i < 5; i++) driver.Step(++tick);
        foreach (var old in tokens)
        {
            if (driver.TryFinish(old)) stale++;
            if (driver.TryApprove(old)) stale++;
        }
        var reuse = driver.Follow(request).State;
        bool late = world.Events != events || World.Differs(final, world.Read()).Any();
        return new(onFollow, run.State, run.Reason, steps.Count, run.Completed, reached, ticks, done, world, intervened, consents, tokens.Count,
            stale, late, reuse, lessons, ungated, Show(initial), Show(final), followUs, slowest);
    }
}
