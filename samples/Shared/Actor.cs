using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Nodes;
using Npc.Decision;
using Npc.Emotion;
using Npc.Memory;
using Npc.Relationship;

namespace Samples.Shared;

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
        if (journal.History.Any(x => x.Event.ObserverId != null && x.Event.ObserverId != id))
            throw new ArgumentException("Memory belongs to another observer.");
        var events = journal.History.ToDictionary(x => x.Event.Id, x => x.Event);
        if (journal.History.Any(row => row.Resolution is { } proof && !proof.Expired(journal.Tick)
                && !events.ContainsKey(proof.Id)))
            throw new ArgumentException("Missing reconciliation event.");
        if (trust.Links.Any(link => events.TryGetValue(link.Value.LastEventId, out var known)
                && known.SubjectId != link.Key)
            || emotions.Active.Any(f => f.SourceEventId is long source && events.TryGetValue(source, out var known)
                && known.SubjectId != f.SubjectId))
            throw new ArgumentException("Evidence belongs to another subject.");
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
        if (e.Id <= Journal.LastId || e.Perspective(Id) is not { } role) return this;
        if (e.Resolves is long link && (link <= 0 || link >= e.Id || e.SourceEventId is long from && from != link))
            throw new ArgumentException("Invalid event reference.");

        // 처음 들은 화해나 이미 사라진 원인의 후속 소식은 사실만 기록한다.
        var cause = e.Resolves is long prior ? Journal.History.FirstOrDefault(x => x.Event.Id == prior) : null;
        bool known = cause != null && !cause.Event.Expired(e.Tick);

        var r = interpret(e);
        if (e.Resolves != null && !known) r = r with { TrustDelta = 0, Emotion = null };
        var journal = Journal.Record(new(e.Id, e.Tick, e.SubjectId, e.Kind,
            r.Importance, r.Lifetime, r.Pinned, e.TargetId, Id, role, e.LocationId, e.SourceEventId ?? e.Resolves),
            known ? e.Resolves : null);
        var trust = r.TrustDelta == 0 ? Trust : Trust.Apply(e.SubjectId, e.Id, r.TrustDelta);
        var emotions = r.Emotion is { } feeling
            ? Emotions.Apply(e.Id, e.Tick, e.SubjectId, feeling.Kind, feeling.Delta, feeling.DecayPerTick)
            : Emotions.AdvanceTo(e.Tick);
        return new(Id, journal, trust, emotions);
    }

    public Memory[] Recall(string subjectId, string kind) => Journal.Recall(subjectId, kind, perception: PerceptionType.Direct)
        .Select(e => new Memory(FormattableString.Invariant($"E{e.Id}"), e.Kind, e.SubjectId)).ToArray();

    private sealed record SaveData(int Version, Actor State);
    private static readonly JsonSerializerOptions Options = new()
    {
        RespectRequiredConstructorParameters = true,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public string Save() => JsonSerializer.Serialize(new SaveData(1, this), Options);

    public static Actor Load(string json)
    {
        // 0.2의 단순 링크는 실제로 남아 있는 두 사건을 대조할 수 있을 때만 복원한다.
        var root = JsonNode.Parse(json, documentOptions: new() { AllowDuplicateProperties = false });
        if (root?["State"]?["Journal"]?["History"] is JsonArray rows && rows.Count > 0
            && rows.All(r => r?["Event"] is JsonObject e && !e.ContainsKey("ObserverId")
                && !r.AsObject().ContainsKey("Resolution")))
        {
            var index = rows.ToDictionary(r => r!["Event"]!["Id"]!.GetValue<long>());
            foreach (var row in rows)
                row!["Event"]!["ObserverId"] = root["State"]!["Id"]!.DeepClone();
            foreach (var row in rows)
            {
                if (row!["ResolvedBy"] is not { } value) continue;
                if (!index.TryGetValue(value.GetValue<long>(), out var other)
                    || row["Event"]!["Kind"]!.GetValue<string>() != "left"
                    || other!["Event"]!["Kind"]!.GetValue<string>() != "reconciled")
                    throw new InvalidDataException("Cannot verify legacy resolution.");
                other["Resolves"] = row["Event"]!["Id"]!.DeepClone();
                other["Event"]!["SourceEventId"] = other["Resolves"]!.DeepClone();
                row["Resolution"] = other["Event"]!.DeepClone();
            }
        }
        var data = root.Deserialize<SaveData>(Options);
        if (data is not { Version: 1, State: { } actor })
            throw new InvalidDataException("Unsupported or empty actor save.");
        foreach (var row in actor.Journal.History)
            if (row.Resolution is { } proof && (row.Event.Kind != "left" || proof.Kind != "reconciled"))
                throw new ArgumentException("Invalid sample resolution.");
        return actor;
    }
}
