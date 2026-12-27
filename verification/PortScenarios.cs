using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Npc.Autonomy;
using Npc.Decision;
using Npc.Execution;
using Npc.Memory;

// These checks run in an empty game project with the shipped DLLs only.
public static class PortScenarios
{
    public static void Verify(string game, Func<int, Opportunity[]> duties)
    {
        Save(game, duties);
        Goals(game, duties);
        Sharing(game, duties);
        Cooperation(game, duties);
        Perspectives(game, duties(0)[0]);
        Conversation(game, duties(0)[0]);
        GeneratedConversation(game, duties(0)[0]);
        ScheduledSpeech(game, duties(0)[0]);
        SharedPlans(game, duties(0)[0]);
        OwnPlans(game, duties(0)[0]);
        Audience(game, duties(0));
        Offscreen(game, duties);
#if NET && !GODOT && !UNITY_5_3_OR_NEWER
        LoadedLibraries(game);
#endif
    }

#if NET && !GODOT && !UNITY_5_3_OR_NEWER
    // Runs last, so every library the game used is loaded. Engines load DLLs their own way and skip this.
    private static void LoadedLibraries(string game)
    {
        var loaded = AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => a.GetName().Name!.StartsWith("Npc.", StringComparison.Ordinal))
            .Select(a => a.Location).OrderBy(p => p, StringComparer.Ordinal).ToArray();
        var shipped = Directory.GetFiles(AppContext.BaseDirectory, "Npc.*.dll").OrderBy(p => p, StringComparer.Ordinal);
        if (loaded.Length == 0 || !loaded.SequenceEqual(shipped))
            throw new Exception("Loaded libraries are not the ones in the output folder: " + string.Join(", ", loaded));
        foreach (var path in loaded)
            Console.WriteLine($"LOADED_DLL {game} {Path.GetFileName(path)} " +
                Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant());
        Console.WriteLine($"LOADED_PASS {game} count={loaded.Length} dir={AppContext.BaseDirectory}");
    }
#endif

    // This deterministic model checks the portable host contract, not the quality of live generation.
#nullable enable
    private sealed class ProbeModel : IDialogueModel
    {
        public int Calls { get; private set; }
        public DialoguePrompt? Last { get; private set; }
        public Task<string?> GenerateAsync(DialoguePrompt prompt, CancellationToken token)
        {
            const string opening = "곧 갈게요!";
            Calls++;
            Last = prompt;
            return Task.FromResult<string?>(!prompt.IsAutomatic ? "기억나요." :
                prompt.Messages![1].Content == opening ? "기다릴게요." : opening);
        }
    }

    private static void SharedPlans(string game, Opportunity task)
    {
        var agenda = new SharedAgenda();
        if (!agenda.TryInvite(1, task.Id, "friend", 2, 9, "player", "other") ||
            agenda.FindConflict("player", 5, 12) != null || !agenda.TryRespond(1, "player", true) ||
            !agenda.TryRespond(1, "other", false) || agenda.FindConflict("player", 5, 12)?.Id != 1 ||
            !agenda.TryRequestChange(1, "player") ||
            agenda.TryInvite(2, "alternative", "player", 5, 12, "other"))
            throw new Exception("Consent or conflict was not preserved");
        var save = PortSave.RoundTrip(agenda.Capture());
        foreach (bool keep in new[] { true, false })
        {
            var copy = SharedAgenda.Restore(save);
            copy.AdvanceTo(2);
            bool Present(SharedActivity a) => a.ActionId == task.Id && a.Includes("player") && !a.Includes("other");
            if (copy.TryRequestChange(1, "player") || copy.TryComplete(1, Present) ||
                !copy.TryReconfirm(1, "player", keep) || copy.TryReconfirm(1, "player", !keep) ||
                (copy.FindConflict("player", 5, 12) != null) != keep ||
                copy.TryComplete(1, Present) != keep || copy.TryComplete(1, Present))
                throw new Exception("Invalid shared completion or repeated reminder");
        }
        Console.WriteLine($"AGENDA_PASS {game} activity={task.Id} keep=1 change=0 reminders=1");
    }

    private static void OwnPlans(string game, Opportunity task)
    {
        var agenda = new SharedAgenda();
        if (!agenda.TryPlan(1, task.Id, "friend", 2, 9) || !agenda.TryMarkInsisted(1, "friend") ||
            !agenda.TryPlan(2, task.Id, "other", 2, 9) || !agenda.TryRequestJoin(1, "player") ||
            agenda.TryAnswerJoin(1, "player", "player", true) || agenda.FindConflict("player", 2, 9) != null)
            throw new Exception("Someone joined without the organizer");
        var save = PortSave.RoundTrip(agenda.Capture());
        foreach (bool accept in new[] { true, false })
        {
            var copy = SharedAgenda.Restore(save);
            copy.AdvanceTo(2);
            if (copy.TryMarkInsisted(1, "friend") || !copy.TryAnswerJoin(1, "friend", "player", accept) ||
                !copy.TryComplete(1, a => a.ActionId == task.Id && a.Includes("player") == accept) ||
                !copy.TryComplete(2, a => a.Guests.Count == 0 && !a.Insisted))
                throw new Exception("An own plan changed after loading or needed guests");
        }
        Console.WriteLine($"OWN_PLAN_PASS {game} activity={task.Id} insisted=1 join=1 alone=1");
    }

    private static void Audience(string game, Opportunity[] duties)
    {
        var reaction = new[] { new Reaction("like", 0, true), new Reaction("dislike", 0, true) };
        using var worker = new NpcAgent("worker", preferences: new Dictionary<string, int> { ["like"] = 25 });
        using var guest = new NpcAgent("guest", preferences: new Dictionary<string, int> { ["dislike"] = 15 });
        using var quiet = new NpcAgent("quiet");
        using var away = new NpcAgent("away");
        using var audience = new ReactionScene(1);
        if (worker.Pursue(duties, _ => true).Step != PursuitStep.Started) throw new Exception("No work");
        var work = worker.CurrentToken;
        var incident = new Experience(1, 0, "player", duties[1].Id, 35, Perception: PerceptionType.Witness);
        foreach (var actor in new[] { guest, quiet, worker }) actor.Observe(incident);
        if (audience.Consider(guest, reaction)?.Id != "dislike" || audience.Consider(quiet, reaction) != null ||
            audience.Consider(away, reaction) != null || audience.Consider(worker, reaction)?.Id != "like" ||
            quiet.Journal.LastId != 1 || away.Journal.LastId != 0)
            throw new Exception("Reactions ignored presence or personal preferences");
        var first = audience.NextSpeaker(3) ?? throw new Exception("No speaker");
        if (first.Agent != worker) throw new Exception("Wrong speaker priority");
        var chat = new Npc.Autonomy.Conversation(worker.Id, "player");
        var scene = new SpeechScene(new SpeechProfile("봄", "침착함", "존댓말"), "player", "민호", game)
            { WhileWorking = true };
        var model = new ProbeModel();
        var turn = audience.TryBeginSpeech(3, first, chat, scene, new DialogueService(model))
            ?? throw new Exception("Working NPC could not speak");
        turn.Ready.GetAwaiter().GetResult();
        if (!worker.TryPresentSpeech(turn, chat, scene, out _) || audience.NextSpeaker(30) != null ||
            model.Calls != 1 || worker.CurrentToken != work || worker.Tick != 0)
            throw new Exception("Speech cost or action continuity changed");
        worker.AdvanceTo(3);
        if (!worker.TryComplete(work, a => a.ActionId == duties[0].Id)) throw new Exception("Worker lost task");
        Console.WriteLine($"REACTION_PASS {game} opinions=2 silent=1 absent=1 model_calls=1 work=1");
    }

    private static void Offscreen(string game, Func<int, Opportunity[]> duties)
    {
        var queue = new WakeSchedule();
        using var before = new NpcAgent("helper");
        var calm = duties(0);
        var busy = duties(100);
        before.Pursue(calm, _ => true);
        queue.Schedule(before.Id, 3);
        queue.Schedule("visitor", 3);
        if (queue.AdvanceTo(30, 1, w =>
        {
            before.AdvanceTo(w.Tick);
            if (w.AgentId != before.Id || !before.TryComplete(before.CurrentToken, a => a.ActionId == calm[0].Id) ||
                before.Pursue(busy, _ => true).Step != PursuitStep.Started) throw new Exception("Missing transition");
            queue.Schedule(w.AgentId, w.Tick + 1);
        }) != 1 || queue.Tick != 3) throw new Exception("Catch-up exceeded its budget");
        using var after = NpcAgent.Restore(game, before.Id, PortSave.RoundTrip(before.Capture(game)));
        var resumed = WakeSchedule.Restore(PortSave.RoundTrip(queue.Capture()));
        var calls = new List<string>();
        resumed.AdvanceTo(30, 2, w =>
        {
            calls.Add(w.AgentId);
            if (w.AgentId != after.Id) return;
            after.AdvanceTo(w.Tick);
            if (after.TryComplete(before.CurrentToken, _ => true) ||
                !after.TryComplete(after.CurrentToken, a => a.ActionId == busy[1].Id))
                throw new Exception("Offscreen activity was lost or replayed");
        });
        if (resumed.Count != 0 || resumed.Tick != 30 || !calls.SequenceEqual(new[] { "visitor", "helper" }))
            throw new Exception("Lost a pending alarm or changed its order");
        Console.WriteLine($"WAKE_PASS {game} {calm[0].Id} -> {busy[1].Id} ticks=30 callbacks=3 effects=2");
    }

    private static void GeneratedConversation(string game, Opportunity task)
    {
        var model = new ProbeModel();
        var service = new DialogueService(model);
        using var npc = new NpcAgent(game + ".worker");
        using var friend = new NpcAgent(game + ".friend");
        var person = new SpeechProfile("연우", "꼼꼼함", "존댓말");
        var scene = new SpeechScene(person, "player", "주인", game);
        npc.Remember("internal", new Experience(1, 0, "player", task.Id, 50, TargetId: npc.Id),
            15, new EmotionChange("고마움", 60, 1));
        var chat = new Npc.Autonomy.Conversation(npc.Id, "player");
        chat.Hear("player", "기억나요?");
        var turn = npc.TryBeginSpeech(chat, scene, service, e => e.Kind)
            ?? throw new Exception("Player conversation did not start");
        turn.Ready.GetAwaiter().GetResult();
        var input = model.Last;
        if (input?.Messages == null || input.Choices.Count != 0 || input.IsAutomatic ||
            !input.Messages[0].Content.Contains(task.Id) || !input.Messages[0].Content.Contains("고마움") ||
            input.Messages[1].Content != "기억나요?" || !npc.TryPresentSpeech(turn, chat, scene, out var answer) ||
            answer?.Source != DialogueSource.Model) throw new Exception("Missing generated dialogue context");
        var saved = Npc.Autonomy.Conversation.Restore(npc.Id, "player", PortSave.RoundTrip(chat.Capture()));
        if (!saved.Lines.SequenceEqual(chat.Lines) || saved.AutomaticTurns != 1 ||
            npc.TryBeginSpeech(saved, scene, service) != null) throw new Exception("Lost conversation on load");
        var pair = new Npc.Autonomy.Conversation(friend.Id, npc.Id);
        var first = scene with { Listener = friend.Id, ListenerName = "동료" };
        var second = scene with { Listener = npc.Id, ListenerName = person.Name, Speaker = new SpeechProfile("동료", "다정함", "존댓말") };
        var start = npc.TryBeginSpeech(pair, first, service) ?? throw new Exception("Cannot initiate speech");
        start.Ready.GetAwaiter().GetResult();
        if (!npc.TryPresentSpeech(start, pair, first, out _)) throw new Exception("Opening was not presented");
        var reply = friend.TryBeginSpeech(pair, second, service) ?? throw new Exception("Missing second speaker");
        reply.Ready.GetAwaiter().GetResult();
        if (model.Last?.Messages?[1] != new SpeechMessage("user", pair.Lines[0].Text) ||
            friend.TryPresentSpeech(reply, pair, second with { CanTalk = false }, out _) ||
            pair.Lines.Count != 1) throw new Exception("Stale dialogue reached the host");
        var fresh = friend.TryBeginSpeech(pair, second, service) ?? throw new Exception("Cannot resume dialogue");
        fresh.Ready.GetAwaiter().GetResult();
        if (!friend.TryPresentSpeech(fresh, pair, second, out _) || pair.Lines[1].Speaker != friend.Id)
            throw new Exception("Wrong reply after resuming dialogue");
        Console.WriteLine($"CONVERSATION_PORT_PASS {game} player=1 npc=2 save=1 stale=0 model=probe");
    }

    // Numbers every generation, so a displayed line proves which prompt produced it.
    private sealed class QueueModel : IDialogueModel
    {
        private readonly List<DialoguePrompt> _prompts = new List<DialoguePrompt>();
        public DialoguePrompt[] Prompts { get { lock (_prompts) return _prompts.ToArray(); } }
        public static string Line(int call) => call + "번째 말이에요.";
        public Task<string?> GenerateAsync(DialoguePrompt prompt, CancellationToken token)
        {
            lock (_prompts)
            {
                _prompts.Add(prompt);
                return Task.FromResult<string?>(Line(_prompts.Count));
            }
        }
    }

    private static void ScheduledSpeech(string game, Opportunity task)
    {
        var model = new QueueModel();
        using var npc = new NpcAgent(game + ".speaker");
        using var queue = new SpeechScheduler(new DialogueService(model));
        var chat = new Npc.Autonomy.Conversation(npc.Id, "player");
        var scene = new SpeechScene(new SpeechProfile("봄", "침착함", "존댓말"), "player", "민호", game);
        Func<Experience, string?> describe = e => e.Kind;

        void Frames(Func<bool> done)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            for (queue.Pump(); !done(); queue.Pump())
            {
                if (clock.ElapsedMilliseconds > 10000) throw new TimeoutException("Scheduled speech did not finish");
                Thread.Sleep(1);
            }
        }
        void Predict(int call)
        {
            if (!queue.Prefetch(npc, chat, scene, describe: describe)) throw new Exception("Prediction was not queued");
            Frames(() => model.Prompts.Length == call);
        }
        SpeechTurn Ask()
        {
            var turn = queue.Request(npc, chat, scene, describe: describe) ?? throw new Exception("Speech was not queued");
            Frames(() => turn.Ready.IsCompleted);
            return turn;
        }
        void Show(SpeechTurn turn, int call)
        {
            if (!npc.TryPresentSpeech(turn, chat, scene, out var line) || line?.Text != QueueModel.Line(call) ||
                model.Prompts.Length != call || npc.TryPresentSpeech(turn, chat, scene, out _))
                throw new Exception("Expected exactly one display of generation " + call);
        }

        Predict(1);
        if (chat.Lines.Count != 0 || npc.LastSpokeAt != null) throw new Exception("A prediction was recorded as speech");
        Show(Ask(), 1);

        // A new experience makes the finished prediction obsolete.
        var kind = "missed-" + task.Id;
        chat.Hear("player", "무슨 일이에요?");
        Predict(2);
        npc.Observe(new Experience(1, 0, "player", kind, 50, TargetId: npc.Id));
        Show(Ask(), 3);
        if (model.Prompts[1].Messages![0].Content.Contains(kind) || !model.Prompts[2].Messages![0].Content.Contains(kind))
            throw new Exception("Regeneration did not use the new experience");

        // A finished answer is also rejected when the scene changes before display.
        chat.Hear("player", "지금은 어때요?");
        var old = Ask();
        scene = scene with { Situation = task.Id };
        if (npc.TryPresentSpeech(old, chat, scene, out _) || chat.Lines.Last().Speaker != "player")
            throw new Exception("A stale answer was displayed");
        Show(Ask(), 5);
        if (model.Prompts[4].Scene != task.Id || chat.Lines.Any(l => l.Text == QueueModel.Line(2) || l.Text == QueueModel.Line(4)))
            throw new Exception("Stale context survived");

        // All three wait before the first pump, in the opposite order of their priority.
        var arrivals = new[] { SpeechPriority.Background, SpeechPriority.Nearby, SpeechPriority.Player };
        var actors = arrivals.Select(p => new NpcAgent(game + "." + p)).ToArray();
        var chats = actors.Select(a => new Npc.Autonomy.Conversation(a.Id, "player")).ToArray();
        var scenes = arrivals.Select(p => scene with { Situation = p.ToString() }).ToArray();
        var turns = arrivals.Select((p, i) => queue.Request(actors[i], chats[i], scenes[i], p)
            ?? throw new Exception("Request was not queued")).ToArray();
        Frames(() => turns.All(t => t.Ready.IsCompleted));
        if (!model.Prompts.Skip(5).Select(p => p.Scene).SequenceEqual(new[] { "Player", "Nearby", "Background" }))
            throw new Exception("Queued speech ignored priority");
        for (int i = 0; i < turns.Length; i++)
        {
            if (!actors[i].TryPresentSpeech(turns[i], chats[i], scenes[i], out _)) throw new Exception("Queued speech was lost");
            actors[i].Dispose();
        }
        Console.WriteLine($"SCHEDULE_PORT_PASS {game} order=player,nearby,background prefetch=1 stale=0 generations=8 model=probe");
    }
#nullable restore

    private static void Save(string game, Func<int, Opportunity[]> duties)
    {
        var jobs = duties(100);
        var focus = jobs[1];
        var board = new WorkBoard();
        var actor = game + ".assistant";
        using var source = new NpcAgent(actor);
        source.Remember("help", new Experience(1, 0, "partner", focus.Id, 40, TargetId: actor),
            10, new EmotionChange("thanks", 20, 1));
        if (!source.TryStart(source.Decide(jobs, request: focus.Id), job => job.TargetId == focus.TargetId))
            throw new Exception("Request was not started");
        var data = PortSave.RoundTrip(source.Capture(game));
        var old = data.Execution.Current!;
        var moved = data.Execution with { Current = old with { TargetId = actor } };
        Reject(data with { Execution = moved });
        Reject(data with { Trust = new Npc.Relationship.TrustMap().Apply("stranger", 1, 10) });
        if (board.OwnerOf(focus.TargetId!) != null || board.OwnerOf(actor) != null)
            throw new Exception("Corrupt save reserved a target");

        using var restored = NpcAgent.Restore(game, actor, data, board);
        restored.AdvanceTo(1);
        if (restored.Trust.Get("partner") != 60 || restored.Emotions.Get("partner", "thanks") != 19 ||
            restored.TryComplete(source.CurrentToken, _ => true) ||
            !restored.TryComplete(restored.CurrentToken, a => a.TargetId == focus.TargetId) ||
            board.OwnerOf(focus.TargetId!) != null)
            throw new Exception("Lost state or duplicate effect after restore");
        Console.WriteLine($"SAVE_PASS {game} action={focus.Id} target={focus.TargetId}");

        void Reject(AgentSnapshot state)
        {
            try { NpcAgent.Restore(game, actor, state, board); }
            catch (InvalidDataException) { return; }
            throw new Exception("Corrupt save accepted");
        }
    }

    private static void Goals(string game, Func<int, Opportunity[]> duties)
    {
        var board = new WorkBoard();
        var calm = duties(0);
        var busy = duties(100);
        var original = calm[0];
        var urgent = busy[1];
        var actor = game + ".helper";
        using var lead = new NpcAgent(actor, board: board);
        if (lead.Pursue(calm, _ => true).Step != PursuitStep.Started ||
            lead.Execution.Current?.ActionId != original.Id) throw new Exception("Expected voluntary work");
        lead.AdvanceTo(1);
        var stale = lead.CurrentToken;
        if (lead.Pursue(calm, _ => true).Step != PursuitStep.Kept || stale != lead.CurrentToken ||
            lead.Execution.Pending != null) throw new Exception("Repeated work or phantom order");
        if (lead.Pursue(busy, _ => true).Step != PursuitStep.Interrupted ||
            lead.Execution.Current?.ActionId != urgent.Id || lead.Execution.Suspended?.Remaining != 2 ||
            board.OwnerOf(original.TargetId!) != null) throw new Exception("Failed to yield");
        var state = PortSave.RoundTrip(lead.Capture(game));
        lead.Dispose();
        using var next = NpcAgent.Restore(game, actor, state, board);
        next.AdvanceTo(2);
        if (!next.TryComplete(next.CurrentToken, a => a.TargetId == urgent.TargetId) ||
            next.Pursue(calm, _ => true).Step != PursuitStep.Resumed || next.Execution.Current?.Remaining != 2)
            throw new Exception("Did not resume at the interruption");
        next.AdvanceTo(4);
        var token = next.CurrentToken;
        if (next.TryComplete(stale, _ => true) || !next.TryComplete(token, a => a.TargetId == original.TargetId) ||
            next.TryComplete(token, _ => true)) throw new Exception("Wrong completion count");

        using var peer = new NpcAgent(game + ".peer", board: board);
        using (board.TryReserve(urgent.TargetId!, "player"))
        {
            if (peer.Pursue(busy, _ => true).Step != PursuitStep.Started ||
                peer.Execution.Current?.ActionId != original.Id) throw new Exception("Did not adapt to player");
        }
        if (peer.Pursue(new[] { urgent }, a => a.TargetId != original.TargetId).Step != PursuitStep.Started ||
            peer.Execution.Current?.ActionId != urgent.Id || board.OwnerOf(original.TargetId!) != null)
            throw new Exception("Missing job retained its claim");
        var active = peer.CurrentToken;
        peer.Stop("cutscene");
        peer.AdvanceTo(5);
        if (peer.TryComplete(active, _ => true) || board.OwnerOf(urgent.TargetId!) != null)
            throw new Exception("Script interruption applied an effect");
        var order = peer.Decide(busy, request: original.Id, requester: "player");
        if (peer.Pursue(busy, _ => true).Step != PursuitStep.Busy || !peer.TryStart(order, _ => true))
            throw new Exception("Overwrote pending player request");
        Console.WriteLine($"GOAL_PASS {game} {original.Id} -> {urgent.Id} -> {original.Id} effects=2");
    }

    private static void Sharing(string game, Func<int, Opportunity[]> duties)
    {
        var work = duties(0)[0];
        string Key(string partner) => work.Id + "/" + partner;
        Opportunity[] Roles(string partner, bool available) => new[]
        {
            work with { ExperienceKey = Key(partner) },
            new Opportunity("ask-" + work.Id, partner, new Goal("share", 0),
                _ => available ? Evaluation.Allow(34, "can assist") : Evaluation.Block("away"),
                new ActionPolicy(Duration: 1))
        };
        var crew = Roles("colleague", true);
        var ask = crew[1].Id;
        using var regular = new NpcAgent("regular");
        using var tired = new NpcAgent("tired");
        using var cautious = new NpcAgent("cautious", preferences: new Dictionary<string, int> { ["share"] = 35 });
        for (int shift = 0; shift < 3; shift++)
        {
            tired.AdvanceTo(shift * 4);
            var job = tired.Pursue(Roles("colleague", false), _ => true);
            if (job.Plan?.Selected?.Id != work.Id) throw new Exception("Expected independent work");
            var token = tired.CurrentToken;
            tired.AdvanceTo(shift * 4 + 3);
            if (!tired.TryComplete(token, a => a.TargetId == work.TargetId) ||
                !tired.Learn(shift + 1, Key("colleague"), -13, 100) || tired.Learn(shift + 1, Key("colleague"), -13, 100))
                throw new Exception("Invalid workload credit");
        }
        var snapshot = PortSave.RoundTrip(tired.Capture(game));
        using var loaded = NpcAgent.Restore(game, tired.Id, snapshot);
        foreach (var actor in new[] { regular, tired, loaded, cautious }) actor.AdvanceTo(16);
        if (regular.Trust.Get("colleague") != tired.Trust.Get("colleague") ||
            regular.Pursue(crew, _ => true).Plan?.Selected?.Id != work.Id ||
            cautious.Pursue(crew, _ => true).Plan?.Selected?.Id != ask ||
            loaded.Decide(Roles("relief", true)).Selected?.Id != work.Id)
            throw new Exception("Lost role or personality boundary");
        var live = tired.Pursue(crew, _ => true).Plan!;
        var saved = loaded.Pursue(crew, _ => true).Plan!;
        var evidence = saved.Scores[work.Id];
        if (live.Selected?.Id != ask || saved.Selected?.Id != ask || live.Scores[work.Id].Learned != evidence.Learned ||
            !evidence.ExperienceIds!.SequenceEqual(new long[] { 1, 2, 3 }) ||
            !live.Scores[work.Id].ExperienceIds!.SequenceEqual(evidence.ExperienceIds!))
            throw new Exception("Learning or evidence lost after load");
        loaded.AdvanceTo(17);
        if (!loaded.TryComplete(loaded.CurrentToken, a => a.TargetId == "colleague")) throw new Exception("No help");
        loaded.Learn(4, Key("colleague"), 50, 100);
        loaded.AdvanceTo(18);
        if (loaded.Pursue(crew, _ => true).Plan?.Selected?.Id != work.Id)
            throw new Exception("No recovery after a shared shift");
        using var rested = NpcAgent.Restore(game, tired.Id, snapshot);
        rested.AdvanceTo(120);
        if (rested.Pursue(crew, _ => true).Plan?.Selected?.Id != work.Id)
            throw new Exception("Temporary workload never faded");
        Console.WriteLine($"LEARNING_PASS {game} {work.Id} -> {ask} -> {work.Id} delta={evidence.Learned} proof=1,2,3");
    }

    private static void Cooperation(string game, Func<int, Opportunity[]> duties)
    {
        var jobs = duties(100);
        var task = jobs[0];
        var board = new WorkBoard();
        using var first = new NpcAgent("first", board: board);
        using var helper = new NpcAgent("second", board: board);
        using var backup = new NpcAgent("third", board: board);
        var ask = new Opportunity("ask-" + task.Id, helper.Id, new Goal("share", 0),
            _ => Evaluation.Allow(180, "overloaded"), new ActionPolicy(Duration: 1, Cooldown: 3));
        var options = new[] { task, ask };
        if (first.Pursue(options, _ => true).Plan?.Selected?.Id != ask.Id) throw new Exception("No request");
        var snapshot = PortSave.RoundTrip(first.Capture(game));
        first.Dispose();
        using var sender = NpcAgent.Restore(game, first.Id, snapshot, board);
        sender.AdvanceTo(1);
        helper.AdvanceTo(1);
        backup.AdvanceTo(1);
        Handoff Send(Guid token) => sender.Ask(token, ask.Id, helper, jobs, task.Id, task.TargetId, _ => true);
        var ticket = sender.CurrentToken;
        if (Send(first.CurrentToken).Delivered || Send(ticket).Status != HandoffStatus.Accepted ||
            Send(ticket).Delivered || helper.Execution.Current?.Order.RequesterId != sender.Id ||
            board.OwnerOf(task.TargetId!) != helper.Id) throw new Exception("Request was lost or repeated");
        if (sender.Pursue(options, _ => true).Step != PursuitStep.Idle ||
            backup.Pursue(duties(0), _ => true).Step != PursuitStep.Idle) throw new Exception("Duplicate assignment");
        var late = helper.CurrentToken;
        helper.Dispose();
        if (backup.Pursue(duties(0), _ => true).Plan?.Selected?.Id != task.Id)
            throw new Exception("Departure left work stranded");
        var owner = backup.CurrentToken;
        backup.AdvanceTo(4);
        if (helper.TryComplete(late, _ => true) || !backup.TryComplete(owner, a => a.TargetId == task.TargetId) ||
            backup.TryComplete(owner, _ => true) || board.OwnerOf(task.TargetId!) != null)
            throw new Exception("Effect count after handoff was not one");

        using var unwilling = new NpcAgent("fourth", board: board);
        var request = ask with { TargetId = unwilling.Id };
        var retry = new[] { task, request };
        var declined = new[] { task with { Evaluate = _ => Evaluation.Refuse("off duty") }, jobs[1] };
        sender.AdvanceTo(5);
        sender.Pursue(retry, _ => true);
        sender.AdvanceTo(6);
        unwilling.AdvanceTo(6);
        var no = sender.Ask(sender.CurrentToken, request.Id, unwilling, declined, task.Id, task.TargetId, _ => true);
        if (no.Status != HandoffStatus.Refused || !no.Delivered ||
            sender.Pursue(retry, _ => true).Plan?.Selected?.Id != task.Id ||
            unwilling.Pursue(declined, _ => true).Plan?.Selected?.Id != jobs[1].Id)
            throw new Exception("Refusal repeated or abandoned work");
        Console.WriteLine($"COOP_PASS {game} task={task.Id} effects=1 refusal=alternative replacement=third");
    }

    private static void Perspectives(string game, Opportunity task)
    {
        using var affected = new NpcAgent("direct");
        using var seen = new NpcAgent("witness");
        using var told = new NpcAgent("listener");
        using var absent = new NpcAgent("away");
        var kind = "missed-" + task.Id;
        var missed = new Experience(1, 0, "peer", kind, 60, TargetId: affected.Id);
        affected.Observe(missed, -20);
        seen.Observe(missed with { Perception = PerceptionType.Witness }, -12);
        told.Observe(missed with { Perception = PerceptionType.Hearsay }, -4);

        Plan Join(NpcAgent npc)
        {
            var pair = task with
            {
                Goal = new Goal("together", 0),
                Evaluate = _ => npc.Journal.Recall("peer", kind, perception: PerceptionType.Direct).Count != 0
                    ? Evaluation.Refuse("unresolved", "1") : Evaluation.Allow(npc.Trust.Get("peer"), "confidence")
            };
            return npc.Decide(new[] { pair, new Opportunity("solo", null, new Goal("alone", 0),
                _ => Evaluation.Allow(42, "independent")) });
        }
        var direct = Join(affected);
        var witness = Join(seen);
        var heard = Join(told);
        var unknown = Join(absent);
        if (direct.Scores.ContainsKey(task.Id) || direct.Selected?.Id != "solo" ||
            witness.Selected?.Id != "solo" || witness.Scores[task.Id].Rule != 38 ||
            heard.Selected?.Id != task.Id || heard.Scores[task.Id].Rule != 46 ||
            unknown.Selected?.Id != task.Id || unknown.Scores[task.Id].Rule != 50 || absent.Journal.LastId != 0)
            throw new Exception("Observer knowledge leaked or lost");
        var repair = new Experience(2, 1, "peer", "made-up", 40, TargetId: affected.Id);
        if (!affected.Observe(repair, 20, resolves: 1) || affected.Observe(repair, 20, resolves: 1))
            throw new Exception("Reconciliation was not applied once");
        using var saved = NpcAgent.Restore(game, affected.Id, PortSave.RoundTrip(affected.Capture(game)));
        if (saved.Journal.History.Single(row => row.Event.Id == 1).ResolvedBy != 2 ||
            Join(saved).Selected?.Id != task.Id || saved.Trust.Get("peer") != 50 ||
            Join(seen).Selected?.Id != "solo")
            throw new Exception("A resolved conflict still blocked work or changed an uninformed witness");
        Console.WriteLine($"PERSPECTIVE_PASS {game} incident={kind} recipients=3 absent=1 repaired=1");
    }

    private static void Conversation(string game, Opportunity task)
    {
        using var recipient = new NpcAgent("recipient");
        using var witness = new NpcAgent("witness");
        var gift = new Experience(1, 0, "partner", "gift-for-" + task.Id, 10, TargetId: recipient.Id);
        recipient.Remember("gift", gift);
        witness.Remember("gift", gift with { Perception = PerceptionType.Witness });
        for (int i = 1; i <= 72; i++)
            recipient.Observe(new Experience(i + 1, i, "crowd", "news", 80));
        using var npc = NpcAgent.Restore(game, recipient.Id, PortSave.RoundTrip(recipient.Capture(game)));
        if (npc.Journal.History.Any(x => x.Event.Id == gift.Id)) throw new Exception("Gift was not evicted");
        var service = new DialogueService();
        var expression = new DialoguePrompt("지난 선물", "다정하게", "고마워.", "잘 쓰고 있어.");
        string fact = gift.Kind;
        var topics = new[] { new DialogueTopic("gift", "joy", "warmth",
            context => context.Memory.Latest.Kind == gift.Kind
                ? new DialogueLine(fact, expression) : null) };
        if (witness.TryBeginDialogue("partner", true, topics, service) != null ||
            npc.TryBeginDialogue("stranger", true, topics, service) != null)
            throw new Exception("Wrong participant");
        DialogueTurn Open() => npc.TryBeginDialogue("partner", true, topics, service)
            ?? throw new Exception("Lost long-term memory");
        var left = Open();
        if (npc.TryPresentDialogue(left, "partner", false, out _) || npc.LastSpokeAt != null)
            throw new Exception("A departed listener consumed the line");
        var replaced = Open();
        if (npc.TryPresentDialogue(replaced, "stranger", true, out _)) throw new Exception("Wrong listener");
        var changed = Open();
        fact = "changed";
        if (npc.TryPresentDialogue(changed, "partner", true, out _) || npc.Recollections["gift"].MentionedAt != null)
            throw new Exception("Reused an obsolete fact");
        fact = gift.Kind;
        var old = npc.Decide(new[] { task with { Evaluate = _ => npc.LastSpokeAt == null
            ? Evaluation.Allow(1, "thank") : Evaluation.Block("said") } });
        var fresh = Open();
        if (!npc.TryPresentDialogue(fresh, "partner", true, out var line) || line?.Text != fact + " 고마워." ||
            line.Source != DialogueSource.Disabled || npc.TryStart(old, _ => true) ||
            npc.TryPresentDialogue(fresh, "partner", true, out _) ||
            npc.TryBeginDialogue("partner", true, topics, service) != null)
            throw new Exception("Missing or repeated expression");
        Console.WriteLine($"SPEECH_PASS {game} memory={gift.Kind} unrelated=72 mentions=1 stale=0");
    }
}
