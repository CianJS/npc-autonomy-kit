using System.Text.Json;
using System.Text.Json.Serialization;
using Npc.Decision;
using Npc.Emotion;
using Npc.Memory;
using Npc.Relationship;

namespace Samples.Shared;

// 게임이 실제로 일어난 사건에 순번을 부여하고, 관찰자와 전달받은 사람을 결정한다.
public sealed record WorldEvent(long Id, long Tick, string Kind, string SubjectId,
    IReadOnlyList<string> Witnesses, long? Resolves = null);

public sealed record Impulse(string Kind, int Delta, int DecayPerTick);
public sealed record Reaction(int Importance, int TrustDelta = 0, Impulse? Emotion = null,
    long? Lifetime = null, bool Pinned = false);

/// <summary>세 모듈을 조합한 예제. 한 사건의 변경이 모두 성공해야 새 상태를 반환한다.</summary>
public sealed class Actor
{
    public string Id { get; }
    public MemoryJournal Journal { get; }
    public TrustMap Trust { get; }
    public EmotionState Emotions { get; }

    public Actor(string id, int initialTrust = 50, int capacity = 64)
        : this(id, new(capacity), new(initialTrust), new()) { }

    [JsonConstructor]
    public Actor(string id, MemoryJournal journal, TrustMap trust, EmotionState emotions)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(journal);
        ArgumentNullException.ThrowIfNull(trust);
        ArgumentNullException.ThrowIfNull(emotions);
        if (journal.Tick != emotions.Tick || journal.LastId < emotions.LastId
            || trust.Links.Values.Any(link => link.LastEventId > journal.LastId))
            throw new ArgumentException("Inconsistent actor state.");
        (Id, Journal, Trust, Emotions) = (id, journal, trust, emotions);
    }

    public Actor AdvanceTo(long tick) => tick == Journal.Tick ? this
        : new(Id, Journal.AdvanceTo(tick), Trust, Emotions.AdvanceTo(tick));

    public Actor Observe(WorldEvent e, Func<WorldEvent, Reaction> interpret)
    {
        ArgumentNullException.ThrowIfNull(e);
        ArgumentNullException.ThrowIfNull(interpret);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(e.Id);
        if (e.Id <= Journal.LastId || !e.Witnesses.Contains(Id, StringComparer.Ordinal)) return this;

        var r = interpret(e);
        var journal = Journal.Record(new(e.Id, e.Tick, e.SubjectId, e.Kind,
            r.Importance, r.Lifetime, r.Pinned), e.Resolves);
        var trust = r.TrustDelta == 0 ? Trust : Trust.Apply(e.SubjectId, e.Id, r.TrustDelta);
        var emotions = r.Emotion is { } feeling
            ? Emotions.Apply(e.Id, e.Tick, e.SubjectId, feeling.Kind, feeling.Delta, feeling.DecayPerTick)
            : Emotions.AdvanceTo(e.Tick);
        return new(Id, journal, trust, emotions);
    }

    public Memory[] Recall(string subjectId, string kind) => Journal.Recall(subjectId, kind)
        .Select(e => new Memory(FormattableString.Invariant($"E{e.Id}"), e.Kind, e.SubjectId)).ToArray();

    private sealed record SaveData(int Version, Actor State);
    private static readonly JsonSerializerOptions Options = new()
    {
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public string Save() => JsonSerializer.Serialize(new SaveData(1, this), Options);

    public static Actor Load(string json) => JsonSerializer.Deserialize<SaveData>(json, Options) is
        { Version: 1, State: { } actor } ? actor : throw new InvalidDataException("Unsupported or empty actor save.");
}
