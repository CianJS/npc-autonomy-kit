using Npc.Execution;
using Npc.Memory;

namespace Npc.Autonomy;

/// <summary>관찰한 일이 이 NPC에게 갖는 의미. None이면 아무것도 바뀌지 않는다.</summary>
public enum DeedEffect { None, Kept, Broken, Repaired }

/// <summary>상대가 맡고도 끝내지 않은 일. 상대가 같은 행동을 같은 대상에 끝낸 증거로만 닫힌다. Cost는 그때 잃은 신뢰다.</summary>
public sealed record Conflict(long EventId, string ActionId, string? TargetId, int Cost);

/// <summary>한 상대와의 이력. LastDeed는 마지막으로 반영한 Deed.Version이며, 그보다 오래된 증거는 다시 쓰지 않는다.</summary>
public sealed record Bond(string PartnerId, long LastDeed, IReadOnlyList<Conflict> Open);

public sealed partial class NpcAgent
{
    private const string BrokenDeed = "npc.deed.broken";

    /// <summary>행동의 결과를 관찰한 상대별 이력. 신뢰의 크기는 Trust에 있다.</summary>
    public IReadOnlyList<Bond> Bonds { get; private set; } = Array.Empty<Bond>();

    /// <summary>이 NPC가 가장 최근에 끝낸 일. 결과를 알게 된 NPC의 ObserveDeed에 넘긴다.</summary>
    public Deed? LastDeed => _runner.LastDeed;

    /// <summary>
    /// 다른 NPC가 끝낸 일을 알게 되었을 때 호출한다. 내가 부탁한 일을 끝냈으면 신뢰가 importance만큼 오르고, 맡고도 끝내지 않았으면
    /// 그만큼 내려가며 다툼이 열린다. 어긴 일을 뒤에 실제로 끝낸 증거는 가장 오래된 다툼 하나를 닫고 잃었던 신뢰를 되돌린다.
    /// 상대의 책임이 아닌 취소는 넘기지 않는다. 같은 상대의 증거는 끝난 순서대로 넘긴다.
    /// </summary>
    public DeedEffect ObserveDeed(long eventId, Deed deed, int importance)
    {
        EnsureAlive();
        ArgumentNullException.ThrowIfNull(deed);
        if (importance is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(importance));
        if (deed.Tick > Tick) throw new ArgumentException("A deed cannot be observed before it ended.", nameof(deed));
        var bond = FindBond(deed.ActorId);
        if (deed.ActorId == Id || eventId > 0 && eventId <= Journal.LastId || deed.Version <= bond?.LastDeed) return DeedEffect.None;

        bool mine = deed.RequesterId == Id;
        bool done = deed.Status == EndStatus.Completed;
        // 제삼자의 부탁으로 한 일은 나에게 한 만회로 보지 않는다.
        var settled = done && (mine || deed.RequesterId == null)
            ? bond?.Open.FirstOrDefault(c => c.ActionId == deed.ActionId && c.TargetId == deed.TargetId) : null;
        if (settled == null && !mine) return DeedEffect.None;

        var effect = settled != null ? DeedEffect.Repaired : done ? DeedEffect.Kept : DeedEffect.Broken;
        var kind = effect == DeedEffect.Broken ? BrokenDeed : effect == DeedEffect.Kept ? "npc.deed.kept" : "npc.deed.repaired";
        int before = Trust.Get(deed.ActorId);
        // 어긴 사건이 일지에서 밀려났어도 다툼은 Bonds에 남아 있다.
        long? source = settled != null && Journal.History.Any(row => row.Event.Id == settled.EventId) ? settled.EventId : null;
        Apply(new Experience(eventId, Tick, deed.ActorId, kind, importance, TargetId: Id),
            settled?.Cost ?? (done ? importance : -importance), null, source);

        var open = (bond?.Open ?? Array.Empty<Conflict>()).Where(c => c != settled);
        if (effect == DeedEffect.Broken)
            open = open.Append(new(eventId, deed.ActionId, deed.TargetId, before - Trust.Get(deed.ActorId)));
        Bonds = CopyBonds(Bonds.Where(b => b != bond).Append(new(deed.ActorId, deed.Version, open.ToArray())));
        return effect;
    }

    private Bond? FindBond(string? partnerId)
    {
        foreach (var bond in Bonds)
            if (bond.PartnerId == partnerId) return bond;
        return null;
    }

    private Conflict? ConflictWith(string? partnerId) => FindBond(partnerId)?.Open.FirstOrDefault();

    private bool IsConflict(long eventId) => Bonds.Any(b => b.Open.Any(c => c.EventId == eventId));

    // 부탁받은 일은 부탁한 상대와의 다툼만 따진다. 그 밖의 명령에는 사적인 감정을 섞지 않는다.
    private string? PartnerOf(Opportunity option, bool ordered, string? asked = null) => !ordered ? option.Partner
        : (asked ?? Execution.Pending?.RequesterId) is { } requester && ConflictWith(requester) != null ? requester : null;

    private static IReadOnlyList<Bond> CopyBonds(IEnumerable<Bond> source) => Array.AsReadOnly(source
        .Select(b => b with { Open = Array.AsReadOnly(b.Open.ToArray()) }).OrderBy(b => b.PartnerId, StringComparer.Ordinal).ToArray());

    internal static void ValidateBonds(AgentSnapshot data)
    {
        var partners = new HashSet<string>(StringComparer.Ordinal);
        var events = new HashSet<long>();
        foreach (var bond in data.Bonds!)
        {
            if (bond == null || string.IsNullOrWhiteSpace(bond.PartnerId) || bond.PartnerId == data.Execution.NpcId ||
                !partners.Add(bond.PartnerId) || bond.LastDeed < 1 || bond.Open == null)
                throw new InvalidDataException("Invalid bond.");
            long previous = 0;
            foreach (var conflict in bond.Open)
            {
                if (conflict == null || conflict.EventId <= previous || conflict.Cost is < 0 or > 100 || !events.Add(conflict.EventId) ||
                    string.IsNullOrWhiteSpace(conflict.ActionId) || conflict.TargetId != null && string.IsNullOrWhiteSpace(conflict.TargetId) ||
                    !data.Trust.Links.TryGetValue(bond.PartnerId, out var trust) || trust.LastEventId < conflict.EventId ||
                    data.Journal.History.Any(row => row.Event.Id == conflict.EventId &&
                        (row.ResolvedBy != null || row.Event.Kind != BrokenDeed || row.Event.SubjectId != bond.PartnerId)))
                    throw new InvalidDataException("Conflict without its own open event.");
                previous = conflict.EventId;
            }
        }
    }
}
