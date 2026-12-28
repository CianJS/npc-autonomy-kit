using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npc.Autonomy;
using Npc.Decision;
using Npc.Memory;

public static class LifePort
{
    public static Opportunity[] Duties(int pressure) => new Opportunity[]
    {
        new("weed", "plot:1", new Goal("garden", 0), _ => Evaluation.Allow(55, "weeds"),
            new Npc.Execution.ActionPolicy(Duration: 3), ExperienceKey: "weed"),
        new("return-book", "library:loan3", new Goal("repay", 10), _ => pressure >= 75
            ? Evaluation.Allow(pressure, "loan due") : Evaluation.Block("loan current"),
            new Npc.Execution.ActionPolicy(Duration: 1), ExperienceKey: "return-book")
    };

    public static void Main()
    {
        // A neighbor lends tools. A witness did not borrow anything and owes no favor.
        using var gardener = new NpcAgent("gardener");
        using var witness = new NpcAgent("baker", preferences: new Dictionary<string, int> { ["repay"] = 100 });
        var loan = new Experience(1, 0, "neighbor", "borrow", 90, Lifetime: 6, TargetId: "gardener");
        gardener.Observe(loan, 15, new EmotionChange("grateful", 30, 4));
        witness.Observe(new Experience(1, 0, "neighbor", "borrow", 90, Lifetime: 6, TargetId: "gardener", Perception: PerceptionType.Witness));
        var world = new Dictionary<string, int> { ["seeds"] = 1 };
        var routine = new Goal("daily", 0);
        Plan Choose(NpcAgent villager) => villager.Decide(new Opportunity[] {
            new Opportunity("give-seeds", "neighbor", new Goal("repay", 5), s =>
                s.Facts["seeds"] > 0 && villager.Journal.Recall("neighbor", "borrow", perception: PerceptionType.Direct).Count > 0
                ? Evaluation.Allow(villager.Trust.Get("neighbor") + villager.Emotions.Get("neighbor", "grateful"), "loan")
                : Evaluation.Block("no-loan"), new(Duration: 1)),
            new Opportunity("tend", "garden", routine, _ => Evaluation.Allow(75, "weeds"))
        }, world);
        if (Choose(witness).Selected?.Id != "tend") throw new Exception("Witness assumed debt");
        gardener.Remember("spring", new(2, 0, "neighbor", "wildflower", 20, TargetId: "gardener"));
        var saved = PortSave.RoundTrip(gardener.Capture("village"));
        using var resident = NpcAgent.Restore("village", "gardener", saved);
        resident.AdvanceTo(2);
        var favor = Choose(resident);
        if (favor.Selected?.Id != "give-seeds" || !resident.TryStart(favor, _ => true))
            throw new Exception("Forgot lender");
        resident.AdvanceTo(3);
        if (!resident.TryComplete(resident.CurrentToken, _ => world["seeds"] > 0)) throw new Exception("Missing gift");
        world["seeds"]--;
        resident.Observe(new Experience(3, 3, "neighbor", "returned", 75, TargetId: "gardener"), resolves: 1);
        resident.AdvanceTo(4);
        world["seeds"]++;
        if (Choose(resident).Selected?.Id != "tend" || resident.Trust.Get("neighbor") != 65)
            throw new Exception("A resolved loan must not be repaid again");
        if (!resident.TryMarkMentioned("spring", 2) || resident.TryMarkMentioned("spring", 2)
            || witness.Recollections.Count != 0) throw new Exception("Wrong memories of spring");
        Console.WriteLine("Life: only the borrower returned the favor, once, after a save");
        FestivalNews.Verify();
        DroppedGroceries.Verify();
        LostCat.Verify();
        LeakyRoof.Verify();
        BirthdayGift.Verify();
        CarryingPots.Verify();
        GrandmothersRiver.Verify();
        EmptyNet.Verify();
        HardClay.Verify();
        HarvestDay.Verify();
        FenceTalk.Verify();
        FreeAfternoon.Verify();
        GoatOnTheCliff.Verify();
    }
}

#nullable enable
// Cleo's goat is stuck on a cliff while a villager has a fence to mend. Every villager gets the same offers.
// Each one is defined once. That definition decides whether they climb and is also what the dialogue model is told about them.
public static class GoatOnTheCliff
{
    private static readonly Trait Grateful = new Trait("은혜를 잊지 않음", feelings: new Dictionary<string, int> { ["고마움"] = 100 }, manner: "고마운 마음에 살갑게 대함"),
        Honest = new Trait("거짓말을 싫어함", memories: new Dictionary<string, int> { ["lied"] = -100 }, manner: "속은 일이 남아 말이 짧음");
    private static readonly Persona Ada = new Persona("에이다", "존댓말", new Trait("겁이 많은 정원사", new Dictionary<string, int> { ["danger"] = -60 }), Grateful, Honest),
        Bo = new Persona("보", "존댓말", new Trait("모험을 즐기는 나무꾼", new Dictionary<string, int> { ["danger"] = 40 }), Grateful, Honest);

    // A SIMULATED model: it only shows what reached the prompt.
    private sealed class Listener : IDialogueModel
    {
        public string Heard = "";
        public Task<string?> GenerateAsync(DialoguePrompt prompt, CancellationToken token)
        {
            Heard = prompt.Messages![0].Content;
            return Task.FromResult<string?>("네, 듣고 있어요.");
        }
    }

    private static string Day(Persona who, string past, string asker, bool reload)
    {
        var npc = new NpcAgent("villager") { Persona = who };
        var agenda = new SharedAgenda();
        var mend = new Opportunity("mend", "fence", new Goal("day", 0), _ => Evaluation.Allow(30, "loose board"), new Npc.Execution.ActionPolicy(Duration: 2));
        var climb = new Opportunity("climb", "goat", new Goal("day", 0), _ => Evaluation.Allow(50, "goat is stuck"), new Npc.Execution.ActionPolicy(Duration: 2))
            { Qualities = new Dictionary<string, int> { ["danger"] = 80 } };
        if (past == "helped") npc.Observe(new Experience(1, 0, "cleo", "helped", 40, TargetId: "villager"), feeling: new EmotionChange("고마움", 80, 1));
        if (past == "lied" || past == "confessed") npc.Observe(new Experience(1, 0, "cleo", "lied", 90, TargetId: "villager"));
        if (past == "confessed") npc.Observe(new Experience(2, 0, "cleo", "confessed", 50, TargetId: "villager"), resolves: 1);
        agenda.TryPlan(1, "mend", npc.Id, 0, 4);
        if (reload)
        {
            var saved = PortSave.RoundTrip(npc.Capture("village"));
            npc.Dispose();
            npc = NpcAgent.Restore("village", "villager", saved);
            npc.Persona = who;
        }
        var model = new Listener();
        var chat = new Conversation(npc.Id, asker);
        chat.Hear(asker, "염소를 구하러 가 줄래요?");
        var scene = new SpeechScene(npc.Persona!.Profile, asker, "이웃", "울타리 옆에 있다");
        var turn = npc.TryBeginSpeech(chat, scene, new DialogueService(model)) ?? throw new Exception("Life goat: could not talk");
        turn.Ready.GetAwaiter().GetResult();
        if (!npc.TryPresentSpeech(turn, chat, scene, out _) || !model.Heard.Contains(who.Traits[0].Description)) throw new Exception("Life goat: someone else spoke");
        var tone = model.Heard.Contains(Grateful.Manner!) ? "warm" : model.Heard.Contains(Honest.Manner!) ? "curt" : "plain";
        bool climbs = npc.TryAnswer(agenda, new AgendaRequest(climb, asker), new[] { mend }, _ => true, out var answer);
        if (climbs != (npc.Execution.Current?.ActionId == "climb") || climbs != (agenda.Find(1) == null)) throw new Exception("Life goat: said one thing and did another");
        npc.Dispose();
        return answer.Answer + ":" + answer.Total + "/" + tone;
    }

    public static void Verify()
    {
        foreach (var (what, who, past, asker, expected) in new[] {
            ("ada", Ada, "", "cleo", "Defer:2/plain"), ("bo", Bo, "", "cleo", "Accept:82/plain"),
            ("ada_was_helped_by_cleo", Ada, "helped", "cleo", "Accept:82/warm"), ("ada_was_helped_but_dan_asks", Ada, "helped", "dan", "Defer:2/plain"),
            ("bo_was_lied_to_by_cleo", Bo, "lied", "cleo", "Decline:-8/curt"), ("bo_was_lied_to_but_dan_asks", Bo, "lied", "dan", "Accept:82/plain"),
            ("bo_heard_cleo_confess", Bo, "confessed", "cleo", "Accept:82/plain") })
        {
            foreach (bool reload in new[] { false, true })
            {
                var run = Day(who, past, asker, reload);
                if (run != expected) throw new Exception($"Life goat: {what} (reload={reload}): {run}");
            }
            Console.WriteLine($"CHARACTER_PASS Life {what} [{expected}] restored=continuous model=simulated");
        }
    }
}
#nullable restore

// Ada books her own afternoon, then Bo asks for help with a cart. The game only lists what is possible and when, and carries out what she decides.
// How lonely she is, the weather, how much Bo's cart matters and what she thinks of him settle the rest.
public static class FreeAfternoon
{
    private static string Day(int lonely, bool storm, int trustsBo, int urgency, bool reload)
    {
        var ada = new NpcAgent("ada", new[] { new Need("company", Level: lonely) });
        var agenda = new SharedAgenda();
        Opportunity Job(string id, int score, Npc.Execution.ActionPolicy policy) =>
            new Opportunity(id, null, new Goal("day", 0), _ => Evaluation.Allow(score, "could do"), policy);
        // The bakery is across the field. A storm is a risk she weighs, not a locked door.
        var tea = Job("tea", storm ? -60 : 20, new Npc.Execution.ActionPolicy(Duration: 2) { Serves = new Npc.Execution.Relief("company", 80) });
        var mend = Job("mend", 30, new Npc.Execution.ActionPolicy(Duration: 2));
        var known = new[] { tea, mend };
        var cart = new AgendaRequest(Job("cart", 40, new Npc.Execution.ActionPolicy(Duration: 4)), "bo", urgency);
        var log = new List<string>();
        long askAt = 2;
        for (int tick = 0; tick <= 12; tick++)
        {
            ada.AdvanceTo(tick);
            agenda.AdvanceTo(tick);
            if (ada.Execution.Current is { Remaining: 0 } job && ada.TryComplete(ada.CurrentToken, _ => true))
            {
                log.Add(job.ActionId + "@" + tick);
                if (job.ActionId != "cart") agenda.TryComplete(1, a => a.ActionId == job.ActionId);
            }
            if (tick == 0)
            {
                var slot = ada.ChoosePlan(agenda, new[] { new PlanSlot(tea, 8, 11), new PlanSlot(tea, 4, 7), new PlanSlot(mend, 4, 7) }).Selected!.Slot;
                if (!agenda.TryPlan(1, slot.Activity.Id, ada.Id, slot.StartsAt, slot.Until)) throw new Exception("Life afternoon: could not book");
                log.Add("plan:" + slot.Activity.Id + "@" + slot.StartsAt);
            }
            if (tick == 1) ada.Observe(new Experience(1, tick, "bo", "last-harvest", 10), trustsBo);
            if (tick == askAt)
            {
                ada.TryAnswer(agenda, cart, known, _ => true, out var answer);
                log.Add(answer.Answer + ":" + answer.Reason);
                // Bo only comes back when she said when. Asking every tick would not change her mind.
                if (answer.RetryAt is { } later) askAt = later;
            }
            if (ada.Execution.Current == null && agenda.FindConflict(ada.Id, tick, tick + 1) is { } plan)
                ada.Pursue(new[] { plan.ActionId == "tea" ? tea : mend }, _ => true);
            if (!reload) continue;
            var saved = PortSave.RoundTrip(ada.Capture("village"));
            ada.Dispose();
            ada = NpcAgent.Restore("village", "ada", saved);
            agenda = SharedAgenda.Restore(PortSave.RoundTrip(agenda.Capture()));
        }
        ada.Dispose();
        return string.Join(" ", log);
    }

    public static void Verify()
    {
        void Check(string what, string expected, int lonely = 70, bool storm = false, int trustsBo = 0, int urgency = 0)
        {
            foreach (bool reload in new[] { false, true })
            {
                var run = Day(lonely, storm, trustsBo, urgency, reload);
                if (run != expected) throw new Exception($"Life afternoon: {what} (reload={reload}): {run}");
            }
            Console.WriteLine($"AFTERNOON_PASS Life {what} [{expected}] restored=continuous");
        }
        const string visit = "plan:tea@4 Defer:own_plan tea@6 Accept:free cart@11", helps = " Accept:outweighs cart@6";
        Check("lonely", visit);
        Check("lonely_cart_blocks_the_road", "plan:tea@4" + helps, urgency: 60);
        Check("lonely_trusts_bo", "plan:tea@4" + helps, trustsBo: 40, urgency: 20);
        Check("lonely_distrusts_bo", visit, trustsBo: -10, urgency: 60);
        Check("content", "plan:mend@4" + helps, lonely: 0);
        Check("lonely_in_a_storm", "plan:mend@4" + helps, storm: true);
        Check("hurt_by_bo", "plan:mend@4 Decline:unwilling mend@6", lonely: 0, trustsBo: -45);
    }
}

#nullable enable
// Ada talks over the fence while she weeds. What she brings up depends on who listens and what really happened to her, and the weeding goes on.
public static class FenceTalk
{
    private const string Water = "보가 물을 길어 온다고 해 놓고 오지 않아 속상하다", Festival = "축제 소식을 듣고 나니 사람들과 어울리고 싶다",
        Asked = "할머니 부탁으로 화단의 잡초를 뽑고 있다", Own = "화단이 걱정돼서 잡초를 뽑고 있다";

    // A SIMULATED model: it repeats the motive it was given, so a shown line proves what reached the prompt. It says nothing about real generation.
    private sealed class Echo : IDialogueModel
    {
        public bool LeakedId { get; private set; }
        public Task<string?> GenerateAsync(DialoguePrompt prompt, CancellationToken token)
        {
            foreach (var message in prompt.Messages!)
                foreach (char c in message.Content) LeakedId |= c < 128 && char.IsLetter(c);
            foreach (var line in prompt.Messages![0].Content.Split('\n'))
                if (line.StartsWith("[내 속마음] ")) return Task.FromResult<string?>(line.Substring(8) + ".");
            return Task.FromResult<string?>("네, 듣고 있어요.");
        }
    }

    private static string? Tell(SpeechCue cue)
    {
        switch (cue.Kind)
        {
            case SpeechCueKind.Conflict: return Water;
            case SpeechCueKind.Goal: return Festival;
            default: return cue.RequesterId == "grandma" ? Asked : Own;
        }
    }

    private static SpeechScene Scene(string listener) => new SpeechScene(new SpeechProfile("에이다", "정 많은 정원사", "존댓말"),
        listener, listener == "bo" ? "보" : "할머니", "울타리 옆 화단에 있다") { WhileWorking = true, OnlyNewMotive = true, Motive = Tell };

    // Tick 0: Bo promises water. Tick 1: he keeps or drops it, the crier may pass by, and Ada starts ten ticks of weeding.
    private static NpcAgent Morning(bool festival, bool dropped, bool asked)
    {
        var bo = new NpcAgent("bo");
        var ada = new NpcAgent("ada", new[] { new Need("company", Triggers: new Dictionary<string, int> { ["festival"] = 60 }) });
        var water = new Opportunity("carry-water", "well", new Goal("favour", 0), _ => Evaluation.Allow(50, "sure"), new Npc.Execution.ActionPolicy(Duration: 1));
        var weed = new Opportunity("weed", "flowerbed", new Goal("garden", 0), _ => Evaluation.Allow(40, "weeds"), new Npc.Execution.ActionPolicy(Duration: 10));
        if (!bo.TryStart(bo.Decide(new[] { water }, request: water.Id, requester: "ada"), _ => true)) throw new Exception("Life talk: Bo never agreed");
        bo.AdvanceTo(1);
        ada.AdvanceTo(1);
        if (!(dropped ? bo.TryCancel(bo.CurrentToken, "forgot") : bo.TryComplete(bo.CurrentToken, _ => true))) throw new Exception("Life talk: no result");
        ada.ObserveDeed(1, bo.LastDeed!, 40);
        bo.Dispose();
        if (festival) ada.Observe(new Experience(2, 1, "crier", "festival", 20));
        var plan = ada.Decide(new[] { weed });
        if (asked) plan = ada.Decide(new[] { weed }, request: weed.Id, requester: "grandma");
        if (!ada.TryStart(plan, _ => true)) throw new Exception("Life talk: no weeding");
        ada.AdvanceTo(3);
        return ada;
    }

    private static string Talk(NpcAgent ada, string listener, IDialogueModel model, Action? during = null)
    {
        var chat = new Conversation(ada.Id, listener);
        var turn = ada.TryBeginSpeech(chat, Scene(listener), new DialogueService(model));
        if (turn == null) return "-";
        during?.Invoke();
        turn.Ready.GetAwaiter().GetResult();
        if (!ada.TryPresentSpeech(turn, chat, Scene(listener), out var line)) return "dropped";
        return line!.Text == Water + "." ? "water" : line.Text == Festival + "." ? "festival" : line.Text == Asked + "." ? "asked" : line.Text == Own + "." ? "own" : line.Text;
    }

    private static string Finish(NpcAgent ada)
    {
        ada.AdvanceTo(10);
        if (ada.TryComplete(ada.CurrentToken, _ => true)) throw new Exception("Life talk: finished early");
        ada.AdvanceTo(11);
        var token = ada.CurrentToken;
        if (!ada.TryComplete(token, _ => true) || ada.TryComplete(token, _ => true)) throw new Exception("Life talk: weeding was lost or repeated");
        var deed = ada.LastDeed!;
        return $"{deed.ActionId}@{deed.Tick}/{deed.Status}";
    }

    private static (string Lines, string End, string State) Day(string listener, bool festival, bool dropped, bool asked, bool reload)
    {
        var ada = Morning(festival, dropped, asked);
        var model = new Echo();
        var lines = "";
        for (int i = 0; i < 4; i++)
        {
            lines += (i == 0 ? "" : ">") + Talk(ada, listener, model);
            if (!reload) continue;
            var saved = PortSave.RoundTrip(ada.Capture("village"));
            ada.Dispose();
            ada = NpcAgent.Restore("village", "ada", saved);
        }
        if (model.LeakedId) throw new Exception("Life talk: an internal id reached the model");
        var state = ada.Execution.Version + " " + ada.CurrentGoal + " " + ada.Trust.Get("bo") + " " + string.Join(",", ada.UsedMotives);
        var end = Finish(ada);
        ada.Dispose();
        return (lines, end, state);
    }

    public static void Verify()
    {
        void Check(bool ok, string what) { if (!ok) throw new Exception("Life talk: " + what); }
        using var unspoken = Morning(true, true, true);
        var silent = Finish(unspoken);
        Check(silent == "weed@11/Completed", "wrong weeding: " + silent);
        foreach (var (name, listener, festival, dropped, asked, expected) in new[] {
            ("dropped_to_bo", "bo", true, true, true, "water>festival>asked>-"), ("kept_to_bo", "bo", true, false, true, "festival>asked>->-"),
            ("dropped_to_grandma", "grandma", true, true, true, "festival>asked>->-"), ("no_news_to_bo", "bo", false, true, true, "water>asked>->-"),
            ("own_idea_to_grandma", "grandma", true, true, false, "festival>own>->-") })
        {
            var live = Day(listener, festival, dropped, asked, reload: false);
            Check(live.Lines == expected, $"{name} was {live.Lines}, expected {expected}");
            Check(live.End == silent, name + ": talking changed the weeding");
            Check(live == Day(listener, festival, dropped, asked, reload: false), name + ": same inputs diverged");
            Check(live == Day(listener, festival, dropped, asked, reload: true), name + ": loading changed what she says");
            Console.WriteLine($"MOTIVE_PASS Life {name} lines={live.Lines} work={live.End} restored=continuous model=simulated");
        }

        using var busy = Morning(false, false, true);
        Check(busy.TryBeginSpeech(new Conversation("ada", "grandma"), Scene("grandma") with { WhileWorking = false }, new DialogueService(new Echo())) == null, "talked although work forbids it");
        Check(Talk(busy, "grandma", new Echo(), () => Finish(busy)) == "dropped" && busy.UsedMotives.Count == 0, "spoke of weeding that was over");
        Console.WriteLine("MOTIVE_PASS Life not_while_working=silent weeding_over_meanwhile=dropped ids_in_prompt=0");
    }
}
#nullable restore

// A villager's day with needs, a plan, an unasked favour that needs a yes, a neighbour's promise, a snapped line and lessons together.
// The game only writes the Village. NpcDriver keeps the order of finishing, effects, learning, retrying and choosing.
public static class HarvestDay
{
    private sealed class Village : INpcWorld
    {
        // The one thing that differs between two runs.
        public bool OwnerSaysYes = true, SeesGoat = true, Snaps, RiverEmpty, Forgets, ShopOpen = true, FriendHome = true;
        public int Flour = 1, RiverShutAt = -1, RiverGoneAt = -1;

        public int Tick, Fish, Pies, LastEvent;
        private int coins = 2, apples, trip, garden, goat;
        private bool loose;
        public readonly List<string> Ledger = new List<string>();
        public WorkBoard Board = new WorkBoard();
        public NpcDriver Ada = null!, Bo = null!;

        // Tokens whose job is over: finished, interrupted, cancelled, retried or from before a load. None may ever do anything again.
        private readonly HashSet<Guid> over = new HashSet<Guid>();
        private readonly Dictionary<string, Guid> running = new Dictionary<string, Guid>();
        public int Finished, Refused;

        private void Track()
        {
            foreach (var actor in new[] { Ada, Bo })
            {
                if (running.TryGetValue(actor.Agent.Id, out var before) && before != Guid.Empty && before != actor.Agent.CurrentToken) over.Add(before);
                running[actor.Agent.Id] = actor.Agent.CurrentToken;
            }
        }

        private void TryOldTokens()
        {
            foreach (var actor in new[] { Ada, Bo })
            {
                var (version, entries) = (actor.Agent.Execution.Version, Ledger.Count);
                foreach (var token in over)
                {
                    if (actor.TryFinish(token) || actor.TryFail(token, "again") || actor.TryApprove(token)) throw new Exception("Life day: an old token worked");
                    Refused += 3;
                }
                if (actor.Agent.Execution.Version != version || Ledger.Count != entries) throw new Exception("Life day: an old token changed something");
            }
        }

        public void Dawn()
        {
            Ada = new NpcDriver(new NpcAgent("ada", new[] { new Need("company", Rise: 5) }, board: Board,
                preferences: new Dictionary<string, int> { ["animals"] = 15 }), this);
            Bo = new NpcDriver(new NpcAgent("bo", board: Board), this);
        }

        public void Next(int tick)
        {
            Tick = tick;
            Ada.Agent.AdvanceTo(tick);
            Bo.Agent.AdvanceTo(tick);
            TryOldTokens();
            if (tick == 2)
            {
                (loose, goat) = (true, ++LastEvent);
                if (SeesGoat) Ada.Agent.Observe(new Experience(goat, tick, "goat", "loose", 60, Perception: PerceptionType.Witness));
            }
            if (tick == 6 || tick == 15) trip = tick;
            if (tick == 9 || tick == 17) garden = tick;
            var token = Ada.Agent.CurrentToken;
            if (tick == 3 && Ada.Agent.Execution.Current is { Phase: Npc.Execution.ActionPhase.AwaitingConsent })
            {
                if (OwnerSaysYes ? !Ada.TryApprove(token) : !Ada.Agent.TryCancel(token, "declined")) throw new Exception("Life day: the answer got lost");
            }
            if (Snaps && Ada.Agent.Execution.Current is { ActionId: "river", Remaining: 0, Retries: 0, Phase: Npc.Execution.ActionPhase.Running })
            {
                Snaps = false;
                // If the river was closed by now, there is nothing to try again and the trip is free for the lake at once.
                bool stands = tick != RiverShutAt && tick != RiverGoneAt;
                if (Ada.TryFail(token, "snapped") != stands || Ada.Agent.Execution.Current is { Phase: Npc.Execution.ActionPhase.RetryWait } != stands ||
                    (Ada.Agent.CurrentToken != Guid.Empty) != stands || Ada.Agent.Lessons.Count != 0 || Board.OwnerOf("trip:" + trip) != null)
                    throw new Exception("Life day: wrong end of the snapped line");
            }
            if (Forgets && garden == 9 && Bo.Agent.Execution.Current is { Remaining: 0 }) Bo.TryFail(Bo.Agent.CurrentToken, "forgot");
            Ada.Step(tick);
            Bo.Step(tick);
            Track();
            TryOldTokens();
        }

        public IReadOnlyList<Opportunity> Options(NpcAgent npc)
        {
            Opportunity Job(string id, string target, string goal, int ticks, Func<NpcInput, bool> open, int score, string? teaches = null) =>
                new Opportunity(id, target, new Goal(goal, 0), i => open(i) ? Evaluation.Allow(score, "open") : Evaluation.Block("closed"),
                    new Npc.Execution.ActionPolicy(ticks, Cooldown: 0, MaxRetries: id == "river" ? 1 : 0) { Teaches = teaches });
            string bed = "garden:" + garden;
            if (npc.Id == "bo") return new[] { Job("water", bed, "help", 2, i => garden > 0 && i.RequestedId == "water", 20) };

            var pie = new Goal("pie", 0) { Aim = new Aim(new[] { new FactRange("pies") }) };
            Opportunity Step(string id, int ticks, int cost, FactRange[] needs, params FactChange[] changes) =>
                Job(id, id, "pie", ticks, _ => true, 50) with { Goal = pie, Step = new PlanStep(needs, changes, cost) };
            var jobs = new List<Opportunity> {
                Job("rest", "porch", "day", 1, _ => true, 15),
                Step("pick", 1, 1, Array.Empty<FactRange>(), new FactChange("apples", 1)),
                Step("buy-flour", 1, 1, new[] { new FactRange("coins", 2) }, new FactChange("flour", 1), new FactChange("coins", -2)),
                Step("mill", 2, 2, Array.Empty<FactRange>(), new FactChange("flour", 1)),
                Step("bake", 2, 2, new[] { new FactRange("apples"), new FactRange("flour") }, new FactChange("pies", 1)),
                Job("river", "trip:" + trip, "fish", 1, _ => trip > 0, 45, "fish:river"),
                Job("lake", "trip:" + trip, "fish", 1, _ => trip > 0, 40, "fish:lake"),
                Job("ask-bo", "bo", "garden", 1, _ => garden > 0 && Board.OwnerOf(bed) == null, 45)
                    with { Partner = "bo", Asks = new Errand(Bo.Agent, "water", bed) },
                Job("water", bed, "garden", 2, _ => garden > 0, 30),
                Job("visit", "friend", "day", 1, _ => true, 10) with { Policy = new Npc.Execution.ActionPolicy(1, Cooldown: 0) { Serves = new Npc.Execution.Relief("company", 80) } }
            };
            if (goat > 0) jobs.Add(Job("catch", "goat", "animals", 1, _ => loose, 0)
                with { Incident = new Incident(goat, Within: 6), Policy = new Npc.Execution.ActionPolicy(1, Cooldown: 0, NeedsConsent: true) });
            if (Tick == RiverGoneAt) jobs.RemoveAll(j => j.Id == "river");
            return jobs;
        }

        public IReadOnlyDictionary<string, int>? Facts(NpcAgent npc) => new Dictionary<string, int>
            { ["apples"] = apples, ["flour"] = Flour, ["coins"] = coins, ["pies"] = Pies };

        public bool Allows(NpcAgent npc, Npc.Execution.Activity job) => job.ActionId switch
        {
            "buy-flour" => ShopOpen && coins >= 2, "bake" => apples > 0 && Flour > 0, "catch" => loose, "visit" => FriendHome,
            "river" => trip > 0 && Tick != RiverShutAt, "lake" => trip > 0, "water" => garden > 0, _ => true
        };

        public int Apply(NpcAgent npc, Npc.Execution.Deed deed)
        {
            bool done = deed.Status == Npc.Execution.EndStatus.Completed;
            if (!over.Add(running[npc.Id])) throw new Exception("Life day: two effects for one token");
            Finished++;
            if (deed.ActionId != "rest") Ledger.Add(Tick + ":" + (npc.Id == "bo" ? "bo." : "") + (done ? deed.ActionId : deed.Reason));
            if (deed.RequesterId == "ada") Ada.Agent.ObserveDeed(++LastEvent, deed, 60);
            if (!done) return 0;
            switch (deed.ActionId)
            {
                case "pick": apples++; break;
                case "buy-flour": coins -= 2; Flour++; break;
                case "mill": Flour++; break;
                case "bake": apples--; Flour--; Pies++; break;
                case "catch": loose = false; break;
                case "water": garden = 0; break;
                case "lake": trip = 0; Fish++; return 40;
                case "river":
                    trip = 0;
                    if (RiverEmpty) return -80;
                    Fish += 3;
                    return 60;
            }
            return 0;
        }

        public void Reload()
        {
            Board = new WorkBoard();
            foreach (var old in new[] { Ada, Bo })
            {
                var token = old.Agent.CurrentToken;
                var saved = PortSave.RoundTrip(old.Agent.Capture("life"));
                old.Agent.Dispose();
                var next = new NpcDriver(NpcAgent.Restore("life", old.Agent.Id, saved, Board), this);
                if (old.TryFinish(token) || next.TryFinish(token)) throw new Exception("Life day: callback from before the load");
                if (old == Ada) Ada = next; else Bo = next;
            }
            Track();
        }
    }

    private static (string Ledger, string State, int Fish, int Pies, int Finished) Run(Action<Village> change, bool reload, out int refused)
    {
        var village = new Village();
        change(village);
        village.Dawn();
        for (int tick = 0; tick <= 20; tick++)
        {
            village.Next(tick);
            if (reload) village.Reload();
        }
        string Mind(NpcAgent n)
        {
            var text = n.Execution.Version + " " + n.Execution.Current + " " + n.Execution.Last + " " + string.Join(",", n.Lessons) + " " + n.Trust.Get("bo");
            foreach (var need in n.Needs) text += " " + need.Id + need.Level;
            foreach (var bond in n.Bonds) text += " " + bond.PartnerId + bond.LastDeed + "/" + bond.Open.Count;
            return text;
        }
        var state = Mind(village.Ada.Agent) + " | " + Mind(village.Bo.Agent) + " | events=" + village.LastEvent;
        village.Ada.Agent.Dispose();
        village.Bo.Agent.Dispose();
        refused = village.Refused;
        return (string.Join(" ", village.Ledger), state, village.Fish, village.Pies, village.Finished);
    }

    public static void Verify()
    {
        void Check(string what, Action<Village> change, string ledger, int fish = 6)
        {
            var run = Run(change, false, out int refused);
            if (run.Ledger != ledger || run.Fish != fish || run.Pies != 1) throw new Exception("Life day: " + what + ": " + run);
            if (Run(change, false, out _) != run || Run(change, true, out _) != run) throw new Exception("Life day: loading or repeating changed " + what + ": " + run);
            Console.WriteLine("DRIVER_PASS Life " + what + " [" + run.Ledger + "] fish=" + run.Fish +
                " finished=" + run.Finished + " old_tokens_refused=" + refused + " restored=continuous");
        }
        const string pie = "1:pick 4:catch 5:bake", noon = " 10:ask-bo 11:visit 12:bo.water", evening = " 18:ask-bo 20:bo.water";
        Check("fine", _ => { }, pie + " 7:river" + noon + " 16:river" + evening);
        Check("owner_says_no", v => v.OwnerSaysYes = false, "1:pick 4:bake 7:river" + noon + " 16:river" + evening);
        Check("goat_unseen", v => v.SeesGoat = false, "1:pick 3:bake 7:river" + noon + " 16:river" + evening);
        Check("line_snapped", v => v.Snaps = true, pie + " 9:river" + noon + " 16:river" + evening);
        Check("river_empty", v => v.RiverEmpty = true, pie + " 7:river" + noon + " 16:lake" + evening, fish: 1);
        Check("bo_forgot", v => v.Forgets = true, pie + " 7:river 10:ask-bo 11:visit 12:bo.forgot 14:water 16:river 19:water");
        Check("no_flour", v => v.Flour = 0, "1:buy-flour 2:pick 4:catch 6:bake 7:river" + noon + " 16:river" + evening);
        Check("no_flour_shop_shut", v => (v.Flour, v.ShopOpen) = (0, false), "2:mill 4:catch 5:pick 7:bake 8:river" + noon + " 16:river" + evening);
        Check("friend_away", v => v.FriendHome = false, pie + " 7:river 10:ask-bo 12:bo.water 16:river" + evening);
        // Pairs with line_snapped: the river is closed when the line snaps, or gone when it is time to try again. The good trip to the lake is what she repeats.
        Check("line_snapped_river_shut", v => (v.Snaps, v.RiverShutAt) = (true, 7), pie + " 8:lake" + noon + " 16:lake" + evening, fish: 2);
        Check("line_snapped_river_gone_before_retry", v => (v.Snaps, v.RiverGoneAt) = (true, 8), pie + " 9:lake" + noon + " 16:lake" + evening, fish: 2);
    }
}

// The villager comes back from the river with nothing. If he thinks about it right away he tries the lake next time. If he first mends his net for
// a while, the evening no longer tells him what went wrong, even though the net is back on its hook by then.
public static class EmptyNet
{
    private static (string Log, string Trips, int Level, long MendedAt) Day(bool netWaiting, bool mendsFirst, bool mayMend, bool reload)
    {
        long mendedAt = -1;
        string trips = "";
        var log = new List<string>();
        var npc = new NpcAgent("villager", board: new WorkBoard());
        Opportunity Job(string id, int score, int ticks, string teaches) => new Opportunity(id, id, new Goal("day", 0), _ => Evaluation.Allow(score, "free"),
            new Npc.Execution.ActionPolicy(Duration: ticks, Cooldown: 0) { Teaches = teaches });
        var fishing = new[] { Job("river", 40, 1, "river:summer"), Job("lake", 30, 1, null!) };
        var mending = new[] { Job("mend", 10, 3, null!) };
        bool Valid(Npc.Execution.Activity a) => mayMend || a.ActionId != "mend";
        void Check(bool ok, string what) { if (!ok) throw new Exception("Life net: " + what + ": " + string.Join(" ", log)); }
        void Step()
        {
            log.Add(npc.Tick + ":" + npc.Execution.Current + "/" + npc.Execution.Suspended + "/" + string.Join(",", npc.Lessons) + "/" + npc.Execution.Version);
            if (!reload) return;
            var (old, paused) = (npc.CurrentToken, npc.SuspendedToken);
            var saved = PortSave.RoundTrip(npc.Capture("village"));
            npc.Dispose();
            npc = NpcAgent.Restore("village", "villager", saved, new WorkBoard());
            Check(!npc.TryComplete(old, _ => true) && !npc.TryResume(paused, _ => true), "a token from before the load");
        }
        void MendAWhile()
        {
            Check(npc.Execution.Suspended != null ? npc.TryResume(npc.SuspendedToken, Valid) : npc.TryStart(npc.Decide(mending), Valid), "did not mend");
            Step();
            npc.AdvanceTo(npc.Tick + 1);
            Check(npc.TryPause(npc.CurrentToken), "did not hang the net up");
            Step();
        }
        void Fish()
        {
            Check(npc.TryStart(npc.Decide(fishing), Valid), "stayed at home");
            Step();
            npc.AdvanceTo(npc.Tick + 1);
            var spot = npc.Execution.Current!.ActionId;
            Check(spot == "river" ? npc.TryFail(npc.CurrentToken, "no fish") : npc.TryComplete(npc.CurrentToken, Valid), "wrong trip");
            trips += (trips == "" ? "" : ",") + spot;
        }

        if (netWaiting) MendAWhile();
        Fish();
        var trip = npc.LastDeed!;
        if (mendsFirst) MendAWhile();
        else if (!mayMend) Check(!npc.TryStart(npc.Decide(mending), Valid), "mended against the rules");
        Check(npc.LearnFrom(trip, -60) != mendsFirst, "learned from the wrong job, or not at all");
        Check(!npc.LearnFrom(trip, -60) && npc.Lessons.Count == (mendsFirst ? 0 : 1), "a late or repeated thought changed something");
        Step();
        Fish();
        if (npc.Execution.Suspended != null)
        {
            Check(npc.TryResume(npc.SuspendedToken, Valid), "forgot the net");
            Step();
            npc.AdvanceTo(npc.Tick + npc.Execution.Current!.Remaining);
            Check(npc.TryComplete(npc.CurrentToken, Valid), "did not finish the net");
            mendedAt = npc.Tick;
        }
        Step();
        int level = npc.Lessons.Count == 0 ? 0 : npc.Lessons[0].Level;
        npc.Dispose();
        return (string.Join(" ", log), trips, level, mendedAt);
    }

    public static void Verify()
    {
        string Check(string what, string trips, int level, long mendedAt, bool netWaiting = false, bool mendsFirst = false, bool mayMend = true)
        {
            var run = Day(netWaiting, mendsFirst, mayMend, false);
            if (run.Trips != trips || run.Level != level || run.MendedAt != mendedAt) throw new Exception("Life net: " + what + ": " + run);
            if (Day(netWaiting, mendsFirst, mayMend, false) != run || Day(netWaiting, mendsFirst, mayMend, true) != run)
                throw new Exception("Life net: loading or repeating changed the day: " + run);
            return trips + "/" + level + "/" + (mendedAt < 0 ? "never" : mendedAt.ToString());
        }
        var atOnce = Check("did not learn from the empty river", "river,lake", -15, -1);
        var waiting = Check("a net on its hook spoiled the lesson", "river,lake", -15, 5, netWaiting: true);
        var began = Check("blamed the river after mending", "river,river", 0, 5, mendsFirst: true);
        var resumed = Check("blamed the river after going on with the net", "river,river", 0, 5, netWaiting: true, mendsFirst: true);
        var forbidden = Check("lost the lesson over work that never began", "river,lake", -15, -1, mayMend: false);
        Console.WriteLine($"TIMING_PASS Life trips/level/mended_at at_once={atOnce} net_waiting={waiting} mended_first={began} net_resumed={resumed} mending_forbidden={forbidden} restored=continuous");
    }
}

// The potter let the gardener down and now asks her to dig a bed. She weighs the quarrel and how much it matters.
// How her last hour in the clay went is no reason to refuse, and none to give in.
public static class HardClay
{
    private static (string Log, string Answer) Ask(int score, int past, string asker, bool flooded, bool reload)
    {
        var log = new List<string>();
        var board = new WorkBoard();
        var npc = new NpcAgent("gardener", board: board);
        var potter = new NpcAgent("potter", board: board);
        Opportunity Job(string id, int points, string teaches) => new Opportunity(id, "bed-" + id, new Goal("day", 0),
            _ => Evaluation.Allow(points, "could do"), new Npc.Execution.ActionPolicy(Duration: 1, Cooldown: 0) { Teaches = teaches });
        void Order(NpcAgent who, Opportunity job, string from)
        {
            if (!who.TryStart(who.Decide(new[] { job }, request: job.Id, requester: from), _ => true)) throw new Exception("Life clay: ignored " + job.Id);
        }
        void Step()
        {
            foreach (var who in new[] { npc, potter })
                log.Add(who.Tick + ":" + who.Execution.Current + "/" + string.Join(",", who.Lessons) + "/" + who.Trust.Get("potter") + "/" + who.Execution.Version);
            if (!reload) return;
            var (mine, theirs) = (PortSave.RoundTrip(npc.Capture("village")), PortSave.RoundTrip(potter.Capture("village")));
            npc.Dispose();
            potter.Dispose();
            board = new WorkBoard();
            npc = NpcAgent.Restore("village", "gardener", mine, board);
            potter = NpcAgent.Restore("village", "potter", theirs, board);
        }
        void Finish()
        {
            npc.AdvanceTo(npc.Tick + 1);
            potter.AdvanceTo(npc.Tick);
            if (!npc.TryComplete(npc.CurrentToken, _ => true)) throw new Exception("Life clay: did not finish");
        }

        Order(potter, Job("water", 30, null!), "gardener");
        if (!potter.TryFail(potter.CurrentToken, "forgot") || npc.ObserveDeed(1, potter.LastDeed!, 45) != DeedEffect.Broken) throw new Exception("Life clay: no quarrel");
        Step();
        if (past != 0)
        {
            Order(npc, Job("dig", 50, "dig:clay"), "mayor");
            Finish();
            if (!npc.LearnFrom(npc.LastDeed!, past)) throw new Exception("Life clay: no lesson");
            Step();
        }
        var weed = Job("weed", 20, null!);
        var dig = Job("dig", score, "dig:clay");
        if (flooded) dig = dig with { Evaluate = _ => Evaluation.Block("flooded") };
        string answer;
        if (asker == "potter")
        {
            Order(potter, new Opportunity("ask-gardener", "gardener", new Goal("day", 0), _ => Evaluation.Allow(40, "could help")), "player");
            var asked = potter.Ask(potter.CurrentToken, "ask-gardener", npc, new[] { dig, weed }, "dig", "bed-dig", _ => true);
            answer = asked.Status + ":" + asked.Plan!.Decision.Reason;
        }
        else
        {
            var plan = npc.Decide(new[] { dig, weed }, request: "dig", requester: asker);
            answer = plan.Decision.Command + ":" + plan.Decision.Reason;
            if (!npc.TryStart(plan, _ => true)) throw new Exception("Life clay: did nothing");
        }
        if (npc.Execution.Current == null) npc.Pursue(new[] { weed }, _ => true);
        Step();
        Finish();
        Step();
        answer += ">" + npc.Execution.Last!.ActionId;
        npc.Dispose();
        potter.Dispose();
        return (string.Join(" ", log), answer);
    }

    public static void Verify()
    {
        string Check(string answer, int score, int past, string asker = "potter", bool flooded = false)
        {
            var run = Ask(score, past, asker, flooded, false);
            if (run.Answer != answer) throw new Exception("Life clay: expected " + answer + " for " + score + "/" + past + "/" + asker + ": " + run);
            if (Ask(score, past, asker, flooded, false) != run || Ask(score, past, asker, flooded, true) != run)
                throw new Exception("Life clay: loading or repeating changed the answer: " + run);
            return answer;
        }
        const string yes = "Accepted:could do>dig", no = "Refused:conflict>weed";
        foreach (int past in new[] { 0, -60, 60 }) { Check(yes, 46, past); Check(no, 45, past); }
        var player = Check(yes, 10, -60, asker: "player");
        var wet = Check("Unavailable:flooded>weed", 46, -60, flooded: true);
        Console.WriteLine($"ORDER_PASS Life never_or_badly_or_well potter_46={yes} potter_45={no} player_10_badly={player} flooded={wet} restored=continuous");
    }
}

// Grandmother once sends the villager to fish at the river. Three years later nobody sends anyone, and every villager gets the same two
// choices. Only what really came out of that first day, and what still comes out now, decides where they go.
public static class GrandmothersRiver
{
    private const int Now = 1095;

    private static (string Log, string Trips, int Fish, int Level) Years(string firstDay, string season = "summer", bool driedUp = false, bool closed = false, bool reload = false)
    {
        int lastId = 0, fish = 0;
        bool snaps = firstDay == "snaps";
        var trips = new List<string>();
        var log = new List<string>();
        var npc = new NpcAgent("villager", board: new WorkBoard());
        Opportunity Fish(string spot, int score, string when) => new Opportunity(spot, spot, new Goal("supper", 0), _ => Evaluation.Allow(score, "hungry"),
            new Npc.Execution.ActionPolicy(Duration: 1, Cooldown: 0, MaxRetries: 1) { Teaches = spot + ":" + when });
        // The water belongs to the game. The kit is told nothing about it, only how a finished trip went.
        int Bites(string spot) => npc.Tick < Now ? firstDay == "empty" ? 0 : 5 : spot == "lake" ? 2 : season == "winter" || driedUp ? 0 : 5;
        bool Valid(Npc.Execution.Activity a) => !closed || npc.Tick < Now || a.ActionId != "river";
        void Live(Func<bool> more)
        {
            while (true)
            {
                if (npc.Execution.Current is { Phase: Npc.Execution.ActionPhase.RetryWait, RetryIn: 0 }) npc.TryRetry(npc.CurrentToken, Valid);
                else if (npc.Execution.Current is { Phase: Npc.Execution.ActionPhase.Running, Remaining: 0 } job)
                {
                    var token = npc.CurrentToken;
                    int caught = snaps ? 0 : Bites(job.ActionId);
                    snaps = false;
                    if (npc.Tick < Now && firstDay == "storm") npc.TryCancel(token, "storm");
                    else if (caught == 0) npc.TryFail(token, "no fish");
                    else if (npc.TryComplete(token, Valid)) { if (npc.Tick >= Now) fish += caught; }
                    // While a trip is waiting to be tried again there is nothing to learn yet.
                    int result = caught == 0 ? -40 : caught * 12;
                    bool Learn() => npc.LastDeed != null && npc.LearnFrom(npc.LastDeed, result);
                    bool ended = npc.Execution.Current == null && (npc.Tick >= Now || firstDay != "storm");
                    if (Learn() != ended || Learn() || npc.TryComplete(token, _ => true)) throw new Exception("Life lessons: wrong lesson");
                }
                if (npc.Execution.Current == null && more())
                {
                    npc.Pursue(new[] { Fish("lake", 35, season), Fish("river", 30, season) }, Valid);
                    trips.Add(npc.Execution.Current!.ActionId);
                }
                log.Add(npc.Tick + ":" + npc.Execution.Current + "/" + string.Join(",", npc.Lessons) + "/" + npc.Execution.Version);
                if (reload)
                {
                    var (old, deed) = (npc.CurrentToken, npc.LastDeed);
                    var saved = PortSave.RoundTrip(npc.Capture("village"));
                    npc.Dispose();
                    npc = NpcAgent.Restore("village", "villager", saved, new WorkBoard());
                    if (npc.TryComplete(old, _ => true) || deed != null && npc.LearnFrom(deed, 60)) throw new Exception("Life lessons: evidence from before the load");
                }
                if (npc.Execution.Current == null) return;
                npc.AdvanceTo(npc.Tick + 1);
            }
        }

        if (firstDay == "heard")
            npc.Observe(new Experience(++lastId, 0, "grandmother", "river-is-full", 40, TargetId: "sister", Perception: PerceptionType.Hearsay));
        else
        {
            var river = Fish("river", 30, "summer");
            if (!npc.TryStart(npc.Decide(new[] { river }, request: "river", requester: "grandmother"), Valid)) throw new Exception("Life lessons: did not go");
            Live(() => false);
            npc.Observe(new Experience(++lastId, npc.Tick, "grandmother", "river-is-full", 40, TargetId: "villager"));
        }
        int level = 0;
        foreach (var lesson in npc.Lessons) level = lesson.Level;
        for (int i = 0; i < 80; i++) npc.Observe(new Experience(++lastId, 10 + i * 13, "village", "news", 80, TargetId: "villager"));
        npc.AdvanceTo(Now);
        if (npc.Journal.Recall(kind: "river-is-full", limit: 64).Count != 0) throw new Exception("Life lessons: the first day is still in the journal");
        Live(() => trips.Count < 3);
        npc.Dispose();
        return (string.Join(" ", log), string.Join(",", trips), fish, level);
    }

    public static void Verify()
    {
        string Check(string what, Func<bool, (string Log, string Trips, int Fish, int Level)> live, string trips, int fish, int level)
        {
            var run = live(false);
            if (run.Trips != trips || run.Fish != fish || run.Level != level) throw new Exception("Life lessons: " + what + ": " + run);
            if (live(false) != run || live(true) != run) throw new Exception("Life lessons: loading or repeating changed the years: " + run);
            return trips + "/" + fish + "/" + level;
        }
        const string river = "river,river,river", lake = "lake,lake,lake";
        var full = Check("forgot the good catch", r => Years("full", reload: r), river, 15, 15);
        var snapped = Check("counted the broken line as well", r => Years("snaps", reload: r), river, 15, 15);
        var empty = Check("went back to an empty river", r => Years("empty", reload: r), lake, 6, -10);
        var storm = Check("learned from a trip that never happened", r => Years("storm", reload: r), lake, 6, 0);
        var heard = Check("took a story for an experience", r => Years("heard", reload: r), lake, 6, 0);
        var winter = Check("expected summer fish in winter", r => Years("full", season: "winter", reload: r), lake, 6, 15);
        var dried = Check("kept going to a dry river", r => Years("full", driedUp: true, reload: r), "river,lake,lake", 4, 15);
        var closed = Check("fished where the player forbids it", r => Years("full", closed: true, reload: r), lake, 6, 15);
        Console.WriteLine($"LESSONS_PASS Life trips/fish/first_day full={full} snapped_first={snapped} empty={empty} storm={storm} only_heard={heard} " +
            $"now_winter={winter} dried_up={dried} closed={closed} restored=continuous");
    }
}

// The potter promises to water the garden and may not do it. Later someone wants help with heavy pots.
// The gardener refuses the one who let her down, not everyone, and not when it really matters. Only a watered garden ends the quarrel.
public static class CarryingPots
{
    private static (string Log, string Answer, string Carried, int TrustsPotter, int TrustsGardener) Day(bool keeps = false, string then = "",
        string asker = "potter", int priority = 0, bool reload = false)
    {
        int lastId = 0;
        string answer = "", carried = "";
        var log = new List<string>();
        var board = new WorkBoard();
        var gardener = new NpcAgent("gardener", board: board);
        var potter = new NpcAgent("potter", board: board);
        var baker = new NpcAgent("baker", board: board);
        Npc.Execution.ActionPolicy Takes(int ticks) => new Npc.Execution.ActionPolicy(Duration: ticks, Cooldown: 0);
        Opportunity Water(string bed) => new Opportunity("water", bed, new Goal("day", 0), _ => Evaluation.Allow(30, "dry"), Takes(1));
        Opportunity Ask(string neighbour) => new Opportunity("ask-" + neighbour, neighbour, new Goal("day", 0), _ => Evaluation.Allow(40, "could help"), Takes(1))
            { Partner = neighbour };
        var weed = new Opportunity("weed", "bed", new Goal("day", 0), _ => Evaluation.Allow(20, "weeds"), Takes(2));
        var carry = new Opportunity("carry", "pots", new Goal("day", priority), _ => carried == "" ? Evaluation.Allow(30, "heavy") : Evaluation.Block("done"), Takes(1));
        var garden = new[] { weed, carry };
        // The one who asked learns how it ended. Nobody else does.
        void End(NpcAgent npc, int tick, bool works)
        {
            if (!(npc.Execution.Current is { Remaining: 0 } job) || job.ActionId.StartsWith("ask-")) return;
            var token = npc.CurrentToken;
            if (works ? !npc.TryComplete(token, _ => true) : !npc.TryFail(token, "forgot")) throw new Exception("Life bonds: wrong ending");
            if (npc.TryComplete(token, _ => true)) throw new Exception("Life bonds: completed twice");
            if (works && job.ActionId == "carry") carried += npc.Id + "@" + tick;
            if (npc == potter && job.ActionId == "water") gardener.ObserveDeed(++lastId, npc.LastDeed!, 45);
            else if (npc == gardener && job.Order.RequesterId == "potter") potter.ObserveDeed(++lastId, npc.LastDeed!, 45);
        }
        for (int tick = 0; tick <= 6; tick++)
        {
            foreach (var npc in new[] { gardener, potter, baker }) npc.AdvanceTo(tick);
            foreach (var npc in new[] { gardener, potter, baker }) End(npc, tick, keeps || tick != 2);
            if (tick == 0) gardener.Pursue(new[] { Ask("potter") }, _ => true);
            if (tick == 1 && gardener.Ask(gardener.CurrentToken, "ask-potter", potter, new[] { Water("garden") }, "water", "garden", _ => true).Status != HandoffStatus.Accepted)
                throw new Exception("Life bonds: no promise was made");
            if (tick == 2 && then == "sorry") gardener.Observe(new Experience(++lastId, tick, "potter", "said-sorry", 90, TargetId: "gardener"));
            else if (tick == 2 && then != "") potter.Pursue(new[] { Water(then) }, _ => true);
            var from = asker == "baker" ? baker : potter;
            if (tick == 4 && asker != "mayor") from.Pursue(new[] { Ask("gardener") }, _ => true);
            if (tick == 5)
            {
                if (asker == "mayor")
                {
                    var order = gardener.Decide(garden, request: "carry", requester: "mayor");
                    gardener.TryStart(order, _ => true);
                    answer = order.Decision.Command.ToString();
                }
                else answer = from.Ask(from.CurrentToken, "ask-gardener", gardener, garden, "carry", "pots", _ => true).Status.ToString();
                if (answer == "Refused")
                {
                    from.Pursue(new[] { carry }, _ => true);
                    gardener.Pursue(garden, _ => true);
                    if (gardener.Execution.Current?.ActionId != "weed" || board.OwnerOf("pots") != from.Id) throw new Exception("Life bonds: both or nobody took the pots");
                }
            }
            log.Add(tick + ":" + gardener.Execution.Current?.ActionId + "/" + potter.Execution.Current?.ActionId + "/" + baker.Execution.Current?.ActionId + "/" +
                gardener.Trust.Get("potter") + "/" + board.OwnerOf("pots") + "/" + board.OwnerOf("garden"));
            if (!reload) continue;
            var old = potter.CurrentToken;
            var saved = new[] { gardener, potter, baker };
            board = new WorkBoard();
            for (int i = 0; i < saved.Length; i++)
            {
                var state = PortSave.RoundTrip(saved[i].Capture("village"));
                saved[i].Dispose();
                saved[i] = NpcAgent.Restore("village", state.Execution.NpcId, state, board);
            }
            (gardener, potter, baker) = (saved[0], saved[1], saved[2]);
            if (potter.TryComplete(old, _ => true)) throw new Exception("Life bonds: callback from before the load");
        }
        int trustsPotter = gardener.Trust.Get("potter"), trustsGardener = potter.Trust.Get("gardener");
        foreach (var npc in new[] { gardener, potter, baker })
        {
            log.Add(npc.Execution.Version + " " + npc.Execution.Current + " " + npc.Execution.Last);
            npc.Dispose();
        }
        return (string.Join(" ", log), answer, carried, trustsPotter, trustsGardener);
    }

    public static void Verify()
    {
        string Check(string what, Func<bool, (string Log, string Answer, string Carried, int TrustsPotter, int TrustsGardener)> live,
            string answer, string carried, int trustsPotter, int trustsGardener)
        {
            var run = live(false);
            if (run.Answer != answer || run.Carried != carried || run.TrustsPotter != trustsPotter || run.TrustsGardener != trustsGardener)
                throw new Exception("Life bonds: " + what + ": " + run);
            if (live(false) != run || live(true) != run) throw new Exception("Life bonds: loading or repeating changed the day: " + run);
            return answer + "/" + carried + "/" + trustsPotter + "/" + trustsGardener;
        }
        var kept = Check("refused a reliable neighbour", r => Day(keeps: true, reload: r), "Accepted", "gardener@6", 95, 95);
        var watered = Check("held a grudge although the garden was watered", r => Day(then: "garden", reload: r), "Accepted", "gardener@6", 50, 95);
        var sorry = Check("took words for water", r => Day(then: "sorry", reload: r), "Refused", "potter@6", 5, 50);
        var meadow = Check("took the meadow for the garden", r => Day(then: "meadow", reload: r), "Refused", "potter@6", 5, 50);
        var flood = Check("sulked during a flood", r => Day(priority: 100, reload: r), "Accepted", "gardener@6", 5, 95);
        var baker = Check("made the baker pay for the potter", r => Day(asker: "baker", reload: r), "Accepted", "gardener@6", 5, 50);
        var mayor = Check("ignored the mayor", r => Day(asker: "mayor", reload: r), "Accepted", "gardener@6", 5, 50);
        Console.WriteLine($"BONDS_PASS Life answer/carried/trusts_potter/trusts_gardener kept={kept} watered_later={watered} only_sorry={sorry} wrong_bed={meadow} " +
            $"flood={flood} baker_asks={baker} mayor_orders={mayor} restored=continuous");
    }
}

// A cake or flowers for a birthday: the same total cost, only split differently between the two steps.
// The choice may not depend on the order of the list or of the search. Only a real difference or work already begun changes it.
public static class BirthdayGift
{
    private static (string Log, string Gift) Day(bool reversed = false, int bakeCost = 2, int ovenAt = 0, bool reload = false)
    {
        int cake = 0, flowers = 0, given = 0;
        string gift = "none";
        var log = new List<string>();
        var birthday = new Goal("birthday", 30) { Aim = new Aim(new[] { new FactRange("given") }) };
        Opportunity Step(string id, int duration, int cost, string need, string result) =>
            new Opportunity(id, id, birthday, _ => Evaluation.Allow(10, "could do"), new Npc.Execution.ActionPolicy(Duration: duration, Cooldown: 0))
                { Step = new PlanStep(new[] { new FactRange(need) }, new[] { new FactChange(result, 1) }, cost) };
        var choices = new[] {
            Step("bake", 2, bakeCost, "oven", "cake"), Step("give-cake", 1, 1, "cake", "given"),
            Step("pick-flowers", 2, 1, "meadow", "flowers"), Step("give-flowers", 1, 2, "flowers", "given")
        };
        if (reversed) Array.Reverse(choices);
        var npc = new NpcAgent("villager", board: new WorkBoard());
        for (int tick = 0; tick <= 6; tick++)
        {
            npc.AdvanceTo(tick);
            if (npc.Execution.Current is { Remaining: 0 } job)
            {
                var token = npc.CurrentToken;
                if (!npc.TryComplete(token, _ => true) || npc.TryComplete(token, _ => true)) throw new Exception("Life tie: wrong completion");
                switch (job.ActionId)
                {
                    case "bake": cake++; break;
                    case "pick-flowers": flowers++; break;
                    default: given++; gift = job.ActionId.Substring(5) + "@" + tick; break;
                }
            }
            var step = npc.Pursue(choices, _ => true, new Dictionary<string, int> { ["oven"] = tick >= ovenAt ? 1 : 0, ["meadow"] = 1,
                ["cake"] = cake, ["flowers"] = flowers, ["given"] = given });
            log.Add(tick + ":" + npc.Execution.Current?.ActionId + "/" + npc.Execution.Current?.Remaining + "/" +
                (step.Plan != null && step.Plan.Routes.TryGetValue("birthday", out var route) ? string.Join(">", route) : "-"));
            if (!reload) continue;
            var old = npc.CurrentToken;
            var saved = PortSave.RoundTrip(npc.Capture("village"));
            npc.Dispose();
            npc = NpcAgent.Restore("village", "villager", saved, new WorkBoard());
            if (npc.TryComplete(old, _ => true)) throw new Exception("Life tie: callback from before the load");
        }
        log.Add(npc.Execution.Version + " " + npc.Execution.Last);
        npc.Dispose();
        return (string.Join(" ", log), gift);
    }

    public static void Verify()
    {
        string Check(string what, Func<bool, (string Log, string Gift)> live, string gift, string trace)
        {
            var run = live(false);
            if (run.Gift != gift || !run.Log.StartsWith(trace)) throw new Exception("Life tie: " + what + ": " + run);
            if (live(false) != run || live(true) != run) throw new Exception("Life tie: loading or repeating changed the day: " + run);
            return gift;
        }
        var equal = Check("the order of the search decided", r => Day(reload: r), "cake@3", "0:bake/2/bake>give-cake ");
        var reversed = Check("the order of the list decided", r => Day(reversed: true, reload: r), "cake@3", "0:bake/2/bake>give-cake ");
        var dear = Check("took the dearer way", r => Day(bakeCost: 3, reload: r), "flowers@3", "0:pick-flowers/2/pick-flowers>give-flowers ");
        var cold = Check("baked in a cold oven", r => Day(ovenAt: 99, reload: r), "flowers@3", "0:pick-flowers/2/pick-flowers>give-flowers ");
        var late = Check("dropped the flowers for an equal way", r => Day(ovenAt: 1, reload: r), "flowers@3",
            "0:pick-flowers/2/pick-flowers>give-flowers 1:pick-flowers/1/pick-flowers>give-flowers ");
        Console.WriteLine($"TIE_PASS Life equal={equal} list_reversed={reversed} dear_cake={dear} cold_oven={cold} oven_warm_later={late} restored=continuous");
    }
}

// Rain comes through the roof. The villager minds it or does not, and finds a way with what there is.
// The neighbour decides about the axe, and the game owns every plank, tree and coin.
public static class LeakyRoof
{
    private static (string Log, int FixedAt, int Asked, int Coins, int Trees, int Comfort, int GardenedAt) Day(bool minds = true, bool agrees = true,
        int coins = 6, int moneyAt = -1, bool axeBreaks = false, int giftAt = -1, bool reload = false)
    {
        int leak = 0, trees = 1, planks = 0, axe = 0, neighbourAxe = 1, asked = 0, fixedAt = -1, gardenedAt = -1;
        var log = new List<string>();
        var repair = new Goal("repair", 0) { Aim = new Aim(new[] { new FactRange("leak", 0, 0) }, Need: "comfort") };
        Opportunity Step(string id, int cost, Npc.Execution.ActionPolicy policy, FactRange[] needs, params FactChange[] changes) =>
            new Opportunity(id, id, repair, _ => Evaluation.Allow(10, "could do"), policy) { Step = new PlanStep(needs, changes, cost) };
        FactRange Has(string fact, int amount = 1) => new FactRange(fact, amount);
        FactChange Add(string fact, int amount) => new FactChange(fact, amount);
        Npc.Execution.ActionPolicy Takes(int ticks) => new Npc.Execution.ActionPolicy(Duration: ticks, Cooldown: 0);
        var choices = new[] {
            new Opportunity("garden", "own-plot", new Goal("day", 0), _ => gardenedAt < 0 ? Evaluation.Allow(50, "weeds") : Evaluation.Block("tidy"), Takes(4)),
            Step("patch", 2, Takes(2) with { Serves = new Npc.Execution.Relief("comfort", 80) }, new[] { Has("leak"), Has("planks") },
                new FactChange("leak", 0, Set: true), Add("planks", -1)),
            Step("buy-planks", 5, Takes(1), new[] { Has("coins", 4) }, Add("planks", 1), Add("coins", -4)),
            Step("chop", 2, Takes(2), new[] { Has("axe"), Has("trees") }, Add("planks", 1), Add("trees", -1)),
            Step("return-axe", 1, Takes(1), new[] { Has("axe") }, Add("axe", -1), Add("neighbour_axe", 1)),
            Step("borrow-axe", 1, new Npc.Execution.ActionPolicy(Duration: 1, Cooldown: 20, NeedsConsent: true), new[] { Has("neighbour_axe") },
                Add("axe", 1), Add("neighbour_axe", -1))
        };
        bool Valid(Npc.Execution.Activity a) => a.ActionId switch
        {
            "patch" => leak > 0 && planks > 0, "buy-planks" => coins >= 4, "chop" => axe > 0 && trees > 0,
            "return-axe" => axe > 0, "borrow-axe" => neighbourAxe > 0, _ => gardenedAt < 0
        };
        var npc = new NpcAgent("villager", new[] { new Need("comfort", Triggers: new Dictionary<string, int> { ["leak"] = minds ? 70 : 0 }) }, board: new WorkBoard());
        for (int tick = 0; tick <= 14; tick++)
        {
            npc.AdvanceTo(tick);
            if (tick == 1)
            {
                leak = 1;
                npc.Observe(new Experience(1, tick, "rain", "leak", 30));
            }
            if (tick == moneyAt) coins += 5;
            if (tick == giftAt) planks++;
            var token = npc.CurrentToken;
            if (npc.Execution.Current?.Phase == Npc.Execution.ActionPhase.AwaitingConsent)
            {
                if (agrees ? !npc.TryApprove(token, Valid) : !npc.TryCancel(token, "sorry, I need it")) throw new Exception("Life plan: lost the answer");
            }
            else if (npc.Execution.Current is { Remaining: 0 } job)
            {
                if (job.ActionId == "chop" && axeBreaks)
                {
                    axeBreaks = false;
                    axe--;
                    npc.TryFail(token, "the handle broke");
                }
                else if (npc.TryComplete(token, Valid))
                    switch (job.ActionId)
                    {
                        case "patch": leak = 0; planks--; fixedAt = tick; break;
                        case "buy-planks": coins -= 4; planks++; break;
                        case "chop": trees--; planks++; break;
                        case "return-axe": axe--; neighbourAxe++; break;
                        case "borrow-axe": neighbourAxe--; axe++; break;
                        default: gardenedAt = tick; break;
                    }
                if (npc.TryComplete(token, _ => true)) throw new Exception("Life plan: completed twice");
            }
            var facts = new Dictionary<string, int> { ["leak"] = leak, ["planks"] = planks, ["axe"] = axe, ["neighbour_axe"] = neighbourAxe,
                ["trees"] = trees, ["coins"] = coins };
            var step = npc.Pursue(choices, Valid, facts);
            if (step.Step != PursuitStep.Busy && npc.Execution.Current?.Phase == Npc.Execution.ActionPhase.AwaitingConsent) asked++;
            log.Add(tick + ":" + npc.Execution.Current?.ActionId + "/" + npc.Execution.Current?.Remaining + "/" + npc.CurrentGoal?.Need + "/" +
                (step.Plan != null && step.Plan.Routes.TryGetValue("repair", out var route) ? string.Join(">", route) : "-"));
            if (!reload) continue;
            var saved = PortSave.RoundTrip(npc.Capture("village"));
            npc.Dispose();
            npc = NpcAgent.Restore("village", "villager", saved, new WorkBoard());
            if (npc.TryComplete(token, _ => true)) throw new Exception("Life plan: callback from before the load");
        }
        int comfort = npc.Needs[0].Level;
        log.Add(npc.Execution.Version + " " + npc.Execution.Last + " leak=" + leak + " planks=" + planks + " axe=" + axe);
        npc.Dispose();
        return (string.Join(" ", log), fixedAt, asked, coins, trees, comfort, gardenedAt);
    }

    public static void Verify()
    {
        string Check(string what, Func<bool, (string Log, int FixedAt, int Asked, int Coins, int Trees, int Comfort, int GardenedAt)> live,
            int fixedAt, int asked, int coins, int trees, int gardenedAt, string trace)
        {
            var run = live(false);
            if (run.FixedAt != fixedAt || run.Asked != asked || run.Coins != coins || run.Trees != trees || run.Comfort != 0 ||
                run.GardenedAt != gardenedAt || !run.Log.Contains(trace)) throw new Exception("Life plan: " + what + ": " + run);
            if (live(false) != run || live(true) != run) throw new Exception("Life plan: loading or repeating changed the day: " + run);
            return (fixedAt < 0 ? "never" : fixedAt.ToString()) + "/" + asked + "/" + coins + "/" + trees;
        }
        var agreed = Check("did not borrow, chop and patch", r => Day(reload: r), 7, 1, 6, 0, 10, "1:borrow-axe/1/comfort/borrow-axe>chop>patch ");
        var declined = Check("did not take no for an answer", r => Day(agrees: false, reload: r), 5, 1, 2, 1, 8, "2:buy-planks/1/comfort/buy-planks>patch ");
        var poor = Check("gave the wish up or asked again", r => Day(agrees: false, coins: 0, moneyAt: 8, reload: r), 11, 1, 1, 1, 5, "7://comfort/- 8:buy-planks/1/comfort/");
        var broken = Check("did not find another way after the axe broke", r => Day(axeBreaks: true, reload: r), 8, 1, 2, 1, 11, "5:buy-planks/1/comfort/buy-planks>patch ");
        var gift = Check("kept chopping although planks were there", r => Day(giftAt: 4, reload: r), 6, 1, 6, 1, 9, "4:patch/2/comfort/patch ");
        var calm = Check("repaired what does not bother", r => Day(minds: false, reload: r), -1, 0, 6, 1, 4, "1:garden/3//- ");
        Console.WriteLine($"PLAN_PASS Life fixed_at/asked/coins/trees agreed={agreed} declined={declined} poor_then_paid={poor} axe_broke={broken} planks_given={gift} " +
            $"does_not_mind={calm} restored=continuous");
    }
}

// The player's cat is lost and a villager offers to search. The cat may come home while the offer, the search or the second try waits.
// The player's yes is for the cat they were asked about, not for the next one.
public static class LostCat
{
    private static (string Log, int Offers, int Refused, int FoundAt, int Company, int GardenedAt) Day(int homeAt = -1, int nextAt = -1,
        long? remembers = null, bool reload = false)
    {
        int offers = 0, refused = 0, foundAt = -1, gardenedAt = -1, lost = 0, lastId = 0;
        bool searched = false;
        var log = new List<string>();
        var board = new WorkBoard();
        var npc = new NpcAgent("villager", new[] { new Need("company", Level: 60) }, board: board);
        Experience Seen(int tick, string kind) => new Experience(++lastId, tick, "player", kind, 30, Lifetime: remembers,
            TargetId: "cat", Perception: PerceptionType.Witness);
        for (int tick = 0; tick <= 12; tick++)
        {
            npc.AdvanceTo(tick);
            var token = npc.CurrentToken;
            bool asked = npc.Execution.Current?.Phase == Npc.Execution.ActionPhase.AwaitingConsent;
            if (tick == 1) { npc.Observe(Seen(tick, "cat-lost")); lost = lastId; }
            if (tick == homeAt)
            {
                npc.Observe(Seen(tick, "cat-home"), resolves: lost);
                if (board.OwnerOf("lane") != null) throw new Exception("Life cause: the lane is still reserved");
            }
            if (tick == nextAt) { npc.Observe(Seen(tick, "cat-lost")); lost = lastId; }
            // The player answers one tick after the offer. This host never checks whether the cat is still missing.
            if (asked) { if (!npc.TryApprove(token, _ => true)) refused++; }
            else if (npc.Execution.Current is { Phase: Npc.Execution.ActionPhase.RetryWait, RetryIn: 0 }) npc.TryRetry(token, _ => true);
            else if (npc.Execution.Current is { Phase: Npc.Execution.ActionPhase.Running, Remaining: 0 } job)
            {
                if (job.ActionId == "search" && !searched) { searched = true; npc.TryFail(token, "nothing yet"); }
                else if (!npc.TryComplete(token, _ => true) || npc.TryComplete(token, _ => true)) throw new Exception("Life cause: wrong completion");
                else if (job.ActionId == "search") foundAt = tick;
                else gardenedAt = tick;
            }
            if (tick <= 1 || npc.Execution.Current == null)
            {
                var choices = new List<Opportunity>();
                if (gardenedAt < 0) choices.Add(new Opportunity("garden", "own-plot", new Goal("day", 0), _ => Evaluation.Allow(25, "weeds"),
                    new Npc.Execution.ActionPolicy(Duration: 5, Cooldown: 0)));
                if (lost > 0) choices.Add(new Opportunity("search", "lane", new Goal("day", 0), _ => Evaluation.Allow(-20, "knows the lane"),
                    new Npc.Execution.ActionPolicy(Duration: 1, Cooldown: 0, MaxRetries: 1, RetryDelay: 2, NeedsConsent: true)
                        { Serves = new Npc.Execution.Relief("company", 60) }) { Incident = new Incident(lost, Within: 9) });
                npc.Pursue(choices, _ => true);
                if (npc.Execution.Current?.Phase == Npc.Execution.ActionPhase.AwaitingConsent) offers++;
            }
            log.Add(tick + ":" + npc.Execution.Current?.ActionId + "/" + npc.Execution.Current?.Phase + "/" + npc.Execution.Current?.Remaining +
                "/" + board.OwnerOf("lane") + "/" + npc.Needs[0].Level);
            if (!reload) continue;
            var saved = PortSave.RoundTrip(npc.Capture("village"));
            npc.Dispose();
            npc = NpcAgent.Restore("village", "villager", saved, board = new WorkBoard());
        }
        log.Add(npc.Execution.Version + " " + npc.Execution.Last + " " + npc.CurrentGoal);
        int company = npc.Needs[0].Level;
        npc.Dispose();
        return (string.Join(" ", log), offers, refused, foundAt, company, gardenedAt);
    }

    public static void Verify()
    {
        string Check(string what, int offers, int refused, int foundAt, int company, int gardenedAt, int homeAt = -1, int nextAt = -1, long? remembers = null)
        {
            var run = Day(homeAt, nextAt, remembers);
            if (run.Offers != offers || run.Refused != refused || run.FoundAt != foundAt || run.Company != company || run.GardenedAt != gardenedAt)
                throw new Exception("Life cause: " + what + ": " + run);
            if (Day(homeAt, nextAt, remembers, reload: true) != run) throw new Exception("Life cause: loading changed the day: " + run);
            return offers + "/" + (foundAt < 0 ? "never" : foundAt.ToString()) + "/" + company;
        }
        var missing = Check("did not search again and find it", 1, 0, 6, 0, 10);
        var early = Check("took a yes for a cat that was home", 1, 1, -1, 60, 6, homeAt: 2);
        var waiting = Check("searched again for a cat that was home", 1, 0, -1, 60, 8, homeAt: 4);
        var forgot = Check("searched for a forgotten cat", 1, 0, -1, 60, 8, remembers: 3);
        var another = Check("took a yes for the wrong cat", 2, 1, 7, 0, 11, homeAt: 2, nextAt: 2);
        Console.WriteLine($"CAUSE_PASS Life offers/found_at/company missing={missing} home_before_yes={early} home_before_retry={waiting} forgotten={forgot} another_cat={another} restored=continuous");
    }
}

// The player drops their groceries. A villager may offer a hand, but only the player can accept it.
public static class DroppedGroceries
{
    private static (string Log, int Asked, int Picked, int GardenedAt, int Company) Day(string answer, int company = 60, bool sees = true, bool hurt = false, bool reload = false)
    {
        int scattered = 1, weeds = 1, asked = 0, picked = 0, gardenedAt = -1;
        bool Valid(Npc.Execution.Activity a) => a.ActionId == "pick-up" ? scattered > 0 && !hurt : weeds > 0;
        var choices = new[] {
            new Opportunity("garden", "own-plot", new Goal("day", 0), _ => weeds > 0 ? Evaluation.Allow(25, "weeds") : Evaluation.Block("tidy"),
                new Npc.Execution.ActionPolicy(Duration: 4, Cooldown: 0)),
            new Opportunity("pick-up", "groceries", new Goal("day", 0), _ => scattered == 0 ? Evaluation.Block("nothing left")
                : hurt ? Evaluation.Block("cannot_bend") : Evaluation.Allow(-20, "within reach"),
                new Npc.Execution.ActionPolicy(Duration: 1, Cooldown: 0, NeedsConsent: true) { Serves = new Npc.Execution.Relief("company", 60) })
                { Incident = new Incident(1, Within: 5) }
        };
        var npc = new NpcAgent("villager", new[] { new Need("company", Level: company) }, board: new WorkBoard());
        var log = new List<string>();
        for (int tick = 0; tick <= 10; tick++)
        {
            npc.AdvanceTo(tick);
            var fall = new Experience(1, 1, "player", "dropped-groceries", 10, Perception: PerceptionType.Witness);
            if (sees && tick >= 1 && npc.Observe(fall) != (tick == 1)) throw new Exception("Life: the same fall counted twice");
            if (answer == "self" && tick == 2) scattered = 0;
            // Only the player answers the offer. The villager cannot approve its own help.
            var offer = npc.CurrentToken;
            if (npc.Execution.Current?.Phase == Npc.Execution.ActionPhase.AwaitingConsent)
            {
                if (npc.TryComplete(offer, _ => true)) throw new Exception("Life: helped without consent");
                if (answer == "yes" && tick == 2 && !npc.TryApprove(offer, Valid)) throw new Exception("Life: lost the answer");
                if (answer == "self" && tick == 3 && npc.TryApprove(offer, Valid)) throw new Exception("Life: nothing was left to pick up");
                if (answer == "no" && tick == 2) npc.TryCancel(offer, "no thanks");
            }
            else if (npc.Execution.Current is { Remaining: 0 } job)
            {
                if (!npc.TryComplete(offer, Valid) || npc.TryComplete(offer, _ => true)) throw new Exception("Life: wrong completion");
                if (job.ActionId == "pick-up") { scattered--; picked++; }
                else { weeds--; gardenedAt = tick; }
            }
            var step = npc.Pursue(choices, Valid);
            if (step.Step != PursuitStep.Busy && npc.Execution.Current?.Phase == Npc.Execution.ActionPhase.AwaitingConsent) asked++;
            string why = "";
            if (step.Plan != null)
                foreach (var row in step.Plan.Decision.Trace) if (row.Id == "pick-up") why = row.Evaluation.Reason;
            log.Add(tick + ":" + step.Step + "/" + npc.Execution.Current?.ActionId + "/" + npc.Execution.Current?.Remaining + "/" + why);
            if (!reload) continue;
            var saved = PortSave.RoundTrip(npc.Capture("village"));
            npc.Dispose();
            npc = NpcAgent.Restore("village", "villager", saved, new WorkBoard());
        }
        log.Add(npc.Execution.Version + " " + npc.Execution.Last + " " + npc.CurrentGoal);
        int left = npc.Needs[0].Level;
        npc.Dispose();
        return (string.Join(" ", log), asked, picked, gardenedAt, left);
    }

    public static void Verify()
    {
        var yes = Day("yes");
        var no = Day("no");
        var silent = Day("");
        var self = Day("self");
        var content = Day("yes", company: 0);
        var hurt = Day("yes", hurt: true);
        var away = Day("yes", sees: false);
        void Check((string Log, int Asked, int Picked, int GardenedAt, int Company) run, int asked, int picked, int gardenedAt, int company, string trace, string what)
        {
            if (run.Asked != asked || run.Picked != picked || run.GardenedAt != gardenedAt || run.Company != company || !run.Log.Contains(trace))
                throw new Exception("Life intervention: " + what + ": " + run);
        }
        Check(yes, 1, 1, 6, 0, "1:Interrupted/pick-up/1/within reach 2:Kept/pick-up/1/within reach 3:Resumed/garden/3/", "did not offer help once and return to the garden");
        Check(no, 1, 0, 5, 60, "2:Resumed/garden/3/event_handled", "ignored a refusal");
        Check(silent, 1, 0, 9, 60, "5:Busy/pick-up/1/ 6:Resumed/garden/3/event_stale", "waited forever or helped without an answer");
        Check(self, 1, 0, 6, 60, "3:Resumed/garden/3/", "picked up what was already gone");
        Check(content, 0, 0, 4, 0, "1:Kept/garden/3/no_motive", "helped without a motive");
        Check(hurt, 0, 0, 4, 60, "1:Kept/garden/3/cannot_bend", "offered what it cannot do");
        Check(away, 0, 0, 4, 60, "1:Kept/garden/3/event_unnoticed", "helped with a fall nobody saw");
        foreach (var (answer, live) in new[] { ("yes", yes), ("no", no), ("", silent), ("self", self) })
            if (Day(answer) != live || Day(answer, reload: true) != live) throw new Exception("Life intervention: loading or repeating changed the day: " + live);
        Console.WriteLine($"INTERVENE_PASS Life requests=0 accepted={yes.Picked} declined={no.Picked}of{no.Asked} ignored={silent.Picked}of{silent.Asked} already_done={self.Picked}of{self.Asked} " +
            $"content_asked={content.Asked} hurt_asked={hurt.Asked} away_asked={away.Asked} gardened@{yes.GardenedAt} company={yes.Company} restored=continuous");
    }
}

// The same news reaches two villagers. The game never says who should visit and who should stay in.
public static class FestivalNews
{
    private static readonly Goal Day = new Goal("day", 0);
    private static readonly Opportunity[] Choices = {
        new Opportunity("garden", "own-plot", Day, _ => Evaluation.Allow(50, "weeds"), new Npc.Execution.ActionPolicy(Duration: 3, Cooldown: 0)),
        new Opportunity("visit", "neighbor-door", Day, _ => Evaluation.Allow(20, "nearby"),
            new Npc.Execution.ActionPolicy(Duration: 1, MaxRetries: 1, RetryDelay: 2) { Serves = new Npc.Execution.Relief("company", 70) }),
        new Opportunity("read", "book", Day, _ => Evaluation.Allow(20, "nearby"),
            new Npc.Execution.ActionPolicy(Duration: 1) { Serves = new Npc.Execution.Relief("quiet", 70) })
    };

    private static NpcAgent Villager(string need) => new NpcAgent("villager", new[] {
        new Need(need, Triggers: new Dictionary<string, int> { ["festival-news"] = 70 })
    }, board: new WorkBoard());

    private static string Now(NpcAgent npc) => (npc.CurrentGoal == null ? "-" : npc.CurrentGoal.Need + "@" + npc.CurrentGoal.FormedAt) +
        "/" + npc.Execution.Current?.ActionId + "/" + npc.Needs[0].Level;

    // Tick 1 brings the news. The first knock at tick 2 goes unanswered, the second at tick 5 is answered.
    private static string Live(string need, bool hears, bool reload, out int visits)
    {
        var npc = Villager(need);
        var trace = new List<string>();
        visits = 0;
        npc.Pursue(Choices, _ => true);
        trace.Add(Now(npc));
        for (int tick = 1; tick <= 8; tick++)
        {
            npc.AdvanceTo(tick);
            var news = new Experience(1, 1, "crier", "festival-news", 30);
            if (hears && tick == 1 && (!npc.Observe(news) || npc.Observe(news))) throw new Exception("Life: news counted twice");
            var token = npc.CurrentToken;
            if (npc.Execution.Current is { Phase: Npc.Execution.ActionPhase.RetryWait, RetryIn: 0 })
            {
                if (!npc.TryRetry(token, _ => true)) throw new Exception("Life: could not knock again");
            }
            else if (npc.Execution.Current is { Phase: Npc.Execution.ActionPhase.Running, Remaining: 0 } job)
            {
                bool answered = tick > 2;
                if (job.ActionId == "visit" && !answered) npc.TryFail(token, "nobody home");
                else if (!npc.TryComplete(token, _ => true) || npc.TryComplete(token, _ => true)) throw new Exception("Life: wrong completion");
                else if (job.ActionId == "visit") visits++;
            }
            npc.Pursue(Choices, _ => true);
            trace.Add(Now(npc) + (npc.Execution.Current?.Phase == Npc.Execution.ActionPhase.RetryWait ? "/waiting" : ""));
            if (!reload) continue;
            var saved = PortSave.RoundTrip(npc.Capture("village"));
            npc.Dispose();
            npc = NpcAgent.Restore("village", "villager", saved, new WorkBoard());
        }
        trace.Add(npc.Execution.Version + " " + npc.Execution.Current + " " + npc.Execution.Last);
        npc.Dispose();
        return string.Join(" ", trace);
    }

    public static void Verify()
    {
        var baker = Live("company", true, false, out int visits);
        var hermit = Live("quiet", true, false, out int none);
        var unaware = Live("company", false, false, out int unheard);
        void Check(bool ok, string what, string trace) { if (!ok) throw new Exception("Life needs: " + what + ": " + trace); }

        Check(baker.StartsWith("-/garden/0 company@1/visit/70 company@1/visit/70/waiting company@1/visit/70/waiting company@1/visit/70 -/garden/0 "),
            "a closed door must keep the wish and an open one must end it", baker);
        Check(visits == 1 && none == 0 && unheard == 0, "wrong number of visits", visits + "," + none + "," + unheard);
        Check(hermit.StartsWith("-/garden/0 quiet@1/read/70 -/garden/0 "), "same news, different need, same choice", hermit);
        Check(!unaware.Contains("visit") && unaware.StartsWith("-/garden/0 -/garden/0 "), "acted on news that never arrived", unaware);
        foreach (var (need, live) in new[] { ("company", baker), ("quiet", hermit) })
        {
            Check(Live(need, true, false, out _) == live, "same inputs diverged", live);
            var loaded = Live(need, true, true, out int again);
            Check(loaded == live && again == (need == "company" ? 1 : 0), "loading changed the day", loaded);
        }
        Console.WriteLine("NEEDS_PASS Life same_news baker=visit hermit=read unaware=garden failed_visit_relief=0 visits=1 restored=continuous");
    }
}
