using System.Collections.ObjectModel;
using Npc.Memory;

namespace Npc.Autonomy;

/// <summary>게임이 지정한 사건의 누적 횟수와 가장 최근 사례. 언급 여부는 최신 사건에만 적용한다.</summary>
public sealed record Recollection(Experience Latest, long Count, long? MentionedAt = null);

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
        _pendingTurn = null;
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
