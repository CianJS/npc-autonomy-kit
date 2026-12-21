#if !NETSTANDARD2_1
using System.Text.Json.Serialization;
#endif

namespace Npc.Memory;

/// <summary>한 NPC의 불변 기록. 적용한 마지막 순번은 기억이 사라진 뒤에도 유지한다.</summary>
public sealed class MemoryJournal
{
    public int Capacity { get; }
    public long LastId { get; }
    public long Tick { get; }
    public IReadOnlyList<Entry> History { get; }

#if NETSTANDARD2_1
    internal bool MissingHistory { get; }

    public MemoryJournal(int capacity = 64, long lastId = 0, long tick = 0, IReadOnlyList<Entry>? history = null)
    {
        MissingHistory = history == null;
        history ??= Array.Empty<Entry>();
#else
    public MemoryJournal(int capacity = 64) : this(capacity, 0, 0, []) { }

    [JsonConstructor]
    public MemoryJournal(int capacity, long lastId, long tick, IReadOnlyList<Entry> history)
    {
#endif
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
        ValidateLinks(history, tick);
        Capacity = capacity;
        LastId = lastId;
        Tick = tick;
        History = Array.AsReadOnly(history.ToArray());
    }

    private MemoryJournal(MemoryJournal previous, long tick)
    {
        Capacity = previous.Capacity;
        LastId = previous.LastId;
        Tick = tick;
        History = previous.History;
    }

    // ID 범위 외에 양쪽 링크와 사건 당사자를 함께 검사한다.
    private static void ValidateLinks(IReadOnlyList<Entry> entries, long tick)
    {
        var byId = entries.ToDictionary(x => x.Event.Id);
        var resolvedIds = new HashSet<long>();
        var sourceIds = new HashSet<long>();
        foreach (var row in entries)
        {
            var source = row.Event;
            if (row.Resolves is long prior)
            {
                if (prior <= 0 || prior >= source.Id || !sourceIds.Add(prior)
                    || source.SourceEventId != prior
                    || byId.TryGetValue(prior, out var origin) && origin.ResolvedBy != source.Id)
                    throw new ArgumentException("Mismatched source reference.");
            }
            if (row.ResolvedBy is not long id)
            {
                if (row.Resolution != null) throw new ArgumentException("Orphaned resolution proof.");
                continue;
            }
            var proof = row.Resolution ?? throw new ArgumentException("Missing resolution proof.");
            Validate(proof);
            if (proof.Id != id || proof.SourceEventId != source.Id || !resolvedIds.Add(id)
                || proof.Tick < source.Tick || proof.Tick > tick || source.Expired(proof.Tick)
                || proof.SubjectId != source.SubjectId || proof.TargetId != source.TargetId
                || proof.ObserverId != source.ObserverId
                || byId.TryGetValue(id, out var other) && (other.Event != proof || other.Resolves != source.Id))
                throw new ArgumentException("Inconsistent resolution proof.");
        }
    }

    public MemoryJournal AdvanceTo(long tick)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(tick, Tick);
        if (tick == Tick) return this;
        // 만료된 기억이 없으면 검증을 마친 불변 목록을 그대로 공유한다.
        for (int i = 0; i < History.Count; i++)
            if (History[i].Expired(tick))
                return new(Capacity, LastId, tick, History.Where(x => !x.Expired(tick)).ToArray());
        return new(this, tick);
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
                && x.Event.TargetId == e.TargetId && x.Event.ObserverId == e.ObserverId
                && x.ResolvedBy is null);
            if (index < 0) throw new ArgumentException("No active memory for this subject.", nameof(resolves));
            if (e.SourceEventId is long source && source != id)
                throw new ArgumentException("Conflicting source and resolution IDs.");
            e = e with { SourceEventId = id };
            entries[index] = entries[index] with { ResolvedBy = e.Id, Resolution = e };
        }
        entries.Add(new(e, Resolves: resolves));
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
    public IReadOnlyList<Experience> Recall(string? subjectId = null, string? kind = null, int limit = 8,
        PerceptionType? perception = null) =>
        RecallWhere(e => (perception is null || e.Perception == perception)
            && (subjectId is null || e.SubjectId == subjectId)
            && (kind is null || e.Kind == kind), limit);

    public IReadOnlyList<Experience> RecallWhere(Func<Experience, bool> include, int limit = 8,
        bool prioritizePinned = false)
    {
        ArgumentNullException.ThrowIfNull(include);
        ArgumentOutOfRangeException.ThrowIfNegative(limit);
        var matches = History.Where(x => x.ResolvedBy is null && include(x.Event));
        if (History.Count <= limit) return matches.Select(x => x.Event).ToArray();
        return matches.OrderByDescending(x => prioritizePinned && x.Event.Pinned)
            .ThenByDescending(x => x.Strength(Tick))
            .ThenByDescending(x => x.Event.Id)
            .Take(limit).Select(x => x.Event).OrderBy(x => x.Id).ToArray();
    }

    public static void Validate(Experience e)
    {
        ArgumentNullException.ThrowIfNull(e);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(e.Id);
        ArgumentOutOfRangeException.ThrowIfNegative(e.Tick);
        ArgumentException.ThrowIfNullOrWhiteSpace(e.SubjectId);
        ArgumentException.ThrowIfNullOrWhiteSpace(e.Kind);
        if (e.SourceEventId is long id && (id <= 0 || id >= e.Id))
            throw new ArgumentException("An event can only refer to an earlier event.");
        if (e.TargetId != null) ArgumentException.ThrowIfNullOrWhiteSpace(e.TargetId);
        if (e.ObserverId != null) ArgumentException.ThrowIfNullOrWhiteSpace(e.ObserverId);
        if (e.LocationId != null) ArgumentException.ThrowIfNullOrWhiteSpace(e.LocationId);
        if (!Enum.IsDefined(e.Perception)
            || e.ObserverId != null && e.TargetId != null && (e.ObserverId == e.TargetId) != (e.Perception == PerceptionType.Direct))
            throw new ArgumentException("Inconsistent observer and target.");
        if (e.Importance is < 0 or > 100) throw new ArgumentOutOfRangeException(nameof(e.Importance));
        if (e.Lifetime is <= 0 || e.Pinned && e.Lifetime.HasValue)
            throw new ArgumentException("Use a positive lifetime or pin the event without expiry.");
    }
}
