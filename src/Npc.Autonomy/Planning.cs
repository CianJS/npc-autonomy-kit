using System.Globalization;
using Npc.Decision;
using Npc.Execution;

namespace Npc.Autonomy;

/// <summary>관찰한 사실이 Min 이상 Max 이하라는 조건. 관찰하지 않은 사실은 어떤 조건도 만족하지 않는다.</summary>
public sealed record FactRange(string Fact, int Min = 1, int Max = int.MaxValue);

/// <summary>행동을 마치면 예상하는 변화. Set이면 Value로 바꾸고 아니면 더한다. 경로를 찾을 때만 쓰며 세계에 적용하지 않는다.</summary>
public sealed record FactChange(string Fact, int Value, bool Set = false);

/// <summary>
/// 목표로 가는 한 단계. 앞 단계로 채울 수 있는 조건은 평가 함수가 아니라 Requires에 적는다.
/// Cost는 1 이상이며 합이 가장 작은 경로를 고른다.
/// </summary>
public sealed record PlanStep(IReadOnlyList<FactRange> Requires, IReadOnlyList<FactChange> Effects, int Cost = 1);

/// <summary>
/// 관찰한 사실이 Done을 모두 만족하면 이룬 목표. Need가 있으면 그 욕구가 급할 때만 좇는다.
/// 경로는 MaxSteps단계까지, 한 판단에서 MaxStates개 상태까지만 찾는다.
/// </summary>
public sealed record Aim(IReadOnlyList<FactRange> Done, string? Need = null, int MaxSteps = 16, int MaxStates = 512)
{
    /// <summary>준비 행동까지 역추적해 독립된 업무를 제외한다. false면 이전의 전체 탐색을 사용한다.</summary>
    public bool FocusSearch { get; init; } = true;
}

/// <summary>경로를 실제로 찾아본 목표가 막힌 까닭.</summary>
public enum PlanImpasse
{
    /// <summary>지금 쓸 수 있는 단계로 이를 수 있는 상태를 모두 보았지만 길이 없다.</summary>
    NoRoute,
    /// <summary>MaxSteps나 MaxStates에 걸려 끝까지 찾지 못했다. 길이 없다는 뜻은 아니다.</summary>
    BudgetExhausted
}

public sealed partial class NpcAgent
{
    private sealed record Route(string? Blocked, IReadOnlyList<string> Steps, PlanImpasse? Impasse = null);

    // Detour는 하던 일로 시작하지 않는 경로다. 비용이 같으면 하던 일을 잇는 쪽을 먼저 본다.
    // Spent는 이 경로가 이미 쓴 사건이다. 사건을 쓰지 않은 경로는 null로 두어 할당하지 않는다.
    private sealed record Node(int?[] Facts, Node? Parent, string? Step, long Cost, bool Detour, int Depth, long[]? Spent)
    {
        // 사실이 같은 상태 가운데 먼저 펼친 것.
        public Node? Earlier { get; set; }

        // 더 적은 단계로, 쓴 사건도 더 많지 않게 이 상태에 이미 이르렀으면 다시 펼칠 필요가 없다.
        public bool Covers(Node other) => Depth <= other.Depth &&
            (Spent == null || other.Spent != null && Array.TrueForAll(Spent, id => Array.IndexOf(other.Spent, id) >= 0));
    }

    // 마지막 기준은 큐에 넣은 순서가 아니라 첫 단계부터 견준 ID의 Ordinal 순이다. 길이가 같으므로 끝에서 거슬러 가며 가장 앞선 차이를 남긴다.
    private static readonly IComparer<Node> Cheapest = Comparer<Node>.Create((a, b) =>
    {
        int order = (a.Cost, a.Detour, a.Depth).CompareTo((b.Cost, b.Detour, b.Depth));
        if (order != 0) return order;
        for (; !ReferenceEquals(a, b); a = a.Parent!, b = b.Parent!)
            if (string.CompareOrdinal(a.Step, b.Step) is var step && step != 0) order = step;
        return order;
    });

    // 판단 한 번 동안만 쓴다. 경로는 저장하지 않고 매번 관찰한 사실에서 다시 찾는다.
    private sealed class Planning
    {
        public Dictionary<string, Aim> Aims { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, Route> Routes { get; } = new(StringComparer.Ordinal);
        /// <summary>하던 일의 후보를 게임이 넘긴 그대로 둔 것. 마친 뒤 되풀이하면 시작한 원인이 아니라 여기 적힌 사건을 쓴다.</summary>
        public Opportunity? Offered { get; set; }

        public void Add(Opportunity option)
        {
            if (option.Step is not { } step || option.Goal.Aim is not { } aim)
                throw new ArgumentException($"'{option.Id}' needs both a step and a goal with an aim.");
            if (Bad(step) || Bad(aim.Done) || aim.Done.Count == 0 || aim.Need != null && string.IsNullOrWhiteSpace(aim.Need) ||
                aim.MaxSteps < 1 || aim.MaxStates < 1)
                throw new ArgumentException($"Invalid step or aim: '{option.Id}'.");
            if (!Aims.TryGetValue(option.Goal.Id, out var known)) Aims.Add(option.Goal.Id, aim);
            else if (known with { Done = aim.Done } != aim || !known.Done.SequenceEqual(aim.Done))
                throw new ArgumentException($"Goal '{option.Goal.Id}' has two different aims.");
        }
    }

    private static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> NoRoutes =
        new System.Collections.ObjectModel.ReadOnlyDictionary<string, IReadOnlyList<string>>(new Dictionary<string, IReadOnlyList<string>>());

    private static IReadOnlyDictionary<string, IReadOnlyList<string>> Found(Planning? planning) => planning == null ? NoRoutes
        : new System.Collections.ObjectModel.ReadOnlyDictionary<string, IReadOnlyList<string>>(planning.Routes
            .Where(r => r.Value.Blocked == null).ToDictionary(r => r.Key, r => r.Value.Steps, StringComparer.Ordinal));

    private static readonly IReadOnlyDictionary<string, PlanImpasse> NoImpasses =
        new System.Collections.ObjectModel.ReadOnlyDictionary<string, PlanImpasse>(new Dictionary<string, PlanImpasse>());

    // 막힌 목표가 있을 때만 할당한다.
    private static IReadOnlyDictionary<string, PlanImpasse> Stuck(Planning? planning)
    {
        if (planning == null) return NoImpasses;
        Dictionary<string, PlanImpasse>? stuck = null;
        foreach (var pair in planning.Routes)
            if (pair.Value.Impasse is { } impasse) (stuck ??= new(StringComparer.Ordinal)).Add(pair.Key, impasse);
        return stuck == null ? NoImpasses : new System.Collections.ObjectModel.ReadOnlyDictionary<string, PlanImpasse>(stuck);
    }

    private static bool Helps(Opportunity option, string need) => option.Policy?.Serves?.Need == need || option.Goal.Aim?.Need == need;

    private static bool Bad(IReadOnlyList<FactRange>? ranges) =>
        ranges == null || ranges.Any(r => r == null || string.IsNullOrWhiteSpace(r.Fact) || r.Min > r.Max);

    /// <summary>게임이 넘긴 단계의 형식이 잘못됐다. StrategyProblem도 같은 기준을 쓴다.</summary>
    internal static bool Bad(PlanStep step) => Bad(step.Requires) || step.Effects == null ||
        step.Effects.Any(e => e == null || string.IsNullOrWhiteSpace(e.Fact)) || step.Cost < 1;

    internal static bool Holds(IReadOnlyList<FactRange> ranges, IReadOnlyDictionary<string, int> facts) =>
        ranges.All(r => facts.TryGetValue(r.Fact, out int value) && value >= r.Min && value <= r.Max);

    private static bool Ready(PlanStep step, IReadOnlyDictionary<string, int> facts) => Holds(step.Requires, facts);

    // 지금 시작할 수 없으면 이유를 돌려준다. 직접 받은 명령은 경로와 무관하게 자기 조건만 갖추면 된다.
    private string? OffRoute(Opportunity option, NpcInput input, Planning planning, IEnumerable<Opportunity> library,
        Activity? held, Func<Activity, bool>? valid)
    {
        if (input.RequestedId == option.Id) return Ready(option.Step!, input.Facts) ? null : "precondition";
        if (!planning.Routes.TryGetValue(option.Goal.Id, out var route))
            planning.Routes.Add(option.Goal.Id, route = Plot(option.Goal, input, library, held, planning.Offered, valid));
        // 평소 계획에 길이 없을 때만 제안의 다음 단계를 연다. 길이 열리면 평소 계획이 먼저다.
        if (option.Proposed && route.Blocked is "no_route" or "plan_budget") return Ready(option.Step!, input.Facts) ? null : "precondition";
        return route.Blocked ?? (route.Steps[0] == option.Id ? null : "not_next");
    }

    // 평소 계획에 길이 없는데 제안만 믿고 여는 단계임을 사유에 남긴다. 사유는 하던 일과 함께 저장되므로 불러온 뒤에도 평소 일과 구별된다.
    private static Evaluation Signed(Opportunity option, NpcInput input, Planning planning, Evaluation result) =>
        option.Proposed && result.Status == Eligibility.Allowed && input.RequestedId != option.Id && planning.Routes[option.Goal.Id].Blocked != null
            ? result with { Reason = StrategyPrimitive.Sign(result.Reason) } : result;

    private Route Plot(Goal goal, NpcInput input, IEnumerable<Opportunity> library, Activity? held, Opportunity? offered,
        Func<Activity, bool>? valid)
    {
        var aim = goal.Aim!;
        if (aim.Need != null && FindNeed(aim.Need) is not { Pressing: true }) return new("need_quiet", Array.Empty<string>());
        bool Held(Opportunity o) => held != null && o.Id == held.ActionId && o.TargetId == held.TargetId;
        // 지금 막힌 행동은 뒤 단계로도 쓰지 않는다. 조건을 갖췄는데 게임이 거부하는 행동도 막힌 것으로 본다.
        // 그러지 않으면 금지된 지름길 때문에 하던 대안을 매번 버린다.
        bool waiting = false;
        bool Usable(Opportunity o)
        {
            // 중단, 쿨다운, 예약, 시작 전처럼 기다리면 풀리는 단계가 빠졌으면 길이 없어도 막혔다고 단정하지 않는다.
            if (Occupied(o.Id, o.TargetId, held) != null || Tick < o.Goal.StartsAt || Reserved(o))
            {
                waiting = true;
                return false;
            }
            return Gate(o, input) is { Status: Eligibility.Allowed } allowed &&
                (valid == null || Held(o) || !Ready(o.Step!, input.Facts) || valid(Attempt(o, allowed)));
        }
        // 제안에서만 나온 단계로는 평소 경로를 만들지 않는다. 섞으면 제안과 다른 순서가 생긴다.
        var steps = library.Where(o => o.Step != null && o.Goal.Id == goal.Id && !(o.Proposed && StrategyPrimitive.IsAction(o.Id)) && Usable(o))
            .OrderBy(o => o.Id, StringComparer.Ordinal).ToArray();
        // 하던 일은 남은 시간만큼만 비용으로 센다.
        long Left(Opportunity o) => !Held(o) ? o.Step!.Cost : held!.Policy.Duration == 0 ? 0
            : (long)Math.Ceiling((decimal)o.Step!.Cost * held.Remaining / held.Policy.Duration);
        // 하던 일을 시작한 사건은 이미 썼다. 같은 일을 되풀이하려면 후보에 사건이 없거나, 지금 나설 수 있는 다른 사건이 붙어 있어야 한다.
        var again = offered == null || offered.Goal.Id != goal.Id ? null
            : offered.Incident?.EventId != held!.CauseEventId ? Gate(offered, input).Status == Eligibility.Allowed ? offered : null
            : offered.Incident == null ? offered : null;
        // 이어서 하는 일은 첫 비용이 0일 수 있으므로 기존 동점 처리까지 보존한다.
        var search = aim.FocusSearch && held == null ? Relevant(aim, input.Facts, steps) : steps;
        var route = aim.FocusSearch && held == null ? RequiredSteps(aim, input.Facts, search) : null;
        route ??= Search(aim, input.Facts, search, Left, Held, again, out _);
        // 쓸 수 있는 단계가 하나도 없으면 찾아본 것이 아니라 게임이 허용하지 않은 것이다.
        return route.Impasse != null && (waiting || steps.Length == 0) ? route with { Impasse = null } : route;
    }

    // 실행기가 시작할 때 만드는 것과 같은 모습으로 게임에 미리 묻는다.
    internal Activity Attempt(Opportunity option, Evaluation allowed)
    {
        var policy = option.Policy ?? DefaultPolicy;
        return new(new Intent(Execution.Version + 1, null, null, null), option.Id, option.TargetId, CommandResult.None, allowed.Reason, policy,
            policy.NeedsConsent ? ActionPhase.AwaitingConsent : ActionPhase.Running, policy.Duration, 0, 0, null, false, allowed.EvidenceId)
            { GoalUntil = Deadline(option), CauseEventId = option.Incident?.EventId };
    }

    // 사물까지 펼친 뒤의 추가 행동에 기존 탐색을 적용한다. 게임이나 NPC를 작업 스레드에서 읽지 않는다.
    internal static StrategyRequest.Answer PlanPrimitives(StrategyProblem problem, int maxStates, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var goal = new Goal(problem.GoalId, 0);
        var options = problem.Candidates.Select(i => problem.Primitives[i])
            .Select((p, i) => new Opportunity(i.ToString("D2", CultureInfo.InvariantCulture), p.TargetId,
                goal, _ => Evaluation.Block("preview")) { Step = p.Step })
            .ToArray();
        var aim = problem.Aim with
        {
            MaxStates = Math.Min(maxStates, problem.Aim.MaxStates),
            MaxSteps = Math.Min(StrategyProblem.MaxSteps, problem.Aim.MaxSteps)
        };
        if (aim.FocusSearch) options = Relevant(aim, problem.Facts, options);
        var independent = aim.FocusSearch ? SeparateRequirements(aim, options) : null;
        int spent = 0;
        var path = aim.FocusSearch ? RequiredSteps(aim, problem.Facts, options) : null;
        path ??= Search(aim, problem.Facts, options, o => o.Step!.Cost, _ => false, null, out spent,
            separate: independent, token: token);
        token.ThrowIfCancellationRequested();
        if (path.Impasse is { } why)
            return new(StrategyOutcome.NoIdea, [], why == PlanImpasse.BudgetExhausted
                ? StrategySearchFailure.BudgetExhausted : StrategySearchFailure.NoRoute);
        StrategyRequest.Answer? Checked(Route route)
        {
            var steps = route.Steps.Select(id => problem.Primitives[problem.Candidates[int.Parse(id, CultureInfo.InvariantCulture)]]).ToArray();
            return steps.Length > 0 && new StrategyPath(aim, steps).Judge(0, problem.Facts) == PathFlaw.None
                ? new(StrategyOutcome.Proposed, Array.AsReadOnly(steps)) : null;
        }
        if (Checked(path) is { } found) return found;
        // 평소 탐색은 조건에 없는 부수 효과를 생략한다. 검증에서 막힌 경우에만 남은 예산으로 그 값까지 추적한다.
        if (aim.FocusSearch && spent < aim.MaxStates)
        {
            var exact = Search(aim with { MaxStates = aim.MaxStates - spent }, problem.Facts, options,
                o => o.Step!.Cost, _ => false, null, out _, exact: true, separate: independent, token: token);
            token.ThrowIfCancellationRequested();
            if (exact.Impasse == PlanImpasse.BudgetExhausted)
                return new(StrategyOutcome.NoIdea, [], StrategySearchFailure.BudgetExhausted);
            if (Checked(exact) is { } repaired) return repaired;
        }
        return new(StrategyOutcome.NoIdea, [], StrategySearchFailure.InvalidPath);
    }

    // 조건을 바꿀 수 있는 모든 생산자를 남긴다. 가감은 원래 값이 있어야 하고 정수 범위에도 들어야 한다.
    private static Opportunity[] Relevant(Aim aim, IReadOnlyDictionary<string, int> facts, Opportunity[] steps)
    {
        if (steps.Length < 2) return steps;
        var written = new HashSet<string>(StringComparer.Ordinal);
        foreach (var option in steps)
            foreach (var effect in option.Step!.Effects) written.Add(effect.Fact);
        var needed = new HashSet<string>(aim.Done.Select(r => r.Fact), StringComparer.Ordinal);
        var keep = new bool[steps.Length];
        int before, count = 0;
        do
        {
            before = needed.Count;
            for (int i = 0; i < steps.Length; i++)
            {
                if (keep[i]) continue;
                var step = steps[i].Step!;
                if (!step.Effects.Any(e => needed.Contains(e.Fact))) continue;
                if (step.Requires.Any(r => !written.Contains(r.Fact) &&
                    (!facts.TryGetValue(r.Fact, out int v) || v < r.Min || v > r.Max))) continue;
                keep[i] = true;
                count++;
                foreach (var range in step.Requires) needed.Add(range.Fact);
                foreach (var change in step.Effects)
                    if (!change.Set) needed.Add(change.Fact);
            }
        } while (needed.Count != before);
        return count == steps.Length ? steps : steps.Where((_, i) => keep[i]).ToArray();
    }

    // 조건을 한 번씩 켜기만 하고 생산자가 유일하면 필요한 단계의 집합이 정해진다.
    // 가능한 순열을 펼치지 않고 선행 조건을 역추적한다. 소비·대안·사건이 섞이면 기존 비용 탐색을 쓴다.
    private static Route? RequiredSteps(Aim aim, IReadOnlyDictionary<string, int> facts, Opportunity[] steps)
    {
        static bool Flag(FactRange r) => r.Min == 1 && r.Max == int.MaxValue;
        if (steps.Length < 3 || !aim.Done.All(Flag) || Holds(aim.Done, facts)) return null;
        var producers = new Dictionary<string, Opportunity>(StringComparer.Ordinal);
        foreach (var option in steps)
        {
            if (option.Incident != null || !option.Step!.Requires.All(Flag)) return null;
            foreach (var effect in option.Step.Effects)
                if (!effect.Set || effect.Value != 1 || !producers.TryAdd(effect.Fact, option)) return null;
        }
        var pending = new Stack<FactRange>(aim.Done);
        var needed = new HashSet<string>(StringComparer.Ordinal);
        while (pending.Count != 0)
        {
            var key = pending.Pop().Fact;
            if (facts.TryGetValue(key, out int v) && v >= 1) continue;
            if (!producers.TryGetValue(key, out var producer)) return null;
            if (needed.Add(producer.Id))
                foreach (var requirement in producer.Step!.Requires) pending.Push(requirement);
        }
        if (needed.Count > aim.MaxSteps || needed.Count > aim.MaxStates) return null;
        var ready = new HashSet<string>(StringComparer.Ordinal);
        bool Available(FactRange range) => ready.Contains(range.Fact) ||
            facts.TryGetValue(range.Fact, out int value) && value >= 1;
        var order = new List<string>(needed.Count);
        while (needed.Count > 0)
        {
            // steps는 기존 경로의 동점 순서다. 순환 의존성에는 부분 경로를 내보내지 않는다.
            var next = steps.FirstOrDefault(o => needed.Contains(o.Id) && o.Step!.Requires.All(Available));
            if (next == null) return null;
            needed.Remove(next.Id);
            order.Add(next.Id);
            foreach (var effect in next.Step!.Effects) ready.Add(effect.Fact);
        }
        return new Route(null, order.AsReadOnly());
    }

    // 마지막 행동이 하나이고 각 준비 행동이 한 가지 사실만 읽고 쓰면 준비 순서를 서로 바꿀 수 있다.
    // 사건, 예약, 진행 중인 일의 비용이 붙지 않는 추가 행동 탐색에만 적용한다.
    private static IReadOnlyList<FactRange>? SeparateRequirements(Aim aim, Opportunity[] steps)
    {
        if (aim.Done.Count != 1 || steps.Length < 3) return null;
        PlanStep? finish = null;
        foreach (var option in steps)
        {
            var step = option.Step!;
            if (step.Effects.Count != 1) return null;
            var key = step.Effects[0].Fact;
            if (key == aim.Done[0].Fact)
            {
                if (finish != null || step.Requires.Count < 2) return null;
                finish = step;
            }
            else if (step.Requires.Any(r => r.Fact != key)) return null;
        }
        return finish?.Requires;
    }

    // 비용이 작은 상태부터 펼친다. 조건에 나오지 않는 사실은 상태를 늘리지 않도록 무시한다.
    // 사건 하나에는 한 번만 나설 수 있으므로 한 경로도 같은 사건을 두 번 쓰지 않는다. again은 하던 일을 되풀이할 때의 후보다.
    private static Route Search(Aim aim, IReadOnlyDictionary<string, int> facts, Opportunity[] steps,
        Func<Opportunity, long> firstCost, Func<Opportunity, bool> held, Opportunity? again, out int expanded, bool exact = false,
        IReadOnlyList<FactRange>? separate = null, CancellationToken token = default)
    {
        expanded = 0;
        var slot = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var range in aim.Done.Concat(steps.SelectMany(o => o.Step!.Requires))) slot.TryAdd(range.Fact, slot.Count);
        if (exact)
            foreach (var change in steps.SelectMany(o => o.Step!.Effects))
                if (!change.Set) slot.TryAdd(change.Fact, slot.Count);
        var start = new int?[slot.Count];
        foreach (var pair in slot) if (facts.TryGetValue(pair.Key, out int value)) start[pair.Value] = value;
        bool Met(IReadOnlyList<FactRange> ranges, int?[] state) =>
            ranges.All(r => state[slot[r.Fact]] is { } value && value >= r.Min && value <= r.Max);
        if (Met(aim.Done, start)) return new("goal_met", Array.Empty<string>());
        // 이 단계가 새로 쓸 사건. 하던 일을 잇는 첫 단계는 새로 쓰지 않는다.
        long? Spends(Opportunity o, Node at) => (!held(o) ? o : at.Depth == 0 ? null : again)?.Incident?.EventId;
        bool Unspent(Opportunity o, Node at) => (at.Depth == 0 || again != null || !held(o)) &&
            (at.Spent == null || Spends(o, at) is not { } id || Array.IndexOf(at.Spent, id) < 0);

        var open = new SortedSet<Node>(Cheapest) { new(start, null, null, 0, true, 0, null) };
        // 비싸도 단계가 적거나 사건을 덜 쓴 길은 남겨야 그 뒤의 경로를 놓치지 않는다.
        var seen = new Dictionary<string, Node>(StringComparer.Ordinal);
        bool cut = false;
        while (open.Min is { } node)
        {
            token.ThrowIfCancellationRequested();
            open.Remove(node);
            if (Met(aim.Done, node.Facts))
            {
                var route = new List<string>();
                for (var at = node; at.Step != null; at = at.Parent!) route.Add(at.Step);
                route.Reverse();
                return new(null, route.AsReadOnly());
            }
            var key = string.Join(",", node.Facts);
            seen.TryGetValue(key, out var earlier);
            var cover = earlier;
            while (cover != null && !cover.Covers(node)) cover = cover.Earlier;
            if (cover != null) continue;
            var next = steps.Where(o => Met(o.Step!.Requires, node.Facts) && Unspent(o, node)).ToArray();
            if (node.Depth == aim.MaxSteps)
            {
                cut |= next.Length != 0;
                continue;
            }
            if (expanded == aim.MaxStates) return new("plan_budget", Array.Empty<string>(), PlanImpasse.BudgetExhausted);
            expanded++;
            node.Earlier = earlier;
            seen[key] = node;
            // 첫 후보가 미충족 조건의 유일한 다음 단계면 어떤 해에도 필요하다. 먼저 실행해도
            // 다른 조건과 비용이 변하지 않고, 원래 ID 동점 순서에서도 그 후보가 앞선다.
            if (separate != null && next.Length > 1)
            {
                string fact = next[0].Step!.Effects[0].Fact;
                if (fact != aim.Done[0].Fact &&
                    separate.Any(r => r.Fact == fact && (node.Facts[slot[fact]] is not int v || v < r.Min || v > r.Max)) &&
                    !next.Skip(1).Any(o => o.Step!.Effects[0].Fact == fact))
                    next = [next[0]];
            }
            foreach (var option in next)
            {
                var spent = Spends(option, node) is not { } cause ? node.Spent : node.Spent == null ? [cause] : [.. node.Spent, cause];
                var after = (int?[])node.Facts.Clone();
                bool valid = true;
                foreach (var change in option.Step!.Effects)
                {
                    if (!slot.TryGetValue(change.Fact, out int at)) continue;
                    if (change.Set) after[at] = change.Value;
                    else if (after[at] is { } old)
                    {
                        long value = (long)old + change.Value;
                        if (exact && (value < int.MinValue || value > int.MaxValue)) { valid = false; break; }
                        after[at] = (int)Math.Clamp(value, int.MinValue, int.MaxValue);
                    }
                    else if (exact) { valid = false; break; }
                }
                if (!valid) continue;
                open.Add(new(after, node, option.Id, node.Cost + (node.Depth == 0 ? firstCost(option) : option.Step.Cost),
                    node.Depth == 0 ? !held(option) : node.Detour, node.Depth + 1, spent));
            }
        }
        return cut ? new("plan_budget", Array.Empty<string>(), PlanImpasse.BudgetExhausted)
            : new("no_route", Array.Empty<string>(), PlanImpasse.NoRoute);
    }
}
