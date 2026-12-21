using System.Collections.ObjectModel;
using Npc.Memory;

namespace Npc.Autonomy;

/// <summary>게임이 지정한 사건의 누적 횟수와 가장 최근 사례. 언급 여부는 최신 사건에만 적용한다.</summary>
public sealed record Recollection(Experience Latest, long Count, long? MentionedAt = null)
{
    /// <summary>최신 사건을 닫은 해결 사건 순번. 일지에서 두 근거가 밀려나도 유지하고, 같은 일이 새로 일어나면 비운다.</summary>
    public long? ResolvedBy { get; init; }
}

public sealed partial class NpcAgent
{
    private static readonly IReadOnlyDictionary<string, Recollection> EmptyMemories =
        new ReadOnlyDictionary<string, Recollection>(new Dictionary<string, Recollection>());

    public IReadOnlyDictionary<string, Recollection> Recollections { get; private set; } = EmptyMemories;

    private static IReadOnlyDictionary<string, Recollection> CopyMemories(
        IReadOnlyDictionary<string, Recollection> source) =>
        new ReadOnlyDictionary<string, Recollection>(new Dictionary<string, Recollection>(source, StringComparer.Ordinal));

    /// <summary>Observe를 대신해 호출한다. 일지에서 밀려나도 같은 키의 횟수와 최신 사건을 보존한다.</summary>
    public bool Remember(string key, Experience fact, int trustDelta = 0, EmotionChange? feeling = null)
    {
        EnsureAlive();
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(fact);
        if (fact.Lifetime != null) throw new ArgumentException("Expiring events belong in Observe.", nameof(fact));
        Recollections.TryGetValue(key, out var prior);
        if (prior?.Latest is { } previous && (previous.SubjectId != fact.SubjectId || previous.Kind != fact.Kind ||
            previous.TargetId != fact.TargetId || previous.Perception != fact.Perception))
            throw new ArgumentException("Use distinct keys for different participants, events or perspectives.", nameof(key));
        if (!Observe(fact, trustDelta, feeling)) return false;
        ReplaceMemory(key, new(fact with { ObserverId = Id }, (prior?.Count ?? 0) + 1));
        return true;
    }

    public bool TryMarkMentioned(string key, long eventId)
    {
        if (_disposed || !Recollections.TryGetValue(key, out var memory) ||
            memory.Latest.Id != eventId || memory.MentionedAt != null) return false;
        ReplaceMemory(key, memory with { MentionedAt = Tick });
        LastSpokeAt = Tick;
        // 언급 전 상태로 세운 계획과 표시권은 더 이상 유효하지 않다. 실패한 호출은 아무것도 바꾸지 않는다.
        DiscardDialogue();
        InvalidatePlan();
        return true;
    }

    public bool Forget(string key)
    {
        EnsureAlive();
        if (!Recollections.ContainsKey(key)) return false;
        Invalidate();
        ReplaceMemory(key, null);
        return true;
    }

    // Observe(resolves)가 장기 기억의 최신 사건을 닫으면 해결 사실을 기억에도 남긴다. 횟수·사례·언급 시각은 그대로다.
    private void ResolveMemory(long source, long proof)
    {
        Dictionary<string, Recollection>? copy = null;
        foreach (var pair in Recollections)
            if (pair.Value.Latest.Id == source && pair.Value.ResolvedBy == null)
                (copy ??= new(Recollections, StringComparer.Ordinal))[pair.Key] = pair.Value with { ResolvedBy = proof };
        if (copy != null) Recollections = new ReadOnlyDictionary<string, Recollection>(copy);
    }

    // 이전 저장본은 해결 사실을 일지에만 남겼다. 근거가 아직 남아 있으면 복원할 때 기억으로 옮긴다.
    private static IReadOnlyDictionary<string, Recollection> InheritResolutions(
        IReadOnlyDictionary<string, Recollection> memories, MemoryJournal journal)
    {
        Dictionary<string, Recollection>? copy = null;
        foreach (var pair in memories)
        {
            if (pair.Value.ResolvedBy != null) continue;
            long id = pair.Value.Latest.Id;
            long? proof = null;
            foreach (var row in journal.History)
                if (row.Event.Id == id && row.ResolvedBy is long by) proof = by;
                else if (row.Resolves == id) proof = row.Event.Id;
            if (proof != null)
                (copy ??= new(memories, StringComparer.Ordinal))[pair.Key] = pair.Value with { ResolvedBy = proof };
        }
        return copy == null ? memories : new ReadOnlyDictionary<string, Recollection>(copy);
    }

    private void ReplaceMemory(string key, Recollection? value)
    {
        // 이미 저장한 스냅샷이 이후 대화에 따라 바뀌지 않도록 한다.
        var copy = new Dictionary<string, Recollection>(Recollections, StringComparer.Ordinal);
        if (value == null) copy.Remove(key);
        else copy[key] = value;
        Recollections = new ReadOnlyDictionary<string, Recollection>(copy);
        if (_pendingTurn?.Topic.MemoryKey == key) _pendingTurn = null;
    }
}
