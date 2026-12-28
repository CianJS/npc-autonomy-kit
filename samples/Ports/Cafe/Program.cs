using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Npc.Autonomy;
using Npc.Decision;
using Npc.Emotion;
using Npc.Execution;
using Npc.Memory;

public static class CafePort
{
    public static Opportunity[] Duties(int pressure) => new Opportunity[]
    {
        new("wash-cups", "rack", new Goal("clean-counter", 0), _ => Evaluation.Allow(40, "closing"),
            new Npc.Execution.ActionPolicy(Duration: 3), ExperienceKey: "wash-cups"),
        new("greet", "guest:3", new Goal("welcome", 10), _ => pressure >= 60
            ? Evaluation.Allow(pressure, "waiting guest") : Evaluation.Block("counter clear"),
            new Npc.Execution.ActionPolicy(Duration: 1), ExperienceKey: "greet")
    };

    public static void Main()
    {
        var barista = new ActionRunner("barista");
        var memory = new MemoryJournal().Record(new Experience(1, 0, "cook", "covered", 80, Lifetime: 12));
        var thanks = new EmotionState().Apply(1, 0, "cook", "thanks", 30, 5);
        var help = new ActionRule("help", _ => memory.Recall("cook", "covered").Count > 0
            ? Evaluation.Allow(40 + thanks.Get("cook", "thanks"), "return_help") : Evaluation.Block("unknown"));
        var own = new ActionRule("serve", _ => Evaluation.Allow(60, "customer"));
        var result = new Decider().Decide(new("barista", barista.Observe(null, "counter"), null,
            new Dictionary<string, int>(), Array.Empty<Memory>()), new IActionRule[] { own, help });
        if (result.SelectedId != "help" || !barista.TryStart(result, new(Duration: 2), _ => true))
            throw new Exception("Cafe: expected help");
        barista.AdvanceTo(2);
        if (!barista.TryComplete(barista.CurrentToken, _ => true) || memory.AdvanceTo(12).Recall().Count != 0)
            throw new Exception("Cafe: completion or expiry failed");
        Console.WriteLine("Cafe: helped the cook and expired the memory");

        var clerk = new NpcAgent("clerk");
        Opportunity[] tasks = {
            new("brew", "ticket", new Goal("rush", 25, StartsAt: 1), _ => Evaluation.Allow(60, "order")),
            new("wash", "cup", new Goal("hygiene", 0), _ => Evaluation.Allow(75, "dirty"))
        };
        if (clerk.Decide(tasks).Selected?.Id != "wash") throw new Exception("Rush started early");
        using var cleaner = new NpcAgent("cleaner", 1, preferences: new Dictionary<string, int> { ["hygiene"] = 15 });
        if (cleaner.Decide(tasks).Selected?.Id != "wash") throw new Exception("Cafe: ignored hygiene");
        clerk.AdvanceTo(1);
        var rush = clerk.Decide(tasks);
        if (rush.Selected?.Id != "brew" || !clerk.TryStart(rush, _ => true)
            || !clerk.TryComplete(clerk.CurrentToken, _ => true)) throw new Exception("Ticket not served");

        var shift = new WorkBoard();
        using var waiter = new NpcAgent("waiter", 1, shift);
        using (shift.TryReserve("ticket", "player"))
        {
            if (waiter.Decide(tasks).Selected?.Id != "wash") throw new Exception("Cafe: duplicate order");
        }
        if (!waiter.TryStart(waiter.Decide(tasks), _ => true) || !waiter.TryPause(waiter.CurrentToken)
            || shift.OwnerOf("ticket") != null) throw new Exception("Cafe: paused job still reserved");

        var cashier = new NpcAgent("cashier");
        cashier.Remember("cover", new Experience(1, 0, "cook", "covered", 80), 15, new EmotionChange("thanks", 20, 4));
        for (int id = 2; id <= 9; id++) cashier.Learn(id, "till", 100, 30);
        var options = new[] {
            new Opportunity("assist", "cook", new Goal("team", 0), s =>
                s.Memories.Any(m => m.Kind == "covered") && cashier.Trust.Get("cook") >= 60
                    ? Evaluation.Allow(30 + cashier.Emotions.Get("cook", "thanks"), "gratitude")
                    : Evaluation.Block("unknown")),
            new Opportunity("till", null, new Goal("service", 0), _ => Evaluation.Allow(40, "queue"))
        };
        if (cashier.Decide(options).Selected?.Id != "assist") throw new Exception("No help");
        cashier.AdvanceTo(5);
        if (cashier.Recollections["cover"].Latest.SubjectId != "cook") throw new Exception("Lost shift history");
        if (cashier.Decide(options).Selected?.Id != "till") throw new Exception("Stale feeling");
        Console.WriteLine("Cafe: assisted the cook, later returned to till");
        QuietShift.Verify();
        CounterRush.Verify();
        SpilledCoffee.Verify();
        EmptyFridge.Verify();
        BorrowedCup.Verify();
        MilkCrates.Verify();
        OldGrinder.Verify();
        LateVerdict.Verify();
        CooksFavour.Verify();
        WholeShift.Verify();
        BackDoorTalk.Verify();
        SecondThoughts.Verify();
        MonthOfMilk.Verify();
    }
}

#nullable enable
// Thirty mornings at the same counter. Every evening Mina decides who gets tomorrow's milk: Jun as a favour, or the shop for 3 coins.
// The runs differ only in whether Jun really arrives with the crate. Market days (12 and 24) need two crates, which only Jun can carry.
public static class MonthOfMilk
{
    private const int Days = 30, Hours = 24;
    private const string Spilt = "준이 우유를 가져다주기로 해 놓고 쏟아 버려서 서운하다";

    // A SIMULATED model: it can only say what the prompt tells it. It says nothing about real generation.
    private sealed class Voice : IDialogueModel
    {
        public Task<string?> GenerateAsync(DialoguePrompt prompt, CancellationToken token)
        {
            var lines = prompt.Messages![0].Content.Split('\n');
            var motive = lines.FirstOrDefault(l => l.StartsWith("[내 속마음] "));
            return Task.FromResult<string?>(motive != null ? motive.Substring(8) + "." : lines.Any(l => l.EndsWith("준 (신뢰)")) ? "내일 우유도 부탁해요." : "네, 수고했어요.");
        }
    }

    private static readonly Opportunity Fetch = new Opportunity("fetch-milk", "crate", new Goal("favour", 0), _ => Evaluation.Allow(50, "sure"),
        new Npc.Execution.ActionPolicy(Duration: 2));

    // One letter per morning: o fetched, x spilt, $ bought.
    private static (string Mornings, int Coins, string Words, string State) Live(Func<int, bool> spills, bool learns, bool reload)
    {
        var mina = new NpcAgent("mina");
        var jun = new NpcAgent("jun");
        var agenda = new SharedAgenda();
        var book = new PromiseBook(agenda);
        int coins = 0;
        string mornings = "";
        var words = new List<string>();
        void Must(bool ok, string what) { if (!ok) throw new Exception("Cafe month: " + what + " after " + mornings); }
        void At(long hour) { mina.AdvanceTo(hour); jun.AdvanceTo(hour); agenda.AdvanceTo(hour); }
        void Night()
        {
            if (!reload) return;
            var (a, b, plans, deals) = (PortSave.RoundTrip(mina.Capture("cafe")), PortSave.RoundTrip(jun.Capture("cafe")), PortSave.RoundTrip(agenda.Capture()), PortSave.RoundTrip(book.Capture()));
            mina.Dispose();
            jun.Dispose();
            mina = NpcAgent.Restore("cafe", "mina", a);
            jun = NpcAgent.Restore("cafe", "jun", b);
            agenda = SharedAgenda.Restore(plans);
            book = PromiseBook.Restore(deals, agenda, mina, jun);
        }
        void Work(Opportunity[] jobs)
        {
            Must(mina.TryStart(mina.Decide(jobs), _ => true), "Mina did not start");
            At(mina.Tick + 1);
            Must(mina.TryComplete(mina.CurrentToken, _ => true), "Mina did not finish");
        }
        string Say()
        {
            var chat = new Conversation("mina", "jun");
            chat.Hear("jun", "우유 이야기 좀 해요.");
            var scene = new SpeechScene(new SpeechProfile("미나", "일을 꼼꼼히 하는 바리스타", "존댓말"), "jun", "준", "영업을 마치고 의자를 올리고 있다")
                { Motive = cue => cue.Kind == SpeechCueKind.Conflict && cue.Id == Fetch.Id ? Spilt : null };
            var turn = mina.TryBeginSpeech(chat, scene, new DialogueService(new Voice())) ?? throw new Exception("Cafe month: Mina said nothing");
            turn.Ready.GetAwaiter().GetResult();
            Must(mina.TryPresentSpeech(turn, chat, scene, out var line), "the line was dropped");
            return line!.Text;
        }

        for (int day = 1; day <= Days; day++)
        {
            bool market = day == 12 || day == 24;
            At(day * Hours - 4);
            string? relies = learns ? "milk:jun" : null;
            Work(new[] {
                new Opportunity("ask-jun", "jun", new Goal("milk", 0), _ => Evaluation.Allow(market ? 90 : 50, "free of charge"), new Npc.Execution.ActionPolicy(1) { Teaches = relies }) { Partner = "jun" },
                new Opportunity("buy-milk", "shop", new Goal("milk", 0), _ => Evaluation.Allow(25, "3 coins"), new Npc.Execution.ActionPolicy(1)) });
            bool asked = mina.LastDeed!.ActionId == "ask-jun";
            if (asked) Must(book.Offer(jun, new JobOffer(book.LastId + 1, "mina", "jun", Fetch.Id, Fetch.TargetId) { StartsAt = day * Hours + 6 }, new[] { Fetch }, _ => true).Status == OfferStatus.Booked, "Jun did not promise");
            Night();

            At(day * Hours + 6);
            int crates = 0;
            if (asked)
            {
                Must(book.Begin(book.Due("jun")!.Offer.Id, jun, new[] { Fetch }, _ => true).Status == OfferStatus.Started, "Jun did not go");
                At(day * Hours + 8);
                if (spills(day)) Must(jun.TryFail(jun.CurrentToken, "spilt"), "the crate held");
                else if (jun.TryComplete(jun.CurrentToken, _ => true)) crates = market ? 2 : 1;
                foreach (var end in book.Settle(jun))
                    if (end.Deed != null) mina.ObserveDeed(mina.Journal.LastId + 1, end.Deed, 20);
            }
            else (crates, coins) = (1, coins - 3);
            mornings += !asked ? "$" : crates > 0 ? "o" : "x";

            At(day * Hours + 8);
            Work(new[] { new Opportunity("open", "counter", new Goal("shift", 0), _ => Evaluation.Allow(50, "morning"), new Npc.Execution.ActionPolicy(1) { Teaches = asked ? relies : null }) });
            coins += crates * 10;
            mina.LearnFrom(mina.LastDeed!, crates > 0 ? 60 : -60);
            var said = Say();
            if (day == 2 || day == 13 || day == Days) words.Add("day" + day + "=" + said);
            Night();
        }
        var state = mina.Trust.Get("jun") + "/" + jun.Trust.Get("mina") + " " + string.Join(",", mina.Lessons) + " open=" + mina.Bonds.Sum(b => b.Open.Count) + " " + mina.Execution.Version + "/" + jun.Execution.Version;
        mina.Dispose();
        jun.Dispose();
        return (mornings, coins, string.Join(" ", words), state);
    }

    public static void Verify()
    {
        const string thanks = "내일 우유도 부탁해요.", hurt = Spilt + ".";
        foreach (var (name, spills, learns, mornings, coins, first, middle, last) in new (string, Func<int, bool>, bool, string, int, string, string, string)[] {
            ("kept", _ => false, true, new string('o', 30), 320, thanks, thanks, thanks),
            ("spilt", _ => true, true, "x$$$$$$$$$$x" + new string('$', 18), 196, hurt, hurt, hurt),
            ("made_up", day => day == 1, true, "x$$$$$$$$$$o" + new string('o', 18), 280, hurt, thanks, thanks),
            ("spilt_without_learning", _ => true, false, "xx$$$$$$$$$x$$$$$$$$$$$x$$$$$$", 182, hurt, hurt, hurt) })
        {
            var live = Live(spills, learns, false);
            if ((live.Mornings, live.Coins, live.Words) != (mornings, coins, "day2=" + first + " day13=" + middle + " day30=" + last)) throw new Exception("Cafe month: " + name + " was " + live);
            if (Live(spills, learns, true) != live) throw new Exception("Cafe month: loading changed " + name);
            Console.WriteLine($"MONTH_SCENE Cafe {name} [{live.Mornings}] coins={live.Coins} {live.Words} restored=continuous model=simulated");
        }
    }
}

// Mina speaks first only when she has a reason of her own for this person. The game decides which reasons are public and how they read.
public static class BackDoorTalk
{
    private const string Milk = "준이 우유를 가져온다고 해 놓고 그냥 가 버려서 서운하다", Hunger = "점심을 아직 못 먹어서 배가 고프다";

    // A SIMULATED model: it repeats the motive it was given, so a shown line proves what reached the prompt. It says nothing about real generation.
    private sealed class Echo : IDialogueModel
    {
        public bool LeakedId { get; private set; }
        public Task<string?> GenerateAsync(DialoguePrompt prompt, CancellationToken token)
        {
            if (prompt.Messages!.Any(m => m.Content.Any(c => c < 128 && char.IsLetter(c)))) LeakedId = true;
            var motive = prompt.Messages![0].Content.Split('\n').FirstOrDefault(l => l.StartsWith("[내 속마음] "));
            return Task.FromResult<string?>(motive == null ? "네, 듣고 있어요." : motive.Substring(8) + ".");
        }
    }

    // Guests are not told that the staff is hungry.
    private static SpeechScene Scene(string listener, string name) => new SpeechScene(
        new SpeechProfile("미나", "일을 꼼꼼히 하는 바리스타", "존댓말"), listener, name, "가게 뒷문에서 잠깐 쉬고 있다")
    {
        OnlyNewMotive = true,
        Motive = cue => cue.Kind == SpeechCueKind.Conflict && cue.Id == "fetch-milk" ? Milk
            : cue.Kind == SpeechCueKind.Goal && cue.Id == "food" && listener != "guest" ? Hunger : null
    };

    private static readonly Dictionary<string, string> Names = new Dictionary<string, string> { ["jun"] = "준", ["owner"] = "사장님", ["guest"] = "손님" };

    private static readonly Opportunity Fetch = new Opportunity("fetch-milk", "crate", new Goal("favour", 0), _ => Evaluation.Allow(50, "sure"),
        new Npc.Execution.ActionPolicy(Duration: 2, Cooldown: 0));

    // Tick 0: Jun says yes to Mina. Tick 2: he brings the milk or walks out. Tick 10: Mina is hungry and has a short break.
    private static (NpcAgent Mina, NpcAgent Jun) Morning(bool brought, bool noticed = true)
    {
        var jun = new NpcAgent("jun");
        var mina = new NpcAgent("mina", new[] { new Need("food", Rise: 5) });
        if (!jun.TryStart(jun.Decide(new[] { Fetch }, request: Fetch.Id, requester: "mina"), _ => true)) throw new Exception("Cafe talk: Jun never agreed");
        jun.AdvanceTo(2);
        mina.AdvanceTo(2);
        if (!(brought ? jun.TryComplete(jun.CurrentToken, _ => true) : jun.TryCancel(jun.CurrentToken, "walked out"))) throw new Exception("Cafe talk: no result");
        if (noticed) mina.ObserveDeed(1, jun.LastDeed!, 40);
        mina.AdvanceTo(10);
        mina.Decide(new[] { new Opportunity("brew", "machine", new Goal("shift", 0), _ => Evaluation.Allow(55, "free")) });
        return (mina, jun);
    }

    private static string Talk(NpcAgent mina, string listener, IDialogueModel? model, string? heard = null, Action? during = null)
    {
        var chat = new Conversation(mina.Id, listener);
        if (heard != null) chat.Hear(listener, heard);
        var turn = mina.TryBeginSpeech(chat, Scene(listener, Names[listener]), new DialogueService(model));
        if (turn == null) return "-";
        during?.Invoke();
        turn.Ready.GetAwaiter().GetResult();
        return !mina.TryPresentSpeech(turn, chat, Scene(listener, Names[listener]), out var line) ? "dropped"
            : line!.Text == Milk + "." ? "milk" : line.Text == Hunger + "." ? "hunger" : "smalltalk";
    }

    private static string State(NpcAgent npc) => npc.Execution.Version + " spoke=" + npc.LastSpokeAt + " " + npc.CurrentGoal + " " +
        string.Join(",", npc.Needs.Select(n => n.Id + ":" + n.Level)) + " " + npc.Trust.Get("jun") + "/" + npc.Trust.Get("owner") + " " + string.Join(",", npc.UsedMotives);

    private static (string Lines, string State) Break(string listener, bool brought, bool noticed, bool reload)
    {
        var (mina, jun) = Morning(brought, noticed);
        var model = new Echo();
        var lines = new List<string>();
        for (int i = 0; i < 3; i++)
        {
            lines.Add(Talk(mina, listener, model));
            if (!reload) continue;
            var saved = PortSave.RoundTrip(mina.Capture("cafe"));
            mina.Dispose();
            mina = NpcAgent.Restore("cafe", "mina", saved);
        }
        if (model.LeakedId) throw new Exception("Cafe talk: an internal id reached the model");
        var state = State(mina);
        mina.Dispose();
        jun.Dispose();
        return (string.Join(">", lines), state);
    }

    public static void Verify()
    {
        void Check(bool ok, string what) { if (!ok) throw new Exception("Cafe talk: " + what); }
        foreach (var (name, listener, brought, noticed, expected) in new[] {
            ("broken_to_jun", "jun", false, true, "milk>hunger>-"), ("kept_to_jun", "jun", true, true, "hunger>->-"), ("unnoticed_to_jun", "jun", false, false, "hunger>->-"),
            ("broken_to_owner", "owner", false, true, "hunger>->-"), ("broken_to_guest", "guest", false, true, "->->-") })
        {
            var live = Break(listener, brought, noticed, reload: false);
            Check(live.Lines == expected, $"{name} was {live.Lines}, expected {expected}");
            Check(live == Break(listener, brought, noticed, reload: false), name + ": same inputs diverged");
            Check(live == Break(listener, brought, noticed, reload: true), name + ": loading changed what she says");
            Console.WriteLine($"MOTIVE_PASS Cafe {name} lines={live.Lines} restored=continuous model=simulated");
        }

        var echo = new Echo();
        var (mina, jun) = Morning(brought: false);
        Talk(mina, "jun", echo);
        Talk(mina, "jun", echo);
        Check(Talk(mina, "jun", echo, "우유 때문에 화났어?") == "milk", "did not answer about the milk");
        Check(Talk(mina, "jun", echo, "오늘 손님 많네.") == "smalltalk", "brought up an old grievance unasked");
        var before = (mina.Needs[0].Level, mina.CurrentGoal, mina.Trust.Get("owner"));
        Check(Talk(mina, "owner", echo, "배 안 고프지? 계속 일하자.") == "hunger" && before == (mina.Needs[0].Level, mina.CurrentGoal, mina.Trust.Get("owner")),
            "the owner talked her out of being hungry");

        var (late, helper) = Morning(brought: false);
        var stale = Talk(late, "jun", echo, during: () =>
        {
            helper.AdvanceTo(10);
            if (!helper.TryStart(helper.Decide(new[] { Fetch }), _ => true)) throw new Exception("Cafe talk: Jun did not go");
            helper.AdvanceTo(12);
            late.AdvanceTo(12);
            if (!helper.TryComplete(helper.CurrentToken, _ => true) || late.ObserveDeed(2, helper.LastDeed!, 40) != DeedEffect.Repaired)
                throw new Exception("Cafe talk: the milk did not settle it");
        });
        Check(stale == "dropped" && late.UsedMotives.Count == 0 && Talk(late, "jun", echo) == "hunger", "complained about milk that had arrived");

        var (quiet, first) = Morning(brought: false);
        var (silent, second) = Morning(brought: false);
        Check(Talk(silent, "jun", null) == "dropped" && State(quiet) == State(silent), "talking without a model changed the shift");
        foreach (var npc in new[] { mina, jun, late, helper, quiet, first, silent, second }) npc.Dispose();
        Console.WriteLine("MOTIVE_PASS Cafe asked=milk smalltalk=no_motive denied_by_owner=hunger milk_arrived_meanwhile=dropped no_model=unchanged ids_in_prompt=0");
    }
}

// What may be said can change while a line is on its way. The scene the game passes at that moment decides, not the one that asked for the line.
public static class SecondThoughts
{
    private const string Milk = "준이 우유를 가져온다고 해 놓고 그냥 가 버려서 서운하다", Worry = "준이 바빠 보여서 걱정이다", Hunger = "점심을 아직 못 먹어서 배가 고프다";

    // A SIMULATED model: it repeats the motive it was given and keeps a list of what reached it.
    private sealed class Echo : IDialogueModel
    {
        private readonly List<string> sent = new List<string>();
        public string[] Sent { get { lock (sent) return sent.ToArray(); } }
        public Task<string?> GenerateAsync(DialoguePrompt prompt, CancellationToken token)
        {
            var motive = prompt.Messages![0].Content.Split('\n').First(l => l.StartsWith("[내 속마음] ")).Substring(8);
            lock (sent) sent.Add(motive);
            return Task.FromResult<string?>(motive + ".");
        }
    }

    // A game that builds its scene every frame also passes a new function every time.
    private static SpeechScene Scene(string? milk) => new SpeechScene(new SpeechProfile("미나", "일을 꼼꼼히 하는 바리스타", "존댓말"), "jun", "준", "가게 뒷문에서 잠깐 쉬고 있다")
    {
        OnlyNewMotive = true,
        Motive = cue => cue.Kind == SpeechCueKind.Conflict ? milk : milk == null ? null : Hunger
    };

    private static NpcAgent Staff(string id, bool hungry, bool letDown)
    {
        var npc = new NpcAgent(id, new[] { new Need("food", Level: hungry ? 60 : 0, Triggers: new Dictionary<string, int> { ["lunch"] = -60, ["smell"] = 60 }) });
        if (letDown)
        {
            using var jun = new NpcAgent("jun");
            var fetch = new Opportunity("fetch-milk", "crate", new Goal("favour", 0), _ => Evaluation.Allow(50, "sure"));
            if (!jun.TryStart(jun.Decide(new[] { fetch }, request: fetch.Id, requester: id), _ => true) || !jun.TryCancel(jun.CurrentToken, "walked out") ||
                npc.ObserveDeed(1, jun.LastDeed!, 40) != DeedEffect.Broken) throw new Exception("Cafe thoughts: no broken promise");
        }
        Choose(npc);
        return npc;
    }

    private static void Choose(NpcAgent npc) =>
        npc.Decide(new[] { new Opportunity("brew", "machine", new Goal("shift", 0), _ => Evaluation.Allow(55, "free")) });

    private static string Name(string text) => text.StartsWith(Milk) ? "milk" : text.StartsWith(Hunger) ? "hunger" : text;

    private static string Talk(NpcAgent mina, SpeechScene asked, SpeechScene now)
    {
        var chat = new Conversation(mina.Id, "jun");
        var turn = mina.TryBeginSpeech(chat, asked, new DialogueService(new Echo()));
        if (turn == null) return "-";
        turn.Ready.GetAwaiter().GetResult();
        return mina.TryPresentSpeech(turn, chat, now, out var line) ? Name(line!.Text) : "dropped";
    }

    private static NpcAgent Load(NpcAgent npc, bool reload)
    {
        if (!reload) return npc;
        var saved = PortSave.RoundTrip(npc.Capture("cafe"));
        npc.Dispose();
        return NpcAgent.Restore("cafe", npc.Id, saved);
    }

    private static (string Lines, string State) End(NpcAgent npc, string lines)
    {
        var state = npc.Execution.Version + " spoke=" + npc.LastSpokeAt + " " + npc.CurrentGoal + " " + npc.Needs[0].Level + " " + string.Join(",", npc.UsedMotives);
        npc.Dispose();
        return (lines, state);
    }

    // The line about the milk is ready. Then someone else sits down, or she sees Jun differently.
    private static (string Lines, string State) Ready(string change, bool reload)
    {
        var mina = Staff("mina", hungry: false, letDown: true);
        var now = change == "public" ? Scene(Milk) : change == "secret" ? Scene(null) : change == "reworded" ? Scene(Worry) : Scene(Milk) with { Motive = null };
        var lines = Talk(mina, Scene(Milk), now);
        mina = Load(mina, reload);
        return End(mina, lines + ">" + Talk(mina, Scene(Milk), Scene(Milk)));
    }

    // The line was only going to be prepared. The boss walks in before the model got it.
    private static (string Lines, string State) Planned(string change, bool reload)
    {
        var mina = Load(Staff("mina", hungry: false, letDown: true), reload);
        using var cook = Staff("cook", hungry: true, letDown: false);
        var model = new Echo();
        using (var queue = new SpeechScheduler(new DialogueService(model)))
        {
            var chat = new Conversation("mina", "jun");
            if (!queue.Prefetch(mina, chat, Scene(Milk))) throw new Exception("Cafe thoughts: nothing to prepare");
            if (change == "nobody" ? !queue.Prefetch(mina, chat, Scene(Milk)) : change == "prefetch" ? queue.Prefetch(mina, chat, Scene(null)) : queue.Request(mina, chat, Scene(null)) != null)
                throw new Exception("Cafe thoughts: wrong answer to " + change);
            if (!queue.Prefetch(cook, new Conversation("cook", "jun"), Scene(Milk))) throw new Exception("Cafe thoughts: the cook lost his line");
            for (int i = 0; i < 1000 && !model.Sent.Contains(Hunger); i++)
            {
                queue.Pump();
                Thread.Sleep(2);
            }
        }
        mina = Load(mina, reload);
        return End(mina, string.Join("+", model.Sent.Select(Name)) + ">" + Talk(mina, Scene(Milk), Scene(Milk)));
    }

    // Everything happens in one tick. Lunch ends the hunger; the smell of bread starts a new one.
    private static (string Lines, string State) Lunch(string events, bool reload)
    {
        var mina = Staff("mina", hungry: true, letDown: false);
        var lines = Talk(mina, Scene(Milk), Scene(Milk));
        foreach (var kind in events.Split('+'))
        {
            mina = Load(mina, reload);
            if (kind == "nothing") continue;
            mina.Observe(new Experience(mina.Journal.LastId + 1, 0, "cook", kind, 10));
            mina = Load(mina, reload);
            Choose(mina);
        }
        mina = Load(mina, reload);
        return End(mina, lines + ">" + Talk(mina, Scene(Milk), Scene(Milk)));
    }

    public static void Verify()
    {
        foreach (var (name, run, change, expected) in new (string, Func<string, bool, (string Lines, string State)>, string, string)[] {
            ("ready", Ready, "public", "milk>-"), ("ready", Ready, "secret", "dropped>milk"), ("ready", Ready, "callback_gone", "dropped>milk"), ("ready", Ready, "reworded", "dropped>milk"),
            ("planned", Planned, "nobody", "milk+hunger>milk"), ("planned", Planned, "prefetch", "hunger>milk"), ("planned", Planned, "request", "hunger>milk"),
            ("same_tick", Lunch, "nothing", "hunger>-"), ("same_tick", Lunch, "smell", "hunger>-"), ("same_tick", Lunch, "lunch+smell", "hunger>hunger") })
        {
            var live = run(change, false);
            if (live.Lines != expected) throw new Exception($"Cafe thoughts: {name} {change} was {live.Lines}, expected {expected}");
            if (live != run(change, false)) throw new Exception($"Cafe thoughts: {name} {change}: same inputs diverged");
            if (live != run(change, true)) throw new Exception($"Cafe thoughts: {name} {change}: loading changed the result");
            Console.WriteLine($"PERMISSION_PASS Cafe {name} {change} lines={live.Lines} restored=continuous model=simulated");
        }
    }
}
#nullable restore

// One shift with needs, a plan, an unasked favour, a colleague's promise and lessons together. The game only writes the Shop below:
// what can be done, what Mina knows, what is allowed and what really happens. NpcDriver takes care of tokens, order and "only once".
public static class WholeShift
{
    private sealed class Shop : INpcWorld
    {
        // The one thing that differs between two runs.
        public bool SeesSpill = true, MayMop = true, Burns, Drops, OvenJams;
        public int Fridge = 1, OvenBannedAt = -1, OvenGoneAt = -1, Hunger = 5;
        // Not part of the frozen shift. Only the diagnostic at the end turns it on.
        public bool SupplierTeaches;

        public int Tick, Coins = 5, Milk, Foam, Guests = 1, Cakes, Lunches, LastEvent;
        private int cakesDue, beansDue, spill;
        private bool dirty;
        public readonly List<string> Ledger = new List<string>();
        public WorkBoard Board = new WorkBoard();
        public NpcDriver Mina = null!, Jun = null!;

        // Tokens whose job is over: finished, interrupted, cancelled, retried or from before a load. None may ever do anything again.
        private readonly HashSet<Guid> over = new HashSet<Guid>();
        private readonly Dictionary<string, Guid> running = new Dictionary<string, Guid>();
        public int Finished, Refused;
        // What the first delivery was worth to her, and the scores she really compared when the second cake was due. Only the diagnostic reads them.
        public int? FirstSupply;
        public (int Lesson, int Supplier, int Oven)? SecondCake;

        private void Track()
        {
            foreach (var actor in new[] { Mina, Jun })
            {
                if (running.TryGetValue(actor.Agent.Id, out var before) && before != Guid.Empty && before != actor.Agent.CurrentToken) over.Add(before);
                running[actor.Agent.Id] = actor.Agent.CurrentToken;
            }
        }

        private void TryOldTokens()
        {
            foreach (var actor in new[] { Mina, Jun })
            {
                var (version, entries) = (actor.Agent.Execution.Version, Ledger.Count);
                foreach (var token in over)
                {
                    if (actor.TryFinish(token) || actor.TryFail(token, "again") || actor.TryApprove(token)) throw new Exception("Cafe shift: an old token worked");
                    Refused += 3;
                }
                if (actor.Agent.Execution.Version != version || Ledger.Count != entries) throw new Exception("Cafe shift: an old token changed something");
            }
        }

        public void Open()
        {
            Mina = new NpcDriver(new NpcAgent("mina", new[] { new Need("food", Rise: Hunger) }, board: Board,
                preferences: new Dictionary<string, int> { ["tidy"] = 20 }), this);
            Jun = new NpcDriver(new NpcAgent("jun", board: Board), this);
        }

        public void Next(int tick)
        {
            Tick = tick;
            Mina.Agent.AdvanceTo(tick);
            Jun.Agent.AdvanceTo(tick);
            TryOldTokens();
            if (tick == 1)
            {
                (dirty, spill) = (true, ++LastEvent);
                if (SeesSpill) Mina.Agent.Observe(new Experience(spill, tick, "guest", "spill", 70, Perception: PerceptionType.Witness));
            }
            if (tick == 5 || tick == 14) cakesDue++;
            if (tick == 8 || tick == 17) beansDue = tick;
            if (Drops && beansDue == 8 && Jun.Agent.Execution.Current is { Remaining: 0 }) Jun.TryFail(Jun.Agent.CurrentToken, "dropped");
            if (OvenJams && Mina.Agent.Execution.Current is { ActionId: "oven", Remaining: 0 })
            {
                OvenJams = false;
                // If the oven was forbidden or taken away by now, this is no failure of hers: no effect, no lesson, and the cake is free at once.
                bool stands = tick != OvenBannedAt && tick != OvenGoneAt;
                if (Mina.TryFail(Mina.Agent.CurrentToken, "jammed") != stands || Mina.Agent.Lessons.Sum(l => l.Level) != (stands ? -20 : 0) ||
                    Mina.Agent.CurrentToken != Guid.Empty || Board.OwnerOf("cake") != null) throw new Exception("Cafe shift: wrong end of the jammed oven");
            }
            var choice = Mina.Step(tick).Plan;
            if (tick == 14 && choice != null && choice.Scores.TryGetValue("supplier", out var supplier) && choice.Scores.TryGetValue("oven", out var oven))
                SecondCake = (supplier.Lesson, supplier.Rule + supplier.Lesson, oven.Rule + oven.Lesson);
            Jun.Step(tick);
            Track();
            TryOldTokens();
        }

        public IReadOnlyList<Opportunity> Options(NpcAgent npc)
        {
            Opportunity Job(string id, string target, string goal, int ticks, Func<NpcInput, bool> open, int score, string? teaches = null) =>
                new Opportunity(id, target, new Goal(goal, 0), i => open(i) ? Evaluation.Allow(score, "open") : Evaluation.Block("closed"),
                    new Npc.Execution.ActionPolicy(ticks, Cooldown: 0) { Teaches = teaches });
            string beans = "beans:" + beansDue;
            if (npc.Id == "jun") return new[] { Job("fetch", beans, "help", 2, i => beansDue > 0 && i.RequestedId == "fetch", 20) };

            var latte = new Goal("latte", 0) { Aim = new Aim(new[] { new FactRange("guests", 0, 0) }) };
            Opportunity Step(string id, int ticks, int cost, FactRange needs, params FactChange[] changes) =>
                Job(id, id, "latte", ticks, _ => true, 60) with { Goal = latte, Step = new PlanStep(new[] { needs }, changes, cost) };
            var jobs = new List<Opportunity> {
                Job("wipe", "counter", "shift", 1, _ => true, 15),
                Step("take-milk", 1, 1, new FactRange("fridge"), new FactChange("milk", 1), new FactChange("fridge", -1)),
                Step("buy-milk", 2, 3, new FactRange("coins", 3), new FactChange("milk", 1), new FactChange("coins", -3)),
                Step("steam", 1, 1, new FactRange("milk"), new FactChange("foam", 1), new FactChange("milk", -1)),
                Step("serve", 1, 1, new FactRange("foam"), new FactChange("guests", -1), new FactChange("foam", -1)),
                Job("oven", "cake", "cake", 2, _ => cakesDue > 0, 50, "bake:oven"),
                Job("supplier", "cake", "cake", 1, _ => cakesDue > 0, 40, SupplierTeaches ? "bake:supplier" : null),
                Job("ask-jun", "jun", "beans", 1, _ => beansDue > 0 && Board.OwnerOf(beans) == null, 45)
                    with { Partner = "jun", Asks = new Errand(Jun.Agent, "fetch", beans) },
                Job("fetch", beans, "beans", 2, _ => beansDue > 0, 30),
                Job("lunch", "table", "shift", 1, _ => true, 10) with { Policy = new Npc.Execution.ActionPolicy(1, Cooldown: 0) { Serves = new Relief("food", 80) } }
            };
            if (spill > 0) jobs.Add(Job("mop", "floor", "tidy", 1, _ => dirty, -10) with { Incident = new Incident(spill, Within: 6) });
            if (Tick == OvenGoneAt) jobs.RemoveAll(j => j.Id == "oven");
            return jobs;
        }

        public IReadOnlyDictionary<string, int>? Facts(NpcAgent npc) => new Dictionary<string, int>
            { ["fridge"] = Fridge, ["coins"] = Coins, ["milk"] = Milk, ["foam"] = Foam, ["guests"] = Guests };

        public bool Allows(NpcAgent npc, Activity job) => job.ActionId switch
        {
            "mop" => MayMop && dirty, "oven" => Tick != OvenBannedAt && cakesDue > 0, "supplier" => cakesDue > 0, "fetch" => beansDue > 0,
            "take-milk" => Fridge > 0, "buy-milk" => Coins >= 3, "steam" => Milk > 0, "serve" => Foam > 0 && Guests > 0, _ => true
        };

        public int Apply(NpcAgent npc, Deed deed)
        {
            bool done = deed.Status == EndStatus.Completed;
            if (!over.Add(running[npc.Id])) throw new Exception("Cafe shift: two effects for one token");
            Finished++;
            if (deed.ActionId != "wipe") Ledger.Add(Tick + ":" + (npc.Id == "jun" ? "jun." : "") + (done ? deed.ActionId : deed.Reason));
            if (deed.RequesterId == "mina") Mina.Agent.ObserveDeed(++LastEvent, deed, 60);
            if (!done) return deed.ActionId == "oven" ? -80 : 0;
            switch (deed.ActionId)
            {
                case "take-milk": Fridge--; Milk++; break;
                case "buy-milk": Coins -= 3; Milk++; break;
                case "steam": Milk--; Foam++; break;
                case "serve": Foam--; Guests--; break;
                case "mop": dirty = false; break;
                case "lunch": Lunches++; break;
                case "fetch": beansDue = 0; break;
                case "supplier":
                    cakesDue--;
                    Cakes++;
                    int worth = SupplierTeaches ? 60 : 0;
                    FirstSupply ??= worth;
                    return worth;
                case "oven":
                    cakesDue--;
                    if (Burns) return -80;
                    Cakes++;
                    return 80;
            }
            return 0;
        }

        public void Reload()
        {
            Board = new WorkBoard();
            foreach (var old in new[] { Mina, Jun })
            {
                var token = old.Agent.CurrentToken;
                var saved = PortSave.RoundTrip(old.Agent.Capture("cafe"));
                old.Agent.Dispose();
                var next = new NpcDriver(NpcAgent.Restore("cafe", old.Agent.Id, saved, Board), this);
                if (old.TryFinish(token) || next.TryFinish(token)) throw new Exception("Cafe shift: callback from before the load");
                if (old == Mina) Mina = next; else Jun = next;
            }
            Track();
        }
    }

    private static (string Ledger, string State, Shop Shop) Run(Action<Shop> change, bool reload)
    {
        var shop = new Shop();
        change(shop);
        shop.Open();
        for (int tick = 0; tick <= 20; tick++)
        {
            shop.Next(tick);
            if (reload) shop.Reload();
        }
        string Mind(NpcAgent n) => n.Execution.Version + " " + n.Execution.Current + " " + n.Execution.Last + " " +
            string.Join(",", n.Needs.Select(x => x.Id + x.Level)) + " " + string.Join(",", n.Lessons) + " " +
            string.Join(",", n.Bonds.Select(b => b.PartnerId + b.LastDeed + "/" + b.Open.Count)) + " " + n.Trust.Get("jun");
        var state = Mind(shop.Mina.Agent) + " | " + Mind(shop.Jun.Agent) + $" | coins={shop.Coins} cakes={shop.Cakes} lunches={shop.Lunches} events={shop.LastEvent}";
        shop.Mina.Agent.Dispose();
        shop.Jun.Agent.Dispose();
        return (string.Join(" ", shop.Ledger), state, shop);
    }

    public static void Verify()
    {
        Shop Check(string what, Action<Shop> change, string ledger, int coins = 5, int cakes = 2, string label = "DRIVER_PASS Cafe ", Func<Shop, string>? note = null)
        {
            var run = Run(change, false);
            if (run.Ledger != ledger || run.Shop.Coins != coins || run.Shop.Cakes != cakes)
                throw new Exception("Cafe shift: " + what + ": " + run.Ledger + " | " + run.State);
            var again = Run(change, false);
            var loaded = Run(change, true);
            if (again.Ledger != run.Ledger || again.State != run.State || loaded.Ledger != run.Ledger || loaded.State != run.State || loaded.Shop.SecondCake != run.Shop.SecondCake)
                throw new Exception("Cafe shift: loading or repeating changed " + what + ": " + run.State + " / " + loaded.State);
            Console.WriteLine(label + what + " [" + run.Ledger + "] coins=" + run.Shop.Coins + " cakes=" + run.Shop.Cakes +
                " finished=" + run.Shop.Finished + " old_tokens_refused=" + run.Shop.Refused + " restored=continuous" + note?.Invoke(run.Shop));
            return run.Shop;
        }
        const string start = "1:take-milk 2:mop 3:steam 4:serve", dry = "1:take-milk 2:steam 3:serve";
        const string noon = " 7:oven 9:ask-jun 11:lunch 11:jun.fetch", evening = " 16:oven 18:ask-jun 20:jun.fetch";
        Check("fine", _ => { }, start + noon + evening);
        Check("burnt", s => s.Burns = true, start + noon + " 15:supplier 18:ask-jun 20:jun.fetch", cakes: 1);
        Check("dropped", s => s.Drops = true, start + " 7:oven 9:ask-jun 11:jun.dropped 11:lunch 13:fetch 16:oven 19:fetch");
        Check("unseen", s => s.SeesSpill = false, dry + noon + evening);
        Check("mop_forbidden", s => s.MayMop = false, dry + noon + evening);
        Check("no_milk", s => s.Fridge = 0, "2:mop 3:buy-milk 4:steam 5:serve" + noon + evening, coins: 2);
        var untaught = Check("oven_banned_at_the_end", s => s.OvenBannedAt = 7, start + " 8:supplier 9:ask-jun 11:lunch 11:jun.fetch" + evening);
        Check("never_hungry", s => s.Hunger = 0, start + " 7:oven 9:ask-jun 11:jun.fetch" + evening);

        // The oven jams as she finishes. Still allowed: a real failure, and she avoids the oven next time. Withdrawn: nothing happened.
        const string relieved = " 8:supplier 9:ask-jun 11:lunch 11:jun.fetch";
        Check("oven_jams", s => s.OvenJams = true, start + " 7:jammed" + relieved + " 15:supplier 18:ask-jun 20:jun.fetch");
        Check("oven_jams_when_banned", s => (s.OvenJams, s.OvenBannedAt) = (true, 7), start + relieved + evening);
        Check("oven_jams_when_gone", s => (s.OvenJams, s.OvenGoneAt) = (true, 7), start + relieved + evening);

        // Diagnostic, not the frozen shift: the first version of this scene also let the supplier teach. She then really prefers him,
        // so this input cannot give the frozen "16:oven". The frozen case above keeps its own input and expectation.
        // Everything below is read from the checked runs. "oven_banned_at_the_end" is the same input without the lesson.
        const string frozen = start + relieved + evening, actual = start + relieved + " 15:supplier 18:ask-jun 20:jun.fetch";
        string Compare(Shop shop, int result, int lesson, string second)
        {
            var cake = shop.SecondCake ?? throw new Exception("Cafe shift: nobody chose how to get the second cake");
            var made = shop.Ledger.Last(e => e.EndsWith(":oven") || e.EndsWith(":supplier"));
            if (shop.FirstSupply != result || cake.Lesson != lesson || made != second)
                throw new Exception("Cafe shift: supplier result " + shop.FirstSupply + " taught " + cake + " and led to " + made);
            return "result=" + shop.FirstSupply + " supplier_lesson=" + cake.Lesson + " supplier=" + cake.Supplier + " oven=" + cake.Oven +
                " second_cake=" + made + " meets_frozen=" + (string.Join(" ", shop.Ledger) == frozen ? "true" : "false");
        }
        Check("supplier_teaches", s => (s.SupplierTeaches, s.OvenBannedAt) = (true, 7), actual, label: "DRIVER_DIAGNOSTIC Cafe ",
            note: shop => " " + Compare(shop, 60, 15, "15:supplier") + " | learning_off " + Compare(untaught, 0, 0, "16:oven") + " frozen=[" + frozen + "]");
    }
}

// The first cup from the old grinder is sour. Told at once, the barista learns from it. Told after she has turned to the beans, she does not,
// even if she has put the beans aside again. Beans that were already waiting before she made the cup change nothing.
public static class LateVerdict
{
    private static (string Log, string Cups, int Level, int Counted) Evening(bool beansWaiting, bool toldLate, bool reload)
    {
        int counted = 0;
        var log = new List<string>();
        var npc = new NpcAgent("barista", board: new WorkBoard());
        Opportunity Job(string id, int score, int ticks, string teaches) => new Opportunity(id, id, new Goal("evening", 0), _ => Evaluation.Allow(score, "free"),
            new Npc.Execution.ActionPolicy(Duration: ticks, Cooldown: 0) { Teaches = teaches });
        var coffee = new[] { Job("grinder", 40, 1, "grinder:espresso"), Job("mill", 30, 1, null!) };
        var beans = new[] { Job("beans", 10, 2, null!) };
        void Check(bool ok, string what) { if (!ok) throw new Exception("Cafe verdict: " + what + ": " + string.Join(" ", log)); }
        void Step()
        {
            log.Add(npc.Tick + ":" + npc.Execution.Current + "/" + npc.Execution.Suspended + "/" + string.Join(",", npc.Lessons) + "/" + npc.Execution.Version);
            if (!reload) return;
            var (old, paused) = (npc.CurrentToken, npc.SuspendedToken);
            var saved = PortSave.RoundTrip(npc.Capture("cafe"));
            npc.Dispose();
            npc = NpcAgent.Restore("cafe", "barista", saved, new WorkBoard());
            Check(!npc.TryComplete(old, _ => true) && !npc.TryResume(paused, _ => true), "a token from before the load");
        }
        void Start(Opportunity[] jobs) { Check(npc.TryStart(npc.Decide(jobs), _ => true), "did not start"); Step(); }
        void Resume() { Check(npc.TryResume(npc.SuspendedToken, _ => true), "did not go back to the beans"); Step(); }
        void Pause()
        {
            var token = npc.CurrentToken;
            Check(npc.TryPause(token) && !npc.TryResume(token, _ => true), "wrong pause");
            Step();
        }
        string Finish()
        {
            npc.AdvanceTo(npc.Tick + npc.Execution.Current!.Remaining);
            var token = npc.CurrentToken;
            Check(npc.TryComplete(token, _ => true) && !npc.TryComplete(token, _ => true), "finished not exactly once");
            return npc.LastDeed!.ActionId;
        }

        if (beansWaiting) { Start(beans); npc.AdvanceTo(1); Pause(); }
        Start(coffee);
        var cups = Finish();
        var cup = npc.LastDeed!;
        if (toldLate)
        {
            if (beansWaiting) Resume(); else Start(beans);
            Pause();
        }
        long version = npc.Execution.Version;
        Check(npc.LearnFrom(cup, -60) != toldLate, "learned from the wrong job, or not at all");
        Check(!toldLate || npc.Execution.Version == version && npc.Lessons.Count == 0, "a late word changed something");
        Check(!npc.LearnFrom(cup, -60), "one cup counted twice");
        Step();
        Start(coffee);
        cups += "," + Finish();
        if (npc.Execution.Suspended != null) { Resume(); if (Finish() == "beans") counted++; }
        Step();
        int level = npc.Lessons.Sum(l => l.Level);
        npc.Dispose();
        return (string.Join(" ", log), cups, level, counted);
    }

    public static void Verify()
    {
        string Check(string what, bool beansWaiting, bool toldLate, string cups, int level, int counted)
        {
            var run = Evening(beansWaiting, toldLate, false);
            if (run.Cups != cups || run.Level != level || run.Counted != counted) throw new Exception("Cafe verdict: " + what + ": " + run);
            if (Evening(beansWaiting, toldLate, false) != run || Evening(beansWaiting, toldLate, true) != run)
                throw new Exception("Cafe verdict: loading or repeating changed the evening: " + run);
            return cups + "/" + level + "/" + counted;
        }
        var atOnce = Check("did not learn from the cup", false, false, "grinder,mill", -15, 0);
        var waiting = Check("older beans spoiled the lesson", true, false, "grinder,mill", -15, 1);
        var began = Check("blamed the cup after turning to the beans", false, true, "grinder,grinder", 0, 1);
        var resumed = Check("blamed the cup after going back to the beans", true, true, "grinder,grinder", 0, 1);
        Console.WriteLine($"TIMING_PASS Cafe cups/level/beans at_once={atOnce} beans_waiting={waiting} beans_begun={began} beans_resumed={resumed} restored=continuous");
    }
}

// The cook let the barista down and now wants an espresso from the old grinder. Whether she makes it depends on the quarrel and on how much it matters.
// Her own cups from that grinder, sour or fine, are no reason to say no and none to say yes.
public static class CooksFavour
{
    private static (string Log, string Answer) Ask(int score, int past, string asker, bool closed, bool reload)
    {
        var log = new List<string>();
        var npc = new NpcAgent("barista", board: new WorkBoard());
        using var cook = new NpcAgent("cook");
        Opportunity Job(string id, int points, string teaches) => new Opportunity(id, id, new Goal("day", 0),
            _ => closed && id == "espresso" ? Evaluation.Block("grinder_off") : Evaluation.Allow(points, "could do"),
            new Npc.Execution.ActionPolicy(Duration: 1, Cooldown: 0) { Teaches = teaches });
        void Step()
        {
            log.Add(npc.Tick + ":" + npc.Execution.Current + "/" + string.Join(",", npc.Lessons) + "/" + npc.Trust.Get("cook") + "/" + npc.Execution.Version);
            if (!reload) return;
            var saved = PortSave.RoundTrip(npc.Capture("cafe"));
            npc.Dispose();
            npc = NpcAgent.Restore("cafe", "barista", saved, new WorkBoard());
        }
        void Finish()
        {
            npc.AdvanceTo(npc.Tick + 1);
            if (!npc.TryComplete(npc.CurrentToken, _ => true)) throw new Exception("Cafe favour: did not finish");
        }

        if (!cook.TryStart(cook.Decide(new[] { Job("milk", 30, null!) }, request: "milk", requester: "barista"), _ => true) ||
            !cook.TryFail(cook.CurrentToken, "dropped it") || npc.ObserveDeed(1, cook.LastDeed!, 45) != DeedEffect.Broken) throw new Exception("Cafe favour: no quarrel");
        Step();
        if (past != 0)
        {
            var espresso = Job("espresso", 50, "grinder:espresso") with { Evaluate = _ => Evaluation.Allow(50, "guest") };
            if (!npc.TryStart(npc.Decide(new[] { espresso }, request: "espresso", requester: "guest"), _ => true)) throw new Exception("Cafe favour: no first cup");
            Finish();
            if (!npc.LearnFrom(npc.LastDeed!, past)) throw new Exception("Cafe favour: no lesson");
            Step();
        }
        var plan = npc.Decide(new[] { Job("espresso", score, "grinder:espresso"), Job("wipe", 20, null!) }, request: "espresso", requester: asker);
        if (!npc.TryStart(plan, _ => true)) throw new Exception("Cafe favour: did nothing");
        Step();
        Finish();
        Step();
        var answer = plan.Decision.Command + ":" + plan.Decision.Reason + ">" + npc.Execution.Last!.ActionId;
        npc.Dispose();
        return (string.Join(" ", log), answer);
    }

    public static void Verify()
    {
        string Check(string answer, int score, int past, string asker = "cook", bool closed = false)
        {
            var run = Ask(score, past, asker, closed, false);
            if (run.Answer != answer) throw new Exception("Cafe favour: expected " + answer + " for " + score + "/" + past + "/" + asker + ": " + run);
            if (Ask(score, past, asker, closed, false) != run || Ask(score, past, asker, closed, true) != run)
                throw new Exception("Cafe favour: loading or repeating changed the answer: " + run);
            return answer;
        }
        const string yes = "Accepted:could do>espresso", no = "Refused:conflict>wipe";
        foreach (int past in new[] { 0, -60, 60 }) { Check(yes, 46, past); Check(no, 45, past); }
        var player = Check(yes, 10, -60, asker: "player");
        var off = Check("Unavailable:grinder_off>wipe", 46, -60, closed: true);
        Console.WriteLine($"ORDER_PASS Cafe never_or_sour_or_fine cook_46={yes} cook_45={no} player_10_sour={player} grinder_off={off} restored=continuous");
    }
}

// The old grinder is quick, but it may ruin espresso. The barista finds out from the cups that come back, and long after
// the last one is forgotten she still knows. The game never says which one to use. It only knows whether a cup was sour.
public static class OldGrinder
{
    private const int Now = 1000;

    private static (string Log, string Picks, int Sour) Shift(bool spoils = true, int pastOrders = 3, int repairedAt = int.MaxValue,
        int cancelled = 0, bool told = true, bool reload = false)
    {
        int lastId = 0, sour = 0, orders = 0;
        string picks = "";
        var log = new List<string>();
        var board = new WorkBoard();
        var npc = new NpcAgent("barista", board: board);
        void Reload()
        {
            log.Add(npc.Tick + ":" + npc.Execution.Current + "/" + string.Join(",", npc.Lessons) + "/" + npc.Execution.Version);
            if (!reload) return;
            var (old, deed) = (npc.CurrentToken, npc.LastDeed);
            var saved = PortSave.RoundTrip(npc.Capture("cafe"));
            npc.Dispose();
            npc = NpcAgent.Restore("cafe", "barista", saved, board = new WorkBoard());
            if (npc.TryComplete(old, _ => true) || deed != null && npc.LearnFrom(deed, 60)) throw new Exception("Cafe lessons: evidence from before the load");
        }
        void Order(string drink, bool millTaken = false)
        {
            var choices = new[] {
                new Opportunity("grinder", "grinder", new Goal("coffee", 0), _ => Evaluation.Allow(50, "quick"),
                    new Npc.Execution.ActionPolicy(Duration: 1, Cooldown: 0) { Teaches = "grinder:" + drink }),
                new Opportunity("mill", "mill", new Goal("coffee", 0), _ => Evaluation.Allow(30, "slow"),
                    new Npc.Execution.ActionPolicy(Duration: 1, Cooldown: 0))
            };
            using (millTaken ? board.TryReserve("mill", "player") : null) npc.Pursue(choices, _ => true);
            var used = npc.Execution.Current!.ActionId;
            picks += used == "grinder" ? "G" : "M";
            Reload();
            npc.AdvanceTo(npc.Tick + 1);
            var token = npc.CurrentToken;
            if (orders++ < cancelled) npc.TryCancel(token, "guest left");
            else if (npc.TryComplete(token, _ => true))
            {
                bool bad = used == "grinder" && drink == "espresso" && spoils && npc.Tick < repairedAt;
                if (bad) sour++;
                if (told && npc.LearnFrom(npc.LastDeed!, bad ? -60 : 60) != (used == "grinder")) throw new Exception("Cafe lessons: wrong lesson");
            }
            // A guest who left tasted nothing, and one cup is one experience.
            if (told && npc.LearnFrom(npc.LastDeed!, -60) || npc.TryComplete(token, _ => true)) throw new Exception("Cafe lessons: one cup counted twice");
            npc.Observe(new Experience(++lastId, npc.Tick, "guest", "drank-coffee", 40, TargetId: "barista"));
            Reload();
            npc.AdvanceTo(npc.Tick + 1);
        }

        for (int i = 0; i < pastOrders; i++) Order("espresso");
        for (int i = 0; i < 100; i++) npc.Observe(new Experience(++lastId, 10 + i * 9, "guest", "chatted", 80, TargetId: "barista"));
        npc.AdvanceTo(Now);
        Reload();
        if (npc.Journal.Recall(kind: "drank-coffee", limit: 64).Count != 0) throw new Exception("Cafe lessons: the old cups are still in the journal");
        picks += "/";
        Order("espresso");
        Order("filter");
        Order("espresso", millTaken: true);
        Order("espresso");
        npc.Dispose();
        return (string.Join(" ", log), picks, sour);
    }

    public static void Verify()
    {
        string Check(string what, Func<bool, (string Log, string Picks, int Sour)> play, string picks, int sour)
        {
            var run = play(false);
            if (run.Picks != picks || run.Sour != sour) throw new Exception("Cafe lessons: " + what + ": " + run);
            if (play(false) != run || play(true) != run) throw new Exception("Cafe lessons: loading or repeating changed the shift: " + run);
            return picks + "/" + sour;
        }
        var fine = Check("avoided a good grinder", r => Shift(spoils: false, reload: r), "GGG/GGGG", 0);
        var spoils = Check("forgot the sour cups, or blamed the grinder for filter coffee", r => Shift(reload: r), "GGM/MGGM", 3);
        var repaired = Check("never forgave a repaired grinder", r => Shift(repairedAt: 500, reload: r), "GGM/MGGG", 2);
        var once = Check("gave up after a single cup", r => Shift(pastOrders: 1, reload: r), "G/GGGM", 3);
        var cancelled = Check("learned from cups nobody drank", r => Shift(cancelled: 2, reload: r), "GGG/GGGM", 3);
        var untold = Check("knew what nobody told her", r => Shift(told: false, reload: r), "GGG/GGGG", 6);
        var newcomer = Check("knew what she never lived through", r => Shift(pastOrders: 0, reload: r), "/GGGM", 2);
        Console.WriteLine($"LESSONS_PASS Cafe past/present/sour fine={fine} spoils={spoils} repaired_since={repaired} one_cup={once} guests_left={cancelled} " +
            $"untold={untold} newcomer={newcomer} restored=continuous");
    }
}

// The barista needs three crates of milk and has two colleagues to ask. The cook promises the first one and may drop it.
// Nobody tells her whom to trust. She only learns how the jobs she asked for ended, and the cook alone decides whether to make up for it.
public static class MilkCrates
{
    private static (string Log, string Fetched, int Cook, int Waiter) Shift(bool drops = false, bool cares = false, bool sorry = false,
        bool told = true, bool waiterOn = true, bool reload = false)
    {
        int lastId = 0, letDown = 0;
        string crate = "", dropped = "";
        var fetched = new List<string>();
        var log = new List<string>();
        var board = new WorkBoard();
        var barista = new NpcAgent("barista", board: board);
        var cook = new NpcAgent("cook", board: board, preferences: new Dictionary<string, int> { ["amends"] = cares ? 0 : -80 });
        var waiter = new NpcAgent("waiter", board: board);
        Opportunity Fetch(string goal, int score) => new Opportunity("fetch", crate, new Goal(goal, 0), _ => Evaluation.Allow(score, "milk is out"),
            new Npc.Execution.ActionPolicy(Duration: 2, Cooldown: 0));
        Opportunity Ask(string colleague) => new Opportunity("ask-" + colleague, colleague, new Goal("supplies", 0),
            _ => board.OwnerOf(crate) == null ? Evaluation.Allow(40, "could share") : Evaluation.Block("on its way"),
            new Npc.Execution.ActionPolicy(Duration: 1, Cooldown: 0)) { Partner = colleague };
        bool Valid(Activity a) => a.ActionId != "fetch" || a.TargetId == crate;
        for (int tick = 0; tick <= 16; tick++)
        {
            foreach (var npc in new[] { barista, cook, waiter }) npc.AdvanceTo(tick);
            foreach (var npc in new[] { barista, cook, waiter })
            {
                if (!(npc.Execution.Current is { ActionId: "fetch", Remaining: 0 })) continue;
                var token = npc.CurrentToken;
                bool drop = drops && npc == cook && dropped == "";
                if (drop)
                {
                    dropped = crate;
                    npc.TryFail(token, "dropped it");
                    cook.Observe(new Experience(letDown = ++lastId, tick, "cook", "let-down", 60, TargetId: "barista", Perception: PerceptionType.Witness));
                    if (sorry) barista.Observe(new Experience(++lastId, tick, "cook", "said-sorry", 90, TargetId: "barista"));
                }
                else if (npc.TryComplete(token, Valid)) { fetched.Add(npc.Id + "@" + tick); crate = ""; }
                if (npc.TryComplete(token, _ => true)) throw new Exception("Cafe bonds: one crate arrived twice");
                if (npc != barista && (told || !drop)) barista.ObserveDeed(++lastId, npc.LastDeed!, 45);
            }
            if (barista.Execution.Current is { Remaining: 0 } ask)
            {
                var helper = ask.TargetId == "cook" ? cook : waiter;
                if (barista.Ask(barista.CurrentToken, ask.ActionId, helper, new[] { Fetch("job", 30) }, "fetch", crate, Valid).Status != HandoffStatus.Accepted)
                    throw new Exception("Cafe bonds: nobody took the crate");
            }
            if (tick % 6 == 0 && tick <= 12)
            {
                if (crate != "") throw new Exception("Cafe bonds: the last crate never arrived");
                crate = "crate:" + (tick / 6 + 1);
            }
            if (crate != "" && crate == dropped && cook.Execution.Current == null)
                cook.Pursue(new[] { Fetch("amends", -20) with { Incident = new Incident(letDown, Within: 6) } }, Valid);
            if (crate != "")
            {
                var jobs = new List<Opportunity> { Fetch("supplies", 20), Ask("cook") };
                if (waiterOn) jobs.Add(Ask("waiter"));
                barista.Pursue(jobs, Valid);
            }
            int carrying = 0;
            string now = "";
            foreach (var npc in new[] { barista, cook, waiter })
            {
                if (npc.Execution.Current?.ActionId == "fetch") carrying++;
                now += "/" + npc.Execution.Current?.ActionId + npc.Execution.Current?.Remaining;
            }
            if (carrying > 1) throw new Exception("Cafe bonds: two went for one crate");
            log.Add(tick + ":" + crate + now + "/" + board.OwnerOf(crate == "" ? "-" : crate) + "/" + barista.Trust.Get("cook") + "/" + barista.Bonds.Sum(b => b.Open.Count));
            if (!reload) continue;
            var old = barista.CurrentToken;
            var saved = new[] { barista, cook, waiter }.Select(n => PortSave.RoundTrip(n.Capture("cafe"))).ToArray();
            foreach (var npc in new[] { barista, cook, waiter }) npc.Dispose();
            board = new WorkBoard();
            barista = NpcAgent.Restore("cafe", "barista", saved[0], board);
            cook = NpcAgent.Restore("cafe", "cook", saved[1], board);
            waiter = NpcAgent.Restore("cafe", "waiter", saved[2], board);
            if (barista.TryComplete(old, _ => true)) throw new Exception("Cafe bonds: callback from before the load");
        }
        if (cook.Bonds.Count != 0 || cook.Trust.Get("barista") != 50) throw new Exception("Cafe bonds: her opinion became his");
        int trustsCook = barista.Trust.Get("cook"), trustsWaiter = barista.Trust.Get("waiter");
        foreach (var npc in new[] { barista, cook, waiter })
        {
            log.Add(npc.Execution.Version + " " + npc.Execution.Last);
            npc.Dispose();
        }
        return (string.Join(" ", log), string.Join(",", fetched), trustsCook, trustsWaiter);
    }

    public static void Verify()
    {
        string Check(string what, Func<bool, (string Log, string Fetched, int Cook, int Waiter)> play, string fetched, int trustsCook, int trustsWaiter)
        {
            var run = play(false);
            if (run.Fetched != fetched || run.Cook != trustsCook || run.Waiter != trustsWaiter) throw new Exception("Cafe bonds: " + what + ": " + run);
            if (play(false) != run || play(true) != run) throw new Exception("Cafe bonds: loading or repeating changed the shift: " + run);
            return fetched + "/" + trustsCook + "/" + trustsWaiter;
        }
        const string waiterDoes = "waiter@6,waiter@9,waiter@15";
        var fine = Check("changed a team that works", r => Shift(reload: r), "cook@3,cook@9,cook@15", 100, 50);
        var amends = Check("did not take the cook back after he brought the crate", r => Shift(drops: true, cares: true, reload: r), "cook@5,cook@9,cook@15", 100, 50);
        var careless = Check("kept relying on the cook", r => Shift(drops: true, reload: r), waiterDoes, 5, 100);
        var words = Check("took an apology for a crate", r => Shift(drops: true, sorry: true, reload: r), waiterDoes, 5, 100);
        var untold = Check("knew what nobody told her", r => Shift(drops: true, told: false, reload: r), "cook@6,cook@9,cook@15", 100, 50);
        var alone = Check("did not fetch it herself", r => Shift(drops: true, waiterOn: false, reload: r), "barista@5,barista@8,barista@14", 5, 50);
        Console.WriteLine($"BONDS_PASS Cafe fetched/trusts_cook/trusts_waiter fine={fine} amends={amends} careless={careless} only_sorry={words} untold={untold} no_waiter={alone} restored=continuous");
    }
}

// There is no clean cup. A colleague offers one, but this barista does not like to impose: a mumbled offer is no reason to take it.
// Taking the cup is the shorter way, so a barista who will not take it must still get to the sink.
public static class BorrowedCup
{
    private static (string Log, int ServedAt, int Favours) Shift(int warmth, bool hears = true, int takenBackAt = -1, bool reload = false)
    {
        int cups = 0, served = 0, servedAt = -1, favours = 0;
        var log = new List<string>();
        var coffee = new Goal("coffee", 30) { Aim = new Aim(new[] { new FactRange("served") }) };
        Opportunity Step(string id, int duration, int cost, int score, FactRange[] needs, params FactChange[] changes) =>
            new Opportunity(id, id, coffee, _ => Evaluation.Allow(score, "could do"), new Npc.Execution.ActionPolicy(Duration: duration, Cooldown: 0))
                { Step = new PlanStep(needs, changes, cost) };
        var jobs = new[] {
            Step("take-cup", 1, 1, -60, new FactRange[0], new FactChange("cups", 1)) with { Incident = new Incident(1, Within: 8) },
            Step("wash-cup", 3, 3, 10, new FactRange[0], new FactChange("cups", 1)),
            Step("serve", 1, 1, 10, new[] { new FactRange("cups") }, new FactChange("served", 1), new FactChange("cups", -1))
        };
        var npc = new NpcAgent("barista", board: new WorkBoard());
        if (hears) npc.Observe(new Experience(1, 0, "colleague", "offered-cup", warmth, TargetId: "barista"));
        for (int tick = 0; tick <= 8; tick++)
        {
            npc.AdvanceTo(tick);
            if (tick == takenBackAt) npc.Observe(new Experience(2, tick, "colleague", "needs-cup", 10, TargetId: "barista"), resolves: 1);
            if (npc.Execution.Current is { Remaining: 0 } job)
            {
                var token = npc.CurrentToken;
                if (!npc.TryComplete(token, _ => true) || npc.TryComplete(token, _ => true)) throw new Exception("Cafe motive: wrong completion");
                if (job.ActionId == "serve") { cups--; served++; servedAt = tick; }
                else { cups++; if (job.ActionId == "take-cup") favours++; }
            }
            var step = npc.Pursue(jobs, _ => true, new Dictionary<string, int> { ["cups"] = cups, ["served"] = served });
            log.Add(tick + ":" + npc.Execution.Current?.ActionId + "/" + npc.Execution.Current?.Remaining + "/" +
                step.Plan?.Decision.Trace.First(t => t.Id == "take-cup").Evaluation.Reason);
            if (!reload) continue;
            var old = npc.CurrentToken;
            var saved = PortSave.RoundTrip(npc.Capture("cafe"));
            npc.Dispose();
            npc = NpcAgent.Restore("cafe", "barista", saved, new WorkBoard());
            if (npc.TryComplete(old, _ => true)) throw new Exception("Cafe motive: callback from before the load");
        }
        log.Add(npc.Execution.Version + " " + npc.Execution.Last);
        npc.Dispose();
        return (string.Join(" ", log), servedAt, favours);
    }

    public static void Verify()
    {
        string Check(string what, Func<bool, (string Log, int ServedAt, int Favours)> play, int servedAt, int favours, string start)
        {
            var run = play(false);
            if (run.ServedAt != servedAt || run.Favours != favours || !run.Log.StartsWith(start)) throw new Exception("Cafe motive: " + what + ": " + run);
            if (play(false) != run || play(true) != run) throw new Exception("Cafe motive: loading or repeating changed the shift: " + run);
            return servedAt + "/" + favours;
        }
        var mumbled = Check("did not wash a cup instead", r => Shift(20, reload: r), 4, 0, "0:wash-cup/3/no_motive ");
        var warm = Check("did not accept the cup", r => Shift(80, reload: r), 2, 1, "0:take-cup/1/could do ");
        var unheard = Check("took a cup nobody offered", r => Shift(80, hears: false, reload: r), 4, 0, "0:wash-cup/3/event_unnoticed ");
        var takenBack = Check("did not start over at the sink", r => Shift(80, takenBackAt: 1, reload: r), 5, 0, "0:take-cup/1/could do 1:wash-cup/3/event_unnoticed ");
        Console.WriteLine($"MOTIVE_PASS Cafe served_at/favours mumbled={mumbled} warm={warm} unheard={unheard} taken_back={takenBack} restored=continuous");
    }
}

// A guest wants a latte. The game says what each action needs and changes, never in which order to do them.
// The fridge, the coins and the guest belong to the game and change only when the kit confirms a completion.
public static class EmptyFridge
{
    private static (string Log, string Route, int ServedAt, int Coins, int Favours, int WipedAt) Shift(int fridge = 0, int coins = 5, bool neighbour = true,
        int takenAt = -1, bool spills = false, int tipAt = -1, bool shop = true, int leavesAt = -1, bool reload = false)
    {
        int guests = 1, milk = 0, foam = 0, served = 0, favours = 0, servedAt = -1, wipedAt = -1;
        string route = "";
        var log = new List<string>();
        var latte = new Goal("latte", 30) { Aim = new Aim(new[] { new FactRange("served") }) };
        Opportunity Step(string id, int duration, int cost, FactRange[] needs, params FactChange[] changes) =>
            new Opportunity(id, id, latte, _ => Evaluation.Allow(10, "guest waiting"), new Npc.Execution.ActionPolicy(Duration: duration, Cooldown: 0))
                { Step = new PlanStep(needs, changes, cost) };
        FactRange Has(string fact, int amount = 1) => new FactRange(fact, amount);
        FactChange Add(string fact, int amount) => new FactChange(fact, amount);
        var jobs = new[] {
            new Opportunity("wipe", "counter", new Goal("shift", 0), _ => wipedAt < 0 ? Evaluation.Allow(20, "sticky") : Evaluation.Block("clean"),
                new Npc.Execution.ActionPolicy(Duration: 5, Cooldown: 0)),
            Step("serve", 1, 1, new[] { Has("foam"), Has("guests") }, Add("served", 1), Add("foam", -1), Add("guests", -1)),
            Step("put-back", 1, 1, new[] { Has("milk") }, Add("milk", -1), Add("fridge", 1)),
            Step("borrow-milk", 2, 4, new[] { Has("neighbour") }, Add("milk", 1)),
            Step("steam", 1, 1, new[] { Has("milk") }, Add("foam", 1), Add("milk", -1)),
            Step("buy-milk", 3, 3, new[] { Has("coins", 3) }, Add("milk", 1), Add("coins", -3)),
            Step("take-milk", 1, 1, new[] { Has("fridge") }, Add("milk", 1), Add("fridge", -1))
        };
        // The game has the last word before a start, while working and before the effect. The kit is not told about the shop rule.
        bool Valid(Npc.Execution.Activity a) => a.ActionId switch
        {
            "take-milk" => fridge > 0, "buy-milk" => shop && coins >= 3, "borrow-milk" => neighbour,
            "steam" or "put-back" => milk > 0, "serve" => foam > 0 && guests > 0, _ => wipedAt < 0
        };
        var npc = new NpcAgent("barista", board: new WorkBoard());
        for (int tick = 0; tick <= 14; tick++)
        {
            npc.AdvanceTo(tick);
            if (tick == takenAt) fridge--;
            if (tick == tipAt) coins += 3;
            if (tick == leavesAt) guests--;
            if (npc.Execution.Current is { Remaining: 0 } job)
            {
                var token = npc.CurrentToken;
                if (job.ActionId == "steam" && spills)
                {
                    spills = false;
                    milk--;
                    npc.TryFail(token, "spilled");
                }
                else if (npc.TryComplete(token, Valid))
                    switch (job.ActionId)
                    {
                        case "take-milk": fridge--; milk++; break;
                        case "buy-milk": coins -= 3; milk++; break;
                        case "borrow-milk": favours++; milk++; break;
                        case "put-back": milk--; fridge++; break;
                        case "steam": milk--; foam++; break;
                        case "serve": foam--; guests--; served++; servedAt = tick; break;
                        default: wipedAt = tick; break;
                    }
                if (npc.TryComplete(token, _ => true)) throw new Exception("Cafe plan: completed twice");
            }
            var facts = new Dictionary<string, int> { ["fridge"] = fridge, ["milk"] = milk, ["foam"] = foam, ["coins"] = coins,
                ["guests"] = guests, ["served"] = served, ["neighbour"] = neighbour ? 1 : 0 };
            var step = npc.Pursue(jobs, Valid, facts);
            var path = step.Plan != null && step.Plan.Routes.TryGetValue("latte", out var found) ? string.Join(">", found) : "-";
            if (tick == 0) route = path;
            log.Add(tick + ":" + npc.Execution.Current?.ActionId + "/" + npc.Execution.Current?.Remaining + "/" + path);
            if (!reload) continue;
            var old = npc.CurrentToken;
            var saved = PortSave.RoundTrip(npc.Capture("cafe"));
            npc.Dispose();
            npc = NpcAgent.Restore("cafe", "barista", saved, new WorkBoard());
            if (npc.TryComplete(old, _ => true)) throw new Exception("Cafe plan: callback from before the load");
        }
        log.Add(npc.Execution.Version + " " + npc.Execution.Last + " milk=" + milk + " foam=" + foam);
        npc.Dispose();
        return (string.Join(" ", log), route, servedAt, coins, favours, wipedAt);
    }

    public static void Verify()
    {
        string Check(string what, Func<bool, (string Log, string Route, int ServedAt, int Coins, int Favours, int WipedAt)> play,
            string route, int servedAt, int coins, int favours, int wipedAt)
        {
            var run = play(false);
            if (run.Route != route || run.ServedAt != servedAt || run.Coins != coins || run.Favours != favours || run.WipedAt != wipedAt)
                throw new Exception("Cafe plan: " + what + ": " + run);
            if (play(false) != run || play(true) != run) throw new Exception("Cafe plan: loading or repeating changed the shift: " + run);
            return (servedAt < 0 ? "never" : servedAt.ToString()) + "/" + coins + "/" + favours;
        }
        const string buy = "buy-milk>steam>serve";
        const string take = "take-milk>steam>serve";
        var stocked = Check("did not use the milk at hand", r => Shift(fridge: 1, reload: r), take, 3, 5, 0, 8);
        var empty = Check("did not buy milk", r => Shift(reload: r), buy, 5, 2, 0, 10);
        var taken = Check("did not notice that the milk was gone", r => Shift(fridge: 1, takenAt: 1, reload: r), take, 6, 2, 0, 11);
        var spilled = Check("did not recover from the spill", r => Shift(fridge: 1, spills: true, reload: r), take, 7, 2, 0, 12);
        var broke = Check("did not wait for money", r => Shift(coins: 2, neighbour: false, tipAt: 4, reload: r), "-", 9, 2, 0, 10);
        var banned = Check("did not find another way", r => Shift(shop: false, reload: r), "borrow-milk>steam>serve", 4, 5, 1, 9);
        var left = Check("bought milk for nobody", r => Shift(leavesAt: 1, reload: r), buy, -1, 5, 0, 6);
        Console.WriteLine($"PLAN_PASS Cafe served_at/coins/favours stocked={stocked} empty={empty} taken={taken} spilled={spilled} broke_then_tip={broke} " +
            $"shop_forbidden={banned} guest_left={left} restored=continuous");
    }
}

// Coffee is spilled and the colleague fetches a towel. Someone may mop it first, and another cup may fall.
// This host always says yes when asked, so only the kit knows which spill the work in progress is for.
public static class SpilledCoffee
{
    private static (string Log, string MoppedAt, int Starts, int Towels, int WashedAt) Shift(int wipedAt = -1, int nextAt = -1,
        bool busyHost = true, bool reload = false)
    {
        int towels = 3, starts = 0, washedAt = -1, spill = 0, lastId = 0;
        var mopped = new List<int>();
        var log = new List<string>();
        var board = new WorkBoard();
        var npc = new NpcAgent("colleague", board: board, preferences: new Dictionary<string, int> { ["tidy"] = 20 });
        Experience Seen(int tick, string kind) =>
            new Experience(++lastId, tick, "guest", kind, 50, TargetId: "floor", Perception: PerceptionType.Witness);
        for (int tick = 0; tick <= 14; tick++)
        {
            npc.AdvanceTo(tick);
            if (tick == 1) { npc.Observe(Seen(tick, "spill")); spill = lastId; }
            if (tick == wipedAt)
            {
                npc.Observe(Seen(tick, "wiped"), resolves: spill);
                if (board.OwnerOf("floor") != null) throw new Exception("Cafe cause: the clean floor is still reserved");
            }
            if (tick == nextAt) { npc.Observe(Seen(tick, "spill")); spill = lastId; }
            if (npc.Execution.Current is { Remaining: 0 } job)
            {
                var token = npc.CurrentToken;
                if (!npc.TryComplete(token, _ => true) || npc.TryComplete(token, _ => true)) throw new Exception("Cafe cause: wrong completion");
                if (job.ActionId == "mop") { towels--; mopped.Add(tick); }
                else washedAt = tick;
            }
            if (!busyHost || tick <= 1 || tick >= 5)
            {
                var jobs = new List<Opportunity>();
                if (washedAt < 0) jobs.Add(new Opportunity("wash", "sink", new Goal("shift", 0), _ => Evaluation.Allow(40, "dirty"),
                    new Npc.Execution.ActionPolicy(Duration: 6, Cooldown: 0)));
                // The latest spill is offered. It must not stand in for the one already being mopped.
                if (spill > 0) jobs.Add(new Opportunity("mop", "floor", new Goal("tidy", 0), _ => Evaluation.Allow(10, "towel at hand"),
                    new Npc.Execution.ActionPolicy(Duration: 3, Cooldown: 0)) { Incident = new Incident(spill, Within: 8) });
                var step = npc.Pursue(jobs, _ => true).Step;
                if (npc.Execution.Current?.ActionId == "mop" && (step == PursuitStep.Started || step == PursuitStep.Interrupted)) starts++;
            }
            log.Add(tick + ":" + npc.Execution.Current?.ActionId + "/" + npc.Execution.Current?.Remaining + "/" + board.OwnerOf("floor"));
            if (!reload) continue;
            var old = npc.CurrentToken;
            var saved = PortSave.RoundTrip(npc.Capture("cafe"));
            npc.Dispose();
            npc = NpcAgent.Restore("cafe", "colleague", saved, board = new WorkBoard());
            if (npc.TryComplete(old, _ => true)) throw new Exception("Cafe cause: callback from before the load");
        }
        log.Add(npc.Execution.Version + " " + npc.Execution.Last);
        npc.Dispose();
        return (string.Join(" ", log), string.Join(",", mopped), starts, towels, washedAt);
    }

    public static void Verify()
    {
        string Check(string what, string moppedAt, int starts, int towels, int washedAt, int wipedAt = -1, int nextAt = -1, bool busyHost = true)
        {
            var run = Shift(wipedAt, nextAt, busyHost);
            if (run.MoppedAt != moppedAt || run.Starts != starts || run.Towels != towels || run.WashedAt != washedAt)
                throw new Exception("Cafe cause: " + what + ": " + run);
            if (Shift(wipedAt, nextAt, busyHost, reload: true) != run) throw new Exception("Cafe cause: loading changed the shift: " + run);
            return (moppedAt == "" ? "never" : moppedAt) + "/" + run.Starts + "/" + run.Towels;
        }
        var alone = Check("did not mop once", "4", 1, 2, 10);
        var wiped = Check("mopped a clean floor", "", 1, 3, 10, wipedAt: 2);
        var later = Check("finished the second spill with work done for the first", "8", 2, 2, 13, wipedAt: 2, nextAt: 3);
        var swapped = Check("passed the new spill off as the old one", "5", 2, 2, 10, wipedAt: 2, nextAt: 2, busyHost: false);
        var both = Check("mixed up two open spills", "4,7", 2, 1, 12, nextAt: 3, busyHost: false);
        Console.WriteLine($"CAUSE_PASS Cafe mopped_at/starts/towels alone={alone} wiped={wiped} wiped_then_spilled={later} swapped={swapped} both={both} restored=continuous");
    }
}

// The player runs the counter and it fills up. Nobody asks the colleague for help.
// Every colleague gets the same two jobs. What they saw, who they are and what the player allows make the difference.
public static class CounterRush
{
    private static (string Log, int Served, int Starts, int ServedAt, int WashedAt, string Why) Work(int like = 20, bool sees = true,
        int importance = 45, Func<int, bool> allowed = null!, bool reload = false)
    {
        int tick = 0, queue = 1, cups = 1, served = 0, starts = 0, servedAt = -1, washedAt = -1;
        bool Allowed() => allowed == null || allowed(tick);
        // The last word belongs to the game: asked before a start, while working and right before the effect.
        bool Valid(Activity a) => a.ActionId == "serve-next" ? Allowed() && queue > 0 : cups > 0;
        var jobs = new[] {
            new Opportunity("wash", "sink", new Goal("shift", 0), _ => cups > 0 ? Evaluation.Allow(40, "dirty") : Evaluation.Block("clean"),
                new Npc.Execution.ActionPolicy(Duration: 4, Cooldown: 0)),
            new Opportunity("serve-next", "queue", new Goal("lend-a-hand", 0), _ => queue == 0 ? Evaluation.Block("nobody waiting")
                : Allowed() ? Evaluation.Allow(10, "could help") : Evaluation.Block("not_permitted"),
                new Npc.Execution.ActionPolicy(Duration: 2, Cooldown: 0)) { Incident = new Incident(1, Within: 8) }
        };
        var npc = new NpcAgent("colleague", board: new WorkBoard(), preferences: new Dictionary<string, int> { ["lend-a-hand"] = like });
        var log = new List<string>();
        string why = "";
        for (tick = 0; tick <= 12; tick++)
        {
            npc.AdvanceTo(tick);
            var rush = new Experience(1, 1, "player", "counter-rush", importance, Perception: PerceptionType.Witness);
            if (sees && tick >= 1 && npc.Observe(rush) != (tick == 1)) throw new Exception("Cafe: the same rush counted twice");
            if (npc.Execution.Current is { Remaining: 0 } job)
            {
                var token = npc.CurrentToken;
                bool done = npc.TryComplete(token, Valid);
                if (npc.TryComplete(token, _ => true)) throw new Exception("Cafe: wrong completion");
                if (done && job.ActionId == "serve-next") { queue--; served++; servedAt = tick; }
                else if (done) { cups--; washedAt = tick; }
            }
            var step = npc.Pursue(jobs, Valid);
            if (npc.Execution.Current?.ActionId == "serve-next" && (step.Step == PursuitStep.Started || step.Step == PursuitStep.Interrupted)) starts++;
            var row = step.Plan?.Decision.Trace.FirstOrDefault(t => t.Id == "serve-next")?.Evaluation.Reason;
            if (tick == 2) why = row ?? "";
            log.Add(tick + ":" + step.Step + "/" + npc.Execution.Current?.ActionId + "/" + npc.Execution.Current?.Remaining + "/" + row);
            if (!reload) continue;
            var old = npc.CurrentToken;
            var saved = PortSave.RoundTrip(npc.Capture("cafe"));
            npc.Dispose();
            npc = NpcAgent.Restore("cafe", "colleague", saved, new WorkBoard());
            if (npc.TryComplete(old, _ => true)) throw new Exception("Cafe: callback from before the load");
        }
        var handled = npc.Capture("cafe").HandledEvents;
        log.Add(npc.Execution.Version + " " + npc.Execution.Last + " handled=" + (handled == null ? "" : string.Join(",", handled)));
        npc.Dispose();
        return (string.Join(" ", log), served, starts, servedAt, washedAt, why);
    }

    public static void Verify()
    {
        Func<int, bool> never = _ => false, later = t => t >= 3, tooLate = t => t >= 9, during = t => t < 2 || t > 4, atEffect = t => t != 3;
        var kind = Work();
        var away = Work(sees: false);
        var aloof = Work(like: -60);
        var calm = Work(importance: 5);
        var forbidden = Work(allowed: never);
        var permitted = Work(allowed: later);
        var stale = Work(allowed: tooLate);
        var revoked = Work(allowed: during);
        var lastMoment = Work(allowed: atEffect);
        void Check((string Log, int Served, int Starts, int ServedAt, int WashedAt, string Why) run, int served, int starts, int servedAt, int washedAt, string what)
        {
            if (run.Served != served || run.Starts != starts || run.ServedAt != servedAt || run.WashedAt != washedAt)
                throw new Exception("Cafe intervention: " + what + ": " + run);
        }
        Check(kind, 1, 1, 3, 6, "did not help once and go back to the cups");
        Check(away, 0, 0, -1, 4, "helped with a rush nobody saw");
        Check(aloof, 0, 0, -1, 4, "helped without wanting to");
        Check(calm, 1, 1, 6, 4, "dropped the cups for a trifle");
        Check(forbidden, 0, 0, -1, 4, "went behind the counter without permission");
        Check(permitted, 1, 1, 5, 6, "forgot the rush while waiting for permission");
        Check(stale, 0, 0, -1, 4, "answered an old rush");
        Check(revoked, 0, 1, -1, 5, "served after permission was withdrawn");
        Check(lastMoment, 0, 1, -1, 6, "served although permission ended at the last moment");
        if (!kind.Log.Contains("1:Interrupted/serve-next/2/could help") || !kind.Log.Contains("3:Resumed/wash/3/event_handled") ||
            away.Why != "event_unnoticed" || aloof.Why != "no_motive" || forbidden.Why != "not_permitted" || !stale.Log.Contains("9:Idle///event_stale"))
            throw new Exception("Cafe intervention: wrong reason: " + kind + away + aloof + forbidden + stale);
        if (Work() != kind || Work(allowed: during) != revoked || Work(allowed: atEffect) != lastMoment || Work(reload: true) != kind || Work(allowed: later, reload: true) != permitted ||
            Work(allowed: during, reload: true) != revoked || Work(allowed: atEffect, reload: true) != lastMoment || Work(like: -60, reload: true) != aloof)
            throw new Exception("Cafe intervention: loading or repeating changed the shift");
        Console.WriteLine($"INTERVENE_PASS Cafe requests=0 kind_served={kind.Served}@{kind.ServedAt} washed@{kind.WashedAt} away={away.Served}/{away.Why} aloof={aloof.Served}/{aloof.Why} " +
            $"calm_served@{calm.ServedAt} forbidden={forbidden.Served}/{forbidden.Why} later_served@{permitted.ServedAt} stale={stale.Served} revoked={revoked.Served}of{revoked.Starts} last_moment={lastMoment.Served}of{lastMoment.Starts} restored=continuous");
    }
}

// Everyone behind the counter sees the same three jobs with the same base scores.
// Nobody is told what to want: only their own needs and the clock differ.
public static class QuietShift
{
    private const int Close = 24;

    private static Opportunity Job(string id, string target, int score, int duration) =>
        new Opportunity(id, target, new Goal("shift", 0), _ => Evaluation.Allow(score, "free"),
            new Npc.Execution.ActionPolicy(Duration: duration, Cooldown: 0));

    private static Opportunity Serving(Opportunity job, string need) =>
        job with { Policy = job.Policy! with { Serves = new Relief(need, 80) } };

    private static readonly Opportunity[] Jobs = {
        Job("brew", "machine", 55, 2), Serving(Job("lunch", "staff-table", 25, 2), "food"), Serving(Job("stool", "stool", 25, 3), "rest")
    };

    private static NpcAgent Barista(string need, WorkBoard board) => need == "" ? new NpcAgent("barista", board: board)
        : new NpcAgent("barista", new[] { new Need("food", Rise: need == "food" ? 5 : 0), new Need("rest", Rise: need == "rest" ? 5 : 0) }, board: board);

    // The host owns the counters. It adds one only when the kit confirms a completion.
    private static (List<string> Trace, Dictionary<string, int> Done, string State) Work(string need, int tableFreeAt = 0, bool reload = false)
    {
        var board = new WorkBoard();
        var player = tableFreeAt > 0 ? board.TryReserve("staff-table", "player") : null;
        var npc = Barista(need, board);
        var trace = new List<string>();
        var done = new Dictionary<string, int> { ["brew"] = 0, ["lunch"] = 0, ["stool"] = 0 };
        for (int tick = 0; tick <= Close; tick++)
        {
            if (tick == tableFreeAt) player?.Dispose();
            npc.AdvanceTo(tick);
            if (npc.Execution.Current is { Remaining: 0 } job)
            {
                var token = npc.CurrentToken;
                if (!npc.TryComplete(token, _ => true) || npc.TryComplete(token, _ => true)) throw new Exception("Cafe: wrong completion");
                done[job.ActionId]++;
            }
            npc.Pursue(Jobs, _ => true);
            trace.Add((npc.CurrentGoal == null ? "-" : npc.CurrentGoal.Need + "@" + npc.CurrentGoal.FormedAt) + "/" + npc.Execution.Current?.ActionId);
            if (!reload) continue;
            var old = npc.CurrentToken;
            var saved = PortSave.RoundTrip(npc.Capture("cafe"));
            npc.Dispose();
            board = new WorkBoard();
            if (tick < tableFreeAt) player = board.TryReserve("staff-table", "player");
            npc = NpcAgent.Restore("cafe", "barista", saved, board);
            if (npc.TryComplete(old, _ => true)) throw new Exception("Cafe: callback from before the load");
        }
        var state = npc.Execution.Version + " " + npc.Execution.Current + " " + npc.Execution.Last + " " +
            string.Join(",", npc.Needs.Select(n => n.Id + ":" + n.Level));
        npc.Dispose();
        return (trace, done, state);
    }

    public static void Verify()
    {
        var hungry = Work("food");
        var tired = Work("rest");
        var plain = Work("");
        var waiting = Work("food", tableFreeAt: 16);
        void Check(bool ok, string what) { if (!ok) throw new Exception("Cafe needs: " + what); }

        Check(hungry.Trace[0] == "-/brew" && tired.Trace[0] == "-/brew", "started with a need nobody had yet");
        Check(hungry.Trace[10] == "food@10/lunch" && tired.Trace[10] == "rest@10/stool", "same jobs, different needs, same choice");
        Check(plain.Trace.All(t => t == "-/brew") && plain.Done["brew"] == Close / 2, "an NPC without needs changed");
        Check(hungry.Done["lunch"] == 2 && hungry.Done["stool"] == 0 && tired.Done["stool"] == 1 && tired.Done["lunch"] == 0, "wrong meals or breaks");
        Check(waiting.Trace.Skip(10).Take(6).All(t => t == "food@10/brew") && waiting.Trace[16] == "food@10/lunch", "forgot lunch while the table was taken");
        foreach (var (need, free, live) in new[] { ("food", 0, hungry), ("rest", 0, tired), ("food", 16, waiting) })
        {
            var again = Work(need, free);
            var loaded = Work(need, free, reload: true);
            Check(live.Trace.SequenceEqual(again.Trace) && live.State == again.State, "same inputs diverged");
            Check(live.Trace.SequenceEqual(loaded.Trace) && live.State == loaded.State && live.Done.SequenceEqual(loaded.Done), "loading changed the shift");
        }
        Console.WriteLine($"NEEDS_PASS Cafe tick=10 hungry={hungry.Trace[10]} tired={tired.Trace[10]} plain={plain.Trace[10]} " +
            $"table_taken={waiting.Trace[15]} table_free={waiting.Trace[16]} meals={hungry.Done["lunch"]} restored=continuous");
    }
}
