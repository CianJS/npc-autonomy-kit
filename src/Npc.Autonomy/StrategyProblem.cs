using System.Collections.ObjectModel;

namespace Npc.Autonomy;

/// <summary>
/// 순서를 정할 재료가 되는 기본 행동 하나. Id와 TargetId를 합친 것이 신원이고, Label은 모델에 보여 줄 짧은 이름이다.
/// 조건과 결과는 경로를 찾을 때와 같은 PlanStep으로 적는다.
/// </summary>
public sealed record StrategyPrimitive(string Id, string? TargetId, string Label, PlanStep Step)
{
    /// <summary>Affordances가 만든 행동이면 그 행동 틀의 ID. 게임이 직접 적은 행동이면 null이다.</summary>
    public string? Verb { get; init; }

    /// <summary>Affordances가 묶은 물건의 ID. 틀에 적은 자리 순서와 같다. 게임이 직접 적은 행동이면 비어 있다.</summary>
    public IReadOnlyList<string> Objects { get; init; } = Array.Empty<string>();

    /// <summary>
    /// 선택 사항. 이 행동을 함께하거나 허락할 상대의 ID. Action이나 Options가 주는 Opportunity.Partner와 같아야 하며 Follow가 확인한다.
    /// 적어 두면 StrategyMemory가 지난번의 까닭과 해낸 순서를 그 상대에게만 쓴다. 모델에는 보내지 않는다.
    /// </summary>
    public string? Partner { get; init; }

    private const string ActionPrefix = "npc.strategy:";

    /// <summary>제안을 따를 때만 쓰는 행동 ID. Allows와 Apply가 이 이름을 받으므로 ID가 같은 평소 행동과 섞이지 않는다.</summary>
    public string ActionId => ActionPrefix + Id;

    internal static bool IsAction(string actionId) => actionId.StartsWith(ActionPrefix, StringComparison.Ordinal);

    internal static string Sign(string reason) => ActionPrefix + reason;

    /// <summary>제안에서만 나온 행동이거나, 평소 행동이지만 제안만 믿고 시작한 일. IStrategyWorld에서만 뜻이 있다.</summary>
    internal static bool Started(Npc.Execution.Activity job) => IsAction(job.ActionId) || IsAction(job.Reason);
}

/// <summary>물을 때 게임의 평소 후보였던 기본 행동의 계약. Step이 null이면 계획과 무관한 일이었다.</summary>
internal sealed record OrdinaryStep(string? TargetId, string GoalId, PlanStep? Step, string? Partner);

/// <summary>기본 행동의 순서를 제안하는 모델. 게임 스레드가 아닌 곳에서 한 번에 하나만 불린다.</summary>
public interface IStrategyModel
{
    /// <summary>
    /// problem.Candidates에 있는 Primitives 번호를 할 순서대로 돌려준다. 방법이 없으면 빈 목록, 답을 믿을 수 없으면 null이다.
    /// 취소된 뒤에도 실제 추론이 멈춘 다음에 끝나야 한다. 그때까지 다음 요청을 보내지 않는다.
    /// </summary>
    Task<IReadOnlyList<int>?> ProposeAsync(StrategyProblem problem, CancellationToken cancellationToken);
}

/// <summary>
/// 막힌 목표 하나를 게임 스레드에서 복사한 것. 만든 뒤에는 바뀌지 않고 게임의 함수나 NPC 객체를 담지 않는다.
/// ID는 나중에 다시 확인할 때 쓰며 모델에는 Label만 보낸다.
/// </summary>
public sealed class StrategyProblem
{
    public const int MaxPrimitives = 16;
    /// <summary>제안 하나의 최대 길이. Aim.MaxSteps는 경로를 찾는 비용의 한도이므로 제안 길이를 줄이지 않는다.</summary>
    public const int MaxSteps = 12;
    public const int MaxFacts = 24;
    /// <summary>한 행동의 조건 수, 결과 수와 목표의 조건 수에 각각 적용한다.</summary>
    public const int MaxTerms = 6;
    public const int MaxLabelLength = 32;
    public const int MaxIdLength = 128;

    public string NpcId { get; }
    public string GoalId { get; }
    public PlanImpasse Impasse { get; }
    public long Tick { get; }
    public Aim Aim { get; }
    /// <summary>목표나 행동에 나오는 사실 가운데 NPC가 아는 값. 모르는 사실은 FactLabels에만 있다.</summary>
    public IReadOnlyDictionary<string, int> Facts { get; }
    public IReadOnlyDictionary<string, string> FactLabels { get; }
    /// <summary>게임이 넘긴 순서가 아니라 Id, TargetId의 Ordinal 순이다. 순서에는 뜻이 없다.</summary>
    public IReadOnlyList<StrategyPrimitive> Primitives { get; }

    /// <summary>제안에 쓸 수 있는 Primitives 번호. 거절·금지를 빼고 NPC와 목표마다 일정한 순서로 제시한다.</summary>
    public IReadOnlyList<int> Candidates { get; }

    /// <summary>NpcAgent.Persona의 Description을 이은 80자 이내의 글. 성격을 넣지 않은 NPC면 null이다.</summary>
    public string? Personality { get; }

    /// <summary>이 목표에서 지난번에 통하지 않은 행동의 Primitives 번호와 까닭. 거절·금지된 번호는 Candidates에 없다.</summary>
    public IReadOnlyDictionary<int, StrategyCause> Setbacks { get; }

    /// <summary>Setbacks에 실은 기록. 실은 횟수를 셀 때만 쓴다.</summary>
    internal IReadOnlyCollection<StrategySetback> Shown { get; }

    /// <summary>같은 장면을 되풀이해 묻지 않도록 견주는 값. 시각은 넣지 않는다.</summary>
    internal string Scene { get; }

    internal StrategyProblem(string npcId, string goalId, PlanImpasse impasse, long tick, Aim aim,
        IReadOnlyDictionary<string, int> known, IReadOnlyList<StrategyPrimitive> offered, Func<string, string> factLabel,
        Func<StrategyPrimitive, StepPartner> partnerOf, string? personality = null, IReadOnlyList<StrategySetback>? setbacks = null)
    {
        Personality = personality;
        (NpcId, GoalId, Impasse, Tick) = (npcId, goalId, impasse, tick);
        Aim = aim with { Done = Copy(aim.Done, MaxTerms) };
        var primitives = Copy(offered, MaxPrimitives).Select(p => Freeze(p))
            .OrderBy(p => p.Id, StringComparer.Ordinal).ThenBy(p => p.TargetId, StringComparer.Ordinal).ToArray();
        for (int i = 1; i < primitives.Length; i++)
            if (primitives[i].Id == primitives[i - 1].Id && primitives[i].TargetId == primitives[i - 1].TargetId)
                throw new ArgumentException($"Primitive '{primitives[i].Id}' is offered twice for the same target.");
        // 묶은 행동의 이름은 게임이 직접 적은 행동과도 달라야 한다. 직접 적은 행동끼리는 예전처럼 막지 않는다.
        foreach (var same in primitives.GroupBy(p => p.Label, StringComparer.Ordinal))
            if (same.Any(p => p.Verb != null) && same.Skip(1).Any()) throw new ArgumentException($"Two actions share the label '{same.Key}'.");
        Primitives = Array.AsReadOnly(primitives);
        // 상대를 모르는 행동에는 특정한 상대에게서 생긴 까닭을 싣지 않는다.
        var causes = new SortedDictionary<int, StrategyCause>();
        var shown = new List<StrategySetback>();
        for (int i = 0; setbacks != null && i < primitives.Length; i++)
            if (setbacks.FirstOrDefault(s => s.IsAbout(goalId, primitives[i], partnerOf(primitives[i]).Id)) is { } setback)
            {
                causes.Add(i, setback.Cause);
                shown.Add(setback);
            }
        Shown = shown;
        Setbacks = new ReadOnlyDictionary<int, StrategyCause>(causes);
        var seed = Mix(Mix(2166136261, npcId), goalId);
        Candidates = Array.AsReadOnly(Enumerable.Range(0, primitives.Length)
            .Where(i => !causes.TryGetValue(i, out var reason) || reason is not (StrategyCause.Refused or StrategyCause.Forbidden))
            .OrderBy(i => Rank(seed, primitives[i].Label)).ThenBy(i => primitives[i].Label, StringComparer.Ordinal).ToArray());

        var facts = new Dictionary<string, int>(StringComparer.Ordinal);
        var labels = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var fact in Aim.Done.Select(r => r.Fact).Concat(primitives.SelectMany(p =>
            p.Step.Requires.Select(r => r.Fact).Concat(p.Step.Effects.Select(e => e.Fact)))))
        {
            if (labels.ContainsKey(fact)) continue;
            if (labels.Count == MaxFacts) throw new ArgumentException($"Expected at most {MaxFacts} facts.");
            CheckId(fact);
            var label = factLabel(fact);
            CheckLabel(label);
            if (labels.ContainsValue(label)) throw new ArgumentException($"Two facts share the label '{label}'.");
            labels.Add(fact, label);
            if (known.TryGetValue(fact, out int value)) facts.Add(fact, value);
        }
        Facts = new ReadOnlyDictionary<string, int>(facts);
        FactLabels = new ReadOnlyDictionary<string, string>(labels);
        Scene = Describe();
    }

    internal bool IsMet => NpcAgent.Holds(Aim.Done, Facts);

    // 같은 NPC의 재생은 일정하게, 다른 NPC의 첫 보기는 다르게 한다. 행동 ID와 등록 순서는 쓰지 않는다.
    private static uint Mix(uint value, string text)
    {
        foreach (var c in text) value = unchecked((value ^ c) * 16777619);
        return unchecked(value * 16777619);
    }

    private static uint Rank(uint seed, string name)
    {
        var value = Mix(seed, name);
        value = unchecked((value ^ (value >> 16)) * 0x85ebca6bu);
        return value ^ (value >> 13);
    }

    private static ReadOnlyCollection<T> Copy<T>(IReadOnlyList<T> items, int limit) => items.Count <= limit
        ? Array.AsReadOnly(items.ToArray()) : throw new ArgumentException($"Expected at most {limit} items of {typeof(T).Name}.");

    // Affordances도 만든 행동을 같은 기준으로 확인한다.
    internal static StrategyPrimitive Freeze(StrategyPrimitive primitive)
    {
        ArgumentNullException.ThrowIfNull(primitive);
        var objects = Array.AsReadOnly(Affordances.CheckObjects(primitive));
        CheckId(primitive.Id);
        if (primitive.TargetId != null) CheckId(primitive.TargetId);
        if (primitive.Partner != null) CheckId(primitive.Partner);
        CheckLabel(primitive.Label);
        // 개수를 먼저 보고 복사한 것을 검사한다.
        if (primitive.Step is not { Requires: not null, Effects: not null } step) throw new ArgumentException($"Invalid step: '{primitive.Id}'.");
        step = step with { Requires = Copy(step.Requires, MaxTerms), Effects = Copy(step.Effects, MaxTerms) };
        if (NpcAgent.Bad(step)) throw new ArgumentException($"Invalid step: '{primitive.Id}'.");
        return primitive with { Objects = objects, Step = step };
    }

    internal static void CheckId(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        if (id.Length > MaxIdLength) throw new ArgumentException($"Expected an identifier of at most {MaxIdLength} characters.");
    }

    // 이름은 따옴표로 묶어 자료로만 보낸다. 줄, 채팅 토큰, 따옴표로 그 자리를 벗어나지 못하게 한다.
    private static void CheckLabel(string label)
    {
        DialoguePrompt.Validate(label, MaxLabelLength);
        if (label.IndexOfAny(new[] { '"', '<', '>' }) >= 0) throw new ArgumentException("Expected a plain label.");
    }

    private string Describe()
    {
        var text = new SceneText();
        text.Add(NpcId);
        text.Add(GoalId);
        text.Number((int)Impasse);
        text.Ranges(Aim.Done);
        foreach (var p in Primitives)
        {
            text.Add(p.Id);
            text.Add(p.TargetId);
            text.Add(p.Partner);
            text.Add(p.Label);
            text.Step(p.Step);
        }
        foreach (var pair in FactLabels)
        {
            text.Add(pair.Key);
            text.Add(pair.Value);
            text.Add(Facts.TryGetValue(pair.Key, out int value) ? value.ToString(System.Globalization.CultureInfo.InvariantCulture) : null);
        }
        // 성격이나 지난번의 까닭이 달라지면 모델의 답도 달라질 수 있으므로 다른 장면이다.
        text.Add(Personality);
        foreach (var pair in Setbacks)
        {
            text.Number(pair.Key);
            text.Number((int)pair.Value);
        }
        return text.ToString();
    }
}

/// <summary>장면을 견줄 글. 글자 수를 앞에 적어 이웃한 값이 섞이지 않게 한다.</summary>
internal sealed class SceneText
{
    private readonly System.Text.StringBuilder _text = new();

    public void Add(string? part) => _text.Append(part?.Length ?? -1).Append(':').Append(part);
    public void Number(long value) => _text.Append(value).Append(';');

    public void Ranges(IReadOnlyList<FactRange> ranges)
    {
        Number(ranges.Count);
        foreach (var r in ranges)
        {
            Add(r.Fact);
            Number(r.Min);
            Number(r.Max);
        }
    }

    public void Step(PlanStep step)
    {
        Ranges(step.Requires);
        Number(step.Effects.Count);
        foreach (var e in step.Effects)
        {
            Add(e.Fact);
            Number(e.Value);
            Number(e.Set ? 1 : 0);
        }
    }

    public override string ToString() => _text.ToString();
}
