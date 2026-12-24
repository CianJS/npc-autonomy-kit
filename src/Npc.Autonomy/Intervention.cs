using Npc.Execution;
using Npc.Memory;

namespace Npc.Autonomy;

/// <summary>
/// 요청 없이 개입할 이유가 되는 사건. EventId는 Observe로 전달한 순번이고, 사건 시각부터 Within틱 직전까지 유효하다.
/// 허용 여부와 실제 효과는 다른 후보와 같이 게임의 Evaluate와 valid가 정한다.
/// </summary>
public sealed record Incident(long EventId, long Within);

public sealed partial class NpcAgent
{
    // 이미 한 번 나선 사건. 일지에서 사라진 사건은 다시 나설 수 없으므로 함께 버린다.
    private IReadOnlyList<long> _handled = Array.Empty<long>();

    private IReadOnlyList<long> Remembered(IEnumerable<long> ids) =>
        Array.AsReadOnly(ids.Where(id => Journal.History.Any(row => row.Event.Id == id)).ToArray());

    // 전해 들은 일, 해결된 일, 학습 기록은 직접 관찰한 사건으로 보지 않는다.
    private Experience? Noticed(long eventId)
    {
        var rows = Journal.History;
        for (int i = rows.Count - 1; i >= 0; i--)
        {
            var e = rows[i].Event;
            if (e.Id < eventId) break;
            if (e.Id == eventId)
                return rows[i].ResolvedBy == null && e.Perception != PerceptionType.Hearsay && !IsFeedback(e) ? e : null;
        }
        return null;
    }

    private bool Underway(Opportunity option)
    {
        bool Is(Activity? job) => job != null && job.CauseEventId == option.Incident!.EventId &&
            job.ActionId == option.Id && job.TargetId == option.TargetId;
        return Is(Execution.Current) || Is(Execution.Suspended);
    }

    // 이미 시작한 일은 시작한 원인으로만 평가한다. 같은 행동과 대상에 다른 사건이 붙어 와도 이어받지 않는다.
    // 시도의 기한은 시작할 때 정해졌으므로 새 후보의 Within을 쓰지 않는다.
    private static Opportunity AsStarted(Opportunity option, Activity job) =>
        option.Incident?.EventId == job.CauseEventId ? option
            : option with { Incident = job.CauseEventId is { } id ? new Incident(id, long.MaxValue) : null };

    // 원인이 해결되거나 일지에서 밀려나면 Pursue를 기다리지 않고 끝낸다. 토큰과 예약이 함께 사라져 승인, 재개, 재시도, 완료가 모두 실패한다.
    private void EndUncaused()
    {
        bool Lost(Activity? job) => job?.CauseEventId is { } id && Noticed(id) == null;
        if (Lost(Execution.Current)) TryCancel(CurrentToken, "event_unnoticed");
        if (Lost(Execution.Suspended)) TryCancel(SuspendedToken, "event_unnoticed");
    }

    // 시작한 뒤에는 기존 목표 기한이 늦은 개입을 끝낸다. 사건을 잊는 시각도 기한이므로 시간을 건너뛰어도 결과가 같다.
    private long? Deadline(Opportunity option)
    {
        if (option.Incident is not { } incident || Noticed(incident.EventId) is not { } e) return option.Goal.Until;
        long span = Math.Min(incident.Within, e.Lifetime ?? long.MaxValue);
        long end = span > long.MaxValue - e.Tick ? long.MaxValue : e.Tick + span;
        return Math.Min(end, option.Goal.Until ?? long.MaxValue);
    }

    private string? Unready(Opportunity option, Experience? cause, bool underway) =>
        cause == null ? "event_unnoticed" : Tick >= Deadline(option) ? "event_stale" :
        !underway && _handled.Contains(option.Incident!.EventId) ? "event_handled" : null;
}
