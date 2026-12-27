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
public sealed record Aim(IReadOnlyList<FactRange> Done, string? Need = null, int MaxSteps = 8, int MaxStates = 512);

public sealed partial class NpcAgent
{
    private sealed record Route(string? Blocked, IReadOnlyList<string> Steps);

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
            static bool Bad(IReadOnlyList<FactRange>? ranges) =>
                ranges == null || ranges.Any(r => r == null || string.IsNullOrWhiteSpace(r.Fact) || r.Min > r.Max);
            if (option.Step is not { } step || option.Goal.Aim is not { } aim)
                throw new ArgumentException($"'{option.Id}' needs both a step and a goal with an aim.");
            if (Bad(step.Requires) || step.Effects == null || step.Effects.Any(e => e == null || string.IsNullOrWhiteSpace(e.Fact)) ||
                step.Cost < 1 || Bad(aim.Done) || aim.Done.Count == 0 || aim.Need != null && string.IsNullOrWhiteSpace(aim.Need) ||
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

    private static bool Helps(Opportunity option, string need) => option.Policy?.Serves?.Need == need || option.Goal.Aim?.Need == need;

    private static bool Ready(PlanStep step, IReadOnlyDictionary<string, int> facts) =>
        step.Requires.All(r => facts.TryGetValue(r.Fact, out int value) && value >= r.Min && value <= r.Max);

    // 지금 시작할 수 없으면 이유를 돌려준다. 직접 받은 명령은 경로와 무관하게 자기 조건만 갖추면 된다.
    private string? OffRoute(Opportunity option, NpcInput input, Planning planning, IEnumerable<Opportunity> library,
        Activity? held, Func<Activity, bool>? valid)
    {
        if (input.RequestedId == option.Id) return Ready(option.Step!, input.Facts) ? null : "precondition";
        if (!planning.Routes.TryGetValue(option.Goal.Id, out var route))
            planning.Routes.Add(option.Goal.Id, route = Plot(option.Goal, input, library, held, planning.Offered, valid));
        return route.Blocked ?? (route.Steps[0] == option.Id ? null : "not_next");
    }

    private Route Plot(Goal goal, NpcInput input, IEnumerable<Opportunity> library, Activity? held, Opportunity? offered,
        Func<Activity, bool>? valid)
    {
        var aim = goal.Aim!;
        if (aim.Need != null && FindNeed(aim.Need) is not { Pressing: true }) return new("need_quiet", Array.Empty<string>());
        bool Held(Opportunity o) => held != null && o.Id == held.ActionId && o.TargetId == held.TargetId;
        // 지금 막힌 행동은 뒤 단계로도 쓰지 않는다. 조건을 갖췄는데 게임이 거부하는 행동도 막힌 것으로 본다.
        // 그러지 않으면 금지된 지름길 때문에 하던 대안을 매번 버린다.
        bool Usable(Opportunity o) => Occupied(o.Id, o.TargetId, held) == null &&
            Gate(o, input) is { Status: Eligibility.Allowed } allowed &&
            (valid == null || Held(o) || !Ready(o.Step!, input.Facts) || valid(Attempt(o, allowed)));
        var steps = library.Where(o => o.Step != null && o.Goal.Id == goal.Id && Usable(o))
            .OrderBy(o => o.Id, StringComparer.Ordinal).ToArray();
        // 하던 일은 남은 시간만큼만 비용으로 센다.
        long Left(Opportunity o) => !Held(o) ? o.Step!.Cost : held!.Policy.Duration == 0 ? 0
            : (long)Math.Ceiling((decimal)o.Step!.Cost * held.Remaining / held.Policy.Duration);
        // 하던 일을 시작한 사건은 이미 썼다. 같은 일을 되풀이하려면 후보에 사건이 없거나, 지금 나설 수 있는 다른 사건이 붙어 있어야 한다.
        var again = offered == null || offered.Goal.Id != goal.Id ? null
            : offered.Incident?.EventId != held!.CauseEventId ? Gate(offered, input).Status == Eligibility.Allowed ? offered : null
            : offered.Incident == null ? offered : null;
        return Search(aim, input.Facts, steps, Left, Held, again);
    }

    // 실행기가 시작할 때 만드는 것과 같은 모습으로 게임에 미리 묻는다.
    private Activity Attempt(Opportunity option, Evaluation allowed)
    {
        var policy = option.Policy ?? DefaultPolicy;
        return new(new Intent(Execution.Version + 1, null, null, null), option.Id, option.TargetId, CommandResult.None, allowed.Reason, policy,
            policy.NeedsConsent ? ActionPhase.AwaitingConsent : ActionPhase.Running, policy.Duration, 0, 0, null, false, allowed.EvidenceId)
            { GoalUntil = Deadline(option), CauseEventId = option.Incident?.EventId };
    }

    // 비용이 작은 상태부터 펼친다. 조건에 나오지 않는 사실은 상태를 늘리지 않도록 무시한다.
    // 사건 하나에는 한 번만 나설 수 있으므로 한 경로도 같은 사건을 두 번 쓰지 않는다. again은 하던 일을 되풀이할 때의 후보다.
    private static Route Search(Aim aim, IReadOnlyDictionary<string, int> facts, Opportunity[] steps,
        Func<Opportunity, long> firstCost, Func<Opportunity, bool> held, Opportunity? again)
    {
        var slot = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var range in aim.Done.Concat(steps.SelectMany(o => o.Step!.Requires))) slot.TryAdd(range.Fact, slot.Count);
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
        int expanded = 0;
        bool cut = false;
        while (open.Min is { } node)
        {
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
            if (expanded++ == aim.MaxStates) return new("plan_budget", Array.Empty<string>());
            node.Earlier = earlier;
            seen[key] = node;
            foreach (var option in next)
            {
                var spent = Spends(option, node) is not { } cause ? node.Spent : node.Spent == null ? [cause] : [.. node.Spent, cause];
                var after = (int?[])node.Facts.Clone();
                foreach (var change in option.Step!.Effects)
                {
                    if (!slot.TryGetValue(change.Fact, out int at)) continue;
                    if (change.Set) after[at] = change.Value;
                    // 모르는 사실에 더해도 여전히 모른다.
                    else if (after[at] is { } old) after[at] = (int)Math.Clamp((long)old + change.Value, int.MinValue, int.MaxValue);
                }
                open.Add(new(after, node, option.Id, node.Cost + (node.Depth == 0 ? firstCost(option) : option.Step.Cost),
                    node.Depth == 0 ? !held(option) : node.Detour, node.Depth + 1, spent));
            }
        }
        return new(cut ? "plan_budget" : "no_route", Array.Empty<string>());
    }
}
