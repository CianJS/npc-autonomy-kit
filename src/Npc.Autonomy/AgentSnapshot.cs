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
    // 공개판 v1.0.0이 모르는 값을 조용히 버리지 않도록 그 값이 있는 저장만 번호를 올린다.
    internal const int AutonomySchema = 3;
    private const string CurrentServes = "Execution.Current.Policy.Serves", SuspendedServes = "Execution.Suspended.Policy.Serves";
    public IReadOnlyDictionary<string, Recollection>? Recollections { get; init; }
    public long? LastSpokeAt { get; init; }
#if !NETSTANDARD2_1
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
#endif
    public IReadOnlyList<Need>? Needs { get; init; }
#if !NETSTANDARD2_1
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
#endif
    public NeedGoal? CurrentGoal { get; init; }
#if !NETSTANDARD2_1
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
#endif
    public IReadOnlyList<long>? HandledEvents { get; init; }
#if !NETSTANDARD2_1
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
#endif
    public IReadOnlyList<Bond>? Bonds { get; init; }
#if !NETSTANDARD2_1
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
#endif
    public IReadOnlyList<Lesson>? Lessons { get; init; }
#if !NETSTANDARD2_1
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
#endif
    public IReadOnlyList<UsedMotive>? UsedMotives { get; init; }

    /// <summary>
    /// 공개판 v1.0.0의 형식에 없어 그 판에서 이어 갈 수 없는 값의 위치. 비어 있으면 그 판도 잃는 값 없이 읽는다.
    /// 모르는 필드를 거부하는 판독 설정이라면 null을 뺀 JSON으로 저장해야 한다. 이 NPC의 저장만 보며 게임이 따로 저장하는 값은 알지 못한다.
    /// </summary>
    public IReadOnlyList<string> FindV100Losses() => Newer().ToArray();

    internal bool HasAutonomy => Newer().Any();

    private IEnumerable<string> Newer()
    {
        if (Needs is { Count: > 0 }) yield return nameof(Needs);
        if (CurrentGoal != null) yield return nameof(CurrentGoal);
        if (HandledEvents is { Count: > 0 }) yield return nameof(HandledEvents);
        if (Bonds is { Count: > 0 }) yield return nameof(Bonds);
        if (Lessons is { Count: > 0 }) yield return nameof(Lessons);
        if (UsedMotives is { Count: > 0 }) yield return nameof(UsedMotives);
        var (current, suspended) = (Execution?.Current, Execution?.Suspended);
        if (current?.Policy?.Serves != null) yield return CurrentServes;
        if (current?.Policy?.Teaches != null) yield return "Execution.Current.Policy.Teaches";
        if (current?.CauseEventId != null) yield return "Execution.Current.CauseEventId";
        if (suspended?.Policy?.Serves != null) yield return SuspendedServes;
        if (suspended?.Policy?.Teaches != null) yield return "Execution.Suspended.Policy.Teaches";
        if (suspended?.CauseEventId != null) yield return "Execution.Suspended.CauseEventId";
    }

    // 1.0.1 전의 소스 빌드는 다른 새 값 없이 Serves만 있는 일을 스키마 2로 저장했다. 그 저장은 읽고, 다시 저장할 때 3으로 올린다.
    private bool WrongVersion() => Version switch
    {
        AutonomySchema => !HasAutonomy,
        Schema => Newer().Any(path => path is not (CurrentServes or SuspendedServes)),
        1 => HasAutonomy,
        _ => true
    };

    public void Validate(string game, string npcId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(game);
        ArgumentException.ThrowIfNullOrWhiteSpace(npcId);
        if (WrongVersion() || Game != game || Execution == null || Execution.NpcId != npcId ||
            (Version == 1 ? Recollections != null || LastSpokeAt != null : Recollections == null || Preferences == null) ||
            LastSpokeAt < 0 || LastSpokeAt > Execution.Tick ||
            Journal == null || Emotions == null || Trust == null ||
            Execution.Version >= long.MaxValue - 1 || Execution.Tick != Journal.Tick || Emotions.Tick != Journal.Tick ||
            Emotions.LastId > Journal.LastId || Trust.Links.Values.Any(t => t.LastEventId > Journal.LastId) ||
            Journal.History.Any(e => e.Event.ObserverId != npcId) ||
            Preferences != null && Preferences.Keys.Any(string.IsNullOrWhiteSpace))
            throw new InvalidDataException("Invalid NPC snapshot, owner, clock or event sequence.");
        Execution.Validate();
        if (Needs != null) NpcAgent.ValidateNeeds(Needs, Execution.Tick);
        if (CurrentGoal is { } goal && (goal.FormedAt < 0 || goal.FormedAt > Execution.Tick ||
            Needs?.Any(n => n.Id == goal.Need && n.Pressing) != true))
            throw new InvalidDataException("Goal without a pressing need.");
        if (HandledEvents != null && (HandledEvents.Distinct().Count() != HandledEvents.Count ||
            HandledEvents.Any(id => !Journal.History.Any(row => row.Event.Id == id && !NpcAgent.IsFeedback(row.Event)))))
            throw new InvalidDataException("Handled event missing from the journal.");
        if (Bonds != null) NpcAgent.ValidateBonds(this);
        if (Lessons != null) NpcAgent.ValidateLessons(Lessons, Execution.Tick);
        if (UsedMotives != null) NpcAgent.ValidateUsedMotives(this);
        if (WrongCause(Execution.Current) || WrongCause(Execution.Suspended) ||
            Execution.Current?.CauseEventId is { } shared && shared == Execution.Suspended?.CauseEventId)
            throw new InvalidDataException("Attempt without its own open cause.");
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

    // 진행 중인 개입의 원인은 이미 나선 사건이고, 아직 열려 있으며, 잊기 전에 기한이 끝나야 한다.
    private bool WrongCause(Activity? job) => job?.CauseEventId is { } id &&
        (HandledEvents?.Contains(id) != true || job.GoalUntil is not { } until ||
         Journal.History.First(row => row.Event.Id == id) is var row &&
         (row.ResolvedBy != null || row.Event.Perception == PerceptionType.Hearsay || row.Event.Expired(until - 1)));

    private static bool WrongTarget(Activity? job) =>
        job is { Command: CommandResult.Accepted } && job.Order.TargetId != job.TargetId;
}

public sealed record EmotionChange(string Kind, int Delta, int DecayPerTick);
