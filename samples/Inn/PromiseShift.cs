using System.Text.Json;
using Npc.Autonomy;
using Npc.Decision;
using Npc.Execution;

namespace Inn;

// 부탁한 사람의 다음 선택까지 이어지는 작은 예제. 게임은 관측한 결과만 주고 선택은 Decide에 맡긴다.
public static class PromiseShift
{
    public sealed record Result(string Before, string After, int Trust, int Effects);

    public static Result Play(string game, string solo, string together, string? target, bool outgoing, DealEnd outcome, bool reload)
    {
        var persona = new Persona("다미", "존댓말", new Trait(outgoing ? "협업을 즐김" : "혼자 하는 편",
            new Dictionary<string, int> { ["teamwork"] = outgoing ? 10 : -10 }));
        var host = new NpcAgent("dami") { Persona = persona };
        var helper = new NpcAgent("nuri");
        var agenda = new SharedAgenda();
        var book = new PromiseBook(agenda);
        var duty = new Opportunity(together, target, new Goal("work", 0), _ => Evaluation.Allow(30, "needed"),
            new ActionPolicy(Duration: 1));
        Opportunity[] jobs = [duty];
        string Choose() => host.Decide([
            new Opportunity(solo, null, duty.Goal, duty.Evaluate),
            duty with { Partner = helper.Id, Qualities = new Dictionary<string, int> { ["teamwork"] = 100 } }
        ]).Selected!.Id;

        void Advance(long tick)
        {
            host.AdvanceTo(tick);
            helper.AdvanceTo(tick);
            agenda.AdvanceTo(tick);
        }

        static T Copy<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value))!;
        void Load()
        {
            if (!reload) return;
            var (a, b) = (Copy(host.Capture(game)), Copy(helper.Capture(game)));
            var (calendar, promises) = (Copy(agenda.Capture()), Copy(book.Capture()));
            host.Dispose();
            helper.Dispose();
            host = NpcAgent.Restore(game, "dami", a);
            host.Persona = persona;
            helper = NpcAgent.Restore(game, "nuri", b);
            agenda = SharedAgenda.Restore(calendar);
            book = PromiseBook.Restore(promises, agenda, helper);
        }

        try
        {
            string before = Choose();
            // 대화에서 확정한 부탁 하나. 평소 기억만으로 새 부탁을 만들지 않는다.
            var offer = new JobOffer(1, host.Id, helper.Id, duty.Id, duty.TargetId) { StartsAt = 2 };
            var answer = book.Offer(helper, offer, jobs, _ => true);
            if (answer.Status != OfferStatus.Booked) throw new InvalidOperationException(answer.Reason);
            Load();
            int effects = 0;
            Advance(2);
            DealResult end;
            if (outcome == DealEnd.Excused) end = book.Cancel(offer.Id, helper)!;
            else if (outcome == DealEnd.Broken) end = book.Withdraw(offer.Id, helper.Id, helper)!;
            else
            {
                if (book.Begin(offer.Id, helper, jobs, _ => true).Status != OfferStatus.Started)
                    throw new InvalidOperationException("Could not begin the agreed work.");
                Advance(3);
                if (!helper.TryComplete(helper.CurrentToken, a => a.ActionId == duty.Id && a.TargetId == duty.TargetId))
                    throw new InvalidOperationException("The requested job did not finish.");
                effects++;
                end = book.Settle(helper).Single();
            }
            if (end.End != outcome || book.Settle(helper).Count != 0 || agenda.Capture().Activities.Count != 0)
                throw new InvalidOperationException("Unexpected settlement.");
            if (end.Deed != null) host.ObserveDeed(host.Journal.LastId + 1, end.Deed, 20);
            Load();
            if (end.Deed != null && host.ObserveDeed(host.Journal.LastId + 1, end.Deed, 20) != DeedEffect.None)
                throw new InvalidOperationException("The same event changed trust twice.");
            return new(before, Choose(), host.Trust.Get(helper.Id), effects);
        }
        finally { host.Dispose(); helper.Dispose(); }
    }
}
