using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npc.Autonomy;
using Npc.Decision;
using Npc.Execution;
using Npc.Relationship;

public static class RpgPort
{
    public static Opportunity[] Duties(int pressure) => new Opportunity[]
    {
        new("catalogue", "archive", new Goal("research", 0), _ => Evaluation.Allow(51, "codex"),
            new Npc.Execution.ActionPolicy(Duration: 3), ExperienceKey: "catalogue"),
        new("translate", "traveler:1", new Goal("interpret", 10), _ => pressure >= 63
            ? Evaluation.Allow(pressure, "language barrier") : Evaluation.Block("no visitor"),
            new Npc.Execution.ActionPolicy(Duration: 1), ExperienceKey: "translate")
    };

    public static void Main()
    {
        var runner = new ActionRunner("medic");
        var trust = new TrustMap().Apply("leader", 1, -30);
        var order = runner.Observe("rush", "gate", "leader");
        var scene = new NpcInput("medic", order, "rush", new Dictionary<string, int> { ["wounded"] = 1 }, Array.Empty<Memory>());
        var action = new Decider().Decide(scene, new IActionRule[] {
            new ActionRule("rush", _ => trust.Get("leader") < 40 ? Evaluation.Refuse("unsafe") : Evaluation.Allow(75, "obey")),
            new ActionRule("heal", s => s.Facts["wounded"] > 0 ? Evaluation.Allow(60, "wounded") : Evaluation.Block("fine"))
        });
        if (action.Command != CommandResult.Refused || action.SelectedId != "heal" ||
            !runner.TryStart(action, new(), a => a.TargetId == "scout", _ => "scout") ||
            !runner.TryComplete(runner.CurrentToken, _ => true)) throw new Exception("RPG: expected treatment");
        Console.WriteLine("RPG: risky order refused, treated the wounded scout");

        var medic = new NpcAgent("field-medic");
        var rescue = new Goal("rescue", 45, Until: 5);
        Opportunity[] offers = {
            new("heal-a", "fighter", rescue, s => Evaluation.Allow(s.Facts["fighter"], "injury")),
            new("heal-b", "archer", rescue, s => Evaluation.Allow(s.Facts["archer"], "injury")),
            new("defend", "gate", new Goal("defense", 0), _ => Evaluation.Allow(90, "threat"))
        };
        var injuries = new Dictionary<string, int> { ["fighter"] = 20, ["archer"] = 70 };
        var plan = medic.Decide(offers, injuries);
        if (plan.Selected?.TargetId != "archer" || !medic.TryStart(plan, _ => true)
            || !medic.TryComplete(medic.CurrentToken, _ => true)) throw new Exception("Triage failed");
        medic.AdvanceTo(5);
        if (medic.Decide(offers, injuries).Selected?.Id != "defend") throw new Exception("Expired rescue");

        var party = new WorkBoard();
        using var healer = new NpcAgent("healer", board: party);
        using var ranger = new NpcAgent("ranger", board: party);
        var support = ranger.Decide(offers, injuries);
        if (!healer.TryStart(healer.Decide(offers, injuries), _ => true) || ranger.TryStart(support, _ => true)
            || ranger.Decide(offers, injuries).Selected?.Id != "defend")
            throw new Exception("RPG: redundant rescue");

        var career = new NpcAgent("knight");
        var duty = new Goal("escort", 0);
        var training = new[] {
            new Opportunity("shield", "ally", duty, _ => Evaluation.Allow(40, "shield"), ExperienceKey: "escort:ally"),
            new Opportunity("pursue", "enemy", duty, _ => Evaluation.Allow(50, "pursue"))
        };
        if (career.Decide(training).Selected?.Id != "pursue") throw new Exception("Untrained choice");
        career.Learn(1, "escort:ally", 20, 100);
        for (int id = 2; id <= 8; id++)
            career.Remember("leader:left", new(id, 0, "leader", "left", 30, TargetId: "knight"));
        var save = PortSave.RoundTrip(career.Capture("rpg"));
        var knight = NpcAgent.Restore("rpg", "knight", save);
        if (knight.Remember("leader:left", new(8, 0, "leader", "left", 30, TargetId: "knight"))
            || knight.Recollections["leader:left"].Count != 7) throw new Exception("Wrong refusal count");
        knight.AdvanceTo(10);
        if (knight.Decide(training).Selected?.Id != "shield") throw new Exception("Forgot escort");
        Console.WriteLine("RPG: past escort improved shielding priority");

        // Same order, same trust. The host decides which risk a companion will accept.
        Plan Cross(NpcAgent ally) => ally.Decide(new Opportunity[] {
            new("cross", "bridge", new Goal("advance", 0), _ =>
                ally.Trust.Get("leader") + ally.PreferenceFor("risk") >= 55
                    ? Evaluation.Allow(60, "confident") : Evaluation.Refuse("needs_cover"), PreferenceKey: "risk"),
            new("together", "leader", new Goal("support", 0), _ => Evaluation.Allow(50, "pair"))
        }, request: "cross", requester: "leader");
        using var brave = new NpcAgent("brave", preferences: new Dictionary<string, int> { ["risk"] = 10 });
        using var wary = new NpcAgent("wary", preferences: new Dictionary<string, int> { ["risk"] = -10 });
        var counter = Cross(wary);
        if (Cross(brave).Decision.Command != CommandResult.Accepted ||
            counter.Decision.Command != CommandResult.Refused || counter.Selected?.Id != "together")
            throw new Exception("RPG: preferences lost");
        Console.WriteLine("RPG: one crossed, one proposed going together");
        WolfFight.Verify();
        WolfAmbush.Verify();
        PinnedPlayer.Verify();
        BridgeOgre.Verify();
        TrollLedge.Verify();
        OpenFlank.Verify();
        DrakeAgain.Verify();
        HealedDrake.Verify();
        SquiresCall.Verify();
        LastGate.Verify();
        UnderTheShields.Verify();
        EnemyEars.Verify();
    }
}

#nullable enable
// Holt holds the gate and talks at the same time. A slow or missing answer never delays the fight, and he only speaks of what he went through.
public static class UnderTheShields
{
    private const string Flank = "카라가 옆을 맡겠다고 해 놓고 달아나서 화가 난다", Bite = "늑대에게 물려서 잠시 몸을 피하고 싶다", Gate = "성문 앞에서 방패로 버티고 있다";

    // A SIMULATED model: it repeats the motive it was given, so a shown line proves what reached the prompt. It says nothing about real generation.
    private sealed class Echo : IDialogueModel
    {
        public Task Thinking = Task.CompletedTask;
        public bool LeakedId { get; private set; }
        public async Task<string?> GenerateAsync(DialoguePrompt prompt, CancellationToken token)
        {
            foreach (var message in prompt.Messages!)
                foreach (char c in message.Content) LeakedId |= c < 128 && char.IsLetter(c);
            var answer = "네, 듣고 있어요.";
            foreach (var line in prompt.Messages![0].Content.Split('\n'))
                if (line.StartsWith("[내 속마음] ")) answer = line.Substring(8) + ".";
            await Thinking.ConfigureAwait(false);
            return answer;
        }
    }

    private static string? Tell(SpeechCue cue) => cue.Kind == SpeechCueKind.Conflict ? Flank : cue.Kind == SpeechCueKind.Goal ? Bite : Gate;

    private static SpeechScene Scene(string listener) => new SpeechScene(new SpeechProfile("홀트", "무뚝뚝한 방패병", "반말"),
        listener, listener == "kara" ? "카라" : "척후병", "성문이 공격받고 있다") { WhileWorking = true, OnlyNewMotive = true, Motive = Tell };

    // Tick 0: Kara promises to guard the flank. Tick 1: she holds or flees, a wolf may bite, and Holt starts holding the gate for eight ticks.
    private static NpcAgent Fight(bool bitten, bool fled, bool noticed = true)
    {
        var kara = new NpcAgent("kara");
        var holt = new NpcAgent("holt", new[] { new Need("safety", Triggers: new Dictionary<string, int> { ["bite"] = 70 }) });
        var guard = new Opportunity("guard-flank", "flank", new Goal("favour", 0), _ => Evaluation.Allow(50, "sure"), new Npc.Execution.ActionPolicy(Duration: 1));
        var hold = new Opportunity("hold-gate", "gate", new Goal("defense", 0), _ => Evaluation.Allow(60, "attack"), new Npc.Execution.ActionPolicy(Duration: 8));
        if (!kara.TryStart(kara.Decide(new[] { guard }, request: guard.Id, requester: "holt"), _ => true)) throw new Exception("RPG talk: Kara never agreed");
        kara.AdvanceTo(1);
        holt.AdvanceTo(1);
        if (!(fled ? kara.TryCancel(kara.CurrentToken, "fled") : kara.TryComplete(kara.CurrentToken, _ => true))) throw new Exception("RPG talk: no result");
        if (noticed) holt.ObserveDeed(1, kara.LastDeed!, 40);
        kara.Dispose();
        if (bitten) holt.Observe(new Npc.Memory.Experience(2, 1, "wolf", "bite", 60));
        if (!holt.TryStart(holt.Decide(new[] { hold }), _ => true)) throw new Exception("RPG talk: nobody holds the gate");
        holt.AdvanceTo(3);
        return holt;
    }

    private static string Talk(NpcAgent holt, string listener, IDialogueModel model, Action? during = null)
    {
        var chat = new Conversation(holt.Id, listener);
        var turn = holt.TryBeginSpeech(chat, Scene(listener), new DialogueService(model));
        if (turn == null) return "-";
        during?.Invoke();
        turn.Ready.GetAwaiter().GetResult();
        if (!holt.TryPresentSpeech(turn, chat, Scene(listener), out var line)) return "dropped";
        return line!.Text == Flank + "." ? "flank" : line.Text == Bite + "." ? "bite" : line.Text == Gate + "." ? "gate" : line.Text;
    }

    private static string Finish(NpcAgent holt)
    {
        for (long tick = holt.Tick; tick <= 20; tick++)
        {
            holt.AdvanceTo(tick);
            var token = holt.CurrentToken;
            if (!holt.TryComplete(token, _ => true)) continue;
            if (holt.TryComplete(token, _ => true)) throw new Exception("RPG talk: held the gate twice");
            return $"{holt.LastDeed!.ActionId}@{holt.LastDeed.Tick}/{holt.LastDeed.Status}";
        }
        return "never";
    }

    private static (string Lines, string End, string State) Battle(string listener, bool bitten, bool fled, bool noticed, bool reload)
    {
        var holt = Fight(bitten, fled, noticed);
        var model = new Echo();
        var lines = "";
        for (int i = 0; i < 4; i++)
        {
            lines += (i == 0 ? "" : ">") + Talk(holt, listener, model);
            if (!reload) continue;
            var saved = PortSave.RoundTrip(holt.Capture("rpg"));
            holt.Dispose();
            holt = NpcAgent.Restore("rpg", "holt", saved);
        }
        if (model.LeakedId) throw new Exception("RPG talk: an internal id reached the model");
        var state = holt.Execution.Version + " " + holt.CurrentGoal + " " + holt.Trust.Get("kara") + " " + string.Join(",", holt.UsedMotives);
        var end = Finish(holt);
        holt.Dispose();
        return (lines, end, state);
    }

    public static void Verify()
    {
        void Check(bool ok, string what) { if (!ok) throw new Exception("RPG talk: " + what); }
        using var unspoken = Fight(true, true);
        var silent = Finish(unspoken);
        Check(silent == "hold-gate@9/Completed", "wrong fight: " + silent);
        foreach (var (name, listener, bitten, fled, noticed, expected) in new[] {
            ("fled_to_kara", "kara", true, true, true, "flank>bite>gate>-"), ("held_to_kara", "kara", true, false, true, "bite>gate>->-"),
            ("fled_unseen_to_kara", "kara", true, true, false, "bite>gate>->-"), ("unhurt_to_kara", "kara", false, true, true, "flank>gate>->-"),
            ("fled_to_scout", "scout", true, true, true, "bite>gate>->-") })
        {
            var live = Battle(listener, bitten, fled, noticed, reload: false);
            Check(live.Lines == expected, $"{name} was {live.Lines}, expected {expected}");
            Check(live.End == silent, name + ": talking changed the fight");
            Check(live == Battle(listener, bitten, fled, noticed, reload: false), name + ": same inputs diverged");
            Check(live == Battle(listener, bitten, fled, noticed, reload: true), name + ": loading changed what he says");
            Console.WriteLine($"MOTIVE_PASS Rpg {name} lines={live.Lines} work={live.End} restored=continuous model=simulated");
        }

        using var broken = Fight(false, false);
        Check(Talk(broken, "kara", new Echo(), () => { if (!broken.TryFail(broken.CurrentToken, "shield broke")) throw new Exception("RPG talk: shield held"); }) == "dropped" &&
            broken.UsedMotives.Count == 0, "boasted about a broken shield");

        // The answer arrives long after the fight. Nothing waited for it.
        using var slow = Fight(true, true);
        var gate = new TaskCompletionSource<bool>();
        var chat = new Conversation("holt", "kara");
        var turn = slow.TryBeginSpeech(chat, Scene("kara"), new DialogueService(new Echo { Thinking = gate.Task })) ?? throw new Exception("RPG talk: no turn");
        Check(!slow.TryPresentSpeech(turn, chat, Scene("kara"), out _), "showed an answer that did not exist");
        Check(Finish(slow) == silent, "the fight waited for the model");
        gate.SetResult(true);
        turn.Ready.GetAwaiter().GetResult();
        Check(!slow.TryPresentSpeech(turn, chat, Scene("kara"), out _) && slow.UsedMotives.Count == 0 && chat.Lines.Count == 0, "a late line was shown");
        Console.WriteLine($"MOTIVE_PASS Rpg shield_broke_meanwhile=dropped slow_model={silent} late_line=dropped ids_in_prompt=0");
    }
}

// Holt must not shout about the open flank once an enemy can hear him, and a healed wound does not speak for the next one. The fight goes on either way.
public static class EnemyEars
{
    private const string Flank = "카라가 옆을 맡겠다고 해 놓고 달아나서 화가 난다", Brave = "카라가 곧 돌아올 테니 든든하다", Bite = "늑대에게 물려서 잠시 몸을 피하고 싶다", Gate = "성문 앞에서 방패로 버티고 있다";

    // A SIMULATED model: it repeats the motive it was given, and answers only when it is let go.
    private sealed class Echo : IDialogueModel
    {
        public readonly TaskCompletionSource<bool> Thinking = new TaskCompletionSource<bool>();
        public async Task<string?> GenerateAsync(DialoguePrompt prompt, CancellationToken token)
        {
            var answer = "";
            foreach (var line in prompt.Messages![0].Content.Split('\n'))
                if (line.StartsWith("[내 속마음] ")) answer = line.Substring(8) + ".";
            await Thinking.Task.ConfigureAwait(false);
            return answer;
        }
    }

    private static SpeechScene Scene(string? flank = Flank, bool enemyListens = false) => new SpeechScene(new SpeechProfile("홀트", "무뚝뚝한 방패병", "반말"), "kara", "카라", "성문이 공격받고 있다")
    {
        WhileWorking = true,
        OnlyNewMotive = true,
        Motive = cue => enemyListens ? null : cue.Kind == SpeechCueKind.Conflict ? flank : cue.Kind == SpeechCueKind.Goal ? Bite : Gate
    };

    private static readonly Opportunity Hold = new Opportunity("hold-gate", "gate", new Goal("defense", 0), _ => Evaluation.Allow(60, "attack"), new Npc.Execution.ActionPolicy(Duration: 8));

    // Tick 1: Holt starts holding the gate for eight ticks. Tick 3: the wolf bites, and all the talking happens.
    private static NpcAgent Fight(bool fled)
    {
        var holt = new NpcAgent("holt", new[] { new Need("safety", Triggers: new Dictionary<string, int> { ["bite"] = 70, ["heal"] = -70 }) });
        holt.AdvanceTo(1);
        if (fled)
        {
            using var kara = new NpcAgent("kara", 1);
            var guard = new Opportunity("guard-flank", "flank", new Goal("favour", 0), _ => Evaluation.Allow(50, "sure"));
            if (!kara.TryStart(kara.Decide(new[] { guard }, request: guard.Id, requester: "holt"), _ => true) || !kara.TryCancel(kara.CurrentToken, "fled") ||
                holt.ObserveDeed(1, kara.LastDeed!, 40) != DeedEffect.Broken) throw new Exception("RPG ears: Kara never fled");
        }
        if (!holt.TryStart(holt.Decide(new[] { Hold }), _ => true)) throw new Exception("RPG ears: nobody holds the gate");
        holt.AdvanceTo(3);
        Suffer(holt, "bite");
        return holt;
    }

    private static void Suffer(NpcAgent holt, string kind)
    {
        holt.Observe(new Npc.Memory.Experience(holt.Journal.LastId + 1, holt.Tick, "wolf", kind, 60));
        holt.Decide(new[] { Hold });
    }

    private static NpcAgent Load(NpcAgent holt, bool reload)
    {
        if (!reload) return holt;
        var saved = PortSave.RoundTrip(holt.Capture("rpg"));
        holt.Dispose();
        return NpcAgent.Restore("rpg", "holt", saved);
    }

    // Asks through the queue, lets something happen, and shows the line in the scene of that moment.
    private static string Shout(NpcAgent holt, SpeechScene now, Action? during = null)
    {
        var model = new Echo();
        using var queue = new SpeechScheduler(new DialogueService(model));
        var chat = new Conversation("holt", "kara");
        var turn = queue.Request(holt, chat, Scene());
        if (turn == null) return "-";
        queue.Pump();
        during?.Invoke();
        model.Thinking.SetResult(true);
        for (int i = 0; i < 1000 && !turn.Ready.IsCompleted; i++)
        {
            queue.Pump();
            Thread.Sleep(2);
        }
        if (!holt.TryPresentSpeech(turn, chat, now, out var line)) return "dropped";
        return line!.Text == Flank + "." ? "flank" : line.Text == Bite + "." ? "bite" : line.Text == Gate + "." ? "gate" : line.Text;
    }

    private static (string Lines, string Fight, string State) End(NpcAgent holt, string lines)
    {
        var state = holt.Execution.Version + " spoke=" + holt.LastSpokeAt + " " + holt.CurrentGoal + " " + string.Join(",", holt.UsedMotives);
        holt.AdvanceTo(8);
        if (holt.TryComplete(holt.CurrentToken, _ => true)) throw new Exception("RPG ears: the gate was left early");
        holt.AdvanceTo(9);
        if (!holt.TryComplete(holt.CurrentToken, _ => true)) throw new Exception("RPG ears: the gate was lost");
        var fight = holt.LastDeed!.ActionId + "@" + holt.LastDeed.Tick;
        holt.Dispose();
        return (lines, fight, state);
    }

    private static (string Lines, string Fight, string State) Overheard(string change, bool reload)
    {
        var holt = Fight(fled: true);
        var lines = Shout(holt, change == "friends_only" ? Scene() : change == "enemy_listens" ? Scene(enemyListens: true) : Scene(Brave));
        holt = Load(holt, reload);
        return End(holt, lines + ">" + Shout(holt, Scene()));
    }

    private static (string Lines, string Fight, string State) BittenAgain(string change, bool reload)
    {
        var holt = Fight(fled: false);
        var lines = Shout(holt, Scene());
        foreach (var kind in change.Split('+'))
        {
            holt = Load(holt, reload);
            if (kind != "nothing") Suffer(holt, kind);
        }
        holt = Load(holt, reload);
        return End(holt, lines + ">" + Shout(holt, Scene()));
    }

    private static (string Lines, string Fight, string State) Meanwhile(string change, bool reload)
    {
        var holt = Load(Fight(fled: false), reload);
        var lines = Shout(holt, Scene(), () =>
        {
            foreach (var kind in change.Split('+'))
                if (kind != "nothing") Suffer(holt, kind);
        });
        return End(Load(holt, reload), lines);
    }

    public static void Verify()
    {
        foreach (var (name, run, change, expected) in new (string, Func<string, bool, (string Lines, string Fight, string State)>, string, string)[] {
            ("overheard", Overheard, "friends_only", "flank>bite"), ("overheard", Overheard, "enemy_listens", "dropped>flank"), ("overheard", Overheard, "reworded", "dropped>flank"),
            ("same_tick", BittenAgain, "nothing", "bite>gate"), ("same_tick", BittenAgain, "heal+bite", "bite>bite"),
            ("meanwhile", Meanwhile, "nothing", "bite"), ("meanwhile", Meanwhile, "heal+bite", "dropped") })
        {
            var live = run(change, false);
            if (live.Lines != expected || live.Fight != "hold-gate@9") throw new Exception($"RPG ears: {name} {change} was {live.Lines} {live.Fight}, expected {expected}");
            if (live != run(change, false)) throw new Exception($"RPG ears: {name} {change}: same inputs diverged");
            if (live != run(change, true)) throw new Exception($"RPG ears: {name} {change}: loading changed the result");
            Console.WriteLine($"PERMISSION_PASS Rpg {name} {change} lines={live.Lines} work={live.Fight} restored=continuous model=simulated");
        }
    }
}
#nullable restore

// One battle with needs, a plan, an unasked rescue, a comrade's promise and lessons together. Blows land only when their animation reports back.
// Every callback arrives twice, and interrupted animations report back too. The battle never checks for that itself; NpcDriver does.
public static class LastGate
{
    private sealed class Battle : INpcWorld
    {
        // The one thing that differs between two runs.
        public bool SeesBite = true, OutOfReach, PotionKept, Fireproof, Flees, Fizzles;
        public int Hammer = 1, FireBannedAt = -1, FireGoneAt = -1;

        public int Tick, VeraHp = 40, PlayerHp = 50, Stale, LastEvent;
        private int ogre = 40, armour = 1, potions = 1, salamander, gate, bite;
        private bool shielded;
        public readonly List<string> Ledger = new List<string>();
        private readonly List<(NpcDriver Actor, Guid Token, long Ends)> animations = new List<(NpcDriver, Guid, long)>();
        public WorkBoard Board = new WorkBoard();
        public NpcDriver Vera = null!, Holt = null!;

        public void Begin()
        {
            Vera = new NpcDriver(new NpcAgent("vera", new[] { new Need("safety", Triggers: new Dictionary<string, int> { ["hit"] = 60 }) }, board: Board), this, finishOnTime: false);
            Holt = new NpcDriver(new NpcAgent("holt", board: Board), this, finishOnTime: false);
        }

        public void Next(int tick)
        {
            Tick = tick;
            Vera.Agent.AdvanceTo(tick);
            Holt.Agent.AdvanceTo(tick);
            if (tick == 1)
            {
                PlayerHp -= 5;
                bite = ++LastEvent;
                if (SeesBite) Vera.Agent.Observe(new Npc.Memory.Experience(bite, tick, "wolf", "bite", 70, Perception: Npc.Memory.PerceptionType.Witness));
            }
            if (tick == 3)
            {
                if (!shielded) PlayerHp -= 15;
                VeraHp -= 15;
                Vera.Agent.Observe(new Npc.Memory.Experience(++LastEvent, tick, "ogre", "hit", 40));
            }
            if (tick == 8 || tick == 18) gate = tick;
            if (tick == 13 || tick == 16) salamander = 10;
            if (Flees && gate == 8 && Holt.Agent.Execution.Current is { Remaining: 0 }) Holt.TryFail(Holt.Agent.CurrentToken, "fled");
            if (Fizzles && Vera.Agent.Execution.Current is { ActionId: "fire", Remaining: 0 })
            {
                Fizzles = false;
                // If fire was forbidden or lost by now, the fizzled spell is no failure: no backlash, no lesson, and the salamander is free for frost at once.
                bool stands = tick != FireBannedAt && tick != FireGoneAt;
                bool failed = Vera.TryFail(Vera.Agent.CurrentToken, "fizzled");
                int level = 0;
                foreach (var lesson in Vera.Agent.Lessons) level += lesson.Level;
                if (failed != stands || level != (stands ? -20 : 0) || Vera.Agent.CurrentToken != Guid.Empty || Board.OwnerOf("salamander") != null)
                    throw new Exception("RPG gate: wrong end of the fizzled fire");
            }

            foreach (var ended in animations.FindAll(a => a.Ends <= tick))
            {
                animations.Remove(ended);
                bool live = ended.Token == ended.Actor.Agent.CurrentToken;
                bool landed = ended.Actor.TryFinish(ended.Token);
                if (!live) Stale++;
                if (landed && !live || ended.Actor.TryFinish(ended.Token)) throw new Exception("RPG gate: a blow landed twice or too late");
            }
            Vera.Step(tick);
            Holt.Step(tick);
        }

        // A game would start an animation here and hand it the token of this very job.
        public void Animate()
        {
            foreach (var actor in new[] { Vera, Holt })
                if (actor.Agent.Execution.Current is { } job && !animations.Exists(a => a.Token == actor.Agent.CurrentToken))
                    animations.Add((actor, actor.Agent.CurrentToken, Tick + job.Remaining));
        }

        public IReadOnlyList<Opportunity> Options(NpcAgent npc)
        {
            Opportunity Job(string id, string target, string goal, int ticks, Func<NpcInput, bool> open, int score, string? teaches = null) =>
                new Opportunity(id, target, new Goal(goal, 0), i => open(i) ? Evaluation.Allow(score, "open") : Evaluation.Block("closed"),
                    new ActionPolicy(ticks, Cooldown: 0) { Teaches = teaches });
            string post = "gate:" + gate;
            if (npc.Id == "holt") return new[] { Job("hold", post, "help", 2, i => gate > 0 && i.RequestedId == "hold", 20) };

            var win = new Goal("ogre", 0) { Aim = new Aim(new[] { new FactRange("ogre", 0, 0) }) };
            Opportunity Step(string id, int ticks, int cost, FactRange[] needs, params FactChange[] changes) =>
                Job(id, "ogre", "ogre", ticks, _ => ogre > 0, 50) with { Goal = win, Step = new PlanStep(needs, changes, cost) };
            var jobs = new List<Opportunity> {
                Job("watch", "wall", "guard", 1, _ => true, 15),
                Step("crack", 1, 1, new[] { new FactRange("armour"), new FactRange("hammer") }, new FactChange("armour", 0, Set: true)),
                Step("pry", 3, 3, new[] { new FactRange("armour") }, new FactChange("armour", 0, Set: true)),
                Step("thrust", 1, 1, new[] { new FactRange("armour", 0, 0) }, new FactChange("ogre", -20)),
                Job("drink", "potion", "guard", 1, _ => potions > 0, 10) with { Policy = new ActionPolicy(1, Cooldown: 0) { Serves = new Relief("safety", 100) } },
                Job("ask-holt", "holt", "gate", 1, _ => gate > 0 && Board.OwnerOf(post) == null, 45)
                    with { Partner = "holt", Asks = new Errand(Holt.Agent, "hold", post) },
                Job("hold", post, "gate", 2, _ => gate > 0, 30),
                Job("fire", "salamander", "guard", 1, _ => salamander > 0, 45, "fire:salamander"),
                Job("frost", "salamander", "guard", 1, _ => salamander > 0, 40, "frost:salamander")
            };
            if (bite > 0) jobs.Add(Job("shield", "player", "protect", 1, _ => !shielded, 0) with { Incident = new Incident(bite, Within: 6) });
            if (Tick == FireGoneAt) jobs.RemoveAll(j => j.Id == "fire");
            return jobs;
        }

        public IReadOnlyDictionary<string, int>? Facts(NpcAgent npc) => new Dictionary<string, int> { ["ogre"] = ogre, ["armour"] = armour, ["hammer"] = Hammer };

        public bool Allows(NpcAgent npc, Activity job) => job.ActionId switch
        {
            "crack" => Hammer > 0 && armour > 0, "pry" => armour > 0, "thrust" => ogre > 0 && armour == 0 && !(OutOfReach && Tick == 3),
            "shield" => !shielded, "drink" => potions > 0 && !PotionKept, "fire" => salamander > 0 && Tick != FireBannedAt, "frost" => salamander > 0, "hold" => gate > 0, _ => true
        };

        public int Apply(NpcAgent npc, Deed deed)
        {
            bool done = deed.Status == EndStatus.Completed;
            if (deed.ActionId != "watch") Ledger.Add(Tick + ":" + (npc.Id == "holt" ? "holt." : "") + (done ? deed.ActionId : deed.Reason));
            if (deed.RequesterId == "vera") Vera.Agent.ObserveDeed(++LastEvent, deed, 60);
            if (!done)
            {
                PlayerHp -= 10;
                return deed.ActionId == "fire" ? -80 : 0;
            }
            switch (deed.ActionId)
            {
                case "crack": case "pry": armour = 0; break;
                case "thrust": ogre -= 20; break;
                case "shield": shielded = true; break;
                case "drink": potions--; VeraHp = Math.Min(40, VeraHp + 20); break;
                case "hold": gate = 0; break;
                case "frost": salamander = 0; return 40;
                case "fire":
                    if (Fireproof) return -80;
                    salamander = 0;
                    return 40;
            }
            return 0;
        }

        public void Reload()
        {
            Board = new WorkBoard();
            foreach (var old in new[] { Vera, Holt })
            {
                var saved = PortSave.RoundTrip(old.Agent.Capture("rpg"));
                old.Agent.Dispose();
                var next = new NpcDriver(NpcAgent.Restore("rpg", old.Agent.Id, saved, Board), this, finishOnTime: false);
                if (old == Vera) Vera = next; else Holt = next;
            }
        }
    }

    private static (string Ledger, string State, int VeraHp, int PlayerHp) Run(Action<Battle> change, bool reload, out int stale)
    {
        var battle = new Battle();
        change(battle);
        battle.Begin();
        for (int tick = 0; tick <= 21; tick++)
        {
            battle.Next(tick);
            battle.Animate();
            if (!reload) continue;
            // The animations started before the load still report back, to nobody.
            battle.Reload();
            battle.Animate();
        }
        string Mind(NpcAgent n)
        {
            var text = n.Execution.Version + " " + n.Execution.Current + " " + n.Execution.Last + " " + string.Join(",", n.Lessons) + " " + n.Trust.Get("holt");
            foreach (var need in n.Needs) text += " " + need.Id + need.Level;
            foreach (var bond in n.Bonds) text += " " + bond.PartnerId + bond.LastDeed + "/" + bond.Open.Count;
            return text;
        }
        var state = Mind(battle.Vera.Agent) + " | " + Mind(battle.Holt.Agent) + " | events=" + battle.LastEvent;
        battle.Vera.Agent.Dispose();
        battle.Holt.Agent.Dispose();
        stale = battle.Stale;
        return (string.Join(" ", battle.Ledger), state, battle.VeraHp, battle.PlayerHp);
    }

    public static void Verify()
    {
        void Check(string what, Action<Battle> change, string ledger, int vera = 40, int player = 45, int stale = 0)
        {
            var run = Run(change, false, out int late);
            if (run.Ledger != ledger || run.VeraHp != vera || run.PlayerHp != player || late < stale)
                throw new Exception("RPG gate: " + what + ": " + run + " stale=" + late);
            if (Run(change, false, out _) != run || Run(change, true, out int lost) != run || lost <= late)
                throw new Exception("RPG gate: loading or repeating changed " + what + ": " + run);
            Console.WriteLine("DRIVER_PASS Rpg " + what + " [" + run.Ledger + "] vera=" + run.VeraHp + " player=" + run.PlayerHp + " stale_refused=" + late + " restored=continuous");
        }
        const string ogre = "1:crack 2:shield 3:thrust 4:drink 5:thrust", gate = " 9:ask-holt 11:holt.hold";
        const string fires = " 14:fire 17:fire", end = " 19:ask-holt 21:holt.hold";
        Check("fine", _ => { }, ogre + gate + fires + end);
        Check("bite_unseen", b => b.SeesBite = false, "1:crack 2:thrust 3:thrust 4:drink" + gate + fires + end, player: 30);
        Check("no_hammer", b => b.Hammer = 0, "2:shield 4:drink 5:pry 6:thrust 7:thrust" + gate + fires + end, stale: 2);
        Check("out_of_reach_at_impact", b => b.OutOfReach = true, "1:crack 2:shield 4:drink 5:thrust 6:thrust" + gate + fires + end);
        Check("potion_kept", b => b.PotionKept = true, "1:crack 2:shield 3:thrust 4:thrust" + gate + fires + end, vera: 25);
        Check("fireproof", b => b.Fireproof = true, ogre + gate + " 14:fire 15:frost 17:frost" + end);
        Check("holt_fled", b => b.Flees = true, ogre + " 9:ask-holt 11:holt.fled 13:hold" + fires + " 20:hold", player: 35);
        // The fire spell fizzles. Still allowed: the backlash hurts the player and fire is trusted less. Withdrawn: neither.
        Check("fire_fizzles", b => b.Fizzles = true, ogre + gate + " 14:fizzled 15:frost 17:frost" + end, player: 35);
        Check("fire_fizzles_when_banned", b => (b.Fizzles, b.FireBannedAt) = (true, 14), ogre + gate + " 15:frost 17:frost" + end);
        Check("fire_fizzles_when_gone", b => (b.Fizzles, b.FireGoneAt) = (true, 14), ogre + gate + " 15:frost 17:frost" + end);
    }
}

// The mage's first fire heals the drake. If she sees that before she turns to her ward, she switches to frost. If she raises the ward first, even for
// a moment, she cannot tell any more what healed it and burns it again. A ward broken off before the fight is no excuse.
public static class HealedDrake
{
    private static (string Log, int DownAt, int Hp, string Casts, int Wards) Fight(bool wardWaiting, bool looksLate, bool reload)
    {
        int drake = 40, hp = 40, fires = 0, frosts = 0, wards = 0, downAt = -1;
        var log = new List<string>();
        var npc = new NpcAgent("mage", board: new WorkBoard());
        Opportunity Cast(string id, int score, int ticks, string teaches) => new Opportunity(id, id, new Goal("win", 0), _ => Evaluation.Allow(score, "ready"),
            new ActionPolicy(Duration: ticks, Cooldown: 0) { Teaches = teaches });
        var spells = new[] { Cast("fire", 40, 1, "fire:drake"), Cast("frost", 30, 1, "frost:drake") };
        var ward = new[] { Cast("ward", 10, 2, null!) };
        void Check(bool ok, string what) { if (!ok) throw new Exception("RPG timing: " + what + ": " + string.Join(" ", log)); }
        void Step()
        {
            log.Add(npc.Tick + ":" + npc.Execution.Current + "/" + npc.Execution.Suspended + "/drake=" + drake + "/hp=" + hp + "/" + string.Join(",", npc.Lessons) + "/" + npc.Execution.Version);
            if (!reload) return;
            var (old, paused) = (npc.CurrentToken, npc.SuspendedToken);
            var saved = PortSave.RoundTrip(npc.Capture("rpg"));
            npc.Dispose();
            npc = NpcAgent.Restore("rpg", "mage", saved, new WorkBoard());
            Check(!npc.TryComplete(old, _ => true) && !npc.TryResume(paused, _ => true), "a token from before the load");
        }
        void BreakOff() { Check(npc.TryPause(npc.CurrentToken), "could not break off the ward"); Step(); }
        void RaiseWard()
        {
            Check(npc.Execution.Suspended != null ? npc.TryResume(npc.SuspendedToken, _ => true) : npc.TryStart(npc.Decide(ward), _ => true), "no ward");
            Step();
        }

        if (wardWaiting) { RaiseWard(); npc.AdvanceTo(1); BreakOff(); }
        for (int round = 1; drake > 0; round++)
        {
            Check(round < 9, "the fight never ends");
            Check(npc.TryStart(npc.Decide(spells), _ => drake > 0), "cast nothing");
            Step();
            npc.AdvanceTo(npc.Tick + 1);
            var token = npc.CurrentToken;
            Check(npc.TryComplete(token, _ => drake > 0) && !npc.TryComplete(token, _ => true), "a spell must land once");
            var cast = npc.LastDeed!;
            bool burned = cast.ActionId == "fire";
            if (burned) { fires++; drake += 5; } else { frosts++; drake -= 20; }
            if (drake > 0) hp -= 6; else downAt = round;
            bool late = looksLate && round == 1;
            if (late) { RaiseWard(); BreakOff(); }
            Check(npc.LearnFrom(cast, burned ? -60 : 60) != late, "learned from the wrong job, or not at all");
            Check(!npc.LearnFrom(cast, 60) && (!late || npc.Lessons.Count == 0), "a late or repeated look changed something");
            Step();
        }
        if (npc.Execution.Suspended != null)
        {
            RaiseWard();
            npc.AdvanceTo(npc.Tick + npc.Execution.Current!.Remaining);
            Check(npc.TryComplete(npc.CurrentToken, _ => true), "the ward was lost");
            wards++;
        }
        Step();
        npc.Dispose();
        return (string.Join(" ", log), downAt, hp, "fire" + fires + "+frost" + frosts, wards);
    }

    public static void Verify()
    {
        string Check(string what, bool wardWaiting, bool looksLate, int downAt, int hp, string casts, int wards)
        {
            var run = Fight(wardWaiting, looksLate, false);
            if (run.DownAt != downAt || run.Hp != hp || run.Casts != casts || run.Wards != wards) throw new Exception("RPG timing: " + what + ": " + run);
            if (Fight(wardWaiting, looksLate, false) != run || Fight(wardWaiting, looksLate, true) != run)
                throw new Exception("RPG timing: loading or repeating changed the fight: " + run);
            return downAt + "/" + hp + "/" + casts + "/" + wards;
        }
        var atOnce = Check("did not learn from the healed drake", false, false, 4, 22, "fire1+frost3", 0);
        var waiting = Check("an older ward spoiled the lesson", true, false, 4, 22, "fire1+frost3", 1);
        var began = Check("blamed the fire after raising a ward", false, true, 5, 16, "fire2+frost3", 1);
        var resumed = Check("blamed the fire after going back to the ward", true, true, 5, 16, "fire2+frost3", 1);
        Console.WriteLine($"TIMING_PASS Rpg down_at/hp/casts/wards at_once={atOnce} ward_waiting={waiting} ward_raised={began} ward_resumed={resumed} restored=continuous");
    }
}

// The squire who ran now shouts for a charge. The knight weighs the quarrel and how grave it is.
// How her last charge went is no reason to refuse, and none to obey. The game owns the ogre and every wound.
public static class SquiresCall
{
    private static (string Log, string Answer) Fight(int score, int past, string caller, bool lanceBroken, bool reload)
    {
        int ogre = 20, hp = 40;
        var log = new List<string>();
        var npc = new NpcAgent("knight", board: new WorkBoard());
        using var squire = new NpcAgent("squire");
        Opportunity Move(string id, int points, string teaches) => new Opportunity(id, id, new Goal("fight", 0), _ => Evaluation.Allow(points, "ready"),
            new ActionPolicy(Duration: 1, Cooldown: 0) { Teaches = teaches });
        void Step()
        {
            log.Add(npc.Tick + ":" + npc.Execution.Current + "/ogre=" + ogre + "/hp=" + hp + "/" + string.Join(",", npc.Lessons) + "/" + npc.Trust.Get("squire") + "/" + npc.Execution.Version);
            if (!reload) return;
            var saved = PortSave.RoundTrip(npc.Capture("rpg"));
            npc.Dispose();
            npc = NpcAgent.Restore("rpg", "knight", saved, new WorkBoard());
        }
        void Finish()
        {
            npc.AdvanceTo(npc.Tick + 1);
            if (!npc.TryComplete(npc.CurrentToken, _ => true)) throw new Exception("RPG order: a move was lost");
        }

        if (!squire.TryStart(squire.Decide(new[] { Move("cover", 30, null!) }, request: "cover", requester: "knight"), _ => true) ||
            !squire.TryFail(squire.CurrentToken, "ran") || npc.ObserveDeed(1, squire.LastDeed!, 45) != DeedEffect.Broken) throw new Exception("RPG order: no quarrel");
        Step();
        if (past != 0)
        {
            if (!npc.TryStart(npc.Decide(new[] { Move("charge", 50, "charge:ogre") }, request: "charge", requester: "captain"), _ => true)) throw new Exception("RPG order: no first charge");
            Finish();
            if (!npc.LearnFrom(npc.LastDeed!, past)) throw new Exception("RPG order: no lesson");
            Step();
        }
        var charge = Move("charge", score, "charge:ogre");
        if (lanceBroken) charge = charge with { Evaluate = _ => Evaluation.Block("no_lance") };
        var plan = npc.Decide(new[] { charge, Move("brace", 20, null!) }, request: "charge", requester: caller);
        if (!npc.TryStart(plan, _ => ogre > 0)) throw new Exception("RPG order: stood still");
        Step();
        Finish();
        var move = npc.LastDeed!.ActionId;
        if (move == "charge") ogre -= 20;
        if (ogre > 0) hp -= move == "brace" ? 2 : 8;
        Step();
        npc.Dispose();
        return (string.Join(" ", log), plan.Decision.Command + ":" + plan.Decision.Reason + ">ogre" + ogre + "/hp" + hp);
    }

    public static void Verify()
    {
        string Check(string answer, int score, int past, string caller = "squire", bool lanceBroken = false)
        {
            var run = Fight(score, past, caller, lanceBroken, false);
            if (run.Answer != answer) throw new Exception("RPG order: expected " + answer + " for " + score + "/" + past + "/" + caller + ": " + run);
            if (Fight(score, past, caller, lanceBroken, false) != run || Fight(score, past, caller, lanceBroken, true) != run)
                throw new Exception("RPG order: loading or repeating changed the fight: " + run);
            return answer;
        }
        const string yes = "Accepted:ready>ogre0/hp40", no = "Refused:conflict>ogre20/hp38";
        foreach (int past in new[] { 0, -60, 60 }) { Check(yes, 46, past); Check(no, 45, past); }
        var player = Check(yes, 10, -60, caller: "player");
        var broken = Check("Unavailable:no_lance>ogre20/hp38", 46, -60, lanceBroken: true);
        Console.WriteLine($"ORDER_PASS Rpg never_or_badly_or_well squire_46={yes} squire_45={no} player_10_badly={player} lance_broken={broken} restored=continuous");
    }
}

// Fire heals a drake. A mage who has burned one before opens the next fight with frost, long after the first fight has left her journal.
// The game knows every resistance and says nothing about them. She only learns whether a spell that landed hurt the enemy.
public static class DrakeAgain
{
    private const int Second = 2000;

    private static (string Log, int DownAt, int Hp, string Casts) Fights(int firstRounds = 99, bool interrupted = false, string enemy = "drake",
        bool changed = false, bool mayUseFrost = true, bool ordered = false, bool reload = false)
    {
        int lastId = 0, foe = 0, hp = 60, downAt = -1;
        var casts = new List<string>();
        var log = new List<string>();
        var npc = new NpcAgent("mage", board: new WorkBoard());
        bool Valid(Activity a) => foe > 0 && (a.ActionId != "frost" || mayUseFrost || npc.Tick < Second);
        void Fight(string kind, int foeHp, int rounds, bool stunned, bool order)
        {
            int start = (int)npc.Tick;
            (foe, hp, downAt) = (foeHp, 60, -1);
            casts.Clear();
            Opportunity Cast(string id, int score, string teaches) => new Opportunity(id, "foe", new Goal("win", 0), _ => Evaluation.Allow(score, "in range"),
                new ActionPolicy(Duration: 1, Cooldown: 0) { Teaches = teaches });
            var spells = new[] { Cast("fire", 55, "fire:" + kind), Cast("frost", 35, "frost:" + kind), Cast("staff", 25, null!) };
            bool immune = changed && start >= Second;
            for (int round = 0; ; round++)
            {
                npc.AdvanceTo(start + round);
                if (npc.Execution.Current is { Remaining: 0 } job)
                {
                    var token = npc.CurrentToken;
                    int damage = job.ActionId == "staff" ? 10 : kind != "drake" ? 20 : job.ActionId == "fire" ? immune ? 20 : -5 : immune ? 0 : 20;
                    if (stunned) npc.TryCancel(token, "stunned");
                    else if (npc.TryComplete(token, Valid)) { foe -= damage; casts.Add(job.ActionId); }
                    // An interrupted spell shows nothing, and one hit is one experience.
                    int result = damage > 0 ? 60 : -60;
                    if (npc.LearnFrom(npc.LastDeed!, result) != (!stunned && job.ActionId != "staff") || npc.LearnFrom(npc.LastDeed!, result) || npc.TryComplete(token, _ => true))
                        throw new Exception("RPG lessons: wrong lesson");
                }
                if (foe <= 0) { downAt = round; return; }
                if (round > 0) hp -= 6;
                if (round == rounds) return;
                if (round > 12) throw new Exception("RPG lessons: the fight never ends");
                if (order && round == 0)
                {
                    if (!npc.TryStart(npc.Decide(spells, request: "fire", requester: "captain"), Valid)) throw new Exception("RPG lessons: ignored an order");
                }
                else npc.Pursue(spells, Valid);
                log.Add(npc.Tick + ":" + npc.Execution.Current?.ActionId + "/foe=" + foe + "/hp=" + hp + "/" + string.Join(",", npc.Lessons) + "/" + npc.Execution.Version);
                if (!reload) continue;
                var (old, deed) = (npc.CurrentToken, npc.LastDeed);
                var saved = PortSave.RoundTrip(npc.Capture("rpg"));
                npc.Dispose();
                npc = NpcAgent.Restore("rpg", "mage", saved, new WorkBoard());
                if (npc.TryComplete(old, _ => true) || deed != null && npc.LearnFrom(deed, 60)) throw new Exception("RPG lessons: evidence from before the load");
            }
        }

        if (firstRounds > 0)
        {
            Fight("drake", 60, firstRounds, interrupted, false);
            npc.Observe(new Npc.Memory.Experience(++lastId, npc.Tick, "drake", "fought", 40, TargetId: "mage"));
        }
        for (int i = 0; i < 80; i++) npc.Observe(new Npc.Memory.Experience(++lastId, 20 + i * 20, "road", "travelled", 80, TargetId: "mage"));
        npc.AdvanceTo(Second);
        if (npc.Journal.Recall(kind: "fought", limit: 64).Count != 0) throw new Exception("RPG lessons: the first fight is still in the journal");
        Fight(enemy, enemy == "wolf" ? 40 : 60, 99, false, ordered);
        log.Add(npc.Execution.Last + " " + string.Join(",", npc.Lessons));
        npc.Dispose();
        string summary = "";
        foreach (var spell in new[] { "fire", "frost", "staff" })
        {
            int count = casts.FindAll(c => c == spell).Count;
            if (count > 0) summary += (summary == "" ? "" : "+") + spell + count;
        }
        return (string.Join(" ", log) + " " + string.Join(",", casts), downAt, hp, summary);
    }

    public static void Verify()
    {
        string Check(string what, Func<bool, (string Log, int DownAt, int Hp, string Casts)> fight, int downAt, int hp, string casts)
        {
            var run = fight(false);
            if (run.DownAt != downAt || run.Hp != hp || run.Casts != casts) throw new Exception("RPG lessons: " + what + ": " + run);
            if (fight(false) != run || fight(true) != run) throw new Exception("RPG lessons: loading or repeating changed the fight: " + run);
            return downAt + "/" + hp + "/" + casts;
        }
        var novice = Check("knew a drake she never met", r => Fights(firstRounds: 0, reload: r), 6, 30, "fire2+frost4");
        var veteran = Check("burned the second drake as well", r => Fights(reload: r), 3, 48, "frost3");
        var brief = Check("did not learn from a drake that flew away", r => Fights(firstRounds: 2, reload: r), 3, 48, "frost3");
        var stunned = Check("learned from spells that never landed", r => Fights(firstRounds: 2, interrupted: true, reload: r), 6, 30, "fire2+frost4");
        var wolf = Check("blamed fire for a wolf", r => Fights(enemy: "wolf", reload: r), 2, 54, "fire2");
        var changed = Check("clung to frost that stopped working", r => Fights(changed: true, reload: r), 6, 30, "fire3+frost3");
        var forbidden = Check("cast a forbidden spell", r => Fights(mayUseFrost: false, reload: r), 8, 18, "fire1+staff7");
        var ordered = Check("did not follow the captain once and then her own judgement", r => Fights(ordered: true, reload: r), 5, 36, "fire1+frost4");
        Console.WriteLine($"LESSONS_PASS Rpg down_at/hp/casts novice={novice} veteran={veteran} flew_off={brief} interrupted={stunned} wolf={wolf} " +
            $"drakes_changed={changed} frost_forbidden={forbidden} captain_orders_fire={ordered} restored=continuous");
    }
}

// An ogre hits whoever has an open flank. The squire and the archer can cover the knight, but the squire may run.
// Whom she calls next follows from who actually held. The game owns every hit point and every blow.
public static class OpenFlank
{
    private static (string Log, int DownAt, int Hp, string Covers, string FirstCall) Fight(int fleesAt = -1, bool returns = false, bool sorry = false,
        bool archerHere = true, bool mayCallArcher = true, bool reload = false)
    {
        int ogre = 60, hp = 40, lastId = 0, fled = 0, downAt = -1;
        var covers = new Dictionary<string, int> { ["squire"] = 0, ["archer"] = 0 };
        string calledAfterFlight = "never";
        var log = new List<string>();
        var party = new WorkBoard();
        var knight = new NpcAgent("knight", board: party);
        var squire = new NpcAgent("squire", board: party, preferences: new Dictionary<string, int> { ["amends"] = returns ? 0 : -80 });
        var archer = new NpcAgent("archer", board: party);
        Opportunity Cover(string goal, int score) => new Opportunity("cover", "flank", new Goal(goal, 0), _ => Evaluation.Allow(score, "in reach"),
            new ActionPolicy(Duration: 1, Cooldown: 0));
        Opportunity Call(string ally, int score) => new Opportunity("call-" + ally, ally, new Goal("survive", hp <= 16 ? 50 : 0),
            _ => party.OwnerOf("flank") == null ? Evaluation.Allow(score, "open flank") : Evaluation.Block("covered"), new ActionPolicy()) { Partner = ally };
        var strike = new Opportunity("strike", "ogre-front", new Goal("fight", 0), _ => Evaluation.Allow(30, "in reach"), new ActionPolicy(Duration: 1, Cooldown: 0));
        var shoot = new Opportunity("shoot", "ogre-back", new Goal("fight", 0), _ => Evaluation.Allow(10, "clear line"), new ActionPolicy(Duration: 1, Cooldown: 0));
        bool Valid(Activity a) => ogre > 0 && (a.ActionId != "call-archer" || mayCallArcher);
        for (int round = 0; round <= 12; round++)
        {
            foreach (var npc in new[] { knight, squire, archer }) npc.AdvanceTo(round);
            int covered = 0;
            foreach (var ally in new[] { squire, archer })
            {
                if (!(ally.Execution.Current is { ActionId: "cover", Remaining: 0 })) continue;
                var token = ally.CurrentToken;
                if (ally == squire && round == fleesAt)
                {
                    ally.TryFail(token, "ran");
                    squire.Observe(new Npc.Memory.Experience(fled = ++lastId, round, "squire", "ran", 60, TargetId: "knight", Perception: Npc.Memory.PerceptionType.Witness));
                    if (sorry) knight.Observe(new Npc.Memory.Experience(++lastId, round, "squire", "said-sorry", 90, TargetId: "knight"));
                }
                else if (ally.TryComplete(token, Valid)) { covered++; covers[ally.Id]++; }
                if (ally.TryComplete(token, _ => true)) throw new Exception("RPG bonds: covered twice");
                knight.ObserveDeed(++lastId, ally.LastDeed!, 45);
            }
            if (covered > 1) throw new Exception("RPG bonds: two stood on one flank");
            if (knight.Execution.Current != null && knight.TryComplete(knight.CurrentToken, Valid)) ogre -= 10;
            if (archer.Execution.Current?.ActionId == "shoot" && archer.TryComplete(archer.CurrentToken, Valid)) ogre -= 5;
            if (ogre > 0 && round > 0 && covered == 0) hp -= 8;
            if (ogre <= 0) { downAt = round; break; }
            if (fled > 0) squire.Pursue(new[] { Cover("amends", -20) with { Incident = new Incident(fled, Within: 3) } }, Valid);
            // Calling takes no time, so she can call and strike in the same round.
            for (int i = 0; i < 2; i++)
            {
                var moves = new List<Opportunity> { strike, Call("squire", 40) };
                if (archerHere) moves.Add(Call("archer", 35));
                knight.Pursue(moves, Valid);
                if (!(knight.Execution.Current is { Remaining: 0 } call)) break;
                if (fled > 0 && calledAfterFlight == "never") calledAfterFlight = call.TargetId + "@" + round;
                if (knight.Ask(knight.CurrentToken, call.ActionId, call.TargetId == "squire" ? squire : archer, new[] { Cover("duty", 30) }, "cover", "flank", Valid)
                    .Status != HandoffStatus.Accepted) throw new Exception("RPG bonds: the call was lost");
            }
            if (archerHere && archer.Execution.Current == null) archer.Pursue(new[] { shoot }, Valid);
            log.Add(round + ":" + knight.Execution.Current?.ActionId + "/" + squire.Execution.Current?.ActionId + "/" + archer.Execution.Current?.ActionId + "/" +
                party.OwnerOf("flank") + "/ogre=" + ogre + "/hp=" + hp + "/" + knight.Trust.Get("squire") + "/" + knight.Trust.Get("archer"));
            if (!reload) continue;
            var old = knight.CurrentToken;
            var saved = new[] { knight, squire, archer };
            party = new WorkBoard();
            for (int i = 0; i < saved.Length; i++)
            {
                var state = PortSave.RoundTrip(saved[i].Capture("rpg"));
                saved[i].Dispose();
                saved[i] = NpcAgent.Restore("rpg", state.Execution.NpcId, state, party);
            }
            (knight, squire, archer) = (saved[0], saved[1], saved[2]);
            if (knight.TryComplete(old, _ => true)) throw new Exception("RPG bonds: callback from before the load");
        }
        foreach (var npc in new[] { knight, squire, archer })
        {
            log.Add(npc.Execution.Version + " " + npc.Execution.Last);
            npc.Dispose();
        }
        return (string.Join(" ", log), downAt, hp, "squire" + covers["squire"] + "+archer" + covers["archer"], calledAfterFlight);
    }

    public static void Verify()
    {
        string Check(string what, Func<bool, (string Log, int DownAt, int Hp, string Covers, string FirstCall)> fight,
            int downAt, int hp, string covers, string firstCall)
        {
            var run = fight(false);
            if (run.DownAt != downAt || run.Hp != hp || run.Covers != covers || run.FirstCall != firstCall) throw new Exception("RPG bonds: " + what + ": " + run);
            if (fight(false) != run || fight(true) != run) throw new Exception("RPG bonds: loading or repeating changed the fight: " + run);
            return downAt + "/" + hp + "/" + covers + "/" + firstCall;
        }
        var holds = Check("replaced a squire who held", r => Fight(reload: r), 4, 40, "squire4+archer0", "never");
        var back = Check("did not call him again after he came back", r => Fight(fleesAt: 1, returns: true, reload: r), 4, 32, "squire3+archer0", "squire@2");
        var gone = Check("kept calling a squire who ran", r => Fight(fleesAt: 1, reload: r), 6, 32, "squire0+archer5", "archer@1");
        var words = Check("took an apology for a shield", r => Fight(fleesAt: 1, sorry: true, reload: r), 6, 32, "squire0+archer5", "archer@1");
        var proven = Check("forgot that he had held before", r => Fight(fleesAt: 2, reload: r), 4, 32, "squire3+archer0", "squire@2");
        var alone = Check("did not fight alone until it was desperate", r => Fight(fleesAt: 1, archerHere: false, reload: r), 6, 16, "squire3+archer0", "squire@3");
        var forbidden = Check("called the archer against orders", r => Fight(fleesAt: 1, mayCallArcher: false, reload: r), 4, 16, "squire1+archer0", "squire@3");
        Console.WriteLine($"BONDS_PASS Rpg down_at/hp/covers/first_call_after_flight holds={holds} comes_back={back} stays_away={gone} only_sorry={words} held_once_before={proven} " +
            $"no_archer={alone} archer_forbidden={forbidden} restored=continuous");
    }
}

// A troll beats the player. The quick way to stop it is a reckless leap from a ledge, and only a grave wound is reason enough for that.
// Climbing is harmless and starts the quick way, so a companion who will not leap must not climb and then stand there.
public static class TrollLedge
{
    private static (string Log, int DownAt, int Player, int Hp, int Arrows) Fight(int wound, int healedAt = -1, bool reload = false)
    {
        int troll = 20, player = 30, hp = 20, arrows = 1, ledge = 0, drawn = 0, downAt = -1;
        var log = new List<string>();
        var defeat = new Goal("defeat", 30) { Aim = new Aim(new[] { new FactRange("troll", int.MinValue, 0) }) };
        Opportunity Move(string id, int rounds, int cost, int score, FactRange[] needs, params FactChange[] changes) =>
            new Opportunity(id, id, defeat, _ => Evaluation.Allow(score, "ready"), new ActionPolicy(Duration: rounds, Cooldown: 0))
                { Step = new PlanStep(needs, changes, cost) };
        var moves = new[] {
            Move("climb", 1, 1, 10, new[] { new FactRange("ledge", 0, 0) }, new FactChange("ledge", 1, Set: true)),
            Move("leap", 1, 1, -60, new[] { new FactRange("ledge"), new FactRange("hp", 9) }, new FactChange("troll", -20), new FactChange("hp", -8),
                new FactChange("ledge", 0, Set: true)) with { Incident = new Incident(1, Within: 6) },
            Move("draw-bow", 2, 2, 10, new[] { new FactRange("arrows"), new FactRange("drawn", 0, 0) }, new FactChange("drawn", 1, Set: true)),
            Move("loose", 1, 1, 10, new[] { new FactRange("drawn") }, new FactChange("troll", -20), new FactChange("arrows", -1), new FactChange("drawn", 0, Set: true))
        };
        bool Valid(Activity a) => troll > 0;
        var npc = new NpcAgent("companion", board: new WorkBoard());
        npc.Observe(new Npc.Memory.Experience(1, 0, "troll", "player-hit", wound, TargetId: "player", Perception: Npc.Memory.PerceptionType.Witness));
        for (int round = 0; round <= 6; round++)
        {
            npc.AdvanceTo(round);
            if (round == healedAt) npc.Observe(new Npc.Memory.Experience(2, round, "troll", "player-healed", 10, TargetId: "player",
                Perception: Npc.Memory.PerceptionType.Witness), resolves: 1);
            if (npc.Execution.Current is { Remaining: 0 } job)
            {
                var token = npc.CurrentToken;
                if (!npc.TryComplete(token, Valid) || npc.TryComplete(token, _ => true)) throw new Exception("RPG motive: a move must land once");
                switch (job.ActionId)
                {
                    case "climb": ledge = 1; break;
                    case "leap": troll -= 20; hp -= 8; ledge = 0; break;
                    case "draw-bow": drawn = 1; break;
                    case "loose": troll -= 20; arrows--; drawn = 0; break;
                }
                if (troll <= 0) downAt = round;
            }
            if (round > 0 && troll > 0) player -= 5;
            var step = npc.Pursue(moves, Valid, new Dictionary<string, int> { ["troll"] = troll, ["hp"] = hp, ["ledge"] = ledge, ["drawn"] = drawn, ["arrows"] = arrows });
            string why = "";
            if (step.Plan != null)
                foreach (var row in step.Plan.Decision.Trace) if (row.Id == "leap") why = row.Evaluation.Reason;
            log.Add(round + ":" + npc.Execution.Current?.ActionId + "/" + npc.Execution.Current?.Remaining + "/" + why + "/" + troll + "/" + player);
            if (!reload) continue;
            var old = npc.CurrentToken;
            var saved = PortSave.RoundTrip(npc.Capture("rpg"));
            npc.Dispose();
            npc = NpcAgent.Restore("rpg", "companion", saved, new WorkBoard());
            if (npc.TryComplete(old, _ => true)) throw new Exception("RPG motive: callback from before the load");
        }
        log.Add(npc.Execution.Version + " " + npc.Execution.Last);
        npc.Dispose();
        return (string.Join(" ", log), downAt, player, hp, arrows);
    }

    public static void Verify()
    {
        string Check(string what, Func<bool, (string Log, int DownAt, int Player, int Hp, int Arrows)> fight, int downAt, int player, int hp, int arrows, string start)
        {
            var run = fight(false);
            if (run.DownAt != downAt || run.Player != player || run.Hp != hp || run.Arrows != arrows || !run.Log.StartsWith(start))
                throw new Exception("RPG motive: " + what + ": " + run);
            if (fight(false) != run || fight(true) != run) throw new Exception("RPG motive: loading or repeating changed the fight: " + run);
            return downAt + "/" + player + "/" + hp + "/" + arrows;
        }
        var scratch = Check("did not use the bow for a scratch", r => Fight(20, reload: r), 3, 20, 20, 0, "0:draw-bow/2/no_motive/20/30 ");
        var grave = Check("did not leap for a grave wound", r => Fight(80, reload: r), 2, 25, 12, 1, "0:climb/1/not_next/20/30 1:leap/1/ready/20/25 ");
        var healed = Check("stood on the ledge without a reason to leap", r => Fight(80, healedAt: 1, reload: r), 4, 15, 20, 0,
            "0:climb/1/not_next/20/30 1:draw-bow/2/event_unnoticed/20/25 ");
        Console.WriteLine($"MOTIVE_PASS Rpg down_at/player/hp/arrows scratch={scratch} grave={grave} healed_on_ledge={healed} restored=continuous");
    }
}

// An armoured ogre holds a bridge and bites whoever stands next to it. The companion gets its moves with their risks, not a tactic.
// Hit points, armour, potions and arrows belong to the game. The kit only ever sees what is left after each round.
public static class BridgeOgre
{
    private static (string Log, int DownAt, int Hp, int Potions, int Arrows) Fight(int potions = 0, int arrows = 0, bool hammerBreaks = false,
        int rageAt = -1, int volleyAt = -1, bool mayShoot = true, bool reload = false)
    {
        int ogre = 30, armour = 1, distance = 1, hp = 20, hammer = 1, downAt = -1;
        var log = new List<string>();
        var moves = new List<string>();
        var defeat = new Goal("defeat", 30) { Aim = new Aim(new[] { new FactRange("ogre", int.MinValue, 0) }, MaxSteps: 10) };
        Opportunity Move(string id, int cost, FactRange[] needs, params FactChange[] changes) =>
            new Opportunity(id, id == "drink" ? "potion" : "ogre", defeat, _ => Evaluation.Allow(10, "ready"), new ActionPolicy(Duration: 1, Cooldown: 0))
                { Step = new PlanStep(needs, changes, cost) };
        FactRange near = new FactRange("distance", 0, 0), far = new FactRange("distance"), safe = new FactRange("hp", 7);
        FactChange bite = new FactChange("hp", -6);
        var options = new[] {
            new Opportunity("guard", "camp", new Goal("duty", 0), _ => Evaluation.Allow(10, "on watch"), new ActionPolicy(Duration: 99)),
            Move("strike", 1, new[] { near, safe, new FactRange("armour", 0, 0) }, new FactChange("ogre", -10), bite),
            Move("shoot", 3, new[] { far, new FactRange("arrows") }, new FactChange("ogre", -10), new FactChange("arrows", -1)),
            Move("sunder", 1, new[] { near, safe, new FactRange("hammer"), new FactRange("armour") }, new FactChange("armour", 0, Set: true), bite),
            Move("fall-back", 1, new[] { near }, new FactChange("distance", 1, Set: true)),
            Move("drink", 1, new[] { new FactRange("potions"), new FactRange("hp", 0, 8) }, new FactChange("hp", 14, Set: true), new FactChange("potions", -1)),
            Move("advance", 1, new[] { far, safe }, new FactChange("distance", 0, Set: true), bite)
        };
        bool Valid(Activity a) => a.ActionId switch
        {
            "guard" => true, "drink" => potions > 0, "shoot" => mayShoot && ogre > 0 && arrows > 0 && distance > 0,
            "strike" => ogre > 0 && distance == 0 && armour == 0, "sunder" => ogre > 0 && distance == 0 && hammer > 0, _ => ogre > 0
        };
        var npc = new NpcAgent("companion", board: new WorkBoard());
        for (int round = 0; round <= 12; round++)
        {
            npc.AdvanceTo(round);
            if (npc.Execution.Current is { Remaining: 0 } job)
            {
                var token = npc.CurrentToken;
                if (job.ActionId == "sunder" && hammerBreaks)
                {
                    hammer = 0;
                    npc.TryFail(token, "the hammer broke");
                }
                else if (npc.TryComplete(token, Valid))
                {
                    moves.Add(job.ActionId);
                    switch (job.ActionId)
                    {
                        case "advance": distance = 0; break;
                        case "fall-back": distance = 1; break;
                        case "sunder": armour = 0; break;
                        case "strike": ogre -= 10; break;
                        case "shoot": ogre -= 10; arrows--; break;
                        case "drink": hp = 20; potions--; break;
                    }
                }
                if (npc.TryComplete(token, _ => true)) throw new Exception("RPG plan: a move must land once");
            }
            if (round == volleyAt) ogre -= 20;
            if (ogre <= 0 && downAt < 0) downAt = round;
            if (ogre > 0 && distance == 0) hp -= round == rageAt ? 12 : 6;
            if (hp <= 0) throw new Exception("RPG plan: the companion fell: " + string.Join(" ", log));
            var facts = new Dictionary<string, int> { ["ogre"] = ogre, ["armour"] = armour, ["distance"] = distance, ["hp"] = hp,
                ["hammer"] = hammer, ["potions"] = potions, ["arrows"] = arrows };
            var step = npc.Pursue(options, Valid, facts);
            log.Add(round + ":" + npc.Execution.Current?.ActionId + "/ogre=" + ogre + "/hp=" + hp + "/" +
                (step.Plan != null && step.Plan.Routes.TryGetValue("defeat", out var route) ? string.Join(">", route) : "-"));
            if (!reload) continue;
            var old = npc.CurrentToken;
            var saved = PortSave.RoundTrip(npc.Capture("rpg"));
            npc.Dispose();
            npc = NpcAgent.Restore("rpg", "companion", saved, new WorkBoard());
            if (npc.TryComplete(old, _ => true)) throw new Exception("RPG plan: callback from before the load");
        }
        log.Add("moves=" + string.Join(",", moves) + " " + npc.Execution.Version + " " + npc.Execution.Last);
        npc.Dispose();
        return (string.Join(" ", log), downAt, hp, potions, arrows);
    }

    public static void Verify()
    {
        string Check(string what, Func<bool, (string Log, int DownAt, int Hp, int Potions, int Arrows)> fight,
            int downAt, int hp, int potions, int arrows, string moves)
        {
            var run = fight(false);
            if (run.DownAt != downAt || run.Hp != hp || run.Potions != potions || run.Arrows != arrows || !run.Log.Contains("moves=" + moves + " "))
                throw new Exception("RPG plan: " + what + ": " + run);
            if (fight(false) != run || fight(true) != run) throw new Exception("RPG plan: loading or repeating changed the fight: " + run);
            return (downAt < 0 ? "never" : downAt.ToString()) + "/" + hp + "/" + potions + "/" + arrows;
        }
        var melee = Check("did not break the armour and drink in time", r => Fight(potions: 1, reload: r), 6, 8, 0, 0, "advance,sunder,strike,drink,strike,strike");
        var archer = Check("did not keep away", r => Fight(arrows: 3, reload: r), 3, 20, 0, 0, "shoot,shoot,shoot");
        var hopeless = Check("walked into a fight it could not win", r => Fight(reload: r), -1, 20, 0, 0, "");
        var forbidden = Check("shot although it was forbidden", r => Fight(arrows: 3, mayShoot: false, reload: r), -1, 20, 0, 3, "");
        var broken = Check("did not change tactics with a broken hammer", r => Fight(potions: 1, arrows: 3, hammerBreaks: true, reload: r), 6, 8, 1, 0,
            "advance,fall-back,shoot,shoot,shoot");
        var raging = Check("ignored a harder bite", r => Fight(potions: 1, arrows: 3, rageAt: 2, reload: r), 7, 2, 0, 2,
            "advance,sunder,drink,strike,strike,fall-back,shoot");
        var volley = Check("kept fighting a fallen ogre", r => Fight(potions: 1, volleyAt: 3, reload: r), 3, 8, 1, 0, "advance,sunder,strike");
        Console.WriteLine($"PLAN_PASS Rpg down_at/hp/potions/arrows melee={melee} archer={archer} hopeless={hopeless} shooting_forbidden={forbidden} hammer_broke={broken} " +
            $"raging={raging} player_volley={volley} restored=continuous");
    }
}

// A wolf pins the player and the companion takes aim. The player may break free first, and a second wolf may take its place.
// The game spends a bolt only when the kit confirms the shot, and never checks by itself which wolf the shot was for.
public static class PinnedPlayer
{
    private static (string Log, string ShotAt, int Bolts, int Player, long Gate) Fight(int freeAt = -1, int secondAt = -1, int grabbedAt = -1,
        bool gate = true, bool reload = false)
    {
        int player = 30, bolts = 3, pin = 0, lastId = 0;
        bool pinned = false, grabbed = false;
        var shots = new List<int>();
        var log = new List<string>();
        var board = new WorkBoard();
        var npc = new NpcAgent("companion", board: board, preferences: new Dictionary<string, int> { ["protect"] = 20 });
        Npc.Memory.Experience Seen(int round, string kind) =>
            new Npc.Memory.Experience(++lastId, round, "wolf", kind, 70, TargetId: "player", Perception: Npc.Memory.PerceptionType.Witness);
        for (int round = 0; round <= 10; round++)
        {
            npc.AdvanceTo(round);
            if (round == 1) { npc.Observe(Seen(round, "pinned")); pin = lastId; pinned = true; }
            if (round == freeAt)
            {
                npc.Observe(Seen(round, "broke-free"), resolves: pin);
                pinned = false;
                if (board.OwnerOf("pinning-wolf") != null) throw new Exception("RPG cause: still aiming at a wolf that let go");
            }
            if (round == secondAt) { npc.Observe(Seen(round, "pinned")); pin = lastId; pinned = true; }
            if (round == grabbedAt) grabbed = true;
            if (npc.Execution.Current is { Remaining: 0 } job)
            {
                var token = npc.CurrentToken;
                if (!npc.TryComplete(token, _ => true) || npc.TryComplete(token, _ => true)) throw new Exception("RPG cause: a move must land once");
                if (job.ActionId == "shoot") { bolts--; shots.Add(round); pinned = false; }
                if (job.ActionId == "break-grip")
                {
                    grabbed = false;
                    // The game picks the interrupted shot up again without asking for a new decision.
                    npc.TryResume(npc.SuspendedToken, _ => true);
                }
            }
            if (round <= 1 || round == grabbedAt || npc.Execution.Current == null)
            {
                var moves = new List<Opportunity>();
                if (gate) moves.Add(new Opportunity("hold-gate", "gate", new Goal("duty", 0), _ => Evaluation.Allow(50, "on watch"), new ActionPolicy(Duration: 20)));
                if (pin > 0) moves.Add(new Opportunity("shoot", "pinning-wolf", new Goal("protect", 0), _ => Evaluation.Allow(0, "clear line"),
                    new ActionPolicy(Duration: 2, Cooldown: 0)) { Incident = new Incident(pin, Within: 6) });
                moves.Add(new Opportunity("break-grip", "ghoul", new Goal("survive", 0),
                    _ => grabbed ? Evaluation.Allow(200, "grabbed") : Evaluation.Block("free"), new ActionPolicy(Duration: 2)));
                npc.Pursue(moves, _ => true);
            }
            if (pinned) player -= 6;
            log.Add(round + ":" + npc.Execution.Current?.ActionId + "/" + npc.Execution.Current?.Remaining + "/" + npc.Execution.Suspended?.ActionId +
                "/" + board.OwnerOf("pinning-wolf") + "/" + player);
            if (!reload) continue;
            var old = npc.CurrentToken;
            var saved = PortSave.RoundTrip(npc.Capture("rpg"));
            npc.Dispose();
            npc = NpcAgent.Restore("rpg", "companion", saved, board = new WorkBoard());
            if (npc.TryComplete(old, _ => true)) throw new Exception("RPG cause: callback from before the load");
        }
        var left = npc.Execution.Current is { ActionId: "hold-gate" } watch ? watch.Remaining : -1;
        log.Add(npc.Execution.Version + " " + npc.Execution.Last);
        npc.Dispose();
        return (string.Join(" ", log), string.Join(",", shots), bolts, player, left);
    }

    public static void Verify()
    {
        string Check(string what, string shotAt, int bolts, int player, long left, int freeAt = -1, int secondAt = -1, int grabbedAt = -1, bool gate = true)
        {
            var run = Fight(freeAt, secondAt, grabbedAt, gate);
            if (run.ShotAt != shotAt || run.Bolts != bolts || run.Player != player || run.Gate != left) throw new Exception("RPG cause: " + what + ": " + run);
            if (Fight(freeAt, secondAt, grabbedAt, gate, reload: true) != run) throw new Exception("RPG cause: loading changed the fight: " + run);
            return (shotAt == "" ? "never" : shotAt) + "/" + run.Bolts + "/" + run.Player;
        }
        var held = Check("did not free the player once", "3", 2, 18, 12);
        var escaped = Check("wasted a bolt after the player broke free", "", 3, 24, 11, freeAt: 2);
        var second = Check("used the aim at the first wolf for the second", "4", 2, 12, 13, freeAt: 2, secondAt: 2);
        var resumed = Check("did not pick the shot up again", "5", 2, 6, -1, grabbedAt: 2, gate: false);
        var tooLate = Check("picked up a shot nobody needed", "", 3, 18, -1, freeAt: 3, grabbedAt: 2, gate: false);
        Console.WriteLine($"CAUSE_PASS Rpg shot_at/bolts/hp held={held} escaped={escaped} second_wolf={second} grabbed={resumed} grabbed_and_free={tooLate} restored=continuous");
    }
}

// A wolf bites the player while a companion holds the gate. Nobody calls for help.
// The game owns every hit point, and a duel is a rule the companion may not break.
public static class WolfAmbush
{
    private static (string Log, int Wolf, int Player, int Round, int Starts, int Blows, long Gate) Fight(int protect = 20, bool sees = true,
        bool armed = true, int bite = 6, int duelFrom = 99, bool reload = false)
    {
        int wolf = 36, player = 30, bites = 0, round = 0, starts = 0, blows = 0;
        bool Valid(Activity a) => a.ActionId != "intercept" || wolf > 0 && round < duelFrom;
        var npc = new NpcAgent("companion", board: new WorkBoard(), preferences: new Dictionary<string, int> { ["protect"] = protect });
        var log = new List<string>();
        void Choose()
        {
            var moves = new List<Opportunity> {
                new Opportunity("hold-gate", "gate", new Goal("duty", 0), _ => Evaluation.Allow(50, "on watch"), new ActionPolicy(Duration: 20))
            };
            // The latest bite is offered to everyone, also to a companion who saw nothing.
            if (bites > 0) moves.Add(new Opportunity("intercept", "wolf", new Goal("protect", 0),
                _ => !armed ? Evaluation.Block("unarmed") : wolf > 0 ? Evaluation.Allow(0, "in reach") : Evaluation.Block("down"),
                new ActionPolicy(Duration: 1, Cooldown: 1)) { Incident = new Incident(bites, Within: 2) });
            var step = npc.Pursue(moves, Valid);
            if (npc.Execution.Current?.ActionId == "intercept" && step.Step == PursuitStep.Interrupted) { starts++; log.Add("answers=" + bites); }
            string why = "";
            if (step.Plan != null)
                foreach (var row in step.Plan.Decision.Trace) if (row.Id == "intercept") why = row.Evaluation.Reason;
            log.Add(round + ":" + npc.Execution.Current?.ActionId + "/" + why);
        }
        Choose();
        while (round < 12 && wolf > 0 && player > 0)
        {
            npc.AdvanceTo(++round);
            if (npc.Execution.Current is { ActionId: "intercept", Remaining: 0 })
            {
                var token = npc.CurrentToken;
                if (npc.TryComplete(token, Valid)) { blows++; wolf -= 12; }
                if (npc.TryComplete(token, _ => true)) throw new Exception("RPG: a blow must land once");
            }
            if (wolf > 0) wolf -= 4;
            if (wolf > 0)
            {
                player -= bite;
                var hit = new Npc.Memory.Experience(++bites, round, "wolf", "player-hit", player <= 18 ? 70 : 20, TargetId: "player",
                    Perception: Npc.Memory.PerceptionType.Witness);
                if (sees && (!npc.Observe(hit) || npc.Observe(hit))) throw new Exception("RPG: the same bite counted twice");
            }
            Choose();
            if (!reload) continue;
            var saved = PortSave.RoundTrip(npc.Capture("rpg"));
            npc.Dispose();
            npc = NpcAgent.Restore("rpg", "companion", saved, new WorkBoard());
        }
        var gate = npc.Execution.Current is { ActionId: "hold-gate" } watch ? watch.Remaining : npc.Execution.Suspended?.Remaining ?? -1;
        log.Add(npc.Execution.Version + " " + npc.Execution.Last);
        npc.Dispose();
        return (string.Join(" ", log), wolf, player, round, starts, blows, gate);
    }

    public static void Verify()
    {
        var defender = Fight();
        var absent = Fight(sees: false);
        var cold = Fight(protect: -80);
        var unarmed = Fight(armed: false);
        var duel = Fight(duelFrom: 0);
        var declared = Fight(duelFrom: 3);
        var armoured = Fight(bite: 1);
        void Check((string Log, int Wolf, int Player, int Round, int Starts, int Blows, long Gate) run, bool ok, string trace, string what)
        {
            if (!ok || !run.Log.Contains(trace)) throw new Exception("RPG intervention: " + what + ": " + run);
        }
        bool Fell((string Log, int Wolf, int Player, int Round, int Starts, int Blows, long Gate) run) =>
            run.Player == 0 && run.Wolf == 16 && run.Round == 5 && run.Blows == 0;

        Check(defender, defender.Wolf <= 0 && defender.Player == 6 && defender.Round == 5 && defender.Starts == 2 && defender.Blows == 2 && defender.Gate == 17,
            "answers=2 2:intercept/in reach 3:hold-gate/cooldown answers=4 4:intercept/in reach 5:hold-gate/", "did not step in twice and return to the gate");
        Check(absent, Fell(absent) && absent.Starts == 0 && absent.Gate == 15, "2:hold-gate/event_unnoticed", "answered a bite nobody saw");
        Check(cold, Fell(cold) && cold.Starts == 0 && cold.Gate == 15, "2:hold-gate/no_motive", "protected someone it does not care about");
        Check(unarmed, Fell(unarmed) && unarmed.Starts == 0 && unarmed.Gate == 15, "2:hold-gate/unarmed", "fought without a weapon");
        Check(duel, Fell(duel) && duel.Starts == 0 && duel.Gate == 15, "2:hold-gate/in reach", "broke the duel");
        Check(declared, Fell(declared) && declared.Starts == 1, "answers=2 2:intercept/in reach 3:hold-gate/", "struck after the duel was declared");
        Check(armoured, armoured.Wolf == 0 && armoured.Player == 22 && armoured.Round == 9 && armoured.Starts == 0, "2:hold-gate/in reach", "left the gate for a scratch");
        if (Fight() != defender || Fight(reload: true) != defender || Fight(duelFrom: 3) != declared || Fight(duelFrom: 3, reload: true) != declared ||
            Fight(duelFrom: 0, reload: true) != duel)
            throw new Exception("RPG intervention: loading or repeating changed the fight: " + defender);
        Console.WriteLine($"INTERVENE_PASS Rpg requests=0 defender_hp={defender.Player} blows={defender.Blows} gate_left={defender.Gate} absent_hp={absent.Player} cold_hp={cold.Player} unarmed_hp={unarmed.Player} " +
            $"duel_blows={duel.Blows} declared_late={declared.Blows}of{declared.Starts} scratched_starts={armoured.Starts} restored=continuous");
    }
}

// A turn-based fight. The game owns hit points, damage and potions.
// Both fighters get the same two moves with the same base scores; being hit worries one more than the other.
public static class WolfFight
{
    private sealed class Battle
    {
        public int Wolf = 30, Fighter = 40, Potions = 2, Hits, Strikes, Drinks;
    }

    private static Opportunity[] Moves(Battle b) => new[] {
        new Opportunity("strike", "wolf", new Goal("fight", 0), _ => b.Wolf > 0 ? Evaluation.Allow(50, "in reach") : Evaluation.Block("down"),
            new ActionPolicy(Duration: 1, Cooldown: 0)),
        new Opportunity("drink", "potion", new Goal("fight", 0), _ => b.Potions > 0 ? Evaluation.Allow(20, "in the bag") : Evaluation.Block("empty"),
            new ActionPolicy(Duration: 1, Cooldown: 0) { Serves = new Relief("safety", 60) })
    };

    private static (string Log, Battle End, string Goal) Fight(int fear, bool stunned = false, bool allyHasPotion = false, bool reload = false)
    {
        var b = new Battle();
        var moves = Moves(b);
        var board = new WorkBoard();
        if (allyHasPotion) board.TryReserve("potion", "ally");
        var npc = new NpcAgent("fighter", new[] {
            new Need("safety", Threshold: 40, Rise: -2, Triggers: new Dictionary<string, int> { ["hit"] = fear })
        }, board: board);
        var log = new List<string>();
        for (int round = 1; round <= 12 && b.Wolf > 0; round++)
        {
            npc.Pursue(moves, _ => true);
            log.Add(npc.CurrentGoal?.Need + ">" + npc.Execution.Current?.ActionId);
            if (reload)
            {
                var saved = PortSave.RoundTrip(npc.Capture("rpg"));
                npc.Dispose();
                board = new WorkBoard();
                if (allyHasPotion) board.TryReserve("potion", "ally");
                npc = NpcAgent.Restore("rpg", "fighter", saved, board);
            }
            npc.AdvanceTo(round);
            var token = npc.CurrentToken;
            var move = npc.Execution.Current?.ActionId;
            if (!npc.TryComplete(token, _ => true) || npc.TryComplete(token, _ => true)) throw new Exception("RPG: a move must land once");
            if (move == "strike") { b.Strikes++; b.Wolf -= 5; }
            else { b.Drinks++; b.Potions--; b.Fighter = Math.Min(40, b.Fighter + 12); }
            if (b.Wolf <= 0 || stunned) continue;
            b.Fighter -= 6;
            npc.Observe(new Npc.Memory.Experience(++b.Hits, round, "wolf", "hit", 50, TargetId: "fighter"));
        }
        log.Add("wolf=" + b.Wolf + " hp=" + b.Fighter + " potions=" + b.Potions + " safety=" + npc.Needs[0].Level + " " + npc.Execution.Last);
        var goal = npc.CurrentGoal?.Need ?? "-";
        npc.Dispose();
        return (string.Join(" ", log), b, goal);
    }

    public static void Verify()
    {
        var careful = Fight(25);
        var bold = Fight(5);
        var calm = Fight(25, stunned: true);
        var shared = Fight(25, allyHasPotion: true);
        void Check(bool ok, string what, string log) { if (!ok) throw new Exception("RPG needs: " + what + ": " + log); }

        Check(careful.Log.StartsWith(">strike >strike safety>drink >strike safety>drink "), "a worried fighter did not protect herself", careful.Log);
        Check(careful.End.Drinks == 2 && careful.End.Potions == 0 && careful.End.Strikes == 6 && careful.End.Fighter == 22, "wrong effects", careful.Log);
        Check(bold.End.Drinks == 0 && bold.End.Strikes == 6 && bold.End.Fighter == 10, "same wolf, less fear, same choice", bold.Log);
        Check(calm.End.Drinks == 0 && calm.End.Hits == 0 && calm.End.Fighter == 40, "drank without being hit", calm.Log);
        Check(shared.End.Drinks == 0 && shared.End.Potions == 2 && shared.Goal == "safety" && shared.Log.Contains("safety>strike"), "took the ally's potion or froze", shared.Log);
        foreach (var fear in new[] { 25, 5 })
        {
            var live = fear == 25 ? careful : bold;
            Check(Fight(fear).Log == live.Log && Fight(fear, reload: true).Log == live.Log, "loading or repeating changed the fight", live.Log);
        }
        Check(Fight(25, allyHasPotion: true, reload: true).Log == shared.Log, "loading changed the shared potion", shared.Log);
        Console.WriteLine($"NEEDS_PASS Rpg careful_hp={careful.End.Fighter} drinks=2 bold_hp={bold.End.Fighter} drinks=0 unhurt_drinks=0 ally_potion=kept restored=continuous");
    }
}
