using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Npc.Autonomy;
using Npc.Decision;
using Npc.Execution;
using Npc.Memory;

#nullable enable
// Yesterday the player let a plea pass. Today the same offers lead to a coworker, and "why?" gets the true reason.
// Only real help brings the character back to the player. Each game brings its own two duties, people and stock.
public static class PartnerScenarios
{
    private const string Player = "player", AskPlayer = "ask-player", AskMate = "ask-mate";
    private const int Days = 3, Length = 12;

    private static (string Hero, string Mate, string MateName, string Reason, string Stock, int Start, int Change) Cast(string game)
    {
        switch (game)
        {
            case "Cafe": return ("barista", "dami", "다미", "어제 손님 안내 부탁을 지나친 일", "guests_waiting", 6, -2);
            case "Rpg": return ("librarian", "apprentice", "견습생", "어제 통역 부탁을 지나친 일", "travelers_understood", 0, 1);
            case "Survival": return ("camper", "ranger", "산지기", "어제 물 거르기 부탁을 지나친 일", "clean_water", 1, 3);
            case "Strategy": return ("quartermaster", "engineer", "공병", "어제 우회로 부탁을 지나친 일", "wagons_stuck", 9, -3);
            case "Life": return ("gardener", "neighbor", "이웃", "어제 책 반납 부탁을 지나친 일", "books_overdue", 4, -1);
            case "Sports": return ("back", "keeper", "골키퍼", "어제 수비 부탁을 지나친 일", "passes_cut", 0, 2);
            case "Rhythm": return ("drummer", "flutist", "플루트 연주자", "어제 선율 부탁을 지나친 일", "bars_played", 0, 8);
            default: throw new Exception("No coworkers for " + game);
        }
    }

    private sealed class Model : IDialogueModel
    {
        public string? Line;
        public string Prefer = "";
        public Task<string?> GenerateAsync(DialoguePrompt prompt, CancellationToken token) =>
            Task.FromResult<string?>(Line ?? prompt.Lines?.FirstOrDefault(l => l.Contains(Prefer)) ?? prompt.Lines?[0] ?? "글쎄요.");
    }

    // What stays outside a save: the game's rules and characters, what the player does, and the log of this check.
    private sealed class Play
    {
        public Func<int, string> Reply = _ => "help";
        public string Help = "none";   // "on the way" while the character walks to the coworker, "after handoff" once the coworker has taken the job.
        public bool Apologizes, MateMayWork = true;
        public readonly List<string> Story = new List<string>();
        public string Said = "", Bystander = "";
        public int Refused;

        public readonly string Game;
        public readonly Opportunity Routine, Pressing;
        public readonly Persona Persona = new Persona("연우", "존댓말", new Trait("맡은 일에 성실함"),
            new Trait("부탁을 지나치면 오래 기억함", memories: new Dictionary<string, int> { ["passed-by"] = -50, ["turned-down"] = -10 }));
        public Play(string game, Opportunity[] duties) => (Game, Routine, Pressing) = (game, duties[0], duties[1]);
    }

    // Everything the game itself must save. A loaded world knows nothing else.
    public sealed class HostState
    {
        public int Tick { get; set; } = -1;
        public int Stock { get; set; }
        public int LastEvent { get; set; }
        public int PassedBy { get; set; }
        public bool Open { get; set; }
        public bool Chore { get; set; }
        public bool Asked { get; set; }
        public bool Alone { get; set; }
        public bool HandedOver { get; set; }
        public bool Helped { get; set; }
        public bool Explained { get; set; }
        public string? PleaTo { get; set; }
        public int PleaSince { get; set; }
    }

    public sealed class SaveFile
    {
        public HostState? Host { get; set; }
        public AgentSnapshot? Hero { get; set; }
        public AgentSnapshot? Mate { get; set; }
    }

    private sealed class World : INpcWorld
    {
        public readonly NpcDriver Hero, Mate;
        public readonly HostState Now;
        private readonly Play play;
        private readonly string mateName, reason;
        private readonly int change;
        private Guid ticket;   // Belongs to the button on this screen, so it is new in every loaded world.
        private bool closed;

        public World(Play play, SaveFile? saved = null)
        {
            this.play = play;
            var cast = Cast(play.Game);
            (mateName, reason, change) = (cast.MateName, cast.Reason, cast.Change);
            Now = saved?.Host ?? new HostState { Stock = cast.Start };
            var board = new WorkBoard();
            NpcAgent Wake(string id, AgentSnapshot? mind) => mind == null ? new NpcAgent(id, board: board) : NpcAgent.Restore(play.Game, id, mind, board);
            var (hero, mate) = (Wake(cast.Hero, saved?.Hero), Wake(cast.Mate, saved?.Mate));
            hero.Persona = play.Persona;
            (Hero, Mate) = (new NpcDriver(hero, this), new NpcDriver(mate, this));
            if (Now.PleaTo != null) ticket = Guid.NewGuid();
        }

        private int Day => Now.Tick / Length;
        private void Must(bool ok, string what) { if (!ok) throw new Exception($"{play.Game} partner, tick {Now.Tick}: {what} [{string.Join(" ", play.Story)}]"); }

        // The same offers every day. Nothing here looks at the day or at what the player did.
        public IReadOnlyList<Opportunity> Options(NpcAgent npc)
        {
            var (routine, pressing) = (play.Routine, play.Pressing);
            if (npc.Id == Mate.Agent.Id)
                return new[] { pressing with { Evaluate = i => Now.Open && i.RequestedId == pressing.Id ? pressing.Evaluate(i) : Evaluation.Block("nobody asked") } };
            Opportunity Ask(string id, string who, int score) => new Opportunity(id, who, new Goal("cover", 0),
                _ => Now.Open && !Now.Asked ? Evaluation.Allow(score, "cannot do both") : Evaluation.Block("asked"), new ActionPolicy(Duration: 2, Cooldown: 0)) { Partner = who };
            return new[]
            {
                routine with { Evaluate = i => Now.Chore ? routine.Evaluate(i) : Evaluation.Block("done") },
                pressing with { Evaluate = i => Now.Open && Now.Alone ? pressing.Evaluate(i) : Evaluation.Block("asking first") },
                Ask(AskPlayer, Player, 95),
                Ask(AskMate, Mate.Agent.Id, 88) with { Asks = new Errand(Mate.Agent, pressing.Id, pressing.TargetId) }
            };
        }

        public IReadOnlyDictionary<string, int>? Facts(NpcAgent npc) => null;

        public bool Allows(NpcAgent npc, Activity job) => job.ActionId == play.Routine.Id ? Now.Chore
            : job.ActionId == play.Pressing.Id ? Now.Open && (npc.Id == Mate.Agent.Id ? play.MateMayWork : Now.Alone) : Now.Open && !Now.Asked;

        public int Apply(NpcAgent npc, Deed deed)
        {
            Must(!closed, "a world that was left behind changed something");
            Must(deed.Status == EndStatus.Completed, "a duty failed");
            if (deed.ActionId == play.Routine.Id) { Must(Now.Chore, "the chore was done twice"); Now.Chore = false; }
            else if (deed.ActionId == play.Pressing.Id)
            {
                Cover(npc.Id == Mate.Agent.Id ? "mate" : "self");
                if (npc.Id == Mate.Agent.Id) Must(Hero.Agent.ObserveDeed(++Now.LastEvent, deed, 5) == DeedEffect.Kept, "the coworker's work was not noticed");
            }
            else
            {
                Must(!Now.Asked, "asked twice");
                Now.Asked = true;
                play.Story.Add(deed.TargetId == Player ? "player" : "mate");
                if (deed.TargetId == Player) (Now.PleaTo, Now.PleaSince, ticket) = (Player, Now.Tick, Guid.NewGuid());
                else
                {
                    Now.HandedOver = Hero.LastAnswer!.Status == HandoffStatus.Accepted;
                    Now.Alone = !Now.HandedOver;
                }
            }
            return 0;
        }

        private void Cover(string who)
        {
            Must(Now.Open, "one job was done twice");
            Now.Open = false;
            Now.Stock += change;
            play.Story[play.Story.Count - 1] += ">" + who;
        }

        // Saying yes is not help. Only finished work reaches the character's memory.
        private void Thank()
        {
            Hero.Agent.Observe(new Experience(++Now.LastEvent, Now.Tick, Player, "helped", 60, TargetId: Hero.Agent.Id), 10, resolves: Now.PassedBy == 0 ? (long?)null : Now.PassedBy);
            Now.PassedBy = 0;
        }

        private void DoTheChore()
        {
            Must(Now.Chore, "nothing left to help with");
            (Now.Chore, Now.Helped) = (false, true);
            Thank();
        }

        private bool Answer(Guid shown, string? who, bool yes)
        {
            if (closed || Now.PleaTo == null || shown == Guid.Empty || shown != ticket || who != Now.PleaTo) { play.Refused++; return false; }
            (Now.PleaTo, ticket) = (null, Guid.Empty);
            if (yes) { Cover(Player); Thank(); }
            else
            {
                Now.Alone = true;
                Hero.Agent.Observe(new Experience(++Now.LastEvent, Now.Tick, Player, "turned-down", 40, TargetId: Hero.Agent.Id));
            }
            return true;
        }

        public void Next()
        {
            int now = ++Now.Tick;
            var npc = Hero.Agent;
            npc.AdvanceTo(now);
            Mate.Agent.AdvanceTo(now);
            if (now % Length == 0)
            {
                Must(!Now.Open && !Now.Chore && Now.PleaTo == null, "yesterday's work was left");
                (Now.Open, Now.Chore, Now.Asked, Now.Alone, Now.HandedOver) = (true, true, false, false, false);
            }
            if (Now.PleaTo != null)
            {
                var shown = ticket;
                string reply = play.Reply(Day);
                if (reply != "ignore")
                {
                    int stock = Now.Stock;
                    Must(!Answer(shown, Mate.Agent.Id, true) && !Answer(shown, null, true) && !Answer(shown, "", true) &&
                        !Answer(Guid.NewGuid(), Player, true) && !Answer(Guid.Empty, Player, true) && Now.Stock == stock && Now.PleaTo == Player, "a forged answer counted");
                    Must(Answer(shown, Player, reply == "help") && !Answer(shown, Player, true), "the player's answer was lost or counted twice");
                }
                else if (now >= Now.PleaSince + 4)
                {
                    // Nobody promised anything, so this is what happened to the character and not a broken promise.
                    (Now.PleaTo, ticket, Now.Alone, Now.PassedBy) = (null, Guid.Empty, true, ++Now.LastEvent);
                    npc.Observe(new Experience(Now.PassedBy, now, Player, "passed-by", 80, TargetId: npc.Id));
                    Must(!Answer(shown, Player, true), "a late yes was accepted");
                }
            }
            // The player walks up once, on a later day, while the character is on the way to whomever it chose.
            if (Day > 0 && !Now.Explained && npc.Execution.Current is { } going && Options(npc).First(o => o.Id == going.ActionId).Partner != null)
            {
                Now.Explained = true;
                Why(going.ActionId);
            }
            // The player sees the coworker take the job and then does the chore that is left, even if the character has already begun it.
            if (play.Help == "after handoff" && Now.HandedOver && !Now.Helped) DoTheChore();
            Hero.Step(now);
            Mate.Step(now);
            Must(npc.Bonds.All(b => b.PartnerId != Player), "an unanswered plea became a promise");
        }

        // chosen is what the character is really doing, not what this check hopes for.
        private void Why(string chosen)
        {
            var npc = Hero.Agent;
            var token = npc.CurrentToken;
            bool toPlayer = Options(npc).First(o => o.Id == chosen).Partner == Player;
            var model = new Model { Prefer = mateName };
            var service = new DialogueService(model);
            PartnerReason? Reason(NpcAgent who, string choice) => who.WhyNot(Player, choice, Options(npc), valid: a => Allows(npc, a));
            SpeechScene Scene(string listener) => new SpeechScene(play.Persona.Profile, listener, "동료", "일하는 중이다")
            {
                WhileWorking = true,
                Facts = new SpeechFacts(s => s.Kind == SpeechSubjectKind.Memory && s.Id == "passed-by" && s.TargetId == Player && s.EventId == Now.PassedBy ? new SpeechLabel(reason) :
                    s.Kind == SpeechSubjectKind.Partner && s.Id == Mate.Agent.Id ? new SpeechLabel(mateName) : null)
                { Partner = new PartnerQuestion(chosen, Options(npc)) { Allows = a => Allows(npc, a) } }
            };
            Conversation Asked(string who)
            {
                var chat = new Conversation(npc.Id, who);
                chat.Hear(who, "왜?");
                return chat;
            }
            SpeechTurn Begin(Conversation chat)
            {
                var turn = npc.TryBeginSpeech(chat, Scene(chat.Second), service);
                Must(turn != null, "no answer to why");
                turn!.Ready.GetAwaiter().GetResult();
                return turn;
            }

            // Someone who only saw it happen gets the same offers and has nothing against the player.
            using (var other = new NpcAgent("bystander") { Persona = play.Persona })
            {
                if (Now.PassedBy > 0) other.Observe(new Experience(Now.PassedBy, 0, Player, "passed-by", 80, TargetId: npc.Id, Perception: PerceptionType.Witness));
                play.Bystander = other.Decide(Options(npc)).Selected?.Id ?? "none";
                Must(other.WhyNot(Player, AskMate, Options(npc)) == null, "a bystander took it personally");
            }

            var talk = Asked(Player);
            Must(npc.TryBeginSpeech(Asked("stranger"), Scene("stranger"), service) == null, "a stranger was told");
            if (toPlayer)
            {
                // Neither the real choice nor the one that was not made has anything to explain.
                Must(Reason(npc, chosen) == null && Reason(npc, AskMate) == null && npc.TryBeginSpeech(talk, Scene(Player), service) == null, "a reason was made up");
                return;
            }
            Must(Reason(npc, chosen) is { Kind: "passed-by" } why && why.EventId == Now.PassedBy, "the reason does not match the choice");
            foreach (var lie in new[] { "약속을 어겨서 그래요.", mateName + " 때문이에요." })
            {
                model.Line = lie;
                Must(!npc.TryPresentSpeech(Begin(talk), talk, Scene(Player), out _), "false blame was shown");
            }
            model.Line = null;
            Must(npc.TryPresentSpeech(Begin(talk), talk, Scene(Player), out var line), "the true reason was dropped");
            play.Said = line!.Text;
            Must(play.Said.Contains(reason) && play.Said.Contains(mateName), "the answer is not the reason");

            // A line still on its way belongs to neither a loaded character nor a mended friendship.
            talk.Hear(Player, play.Apologizes ? "미안해요. 왜요?" : "왜요?");
            var late = Begin(talk);
            using (var loaded = NpcAgent.Restore(play.Game, npc.Id, PortSave.RoundTrip(npc.Capture(play.Game))))
            {
                loaded.Persona = play.Persona;
                Must(!loaded.TryPresentSpeech(late, talk, Scene(Player), out _) && Equals(Reason(loaded, chosen), Reason(npc, chosen)), "a load carried an old line over or lost the reason");
            }
            if (play.Help == "on the way")
            {
                DoTheChore();
                Must(!npc.TryPresentSpeech(late, talk, Scene(Player), out _), "a reason that no longer holds was shown");
            }
            else Must(npc.TryPresentSpeech(late, talk, Scene(Player), out _), "a true answer was dropped");
            Must(npc.CurrentToken == token, "talking changed the work");
        }

        // One file holds the game and both characters. The loaded world is built from that file alone, and this one is over.
        public World Reload()
        {
            var file = PortSave.RoundTrip(new SaveFile { Host = Now, Hero = Hero.Agent.Capture(play.Game), Mate = Mate.Agent.Capture(play.Game) });
            var (heroToken, mateToken, shown) = (Hero.Agent.CurrentToken, Mate.Agent.CurrentToken, ticket);
            Hero.Agent.Dispose();
            Mate.Agent.Dispose();
            closed = true;
            var next = new World(play, file);
            var (stock, events, plea) = (next.Now.Stock, next.Now.LastEvent, next.Now.PleaTo);
            next.Must(!ReferenceEquals(next.Now, Now) && stock == Now.Stock && events == Now.LastEvent && plea == Now.PleaTo && next.Now.Tick == Now.Tick, "the game was not saved");
            next.Must(!Hero.TryFinish(heroToken) && !next.Hero.TryFinish(heroToken) && !Mate.TryFinish(mateToken) && !next.Mate.TryFinish(mateToken), "a callback from before the load worked");
            if (plea != null)
                next.Must(!next.Answer(shown, Player, true) && !Answer(shown, Player, true) && next.Now.PleaTo == plea && next.Now.Stock == stock, "an answer from before the load worked");
            return next;
        }

        public string Mind()
        {
            var npc = Hero.Agent;
            return $"{npc.Trust.Get(Player)}/{npc.Trust.Get(Mate.Agent.Id)} v{npc.Execution.Version}/{Mate.Agent.Execution.Version} e{Now.LastEvent} helped={Now.Helped} spoke={npc.LastSpokeAt}";
        }
    }

    private static (string Story, int Stock, string Said, string Bystander, string Mind) Run(string game, Func<int, Opportunity[]> duties, Action<Play> change, bool reload, out int refused)
    {
        var play = new Play(game, duties(100));
        change(play);
        var world = new World(play);
        for (int tick = 0; tick < Days * Length; tick++)
        {
            world.Next();
            if (reload) world = world.Reload();
        }
        var result = (string.Join(",", play.Story), world.Now.Stock, play.Said, play.Bystander, world.Mind());
        world.Hero.Agent.Dispose();
        world.Mate.Agent.Dispose();
        refused = play.Refused;
        return result;
    }

    public static void Verify(string game, Func<int, Opportunity[]> duties)
    {
        var cast = Cast(game);
        int stale = 0;
        (string Story, int Stock, string Said, string Bystander, string Mind) Check(string what, string story, Action<Play> change)
        {
            var run = Run(game, duties, change, false, out int forged);
            if (run.Story != story) throw new Exception($"{game} partner, {what}: {run}");
            if (Run(game, duties, change, false, out _) != run || Run(game, duties, change, true, out int refused) != run)
                throw new Exception($"{game} partner: repeating or loading changed {what}: {run}");
            if (run.Stock != cast.Start + Days * cast.Change) throw new Exception($"{game} partner, {what}: work was lost or repeated: {run}");
            if (run.Bystander != AskPlayer) throw new Exception($"{game} partner, {what}: the bystander chose {run.Bystander}");
            stale += refused - forged;   // Only the answers that a load made stale.
            return run;
        }
        Func<int, string> ignoredOnce = day => day == 0 ? "ignore" : "help";
        var absent = Check("helped every day", "player>player,player>player,player>player", _ => { });
        var repaired = Check("ignored, then helped after the handoff", "player>self,mate>mate,player>player", p => (p.Reply, p.Help) = (ignoredOnce, "after handoff"));
        var early = Check("ignored, then helped on the way", "player>self,mate>mate,player>player", p => (p.Reply, p.Help) = (ignoredOnce, "on the way"));
        var open = Check("ignored", "player>self,mate>mate,mate>mate", p => p.Reply = ignoredOnce);
        var words = Check("only sorry", "player>self,mate>mate,mate>mate", p => (p.Reply, p.Apologizes) = (ignoredOnce, true));
        var refusal = Check("an honest no", "player>self,player>player,player>player", p => p.Reply = day => day == 0 ? "no" : "help");
        var barred = Check("coworker not allowed", "player>self,mate>self,mate>self", p => (p.Reply, p.MateMayWork) = (ignoredOnce, false));
        if (absent.Said != "" || refusal.Said != "" || repaired.Said == "" || repaired.Said != open.Said || early.Said != open.Said || words.Mind != open.Mind || stale == 0)
            throw new Exception($"{game} partner: wrong evidence {absent} {repaired} {early} {open} {words} {refusal} {barred}");
        var jobs = duties(100);
        Console.WriteLine($"PARTNER_PASS {game} favour={jobs[1].Id} chore={jobs[0].Id} coworker={cast.Mate} {cast.Stock}={cast.Start}->{repaired.Stock} " +
            $"helped={absent.Story} repaired_after_handoff={repaired.Story} repaired_on_the_way={early.Story} unresolved={open.Story} refused={refusal.Story} barred={barred.Story} " +
            $"bystander={repaired.Bystander} promises_with_player=0 stale_answers_refused={stale} restored=fresh_world model=probe");
    }
}
