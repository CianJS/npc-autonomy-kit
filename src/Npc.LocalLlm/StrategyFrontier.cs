using System.Globalization;
using Npc.Autonomy;

namespace Npc.LocalLlm;

/// <summary>
/// 못 채운 조건에서 거꾸로 짚어 지금 할 수 있는 다음 행동을 모은다. 제안 하나에서 조건과 탐색 공간을 재사용한다.
/// </summary>
internal sealed class StrategyFrontier
{
    private readonly StrategyProblem _problem;
    private readonly PlanStep[] _steps;
    private readonly IReadOnlyList<FactRange>?[] _requires;

    internal StrategyFrontier(StrategyProblem problem)
    {
        _problem = problem;
        _steps = problem.Primitives.Select(p => p.Step).ToArray();
        _requires = _steps.Select(Requirements).ToArray();
    }

    // 아직 못 채운 조건. Users는 이 조건 때문에 막힌 행동의 번호이고 목표의 조건이면 비어 있다.
    internal sealed class Need
    {
        public Need(FactRange range) => Range = range;
        public FactRange Range { get; }
        public List<int> Users { get; } = new();
    }

    internal sealed class Choice
    {
        public Choice(int index, IReadOnlyList<Need> fills, IReadOnlyDictionary<string, int> after) =>
            (Index, Fills, After) = (index, fills, after);
        public int Index { get; }
        public IReadOnlyList<Need> Fills { get; }
        public IReadOnlyDictionary<string, int> After { get; }
    }

    /// <summary>
    /// 목표에서 가장 가까운 깊이의 후보를 돌려준다. 이미 본 상태나 나머지 목표를 이룰 수 없는 선택은 뺀다.
    /// 같은 조건은 한 번만 펼치므로 조건이 서로 물려 있어도 끝난다.
    /// </summary>
    internal IReadOnlyList<Choice> Find(IReadOnlyDictionary<string, int> facts, ISet<string> seen)
    {
        var visited = new HashSet<FactRange>();
        var needs = _problem.Aim.Done.Where(r => Distance(r, facts) != 0 && visited.Add(r)).Select(r => new Need(r)).ToList();
        while (needs.Count > 0)
        {
            var choices = new List<Choice>();
            var next = new List<Need>();
            foreach (var i in _problem.Candidates)
            {
                if (_requires[i] is not { } required) continue;
                var fills = needs.Where(n => Distance(n.Range, After(_steps[i], n.Range.Fact, facts)) < Distance(n.Range, facts)).ToArray();
                if (fills.Length == 0) continue;
                var missing = required.Where(r => Distance(r, facts) != 0).ToArray();
                if (missing.Length == 0)
                {
                    var after = Apply(_steps[i], facts);
                    if (!seen.Contains(Key(_problem, after))) choices.Add(new(i, fills, after));
                    continue;
                }
                foreach (var range in missing)
                {
                    if (visited.Add(range)) next.Add(new(range));
                    if (next.Find(n => n.Range == range) is { } need && !need.Users.Contains(i)) need.Users.Add(i);
                }
            }
            // 다른 선택이나 준비 동작이 없으면 선행 검사를 생략한다. 막힌 순서는 WalkAsync가 끝까지 걸러 낸다.
            if (choices.Count > 1 || next.Count != 0)
                choices.RemoveAll(c => !CanStillReach(c.After, StrategyProblem.MaxSteps - seen.Count));
            if (choices.Count > 0) return choices;
            needs = next;
        }
        return Array.Empty<Choice>();
    }

    // 앞서 고른 행동은 고정한다. 적은 비용을 먼저 시도하고, 목표에 닿은 가지의 기록만 남긴다.
    internal bool Complete(IReadOnlyList<Choice> choices, List<StrategyTraceStep> steps, ISet<string> seen, Action check)
    {
        int remaining = Math.Min(64, _problem.Aim.MaxStates);
        bool Visit(IReadOnlyList<Choice> options)
        {
            check();
            if (remaining == 0 || options.Count == 0 || steps.Count >= StrategyProblem.MaxSteps) return false;
            remaining--;
            var eligible = Array.AsReadOnly(options.Select(c => c.Index).ToArray());
            foreach (int i in Enumerable.Range(0, options.Count).OrderBy(i => _steps[options[i].Index].Cost))
            {
                check();
                var next = options[i].After;
                var key = Key(_problem, next);
                if (!seen.Add(key)) continue;
                steps.Add(new StrategyTraceStep(eligible, false) { Position = i });
                if (Holds(_problem.Aim.Done, next) || remaining > 0 && steps.Count < StrategyProblem.MaxSteps &&
                    Visit(Find(next, seen))) return true;
                steps.RemoveAt(steps.Count - 1);
                seen.Remove(key);
            }
            return false;
        }
        return Visit(choices);
    }

    // 각 사실이 가질 수 있는 값의 범위만 넓힌다. 서로 배타적인 효과도 함께 허용하므로
    // 불가능한 가지를 버리는 데만 쓰고, 가능하다는 판정이나 실행 허가로 쓰지 않는다.
    private readonly Dictionary<string, (long Low, long High)> _now = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (long Low, long High)> _next = new(StringComparer.Ordinal);

    private bool Overlaps(IReadOnlyList<FactRange> conditions)
    {
        for (int i = 0; i < conditions.Count; i++)
        {
            var r = conditions[i];
            if (!_now.TryGetValue(r.Fact, out var span) || span.High < r.Min || span.Low > r.Max) return false;
        }
        return true;
    }

    private bool CanStillReach(IReadOnlyDictionary<string, int> facts, int remaining)
    {
        _now.Clear();
        _next.Clear();
        foreach (var pair in facts) _now[pair.Key] = _next[pair.Key] = (pair.Value, pair.Value);
        while (!Overlaps(_problem.Aim.Done))
        {
            if (remaining-- <= 0) return false;
            bool changed = false;
            foreach (var i in _problem.Candidates)
            {
                if (_requires[i] is not { } required || !Overlaps(required)) continue;
                var step = _steps[i];
                foreach (var effect in step.Effects)
                {
                    var key = effect.Fact;
                    bool known = _now.TryGetValue(key, out var span);
                    // 같은 사실을 여러 번 바꾸면 중간값을 쓰지 않는다.
                    if (After(step, key, known ? span.Low : null) is not { } low ||
                        After(step, key, known ? span.High : null) is not { } high) continue;
                    if (_next.TryGetValue(key, out var old))
                    {
                        if (low >= old.Low && high <= old.High) continue;
                        (low, high) = (Math.Min(low, old.Low), Math.Max(high, old.High));
                    }
                    _next[key] = (low, high);
                    changed = true;
                }
            }
            if (!changed) return false;
            foreach (var pair in _next) _now[pair.Key] = pair.Value;
        }
        return true;
    }

    internal static bool Holds(IReadOnlyList<FactRange> ranges, IReadOnlyDictionary<string, int> facts) =>
        ranges.All(r => Distance(r, facts) == 0);

    /// <summary>Find가 돌려준 행동에만 쓴다. 모르는 값에 더하거나 int를 넘으면 예외다.</summary>
    private static Dictionary<string, int> Apply(PlanStep step, IReadOnlyDictionary<string, int> facts)
    {
        var after = new Dictionary<string, int>(facts, StringComparer.Ordinal);
        foreach (var change in step.Effects)
            after[change.Fact] = change.Set ? change.Value : checked(after[change.Fact] + change.Value);
        return after;
    }

    internal static string Key(StrategyProblem problem, IReadOnlyDictionary<string, int> facts) => string.Join(",",
        problem.FactLabels.Keys.Select(f => facts.TryGetValue(f, out int value) ? value.ToString(CultureInfo.InvariantCulture) : "?"));

    // 적힌 조건에, 모든 결과를 계산할 수 있는 시작값의 범위를 더한다. 어떤 값에서도 계산할 수 없으면 null이다.
    // 조건으로 두면 앞선 행동이 값을 정해 준 뒤에는 할 수 있다.
    private static IReadOnlyList<FactRange>? Requirements(PlanStep step)
    {
        var all = step.Requires.ToList();
        foreach (var changes in step.Effects.GroupBy(e => e.Fact, StringComparer.Ordinal))
        {
            // Set 전에는 시작값에서 얼마나 벗어나는지, 뒤에는 값 자체를 따라간다.
            long sum = 0, low = 0, high = 0;
            bool set = false;
            foreach (var change in changes)
            {
                sum = change.Set ? change.Value : sum + change.Value;
                set |= change.Set;
                if (!set) (low, high) = (Math.Min(low, sum), Math.Max(high, sum));
                else if (sum is < int.MinValue or > int.MaxValue) return null;
            }
            if (changes.First().Set) continue;
            long min = int.MinValue - low, max = int.MaxValue - high;
            if (min > max) return null;
            // 적힌 조건이 이미 보장하면 같은 말을 되풀이하지 않는다.
            if (!step.Requires.Any(r => r.Fact == changes.Key && r.Min >= min && r.Max <= max))
                all.Add(new(changes.Key, (int)min, (int)max));
        }
        return all;
    }

    // 사실 하나의 값만 따라간다. 조건이 아직 안 맞는 행동에도 쓰므로 넘치는 값도 그대로 둔다. 모르는 값에 더하면 여전히 모른다.
    private static long? After(PlanStep step, string fact, IReadOnlyDictionary<string, int> facts) =>
        After(step, fact, facts.TryGetValue(fact, out int known) ? known : null);

    private static long? After(PlanStep step, string fact, long? value)
    {
        foreach (var change in step.Effects)
            if (change.Fact == fact) value = change.Set ? change.Value : value + change.Value;
        return value;
    }

    private static long Distance(FactRange range, IReadOnlyDictionary<string, int> facts) =>
        Distance(range, facts.TryGetValue(range.Fact, out int value) ? value : (long?)null);

    // 맞으면 0. 모르는 값은 가장 멀다. 그래서 값을 정하는 결과는 진전이고 모르는 값에 더하는 결과는 아니다.
    private static long Distance(FactRange range, long? value) => value is not { } known ? long.MaxValue
        : known < range.Min ? range.Min - known
        : known > range.Max ? known - range.Max : 0;
}
