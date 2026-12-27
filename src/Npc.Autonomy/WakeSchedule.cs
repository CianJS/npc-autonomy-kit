namespace Npc.Autonomy;

public sealed record WakeUp(string AgentId, long Tick);

public sealed record WakeScheduleSnapshot(long Tick, IReadOnlyList<WakeUp> Pending);

/// <summary>화면 밖 NPC의 다음 판단 시각을 관리한다. 게임 스레드에서 사용한다.</summary>
public sealed class WakeSchedule
{
    private static readonly IComparer<WakeUp> Order = Comparer<WakeUp>.Create((x, y) =>
        x.Tick == y.Tick ? string.CompareOrdinal(x.AgentId, y.AgentId) : x.Tick.CompareTo(y.Tick));
    private readonly SortedSet<WakeUp> _queue = new(Order);
    private readonly Dictionary<string, WakeUp> _byAgent = new(StringComparer.Ordinal);
    private WakeUp? _first;
    private bool _advancing;

    public WakeSchedule(long tick = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(tick);
        Tick = tick;
    }

    public long Tick { get; private set; }
    // 다음 알람이 그대로인 동안에는 트리를 다시 탐색하지 않는다.
    private WakeUp? First => _first ??= _queue.Min;
    public long? NextTick => First?.Tick;
    public int Count => _queue.Count;

    /// <summary>NPC당 알람 하나. 기존 알람은 교체한다.</summary>
    public void Schedule(string agentId, long at)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(agentId);
        if (at <= Tick) throw new ArgumentOutOfRangeException(nameof(at));
        if (_byAgent.TryGetValue(agentId, out var old))
        {
            if (old.Tick == at) return;
            _queue.Remove(old);
        }
        Put(new WakeUp(agentId, at));
    }

    public bool Cancel(string agentId)
    {
        ArgumentNullException.ThrowIfNull(agentId);
        if (!_byAgent.TryGetValue(agentId, out var wake)) return false;
        _byAgent.Remove(agentId);
        _queue.Remove(wake);
        _first = null;
        return true;
    }

    /// <summary>until 이하 알람을 최대 budget개 처리한다. 예산이 남은 알람보다 먼저 바닥나면 Tick은 마지막 처리 시각에 머문다.</summary>
    public int AdvanceTo(long until, int budget, Action<WakeUp> onWake)
    {
        ArgumentNullException.ThrowIfNull(onWake);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(budget);
        if (until < Tick) throw new ArgumentOutOfRangeException(nameof(until));
        if (_advancing) throw new InvalidOperationException("AdvanceTo cannot be nested.");
        if (First is not { } first || first.Tick > until)
        {
            Tick = until;
            return 0;
        }

        _advancing = true;
        try
        {
            var fired = 0;
            while (First is { } next && next.Tick <= until)
            {
                if (fired == budget) return fired;
                // 콜백이 던져도 다시 실행되지 않도록 먼저 소비한다.
                Cancel(next.AgentId);
                Tick = next.Tick;
                fired++;
                onWake(next);
            }
            Tick = until;
            return fired;
        }
        finally
        {
            _advancing = false;
        }
    }

    public WakeScheduleSnapshot Capture() => new(Tick, _queue.ToArray());

    /// <summary>부분 처리된 같은 시각 알람은 Tick과 같아도 허용한다.</summary>
    public static WakeSchedule Restore(WakeScheduleSnapshot saved)
    {
        ArgumentNullException.ThrowIfNull(saved);
        ArgumentNullException.ThrowIfNull(saved.Pending);
        var schedule = new WakeSchedule(saved.Tick);
        foreach (var wake in saved.Pending)
        {
            if (wake is null) throw new ArgumentException("Pending wake-up is null.", nameof(saved));
            ArgumentException.ThrowIfNullOrWhiteSpace(wake.AgentId);
            if (wake.Tick < saved.Tick) throw new ArgumentException("Pending wake-up is in the past.", nameof(saved));
            if (schedule._byAgent.ContainsKey(wake.AgentId)) throw new ArgumentException("Duplicate agent wake-up.", nameof(saved));
            schedule.Put(wake);
        }
        return schedule;
    }

    private void Put(WakeUp wake)
    {
        _byAgent[wake.AgentId] = wake;
        _queue.Add(wake);
        _first = null;
    }
}
