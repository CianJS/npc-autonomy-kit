#if NETSTANDARD2_1
using System.Collections.ObjectModel;
using System.Runtime.Serialization;
#else
using System.Collections.Immutable;
using System.Text.Json.Serialization;
#endif

namespace Npc.Relationship;

/// <summary>한 NPC가 다른 대상에게 느끼는 신뢰와 마지막으로 반영된 사건 순번.</summary>
public sealed record Trust(int Value, long LastEventId);

/// <summary>대상별로 독립된 단방향 관계다. 조회만으로 관계가 생기지 않는다.</summary>
#if NETSTANDARD2_1
// Newtonsoft.Json은 빠진 생성자 인수를 0으로 채우므로 필수 필드를 DataMember로 알린다.
[DataContract]
#endif
public sealed class TrustMap
{
#if NETSTANDARD2_1
    [DataMember(IsRequired = true)]
    public int Initial { get; }
    [DataMember]
    public IReadOnlyDictionary<string, Trust> Links { get; }
    internal bool MissingLinks { get; }
    internal bool MissingInitial { get; }

    // 범위 밖 기본 인수로 생략을 구분한다. 새 객체는 50을 쓰고, 저장본의 누락은 복원 검증에서 거부한다.
    public TrustMap(int initial = int.MinValue, IReadOnlyDictionary<string, Trust>? links = null)
    {
        MissingLinks = links == null;
        MissingInitial = initial == int.MinValue;
        links ??= new Dictionary<string, Trust>();
        int start = MissingInitial ? 50 : initial;
#else
    // 저장본에서 빠진 기본 신뢰도를 0으로 읽지 않는다. 값은 생성자 인수로 받는다.
    [JsonInclude, JsonRequired]
    public int Initial { get; private init; }
    public ImmutableDictionary<string, Trust> Links { get; }

    public TrustMap(int initial = 50) : this(initial, ImmutableDictionary<string, Trust>.Empty) { }

    [JsonConstructor]
    public TrustMap(int initial, ImmutableDictionary<string, Trust> links)
    {
        int start = initial;
#endif
        if (start is < 0 or > 100) throw new ArgumentOutOfRangeException(nameof(initial));
        ArgumentNullException.ThrowIfNull(links);
        foreach (var (key, entry) in links)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(key);
            if (entry is not { Value: >= 0 and <= 100, LastEventId: > 0 })
                throw new ArgumentException("Invalid trust entry.", nameof(links));
        }
        Initial = start;
#if NETSTANDARD2_1
        Links = new ReadOnlyDictionary<string, Trust>(new Dictionary<string, Trust>(links, StringComparer.Ordinal));
#else
        Links = links.WithComparers(StringComparer.Ordinal);
#endif
    }

    private TrustMap(TrustMap source, string targetId, Trust value)
    {
        Initial = source.Initial;
#if NETSTANDARD2_1
        Links = new ReadOnlyDictionary<string, Trust>(new Dictionary<string, Trust>(source.Links, StringComparer.Ordinal)
            { [targetId] = value });
#else
        Links = source.Links.SetItem(targetId, value);
#endif
    }

    public int Get(string targetId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetId);
        return Links.TryGetValue(targetId, out var trust) ? trust.Value : Initial;
    }

    public TrustMap Apply(string targetId, long eventId, int delta)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(eventId);
        if (Links.TryGetValue(targetId, out var prior) && prior.LastEventId >= eventId) return this;
        int next = (int)Math.Clamp((long)(prior?.Value ?? Initial) + delta, 0, 100);
        return new(this, targetId, new(next, eventId));
    }
}
