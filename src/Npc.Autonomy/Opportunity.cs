using Npc.Decision;
using Npc.Execution;

namespace Npc.Autonomy;

/// <summary>게임 시간 기준으로 StartsAt부터 Until 직전까지 유효한 목표.</summary>
public sealed record Goal(string Id, int Priority, long StartsAt = 0, long? Until = null);

/// <summary>Id는 한 판단 안에서 유일하다. 같은 행동도 대상이 여러 개면 다른 후보 ID를 준다.</summary>
public sealed record Opportunity(string Id, string? TargetId, Goal Goal,
    Func<NpcInput, Evaluation> Evaluate, ActionPolicy? Policy = null, string? ExperienceKey = null,
    string? PreferenceKey = null);

public sealed record Score(string GoalId, int Rule, int Priority, int Learned = 0,
    IReadOnlyList<long>? ExperienceIds = null, int Preference = 0);

/// <summary>결정과 그 시점의 점수 내역. 같은 NPC의 가장 최근 결과만 시작할 수 있다.</summary>
public sealed class Plan
{
    public Decision.Decision Decision { get; }
    public Opportunity? Selected { get; }
    public IReadOnlyDictionary<string, Score> Scores { get; }

    internal Plan(Decision.Decision decision, Opportunity? selected, Dictionary<string, Score> scores)
    {
        Decision = decision;
        Selected = selected;
        Scores = new System.Collections.ObjectModel.ReadOnlyDictionary<string, Score>(scores);
    }
}
