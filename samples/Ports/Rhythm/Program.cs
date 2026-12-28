using System;
using System.Collections.Generic;
using System.Linq;
using Npc.Autonomy;
using Npc.Decision;
using Npc.Execution;

// The game supplies the beat clock, two tracks and the timing of actual inputs.
// Each performer can hit one track per bar. A late hit spends the note, too.
internal sealed class Song
{
    public const string Melody = "melody";
    public const string Pulse = "pulse";
    public int Beat { get; private set; }
    public long LastEvent { get; private set; }
    public int Score { get; private set; }
    private readonly HashSet<string> notes = new HashSet<string>();
    private readonly HashSet<string> performers = new HashSet<string>();

    public bool Open(string track) => (track == Melody || track == Pulse) && !notes.Contains(track);

    public bool Play(string who, string track, int offsetMs)
    {
        if (!Open(track) || !performers.Add(who)) throw new InvalidOperationException("Duplicate note");
        notes.Add(track);
        LastEvent++;
        bool hit = Math.Abs((long)offsetMs) <= (track == Melody ? 60 : 120);
        if (hit) Score += track == Melody ? 2 : 1;
        return hit;
    }

    public void NextBar()
    {
        Beat += 4;
        notes.Clear();
        performers.Clear();
    }

    // Save at the start of a bar, before any notes are spent.
    public (int beat, long lastEvent, int score) Save()
    {
        if (notes.Count != 0) throw new InvalidOperationException("Finish the bar first");
        return (Beat, LastEvent, Score);
    }

    public static Song Load((int beat, long lastEvent, int score) data) =>
        new Song { Beat = data.beat, LastEvent = data.lastEvent, Score = data.score };
}

// Two band members pick their own track each bar. Only the timing of the note they
// actually played is learned, so the next bar's choice comes from the kit's scores.
public static class RhythmPort
{
    private const string Game = "rhythm";

    // Compatibility entry: pulse is always open (15 + 40 = 55); the crowd opens melody (20 + 60 = 80 at 100).
    public static Opportunity[] Duties(int pressure) => new[]
    {
        Pulse("pulse:duty", _ => Evaluation.Allow(40, "steady")),
        Melody("melody:duty", _ => pressure > 0
            ? Evaluation.Allow(Math.Min(pressure, 100) * 3 / 5, "crowd")
            : Evaluation.Block("quiet"))
    };

    private static Opportunity Melody(string target, Func<NpcInput, Evaluation> rule) =>
        new Opportunity(Song.Melody, target, new Goal(Song.Melody, 20), rule,
            new ActionPolicy(Duration: 1), ExperienceKey: Song.Melody);

    private static Opportunity Pulse(string target, Func<NpcInput, Evaluation> rule) =>
        new Opportunity(Song.Pulse, target, new Goal(Song.Pulse, 15), rule,
            new ActionPolicy(Duration: 3), ExperienceKey: Song.Pulse);

    private static string Key(Song song, string track) => track + "@" + song.Beat;

    private static bool Live(Song song, Activity a) =>
        a.TargetId == Key(song, Song.Melody) ? song.Open(Song.Melody)
        : a.TargetId == Key(song, Song.Pulse) && song.Open(Song.Pulse);

    private static Opportunity[] Parts(Song song)
    {
        Func<NpcInput, Evaluation> Free(string track, int score) => _ =>
            song.Open(track) ? Evaluation.Allow(score, "open") : Evaluation.Block("spent");
        return new[] { Melody(Key(song, Song.Melody), Free(Song.Melody, 50)), Pulse(Key(song, Song.Pulse), Free(Song.Pulse, 40)) };
    }

    // One bar: everyone chooses, the bar plays out, and each note lands only after TryComplete.
    private static List<(string Who, string Track, bool Hit, Plan Plan)> Bar(
        Song song, WorkBoard board, NpcAgent[] band, IReadOnlyDictionary<string, int> inputMs)
    {
        var parts = Parts(song);
        Func<Activity, bool> live = a => Live(song, a);
        var started = new List<(NpcAgent Npc, Guid Token, Plan Plan, string Track)>();
        foreach (var npc in band)
        {
            var step = npc.Pursue(parts, live);
            if (step.Step != PursuitStep.Started || step.Plan == null || npc.Execution.Current is not { } job ||
                board.OwnerOf(Key(song, job.ActionId)) != npc.Id)
                throw new InvalidOperationException(npc.Id + " did not reserve a track: " + step.Step);
            started.Add((npc, npc.CurrentToken, step.Plan, job.ActionId));
        }
        foreach (var npc in band) npc.AdvanceTo(song.Beat + 3);
        var takes = new List<(string, string, bool, Plan)>();
        foreach (var (npc, token, plan, track) in started)
        {
            if (!npc.TryComplete(token, live)) throw new InvalidOperationException(npc.Id + " could not finish " + track);
            bool hit = song.Play(npc.Id, track, inputMs[npc.Id]);
            if (!npc.Learn(song.LastEvent, track, hit ? 10 : -30, 64)) throw new InvalidOperationException("Learn refused");
            takes.Add((npc.Id, track, hit, plan));
        }
        song.NextBar();
        foreach (var npc in band) npc.AdvanceTo(song.Beat);
        return takes;
    }

    private static (List<(string Who, string Track, bool Hit, Plan Plan)> First,
        List<(string Who, string Track, bool Hit, Plan Plan)> Second, string Summary) Perform(int leadMs, bool reload)
    {
        var inputMs = new Dictionary<string, int> { ["ana"] = leadMs, ["ben"] = 30 };
        var song = new Song();
        var board = new WorkBoard();
        var ids = new[] { "ana", "ben" };
        var band = ids.Select(id => new NpcAgent(id, board: board)).ToArray();
        var first = Bar(song, board, band, inputMs);
        if (reload)
        {
            var saved = song.Save();
            var snaps = band.Select(n => PortSave.RoundTrip(n.Capture(Game))).ToArray();
            foreach (var n in band) n.Dispose();
            board = new WorkBoard();
            band = ids.Select((id, i) => NpcAgent.Restore(Game, id, snaps[i], board)).ToArray();
            song = Song.Load(saved);
        }
        var second = Bar(song, board, band, inputMs);
        foreach (var n in band) n.Dispose();
        string Line(List<(string Who, string Track, bool Hit, Plan Plan)> bar) =>
            string.Join(" ", bar.Select(t => t.Who + "=" + t.Track + (t.Hit ? ":hit" : ":miss")));
        int learned = second[0].Plan.Scores[first[0].Track].Learned;
        return (first, second, $"[{Line(first)} | {Line(second)} | {second[0].Who} {first[0].Track} learned {learned}, score {song.Score}, events {song.LastEvent}]");
    }

    private static void Require(bool ok, string what)
    {
        if (!ok) throw new InvalidOperationException("Rhythm port: " + what);
    }

    public static void Main()
    {
        var late = Perform(90, reload: false);
        var resumed = Perform(90, reload: true);
        var steady = Perform(20, reload: false);
        foreach (var bar in new[] { late.First, late.Second, steady.First, steady.Second })
            Require(bar.Count == 2 && bar[0].Track != bar[1].Track, "the two performers did not split the tracks");
        string opener = late.First[0].Track;
        Require(steady.First[0].Track == opener && !late.First[0].Hit && steady.First[0].Hit, "same opening choice, different input timing");
        Require(late.Second[0].Plan.Scores[opener].Learned < 0 && steady.Second[0].Plan.Scores[opener].Learned > 0, "learning was not applied");
        Require(late.Second[0].Track != opener && steady.Second[0].Track == opener, "the next choice did not follow the played result");
        Require(resumed.Summary == late.Summary, "restored run diverged " + resumed.Summary + " vs " + late.Summary);
        Console.WriteLine("Rhythm: late " + late.Summary + " steady " + steady.Summary + " restored=continuous");
        Encore.Verify();
        StageWhisper.Verify();
        MonthOnTour.Verify();
    }
}

#nullable enable
// Thirty nights on tour. Before each show Ana decides who sings tomorrow's chorus: Ben, while she keeps the pulse, or herself with no pulse under it.
// The runs differ only in how late Ben really comes in. The song judges the note. On gala nights (10 and 20) a duet matters more.
public static class MonthOnTour
{
    private const int Nights = 30, Beats = 64;
    private const string Missed = "벤이 후렴을 맡아 놓고 박자를 놓쳐서 서운하다";

    // A SIMULATED model: it can only say what the prompt tells it. It says nothing about real generation.
    private sealed class Voice : IDialogueModel
    {
        public System.Threading.Tasks.Task<string?> GenerateAsync(DialoguePrompt prompt, System.Threading.CancellationToken token)
        {
            var lines = prompt.Messages![0].Content.Split('\n');
            var motive = lines.FirstOrDefault(l => l.StartsWith("[내 속마음] "));
            return System.Threading.Tasks.Task.FromResult<string?>(motive != null ? motive.Substring(8) + "." :
                lines.Any(l => l.EndsWith("벤 (신뢰)")) ? "내일 후렴도 부탁해." : "응, 수고했어.");
        }
    }

    private static readonly Opportunity Chorus = new Opportunity("chorus", "chorus-mic", new Goal("band", 0), _ => Evaluation.Allow(40, "knows it"), new ActionPolicy(Duration: 4));

    // One letter per night: o a duet that landed, x a chorus Ben missed, s Ana alone.
    private static (string Shows, int Points, string Words, string State) Live(Func<int, int> lateMs, bool learns, bool reload)
    {
        var ana = new NpcAgent("ana");
        var ben = new NpcAgent("ben");
        var agenda = new SharedAgenda();
        var book = new PromiseBook(agenda);
        var song = new Song();
        string shows = "";
        var words = new List<string>();
        void Must(bool ok, string what) { if (!ok) throw new InvalidOperationException("Tour: " + what + " after " + shows); }
        void At(long beat) { ana.AdvanceTo(beat); ben.AdvanceTo(beat); agenda.AdvanceTo(beat); }
        void Load()
        {
            if (!reload) return;
            var (a, b, plans, deals) = (PortSave.RoundTrip(ana.Capture("tour")), PortSave.RoundTrip(ben.Capture("tour")), PortSave.RoundTrip(agenda.Capture()), PortSave.RoundTrip(book.Capture()));
            ana.Dispose();
            ben.Dispose();
            ana = NpcAgent.Restore("tour", "ana", a);
            ben = NpcAgent.Restore("tour", "ben", b);
            agenda = SharedAgenda.Restore(plans);
            book = PromiseBook.Restore(deals, agenda, ana, ben);
            song = Song.Load(song.Save());
        }
        void Do(params Opportunity[] jobs)
        {
            Must(ana.TryStart(ana.Decide(jobs), _ => true), "Ana did not start");
            At(ana.Tick + 1);
            Must(ana.TryComplete(ana.CurrentToken, _ => true), "Ana did not finish");
        }
        string Say()
        {
            var chat = new Conversation("ana", "ben");
            chat.Hear("ben", "후렴 이야기 좀 하자.");
            var scene = new SpeechScene(new SpeechProfile("아나", "긴장을 잘하는 연주자", "반말"), "ben", "벤", "공연을 마치고 악기를 싣고 있다")
                { Motive = cue => cue.Kind == SpeechCueKind.Conflict && cue.Id == Chorus.Id ? Missed : null };
            var turn = ana.TryBeginSpeech(chat, scene, new DialogueService(new Voice())) ?? throw new InvalidOperationException("Tour: Ana said nothing");
            turn.Ready.GetAwaiter().GetResult();
            Must(ana.TryPresentSpeech(turn, chat, scene, out var line), "the line was dropped");
            return line!.Text;
        }

        for (int night = 1; night <= Nights; night++)
        {
            bool gala = night == 10 || night == 20;
            long show = night * Beats;
            string? relies = learns ? "chorus:ben" : null;
            At(show - 16);
            Do(new Opportunity("ask-ben", "ben", new Goal("setlist", 0), _ => Evaluation.Allow(gala ? 90 : 45, "a duet"), new ActionPolicy(1) { Teaches = relies }) { Partner = "ben" },
                new Opportunity("sing-alone", "ana-mic", new Goal("setlist", 0), _ => Evaluation.Allow(30, "no pulse"), new ActionPolicy(1)));
            bool duet = ana.LastDeed!.ActionId == "ask-ben";
            if (duet) Must(book.Offer(ben, new JobOffer(book.LastId + 1, "ana", "ben", Chorus.Id, Chorus.TargetId) { StartsAt = show }, new[] { Chorus }, _ => true).Status == OfferStatus.Booked, "Ben did not promise");
            Load();

            At(show);
            bool hit = false;
            if (duet)
            {
                Must(book.Begin(book.Due("ben")!.Offer.Id, ben, new[] { Chorus }, _ => true).Status == OfferStatus.Started, "Ben did not come on");
                At(show + 4);
                hit = song.Play("ben", Song.Melody, lateMs(night));
                Must(hit ? ben.TryComplete(ben.CurrentToken, _ => true) : ben.TryFail(ben.CurrentToken, "late"), "the note had no end");
                foreach (var end in book.Settle(ben))
                    if (end.Deed != null) ana.ObserveDeed(ana.Journal.LastId + 1, end.Deed, 25);
            }
            shows += !duet ? "s" : hit ? "o" : "x";
            At(show + 4);
            string part = duet ? Song.Pulse : Song.Melody;
            Do(new Opportunity(part, part, new Goal("show", 0), _ => Evaluation.Allow(50, "on"), new ActionPolicy(1) { Teaches = duet ? relies : null }));
            Must(song.Play("ana", part, 30), "Ana missed");
            ana.LearnFrom(ana.LastDeed!, hit ? 80 : -80);
            song.NextBar();
            var said = Say();
            if (night == 2 || night == 11 || night == Nights) words.Add("night" + night + "=" + said);
            Load();
        }
        var state = ana.Trust.Get("ben") + "/" + ben.Trust.Get("ana") + " " + string.Join(",", ana.Lessons) + " open=" + ana.Bonds.Sum(b => b.Open.Count) + " " + ana.Execution.Version + "/" + ben.Execution.Version;
        ana.Dispose();
        ben.Dispose();
        return (shows, song.Score, string.Join(" ", words), state);
    }

    public static void Verify()
    {
        const string thanks = "내일 후렴도 부탁해.", hurt = Missed + ".";
        foreach (var (name, lateMs, learns, shows, points, first, middle, last) in new (string, Func<int, int>, bool, string, int, string, string, string)[] {
            ("on_time", _ => 20, true, new string('o', 30), 90, thanks, thanks, thanks),
            ("late", _ => 150, true, "xssssssssx" + new string('s', 20), 58, hurt, hurt, hurt),
            ("practised", night => night == 1 ? 150 : 20, true, "xssssssss" + new string('o', 21), 80, hurt, thanks, thanks),
            ("late_without_learning", _ => 150, false, "xssssssssxsssssssssx" + new string('s', 10), 57, hurt, hurt, hurt) })
        {
            var live = Live(lateMs, learns, false);
            if ((live.Shows, live.Points, live.Words) != (shows, points, "night2=" + first + " night11=" + middle + " night30=" + last)) throw new InvalidOperationException("Tour: " + name + " was " + live);
            if (Live(lateMs, learns, true) != live) throw new InvalidOperationException("Tour: loading changed " + name);
            Console.WriteLine($"MONTH_SCENE Rhythm {name} [{live.Shows}] points={live.Points} {live.Words} restored=continuous model=simulated");
        }
    }
}

// Ana whispers to Ben while she plays. Her line is prepared in advance, so the microphone may go live before it is used. The song never waits.
public static class StageWhisper
{
    private const string Nerves = "관객의 야유를 듣고 손이 떨린다";

    // A SIMULATED model: it repeats the motive it was given, and answers only when it is let go.
    private sealed class Echo : IDialogueModel
    {
        private int calls;
        public readonly System.Threading.Tasks.TaskCompletionSource<bool> Thinking = new System.Threading.Tasks.TaskCompletionSource<bool>();
        public int Calls => System.Threading.Volatile.Read(ref calls);
        public async System.Threading.Tasks.Task<string?> GenerateAsync(DialoguePrompt prompt, System.Threading.CancellationToken token)
        {
            var motive = prompt.Messages![0].Content.Split('\n').First(l => l.StartsWith("[내 속마음] ")).Substring(8);
            System.Threading.Interlocked.Increment(ref calls);
            await Thinking.Task.ConfigureAwait(false);
            return motive + ".";
        }
    }

    // Nothing private goes over the speakers.
    private static SpeechScene Scene(bool micLive) => new SpeechScene(new SpeechProfile("아나", "긴장을 잘하는 연주자", "반말"), "ben", "벤", "무대에서 연주하고 있다")
        { WhileWorking = true, OnlyNewMotive = true, Motive = cue => cue.Kind == SpeechCueKind.Goal && !micLive ? Nerves : null };

    private static readonly Opportunity Melody = new Opportunity("melody", "tune", new Goal("song", 0), _ => Evaluation.Allow(50, "on"), new ActionPolicy(Duration: 8));

    private static NpcAgent Playing()
    {
        var ana = new NpcAgent("ana", new[] { new Need("calm", Triggers: new Dictionary<string, int> { ["boo"] = 60, ["cheer"] = -60 }) });
        if (!ana.TryStart(ana.Decide(new[] { Melody }), _ => true)) throw new InvalidOperationException("Whisper: not playing");
        ana.AdvanceTo(2);
        Hear(ana, "boo");
        return ana;
    }

    private static void Hear(NpcAgent ana, string kind)
    {
        ana.Observe(new Npc.Memory.Experience(ana.Journal.LastId + 1, ana.Tick, "crowd", kind, 20));
        ana.Decide(new[] { Melody });
    }

    private static NpcAgent Load(NpcAgent ana, bool reload)
    {
        if (!reload) return ana;
        var saved = PortSave.RoundTrip(ana.Capture("stage"));
        ana.Dispose();
        return NpcAgent.Restore("stage", "ana", saved);
    }

    private static void Frames(SpeechScheduler queue, Func<bool> done)
    {
        for (int i = 0; i < 1000 && !done(); i++)
        {
            queue.Pump();
            System.Threading.Thread.Sleep(2);
        }
        if (!done()) throw new InvalidOperationException("Whisper: the line never came");
    }

    private static string Say(NpcAgent ana, SpeechScheduler queue, Conversation chat, bool micLive)
    {
        var turn = queue.Request(ana, chat, Scene(micLive));
        if (turn == null) return micLive ? "dropped" : "-";
        Frames(queue, () => turn.Ready.IsCompleted);
        return ana.TryPresentSpeech(turn, chat, Scene(micLive), out var line) ? line!.Text == Nerves + "." ? "nerves" : line.Text : "dropped";
    }

    private static (string Lines, string Song, string State) End(NpcAgent ana, string lines)
    {
        var state = ana.Execution.Version + " spoke=" + ana.LastSpokeAt + " " + ana.CurrentGoal + " " + string.Join(",", ana.UsedMotives);
        ana.AdvanceTo(8);
        if (!ana.TryComplete(ana.CurrentToken, _ => true)) throw new InvalidOperationException("Whisper: the tune was lost");
        var song = ana.LastDeed!.ActionId + "@" + ana.LastDeed.Tick;
        ana.Dispose();
        return (lines, song, state);
    }

    // The line is already being generated when the microphone goes live.
    private static (string Lines, string Song, string State) Prepared(string change, bool reload)
    {
        var ana = Playing();
        var model = new Echo();
        var queue = new SpeechScheduler(new DialogueService(model));
        var chat = new Conversation("ana", "ben");
        if (!queue.Prefetch(ana, chat, Scene(false))) throw new InvalidOperationException("Whisper: nothing to prepare");
        Frames(queue, () => model.Calls == 1);
        if (change == "mic_live" && queue.Prefetch(ana, chat, Scene(true))) throw new InvalidOperationException("Whisper: prepared a secret");
        model.Thinking.SetResult(true);
        var lines = Say(ana, queue, chat, change == "mic_live");
        if (reload)
        {
            queue.Dispose();
            ana = Load(ana, reload);
            queue = new SpeechScheduler(new DialogueService(model));
        }
        if (change != "mic_live" || reload) chat = new Conversation("ana", "ben");
        lines += ">" + Say(ana, queue, chat, false) + " generations=" + model.Calls;
        queue.Dispose();
        return End(ana, lines);
    }

    // A cheer and a new boo within one beat are a new reason to be nervous.
    private static (string Lines, string Song, string State) Beat(string change, bool reload)
    {
        var ana = Playing();
        var model = new Echo();
        model.Thinking.SetResult(true);
        using var queue = new SpeechScheduler(new DialogueService(model));
        var lines = Say(ana, queue, new Conversation("ana", "ben"), false);
        foreach (var kind in change.Split('+'))
        {
            ana = Load(ana, reload);
            if (kind != "nothing") Hear(ana, kind);
        }
        ana = Load(ana, reload);
        return End(ana, lines + ">" + Say(ana, queue, new Conversation("ana", "ben"), false));
    }

    public static void Verify()
    {
        foreach (var (name, run, change, expected) in new (string, Func<string, bool, (string Lines, string Song, string State)>, string, string)[] {
            ("prepared", Prepared, "nothing", "nerves>- generations=1"), ("prepared", Prepared, "mic_live", "dropped>nerves generations=2"),
            ("same_beat", Beat, "nothing", "nerves>-"), ("same_beat", Beat, "cheer+boo", "nerves>nerves") })
        {
            var live = run(change, false);
            if (live.Lines != expected || live.Song != "melody@8") throw new InvalidOperationException($"Whisper: {name} {change} was {live.Lines} {live.Song}, expected {expected}");
            if (live != run(change, false)) throw new InvalidOperationException($"Whisper: {name} {change}: same inputs diverged");
            if (live != run(change, true)) throw new InvalidOperationException($"Whisper: {name} {change}: loading changed the result");
            Console.WriteLine($"PERMISSION_PASS Rhythm {name} {change} lines={live.Lines} song={live.Song} restored=continuous model=simulated");
        }
    }
}
#nullable restore

// The last song of the night: tune and play a solo, cover for the singer, catch some breath, share the harmony and pick a fill by how the last one went.
// The game only writes the Stage. The points come from the timing of the real input, never from the kit.
public static class Encore
{
    private sealed class Stage : INpcWorld
    {
        // The one thing that differs between two runs.
        public bool SeesSinger = true, CoverMuted, KitMisses, StickBreaks;
        public int OffsetMs = 20, FastBannedAt = -1, FastGoneAt = -1;

        public int Beat, Points, LastEvent;
        private int tuned, solo, fill, harmony, dropout;
        private bool silent;
        public readonly List<string> Ledger = new List<string>();
        public WorkBoard Board = new WorkBoard();
        public NpcDriver Dee = null!, Kit = null!;

        // Tokens whose job is over: finished, interrupted, cancelled, retried or from before a load. None may ever do anything again.
        private readonly HashSet<Guid> over = new HashSet<Guid>();
        private readonly Dictionary<string, Guid> running = new Dictionary<string, Guid>();
        public int Finished, Refused;

        private void Track()
        {
            foreach (var actor in new[] { Dee, Kit })
            {
                if (running.TryGetValue(actor.Agent.Id, out var before) && before != Guid.Empty && before != actor.Agent.CurrentToken) over.Add(before);
                running[actor.Agent.Id] = actor.Agent.CurrentToken;
            }
        }

        private void TryOldTokens()
        {
            foreach (var actor in new[] { Dee, Kit })
            {
                var (version, entries) = (actor.Agent.Execution.Version, Ledger.Count);
                foreach (var token in over)
                {
                    if (actor.TryFinish(token) || actor.TryFail(token, "again") || actor.TryApprove(token)) throw new InvalidOperationException("Encore: an old token worked");
                    Refused += 3;
                }
                if (actor.Agent.Execution.Version != version || Ledger.Count != entries) throw new InvalidOperationException("Encore: an old token changed something");
            }
        }

        public void CountIn()
        {
            Dee = new NpcDriver(new NpcAgent("dee", new[] { new Need("tired", Rise: 5) }, board: Board,
                preferences: new Dictionary<string, int> { ["band"] = 15 }), this);
            Kit = new NpcDriver(new NpcAgent("kit", board: Board), this);
        }

        public void Next(int beat)
        {
            Beat = beat;
            Dee.Agent.AdvanceTo(beat);
            Kit.Agent.AdvanceTo(beat);
            TryOldTokens();
            if (beat == 2)
            {
                (silent, dropout) = (true, ++LastEvent);
                if (SeesSinger) Dee.Agent.Observe(new Npc.Memory.Experience(dropout, beat, "singer", "silent", 60, Perception: Npc.Memory.PerceptionType.Witness));
            }
            if (beat == 5 || beat == 13) fill = beat;
            if (beat == 8 || beat == 15) harmony = beat;
            if (KitMisses && harmony == 8 && Kit.Agent.Execution.Current is { Remaining: 0 }) Kit.TryFail(Kit.Agent.CurrentToken, "missed");
            if (StickBreaks && Dee.Agent.Execution.Current is { ActionId: "fast", Remaining: 0 })
            {
                StickBreaks = false;
                // If the fast fill was taken from her by now, a broken stick is no failure: no effect, no lesson, and the fill is free at once.
                bool stands = beat != FastBannedAt && beat != FastGoneAt;
                if (Dee.TryFail(Dee.Agent.CurrentToken, "broke") != stands || Dee.Agent.Lessons.Sum(l => l.Level) != (stands ? -20 : 0) ||
                    Dee.Agent.CurrentToken != Guid.Empty || Board.OwnerOf("fill:" + fill) != null) throw new InvalidOperationException("Encore: wrong end of the broken fill");
            }
            Dee.Step(beat);
            Kit.Step(beat);
            Track();
            TryOldTokens();
        }

        public IReadOnlyList<Opportunity> Options(NpcAgent npc)
        {
            Opportunity Part(string id, string target, string goal, int beats, Func<NpcInput, bool> open, int score, string? teaches = null) =>
                new Opportunity(id, target, new Goal(goal, 0), i => open(i) ? Evaluation.Allow(score, "open") : Evaluation.Block("closed"),
                    new ActionPolicy(beats, Cooldown: 0) { Teaches = teaches });
            string line = "harmony:" + harmony;
            if (npc.Id == "kit") return new[] { Part("harmony", line, "help", 2, i => harmony > 0 && i.RequestedId == "harmony", 20) };

            var finale = new Goal("solo", 0) { Aim = new Aim(new[] { new FactRange("solo") }) };
            var parts = new List<Opportunity> {
                Part("groove", "drums", "song", 1, _ => true, 15),
                Part("tune", "strings", "solo", 1, _ => true, 50)
                    with { Goal = finale, Step = new PlanStep(Array.Empty<FactRange>(), new[] { new FactChange("tuned", 1) }) },
                Part("solo", "spotlight", "solo", 2, _ => true, 50)
                    with { Goal = finale, Step = new PlanStep(new[] { new FactRange("tuned") }, new[] { new FactChange("solo", 1) }) },
                Part("fast", "fill:" + fill, "song", 1, _ => fill > 0, 45, "fill:fast"),
                Part("simple", "fill:" + fill, "song", 1, _ => fill > 0, 40, "fill:simple"),
                Part("ask-kit", "kit", "song", 1, _ => harmony > 0 && Board.OwnerOf(line) == null, 45)
                    with { Partner = "kit", Asks = new Errand(Kit.Agent, "harmony", line) },
                Part("harmony", line, "song", 2, _ => harmony > 0, 30),
                Part("breath", "stool", "song", 1, _ => true, 10) with { Policy = new ActionPolicy(1, Cooldown: 0) { Serves = new Relief("tired", 80) } }
            };
            if (dropout > 0) parts.Add(Part("cover", "microphone", "band", 1, _ => silent, 0) with { Incident = new Incident(dropout, Within: 4) });
            if (Beat == FastGoneAt) parts.RemoveAll(p => p.Id == "fast");
            return parts;
        }

        public IReadOnlyDictionary<string, int>? Facts(NpcAgent npc) => new Dictionary<string, int> { ["tuned"] = tuned, ["solo"] = solo };

        public bool Allows(NpcAgent npc, Activity job) => job.ActionId switch
        {
            "solo" => tuned > 0, "cover" => silent && !CoverMuted, "fast" => fill > 0 && Beat != FastBannedAt, "simple" => fill > 0, "harmony" => harmony > 0, _ => true
        };

        public int Apply(NpcAgent npc, Deed deed)
        {
            bool done = deed.Status == EndStatus.Completed;
            if (!over.Add(running[npc.Id])) throw new InvalidOperationException("Encore: two effects for one token");
            Finished++;
            if (deed.ActionId != "groove") Ledger.Add(Beat + ":" + (npc.Id == "kit" ? "kit." : "") + (done ? deed.ActionId : deed.Reason));
            if (deed.RequesterId == "dee") Dee.Agent.ObserveDeed(++LastEvent, deed, 60);
            if (!done) return deed.ActionId == "fast" ? -80 : 0;
            switch (deed.ActionId)
            {
                case "tune": tuned = 1; break;
                case "solo": solo = 1; Points += 5; break;
                case "cover": silent = false; Points++; break;
                case "harmony": harmony = 0; Points += 2; break;
                case "fast": case "simple":
                    fill = 0;
                    bool hit = OffsetMs <= (deed.ActionId == "fast" ? 60 : 120);
                    if (hit) Points += deed.ActionId == "fast" ? 3 : 1;
                    return hit ? 60 : -80;
            }
            return 0;
        }

        public void Reload()
        {
            Board = new WorkBoard();
            foreach (var old in new[] { Dee, Kit })
            {
                var token = old.Agent.CurrentToken;
                var saved = PortSave.RoundTrip(old.Agent.Capture("rhythm"));
                old.Agent.Dispose();
                var next = new NpcDriver(NpcAgent.Restore("rhythm", old.Agent.Id, saved, Board), this);
                if (old.TryFinish(token) || next.TryFinish(token)) throw new InvalidOperationException("Encore: callback from before the load");
                if (old == Dee) Dee = next; else Kit = next;
            }
            Track();
        }
    }

    private static (string Ledger, string State, int Points, int Finished) Run(Action<Stage> change, bool reload, out int refused)
    {
        var stage = new Stage();
        change(stage);
        stage.CountIn();
        for (int beat = 0; beat <= 18; beat++)
        {
            stage.Next(beat);
            if (reload) stage.Reload();
        }
        string Mind(NpcAgent n) => n.Execution.Version + " " + n.Execution.Current + " " + n.Execution.Last + " " +
            string.Join(",", n.Needs.Select(x => x.Id + x.Level)) + " " + string.Join(",", n.Lessons) + " " +
            string.Join(",", n.Bonds.Select(b => b.PartnerId + b.LastDeed + "/" + b.Open.Count)) + " " + n.Trust.Get("kit");
        var state = Mind(stage.Dee.Agent) + " | " + Mind(stage.Kit.Agent) + " | events=" + stage.LastEvent;
        stage.Dee.Agent.Dispose();
        stage.Kit.Agent.Dispose();
        refused = stage.Refused;
        return (string.Join(" ", stage.Ledger), state, stage.Points, stage.Finished);
    }

    public static void Verify()
    {
        void Check(string what, Action<Stage> change, string ledger, int points)
        {
            var run = Run(change, false, out int refused);
            if (run.Ledger != ledger || run.Points != points) throw new InvalidOperationException("Encore: " + what + ": " + run);
            if (Run(change, false, out _) != run || Run(change, true, out _) != run) throw new InvalidOperationException("Encore: loading or repeating changed " + what + ": " + run);
            Console.WriteLine("DRIVER_PASS Rhythm " + what + " [" + run.Ledger + "] points=" + run.Points +
                " finished=" + run.Finished + " old_tokens_refused=" + refused + " restored=continuous");
        }
        const string start = "1:tune 3:cover 4:solo 6:fast 9:ask-kit", alone = "1:tune 3:solo 6:fast 9:ask-kit";
        const string middle = " 11:breath 11:kit.harmony", end = " 16:ask-kit 18:kit.harmony";
        Check("on_time", _ => { }, start + middle + " 14:fast" + end, 16);
        Check("late", s => s.OffsetMs = 90, start + middle + " 14:simple" + end, 11);
        Check("kit_missed", s => s.KitMisses = true, start + " 11:kit.missed 11:breath 13:harmony 14:fast 17:harmony", 16);
        Check("singer_unseen", s => s.SeesSinger = false, alone + middle + " 14:fast" + end, 15);
        Check("cover_muted", s => s.CoverMuted = true, alone + middle + " 14:fast" + end, 15);
        // The stick breaks in the fast fill. The simple one that follows goes well, so she repeats it; only a real failure also counts against the fast one.
        const string intro = "1:tune 3:cover 4:solo", saved = " 7:simple 9:ask-kit" + middle + " 14:simple" + end;
        Check("stick_breaks", s => s.StickBreaks = true, intro + " 6:broke" + saved, 12);
        Check("stick_breaks_when_banned", s => (s.StickBreaks, s.FastBannedAt) = (true, 6), intro + saved, 12);
        Check("stick_breaks_when_gone", s => (s.StickBreaks, s.FastGoneAt) = (true, 6), intro + saved, 12);
    }
}
