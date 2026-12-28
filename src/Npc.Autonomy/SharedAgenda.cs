using System.Collections.ObjectModel;

namespace Npc.Autonomy;

/// <summary>JoinRequested는 합류를 청하고 주인의 답을 기다린다. Declined는 거절했거나 거절당했거나 빠진 사람이며 다시 초대하거나 청할 수 있다.</summary>
public enum InvitationStatus { Invited, Accepted, Declined, Reconsidering, Reconfirmed, JoinRequested }

public sealed record SharedActivity(long Id, string ActionId, string Organizer, long StartsAt, long Until,
    IReadOnlyDictionary<string, InvitationStatus> Guests)
{
    /// <summary>동행이 없어도 주인 혼자 마칠 수 있는 자기 일정이다. false면 함께해야 하는 약속이다.</summary>
    public bool GuestsOptional { get; init; }

    /// <summary>주인이 다른 일을 마다하고 이 일정을 이미 한 번 지켰다.</summary>
    public bool Insisted { get; init; }

    /// <summary>주인이 이 사람의 부탁을 들어주려고 비운 시간이다. PromiseBook이 적는다. 스스로 세운 일정이면 없다.</summary>
#if !NETSTANDARD2_1
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
#endif
    public string? PromisedTo { get; init; }

    /// <summary>부탁받은 일의 대상. 같은 행동을 다른 대상에 해 주기로 한 약속과 구별한다.</summary>
#if !NETSTANDARD2_1
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
#endif
    public string? TargetId { get; init; }

    public bool Includes(string actor) => Organizer == actor || Guests.TryGetValue(actor, out var status)
        && status is InvitationStatus.Accepted or InvitationStatus.Reconsidering or InvitationStatus.Reconfirmed;
}

public sealed record SharedAgendaSnapshot(long Tick, long LastId, IReadOnlyList<SharedActivity> Activities);

/// <summary>한 세계의 일정과 동행 약속. 주인은 먼저 시간을 비우고, 다른 사람은 주인과 본인이 모두 동의한 뒤에만 합류한다.</summary>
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

    /// <summary>새 일정과 겹치는 확정 예약 중 순번이 가장 작은 것을 돌려준다. 답을 기다리는 초대와 합류 요청은 제외한다.</summary>
    public SharedActivity? FindConflict(string actor, long startsAt, long until)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actor);
        ArgumentOutOfRangeException.ThrowIfNegative(startsAt);
        if (until <= startsAt) throw new ArgumentOutOfRangeException(nameof(until));
        foreach (var item in _active.Values)
            if (item.StartsAt < until && startsAt < item.Until && item.Includes(actor)) return item;
        return null;
    }

    /// <summary>주인 혼자서도 마칠 수 있는 자기 일정을 세운다. 순번과 예약 규칙은 TryInvite와 같다.</summary>
    public bool TryPlan(long id, string actionId, string organizer, long startsAt, long until) =>
        Create(id, actionId, organizer, startsAt, until, [], guestsOptional: true);

    /// <summary>함께해야 마칠 수 있는 약속을 만든다. 같은 활동이라도 새 약속에는 증가하는 양의 순번을 준다. 종료한 약속의 재전송은 무시한다.</summary>
    public bool TryInvite(long id, string actionId, string organizer, long startsAt, long until, params string[] guests) =>
        Create(id, actionId, organizer, startsAt, until, guests, guestsOptional: false);

    // 두 사람이 모두 동의한 약속만 PromiseBook이 적는다. 부탁한 사람의 시간은 묶지 않는다.
    internal bool TryPromise(long id, JobOffer offer, long startsAt, long until) =>
        Create(id, offer.ActionId, offer.Worker, startsAt, until, [], guestsOptional: true, offer.Requester, offer.TargetId);

    private bool Create(long id, string actionId, string organizer, long startsAt, long until, string[] guests, bool guestsOptional,
        string? promisedTo = null, string? targetId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actionId);
        ArgumentException.ThrowIfNullOrWhiteSpace(organizer);
        ArgumentNullException.ThrowIfNull(guests);
        if (id <= LastId || startsAt < Tick || until <= startsAt || guests.Length == 0 && !guestsOptional ||
            FindConflict(organizer, startsAt, until) != null) return false;
        var replies = new Dictionary<string, InvitationStatus>(StringComparer.Ordinal);
        foreach (var guest in guests)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(guest);
            if (guest == organizer || !replies.TryAdd(guest, InvitationStatus.Invited)) return false;
        }
        var item = new SharedActivity(id, actionId, organizer, startsAt, until,
            new ReadOnlyDictionary<string, InvitationStatus>(replies)) { GuestsOptional = guestsOptional, PromisedTo = promisedTo, TargetId = targetId };
        Add(item);
        LastId = id;
        return true;
    }

    /// <summary>주인이 이미 있는 일정에 한 명을 더 초대한다. 합류를 청해 둔 사람에게는 TryAnswerJoin으로 답한다.</summary>
    public bool TryInviteGuest(long id, string organizer, string guest)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(guest);
        return Find(id)?.Organizer == organizer && Change(id, guest, InvitationStatus.Declined, InvitationStatus.Invited);
    }

    public bool TryRespond(long id, string guest, bool accept) =>
        Change(id, guest, InvitationStatus.Invited, accept ? InvitationStatus.Accepted : InvitationStatus.Declined);

    /// <summary>일정 변경을 재고해 달라는 제안은 수락할 때마다 한 번만 한다. 응답 전에는 기존 자리를 보존한다.</summary>
    public bool TryRequestChange(long id, string guest) =>
        Change(id, guest, InvitationStatus.Accepted, InvitationStatus.Reconsidering);

    public bool TryReconfirm(long id, string guest, bool keep) =>
        Change(id, guest, InvitationStatus.Reconsidering, keep ? InvitationStatus.Reconfirmed : InvitationStatus.Declined);

    /// <summary>초대받지 않은 사람이 합류를 청한다. 주인이 답하기 전에는 동행이 아니고 시간도 묶이지 않는다.</summary>
    public bool TryRequestJoin(long id, string guest)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(guest);
        return Change(id, guest, InvitationStatus.Declined, InvitationStatus.JoinRequested);
    }

    /// <summary>합류 요청에는 주인만 답한다. 청한 사람에게 겹치는 예약이 있으면 받아들일 수 없고 요청은 그대로 남는다.</summary>
    public bool TryAnswerJoin(long id, string organizer, string guest, bool accept) =>
        Find(id)?.Organizer == organizer
        && Change(id, guest, InvitationStatus.JoinRequested, accept ? InvitationStatus.Accepted : InvitationStatus.Declined);

    /// <summary>동행이 빠지거나, 합류를 청한 사람이 요청을 거둔다.</summary>
    public bool TryWithdraw(long id, string guest) =>
        Find(id) is { } item && item.Guests.TryGetValue(guest, out var status)
        && status is not (InvitationStatus.Invited or InvitationStatus.Declined)
        && Change(id, guest, status, InvitationStatus.Declined);

    /// <summary>주인이 다른 일을 마다하고 이 일정을 지켰다고 적는다. 일정마다 한 번만 성공한다. 여러 번 불리는 Evaluate 안에서 부르지 않는다.</summary>
    public bool TryMarkInsisted(long id, string organizer)
    {
        if (Find(id) is not { Insisted: false } item || item.Organizer != organizer) return false;
        _active[id] = item with { Insisted = true };
        return true;
    }

    public bool TryCancel(long id) => _active.Remove(id);

    /// <summary>
    /// 시작한 일정을 마친다. 약속에는 수락한 손님이 있고 재확인을 기다리는 손님이 없어야 한다.
    /// 실제 참여와 활동 결과를 게임이 검증한다. true일 때 한 번만 효과를 반영한다.
    /// </summary>
    public bool TryComplete(long id, Func<SharedActivity, bool> valid)
    {
        ArgumentNullException.ThrowIfNull(valid);
        // 부탁을 위해 비운 시간은 일을 했다는 증거가 아니다. PromiseBook이 실제로 시작할 때 거둔다.
        if (Find(id) is not { PromisedTo: null } item || Tick < item.StartsAt || !item.GuestsOptional &&
            (item.Guests.Values.Contains(InvitationStatus.Reconsidering) ||
            !item.Guests.Values.Any(s => s is InvitationStatus.Accepted or InvitationStatus.Reconfirmed))) return false;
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
                item.Guests == null || item.Guests.Count == 0 && !item.GuestsOptional ||
                item.PromisedTo != null && (string.IsNullOrWhiteSpace(item.PromisedTo) || item.PromisedTo == item.Organizer || !item.GuestsOptional || item.Guests.Count != 0) ||
                item.TargetId != null && (string.IsNullOrWhiteSpace(item.TargetId) || item.PromisedTo == null) ||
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

    // 명단에 없는 사람은 Declined와 같다. 새로 초대하거나 청할 수 있다.
    private bool Change(long id, string guest, InvitationStatus from, InvitationStatus to)
    {
        if (Find(id) is not { PromisedTo: null } item || item.Organizer == guest ||
            item.Guests.GetValueOrDefault(guest, InvitationStatus.Declined) != from ||
            to == InvitationStatus.Accepted && FindConflict(guest, item.StartsAt, item.Until) != null) return false;
        var replies = new Dictionary<string, InvitationStatus>(item.Guests, StringComparer.Ordinal) { [guest] = to };
        _active[id] = item with { Guests = new ReadOnlyDictionary<string, InvitationStatus>(replies) };
        return true;
    }
}
