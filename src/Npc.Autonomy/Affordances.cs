using System.Text;

namespace Npc.Autonomy;

/// <summary>
/// NPC가 알고 있는 물건 하나. Can은 "cuts"처럼 바뀌지 않는 쓰임새, Properties는 길이나 젖음처럼 수로 적는 성질이다.
/// 이름은 게임이 정한다. 모르는 성질은 추측해 채우지 말고 뺀다.
/// </summary>
public sealed record WorldObject(string Id, string Label, IReadOnlyCollection<string> Can, IReadOnlyDictionary<string, int>? Properties = null)
{
    /// <summary>주인이 있으면 그 NPC만 쓴다. 함께 쓰거나 이 NPC에게 허락된 물건은 비워 둔다.</summary>
    public string? Owner { get; init; }

    /// <summary>숨겨졌거나 부서졌거나 지금 쓸 수 없으면 false. 행동에도 사실에도 들어가지 않는다.</summary>
    public bool Available { get; init; } = true;

    /// <summary>이 물건만의 성질을 가리키는 사실 ID. 목표나 게임이 직접 적는 PlanStep에서 쓴다.</summary>
    public static string Fact(string objectId, string property)
    {
        Affordances.CheckName(objectId);
        Affordances.CheckName(property);
        return objectId + Affordances.Mark + property;
    }
}

/// <summary>행동에 필요한 물건의 자리. 조건과 결과에는 이 자리에 온 물건의 성질 이름을 적는다.</summary>
public sealed record ObjectSlot(string Role, params string[] Can)
{
    /// <summary>묶을 때 이미 맞아야 하는 성질. 길이처럼 다른 행동으로 채울 수 없는 것을 적는다. 실행 조건에도 남는다.</summary>
    public IReadOnlyList<FactRange> Fits { get; init; } = Array.Empty<FactRange>();

    /// <summary>할 때 맞아야 하는 성질. 지금 맞지 않아도 앞선 행동이 채울 수 있다.</summary>
    public IReadOnlyList<FactRange> Requires { get; init; } = Array.Empty<FactRange>();

    public IReadOnlyList<FactChange> Effects { get; init; } = Array.Empty<FactChange>();
}

/// <summary>
/// 물건을 지정하지 않은 행동 틀. Label의 {자리}에는 묶인 물건의 이름이 들어간다. 첫 자리의 물건이 행동의 대상이 된다.
/// </summary>
public sealed record Affordance(string Id, string Label, params ObjectSlot[] Slots)
{
    /// <summary>물건과 관계없는 세계의 사실.</summary>
    public IReadOnlyList<FactRange> Requires { get; init; } = Array.Empty<FactRange>();
    public IReadOnlyList<FactChange> Effects { get; init; } = Array.Empty<FactChange>();
    public int Cost { get; init; } = 1;
}

/// <summary>한 번 묶은 결과. 실행 허가가 아니다.</summary>
public sealed class AffordanceBinding
{
    private readonly IReadOnlyDictionary<string, string> _labels;

    internal AffordanceBinding(IReadOnlyList<StrategyPrimitive>? primitives, IReadOnlyDictionary<string, string> labels) =>
        (Primitives, Overflow, _labels) = (primitives ?? Array.Empty<StrategyPrimitive>(), primitives == null, labels);

    /// <summary>Id의 Ordinal 순. Overflow이면 비어 있다.</summary>
    public IReadOnlyList<StrategyPrimitive> Primitives { get; }

    /// <summary>한도를 넘었다. 일부만 고르면 답이 될 물건을 말없이 뺄 수 있어 전부 버린다. 가까운 물건만 넘겨 다시 묶는다.</summary>
    public bool Overflow { get; }

    /// <summary>물건의 사실이면 "물건 이름 + 성질 이름"을, 아니면 게임이 준 이름을 돌려준다. name은 성질이나 세계 사실의 이름을 준다.</summary>
    public string LabelOf(string fact, Func<string, string> name)
    {
        ArgumentNullException.ThrowIfNull(fact);
        ArgumentNullException.ThrowIfNull(name);
        int at = fact.LastIndexOf(Affordances.Mark);
        return at > 0 && _labels.TryGetValue(fact.Substring(0, at), out var label) ? label + " " + name(fact.Substring(at + 1)) : name(fact);
    }
}

/// <summary>
/// 선택 사항. 행동 틀에 지금 있는 물건을 묶어 기본 행동을 만든다. 틀은 물건을 이름이 아니라 쓰임새와 성질로 고른다.
/// 세계를 바꾸거나 행동을 시작하지 않는다. 한 번 만들어 여러 NPC가 함께 쓴다.
/// </summary>
public sealed class Affordances
{
    public const int MaxTemplates = 32;
    public const int MaxSlots = 3;
    public const int MaxObjects = 256;
    /// <summary>한 번 묶을 때 살펴보는 물건 조합의 수.</summary>
    public const int MaxCombinations = 1024;
    /// <summary>물건 하나의 쓰임새 수와 성질 수에 각각 적용한다. 행동에 쓰지 않는 자료는 넘기지 않는다.</summary>
    public const int MaxTraits = 16;

    internal const char Mark = '#';
    private static readonly char[] Reserved = { Mark, '(', ')', ',', '{', '}' };

    private readonly Affordance[] _templates;

    public Affordances(IReadOnlyList<Affordance> templates)
    {
        ArgumentNullException.ThrowIfNull(templates);
        if (templates.Count > MaxTemplates) throw new ArgumentException($"Expected at most {MaxTemplates} affordances.");
        _templates = templates.Select(Freeze).OrderBy(t => t.Id, StringComparer.Ordinal).ToArray();
        for (int i = 1; i < _templates.Length; i++)
            if (_templates[i].Id == _templates[i - 1].Id) throw new ArgumentException($"Affordance '{_templates[i].Id}' is defined twice.");
    }

    /// <summary>
    /// 쓸 수 있는 물건의 성질을 사실로 옮긴다. Pursue나 Decide에 넘길 facts에 먼저 담는다. 물건이 MaxObjects를 넘으면 false,
    /// 이미 있는 사실이거나 물건이 잘못됐으면 예외다. 어느 쪽이든 facts는 그대로다.
    /// </summary>
    public static bool AddFacts(IDictionary<string, int> facts, IReadOnlyList<WorldObject> objects)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(objects);
        if (objects.Count > MaxObjects) return false;
        var added = new List<(string Fact, int Value)>();
        foreach (var thing in Known(objects))
            foreach (var pair in Values(thing))
            {
                var fact = WorldObject.Fact(thing.Id, pair.Key);
                if (facts.ContainsKey(fact)) throw new ArgumentException($"Fact '{fact}' is already set.");
                added.Add((fact, pair.Value));
            }
        foreach (var (fact, value) in added) facts.Add(fact, value);
        return true;
    }

    /// <summary>자리마다 맞는 물건을 찾아 가능한 조합을 모두 만든다. 넘긴 순서는 결과에 영향을 주지 않는다.</summary>
    /// <param name="objects">이 NPC가 아는 물건만 넘긴다.</param>
    /// <param name="allows">
    /// 거리, 권한, 열쇠와 자물쇠의 짝처럼 게임이 이미 가진 검사. 행동 틀의 ID와 자리 순서의 물건을 받는다.
    /// 물건은 묶기 시작할 때 복사한 읽기 전용이다. 세계를 바꾸지 않는다.
    /// </param>
    public AffordanceBinding Bind(string npcId, IReadOnlyList<WorldObject> objects,
        Func<string, IReadOnlyList<WorldObject>, bool>? allows = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(npcId);
        ArgumentNullException.ThrowIfNull(objects);
        if (objects.Count > MaxObjects) return new(null, new Dictionary<string, string>());
        var known = Known(objects);
        var labels = known.ToDictionary(o => o.Id, o => o.Label, StringComparer.Ordinal);
        var usable = known.Where(o => o.Owner == null || o.Owner == npcId).Select(Snapshot).ToArray();
        var made = new List<StrategyPrimitive>();
        var facts = new HashSet<string>(StringComparer.Ordinal);
        int examined = 0;
        foreach (var template in _templates)
        {
            var fitting = template.Slots.Select(s => usable.Where(o => Fits(s, o)).ToArray()).ToArray();
            if (fitting.Any(f => f.Length == 0)) continue;
            var chosen = new WorldObject[fitting.Length];
            // 한도를 넘으면 false.
            bool Fill(int at)
            {
                if (at == chosen.Length)
                {
                    var bound = Array.AsReadOnly(chosen.ToArray());
                    if (allows != null && !allows(template.Id, bound)) return true;
                    if (made.Count == StrategyProblem.MaxPrimitives) return false;
                    var primitive = Ground(template, bound);
                    made.Add(primitive);
                    facts.UnionWith(primitive.Step.Requires.Select(r => r.Fact).Concat(primitive.Step.Effects.Select(e => e.Fact)));
                    return facts.Count <= StrategyProblem.MaxFacts;
                }
                foreach (var thing in fitting[at])
                {
                    if (++examined > MaxCombinations) return false;
                    // 한 물건이 한 행동의 두 자리를 채우지 않는다. 다른 행동에는 다시 쓸 수 있다.
                    if (chosen.Take(at).Any(o => ReferenceEquals(o, thing))) continue;
                    chosen[at] = thing;
                    if (!Fill(at + 1)) return false;
                }
                return true;
            }
            if (!Fill(0)) return new(null, labels);
        }
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var primitive in made)
            if (!names.Add(primitive.Label)) throw new ArgumentException($"Two bound actions share the label '{primitive.Label}'. Give the objects different labels.");
        return new(Array.AsReadOnly(made.OrderBy(p => p.Id, StringComparer.Ordinal).ToArray()), labels);
    }

    // 쓰임새를 모두 갖추고, 조건과 더하기에 나오는 성질의 값을 모두 알아야 한다. 정해진 값으로 바꾸는 결과는 지금 몰라도 된다.
    private static bool Fits(ObjectSlot slot, WorldObject thing)
    {
        var values = Values(thing);
        return slot.Can.All(c => thing.Can.Contains(c)) && NpcAgent.Holds(slot.Fits, values) &&
            slot.Requires.All(r => values.ContainsKey(r.Fact)) && slot.Effects.All(e => e.Set || values.ContainsKey(e.Fact));
    }

    private static StrategyPrimitive Ground(Affordance template, IReadOnlyList<WorldObject> bound)
    {
        var requires = template.Requires.ToList();
        var effects = template.Effects.ToList();
        for (int i = 0; i < bound.Count; i++)
        {
            var (slot, id) = (template.Slots[i], bound[i].Id);
            requires.AddRange(slot.Fits.Concat(slot.Requires).Select(r => r with { Fact = WorldObject.Fact(id, r.Fact) }));
            effects.AddRange(slot.Effects.Select(e => e with { Fact = WorldObject.Fact(id, e.Fact) }));
        }
        var ids = bound.Select(o => o.Id).ToArray();
        return StrategyProblem.Freeze(new(IdOf(template.Id, ids), ids[0],
            Render(template.Label, role => bound[Array.FindIndex(template.Slots, s => s.Role == role)].Label),
            new(requires, effects, template.Cost)) { Verb = template.Id, Objects = ids });
    }

    private static string IdOf(string verb, string[] objects) => $"{verb}({string.Join(",", objects)})";

    // 공개 record라 with로 고칠 수 있다. 묶은 행동은 ID, 대상, 물건이 서로 맞아야 하고 직접 적은 행동에는 물건이 없어야 한다.
    internal static string[] CheckObjects(StrategyPrimitive primitive)
    {
        var objects = primitive.Objects;
        ArgumentNullException.ThrowIfNull(objects);
        int count = objects.Count;
        if (primitive.Verb == null ? count != 0 : count is < 1 or > MaxSlots)
            throw new ArgumentException($"Expected 1 to {MaxSlots} objects with a verb, or neither.");
        if (primitive.Verb == null) return Array.Empty<string>();
        CheckName(primitive.Verb);
        var ids = new string[count];
        for (int i = 0; i < count; i++)
        {
            CheckName(ids[i] = objects[i]);
            if (Array.IndexOf(ids, ids[i], 0, i) >= 0) throw new ArgumentException($"Object '{ids[i]}' fills two slots.");
        }
        if (primitive.TargetId != ids[0] || primitive.Id != IdOf(primitive.Verb, ids))
            throw new ArgumentException("A bound action must keep the identity given by its verb and objects.");
        return ids;
    }

    // 게임이 가진 사전과 배열을 그대로 내주지 않는다. 검사하는 동안 원본이 바뀌어도 결과는 같다.
    private static WorldObject Snapshot(WorldObject thing) => thing with
    {
        Can = Array.AsReadOnly(thing.Can.ToArray()),
        Properties = new System.Collections.ObjectModel.ReadOnlyDictionary<string, int>(
            Values(thing).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal))
    };

    private static readonly IReadOnlyDictionary<string, int> Nothing = new Dictionary<string, int>();
    private static IReadOnlyDictionary<string, int> Values(WorldObject thing) => thing.Properties ?? Nothing;

    // 쓸 수 없는 물건도 ID가 겹치면 어느 쪽 상태인지 알 수 없으므로 함께 확인한다.
    private static WorldObject[] Known(IReadOnlyList<WorldObject> objects)
    {
        ArgumentNullException.ThrowIfNull(objects);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var thing in objects)
        {
            ArgumentNullException.ThrowIfNull(thing);
            CheckName(thing.Id);
            ArgumentException.ThrowIfNullOrWhiteSpace(thing.Label);
            ArgumentNullException.ThrowIfNull(thing.Can);
            if (thing.Can.Count > MaxTraits || Values(thing).Count > MaxTraits)
                throw new ArgumentException($"Object '{thing.Id}' has more than {MaxTraits} capabilities or properties.");
            if (!ids.Add(thing.Id)) throw new ArgumentException($"Object '{thing.Id}' is listed twice.");
        }
        return objects.Where(o => o.Available).OrderBy(o => o.Id, StringComparer.Ordinal).ToArray();
    }

    // 물건 ID와 성질을 이어 만든 이름이 다른 조합과 같아지지 않게 한다.
    internal static void CheckName(string name)
    {
        StrategyProblem.CheckId(name);
        if (name.IndexOfAny(Reserved) >= 0) throw new ArgumentException($"'{name}' must not contain any of # ( ) , {{ }}.");
    }

    private static Affordance Freeze(Affordance template)
    {
        ArgumentNullException.ThrowIfNull(template);
        CheckName(template.Id);
        ArgumentException.ThrowIfNullOrWhiteSpace(template.Label);
        ArgumentNullException.ThrowIfNull(template.Slots);
        ArgumentException Wrong(string why) => new($"Affordance '{template.Id}' {why}.");
        if (template.Slots.Length is 0 or > MaxSlots) throw Wrong($"needs 1 to {MaxSlots} slots");

        void Check(IReadOnlyList<FactRange> requires, IReadOnlyList<FactChange> effects)
        {
            if (requires == null || effects == null || NpcAgent.Bad(new PlanStep(requires, effects, template.Cost)))
                throw Wrong("has an invalid condition, effect or cost");
            foreach (var fact in requires.Select(r => r.Fact).Concat(effects.Select(e => e.Fact))) CheckName(fact);
            if (effects.Select(e => e.Fact).Distinct(StringComparer.Ordinal).Count() != effects.Count) throw Wrong("changes the same fact twice");
        }

        Check(template.Requires, template.Effects);
        var roles = new HashSet<string>(StringComparer.Ordinal);
        int terms = template.Requires.Count, changes = template.Effects.Count;
        foreach (var slot in template.Slots)
        {
            ArgumentNullException.ThrowIfNull(slot);
            CheckName(slot.Role);
            if (!roles.Add(slot.Role)) throw Wrong($"has two slots named '{slot.Role}'");
            if (slot.Can == null || slot.Can.Any(string.IsNullOrWhiteSpace) || slot.Fits == null || slot.Requires == null)
                throw Wrong($"has an invalid slot '{slot.Role}'");
            if (slot.Can.Length + slot.Fits.Count == 0) throw Wrong($"would take any object as '{slot.Role}'");
            Check(slot.Fits.Concat(slot.Requires).ToArray(), slot.Effects);
            terms += slot.Fits.Count + slot.Requires.Count;
            changes += slot.Effects.Count;
        }
        if (changes == 0 || changes > StrategyProblem.MaxTerms || terms > StrategyProblem.MaxTerms)
            throw Wrong($"needs 1 to {StrategyProblem.MaxTerms} effects and at most {StrategyProblem.MaxTerms} conditions in total");
        // 이름에 빠진 자리가 있으면 다른 물건을 쓰는 행동이 모델에는 같은 이름으로 보인다.
        var named = new HashSet<string>(StringComparer.Ordinal);
        Render(template.Label, role => named.Add(role) ? role : role);
        if (!named.SetEquals(roles)) throw Wrong("must name every slot, and nothing else, in its label");

        return template with
        {
            Requires = template.Requires.ToArray(),
            Effects = template.Effects.ToArray(),
            Slots = template.Slots.Select(s => s with
            {
                Can = s.Can.ToArray(), Fits = s.Fits.ToArray(), Requires = s.Requires.ToArray(), Effects = s.Effects.ToArray()
            }).ToArray()
        };
    }

    // 한 번만 훑는다. 물건 이름에 중괄호가 있어도 다시 바꾸지 않는다.
    private static string Render(string label, Func<string, string> name)
    {
        var text = new StringBuilder();
        int at = 0;
        for (int open; (open = label.IndexOf('{', at)) >= 0;)
        {
            int close = label.IndexOf('}', open);
            if (close < 0) throw new ArgumentException($"Unclosed slot in label '{label}'.");
            text.Append(label, at, open - at).Append(name(label.Substring(open + 1, close - open - 1)));
            at = close + 1;
        }
        return text.Append(label, at, label.Length - at).ToString();
    }
}
