using Npc.Memory;

namespace Samples.Shared;

/// <summary>직접 대상, 현장 목격자, 전해 들은 사람 순서로 관점을 정한다.</summary>
public sealed record WorldEvent(long Id, long Tick, string Kind, string SubjectId,
    IReadOnlyList<string> Witnesses, long? Resolves = null, string? TargetId = null,
    IReadOnlyList<string>? Listeners = null, string? LocationId = null, long? SourceEventId = null)
{
    public string ActorId => SubjectId;

    public PerceptionType? Perspective(string observerId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(observerId);
        ArgumentNullException.ThrowIfNull(Witnesses);
        if (TargetId == observerId) return PerceptionType.Direct;
        if (Witnesses.Contains(observerId, StringComparer.Ordinal))
        {
            // 0.2의 단일 수신자 호출은 본인이 겪은 사건으로 읽는다.
            return TargetId == null && Witnesses.Count == 1 ? PerceptionType.Direct : PerceptionType.Witness;
        }
        return Listeners?.Contains(observerId, StringComparer.Ordinal) == true ? PerceptionType.Hearsay : null;
    }
}
