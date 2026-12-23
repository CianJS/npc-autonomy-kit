using System.Collections.ObjectModel;

namespace Npc.Autonomy;

public enum InvitationStatus { Invited, Accepted, Declined, Reconsidering, Reconfirmed }

public sealed record SharedActivity(long Id, string ActionId, string Organizer, long StartsAt, long Until,
    IReadOnlyDictionary<string, InvitationStatus> Guests)
{
    public bool Includes(string actor) => Organizer == actor || Guests.TryGetValue(actor, out var status)
        && status is InvitationStatus.Accepted or InvitationStatus.Reconsidering or InvitationStatus.Reconfirmed;
}

public sealed record SharedAgendaSnapshot(long Tick, long LastId, IReadOnlyList<SharedActivity> Activities);

/// <summary>한 세계의 동행 약속. 제안자는 먼저 시간을 비우고, 초대받은 사람은 수락한 뒤에만 합류한다.</summary>
public sealed class SharedAgenda
{
    private readonly SortedDictionary<long, SharedActivity> _active = new();
    private long _nextEnd = long.MaxValue;

    public SharedAgenda(long tick = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(tick);
        Tick = tick;
    }

    public long Tick { get; private set; }
    public long LastId { get; private set; }
    public SharedActivity? Find(long id) => _active.TryGetValue(id, out var item) ? item : null;

    /// <summary>새 일정과 겹치는 확정 예약 중 순번이 가장 작은 것을 돌려준다. 미응답 초대는 제외한다.</summary>
    public SharedActivity? FindConflict(string actor, long startsAt, long until)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actor);
        ArgumentOutOfRangeException.ThrowIfNegative(startsAt);
        if (until <= startsAt) throw new ArgumentOutOfRangeException(nameof(until));
        foreach (var item in _active.Values)
            if (item.StartsAt < until && startsAt < item.Until && item.Includes(actor)) return item;
        return null;
    }

    /// <summary>같은 활동이라도 새 약속에는 증가하는 양의 순번을 준다. 종료한 약속의 재전송은 무시한다.</summary>
    public bool TryInvite(long id, string actionId, string organizer, long startsAt, long until, params string[] guests)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actionId);
        ArgumentException.ThrowIfNullOrWhiteSpace(organizer);
        ArgumentNullException.ThrowIfNull(guests);
        if (id <= LastId || startsAt < Tick || until <= startsAt || guests.Length == 0 ||
            FindConflict(organizer, startsAt, until) != null) return false;
        var replies = new Dictionary<string, InvitationStatus>(StringComparer.Ordinal);
        foreach (var guest in guests)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(guest);
            if (guest == organizer || !replies.TryAdd(guest, InvitationStatus.Invited)) return false;
        }
        var item = new SharedActivity(id, actionId, organizer, startsAt, until,
            new ReadOnlyDictionary<string, InvitationStatus>(replies));
        Add(item);
        LastId = id;
        return true;
    }

    public bool TryRespond(long id, string guest, bool accept) =>
        Change(id, guest, InvitationStatus.Invited, accept ? InvitationStatus.Accepted : InvitationStatus.Declined);

    /// <summary>일정 변경을 재고해 달라는 제안은 한 번만 한다. 응답 전에는 기존 자리를 보존한다.</summary>
    public bool TryRequestChange(long id, string guest) =>
        Change(id, guest, InvitationStatus.Accepted, InvitationStatus.Reconsidering);

    public bool TryReconfirm(long id, string guest, bool keep) =>
        Change(id, guest, InvitationStatus.Reconsidering, keep ? InvitationStatus.Reconfirmed : InvitationStatus.Declined);

    public bool TryWithdraw(long id, string guest) =>
        Find(id) is { } item && item.Organizer != guest && item.Includes(guest)
        && Change(id, guest, item.Guests[guest], InvitationStatus.Declined);

    public bool TryCancel(long id) => _active.Remove(id);

    /// <summary>실제 참여와 활동 결과를 게임이 검증한다. true일 때 한 번만 효과를 반영한다.</summary>
    public bool TryComplete(long id, Func<SharedActivity, bool> valid)
    {
        ArgumentNullException.ThrowIfNull(valid);
        if (Find(id) is not { } item || Tick < item.StartsAt ||
            item.Guests.Values.Contains(InvitationStatus.Reconsidering) ||
            !item.Guests.Values.Any(s => s is InvitationStatus.Accepted or InvitationStatus.Reconfirmed)) return false;
        return valid(item) && ReferenceEquals(Find(id), item) && _active.Remove(id);
    }

    public void AdvanceTo(long tick)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(tick, Tick);
        Tick = tick;
        if (tick < _nextEnd) return;
        _nextEnd = long.MaxValue;
        foreach (var item in _active.Values.ToArray())
        {
            if (item.Until <= tick) _active.Remove(item.Id);
            else _nextEnd = Math.Min(_nextEnd, item.Until);
        }
    }

    public SharedAgendaSnapshot Capture() => new(Tick, LastId, _active.Values.ToArray());

    public static SharedAgenda Restore(SharedAgendaSnapshot saved)
    {
        ArgumentNullException.ThrowIfNull(saved);
        if (saved.Tick < 0 || saved.LastId < 0 || saved.Activities == null)
            throw new InvalidDataException("Invalid agenda.");
        var agenda = new SharedAgenda(saved.Tick) { LastId = saved.LastId };
        foreach (var item in saved.Activities)
        {
            if (item == null || item.Id <= 0 || item.Id > saved.LastId || agenda.Find(item.Id) != null ||
                string.IsNullOrWhiteSpace(item.ActionId) || string.IsNullOrWhiteSpace(item.Organizer) ||
                item.StartsAt < 0 || item.Until <= item.StartsAt || item.Until <= saved.Tick ||
                item.Guests == null || item.Guests.Count == 0 ||
                agenda.FindConflict(item.Organizer, item.StartsAt, item.Until) != null)
                throw new InvalidDataException("Invalid shared activity.");
            var replies = new Dictionary<string, InvitationStatus>(StringComparer.Ordinal);
            foreach (var pair in item.Guests)
            {
                if (string.IsNullOrWhiteSpace(pair.Key) || pair.Key == item.Organizer ||
                    !Enum.IsDefined(pair.Value) || !replies.TryAdd(pair.Key, pair.Value) ||
                    item.Includes(pair.Key) && agenda.FindConflict(pair.Key, item.StartsAt, item.Until) != null)
                    throw new InvalidDataException("Invalid invitation or overlapping reservation.");
            }
            agenda.Add(item with { Guests = new ReadOnlyDictionary<string, InvitationStatus>(replies) });
        }
        return agenda;
    }

    private void Add(SharedActivity item)
    {
        _active.Add(item.Id, item);
        _nextEnd = Math.Min(_nextEnd, item.Until);
    }

    private bool Change(long id, string guest, InvitationStatus from, InvitationStatus to)
    {
        if (Find(id) is not { } item || !item.Guests.TryGetValue(guest, out var current) || current != from ||
            to == InvitationStatus.Accepted && FindConflict(guest, item.StartsAt, item.Until) != null) return false;
        var replies = new Dictionary<string, InvitationStatus>(item.Guests, StringComparer.Ordinal) { [guest] = to };
        _active[id] = item with { Guests = new ReadOnlyDictionary<string, InvitationStatus>(replies) };
        return true;
    }
}
