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
        if (Journal.MissingHistory || Journal.MissingCapacity || Trust.MissingLinks || Trust.MissingInitial ||
            Emotions.MissingActive)
            throw new InvalidDataException("Missing snapshot field.");
#endif
        if (WrongTarget(Execution.Current) || WrongTarget(Execution.Suspended))
            throw new InvalidDataException("Accepted target does not match the order.");
        // 남아 있는 일지 본문·해결 근거·장기 기억은 같은 순번이면 같은 사건이어야 한다.
        var events = new Dictionary<long, Experience>();
        foreach (var row in Journal.History)
        {
            events[row.Event.Id] = row.Event;
            if (row.Resolution is { } proof) events[proof.Id] = proof;
        }
        if (Recollections is { Count: > 0 })
        {
            var ids = new HashSet<long>();
            foreach (var pair in Recollections)
            {
                var memory = pair.Value;
                if (string.IsNullOrWhiteSpace(pair.Key) || memory?.Latest is not { } e ||
                    e.ObserverId != npcId || e.Tick > Journal.Tick || e.Id > Journal.LastId || !ids.Add(e.Id) ||
                    e.Lifetime != null || NpcAgent.IsFeedback(e) || memory.Count < 1 || memory.Count > e.Id ||
                    memory.MentionedAt < e.Tick || memory.MentionedAt > (LastSpokeAt ?? -1) ||
                    events.TryGetValue(e.Id, out var known) && known != e)
                    throw new InvalidDataException("Invalid long-term memory.");
                MemoryJournal.Validate(e);
                events[e.Id] = e;
            }
            // 해결 표시는 원인보다 뒤의 순번이어야 하고, 남아 있는 일지 근거와 어긋나면 안 된다.
            var proofs = new HashSet<long>();
            foreach (var memory in Recollections.Values)
            {
                var cause = memory.Latest;
                bool Mismatch(Experience fix) => fix.SourceEventId != cause.Id || fix.SubjectId != cause.SubjectId ||
                    fix.TargetId != cause.TargetId || fix.ObserverId != cause.ObserverId || fix.Tick < cause.Tick;
                if (Journal.History.Any(row => row.Resolves == cause.Id && Mismatch(row.Event)) ||
                    memory.ResolvedBy is long proof && (proof <= cause.Id || proof > Journal.LastId || !proofs.Add(proof) ||
                        events.TryGetValue(proof, out var fix) && Mismatch(fix) ||
                        Journal.History.Any(row => row.Event.Id == cause.Id && row.ResolvedBy != proof ||
                            row.Resolves == cause.Id && row.Event.Id != proof ||
                            row.Event.Id == proof && row.Resolves != cause.Id)))
                    throw new InvalidDataException("Invalid long-term memory resolution.");
            }
        }
        // 근거 사건이 남아 있으면 신뢰·감정의 대상이 그 사건의 주체와 같아야 한다. 정상 만료된 근거는 확인하지 않는다.
        bool Contradicts(long id, string subject) =>
            events.TryGetValue(id, out var e) && (e.SubjectId != subject || NpcAgent.IsFeedback(e));
        if (Trust.Links.Any(pair => Contradicts(pair.Value.LastEventId, pair.Key)) ||
            Emotions.Active.Any(f => f.SourceEventId is long id && Contradicts(id, f.SubjectId)))
            throw new InvalidDataException("Trust or feeling does not match its event.");
    }

    private static bool WrongTarget(Activity? job) =>
        job is { Command: CommandResult.Accepted } && job.Order.TargetId != job.TargetId;
}

public sealed record EmotionChange(string Kind, int Delta, int DecayPerTick);
