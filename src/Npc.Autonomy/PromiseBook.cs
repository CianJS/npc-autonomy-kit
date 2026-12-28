using Npc.Decision;
using Npc.Execution;

namespace Npc.Autonomy;

/// <summary>
/// 게임이 확정한 부탁 하나. 대화 메뉴나 해석기가 무엇을 골랐든 이 값만 읽으며 대사는 읽지 않는다.
/// Id는 부탁마다 커지는 양의 순번이고, 이미 쓴 순번은 다시 처리하지 않는다. TargetId가 없으면 대상 없는 일이다.
/// </summary>
public sealed record JobOffer(long Id, string Requester, string Worker, string ActionId, string? TargetId = null)
{
    /// <summary>해 주기를 바라는 시각. 없으면 지금이다.</summary>
    public long? StartsAt { get; init; }
    /// <summary>끝내야 하는 시각.</summary>
    public long? Until { get; init; }
    /// <summary>0~100. AgendaRequest.Urgency와 같다.</summary>
    public int Urgency { get; init; }

    internal bool SameJob(JobOffer other) => (Requester, Worker, ActionId, TargetId) == (other.Requester, other.Worker, other.ActionId, other.TargetId);

    internal void Validate()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(Requester);
        ArgumentException.ThrowIfNullOrWhiteSpace(Worker);
        ArgumentException.ThrowIfNullOrWhiteSpace(ActionId);
        if (TargetId != null) ArgumentException.ThrowIfNullOrWhiteSpace(TargetId);
        if (Id < 1 || Requester == Worker || StartsAt < 0 || Until <= (StartsAt ?? 0) || Urgency is < 0 or > 100)
            throw new ArgumentException("Invalid job offer.");
    }
}

/// <summary>Countered: Worker가 다른 시각을 제안했고 Requester의 답을 기다린다. Booked: 둘 다 동의해 시간을 비웠다. Running: 실제로 시작했다.</summary>
public enum DealStage { Countered, Booked, Running }

/// <summary>아직 끝나지 않은 부탁. StartsAt은 시작할 시각이고 Until 전에는 시작해야 한다.</summary>
public sealed record Deal(JobOffer Offer, DealStage Stage, long StartsAt, long Until)
{
    /// <summary>Booked일 때 SharedAgenda의 일정.</summary>
    public long? ActivityId { get; init; }
    /// <summary>Running일 때 Worker가 하는 일의 순번. 같은 이름의 다른 일과 구별한다.</summary>
    public long? OrderId { get; init; }
    /// <summary>마지막으로 시작하려 했을 때 Worker가 다른 부탁을 하고 있었다. 이대로 때를 넘기면 어긴 것이다.</summary>
    public bool Late { get; init; }
    /// <summary>같은 부탁에서 몇 번째로 내놓은 시각인지. 시각이 우연히 같아도 앞의 제안에 한 동의는 다시 쓰지 않는다.</summary>
    public int Proposal { get; init; } = 1;
}

/// <summary>
/// Started: 지금 시작했다. Booked: 약속했다. Countered: 다른 시각을 제안했으며 Agree 전에는 약속이 아니다. Declined: 거절했다.
/// Unavailable: 할 수 없다. Begin이면 약속은 남아 있어 다시 시도할 수 있다. Ignored: 순번, 사람, 때가 맞지 않아 아무것도 바꾸지 않았다.
/// </summary>
public enum OfferStatus { Started, Booked, Countered, Declined, Unavailable, Ignored }

/// <summary>Kept: 해냈다. Broken: Worker가 어겼다. Excused: 게임이나 Requester가 거두었거나, 만료됐거나, 할 수 없게 되었다.</summary>
public enum DealEnd { Kept, Broken, Excused }

/// <summary>끝난 부탁. Deed가 있을 때만 Requester의 ObserveDeed에 넘긴다. Excused이면 없으므로 누구의 신뢰도 바뀌지 않는다.</summary>
public sealed record DealResult(Deal Deal, DealEnd End, string Reason, Deed? Deed);

/// <summary>Speech를 SpeechFacts.Answer에 넣으면 이 결과를 말한다. Ended는 이 호출로 끝난 부탁이며 접은 다른 약속도 들어 있다.</summary>
public sealed record OfferReply(OfferStatus Status, string Reason, Deal? Deal, SpeechAnswer? Speech, IReadOnlyList<DealResult> Ended);

public sealed record PromiseBookSnapshot(long Tick, long LastId, IReadOnlyList<Deal> Deals);

/// <summary>
/// 선택 사항. 한 세계의 부탁과 약속. 부탁은 TryAnswer로 견주고 시간은 SharedAgenda에 비우며 결과는 Deed로 확인한다.
/// 스스로 시계를 돌리거나 일을 시작하지 않는다. 게임 스레드에서 쓰고 agenda와 Worker의 시각을 먼저 맞춘다.
/// </summary>
public sealed class PromiseBook
{
    private static readonly DealResult[] Nothing = Array.Empty<DealResult>();
    private readonly SharedAgenda _agenda;
    private readonly SortedDictionary<long, Deal> _deals = new();
    // 진행 중인 일을 실제로 시작한 객체. 따로 불러온 같은 ID의 NPC로 결과를 확인하지 않는다.
    private readonly Dictionary<long, NpcAgent> _workers = new();

    public PromiseBook(SharedAgenda agenda)
    {
        ArgumentNullException.ThrowIfNull(agenda);
        _agenda = agenda;
    }

    public long LastId { get; private set; }
    public IReadOnlyList<Deal> Deals => _deals.Values.ToArray();
    public Deal? Find(long id) => _deals.TryGetValue(id, out var deal) ? deal : null;

    /// <summary>지금 Begin을 부를 약속. 여럿이면 먼저 시작할 것이다.</summary>
    public Deal? Due(string worker) => _deals.Values.Where(d => d.Offer.Worker == worker && IsDue(d)).OrderBy(d => d.StartsAt).FirstOrDefault();

    /// <summary>
    /// 확정된 부탁을 Worker의 지금 규칙으로 견준다. options에는 부탁받은 일과, WeighRequest의 known처럼 하던 일과 일정의 후보를 함께 준다.
    /// 지금 할 일을 받아들이면 TryAnswer로 시작하고, 나중 일이면 시간을 비운다. 그때 다른 일이 있으면 가능한 시각을 제안하기만 한다.
    /// </summary>
    public OfferReply Offer(NpcAgent worker, JobOffer offer, IReadOnlyList<Opportunity> options, Func<Activity, bool> valid,
        RequestTuning? tuning = null, IReadOnlyDictionary<string, int>? facts = null)
    {
        ArgumentNullException.ThrowIfNull(offer);
        ArgumentNullException.ThrowIfNull(valid);
        offer.Validate();
        Check(worker, options);
        if (worker.Id != offer.Worker) throw new ArgumentException("The offer is for someone else.", nameof(worker));
        if (offer.Id <= LastId) return Ignored("duplicate");

        long now = _agenda.Tick;
        var order = Match(offer, options, out var reason);
        if (order != null)
            reason = offer.StartsAt < now || order.Goal.Until <= Math.Max(now, order.Goal.StartsAt) ? "too_late"
                : offer.StartsAt > now && !Plannable(order) ? "present_only"
                : _deals.Values.Any(d => d.Stage != DealStage.Countered && d.Offer.SameJob(offer)) ? "already_promised" : null;
        if (reason != null)
        {
            LastId = offer.Id;
            return new(OfferStatus.Unavailable, reason, null, null, Nothing);
        }

        var request = new AgendaRequest(order!, offer.Requester, offer.Urgency);
        long? at = offer.StartsAt > now ? offer.StartsAt : null;
        RequestDecision decision;
        if (at is { } later) decision = worker.WeighLater(_agenda, request, later, options, tuning, facts);
        else worker.TryAnswer(_agenda, request, options, valid, out decision, tuning, facts);

        // 콜백은 모두 끝났다. 여기부터는 예외로 중간 상태가 남지 않는다.
        LastId = offer.Id;
        var ended = new List<DealResult>();
        foreach (var old in _deals.Values.Where(d => d.Offer.SameJob(offer)).ToArray()) ended.Add(End(old, DealEnd.Excused, "superseded"));
        ended.AddRange(Drop(worker, decision));
        return Conclude(worker, offer, request, decision, at, options, tuning, facts, ended, null);
    }

    /// <summary>
    /// 부탁한 사람이 화면에서 본 바로 그 제안에 동의한다. 시각이나 길이가 바뀐 제안이면 Ignored다.
    /// 그 사이 규칙과 일정이 바뀌었는지 다시 견준 뒤에만 시간을 비운다. 그 시각이 찼거나 걸리는 시간이 달라졌으면 새로 제안하며, 새 제안에 다시 동의해야 한다.
    /// </summary>
    public OfferReply Agree(Deal counter, string who, NpcAgent worker, IReadOnlyList<Opportunity> options,
        RequestTuning? tuning = null, IReadOnlyDictionary<string, int>? facts = null)
    {
        ArgumentNullException.ThrowIfNull(counter);
        ArgumentNullException.ThrowIfNull(counter.Offer);
        Check(worker, options);
        long id = counter.Offer.Id;
        if (Find(id) is not { Stage: DealStage.Countered } deal || deal != counter || deal.Offer.Requester != who || deal.Offer.Worker != worker.Id) return Ignored("not_open");
        if (deal.StartsAt < _agenda.Tick) return Closed(deal, "expired");
        if (Match(deal.Offer, options, out var reason) is not { } order || order.Goal.Until <= order.Goal.StartsAt || !Plannable(order))
            return Closed(deal, reason ?? "too_late");
        var request = new AgendaRequest(order, who, deal.Offer.Urgency);
        var decision = worker.WeighLater(_agenda, request, deal.StartsAt, options, tuning, facts);
        _deals.Remove(id);
        var reply = Conclude(worker, deal.Offer, request, decision, deal.StartsAt, options, tuning, facts, new List<DealResult>(), deal);
        return reply.Deal != null ? reply : reply with { Ended = new[] { new DealResult(deal, DealEnd.Excused, reply.Reason, null) } };
    }

    /// <summary>
    /// 약속한 때가 되면 시작한다. 하던 자기 일은 접지만 다른 사람에게 맡은 일은 접지 않는다. 약속보다 오래 걸리게 됐으면 changed,
    /// 지금 시작해 다음 일정과 겹치면 occupied이며 둘 다 아무것도 접지 않는다. 규칙, 대상, 예약, valid를 다시 확인하고
    /// 동의가 필요한 일은 동의를 기다린다. Declined이면 어긴 것이고, Unavailable이면 Until 전까지 다시 부를 수 있다.
    /// </summary>
    public OfferReply Begin(long id, NpcAgent worker, IReadOnlyList<Opportunity> options, Func<Activity, bool> valid,
        RequestTuning? tuning = null, IReadOnlyDictionary<string, int>? facts = null)
    {
        ArgumentNullException.ThrowIfNull(valid);
        Check(worker, options);
        if (Find(id) is not { } deal || deal.Offer.Worker != worker.Id || !IsDue(deal)) return Ignored("not_due");
        var order = Match(deal.Offer, options, out var reason);
        if (order == null || order.Goal.Until <= Math.Max(_agenda.Tick, order.Goal.StartsAt)) return Wait(deal, reason ?? "too_late", null, late: false);

        var request = new AgendaRequest(order, deal.Offer.Requester, deal.Offer.Urgency);
        bool started = worker.TryKeep(_agenda, deal, request, options, valid, tuning, facts, out var decision);
        var speech = new SpeechAnswer(decision, _agenda, request, options) { Tuning = tuning, Facts = facts };
        if (started)
        {
            _agenda.TryCancel(deal.ActivityId!.Value);
            deal = _deals[id] = deal with { Stage = DealStage.Running, ActivityId = null, OrderId = decision.Started!.Value.Order, Late = false };
            _workers[id] = worker;
            return new(OfferStatus.Started, decision.Reason, deal, speech, Nothing);
        }
        // 다른 부탁을 하느라 늦어서 남은 시간이 모자란 것이면 책임도 그대로다.
        if (decision.Answer != RequestAnswer.Decline)
            return Wait(deal, decision.Reason, speech, late: decision.Answer == RequestAnswer.Defer || deal.Late && decision.Reason is "occupied" or "too_late");
        return new(OfferStatus.Declined, decision.Reason, null, speech, new[] { Break(deal, worker, decision.Reason) });
    }

    /// <summary>
    /// Requester나 Worker가 거둔다. Requester는 책임 없이 거두며 하던 일도 멈춘다. Worker는 제안만 했으면 책임이 없고, 약속한 뒤라면 어긴 것이다.
    /// 상관없는 사람이거나 이미 끝났으면 null이다.
    /// </summary>
    public DealResult? Withdraw(long id, string who, NpcAgent worker)
    {
        Check(worker);
        if (Find(id) is not { } deal || deal.Offer.Worker != worker.Id || who != deal.Offer.Requester && who != worker.Id) return null;
        return Stop(deal, worker, "withdrawn", blame: who == worker.Id && deal.Stage != DealStage.Countered);
    }

    /// <summary>대본 전환처럼 게임이 거둔다. 하던 일도 멈추며 누구의 책임도 아니다.</summary>
    public DealResult? Cancel(long id, NpcAgent worker)
    {
        Check(worker);
        return Find(id) is { } deal && deal.Offer.Worker == worker.Id ? Stop(deal, worker, "cancelled", blame: false) : null;
    }

    /// <summary>
    /// 끝난 부탁을 한 번씩만 돌려준다. 매 틱 Worker의 일을 완료하거나 취소한 직후, 다른 일을 시작하기 전에 부른다.
    /// 완료했으면 Kept다. 실패, 기한 초과, 다른 부탁을 택한 것은 Broken이고 게임의 취소와 대상 소멸은 Excused다.
    /// </summary>
    public IReadOnlyList<DealResult> Settle(NpcAgent worker)
    {
        Check(worker);
        var ended = new List<DealResult>();
        foreach (var deal in _deals.Values.Where(d => d.Offer.Worker == worker.Id).ToArray())
        {
            if (deal.Stage == DealStage.Countered)
            {
                if (deal.StartsAt < _agenda.Tick) ended.Add(End(deal, DealEnd.Excused, "expired"));
            }
            else if (deal.Stage == DealStage.Booked)
            {
                if (deal.Until <= _agenda.Tick) ended.Add(deal.Late ? Break(deal, worker, "missed") : End(deal, DealEnd.Excused, "missed"));
                else if (_agenda.Find(deal.ActivityId!.Value) == null) ended.Add(End(deal, DealEnd.Excused, "cancelled"));
            }
            else if (!worker.IsDoing(deal)) ended.Add(Finished(deal, worker));
            // 동의를 기다리는 사이 다음 일정과 겹치게 됐다. 늦은 동의가 다음 약속을 밀어내지 않게 거둔다.
            else if (worker.Execution.Current is { Phase: ActionPhase.AwaitingConsent } job && job.Order.Id == deal.OrderId &&
                worker.Collides(_agenda, Math.Max(1, job.Policy.Duration), null)) ended.Add(Stop(deal, worker, "occupied", blame: false));
        }
        return ended.AsReadOnly();
    }

    /// <summary>TryAnswer를 직접 불러 true를 받았다면 그 decision을 넘긴다. 접은 약속을 어긴 것으로 끝낸다. Offer는 스스로 부른다.</summary>
    public IReadOnlyList<DealResult> Drop(NpcAgent worker, RequestDecision decision)
    {
        Check(worker);
        ArgumentNullException.ThrowIfNull(decision);
        // 이 NPC가 이 일정에서 실제로 거둔 일만 본다. 바꿔 쓴 Held나 불러오기 전의 답으로는 아무도 탓하지 않는다.
        if (decision.Dropped is not { } dropped || dropped.Worker != worker || dropped.Agenda != _agenda) return Nothing;
        var ended = new List<DealResult>();
        foreach (var lost in dropped.Work)
            if (_deals.Values.FirstOrDefault(d => d.Offer.Worker == worker.Id && (lost.ActivityId is { } activity ? d.ActivityId == activity && _agenda.Find(activity) == null
                : lost.OrderId != null && d.OrderId == lost.OrderId && !worker.IsDoing(d))) is { } deal)
                ended.Add(Break(deal, worker, "outweighed"));
        return ended.AsReadOnly();
    }

    /// <summary>
    /// 같은 시점의 SharedAgenda, 각 NPC의 저장본과 함께 저장한다. 결과의 증거는 저장되지 않으므로, 끝났지만 Settle하지 않은 부탁이 있으면
    /// InvalidOperationException이다. Settle하고 ObserveDeed까지 마친 뒤 저장한다.
    /// </summary>
    public PromiseBookSnapshot Capture()
    {
        foreach (var deal in _deals.Values)
            if (deal.Stage == DealStage.Running && (_workers[deal.Offer.Id].Tick != _agenda.Tick || !_workers[deal.Offer.Id].IsDoing(deal)) ||
                deal.Stage == DealStage.Booked && !(_agenda.Find(deal.ActivityId!.Value) is { } item && Reserves(item, deal)))
                throw new InvalidOperationException("Settle ended promises before saving.");
        return new(_agenda.Tick, LastId, _deals.Values.ToArray());
    }

    /// <summary>
    /// 먼저 복원한 agenda와 NPC에 잇는다. 약속마다 그 예약이, 진행 중인 일마다 workers에 그 일을 하는 NPC가 있어야 한다.
    /// 하나라도 맞지 않으면 InvalidDataException이다.
    /// </summary>
    public static PromiseBook Restore(PromiseBookSnapshot saved, SharedAgenda agenda, params NpcAgent[] workers)
    {
        ArgumentNullException.ThrowIfNull(saved);
        ArgumentNullException.ThrowIfNull(workers);
        var book = new PromiseBook(agenda) { LastId = saved.LastId };
        if (saved.Tick != agenda.Tick || saved.LastId < 0 || saved.Deals == null ||
            workers.Any(w => w == null || w.Tick != agenda.Tick) || workers.Select(w => w.Id).Distinct(StringComparer.Ordinal).Count() != workers.Length)
            throw new InvalidDataException("Invalid promise book, clock or workers.");
        foreach (var deal in saved.Deals)
        {
            try { deal?.Offer?.Validate(); }
            catch (ArgumentException error) { throw new InvalidDataException("Invalid job offer.", error); }
            if (deal?.Offer is not { } offer || offer.Id > saved.LastId || book.Find(offer.Id) != null || !Enum.IsDefined(deal.Stage) ||
                deal.StartsAt < (offer.StartsAt ?? 0) || deal.Until <= deal.StartsAt || deal.Until > offer.Until ||
                (deal.Stage == DealStage.Booked) != (deal.ActivityId != null) || (deal.Stage == DealStage.Running) != (deal.OrderId != null) ||
                deal.Proposal < 1 || deal.Stage == DealStage.Running && deal.StartsAt > agenda.Tick ||
                deal.Late && (deal.Stage != DealStage.Booked || deal.StartsAt > agenda.Tick) ||
                book._deals.Values.Any(d => d.Offer.SameJob(offer) || deal.ActivityId != null && d.ActivityId == deal.ActivityId ||
                    deal.OrderId != null && d.Offer.Worker == offer.Worker && d.OrderId == deal.OrderId))
                throw new InvalidDataException("Invalid deal.");
            if (deal.ActivityId is { } id && !(agenda.Find(id) is { } item && Reserves(item, deal))) throw new InvalidDataException("A promise without its reservation.");
            if (deal.Stage == DealStage.Running)
                book._workers[offer.Id] = workers.FirstOrDefault(w => w.Id == offer.Worker && w.IsDoing(deal))
                    ?? throw new InvalidDataException("No worker is doing the promised job.");
            book._deals.Add(offer.Id, deal);
        }
        if (agenda.Capture().Activities.Any(a => a.PromisedTo != null && !book._deals.Values.Any(d => d.ActivityId == a.Id)))
            throw new InvalidDataException("Reserved time without its promise.");
        return book;
    }

    private static bool Reserves(SharedActivity item, Deal deal) => (item.ActionId, item.TargetId, item.Organizer, item.PromisedTo, item.StartsAt, item.Until) ==
        (deal.Offer.ActionId, deal.Offer.TargetId, deal.Offer.Worker, deal.Offer.Requester, deal.StartsAt, deal.Until);

    private void Check(NpcAgent worker, IReadOnlyList<Opportunity>? options)
    {
        ArgumentNullException.ThrowIfNull(options);
        Check(worker);
    }

    private void Check(NpcAgent worker)
    {
        ArgumentNullException.ThrowIfNull(worker);
        if (worker.Tick != _agenda.Tick) throw new ArgumentException("Advance the agenda and the agent to the same tick first.", nameof(worker));
        if (_deals.Values.Any(d => d.Stage == DealStage.Running && d.Offer.Worker == worker.Id && _workers[d.Offer.Id] != worker))
            throw new ArgumentException("Restore the book together with its worker.", nameof(worker));
    }

    // 이름이 같아도 대상이 다르면 다른 일이다. 어느 대상인지 정해지지 않은 부탁은 게임이 되묻는다.
    private static Opportunity? Match(JobOffer offer, IReadOnlyList<Opportunity> options, out string? reason)
    {
        var named = options.Where(o => o?.Id == offer.ActionId).ToArray();
        var exact = named.Where(o => o.TargetId == offer.TargetId).ToArray();
        reason = exact.Length == 1 ? null : exact.Length > 1 || named.Length != 0 && offer.TargetId == null ? "ambiguous" : named.Length != 0 ? "moved" : "unknown";
        if (reason != null) return null;
        var goal = exact[0].Goal;
        return offer.Until is { } until && !(goal.Until <= until) ? exact[0] with { Goal = goal with { Until = until } } : exact[0];
    }

    // 지금의 사건이나 단계에 매인 일은 미리 약속할 수 없다.
    private static bool Plannable(Opportunity order) => order.Incident == null && order.Step == null && order.Goal.Aim == null;

    private bool IsDue(Deal deal) => deal.Stage == DealStage.Booked && deal.StartsAt <= _agenda.Tick && _agenda.Tick < deal.Until &&
        _agenda.Find(deal.ActivityId!.Value) is { } item && Reserves(item, deal);

    private OfferReply Conclude(NpcAgent worker, JobOffer offer, AgendaRequest request, RequestDecision decision, long? at,
        IReadOnlyList<Opportunity> options, RequestTuning? tuning, IReadOnlyDictionary<string, int>? facts, List<DealResult> ended, Deal? confirmed)
    {
        long ticks = NpcAgent.TicksFor(request.Order);
        int proposal = confirmed?.Proposal ?? 0;
        Deal? deal = null;
        // 그때 할 수는 있지만 걸리는 시간이 동의한 것과 다르다. 말로 전할 판단은 없고 화면에 새 제안을 보여 준다.
        if (confirmed != null && decision.Answer == RequestAnswer.Accept && confirmed.StartsAt + ticks != confirmed.Until)
        {
            deal = new(offer, DealStage.Countered, confirmed.StartsAt, confirmed.StartsAt + ticks) { Proposal = checked(proposal + 1) };
            _deals.Add(offer.Id, deal);
            return new(OfferStatus.Countered, "changed", deal, null, ended.AsReadOnly());
        }
        if (decision.Started is { } job) deal = new(offer, DealStage.Running, _agenda.Tick, _agenda.Tick + ticks) { OrderId = job.Order };
        else if (decision.Answer == RequestAnswer.Accept && at is { } start)
        {
            if (!_agenda.TryPromise(_agenda.LastId + 1, offer, start, start + ticks)) throw new InvalidOperationException("The agenda changed while weighing the offer.");
            deal = new(offer, DealStage.Booked, start, start + ticks) { ActivityId = _agenda.LastId, Proposal = Math.Max(1, proposal) };
        }
        else if (decision.RetryAt is { } free && Plannable(request.Order))
            deal = new(offer, DealStage.Countered, free, free + ticks) { Proposal = checked(proposal + 1) };
        if (deal != null) _deals.Add(offer.Id, deal);
        if (deal is { Stage: DealStage.Running }) _workers[offer.Id] = worker;
        var status = deal?.Stage switch
        {
            DealStage.Running => OfferStatus.Started,
            DealStage.Booked => OfferStatus.Booked,
            DealStage.Countered => OfferStatus.Countered,
            _ => decision.Answer == RequestAnswer.Unavailable ? OfferStatus.Unavailable : OfferStatus.Declined
        };
        var speech = new SpeechAnswer(decision, _agenda, request, options)
            { Tuning = tuning, Facts = facts, At = at, Book = this, Speaker = worker, Deal = deal is { OrderId: null } ? deal : null };
        return new(status, decision.Reason, deal, speech, ended.AsReadOnly());
    }

    private static OfferReply Ignored(string reason) => new(OfferStatus.Ignored, reason, null, null, Nothing);

    private OfferReply Closed(Deal deal, string reason) => new(OfferStatus.Unavailable, reason, null, null, new[] { End(deal, DealEnd.Excused, reason) });

    private OfferReply Wait(Deal deal, string reason, SpeechAnswer? speech, bool late) =>
        new(OfferStatus.Unavailable, reason, _deals[deal.Offer.Id] = deal with { Late = late }, speech, Nothing);

    private DealResult End(Deal deal, DealEnd end, string reason, Deed? deed = null)
    {
        _deals.Remove(deal.Offer.Id);
        _workers.Remove(deal.Offer.Id);
        if (deal.ActivityId is { } id) _agenda.TryCancel(id);
        return new(deal, end, reason, deed);
    }

    // 게임이 아직 Settle하지 않았을 뿐 이미 끝난 일이면 그 결과가 먼저다.
    private DealResult Stop(Deal deal, NpcAgent worker, string reason, bool blame)
    {
        if (deal.Stage == DealStage.Running && !worker.StopWork(deal, reason)) return Finished(deal, worker);
        return blame ? Break(deal, worker, reason) : End(deal, DealEnd.Excused, reason);
    }

    // 양쪽이 동의한 약속을 Worker가 지키지 않았다. 실제로 하던 일이면 그 일의 증거를 쓰고, 시작하지 않았거나 다른 증거에 밀렸으면 새로 남긴다.
    private DealResult Break(Deal deal, NpcAgent worker, string reason) =>
        End(deal, DealEnd.Broken, reason, worker.DeedOf(deal) ?? worker.Forfeit(deal.Offer, reason));

    private DealResult Finished(Deal deal, NpcAgent worker)
    {
        if (worker.DeedOf(deal) is not { } deed) return End(deal, DealEnd.Excused, "unknown");
        var end = deed.Status switch
        {
            EndStatus.Completed => DealEnd.Kept,
            EndStatus.Failed => deed.Reason == "target_unavailable" ? DealEnd.Excused : DealEnd.Broken,
            _ => deed.Reason == "ordered" || deed.Reason == "goal_expired" && !deed.AwaitedConsent ? DealEnd.Broken : DealEnd.Excused
        };
        return End(deal, end, deed.Reason, end == DealEnd.Excused ? null : deed);
    }
}

public sealed partial class NpcAgent
{
    /// <summary>
    /// 상대가 다른 시각을 제안했을 때 이 NPC가 그래도 맡기고 싶은지 답한다. wish는 이 NPC가 그 일을 바라는 이유를 점수로 적은 후보다.
    /// 상대에 대한 신뢰와 다툼도 따진다. 읽기만 하므로 true이면 게임이 Agree를, 아니면 Withdraw를 부른다.
    /// </summary>
    public bool WouldAgree(Deal counter, Opportunity wish, IReadOnlyDictionary<string, int>? facts = null)
    {
        EnsureAlive();
        ArgumentNullException.ThrowIfNull(counter);
        Check(wish, nameof(wish));
        // 바람이 지금은 닫혀 있어도 제안한 시각에 열려 있으면 된다. 그보다 이르면 동의하지 않는다.
        if (counter.Stage != DealStage.Countered || counter.Offer.Requester != Id || counter.StartsAt < Math.Max(Tick, wish.Goal.StartsAt) ||
            counter.Until > wish.Goal.Until) return false;
        var option = wish with { TargetId = null, Goal = wish.Goal with { StartsAt = 0 }, Partner = counter.Offer.Worker };
        var evaluation = Gate(option, Read(0, null, facts));
        return evaluation.Status == Eligibility.Allowed && Rate(option, evaluation, null, option.Partner).Total + NeedAt(option, counter.StartsAt) > 0;
    }

    internal static long TicksFor(Opportunity order) => Math.Max(1, (order.Policy ?? DefaultPolicy).Duration);

    private static bool FitsAt(Opportunity order, long start) => start <= long.MaxValue - TicksFor(order) &&
        (order.Goal.Until is not { } end || (order.Policy ?? DefaultPolicy).Duration < end - start);

    // 그 시각에 해 줄지 견준다. 쿨다운과 대상 예약은 시작할 때 다시 보므로 지금은 따지지 않는다. 이미 잡힌 시간은 급해도 뺏지 않는다.
    internal RequestDecision WeighLater(SharedAgenda agenda, AgendaRequest request, long at, IReadOnlyList<Opportunity> known,
        RequestTuning? tuning, IReadOnlyDictionary<string, int>? facts)
    {
        CheckRequest(agenda, request, known, tuning ?? new());
        var order = request.Order;
        var evaluation = Gate(Pressed(request) with { TargetId = null, Goal = order.Goal with { StartsAt = 0 } }, Read(0, order.Id, facts), request.Requester);
        if (evaluation.Status != Eligibility.Allowed)
            return new(evaluation.Status == Eligibility.Refused ? RequestAnswer.Decline : RequestAnswer.Unavailable, evaluation.Reason, 0, null, Array.Empty<HeldWork>());
        if (at < order.Goal.StartsAt) return new(RequestAnswer.Unavailable, "goal_pending", 0, null, Array.Empty<HeldWork>());
        if (!FitsAt(order, at)) return new(RequestAnswer.Unavailable, "too_late", 0, null, Array.Empty<HeldWork>());

        var (score, total) = Weight(request, evaluation, at);
        if (total <= 0) return new(RequestAnswer.Decline, "unwilling", total, score, Array.Empty<HeldWork>());
        var held = new List<HeldWork>();
        long start = at, ticks = TicksFor(order);
        // 맡아서 하는 일은 접지 않는다. 스스로 하는 일은 그때 접을 수 있다.
        if (Committed is { } job)
        {
            long busy = Promised(Execution.Suspended) ? After(After(Tick, Left(Execution.Current)), Left(Execution.Suspended)) : After(Tick, Left(job));
            if (start < busy)
            {
                held.Add(HeldBy(job));
                start = busy;
            }
        }
        while (FitsAt(order, start) && agenda.FindConflict(Id, start, start + ticks) is { } next)
        {
            held.Add(new(next.ActionId, next.Id, null, null, next.Organizer == Id && next.PromisedTo == null ? "own_plan" : "committed")
                { TargetId = next.TargetId, RequesterId = next.PromisedTo });
            start = next.Until;
        }
        if (held.Count == 0) return new(RequestAnswer.Accept, "free", total, score, held.AsReadOnly());
        return FitsAt(order, start) ? new(RequestAnswer.Defer, held[0].Reason, total, score, held.AsReadOnly(), start)
            : new(RequestAnswer.Decline, held[0].Reason, total, score, held.AsReadOnly());
    }

    // 약속한 때가 되었다. 이미 동의한 일이므로 점수로 다시 견주지 않지만, 게임의 규칙과 다툼은 그대로 따른다.
    internal bool TryKeep(SharedAgenda agenda, Deal deal, AgendaRequest request, IReadOnlyList<Opportunity> known, Func<Activity, bool> valid,
        RequestTuning? tuning, IReadOnlyDictionary<string, int>? facts, out RequestDecision decision)
    {
        CheckRequest(agenda, request, known, tuning ??= new());
        var order = request.Order;
        var (current, paused) = (Execution.Current, Execution.Suspended);
        if (Committed is { } job)
        {
            decision = new(RequestAnswer.Defer, "committed", 0, null, new[] { HeldBy(job) });
            return false;
        }
        var blocked = current is { Phase: not ActionPhase.Running } ? "busy" : Occupied(order.Id, order.TargetId, null) ??
            (order.Policy is { NeedsConsent: true } && (current ?? paused) != null ? "consent_first" : !FitsAt(order, Tick) ? "too_late"
                : TicksFor(order) > deal.Until - deal.StartsAt ? "changed"
                : Collides(agenda, TicksFor(order), deal.ActivityId) ? "occupied" : null);
        decision = new(RequestAnswer.Unavailable, blocked ?? "promised", 0, null, Array.Empty<HeldWork>());
        if (blocked != null) return false;

        var dropped = Holding(agenda, request, Tick + TicksFor(order), known, tuning, Read(0, null, facts)).Where(h => h.ActivityId == null).ToArray();
        if (!TryTakeOver(Pressed(request), request.Requester, valid, out var plan, facts))
        {
            decision = NotStarted(decision, plan);
            return false;
        }
        decision = decision with { Answer = RequestAnswer.Accept, Score = plan.Scores.TryGetValue(order.Id, out var score) ? score : null,
            Held = dropped, Started = (Id, Execution.Current!.Order.Id) };
        return true;
    }

    // 지금 시작하면 다른 일정과 겹치는지. own은 이 일을 위해 비워 둔 시간이다.
    internal bool Collides(SharedAgenda agenda, long ticks, long? own) =>
        agenda.Capture().Activities.Any(a => a.Id != own && a.Includes(Id) && a.StartsAt - Tick < ticks && Tick < a.Until);

    private Activity? Committed => Promised(Execution.Current) ? Execution.Current : Promised(Execution.Suspended) ? Execution.Suspended : null;

    private static HeldWork HeldBy(Activity job) => new(job.ActionId, null, null, null, "committed")
        { TargetId = job.TargetId, OrderId = job.Order.Id, RequesterId = job.Order.RequesterId };

    private static bool Is(Activity? job, Deal deal) => job is { Command: CommandResult.Accepted } && job.Order.Id == deal.OrderId &&
        (job.ActionId, job.TargetId, job.Order.RequesterId) == (deal.Offer.ActionId, deal.Offer.TargetId, deal.Offer.Requester);

    internal bool IsDoing(Deal deal) => Is(Execution.Current, deal) || Is(Execution.Suspended, deal);

    internal bool StopWork(Deal deal, string reason) =>
        Is(Execution.Current, deal) ? TryCancel(CurrentToken, reason) : Is(Execution.Suspended, deal) && TryCancel(SuspendedToken, reason);

    // 실행기가 실제로 끝낸 그 명령의 증거만 돌려준다. 저장본에서 다시 만들지 않는다.
    internal Deed? DeedOf(Deal deal) => LastDeed is { } deed && deed.OrderId == deal.OrderId &&
        (deed.ActionId, deed.TargetId, deed.RequesterId) == (deal.Offer.ActionId, deal.Offer.TargetId, deal.Offer.Requester) ? deed : null;

    internal Deed Forfeit(JobOffer offer, string reason)
    {
        EnsureAlive();
        _last = null;
        return _runner.Forfeit(offer.ActionId, offer.TargetId, offer.Requester, reason);
    }
}
