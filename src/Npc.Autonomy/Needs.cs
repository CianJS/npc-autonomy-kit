using System.Collections.ObjectModel;
using Npc.Decision;
using Npc.Execution;

namespace Npc.Autonomy;

/// <summary>
/// 한 NPC의 욕구. Level은 0(충족)~100(절박)이고 Threshold 이상이면 NPC가 스스로 목표로 삼을 수 있다.
/// 게임 시간 Every틱마다 Rise만큼 변한다. 관찰한 사건의 Kind가 Triggers에 있으면 그 값만큼 한 번 변한다.
/// 덜어 내는 일은 ActionPolicy.Serves로 지정한다.
/// </summary>
public sealed record Need(string Id, int Threshold = 50, int Level = 0, int Rise = 0, long Every = 1,
    IReadOnlyDictionary<string, int>? Triggers = null)
{
    /// <summary>시간 변화를 마지막으로 반영한 시각. 키트가 관리한다.</summary>
    public long Since { get; init; }

    internal bool Pressing => Level >= Threshold;

    internal void Validate(long tick)
    {
        if (string.IsNullOrWhiteSpace(Id) || Threshold is < 1 or > 100 || Level is < 0 or > 100 ||
            Rise is < -100 or > 100 || Every < 1 || Since < 0 || Since > tick || Rise != 0 && tick - Since >= Every ||
            Triggers != null && Triggers.Any(t => string.IsNullOrWhiteSpace(t.Key) || t.Value is < -100 or > 100))
            throw new ArgumentException("Invalid need.");
    }

    // 나머지 틱은 Since에 남겨 한 번에 건너뛰어도 나눠 진행한 것과 같다.
    internal Need AdvanceTo(long tick)
    {
        long steps = (tick - Since) / Every;
        if (Rise == 0 || steps == 0) return this;
        int delta = (int)Math.Min(100, steps) * Rise;
        return this with { Level = Math.Clamp(Level + delta, 0, 100), Since = Since + steps * Every };
    }

    internal Need Shift(int delta) => this with { Level = Math.Clamp(Level + delta, 0, 100) };
}

/// <summary>NPC가 스스로 세운 목표. 욕구가 기준 아래로 내려가거나 더 급한 욕구로 옮길 때까지 유지한다.</summary>
public sealed record NeedGoal(string Need, long FormedAt);

public sealed partial class NpcAgent
{
    // Pursue의 기본값과 같다. 직접 Decide할 때 목표를 바꾸는 기준으로 쓴다.
    private const int DefaultMargin = 20;

    /// <summary>욕구를 가진 NPC. 욕구가 없는 NPC의 판단과 저장 버전은 달라지지 않는다.</summary>
    public NpcAgent(string id, IReadOnlyList<Need> needs, long tick = 0, WorkBoard? board = null,
        IReadOnlyDictionary<string, int>? preferences = null) : this(id, tick, board, preferences)
    {
        ArgumentNullException.ThrowIfNull(needs);
        Needs = CopyNeeds(needs.Select(n => (n ?? throw new ArgumentNullException(nameof(needs))) with { Since = tick }), tick);
    }

    public IReadOnlyList<Need> Needs { get; private set; } = Array.Empty<Need>();
    public NeedGoal? CurrentGoal { get; private set; }

    // 동점일 때 게임이 넘긴 순서에 따라 목표가 달라지지 않도록 ID순으로 둔다.
    private static IReadOnlyList<Need> CopyNeeds(IEnumerable<Need> source, long tick)
    {
        var copy = source.Select(n => n.Triggers == null ? n : n with { Triggers = CopyPreferences(n.Triggers) })
            .OrderBy(n => n.Id, StringComparer.Ordinal).ToArray();
        ValidateNeeds(copy, tick);
        return Array.AsReadOnly(copy);
    }

    internal static void ValidateNeeds(IReadOnlyList<Need> needs, long tick)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var need in needs)
        {
            ArgumentNullException.ThrowIfNull(need);
            need.Validate(tick);
            if (!ids.Add(need.Id)) throw new ArgumentException("Duplicate need.");
        }
    }

    private Need? FindNeed(string? id)
    {
        if (id == null) return null;
        for (int i = 0; i < Needs.Count; i++)
            if (Needs[i].Id == id) return Needs[i];
        return null;
    }

    private void UpdateNeeds(long tick, string? kind = null, Relief? relief = null)
    {
        if (Needs.Count == 0) return;
        Need[]? next = null;
        for (int i = 0; i < Needs.Count; i++)
        {
            var need = Needs[i].AdvanceTo(tick);
            if (kind != null && need.Triggers != null && need.Triggers.TryGetValue(kind, out int delta)) need = need.Shift(delta);
            if (relief != null && relief.Need == need.Id) need = need.Shift(-relief.Amount);
            if (!ReferenceEquals(need, Needs[i])) (next ??= Needs.ToArray())[i] = need;
        }
        if (next != null) Needs = Array.AsReadOnly(next);
        if (CurrentGoal is { } goal && FindNeed(goal.Need) is not { Pressing: true }) ChangeGoal(null);
    }

    private long _goalRun;

    // 같은 틱에 같은 목표를 다시 세우면 시각으로는 구별할 수 없다. 목표가 끝날 때 그 목표로 한 말도 함께 지운다.
    private void ChangeGoal(NeedGoal? goal)
    {
        CurrentGoal = goal;
        _goalRun++;
        if (UsedMotives.Any(u => u.Kind == SpeechCueKind.Goal))
            UsedMotives = CopyUsed(UsedMotives.Where(u => u.Kind != SpeechCueKind.Goal));
    }

    // 지금 할 수 있는 일이 있는 욕구를 먼저 고른다. 하던 목표는 다른 욕구가 margin 이상 앞설 때만 바꾼다.
    // 아무것도 할 수 없으면 목표만 남고 다른 일을 한다.
    private Need? ChooseNeed(IReadOnlyList<Opportunity> choices, IReadOnlyList<IActionRule> rules, NpcInput input, long margin)
    {
        // 목표가 하나면 도달 가능성은 목표 선택에 영향을 주지 않는다. 행동 검사는 본 판단에서 한 번 한다.
        if (Needs.Count == 1) return Needs[0].Pressing ? Needs[0] : null;

        bool Reachable(Need need)
        {
            for (int i = 0; i < choices.Count; i++)
                if (Helps(choices[i], need.Id) && rules[i].Evaluate(input).Status == Eligibility.Allowed)
                    return true;
            return false;
        }

        var current = FindNeed(CurrentGoal?.Need);
        var best = current;
        bool reachable = current != null && Reachable(current);
        foreach (var need in Needs)
        {
            if (!need.Pressing || need == current) continue;
            bool can = Reachable(need);
            long lead = best == current ? margin : 1;
            if (best == null || can && !reachable || can == reachable && need.Level >= best.Level + lead)
                (best, reachable) = (need, can);
        }
        return best;
    }
}
