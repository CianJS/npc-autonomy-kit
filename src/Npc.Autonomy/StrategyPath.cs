namespace Npc.Autonomy;

/// <summary>Unreachable: 그 순서대로 할 수 없거나 목표에 이르지 않는다. Dispensable: 없어도 목표에 이르는 단계가 섞여 있다.</summary>
internal enum PathFlaw { None, Unreachable, Dispensable }

/// <summary>
/// 순서를 사실에 그대로 대 보는 계산. 세계를 읽거나 바꾸지 않는다. 제안을 확인할 때, 따르는 동안, 기억에서 꺼낼 때 모두 이 기준을 쓴다.
/// </summary>
internal sealed class StrategyPath
{
    // 순서에 나오는 사실의 자리와, 이름 대신 자리로 적은 목표와 단계. 따져 볼 때 할당하지 않도록 미리 만든다.
    private readonly Dictionary<string, int> _slots = new(StringComparer.Ordinal);
    private readonly (int Slot, int Min, int Max)[] _done;
    private readonly ((int Slot, int Min, int Max)[] Requires, (int Slot, int Value, bool Set)[] Effects)[] _moves;
    // 단계 깊이마다 한 줄. 첫 줄은 방금 읽은 사실이다.
    private readonly int?[][] _rows;
    private readonly int?[] _expected;
    // 마지막으로 따져 본 값과 단계가 그대로면 답도 그대로다.
    private readonly int?[] _judgedFacts;
    private int _judgedAt = -1;
    private PathFlaw _flaw;

    internal StrategyPath(Aim aim, IReadOnlyList<StrategyPrimitive> steps)
    {
        foreach (var fact in aim.Done.Select(r => r.Fact).Concat(steps.SelectMany(s => s.Step.Requires.Select(r => r.Fact)
            .Concat(s.Step.Effects.Select(e => e.Fact))))) _slots.TryAdd(fact, _slots.Count);
        _done = Compile(aim.Done);
        _moves = steps.Select(s => (Compile(s.Step.Requires), s.Step.Effects.Select(e => (_slots[e.Fact], e.Value, e.Set)).ToArray())).ToArray();
        _rows = Enumerable.Range(0, steps.Count + 1).Select(_ => new int?[_slots.Count]).ToArray();
        (_judgedFacts, _expected) = (new int?[_slots.Count], new int?[_slots.Count]);
    }

    private (int Slot, int Min, int Max)[] Compile(IReadOnlyList<FactRange> ranges) => ranges.Select(r => (_slots[r.Fact], r.Min, r.Max)).ToArray();

    /// <summary>마지막 Judge가 흠을 찾은 단계의 번호. 흠이 없으면 뜻이 없다.</summary>
    internal int Blamed { get; private set; }

    /// <summary>from부터 남은 순서가 목표에 이르고 하나도 뺄 수 없는지. 관련된 사실이 달라졌을 때만 다시 따진다.</summary>
    internal PathFlaw Judge(int from, IReadOnlyDictionary<string, int> facts)
    {
        Load(facts);
        var now = _rows[0];
        bool same = _judgedAt == from;
        for (int i = 0; same && i < now.Length; i++) same = now[i] == _judgedFacts[i];
        if (same) return _flaw;
        _flaw = !Reaches(from) ? PathFlaw.Unreachable : Spares(from, 0, spared: false) ? PathFlaw.Dispensable : PathFlaw.None;
        now.CopyTo(_judgedFacts, 0);
        _judgedAt = from;
        return _flaw;
    }

    /// <summary>이 단계가 지금 사실에서 낼 결과를 계산해 둔다. 할 수 없는 단계면 false.</summary>
    internal bool Predict(int at, IReadOnlyDictionary<string, int> facts)
    {
        Load(facts);
        return Advance(at, _rows[0], _expected);
    }

    /// <summary>계산해 둔 결과가 사실에 그대로 보이는지.</summary>
    internal bool Shows(PlanStep step, IReadOnlyDictionary<string, int> facts) =>
        step.Effects.All(e => facts.TryGetValue(e.Fact, out int value) && value == _expected[_slots[e.Fact]]);

    private void Load(IReadOnlyDictionary<string, int> facts)
    {
        foreach (var pair in _slots) _rows[0][pair.Value] = facts.TryGetValue(pair.Key, out int value) ? value : null;
    }

    // 남은 단계 가운데 몇 개를 빼고 같은 순서로 해도 목표에 이르는지 본다. 하나씩만 빼 보면 서로 기대는 군더더기를 놓친다.
    // 최대 12단계라 4,096가지를 넘지 않고, 할 수 없는 단계에서 바로 접는다. 뺀 단계는 줄을 그대로 쓰고, 하는 단계는 다음 줄에만 적는다.
    private bool Spares(int at, int row, bool spared)
    {
        if (spared && Met(_done, _rows[row])) return true;
        if (at == _moves.Length) return false;
        if (Spares(at + 1, row, spared: true))
        {
            Blamed = at; // 거슬러 나오며 적으므로 뺄 수 있는 단계 가운데 가장 앞선 것이 남는다.
            return true;
        }
        return Advance(at, _rows[row], _rows[row + 1]) && Spares(at + 1, row + 1, spared);
    }

    // 마지막 단계에서 처음으로 목표를 이뤄야 한다.
    private bool Reaches(int from)
    {
        int row = 0;
        for (Blamed = from; Blamed < _moves.Length; Blamed++, row++)
            if (Met(_done, _rows[row]) || !Advance(Blamed, _rows[row], _rows[row + 1])) return false;
        Blamed = _moves.Length - 1;
        return Met(_done, _rows[row]);
    }

    private static bool Met((int Slot, int Min, int Max)[] ranges, int?[] state)
    {
        foreach (var (slot, min, max) in ranges)
            if (state[slot] is not { } value || value < min || value > max) return false;
        return true;
    }

    // 단계 하나를 해 본 결과를 to에 적는다. 전체 순서, 빼 본 순서, 끝난 뒤 확인할 결과가 모두 이 기준을 쓴다.
    // 조건이 맞지 않거나, 모르는 사실에 더하거나, 범위를 넘거나, 아무것도 바꾸지 않는 단계는 할 수 없다.
    private bool Advance(int at, int?[] from, int?[] to)
    {
        var (requires, effects) = _moves[at];
        if (!Met(requires, from)) return false;
        from.CopyTo(to, 0);
        bool any = false;
        foreach (var (slot, change, set) in effects)
        {
            var old = to[slot];
            if (old == null && !set) return false;
            long value = set ? change : (long)old.GetValueOrDefault() + change;
            if (value is < int.MinValue or > int.MaxValue) return false;
            any |= old != value;
            to[slot] = (int)value;
        }
        return any;
    }
}
