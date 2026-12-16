using System.Text.Json.Serialization;

namespace Npc.Memory;

/// <summary>Id는 세계에서 부여하는 양의 단조 증가 순번이다. Tick과 Lifetime은 게임 시간 단위다.</summary>
public sealed record Experience(long Id, long Tick, string SubjectId, string Kind,
    int Importance, long? Lifetime = null, bool Pinned = false);

public sealed record Entry(Experience Event, long? ResolvedBy = null)
{
    internal bool Expired(long now) => Event.Lifetime is long life && now - Event.Tick >= life;

    // 수명이 있는 기억은 시간이 흐를수록 약해진다. 조회 횟수는 영향을 주지 않는다.
    internal decimal Strength(long now) => Event.Lifetime is long life
        ? (decimal)Event.Importance * (life - (now - Event.Tick)) / life
        : Event.Importance;
}

/// <summary>한 NPC의 불변 기록. 적용한 마지막 순번은 기억이 사라진 뒤에도 유지한다.</summary>
public sealed class MemoryJournal
{
    public int Capacity { get; }
    public long LastId { get; }
    public long Tick { get; }
    public IReadOnlyList<Entry> History { get; }

    public MemoryJournal(int capacity = 64) : this(capacity, 0, 0, []) { }

    [JsonConstructor]
    public MemoryJournal(int capacity, long lastId, long tick, IReadOnlyList<Entry> history)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        ArgumentOutOfRangeException.ThrowIfNegative(lastId);
        ArgumentOutOfRangeException.ThrowIfNegative(tick);
        ArgumentNullException.ThrowIfNull(history);
        if (history.Count > capacity) throw new ArgumentException("History exceeds capacity.");
        long previousId = 0, previousTick = 0;
        foreach (var entry in history)
        {
            ArgumentNullException.ThrowIfNull(entry);
            var e = entry.Event;
            Validate(e);
            if (e.Id <= previousId || e.Id > lastId || e.Tick < previousTick || e.Tick > tick
                || entry.Expired(tick) || entry.ResolvedBy is long id && (id <= e.Id || id > lastId))
                throw new ArgumentException("Inconsistent event order, lifetime or resolution.");
            (previousId, previousTick) = (e.Id, e.Tick);
        }
        Capacity = capacity;
        LastId = lastId;
        Tick = tick;
        History = Array.AsReadOnly(history.ToArray());
    }

    public MemoryJournal AdvanceTo(long tick)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(tick, Tick);
        if (tick == Tick) return this;
        return new(Capacity, LastId, tick, History.Where(x => !x.Expired(tick)).ToArray());
    }

    /// <summary>이미 처리한 순번은 무시한다. 해결 사건은 같은 대상의 유효한 원인 한 건만 닫는다.</summary>
    public MemoryJournal Record(Experience e, long? resolves = null)
    {
        Validate(e);
        if (e.Id <= LastId) return this;
        ArgumentOutOfRangeException.ThrowIfLessThan(e.Tick, Tick);
        var entries = History.Where(x => !x.Expired(e.Tick)).ToList();
        if (resolves is long id)
        {
            int index = entries.FindIndex(x => x.Event.Id == id && x.Event.SubjectId == e.SubjectId
                && x.ResolvedBy is null);
            if (index < 0) throw new ArgumentException("No active memory for this subject.", nameof(resolves));
            entries[index] = entries[index] with { ResolvedBy = e.Id };
        }
        entries.Add(new(e));
        if (entries.Count > Capacity)
        {
            // 새 기억도 후보에 포함한다. 해결된 기록부터, 동점이면 오래된 기록부터 비운다.
            var victim = entries.Where(x => !x.Event.Pinned || x.ResolvedBy.HasValue)
                .OrderBy(x => x.ResolvedBy is null)
                .ThenBy(x => x.Strength(e.Tick))
                .ThenBy(x => x.Event.Id)
                .FirstOrDefault() ?? throw new InvalidOperationException("All memory slots are pinned.");
            entries.Remove(victim);
        }
        return new(Capacity, e.Id, e.Tick, entries);
    }

    /// <summary>관련 사건 중 강한 기억을 추린 후 판단기에 필요한 과거→현재 순서로 반환한다.</summary>
    public IReadOnlyList<Experience> Recall(string? subjectId = null, string? kind = null, int limit = 8)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(limit);
        return History.Where(x => x.ResolvedBy is null
                && (subjectId is null || x.Event.SubjectId == subjectId)
                && (kind is null || x.Event.Kind == kind))
            .OrderByDescending(x => x.Strength(Tick))
            .ThenByDescending(x => x.Event.Id)
            .Take(limit).Select(x => x.Event).OrderBy(x => x.Id).ToArray();
    }

    private static void Validate(Experience e)
    {
        ArgumentNullException.ThrowIfNull(e);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(e.Id);
        ArgumentOutOfRangeException.ThrowIfNegative(e.Tick);
        ArgumentException.ThrowIfNullOrWhiteSpace(e.SubjectId);
        ArgumentException.ThrowIfNullOrWhiteSpace(e.Kind);
        if (e.Importance is < 0 or > 100) throw new ArgumentOutOfRangeException(nameof(e.Importance));
        if (e.Lifetime is <= 0 || e.Pinned && e.Lifetime.HasValue)
            throw new ArgumentException("Use a positive lifetime or pin the event without expiry.");
    }
}
