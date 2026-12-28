using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Npc.Autonomy;
using Npc.Decision;
using Npc.Execution;
using Npc.LocalLlm;
using Npc.Memory;

// One consumer, two builds. "check" starts the released and the candidate build as separate processes and lets them exchange files.
// Every expected refusal is listed, so a save that opens where it should not is a failure too.
return args switch
{
    ["write", var dir] => Saves.Write(dir),
    ["read", var from, var to] => Saves.Read(from, to),
    ["api", var file] => Api.Write(file),
    ["adapter"] => await Adapter.Run(),
    ["check", var released, var candidate, var work] => Exchange.Check(released, candidate, work),
    _ => throw new ArgumentException("Use: check <released SaveCompat.dll> <candidate SaveCompat.dll> <new folder>")
};

internal static class Saves
{
    private const string Game = "compat", Id = "mina";
    private static readonly JsonSerializerOptions Compact = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
    private static readonly JsonSerializerOptions Strict = new() { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };

    private static Opportunity Job(string id, string? target, int score, ActionPolicy policy) =>
        new(id, target, new Goal("shift", 0), _ => Evaluation.Allow(score, "open"), policy);

    private static ActionPolicy Policy(bool consent = false) => new(Duration: 3, Cooldown: 6, MaxRetries: 2, RetryDelay: 2, NeedsConsent: consent);

    private static NpcAgent Fresh()
    {
        var npc = new NpcAgent(Id, preferences: new Dictionary<string, int> { ["tidy"] = 5 });
        Must(npc.Remember("jun:help", new Experience(1, 0, "jun", "help", 60, TargetId: Id), 12, new EmotionChange("thanks", 30, 1)));
        Must(npc.TryMarkMentioned("jun:help", 1));
        Must(npc.Observe(new Experience(2, 0, "guest", "spill", 40), -5));
        Must(npc.Learn(3, "floor", 15, 50));
        return npc;
    }

    private static void Start(NpcAgent npc, Opportunity job) => Must(npc.TryStart(npc.Decide([job]), _ => true));

    private static NpcAgent In(string state, Func<ActionPolicy, ActionPolicy> change)
    {
        var npc = Fresh();
        if (state == "memory") return npc;
        if (state == "pending")
        {
            npc.Decide([Job("mop", "floor", 10, Policy())], request: "mop", requester: "jun");
            return npc;
        }
        Start(npc, Job("mop", "floor", 10, change(Policy(state == "consent"))));
        npc.AdvanceTo(1);
        switch (state)
        {
            case "paused": Must(npc.TryPause(npc.CurrentToken)); break;
            case "both":
                Must(npc.TryPause(npc.CurrentToken));
                Start(npc, Job("serve", "table", 10, change(Policy())));
                break;
            case "retry": Must(npc.TryFail(npc.CurrentToken, "slipped")); break;
            case "cooldown": npc.AdvanceTo(3); Must(npc.TryComplete(npc.CurrentToken, _ => true)); break;
        }
        return npc;
    }

    private static readonly string[] Work = ["running", "paused", "both", "retry", "consent"];

    private static IEnumerable<(string Name, NpcAgent Npc)> All()
    {
        yield return ("base-empty", new NpcAgent(Id));
        foreach (var state in new[] { "memory", "pending", "cooldown" }.Concat(Work)) yield return ("base-" + state, In(state, p => p));
#if CANDIDATE
        foreach (var state in Work) yield return ("new-serves-" + state, In(state, p => p with { Serves = new Relief("rest", 30) }));
        yield return ("new-teaches", In("running", p => p with { Teaches = "floor" }));

        var lesson = In("running", p => p with { Teaches = "floor" });
        lesson.AdvanceTo(3);
        Must(lesson.TryComplete(lesson.CurrentToken, _ => true) && lesson.LearnFrom(lesson.LastDeed!, -60));
        yield return ("new-lesson", lesson);

        yield return ("new-need", new NpcAgent(Id, [new Need("rest", Level: 40, Rise: 1, Every: 4)]));

        var bond = Fresh();
        using (var other = new NpcAgent("jun"))
        {
            Must(other.TryStart(other.Decide([Job("errand", null, 10, Policy())], request: "errand", requester: Id), _ => true) && other.TryCancel(other.CurrentToken));
            Must(bond.ObserveDeed(4, other.LastDeed!, 30) == DeedEffect.Broken);
        }
        yield return ("new-bond", bond);

        var incident = Fresh();
        Must(incident.Observe(new Experience(4, 0, "guest", "crash", 70)));
        Start(incident, Job("mop", "floor", 10, Policy()) with { Incident = new Incident(4, Within: 20) });
        yield return ("new-incident", incident);
#endif
    }

    public static int Write(string dir)
    {
        Loaded();
        Must(!Directory.Exists(dir));
        Directory.CreateDirectory(dir);
        foreach (var (name, npc) in All())
        {
            using (npc)
            {
                var saved = npc.Capture(Game);
                Save(dir, name, saved);
#if CANDIDATE
                Must(saved.FindV100Losses().Count == 0 == name.StartsWith("base-", StringComparison.Ordinal));
                // Source builds before 1.0.1, a2bf6e5 included, wrote exactly this under number 2. Recreated here, not taken from such a build.
                if (name.StartsWith("new-serves-", StringComparison.Ordinal)) Save(dir, name.Replace("new-", "legacy-"), saved with { Version = 2 });
#endif
                var end = Finish(npc);
                foreach (var path in Directory.GetFiles(dir, "*.json").Where(p => !File.Exists(p + ".end"))) File.WriteAllText(path + ".end", end);
            }
        }
        return 0;
    }

    private static void Save(string dir, string name, AgentSnapshot saved)
    {
        File.WriteAllText(Path.Combine(dir, name + ".full.json"), JsonSerializer.Serialize(saved));
        File.WriteAllText(Path.Combine(dir, name + ".short.json"), JsonSerializer.Serialize(saved, Compact));
    }

    /// <summary>Opens every save twice, writes it again in the same shape, then lives on and compares with what its writer did next.</summary>
    public static int Read(string from, string to)
    {
        Loaded();
        Must(!Directory.Exists(to));
        Directory.CreateDirectory(to);
        var results = new List<string>();
        foreach (var path in Directory.GetFiles(from, "*.json").OrderBy(p => p, StringComparer.Ordinal))
        {
            string name = Path.GetFileName(path), text = File.ReadAllText(path), end = File.ReadAllText(path + ".end");
            string Try(JsonSerializerOptions? options, bool keep)
            {
                NpcAgent npc;
                try { npc = NpcAgent.Restore(Game, Id, JsonSerializer.Deserialize<AgentSnapshot>(text, options)!, new WorkBoard()); }
                catch (Exception error) when (error is InvalidDataException or JsonException) { return "refused:" + error.GetType().Name; }
                using (npc)
                {
                    var again = JsonSerializer.Serialize(npc.Capture(Game), name.EndsWith(".short.json", StringComparison.Ordinal) ? Compact : null);
                    if (keep)
                    {
                        File.WriteAllText(Path.Combine(to, name), again);
                        File.WriteAllText(Path.Combine(to, name + ".end"), end);
                    }
                    var lived = Finish(npc);
                    // The modules order dictionary keys differently in every process, so contents are compared and not text.
                    return lived != end ? "WRONG:" + lived : JsonNode.DeepEquals(JsonNode.Parse(again), JsonNode.Parse(text)) ? "same" : "ok";
                }
            }
            results.Add($"{name}\t{Try(null, true)}\t{Try(Strict, false)}");
        }
        Must(results.Count != 0);
        File.WriteAllLines(Path.Combine(to, "results.txt"), results);
        return 0;
    }

    // The game counts each effect once. Everything a player could notice afterwards is in the text.
    private static string Finish(NpcAgent npc)
    {
        var effects = new List<string>();
        var pending = npc.Execution.Pending;
        for (int i = 0; npc.Execution.Current != null || npc.Execution.Suspended != null; i++)
        {
            Must(i < 60);
            if (npc.Execution.Current is not { } job) { Must(npc.TryResume(npc.SuspendedToken, _ => true)); continue; }
            if (job.Phase == ActionPhase.AwaitingConsent) Must(npc.TryApprove(npc.CurrentToken, _ => true));
            else if (job.Phase == ActionPhase.RetryWait && job.RetryIn == 0) Must(npc.TryRetry(npc.CurrentToken, _ => true));
            else if (job.Phase == ActionPhase.RetryWait || job.Remaining > 0) npc.AdvanceTo(npc.Tick + 1);
            else
            {
                var token = npc.CurrentToken;
                Must(npc.TryComplete(token, _ => true) && !npc.TryComplete(token, _ => true));
                effects.Add($"{job.ActionId}@{npc.Tick}:{job.Order}");
            }
        }
        var choices = new[] { Job("mop", "floor", 10, Policy()) with { ExperienceKey = "floor" }, Job("idle", null, 5, Policy()) };
        var next = new List<string>();
        for (int day = 0; day < 4; day++)
        {
            var plan = npc.Decide(choices);
            next.Add(plan.Selected?.Id + "=" + string.Join("/", plan.Decision.Trace.Select(t => t.Evaluation.Score)));
            npc.AdvanceTo(npc.Tick + 2);
        }
        return $"effects=[{string.Join(" ", effects)}] pending=[{pending}] last=[{npc.Execution.Last}] version={npc.Execution.Version} tick={npc.Tick} " +
            $"trust={npc.Trust.Get("jun")}/{npc.Trust.Get("guest")} thanks={npc.Emotions.Get("jun", "thanks")} journal={npc.Journal.History.Count}/{npc.Journal.LastId} " +
            $"spoke={npc.LastSpokeAt} remembered=[{string.Join(" ", npc.Recollections.Select(r => r.Key + ":" + r.Value.Count + ":" + r.Value.MentionedAt))}] " +
            $"tidy={npc.PreferenceFor("tidy")} next=[{string.Join(" ", next)}]";
    }

    private static void Loaded()
    {
        var path = typeof(NpcAgent).Assembly.Location;
        Console.WriteLine("LOADED " + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))) + " " + path);
    }

    private static void Must(bool ok) { if (!ok) throw new Exception("Unexpected result while preparing or resuming a save."); }
}

internal static class Api
{
    // Public surface as text. A build compiled against the old lines keeps working only if every one of them is still there.
    public static int Write(string file)
    {
        var lines = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var assembly in new[] { typeof(NpcAgent), typeof(Decider), typeof(ActionRunner), typeof(MemoryJournal),
            typeof(Npc.Relationship.TrustMap), typeof(Npc.Emotion.EmotionState), typeof(LlamaCppModel) }.Select(t => t.Assembly).Distinct())
        foreach (var type in assembly.GetExportedTypes())
        {
            var kind = type.IsInterface ? "interface" : "type";
            lines.Add($"{kind} {type} : {type.BaseType}");
            foreach (var parent in type.GetInterfaces().Where(i => i.IsPublic)) lines.Add($"{kind} {type} implements {parent}");
            foreach (var member in type.GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
                lines.Add($"{kind} {type} {member.MemberType} {member}" + (member is FieldInfo { IsLiteral: true } value ? " = " + value.GetRawConstantValue() : ""));
        }
        File.WriteAllLines(file, lines);
        return 0;
    }
}

internal static class Adapter
{
    // No server is running, so the optional client must report that and the character must stay silent.
    public static async Task<int> Run()
    {
        var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        int port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        using var npc = new NpcAgent("mina");
        using var model = new LlamaCppModel(port);
        var chat = new Conversation(npc.Id, "guest");
        chat.Hear("guest", "안녕하세요?");
        var scene = new SpeechScene(new SpeechProfile("미나", "차분함", "존댓말"), "guest", "손님", "가게 안");
        var turn = npc.TryBeginSpeech(chat, scene, new DialogueService(model)) ?? throw new Exception("The adapter was never asked.");
        await turn.Ready;
        bool shown = npc.TryPresentSpeech(turn, chat, scene, out _);
        Console.WriteLine($"ADAPTER source={turn.Source} shown={shown} core={typeof(NpcAgent).Assembly.GetName().Version} adapter={typeof(LlamaCppModel).Assembly.GetName().Version}");
        return !shown && turn.Source is DialogueSource.Unavailable or DialogueSource.Timeout ? 0 : 1;
    }
}

internal static class Exchange
{
    // Npc.Autonomy.dll inside the published v1.0.0 ZIP.
    private const string Portable = "AA64018591AC860D52BC124DA368F2A296C062B43E55A1FB22567456BC7FB222";
    private const string Modular = "6714AEBFC84A7CEC4A6277856CDBAD830582C2BD8E1B547BF6FD6BBE29310495";

    public static int Check(string released, string candidate, string work)
    {
        (released, candidate, work) = (Path.GetFullPath(released), Path.GetFullPath(candidate), Path.GetFullPath(work));
        if (Directory.Exists(work)) throw new ArgumentException("Pass a folder that does not exist yet.");
        Directory.CreateDirectory(work);
        string At(string name) => Path.Combine(work, name);
        string Hash(string app) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(app)!, "Npc.Autonomy.dll"))));
        string oldHash = Hash(released), newHash = Hash(candidate);
        string flavor = oldHash == Portable ? "portable" : oldHash == Modular ? "modular" : throw new Exception("Not the published v1.0.0 DLL: " + oldHash);
        if (newHash == oldHash) throw new Exception("Both sides use the same DLL.");

        string Run(string app, params string[] arguments)
        {
            var info = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
            foreach (var argument in arguments.Prepend(app)) info.ArgumentList.Add(argument);
            using var process = Process.Start(info)!;
            var error = process.StandardError.ReadToEndAsync();
            var output = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            if (process.ExitCode != 0) throw new Exception($"{string.Join(" ", arguments)} failed with {process.ExitCode}: {output}{error.Result}");
            if (arguments[0] is "read" or "write" && !output.Contains("LOADED " + Hash(app))) throw new Exception("Another DLL was loaded: " + output);
            return output.Trim();
        }

        int opened = 0, refused = 0;
        // expect gives the wanted result for the default reader and for one that rejects unknown fields.
        void Read(string app, string from, string to, Func<string, (string Loose, string Strict)> expect)
        {
            Run(app, "read", At(from), At(to));
            foreach (var row in File.ReadAllLines(Path.Combine(At(to), "results.txt")).Select(line => line.Split('\t')))
            {
                var want = expect(row[0]);
                foreach (var (got, wanted) in new[] { (row[1], want.Loose), (row[2], want.Strict) })
                {
                    if (got != wanted && !(got == "same" && wanted == "ok")) throw new Exception($"{to}: {row[0]} gave {got}, expected {wanted}");
                    if (got.StartsWith("refused:", StringComparison.Ordinal)) refused++; else opened++;
                }
            }
        }
        JsonNode Json(string folder, string name) => JsonNode.Parse(File.ReadAllText(Path.Combine(At(folder), name)))!;
        (string, string) Opens(string _) => ("ok", "ok");
        (string, string) Same(string _) => ("same", "same");
        const string Version = "refused:InvalidDataException", Field = "refused:JsonException";
        // Only the single DLL writes unused new fields as null, which a strict old reader does not know.
        bool nulls = flavor == "portable";
        (string, string) Down(string name) =>
            name.StartsWith("new-", StringComparison.Ordinal) ? (Version, Field) :
            name.StartsWith("legacy-", StringComparison.Ordinal) ? ("ok", Field) :
            ("ok", nulls && name.EndsWith(".full.json", StringComparison.Ordinal) ? Field : "ok");

        Run(released, "write", At("old"));
        Run(candidate, "write", At("new"));
        Read(released, "old", "old-in-old", Same);
        Read(candidate, "new", "new-in-new", name => name.StartsWith("legacy-", StringComparison.Ordinal) ? Opens(name) : Same(name));
        Read(candidate, "old", "old-in-new", Opens);
        Read(released, "new", "new-in-old", Down);
        // What each side saved again after opening the other's file goes back once more.
        Read(released, "old-in-new", "old-in-new-in-old", Down);
        Read(candidate, "new-in-old", "new-in-old-in-new", Opens);

        int legacy = 0;
        foreach (var path in Directory.GetFiles(At("new"), "legacy-*.json"))
        {
            var name = Path.GetFileName(path);
            bool Serves(string folder) => Json(folder, name).ToJsonString().Contains("\"Serves\":{");
            // This is the silent loss itself, reproduced with the published DLL, and the number that now prevents it.
            if (!Serves("new") || Serves("new-in-old") || !Serves("new-in-new") || (int)Json("new-in-new", name)["Version"]! != 3)
                throw new Exception("Legacy work was not handled as documented: " + name);
            legacy++;
        }
        if (legacy == 0 || refused == 0) throw new Exception("A case is missing.");

        // A game compiled against v1.0.0 keeps running when only the DLLs are replaced.
        string reused = At("reused");
        void Copy(string source, string pattern, bool overwrite)
        {
            Directory.CreateDirectory(reused);
            foreach (var file in Directory.GetFiles(Path.GetDirectoryName(source)!, pattern)) File.Copy(file, Path.Combine(reused, Path.GetFileName(file)), overwrite);
        }
        Copy(released, "*", false);
        foreach (var file in Directory.GetFiles(Path.GetDirectoryName(candidate)!, "Npc.*.dll").Where(f => Path.GetFileName(f) != "Npc.LocalLlm.dll"))
            File.Copy(file, Path.Combine(reused, Path.GetFileName(file)), true);
        var app = Path.Combine(reused, Path.GetFileName(released));
        Run(app, "write", At("reused-saves"));
        Read(app, "old", "old-in-reused", Opens);
        Read(released, "reused-saves", "reused-in-old", Down);
        Console.WriteLine("old adapter, new core  " + Run(app, "adapter"));
        Copy(candidate, "Npc.LocalLlm.dll", true);
        Console.WriteLine("old game, both new     " + Run(app, "adapter"));
        Console.WriteLine("both new, recompiled   " + Run(candidate, "adapter"));

        Run(released, "api", At("api-old.txt"));
        Run(candidate, "api", At("api-new.txt"));
        var (before, after) = (File.ReadAllLines(At("api-old.txt")).ToHashSet(), File.ReadAllLines(At("api-new.txt")).ToHashSet());
        var removed = before.Except(after).ToArray();
        // A member added to an existing interface breaks every game that implements it.
        var interfaces = before.Where(l => l.StartsWith("interface ", StringComparison.Ordinal)).Select(l => l.Split(' ')[1]).ToHashSet();
        var demanded = after.Except(before).Where(l => l.StartsWith("interface ", StringComparison.Ordinal) && interfaces.Contains(l.Split(' ')[1])).ToArray();
        if (removed.Length + demanded.Length != 0) throw new Exception("Public API changed:\n" + string.Join("\n", removed.Concat(demanded)));

        Console.WriteLine($"RELEASED_SAVE_PASS flavor={flavor} opened={opened} refused={refused} legacy_loss_shown={legacy} api_kept={before.Count} api_added={after.Count - before.Count}");
        Console.WriteLine($"released={oldHash}\ncandidate={newHash}\nwork={work}");
        return 0;
    }
}
