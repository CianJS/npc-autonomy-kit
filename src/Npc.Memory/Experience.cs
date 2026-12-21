#if !NETSTANDARD2_1
using System.Text.Json.Serialization;
#endif

namespace Npc.Memory;

public enum PerceptionType { Direct, Witness, Hearsay }

/// <summary>한 NPC 관점의 사건이다. SubjectId는 호환성을 위해 유지한 행위자의 ID다.</summary>
public sealed record Experience(long Id, long Tick, string SubjectId, string Kind,
    int Importance, long? Lifetime = null, bool Pinned = false,
    string? TargetId = null, string? ObserverId = null, PerceptionType Perception = PerceptionType.Direct,
    string? LocationId = null, long? SourceEventId = null)
{
#if !NETSTANDARD2_1
    [JsonIgnore]
#endif
    public string ActorId => SubjectId;
    public bool Expired(long now) => Lifetime is long life && now - Tick >= life;
}

/// <summary>해결 사건 본문이 먼저 만료되어도 원인 사건의 남은 수명 동안 해결 근거를 유지한다.</summary>
public sealed record Entry(Experience Event, long? ResolvedBy = null,
    Experience? Resolution = null, long? Resolves = null)
{
    internal bool Expired(long now) => Event.Expired(now);

    internal decimal Strength(long now) => Event.Lifetime is long life
        ? (decimal)Event.Importance * (life - (now - Event.Tick)) / life
        : Event.Importance;
}
