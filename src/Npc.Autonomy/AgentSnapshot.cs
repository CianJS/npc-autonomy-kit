using Npc.Decision;
using Npc.Emotion;
using Npc.Execution;
using Npc.Memory;
using Npc.Relationship;

namespace Npc.Autonomy;

/// <summary>게임의 저장 형식으로 직렬화한다. 예약 객체와 실행 토큰은 복원할 때 새로 발급한다.</summary>
public sealed record AgentSnapshot(int Version, string Game, ExecutionState Execution,
    MemoryJournal Journal, TrustMap Trust, EmotionState Emotions, IReadOnlyDictionary<string, int>? Preferences = null)
{
    internal const int Schema = 2;
    public IReadOnlyDictionary<string, Recollection>? Recollections { get; init; }
    public long? LastSpokeAt { get; init; }

    public void Validate(string game, string npcId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(game);
        ArgumentException.ThrowIfNullOrWhiteSpace(npcId);
        if (Version is not (1 or Schema) || Game != game || Execution == null || Execution.NpcId != npcId ||
            (Version == 1 ? Recollections != null || LastSpokeAt != null : Recollections == null || Preferences == null) ||
            LastSpokeAt < 0 || LastSpokeAt > Execution.Tick ||
            Journal == null || Emotions == null || Trust == null ||
            Execution.Version >= long.MaxValue - 1 || Execution.Tick != Journal.Tick || Emotions.Tick != Journal.Tick ||
            Emotions.LastId > Journal.LastId || Trust.Links.Values.Any(t => t.LastEventId > Journal.LastId) ||
            Journal.History.Any(e => e.Event.ObserverId != npcId) ||
            Preferences != null && Preferences.Keys.Any(string.IsNullOrWhiteSpace))
            throw new InvalidDataException("Invalid NPC snapshot, owner, clock or event sequence.");
        Execution.Validate();
#if NETSTANDARD2_1
        // 단일 생성자는 신규 객체의 기본 인자와 JSON의 누락·null을 함께 받는다.
        if (Journal.MissingHistory || Trust.MissingLinks || Emotions.MissingActive)
            throw new InvalidDataException("Missing snapshot collection.");
#endif
        if (WrongTarget(Execution.Current) || WrongTarget(Execution.Suspended))
            throw new InvalidDataException("Accepted target does not match the order.");
        if (Recollections is not { Count: > 0 }) return;
        var ids = new HashSet<long>();
        foreach (var pair in Recollections)
        {
            var memory = pair.Value;
            if (string.IsNullOrWhiteSpace(pair.Key) || memory?.Latest is not { } e ||
                e.ObserverId != npcId || e.Tick > Journal.Tick || e.Id > Journal.LastId || !ids.Add(e.Id) ||
                e.Lifetime != null || NpcAgent.IsFeedback(e) || memory.Count < 1 || memory.Count > e.Id ||
                memory.MentionedAt < e.Tick || memory.MentionedAt > (LastSpokeAt ?? -1) ||
                Journal.History.Any(row => row.Event.Id == e.Id && row.Event != e))
                throw new InvalidDataException("Invalid long-term memory.");
            MemoryJournal.Validate(e);
        }
    }

    private static bool WrongTarget(Activity? job) =>
        job is { Command: CommandResult.Accepted } && job.Order.TargetId != job.TargetId;
}

public sealed record EmotionChange(string Kind, int Delta, int DecayPerTick);
