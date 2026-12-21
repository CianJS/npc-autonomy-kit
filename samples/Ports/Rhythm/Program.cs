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
    }
}
