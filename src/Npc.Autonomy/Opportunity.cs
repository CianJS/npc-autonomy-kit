using Npc.Decision;
using Npc.Execution;

namespace Npc.Autonomy;

/// <summary>게임 시간 기준으로 StartsAt부터 Until 직전까지 유효한 목표.</summary>
public sealed record Goal(string Id, int Priority, long StartsAt = 0, long? Until = null)
{
    /// <summary>지정하면 이 목표의 후보 가운데 Aim에 이르는 경로의 다음 단계만 고른다. 후보마다 Step을 함께 준다.</summary>
    public Aim? Aim { get; init; }
}

/// <summary>Id는 한 판단 안에서 유일하다. 같은 행동도 대상이 여러 개면 다른 후보 ID를 준다.</summary>
public sealed record Opportunity(string Id, string? TargetId, Goal Goal,
    Func<NpcInput, Evaluation> Evaluate, ActionPolicy? Policy = null, string? ExperienceKey = null,
    string? PreferenceKey = null)
{
    /// <summary>지정하면 그 사건을 직접 관찰한 NPC만, 사건마다 한 번만 스스로 시작할 수 있다.</summary>
    public Incident? Incident { get; init; }

    /// <summary>Goal.Aim으로 가는 경로를 찾을 때 쓸 조건과 예상 결과. 실제 효과는 완료가 확인된 뒤 게임이 적용한다.</summary>
    public PlanStep? Step { get; init; }

    /// <summary>이 일을 맡기거나 함께할 NPC. 지정하면 그 상대에 대한 신뢰가 점수에 더해지고, 풀지 않은 다툼이 있으면 꺼릴 수 있다.</summary>
    public string? Partner { get; init; }

    /// <summary>지정하면 NpcDriver가 이 일을 마칠 때 Ask로 부탁을 전한다. 직접 Ask를 부르는 게임은 비워 둔다.</summary>
    public Errand? Asks { get; init; }

    /// <summary>이 일의 성질과 정도(0~100). 이름은 게임이 정한다. Persona에 같은 이름을 적은 NPC에게만 점수가 된다.</summary>
    public IReadOnlyDictionary<string, int>? Qualities { get; init; }
}

public sealed record Score(string GoalId, int Rule, int Priority, int Learned = 0,
    IReadOnlyList<long>? ExperienceIds = null, int Preference = 0)
{
    /// <summary>스스로 세운 목표를 돕는 일에 더한 욕구 점수. 목표와 무관하면 0이다.</summary>
    public int Need { get; init; }

    /// <summary>개입을 부른 사건이 이 NPC에게 갖는 중요도. 사건과 무관한 일이면 0이다.</summary>
    public int Urgency { get; init; }

    /// <summary>함께할 상대에 대한 신뢰에서 기본 신뢰를 뺀 값. 상대를 지정하지 않은 일이면 0이다.</summary>
    public int Bond { get; init; }

    /// <summary>같은 상황(ActionPolicy.Teaches)에서 직접 겪은 결과가 남긴 경향. 배운 적이 없으면 0이다.</summary>
    public int Lesson { get; init; }

    /// <summary>NpcAgent.Persona가 더하거나 뺀 점수. PersonaReasons의 합이다. 성격을 넣지 않았으면 0과 null이다.</summary>
    public int Persona { get; init; }
    public IReadOnlyList<PersonaReason>? PersonaReasons { get; init; }
}

/// <summary>결정과 그 시점의 점수 내역. 같은 NPC의 가장 최근 결과만 시작할 수 있다.</summary>
public sealed class Plan
{
    public Decision.Decision Decision { get; }
    public Opportunity? Selected { get; }
    public IReadOnlyDictionary<string, Score> Scores { get; }

    /// <summary>목표 ID별로 이번 판단에서 찾은 경로의 후보 ID. 첫 단계만 시작할 수 있고 나머지는 예상이다.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Routes { get; }

    internal Plan(Decision.Decision decision, Opportunity? selected, Dictionary<string, Score> scores,
        IReadOnlyDictionary<string, IReadOnlyList<string>> routes)
    {
        Decision = decision;
        Selected = selected;
        Scores = new System.Collections.ObjectModel.ReadOnlyDictionary<string, Score>(scores);
        Routes = routes;
    }
}
