using System.Security.Cryptography;
using System.Text;

namespace Npc.Autonomy;

/// <summary>제안의 단계가 통하지 않은 까닭. 값은 저장되므로 바꾸지 않는다. 게임이 적은 사유는 담지 않는다.</summary>
public enum StrategyCause
{
    /// <summary>동의를 물었지만 상대가 거절했다.</summary>
    Refused,
    /// <summary>평가 함수나 Allows가 막았다.</summary>
    Forbidden,
    /// <summary>행동이나 물건이 없어졌거나 달라졌다.</summary>
    Unavailable,
    /// <summary>그 순서로는 할 수 없거나 필요 없는 단계였다.</summary>
    Infeasible,
    /// <summary>해 봤지만 최종 실패했다.</summary>
    Failed,
    /// <summary>끝냈지만 적어 둔 결과가 보이지 않았다.</summary>
    Unconfirmed
}

/// <summary>
/// 통하지 않은 행동 하나. 같은 목표에서 같은 신원의 행동을 같은 상대와 할 때만 쓴다. Shown은 요청에 실은 횟수다.
/// Partner는 그때 함께한 상대이고, 상대가 없는 행동이면 null이다. 모델에는 보내지 않는다.
/// </summary>
public sealed record StrategySetback(string GoalId, string ActionId, string? TargetId, StrategyCause Cause, int Shown = 0, string? Partner = null)
{
    internal bool Blocks => Cause is StrategyCause.Refused or StrategyCause.Forbidden;

    internal bool IsAbout(string goalId, StrategyPrimitive step, string? partner) =>
        GoalId == goalId && ActionId == step.Id && TargetId == step.TargetId && Partner == partner;
}

/// <summary>한 단계를 함께할 상대. Known이 false면 게임이 아직 알려 주지 않았다.</summary>
internal readonly record struct StepPartner(bool Known, string? Id);

/// <summary>기억한 단계의 신원. Partner는 그때 함께한 상대다.</summary>
public sealed record LearnedStep(string Id, string? TargetId, string? Partner);

/// <summary>끝까지 확인한 순서 하나. Seal은 그때의 장면을 견주는 해시이며 사실의 값이나 이름은 담지 않는다.</summary>
public sealed record LearnedStrategy(string GoalId, string Seal, IReadOnlyList<LearnedStep> Steps);

/// <summary>오래된 것부터 적는다. AgentSnapshot과 따로, 같은 시점에 저장한다.</summary>
public sealed record StrategyMemorySnapshot(int Version, string Game, string Npc, IReadOnlyList<LearnedStrategy> Strategies,
    IReadOnlyList<StrategySetback> Setbacks)
{
    /// <summary>버전 2에서만 쓰는 미해제 거절. 버전 1의 거절은 Setbacks에서 옮겨 읽는다.</summary>
    public IReadOnlyList<StrategySetback>? Refusals { get; init; }
}

/// <summary>
/// 선택 사항. 한 게임의 NPC 하나가 끝까지 해내고 세계에서 확인한 순서와, 통하지 않은 행동의 까닭을 기억한다. TryRequest에 넘겨 쓴다.
/// 행동을 시작하거나 세계를 바꾸지 않는다. 꺼낸 순서도 NpcDriver.Follow가 새 제안과 똑같이 확인한다. 게임 스레드에서만 쓴다.
/// </summary>
public sealed class StrategyMemory
{
    public const int MaxCapacity = 64;
    /// <summary>일시적인 실패의 한도. 명시적으로 거절한 행동은 여기에 포함되지 않는다.</summary>
    public const int MaxSetbacks = 8;
    /// <summary>일시적인 까닭 하나를 다음 요청에 싣는 최대 횟수. 동의 거절은 횟수로 풀리지 않는다.</summary>
    public const int MaxShown = 3;
    private const int WithRefusals = 2, SealLength = 44;
    // 쉬는 시각은 StrategyAdvisor를 바꿔도 이어지므로 모두 같은 시계로 잰다.
    private static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();

    // 오래전에 확인한 것부터. RestUntil은 꺼낸 순서가 성공하지 못했을 때 바로 되풀이하지 않을 시각이며 저장하지 않는다.
    private readonly List<(LearnedStrategy Strategy, long RestUntil)> _known = new();
    private readonly List<StrategySetback> _setbacks = new();
    private readonly Dictionary<(string Goal, string Action, string? Target, string? Partner), StrategySetback> _refusals = new();

    /// <param name="capacity">기억할 순서의 수. 넘으면 가장 오래전에 확인한 것부터 잊는다.</param>
    public StrategyMemory(string gameId, string npcId, int capacity = 16)
    {
        StrategyProblem.CheckId(gameId);
        StrategyProblem.CheckId(npcId);
        if (capacity is < 1 or > MaxCapacity) throw new ArgumentOutOfRangeException(nameof(capacity));
        (GameId, NpcId, Capacity) = (gameId, npcId, capacity);
    }

    public string GameId { get; }
    public string NpcId { get; }
    public int Capacity { get; }

    /// <summary>기억하고 있는 순서의 수.</summary>
    public int Count => _known.Count;

    /// <summary>거절과 일시적 실패의 사본. 판단할 때는 후보에 해당하는 항목만 조회한다.</summary>
    public IReadOnlyList<StrategySetback> Setbacks => _refusals.Values.Concat(_setbacks).ToArray();

    /// <summary>상대나 게임이 다시 시도해도 된다고 알려 왔을 때 해당 기록만 지운다. 실행 동의는 별도로 받는다.</summary>
    public bool AllowRetry(string goalId, string actionId, string? targetId, string? partner = null) =>
        _refusals.Remove((goalId, actionId, targetId, partner)) ||
        _setbacks.RemoveAll(s => s.Blocks && s.GoalId == goalId && s.ActionId == actionId && s.TargetId == targetId && s.Partner == partner) != 0;

    internal StrategySetback? Find(string goalId, StrategyPrimitive step, string? partner)
    {
        if (_refusals.TryGetValue((goalId, step.Id, step.TargetId, partner), out var refusal)) return refusal;
        foreach (var item in _setbacks)
            if (item.IsAbout(goalId, step, partner)) return item;
        return null;
    }

    internal bool Blocks(string goalId, StrategyPrimitive step, string? partner) =>
        Find(goalId, step, partner)?.Blocks == true;

    /// <summary>해결 순서와 일시적 실패를 잊는다. 명시적 거절은 AllowRetry로만 푼다.</summary>
    public void Forget(string goalId)
    {
        _known.RemoveAll(k => k.Strategy.GoalId == goalId);
        _setbacks.RemoveAll(s => s.GoalId == goalId);
    }

    public StrategyMemorySnapshot Capture() =>
        new(_refusals.Count == 0 ? 1 : WithRefusals, GameId, NpcId, _known.Select(k => k.Strategy).ToArray(), _setbacks.ToArray())
        {
            Refusals = _refusals.Count == 0 ? null : _refusals.Values.ToArray()
        };

    /// <summary>
    /// 다른 게임이나 NPC의 것, 모르는 번호, 한도를 넘거나 잘못된 기록이 하나라도 있으면 InvalidDataException이다.
    /// capacity가 저장한 수보다 작으면 최근에 확인한 것만 남긴다.
    /// </summary>
    public static StrategyMemory Restore(string gameId, string npcId, StrategyMemorySnapshot saved, int capacity = 16)
    {
        ArgumentNullException.ThrowIfNull(saved);
        var memory = new StrategyMemory(gameId, npcId, capacity);
        if (saved.Version is not (1 or WithRefusals) || saved.Game != gameId || saved.Npc != npcId ||
            (saved.Version == 1 ? saved.Refusals != null : saved.Refusals is not { Count: > 0 }) ||
            saved.Strategies is not { Count: <= MaxCapacity } strategies || saved.Setbacks is not { Count: <= MaxSetbacks } setbacks)
            throw new InvalidDataException("Invalid strategy memory, owner or version.");
        static bool Named(string? id) => !string.IsNullOrWhiteSpace(id) && Fits(id);
        static bool Optional(string? id) => id == null || Named(id);
        foreach (var known in strategies)
        {
            if (known == null || !Named(known.GoalId) || known.Seal?.Length != SealLength || memory._known.Exists(k => k.Strategy.Seal == known.Seal) ||
                known.Steps is not { Count: >= 1 and <= StrategyProblem.MaxSteps } steps ||
                steps.Any(s => s == null || !Named(s.Id) || !Optional(s.TargetId) || !Optional(s.Partner)))
                throw new InvalidDataException("Invalid learned strategy.");
            memory._known.Add((known with { Steps = Array.AsReadOnly(steps.ToArray()) }, 0));
        }
        void ReadSetback(StrategySetback setback, bool separate)
        {
            if (setback == null || !Named(setback.GoalId) || !Named(setback.ActionId) || !Optional(setback.TargetId) || !Optional(setback.Partner) || !Enum.IsDefined(setback.Cause) ||
                setback.Shown is < 0 or >= MaxShown || saved.Version == WithRefusals && (setback.Cause == StrategyCause.Refused) != separate ||
                memory._setbacks.Exists(s => s with { Cause = setback.Cause, Shown = setback.Shown } == setback))
                throw new InvalidDataException("Invalid strategy setback.");
            var key = (setback.GoalId, setback.ActionId, setback.TargetId, setback.Partner);
            if (memory._refusals.ContainsKey(key)) throw new InvalidDataException("Duplicate refusal.");
            if (setback.Cause == StrategyCause.Refused) memory._refusals.Add(key, setback);
            else memory._setbacks.Add(setback);
        }
        foreach (var setback in setbacks) ReadSetback(setback, false);
        if (saved.Refusals != null)
            foreach (var refusal in saved.Refusals) ReadSetback(refusal, true);
        if (memory.Count > capacity) memory._known.RemoveRange(0, memory.Count - capacity);
        return memory;
    }

    private static bool Fits(string? id) => id == null || id.Length <= StrategyProblem.MaxIdLength;

    /// <summary>장면을 복사하기 전에 보는 값싼 조건. 이 목표에 지금 꺼낼 수 있는 순서가 있는지만 본다.</summary>
    internal bool IsAwake(string goalId)
    {
        long now = Clock.ElapsedMilliseconds;
        foreach (var (known, until) in _known)
            if (known.GoalId == goalId && until <= now) return true;
        return false;
    }

    /// <summary>
    /// 같은 장면에서 확인했고 지금 사실에서도 목표에 이르는 순서를 최근 것부터 찾는다. 단계는 저장한 값이 아니라 지금 내놓은 행동에서 고른다.
    /// 꺼낸 순서는 다시 확인되기 전까지 rest만큼 쉰다. resting이면 맞는 순서가 쉬는 중이므로 모델에도 묻지 않는다.
    /// 상대를 아는 단계는 상대도 같아야 한다. 모르는 단계의 상대는 Follow가 확인한다.
    /// </summary>
    internal (LearnedStrategy Strategy, StrategyPrimitive[] Steps)? Recall(StrategyProblem problem, string character,
        Func<StrategyPrimitive, StepPartner> partnerOf, int rest, out bool resting)
    {
        resting = false;
        long now = Clock.ElapsedMilliseconds;
        for (int i = _known.Count - 1; i >= 0; i--)
        {
            var (known, until) = _known[i];
            if (known.GoalId != problem.GoalId) continue;
            var steps = known.Steps.Select(s => problem.Primitives.FirstOrDefault(p => p.Id == s.Id && p.TargetId == s.TargetId &&
                (partnerOf(p) is not { Known: true } partner || partner.Id == s.Partner) &&
                !Blocks(problem.GoalId, p, s.Partner))).OfType<StrategyPrimitive>().ToArray();
            if (steps.Length != known.Steps.Count || Seal(problem, character, steps, known.Steps.Select(s => s.Partner), problem.Facts) != known.Seal ||
                new StrategyPath(problem.Aim, steps).Judge(0, problem.Facts) != PathFlaw.None) continue;
            if (until > now)
            {
                resting = true;
                continue;
            }
            _known[i] = (known, now + rest);
            return (known, steps);
        }
        return null;
    }

    /// <summary>StrategyRun이 Confirmed로 끝났을 때만 부른다.</summary>
    internal void Learn(string goalId, string seal, IReadOnlyList<StrategyPrimitive> steps, IReadOnlyList<string?> partners)
    {
        Drop(seal);
        _setbacks.RemoveAll(s => steps.Where((p, i) => s.IsAbout(goalId, p, partners[i])).Any());
        if (!partners.All(Fits)) return; // 다시 읽지 못할 기록은 만들지 않는다.
        if (Count == Capacity) _known.RemoveAt(0);
        _known.Add((new(goalId, seal, Array.AsReadOnly(steps.Select((p, i) => new LearnedStep(p.Id, p.TargetId, partners[i])).ToArray())), 0));
    }

    internal void Drop(string seal) => _known.RemoveAll(k => k.Strategy.Seal == seal);

    /// <summary>순서를 잊고 까닭을 남긴다. 누구와 하던 일인지 모르면 다른 사람의 일로 전해질 수 있으므로 까닭은 남기지 않는다.</summary>
    internal void Fail(string goalId, string? seal, StrategyPrimitive step, StepPartner partner, StrategyCause cause)
    {
        if (seal != null) Drop(seal);
        if (!partner.Known || !Fits(partner.Id)) return;
        var key = (goalId, step.Id, step.TargetId, partner.Id);
        if (_refusals.ContainsKey(key)) return;
        _setbacks.RemoveAll(s => s.IsAbout(goalId, step, partner.Id));
        var failure = new StrategySetback(goalId, step.Id, step.TargetId, cause, Partner: partner.Id);
        if (cause == StrategyCause.Refused)
        {
            _refusals.Add(key, failure);
            return;
        }
        if (_setbacks.Count == MaxSetbacks) _setbacks.RemoveAt(0);
        _setbacks.Add(failure);
    }

    /// <summary>이 요청에 실은 까닭의 횟수를 센다. 다 쓴 것은 지운다.</summary>
    internal void CountShown(StrategyProblem problem)
    {
        for (int i = _setbacks.Count - 1; i >= 0; i--)
        {
            var setback = _setbacks[i];
            if (!problem.Shown.Contains(setback)) continue;
            if (setback.Shown + 1 == MaxShown) _setbacks.RemoveAt(i);
            else _setbacks[i] = setback with { Shown = setback.Shown + 1 };
        }
    }

    // 고르는 기준이 되는 성향. 내용으로 견주므로 불러온 뒤 같은 성격을 다시 넣으면 같다.
    internal static string Character(NpcAgent agent)
    {
        var text = new SceneText();
        void Points(IReadOnlyDictionary<string, int> values)
        {
            text.Number(values.Count);
            foreach (var pair in values.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                text.Add(pair.Key);
                text.Number(pair.Value);
            }
        }
        Points(agent.Preferences);
        if (agent.Persona is { } persona)
            foreach (var trait in persona.Traits)
            {
                text.Add(trait.Description);
                Points(trait.Work);
                Points(trait.Feelings);
                Points(trait.Memories);
            }
        return text.ToString();
    }

    // 목표, 막힌 까닭, 성향, 단계의 신원과 내용과 상대, 그리고 목표와 단계의 조건이 저마다 맞는지, 안 맞는지, 모르는지가 같아야 같은 장면이다.
    // 값 자체는 넣지 않는다. 한 번 해내면 재료의 수부터 달라지기 때문이다. 수가 모자라지 않는지는 StrategyPath가 지금 사실로 따진다.
    internal string Seal(StrategyProblem problem, string character, IReadOnlyList<StrategyPrimitive> steps, IEnumerable<string?> partners,
        IReadOnlyDictionary<string, int> facts)
    {
        var text = new SceneText();
        void States(IReadOnlyList<FactRange> ranges)
        {
            foreach (var r in ranges) text.Number(!facts.TryGetValue(r.Fact, out int value) ? -1 : value >= r.Min && value <= r.Max ? 1 : 0);
        }
        text.Add(GameId);
        text.Add(NpcId);
        text.Add(character);
        text.Add(problem.GoalId);
        text.Number((int)problem.Impasse);
        text.Add(problem.Aim.Need);
        text.Ranges(problem.Aim.Done);
        States(problem.Aim.Done);
        foreach (var partner in partners) text.Add(partner);
        foreach (var p in steps)
        {
            text.Add(p.Id);
            text.Add(p.TargetId);
            text.Add(p.Verb);
            text.Number(p.Objects.Count);
            foreach (var id in p.Objects) text.Add(id);
            text.Number(p.Step.Cost);
            text.Step(p.Step);
            States(p.Step.Requires);
            foreach (var e in p.Step.Effects) text.Number(facts.ContainsKey(e.Fact) ? 1 : 0);
        }
        using var hash = SHA256.Create();
        return Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(text.ToString())));
    }
}
