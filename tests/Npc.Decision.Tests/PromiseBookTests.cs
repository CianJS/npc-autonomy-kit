using System.Text.Json;
using Npc.Autonomy;
using Npc.Decision;
using Npc.Execution;
using Xunit;

namespace Tests;

// 보는 울타리를 고치는 중(4틱)이고, 에이다가 화단 A에 물을 주는 일(2틱)을 부탁한다.
public sealed class PromiseBookTests
{
    private static T Json<T>(T state) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(state))!;
    private static readonly Func<Activity, bool> Yes = _ => true;

    private sealed class Village : IDisposable
    {
        public NpcAgent Bo = new("bo"), Ada = new("ada");
        public SharedAgenda Agenda = new();
        public PromiseBook Book;
        public Evaluation Watering = Evaluation.Allow(30, "dry");
        public ActionPolicy Water = new(2);
        public bool BedGone;
        public int Events;

        public Village(bool busy = true)
        {
            Book = new(Agenda);
            if (busy) Assert.True(Bo.TryStart(Bo.Decide([Mend]), Yes));
        }

        public static readonly Opportunity Mend = new("mend", "fence", new("day", 0), _ => Evaluation.Allow(40, "loose"), new(4));
        public Opportunity[] Options => [Mend, .. BedGone ? Array.Empty<Opportunity>() : [Bed("a")], Bed("b"),
            new("cart", null, new("day", 0), _ => Evaluation.Allow(50, "heavy"), new(3))];
        private Opportunity Bed(string id) => new("water", id, new("day", 0), _ => Watering, Water);

        public JobOffer Ask(long id, string? target = "a", string who = "ada") => new(id, who, "bo", "water", target);
        public OfferReply Offer(JobOffer offer, Func<Activity, bool>? valid = null) => Book.Offer(Bo, offer, Options, valid ?? Yes);
        public OfferReply Agree(long id, string who = "ada") => Agree(Book.Find(id) ?? new(Ask(id), DealStage.Countered, 4, 6), who);
        public OfferReply Agree(Deal seen, string who = "ada") => Book.Agree(seen, who, Bo, Options);
        public OfferReply Begin(long id, Func<Activity, bool>? valid = null) => Book.Begin(id, Bo, Options, valid ?? Yes);
        public DealResult Settle() => Assert.Single(Book.Settle(Bo));
        public DeedEffect Tell(DealResult end) => Ada.ObserveDeed(++Events, end.Deed!, 40);

        public void At(long tick)
        {
            foreach (var npc in new[] { Bo, Ada }) npc.AdvanceTo(tick);
            Agenda.AdvanceTo(tick);
        }

        public void Finish() => Assert.True(Bo.TryComplete(Bo.CurrentToken, Yes));

        // 울타리를 고치고 난 4에 하기로 한다.
        public void Promise(long id = 1)
        {
            Assert.Equal(OfferStatus.Countered, Offer(Ask(id)).Status);
            Assert.Equal(OfferStatus.Booked, Agree(id).Status);
        }

        public object State => (Bo.Execution.Current, Bo.Execution.Suspended, Bo.CurrentToken, Bo.LastDeed, Bo.Trust.Get("ada"), Ada.Trust.Get("bo"),
            JsonSerializer.Serialize(Agenda.Capture()));

        public void Reload()
        {
            var (bo, agenda, book) = (Json(Bo.Capture("village")), Json(Agenda.Capture()), Json(Book.Capture()));
            Bo.Dispose();
            Bo = NpcAgent.Restore("village", "bo", bo);
            Agenda = SharedAgenda.Restore(agenda);
            Book = PromiseBook.Restore(book, Agenda, Bo);
        }

        public void Dispose() { Bo.Dispose(); Ada.Dispose(); }
    }

    [Fact]
    public void AnAcceptedOfferStartsOnceAndOnlyTheFinishedJobIsKept()
    {
        using var v = new Village(busy: false);
        var reply = v.Offer(v.Ask(1));
        Assert.Equal((OfferStatus.Started, DealStage.Running), (reply.Status, reply.Deal!.Stage));
        var job = v.Bo.Execution.Current!;
        Assert.Equal(("water", "a", "ada", CommandResult.Accepted), (job.ActionId, job.TargetId, job.Order.RequesterId, job.Command));

        var state = v.State;
        Assert.Equal(("duplicate", "already_promised"), (v.Offer(v.Ask(1)).Reason, v.Offer(v.Ask(2)).Reason));
        Assert.Equal(OfferStatus.Ignored, v.Begin(1).Status);
        Assert.Empty(v.Book.Settle(v.Bo));
        Assert.Equal(state, v.State);

        v.At(2);
        v.Finish();
        var end = v.Settle();
        Assert.Equal((DealEnd.Kept, v.Bo.LastDeed), (end.End, end.Deed));
        Assert.Empty(v.Book.Settle(v.Bo));
        Assert.Equal((DeedEffect.Kept, DeedEffect.None, 90), (v.Tell(end), v.Tell(end), v.Ada.Trust.Get("bo")));
        Assert.Empty(v.Book.Deals);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACounterMovesNobodyUntilTheRequesterAgreesAndTheHourComes(bool reload)
    {
        using var v = new Village();
        void Load() { if (reload) v.Reload(); }
        var state = v.State;
        var counter = v.Offer(v.Ask(1));
        Assert.Equal((OfferStatus.Countered, "own_work", 4L, 6L), (counter.Status, counter.Reason, counter.Deal!.StartsAt, counter.Deal.Until));
        Assert.All(new[] { "bo", "cleo" }, who => Assert.Equal(OfferStatus.Ignored, v.Agree(1, who).Status));
        Assert.Equal(state, v.State);   // 한 번 부탁했다고 시간을 묶지 않는다.
        Load();

        var token = v.Bo.CurrentToken;
        Assert.Equal((OfferStatus.Booked, OfferStatus.Ignored), (v.Agree(1).Status, v.Agree(1).Status));
        var booked = Assert.Single(v.Agenda.Capture().Activities);
        Assert.Equal(("water", "a", "bo", "ada", 4L, 6L), (booked.ActionId, booked.TargetId, booked.Organizer, booked.PromisedTo, booked.StartsAt, booked.Until));
        Assert.Equal(token, v.Bo.CurrentToken);
        Load();

        v.At(3);
        Assert.Null(v.Book.Due("bo"));
        Assert.Equal(OfferStatus.Ignored, v.Begin(1).Status);
        v.At(4);
        v.Finish();
        // 그사이 시작한 자기 일은 약속보다 앞서지 않는다.
        Assert.True(v.Bo.TryStart(v.Bo.Decide([v.Options[^1]]), Yes));
        var own = v.Bo.CurrentToken;
        Load();
        Assert.Equal(OfferStatus.Started, v.Begin(v.Book.Due("bo")!.Offer.Id).Status);
        Assert.False(v.Bo.TryComplete(own, Yes));
        Assert.Equal((OfferStatus.Ignored, null), (v.Begin(1).Status, v.Book.Due("bo")));
        Assert.Equal(("a", "ada"), (v.Bo.Execution.Current!.TargetId, v.Bo.Execution.Current.Order.RequesterId));
        Assert.Empty(v.Agenda.Capture().Activities);

        var old = v.Bo.CurrentToken;
        Load();
        v.At(6);
        if (reload) Assert.False(v.Bo.TryComplete(old, Yes));
        v.Finish();
        var end = v.Settle();
        Assert.Equal((DealEnd.Kept, DeedEffect.Kept, DeedEffect.None, 90), (end.End, v.Tell(end), v.Tell(end), v.Ada.Trust.Get("bo")));
        Load();
        Assert.Empty(v.Book.Settle(v.Bo));
    }

    [Fact]
    public void AnOfferThatIsNotClearOrNotPossibleChangesNothing()
    {
        using var v = new Village();
        var state = v.State;
        void Expect(OfferStatus status, string reason, JobOffer offer, Func<Activity, bool>? valid = null)
        {
            var reply = v.Offer(offer, valid);
            Assert.Equal((status, reason, null), (reply.Status, reply.Reason, reply.Deal));
            Assert.Empty(reply.Ended);
            Assert.Equal(state, v.State);
            Assert.Empty(v.Book.Deals);
        }
        Expect(OfferStatus.Unavailable, "ambiguous", v.Ask(1, null));
        Expect(OfferStatus.Unavailable, "moved", v.Ask(2, "c"));
        Expect(OfferStatus.Unavailable, "unknown", v.Ask(3) with { ActionId = "fly" });
        Expect(OfferStatus.Unavailable, "too_late", v.Ask(4) with { Until = 2 });
        Expect(OfferStatus.Declined, "own_work", v.Ask(5) with { Until = 5 });
        v.Watering = Evaluation.Refuse("afraid");
        Expect(OfferStatus.Declined, "afraid", v.Ask(6));
        Expect(OfferStatus.Declined, "afraid", v.Ask(7) with { StartsAt = 9 });
        v.Watering = Evaluation.Block("flooded");
        Expect(OfferStatus.Unavailable, "flooded", v.Ask(8));
        v.Watering = Evaluation.Allow(-5, "dull");
        Expect(OfferStatus.Declined, "unwilling", v.Ask(9) with { StartsAt = 9 });
        v.Watering = Evaluation.Allow(90, "dry");
        Expect(OfferStatus.Unavailable, "invalid", v.Ask(10), _ => false);
        Assert.Throws<InvalidOperationException>(() => v.Offer(v.Ask(11), _ => throw new InvalidOperationException()));
        Assert.Equal((10L, state), (v.Book.LastId, v.State));
        Assert.Throws<ArgumentException>(() => v.Offer(v.Ask(12, who: "bo")));
    }

    [Fact]
    public void AFutureRequestIsBookedOrMovedPastWhatIsAlreadyThere()
    {
        using var v = new Village();
        Assert.True(v.Agenda.TryPlan(1, "nap", "bo", 9, 12));
        Assert.Equal((OfferStatus.Booked, 6L), (v.Offer(v.Ask(1) with { StartsAt = 6 }) is var early ? (early.Status, early.Deal!.StartsAt) : default));
        var late = v.Offer(v.Ask(2, "b") with { StartsAt = 7, Urgency = 100 });
        Assert.Equal((OfferStatus.Countered, "committed", 12L), (late.Status, late.Reason, late.Deal!.StartsAt));

        // 답을 기다리는 동안 그 시각이 찼다. 새 시각은 다시 동의해야 약속이 된다.
        Assert.True(v.Agenda.TryPlan(v.Agenda.LastId + 1, "bath", "bo", 12, 15));
        var again = v.Agree(2);
        Assert.Equal((OfferStatus.Countered, 15L), (again.Status, again.Deal!.StartsAt));
        Assert.Equal((OfferStatus.Booked, 15L), (v.Agree(2) is var ok ? (ok.Status, ok.Deal!.StartsAt) : default));
    }

    // 보는 4~6에 하겠다고 한다. 에이다의 바람은 아직 열리지 않았어도 그때 열려 있으면 된다.
    [Theory]
    [InlineData(0, null, true)]
    [InlineData(4, null, true)]
    [InlineData(4, 6, true)]
    [InlineData(5, null, false)]
    [InlineData(10, null, false)]
    [InlineData(0, 5, false)]
    public void ARequesterOnlyAgreesToAnHourWhenItsOwnWishIsOpen(int from, int? until, bool agrees)
    {
        using var v = new Village();
        var counter = v.Offer(v.Ask(1)).Deal!;
        Assert.Equal((0L, 4L, 6L), (v.Ada.Tick, counter.StartsAt, counter.Until));
        var wish = new Opportunity("have-watered", "my-garden", new("day", 0, from, until), _ => Evaluation.Allow(30, "dry"));
        var state = v.State;
        Assert.Equal(agrees, v.Ada.WouldAgree(counter, wish));
        Assert.Equal((state, counter), (v.State, v.Book.Find(1)));
    }

    [Theory]
    [InlineData("requester", "withdrawn")]
    [InlineData("worker", "withdrawn")]
    [InlineData("host", "cancelled")]
    [InlineData("time", "expired")]
    [InlineData("gone", "moved")]
    [InlineData("again", "superseded")]
    public void AStaleCounterIsClosedWithoutBlame(string how, string reason)
    {
        using var v = new Village();
        v.Offer(v.Ask(1));
        var state = v.State;
        DealResult? end = null;
        switch (how)
        {
            case "requester": end = v.Book.Withdraw(1, "ada", v.Bo); break;
            case "worker": end = v.Book.Withdraw(1, "bo", v.Bo); break;
            case "host": end = v.Book.Cancel(1, v.Bo); break;
            case "time": v.At(5); state = v.State; end = v.Settle(); break;
            case "gone": v.BedGone = true; end = Assert.Single(v.Agree(1).Ended); break;
            case "again": end = Assert.Single(v.Offer(v.Ask(2)).Ended); break;
        }
        Assert.Equal((DealEnd.Excused, reason, null), (end!.End, end.Reason, end.Deed));
        Assert.Equal(OfferStatus.Ignored, v.Agree(1).Status);
        Assert.Null(v.Book.Withdraw(1, "ada", v.Bo));
        Assert.Equal(state, v.State);
    }

    [Theory]
    [InlineData("host_booked")]
    [InlineData("host_running")]
    [InlineData("host_token")]
    [InlineData("requester_booked")]
    [InlineData("requester_running")]
    [InlineData("target_gone")]
    [InlineData("target_gone_running")]
    [InlineData("agenda")]
    [InlineData("nobody_agreed")]
    public void NobodyIsBlamedForWhatTheyDidNotDecide(string how)
    {
        using var v = new Village();
        if (how == "nobody_agreed")
        {
            v.Water = new(2, NeedsConsent: true);
            Assert.Equal(OfferStatus.Booked, v.Offer(v.Ask(1) with { StartsAt = 4, Until = 7 }).Status);
        }
        else v.Promise();
        v.At(4);
        v.Finish();
        if (how is "host_running" or "host_token" or "requester_running" or "target_gone_running" or "nobody_agreed") Assert.Equal(OfferStatus.Started, v.Begin(1).Status);
        DealResult? end;
        switch (how)
        {
            case "host_booked" or "host_running": end = v.Book.Cancel(1, v.Bo); break;
            case "host_token": v.Bo.Stop("cutscene"); end = v.Settle(); break;
            case "requester_booked" or "requester_running":
                Assert.Null(v.Book.Withdraw(1, "cleo", v.Bo));
                end = v.Book.Withdraw(1, "ada", v.Bo);
                break;
            case "target_gone":
                v.BedGone = true;
                Assert.Equal((OfferStatus.Unavailable, "moved"), (v.Begin(1).Status, v.Begin(1).Reason));
                v.At(6);
                end = v.Settle();
                break;
            case "target_gone_running": v.At(6); Assert.False(v.Bo.TryComplete(v.Bo.CurrentToken, _ => false)); end = v.Settle(); break;
            case "agenda": Assert.True(v.Agenda.TryCancel(v.Book.Find(1)!.ActivityId!.Value)); end = v.Settle(); break;
            default:
                Assert.Equal(ActionPhase.AwaitingConsent, v.Bo.Execution.Current!.Phase);   // 약속은 동의를 대신하지 않는다.
                v.At(7);
                end = v.Settle();
                Assert.Equal("goal_expired", end.Reason);
                break;
        }
        Assert.Equal((DealEnd.Excused, null), (end!.End, end.Deed));
        Assert.Null(v.Bo.Execution.Current);
        Assert.Empty(v.Agenda.Capture().Activities);
        Assert.Empty(v.Book.Deals);
        Assert.Equal(50, v.Ada.Trust.Get("bo"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivingAPromiseUpChangesTheNextRequestUntilItIsRepaired(bool direct)
    {
        using var v = new Village();
        v.Promise();
        v.At(3);
        // 클레오의 급한 수레는 울타리와 에이다의 약속(30 + 20)을 모두 앞선다.
        var cart = new JobOffer(2, "cleo", "bo", "cart") { Urgency = 90 };
        IReadOnlyList<DealResult> ended;
        if (direct)
        {
            Assert.True(v.Bo.TryAnswer(v.Agenda, new(v.Options[^1], "cleo", 90), v.Options, Yes, out var decision));
            ended = v.Book.Drop(v.Bo, decision);
            Assert.Empty(v.Book.Drop(v.Bo, decision));
        }
        else ended = v.Offer(cart).Ended;
        var end = Assert.Single(ended);
        Assert.Equal((DealEnd.Broken, "outweighed", "a"), (end.End, end.Reason, end.Deed!.TargetId));
        Assert.Equal((DeedEffect.Broken, 10), (v.Tell(end), v.Ada.Trust.Get("bo")));

        // 이제 에이다는 보의 부탁도, 보가 다시 제안하는 시각도 믿지 않는다.
        var help = new Opportunity("lift", null, new("day", 0), _ => Evaluation.Allow(30, "could help"), new(1));
        Assert.Equal((RequestAnswer.Decline, "conflict"), (v.Ada.WeighRequest(v.Agenda, new(help, "bo"), []) is var no ? (no.Answer, no.Reason) : default));
        var counter = v.Offer(v.Ask(3));
        Assert.Equal((OfferStatus.Countered, "committed", 6L), (counter.Status, counter.Reason, counter.Deal!.StartsAt));
        var wish = new Opportunity("have-watered", null, new("day", 0), _ => Evaluation.Allow(30, "dry"));
        Assert.False(v.Ada.WouldAgree(counter.Deal, wish));
        Assert.True(v.Ada.WouldAgree(counter.Deal, wish with { Goal = new("day", 20) }));

        v.Agree(3);
        v.At(6);
        v.Finish();
        if (!direct) Assert.Equal(DealEnd.Kept, v.Settle().End);
        Assert.Equal(OfferStatus.Started, v.Begin(3).Status);
        v.At(8);
        v.Finish();
        Assert.Equal((DeedEffect.Repaired, 50), (v.Tell(v.Settle()), v.Ada.Trust.Get("bo")));
        Assert.Equal(RequestAnswer.Accept, v.Ada.WeighRequest(v.Agenda, new(help, "bo"), []).Answer);
    }

    [Theory]
    [InlineData("refuses", "afraid")]
    [InlineData("backs_out", "withdrawn")]
    [InlineData("fails", "forgot")]
    [InlineData("quits", "withdrawn")]
    [InlineData("too_busy", "missed")]
    [InlineData("too_slow", "goal_expired")]
    public void TheWorkersOwnChoiceIsABrokenPromise(string how, string reason)
    {
        using var v = new Village();
        if (how == "too_slow") Assert.Equal(OfferStatus.Booked, v.Offer(v.Ask(1) with { StartsAt = 4, Until = 7 }).Status);
        else v.Promise();
        DealResult? end;
        if (how == "too_busy")
        {
            // 게임이 직접 내린 다른 명령을 하느라 때를 넘긴다.
            Assert.True(v.Bo.TryTakeOver(v.Options[^1] with { Policy = new(9) }, "cleo", Yes, out _));
            v.At(4);
            var token = v.Bo.CurrentToken;
            Assert.Equal((OfferStatus.Unavailable, "committed", token), (v.Begin(1) is var wait ? (wait.Status, wait.Reason, v.Bo.CurrentToken) : default));
            v.Reload();
            v.At(6);
            end = v.Settle();
        }
        else
        {
            v.At(4);
            v.Finish();
            if (how is "fails" or "quits" or "too_slow") v.Begin(1);
            if (how == "refuses") v.Watering = Evaluation.Refuse("afraid");
            if (how == "fails") v.Bo.TryFail(v.Bo.CurrentToken, "forgot");
            if (how == "too_slow") v.At(7);
            end = how == "refuses" ? Assert.Single(v.Begin(1).Ended) : how is "fails" or "too_slow" ? v.Settle() : v.Book.Withdraw(1, "bo", v.Bo);
        }
        Assert.Equal((DealEnd.Broken, reason), (end!.End, end.Reason));
        Assert.Equal((DeedEffect.Broken, DeedEffect.None), (v.Tell(end), v.Tell(end)));
        Assert.Empty(v.Agenda.Capture().Activities);
        Assert.Empty(v.Book.Settle(v.Bo));
    }

    [Fact]
    public void TheSameChoreForSomeoneElseIsAnotherJob()
    {
        using var v = new Village();
        v.Promise();
        v.At(4);
        v.Finish();
        // 에이다에게 약속한 시간이 왔는데 클레오가 다른 화단을 부탁한다. 이름이 같다고 에이다의 시간을 쓰지 않는다.
        var cleo = v.Offer(v.Ask(2, "b", "cleo"));
        Assert.Equal((OfferStatus.Countered, "own_plan", 6L), (cleo.Status, cleo.Reason, cleo.Deal!.StartsAt));
        var same = v.Offer(v.Ask(3, "a", "cleo"));
        Assert.Equal((OfferStatus.Countered, 6L), (same.Status, same.Deal!.StartsAt));
        Assert.Equal(OfferStatus.Started, v.Begin(1).Status);
        Assert.Equal(OfferStatus.Booked, v.Agree(2, "cleo").Status);
        v.At(6);
        v.Finish();
        Assert.Equal(1, v.Settle().Deal.Offer.Id);
        Assert.Equal(OfferStatus.Started, v.Begin(2).Status);
        Assert.Equal(("b", "cleo"), (v.Bo.Execution.Current!.TargetId, v.Bo.Execution.Current.Order.RequesterId));
    }

    [Fact]
    public void TheBoardAndTheHostStillDecideWhenTheHourComes()
    {
        var board = new WorkBoard();
        using var bo = new NpcAgent("bo", board: board);
        var agenda = new SharedAgenda();
        var book = new PromiseBook(agenda);
        Opportunity[] options = [new("water", "a", new("day", 0), _ => Evaluation.Allow(30, "dry"), new(2))];
        Assert.Equal(OfferStatus.Booked, book.Offer(bo, new(1, "ada", "bo", "water", "a") { StartsAt = 3 }, options, Yes).Status);
        agenda.AdvanceTo(3);
        bo.AdvanceTo(3);
        using (board.TryReserve("a", "player"))
            Assert.Equal((OfferStatus.Unavailable, "reserved"), (book.Begin(1, bo, options, Yes) is var held ? (held.Status, held.Reason) : default));
        Assert.Equal("invalid", book.Begin(1, bo, options, _ => false).Reason);
        Assert.Null(bo.Execution.Current);
        Assert.Equal(OfferStatus.Started, book.Begin(1, bo, options, Yes).Status);
        Assert.Equal("bo", board.OwnerOf("a"));
    }

    [Fact]
    public void ACorruptOrMismatchedSaveIsRejected()
    {
        using var v = new Village();
        v.Offer(v.Ask(1));
        v.Offer(v.Ask(2, "b") with { StartsAt = 8 });
        v.At(4);
        v.Finish();
        v.Offer(new(3, "cleo", "bo", "cart") { Urgency = 9 });
        var (saved, agenda) = (Json(v.Book.Capture()), Json(v.Agenda.Capture()));
        Assert.Equal([DealStage.Countered, DealStage.Booked, DealStage.Running], saved.Deals.Select(d => d.Stage));
        PromiseBook Load(PromiseBookSnapshot book) => PromiseBook.Restore(book, SharedAgenda.Restore(agenda), v.Bo);
        Assert.Equal(saved.Deals, Load(saved).Deals);

        void Bad(int index, Func<Deal, Deal> change) => Assert.Throws<InvalidDataException>(() =>
            Load(saved with { Deals = saved.Deals.Select((d, i) => i == index ? change(d) : d).ToArray() }));
        Bad(0, d => d with { Stage = DealStage.Booked });
        Bad(0, d => d with { Stage = (DealStage)9 });
        Bad(0, d => d with { Until = d.StartsAt });
        Bad(0, d => d with { Offer = d.Offer with { Id = 9 } });
        Bad(0, d => d with { Offer = d.Offer with { Id = 2 } });
        Bad(0, d => d with { Offer = d.Offer with { Requester = "bo" } });
        Bad(0, d => d with { Offer = null! });
        Bad(0, _ => null!);
        Bad(1, d => d with { Offer = d.Offer with { TargetId = "c" } });
        Bad(1, d => d with { Offer = d.Offer with { Requester = "dan" } });
        Bad(1, d => d with { StartsAt = d.StartsAt + 1, Until = d.Until + 1 });
        Bad(1, d => d with { ActivityId = 99 });
        Bad(2, d => d with { OrderId = d.OrderId + 1000 });
        Bad(2, d => d with { Offer = d.Offer with { Requester = "ada" } });
        Bad(2, d => d with { Late = true });
        Assert.Throws<InvalidDataException>(() => Load(saved with { Tick = 5 }));
        Assert.Throws<InvalidDataException>(() => Load(saved with { Deals = saved.Deals.Where(d => d.Stage != DealStage.Booked).ToArray() }));
        var item = agenda.Activities.Single();
        Assert.Throws<InvalidDataException>(() => SharedAgenda.Restore(agenda with { Activities = [item with { PromisedTo = "bo" }] }));
        Assert.Throws<InvalidDataException>(() => SharedAgenda.Restore(agenda with { Activities = [item with { PromisedTo = null }] }));
    }

    [Fact]
    public void NoPublicApiMakesADeed()
    {
        var makers = new[] { typeof(ActionRunner).Assembly, typeof(PromiseBook).Assembly }.Distinct().SelectMany(a => a.GetExportedTypes())
            .SelectMany(t => t.GetMethods()).Where(m => m.ReturnType == typeof(Deed) && m.Name is not ("get_LastDeed" or "get_Deed"));
        Assert.Empty(makers.Select(m => m.DeclaringType!.Name + "." + m.Name));
        Assert.Empty(typeof(Deed).GetConstructors());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARepeatedConfirmationNeverAcceptsAnotherHour(bool reload)
    {
        using var v = new Village();
        void Load() { if (reload) v.Reload(); }
        var first = v.Offer(v.Ask(1)).Deal!;
        Assert.True(v.Agenda.TryPlan(1, "bath", "bo", 4, 7));
        var moved = v.Agree(first);
        Assert.Equal((OfferStatus.Countered, 7L, 9L), (moved.Status, moved.Deal!.StartsAt, moved.Deal.Until));
        Load();
        // 4시에 동의한 요청이 다시 도착했다.
        Assert.Equal(OfferStatus.Ignored, v.Agree(first).Status);

        // 시작 시각은 같아도 더 오래 걸리면 다른 제안이다.
        v.Water = new(3);
        var longer = v.Agree(Json(moved.Deal));
        Assert.Equal((OfferStatus.Countered, "changed", 7L, 10L), (longer.Status, longer.Reason, longer.Deal!.StartsAt, longer.Deal.Until));
        v.Water = new(2);
        var back = v.Agree(longer.Deal).Deal!;
        Assert.Equal((7L, 9L), (back.StartsAt, back.Until));
        Load();
        foreach (var old in new[] { first, moved.Deal, longer.Deal }) Assert.Equal(OfferStatus.Ignored, v.Agree(old).Status);
        Assert.Single(v.Agenda.Capture().Activities);
        Assert.Equal(OfferStatus.Booked, v.Agree(back).Status);
        Assert.Equal(OfferStatus.Ignored, v.Agree(back).Status);
    }

    [Theory]
    [InlineData("completed", DealEnd.Kept, 90)]
    [InlineData("forgot", DealEnd.Broken, 10)]
    [InlineData("goal_expired", DealEnd.Broken, 10)]
    [InlineData("asked_too_late", DealEnd.Excused, 50)]
    public void SavingBeforeOrAfterTheEndGivesTheSameResult(string how, DealEnd expected, int trust)
    {
        object Live(bool saveFirst)
        {
            using var v = new Village();
            if (how == "asked_too_late") v.Water = new(2, NeedsConsent: true);
            v.Offer(v.Ask(1) with { StartsAt = 4, Until = 7 });
            v.At(4);
            v.Finish();
            Assert.Equal(OfferStatus.Started, v.Begin(1).Status);
            if (saveFirst) v.Reload();
            v.At(how == "completed" ? 6 : how == "forgot" ? 5 : 7);
            if (how == "completed") v.Finish();
            if (how == "forgot") Assert.True(v.Bo.TryFail(v.Bo.CurrentToken, "forgot"));
            // 증거는 저장되지 않으므로 결과를 전하기 전에는 저장할 수 없다.
            Assert.Throws<InvalidOperationException>(() => v.Book.Capture());
            var end = v.Settle();
            Assert.Equal(expected == DealEnd.Excused, end.Deed == null);
            if (end.Deed != null) v.Tell(end);
            v.Reload();
            Assert.Empty(v.Book.Settle(v.Bo));
            if (end.Deed != null)
            {
                using var ada = NpcAgent.Restore("village", "ada", Json(v.Ada.Capture("village")));
                Assert.Equal(DeedEffect.None, ada.ObserveDeed(99, end.Deed, 40));
            }
            Assert.Equal((expected, trust), (end.End, v.Ada.Trust.Get("bo")));
            return (end.End, end.Reason, end.Deed?.Status, end.Deed?.Reason, end.Deed?.Version, end.Deed?.Tick, v.Ada.Bonds.Sum(b => b.Open.Count));
        }
        Assert.Equal(Live(false), Live(true));
    }

    [Fact]
    public void AnEditedOrOldDecisionBlamesNobody()
    {
        using var v = new Village();
        v.Promise();
        var request = new AgendaRequest(v.Options[^1], "cleo", 90);
        Assert.True(v.Bo.TryAnswer(v.Agenda, request, v.Options, Yes, out var decision));   // 0~3이라 약속과 겹치지 않는다.
        long id = v.Book.Find(1)!.ActivityId!.Value;
        Assert.True(v.Agenda.TryCancel(id));
        Assert.Empty(v.Book.Drop(v.Bo, decision with { Held = [new HeldWork("water", id, null, null, "made up")] }));
        Assert.Equal((DealEnd.Excused, "cancelled"), (v.Settle() is var end ? (end.End, end.Reason) : default));

        using var w = new Village();
        w.Promise();
        w.At(3);
        var (bo, agenda, book) = (w.Bo.Capture("village"), w.Agenda.Capture(), w.Book.Capture());
        Assert.True(w.Bo.TryAnswer(w.Agenda, request, w.Options, Yes, out var old));
        using var again = NpcAgent.Restore("village", "bo", bo);
        var plans = SharedAgenda.Restore(agenda);
        var loaded = PromiseBook.Restore(book, plans, again);
        Assert.True(plans.TryCancel(loaded.Find(1)!.ActivityId!.Value));
        Assert.Empty(loaded.Drop(again, old));
        Assert.Equal(DealEnd.Excused, Assert.Single(loaded.Settle(again)).End);
    }

    [Fact]
    public void ARunningPromiseAnswersOnlyToTheWorkerWhoStartedIt()
    {
        using var v = new Village(busy: false);
        v.Offer(v.Ask(1));
        using var copy = NpcAgent.Restore("village", "bo", Json(v.Bo.Capture("village")));
        Assert.Throws<ArgumentException>(() => v.Book.Settle(copy));
        Assert.Throws<ArgumentException>(() => v.Book.Cancel(1, copy));
        // 이미 결과를 알 수 없게 된 일을 뒤늦게 거둔다고 새 잘못이 되지는 않는다.
        v.Bo.Stop("cutscene");
        Assert.Equal((DealEnd.Excused, null), (v.Book.Withdraw(1, "bo", v.Bo) is { } end ? (end.End, end.Deed) : default));
    }

    [Theory]
    [InlineData(6, 3, "occupied")]
    [InlineData(4, 5, "changed")]
    public void ALateOrLongerJobDoesNotEatTheNextBooking(long at, long ticks, string reason)
    {
        using var v = new Village();
        v.Water = new(3);
        v.Promise();
        Assert.True(v.Agenda.TryPlan(9, "nap", "bo", 7, 10));
        v.At(at);
        v.Finish();
        Assert.True(v.Bo.TryStart(v.Bo.Decide([v.Options[^1]]), Yes));
        v.Water = new(ticks);
        var (state, deal) = (v.State, v.Book.Find(1));
        var reply = v.Begin(1);
        Assert.Equal((OfferStatus.Unavailable, reason, state, deal), (reply.Status, reply.Reason, v.State, v.Book.Find(1)));
        v.Water = new(1);   // 남은 시간에 들어가면 다시 시도할 수 있다.
        Assert.Equal(OfferStatus.Started, v.Begin(1).Status);
        Assert.NotNull(v.Agenda.Find(9));
    }

    [Fact]
    public void ALateApprovalDoesNotEatTheNextBooking()
    {
        using var v = new Village();
        v.Water = new(3, NeedsConsent: true);
        Assert.Equal(OfferStatus.Booked, v.Offer(v.Ask(1) with { StartsAt = 4 }).Status);
        Assert.True(v.Agenda.TryPlan(9, "nap", "bo", 8, 11));
        v.At(4);
        v.Finish();
        Assert.Equal(OfferStatus.Started, v.Begin(1).Status);
        v.At(5);
        Assert.Empty(v.Book.Settle(v.Bo));   // 지금 승인하면 8에 끝난다.
        var token = v.Bo.CurrentToken;
        v.At(6);
        var end = v.Settle();
        Assert.Equal((DealEnd.Excused, "occupied", null), (end.End, end.Reason, end.Deed));
        Assert.False(v.Bo.TryApprove(token, Yes));
        Assert.NotNull(v.Agenda.Find(9));
    }

    [Fact]
    public void ReservedTimeIsNotAFinishedJob()
    {
        using var v = new Village();
        v.Promise();
        v.At(4);
        long id = v.Book.Find(1)!.ActivityId!.Value;
        Assert.False(v.Agenda.TryComplete(id, _ => true));
        Assert.False(v.Agenda.TryInviteGuest(id, "bo", "cleo"));
        Assert.NotNull(v.Agenda.Find(id));
    }

    [Fact]
    public void ABookingWithoutItsReservationOrAJobWithoutItsWorkerIsNotRestored()
    {
        using var v = new Village();
        v.Promise();
        var (book, agenda) = (Json(v.Book.Capture()), Json(v.Agenda.Capture()));
        Assert.Throws<InvalidDataException>(() => PromiseBook.Restore(book, SharedAgenda.Restore(agenda with { Activities = [] }), v.Bo));
        v.At(4);
        v.Finish();
        v.Begin(1);
        (book, agenda) = (Json(v.Book.Capture()), Json(v.Agenda.Capture()));
        Assert.Throws<InvalidDataException>(() => PromiseBook.Restore(book, SharedAgenda.Restore(agenda)));
        // 순번과 이름만 맞고 대상은 지어냈다. 끝난 일의 순번은 대상이 맞아도 증거가 되지 않는다.
        var forged = book with { Deals = [book.Deals[0] with { Offer = book.Deals[0].Offer with { TargetId = "b" } }] };
        Assert.Throws<InvalidDataException>(() => PromiseBook.Restore(forged, SharedAgenda.Restore(agenda), v.Bo));
        Assert.NotNull(PromiseBook.Restore(book, SharedAgenda.Restore(agenda), v.Bo));
        Assert.True(v.Bo.TryCancel(v.Bo.CurrentToken));
        foreach (var saved in new[] { forged, book })
            Assert.Throws<InvalidDataException>(() => PromiseBook.Restore(saved, SharedAgenda.Restore(agenda), v.Bo));
    }

    [Fact]
    public void AnAgendaSavedBeforePromisesStillLoads()
    {
        const string old = """{"Tick":0,"LastId":1,"Activities":[{"Id":1,"ActionId":"spa","Organizer":"nuri","StartsAt":2,"Until":6,"Guests":{},"GuestsOptional":true,"Insisted":true}]}""";
        var agenda = SharedAgenda.Restore(JsonSerializer.Deserialize<SharedAgendaSnapshot>(old)!);
        Assert.Equal((null, null, true), (agenda.Find(1)!.PromisedTo, agenda.Find(1)!.TargetId, agenda.Find(1)!.Insisted));
        Assert.Empty(new PromiseBook(agenda).Deals);
    }

    private sealed class Model(int pick) : IDialogueModel
    {
        public string? Forced;
        public IReadOnlyList<string>? Lines;
        public Task<string?> GenerateAsync(DialoguePrompt prompt, CancellationToken token)
        {
            Lines = prompt.Lines;
            return Task.FromResult<string?>(Forced ?? prompt.Lines![pick]);
        }
    }

    private static async Task<string?> Say(Village v, SpeechAnswer? answer, string? forced = null, Action? meanwhile = null, bool named = true, bool task = false, string voice = "존댓말")
    {
        var chat = new Conversation("bo", "ada");
        chat.Hear("ada", "화단에 물 좀 줄래요?");
        var scene = new SpeechScene(new("보", "무던함", voice), "ada", "에이다", "울타리 옆이다")
        {
            WhileWorking = true,
            Facts = new(s => s switch
            {
                { Kind: SpeechSubjectKind.Action, Id: "water" } => task ? new("물 주기") : new("화단", SpeechLabelForm.Place),
                { Kind: SpeechSubjectKind.Action, Id: "mend" } => new("울타리 수리"),
                { Kind: SpeechSubjectKind.Time, Id: "4" } when named => new("저녁"),
                _ => null
            }) { Answer = answer }
        };
        var turn = v.Bo.TryBeginSpeech(chat, scene, new DialogueService(new Model(0) { Forced = forced }));
        if (turn == null) return null;
        await turn.Ready;
        meanwhile?.Invoke();
        return v.Bo.TryPresentSpeech(turn, chat, scene, out var line) ? line!.Text : null;
    }

    // 이전 장부에는 닫히지 않은 제안이 남아 있다. 새로 불러온 NPC가 그것을 근거로 말하면 안 된다.
    [Fact]
    public async Task AnAnswerFromBeforeTheLoadIsNotSpoken()
    {
        using var v = new Village();
        var counter = v.Offer(v.Ask(1)).Speech;
        v.Reload();
        Assert.Null(await Say(v, counter));
        var booked = v.Agree(1).Speech;
        Assert.Null(await Say(v, counter));
        Assert.Equal("저녁에 화단에 갈게요.", await Say(v, booked));
        v.Reload();
        Assert.Null(await Say(v, booked));
        Assert.Equal(DealStage.Booked, v.Book.Find(1)!.Stage);
    }

    [Fact]
    public async Task OnlyARealOfferOrPromiseIsSpoken()
    {
        using var v = new Village();
        var counter = v.Offer(v.Ask(1)).Speech;
        Assert.Equal("지금은 울타리 수리 때문에 화단에는 못 가지만 저녁에는 갈 수 있어요.", await Say(v, counter));
        Assert.Equal("지금은 울타리 수리 때문에 화단에는 못 가지만 나중에는 갈 수 있어요.", await Say(v, counter, named: false));
        Assert.Equal("지금은 울타리 수리 때문에 물 주기는 못 하지만 저녁에는 할 수 있어.", await Say(v, counter, task: true, voice: "반말"));
        // 아직 약속이 아니므로 가겠다고 말하지 못하고, 말했다고 약속이 되지도 않는다.
        var state = v.State;
        Assert.Null(await Say(v, counter, forced: "저녁에 화단에 갈게요."));
        Assert.Equal(DealStage.Countered, v.Book.Find(1)!.Stage);
        Assert.Equal(state, v.State);

        var booked = v.Agree(1).Speech;
        Assert.Null(await Say(v, counter));
        Assert.Equal("저녁에 화단에 갈게요.", await Say(v, booked));
        Assert.Null(await Say(v, booked, forced: "저녁에 화단에 갈게요.", meanwhile: () => v.Book.Withdraw(1, "ada", v.Bo)));
        Assert.Null(await Say(v, booked));

        var refused = v.Offer(v.Ask(2) with { Until = 5 }).Speech;
        Assert.Equal("울타리 수리 때문에 화단에는 못 가요.", await Say(v, refused));
        var now = v.Offer(v.Ask(3) with { Urgency = 90 });
        Assert.Equal((OfferStatus.Started, "울타리 수리 대신 화단에 갈게요."), (now.Status, await Say(v, now.Speech)));
    }
}
