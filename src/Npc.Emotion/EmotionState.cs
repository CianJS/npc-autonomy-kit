#if !NETSTANDARD2_1
using System.Text.Json.Serialization;
#endif

namespace Npc.Emotion;

public sealed record Feeling(string SubjectId, string Kind, int Intensity, int DecayPerTick, long? SourceEventId = null);

/// <summary>한 NPC의 대상별 감정. 게임이 넘긴 시간을 사용하며 감정이 사라져도 처리 순번은 유지한다.</summary>
public sealed class EmotionState
{
    public long Tick { get; }
    public long LastId { get; }
    public IReadOnlyList<Feeling> Active { get; }

#if NETSTANDARD2_1
    internal bool MissingActive { get; }

    public EmotionState(long tick = 0, long lastId = 0, IReadOnlyList<Feeling>? active = null)
    {
        MissingActive = active == null;
        active ??= Array.Empty<Feeling>();
#else
    public EmotionState() : this(0, 0, []) { }

    [JsonConstructor]
    public EmotionState(long tick, long lastId, IReadOnlyList<Feeling> active)
    {
#endif
        ArgumentOutOfRangeException.ThrowIfNegative(tick);
        ArgumentOutOfRangeException.ThrowIfNegative(lastId);
        ArgumentNullException.ThrowIfNull(active);
        Tick = tick;
        LastId = lastId;
        if (active.Count == 0)
        {
            Active = Array.Empty<Feeling>();
            return;
        }
        var keys = new HashSet<(string, string)>();
        foreach (var f in active)
        {
            ArgumentNullException.ThrowIfNull(f);
            Validate(f.SubjectId, f.Kind, f.DecayPerTick);
            if (lastId == 0 || f.SourceEventId is <= 0 || f.SourceEventId > lastId
                || f.Intensity is < 1 or > 100 || !keys.Add((f.SubjectId, f.Kind)))
                throw new ArgumentException("Invalid or duplicate feeling.", nameof(active));
        }
        Active = Array.AsReadOnly(active.ToArray());
    }

    public int Get(string subjectId, string kind) =>
        Active.FirstOrDefault(f => f.SubjectId == subjectId && f.Kind == kind)?.Intensity ?? 0;

    public EmotionState AdvanceTo(long tick)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(tick, Tick);
        if (tick == Tick) return this;
        if (Active.Count == 0) return new(tick, LastId, Active);
        // 최대 강도는 100이고 매 틱 최소 1이 감소한다. 큰 시간 점프도 곱셈 전에 제한한다.
        int elapsed = (int)Math.Min(100, tick - Tick);
        var remaining = Active.Select(f => f with { Intensity = f.Intensity - elapsed * f.DecayPerTick })
            .Where(f => f.Intensity > 0).ToArray();
        return new(tick, LastId, remaining);
    }

    /// <summary>한 사건으로 한 감정을 갱신한다. 음수 변화도 허용하며 최신 감쇠율을 적용한다.</summary>
    public EmotionState Apply(long eventId, long tick, string subjectId, string kind, int delta, int decayPerTick)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(eventId);
        Validate(subjectId, kind, decayPerTick);
        if (eventId <= LastId) return this;
        var now = AdvanceTo(tick);
        int intensity = (int)Math.Clamp((long)now.Get(subjectId, kind) + delta, 0, 100);
        var next = now.Active.Where(f => f.SubjectId != subjectId || f.Kind != kind).ToList();
        var source = delta > 0 ? eventId : now.Active.FirstOrDefault(f =>
            f.SubjectId == subjectId && f.Kind == kind)?.SourceEventId;
        if (intensity > 0) next.Add(new(subjectId, kind, intensity, decayPerTick, source));
        return new(tick, eventId, next);
    }

    private static void Validate(string subjectId, string kind, int decay)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subjectId);
        ArgumentException.ThrowIfNullOrWhiteSpace(kind);
        if (decay is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(decay));
    }
}
