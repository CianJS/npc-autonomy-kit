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
        SaveVersions(game, duties);
        Goals(game, duties);
        Sharing(game, duties);
        Cooperation(game, duties);
        Perspectives(game, duties(0)[0]);
        Conversation(game, duties(0)[0]);
        GeneratedConversation(game, duties(0)[0]);
        ScheduledSpeech(game, duties(0)[0]);
        PreparedSpeech(game, duties);
        SharedPlans(game, duties(0)[0]);
        OwnPlans(game, duties(0)[0]);
        Priorities(game, duties);
        Personalities(game, duties);
        GroundedAnswers(game, duties);
        RecordedAnswer(game);
        Promises(game, duties);
        SharedMonth(game, duties);
        PartnerScenarios.Verify(game, duties);
        StrategyScenarios.Verify(game, duties);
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

    // The game's own two duties compete for one actor's time. Only need, trust and urgency differ between the runs.
    private static void Priorities(string game, Func<int, Opportunity[]> duties)
    {
        var jobs = duties(100);
        var routine = jobs[0] with { Policy = jobs[0].Policy! with { Serves = new Relief("calm", 80) } };
        var pressing = jobs[1];
        var known = new[] { routine, pressing };
        NpcAgent Actor(int level, WorkBoard? board = null) =>
            new NpcAgent("worker", new[] { new Need("calm", Threshold: 1, Level: level) }, board: board);

        string Book(int level)
        {
            using var npc = Actor(level);
            var agenda = new SharedAgenda();
            var slots = new[] { new PlanSlot(routine, 12, 19), new PlanSlot(pressing, 12, 19), new PlanSlot(pressing, 2, 9), new PlanSlot(routine, 2, 9) };
            var booked = new List<string>();
            for (int id = 1; id <= 2; id++)
            {
                var slot = npc.ChoosePlan(agenda, slots).Selected?.Slot ?? throw new Exception("No plan of its own");
                if (agenda.Capture().Activities.Count != id - 1 || !agenda.TryPlan(id, slot.Activity.Id, npc.Id, slot.StartsAt, slot.Until))
                    throw new Exception("Planned without the host or into an occupied hour");
                booked.Add(slot.Activity.Id + "@" + slot.StartsAt);
            }
            if (npc.ChoosePlan(agenda, slots).Selected != null) throw new Exception("Overbooked");
            return string.Join(",", booked);
        }
        string worn = Book(100), fresh = Book(0);
        if (worn != $"{routine.Id}@2,{pressing.Id}@12" || fresh != $"{pressing.Id}@2,{routine.Id}@12")
            throw new Exception($"Need did not decide the schedule: {worn} / {fresh}");

        // The actor is already doing the routine it planned when "lead" asks for the pressing duty.
        (RequestAnswer Answer, string Reason, long Lead, long? RetryAt) Ask(int level, int trust = 0, int urgency = 0, int? emergencyAt = null, Opportunity? order = null)
        {
            var board = new WorkBoard();
            var agenda = new SharedAgenda();
            using var first = Actor(level, board);
            first.Observe(new Experience(1, 0, "lead", "past", 10), trust);
            if (!agenda.TryPlan(1, routine.Id, first.Id, 0, 9) || !first.TryStart(first.Decide(new[] { routine }), _ => true))
                throw new Exception("Routine did not start");
            var request = new AgendaRequest(order ?? pressing, "lead", urgency);
            var tuning = new RequestTuning(EmergencyAt: emergencyAt);
            var live = first.WeighRequest(agenda, request, known, tuning);

            var plans = SharedAgenda.Restore(PortSave.RoundTrip(agenda.Capture()));
            var claims = new WorkBoard();
            using var npc = NpcAgent.Restore(game, first.Id, PortSave.RoundTrip(first.Capture(game)), claims);
            var (token, job) = (npc.CurrentToken, npc.Execution.Current);
            bool accepts = live.Answer == RequestAnswer.Accept;
            for (int i = 0; i < 4; i++)
            {
                // Asking again is no argument, and a change the host rejects costs nothing.
                if (npc.TryAnswer(plans, request, known, _ => false, out var again, tuning) || again.Total != live.Total || again.RetryAt != live.RetryAt ||
                    (accepts ? again.Reason != "invalid" : (again.Answer, again.Reason) != (live.Answer, live.Reason)))
                    throw new Exception("Loading or repeating changed the answer: " + live + " / " + again);
                if (npc.CurrentToken != token || npc.Execution.Current != job || plans.Find(1) == null ||
                    claims.OwnerOf(routine.TargetId!) != npc.Id || claims.OwnerOf(pressing.TargetId!) != null)
                    throw new Exception("An unanswered request took work, a plan or a claim");
            }
            if (npc.TryAnswer(plans, request, known, a => a.TargetId == request.Order.TargetId, out _, tuning) != accepts) throw new Exception("Answer was not carried out");
            if ((npc.Execution.Current?.ActionId, plans.Find(1) == null, claims.OwnerOf(routine.TargetId!) == null) != (accepts ? pressing.Id : routine.Id, accepts, accepts))
                throw new Exception("Work, plan and claim disagree");
            long done = accepts ? pressing.Policy!.Duration : routine.Policy!.Duration;
            npc.AdvanceTo(done);
            plans.AdvanceTo(done);
            // The token from before the request finishes the kept work, and nothing at all once that work was given up.
            if (npc.TryComplete(token, a => a.ActionId == routine.Id) == accepts || npc.TryComplete(npc.CurrentToken, a => a.ActionId == pressing.Id) != accepts ||
                npc.LastDeed?.ActionId != (accepts ? pressing.Id : routine.Id) || plans.TryComplete(1, a => a.ActionId == routine.Id) == accepts)
                throw new Exception("Wrong work was finished");
            return (live.Answer, live.Reason, live.Held.Count == 0 ? 0 : live.Total - live.Held.Max(h => h.Total ?? 0), live.RetryAt);
        }
        void Expect(string what, (RequestAnswer Answer, string Reason, long Lead, long? RetryAt) run, RequestAnswer answer, string reason, long? retryAt = null)
        {
            if ((run.Answer, run.Reason, run.RetryAt) != (answer, reason, retryAt)) throw new Exception($"{what}: {run}");
        }
        var rested = Ask(0);
        Expect("rested", rested, RequestAnswer.Accept, "outweighs");
        // Exactly as tired as the two duties are apart in this game, so each reason below has to tip the scales alone.
        int even = (int)rested.Lead;
        Expect("even", Ask(even), RequestAnswer.Defer, "own_work", 9);
        Expect("trusted", Ask(even, trust: 20), RequestAnswer.Accept, "outweighs");
        Expect("urgent", Ask(even, urgency: 20), RequestAnswer.Accept, "outweighs");
        Expect("urgent but distrusted", Ask(even, trust: -20, urgency: 20), RequestAnswer.Defer, "own_work", 9);
        Expect("exhausted", Ask(100, urgency: 10), RequestAnswer.Defer, "own_work", 9);
        Expect("emergency", Ask(100, urgency: 10, emergencyAt: 10), RequestAnswer.Accept, "emergency");
        var closed = duties(0)[1];
        var why = closed.Evaluate(new NpcInput("worker", 0, closed.Id, new Dictionary<string, int>(), Array.Empty<Npc.Decision.Memory>())).Reason;
        Expect("forbidden by the game", Ask(0, urgency: 100, emergencyAt: 10, order: closed), RequestAnswer.Unavailable, why);
        Console.WriteLine($"PRIORITY_PASS {game} worn={worn} rested={fresh} gap={even} even=defer@9 trusted=accept urgent=accept distrusted=defer " +
            $"exhausted=defer emergency=accept closed={why} retries=0 lost=0");
    }

    // What the second duty of each game asks of a person, and two characters who take that differently. This is game data, not kit data.
    private static (string Quality, string Reluctant, string Eager) Cast(string game)
    {
        switch (game)
        {
            case "Cafe": return ("strangers", "낯을 가리는 바리스타", "손님을 반기는 바리스타");
            case "Rpg": return ("strangers", "낯선 여행자가 불편한 사서", "여행자의 이야기를 좋아하는 사서");
            case "Survival": return ("exposure", "밖에 나서기를 꺼리는 생존자", "앞장서서 밖에 나서는 생존자");
            case "Strategy": return ("improvising", "계획대로 움직이는 보급관", "임기응변을 즐기는 보급관");
            case "Life": return ("outing", "집 밖을 꺼리는 정원사", "나들이를 좋아하는 정원사");
            case "Sports": return ("gamble", "자리를 지키는 수비수", "승부를 거는 수비수");
            case "Rhythm": return ("spotlight", "무대 앞이 두려운 연주자", "주목받기를 즐기는 연주자");
            default: throw new Exception("No characters for " + game);
        }
    }

    // One definition per character drives choices, plans, answers and the generated prompt. Offers and events are the same for both.
    private static void Personalities(string game, Func<int, Opportunity[]> duties)
    {
        var (quality, reluctant, eager) = Cast(game);
        var jobs = duties(100);
        var (routine, pressing) = (jobs[0], jobs[1] with { Qualities = new Dictionary<string, int> { [quality] = 100 } });
        var known = new[] { routine, pressing };
        const string Curt = "약속을 어긴 일이 서운해 말이 짧음";
        Persona Person(string description, int points) => new Persona("연우", "존댓말", new Trait(description, new Dictionary<string, int> { [quality] = points }),
            new Trait("약속을 중시함", feelings: new Dictionary<string, int> { ["서운함"] = -80 }, memories: new Dictionary<string, int> { ["let-down"] = -100 }, manner: Curt));

        string Prompt(NpcAgent npc, string listener)
        {
            var model = new ProbeModel();
            var chat = new Npc.Autonomy.Conversation(npc.Id, listener);
            chat.Hear(listener, "도와줄래요?");
            var scene = new SpeechScene(npc.Persona!.Profile, listener, "동료", game) { WhileWorking = true };
            var turn = npc.TryBeginSpeech(chat, scene, new DialogueService(model)) ?? throw new Exception("Character could not speak");
            turn.Ready.GetAwaiter().GetResult();
            if (!npc.TryPresentSpeech(turn, chat, scene, out _)) throw new Exception("Character's line was dropped");
            return model.Last!.Messages![0].Content;
        }

        (string Chosen, string Planned, string Lead, string Other, string Repaired) Live(string description, int points, bool reload)
        {
            var persona = Person(description, points);
            var npc = new NpcAgent("worker") { Persona = persona };
            void Load()
            {
                if (!reload) return;
                var saved = PortSave.RoundTrip(npc.Capture(game));
                npc.Dispose();
                npc = NpcAgent.Restore(game, "worker", saved);
                // The game keeps the definition with its other character data.
                npc.Persona = persona;
            }
            var choice = npc.Decide(known);
            var chosen = choice.Selected!.Id;
            var score = choice.Scores[pressing.Id];
            if (score.Persona != points || score.PersonaReasons!.Single() != new PersonaReason(description, quality, points) || choice.Scores[routine.Id].Persona != 0)
                throw new Exception("Personality was not explained");
            var agenda = new SharedAgenda();
            var planned = npc.ChoosePlan(agenda, new[] { new PlanSlot(routine, 2, 9), new PlanSlot(pressing, 2, 9) }).Selected!.Slot.Activity.Id;
            if (!npc.TryStart(npc.Decide(new[] { routine }), _ => true)) throw new Exception("Routine did not start");
            string Ask(string who, bool hurt)
            {
                Load();
                var answer = npc.WeighRequest(agenda, new AgendaRequest(pressing, who), known);
                var prompt = Prompt(npc, who);
                if (!prompt.Contains("(" + description + ", 약속을 중시함)") || prompt.Contains(Curt) != hurt || prompt.Contains("서운함") != hurt || prompt.Contains("let-down"))
                    throw new Exception("The prompt is not the same person: " + prompt);
                return answer.Answer + ":" + answer.Total;
            }
            npc.Observe(new Experience(1, 0, "lead", "let-down", 100, TargetId: npc.Id), feeling: new EmotionChange("서운함", 50, 1));
            var (lead, other) = (Ask("lead", true), Ask("other", false));
            npc.Observe(new Experience(2, 0, "lead", "made-up", 60, TargetId: npc.Id), feeling: new EmotionChange("서운함", -50, 1), resolves: 1);
            var repaired = Ask("lead", false);
            // The answer is carried out by the same work, token and agenda rules as before.
            var token = npc.CurrentToken;
            bool accepts = repaired.StartsWith("Accept");
            if (npc.TryAnswer(agenda, new AgendaRequest(pressing, "lead"), known, _ => true, out _) != accepts ||
                npc.Execution.Current?.ActionId != (accepts ? pressing.Id : routine.Id) || npc.CurrentToken == token == accepts)
                throw new Exception("Personality was not carried out");
            npc.Dispose();
            return (chosen, planned, lead, other, repaired);
        }

        using var plain = new NpcAgent("worker");
        long rule = plain.WeighRequest(new SharedAgenda(), new AgendaRequest(pressing, "lead"), known).Total;
        foreach (var (description, points, chosen, answer) in new[] {
            (reluctant, -90, routine.Id, rule > 90 ? "Defer:" : "Decline:"), (eager, 60, pressing.Id, "Accept:") })
        {
            var live = Live(description, points, false);
            var calm = answer + (rule + points);
            long hurt = rule + points - 140;
            if (live.Chosen != chosen || live.Planned != chosen || live.Other != calm || live.Repaired != calm ||
                live.Lead.StartsWith("Accept") || !live.Lead.EndsWith(":" + hurt)) throw new Exception("Wrong character: " + live);
            if (Live(description, points, true) != live) throw new Exception("Loading changed the character: " + live);
            Console.WriteLine($"PERSONA_PASS {game} {quality}={points} chosen={live.Chosen} planned={live.Planned} let_down_by_lead={live.Lead} " +
                $"asked_by_other={live.Other} repaired={live.Repaired} prompt=same_definition restored=continuous model=probe");
        }
    }

    // Names the game gives its own two duties, and the only refusal that is true when the first one is why the second must wait.
    private static (string Routine, SpeechLabel RoutineName, string Pressing, SpeechLabel PressingName, string Refusal, string Swapped) Named(string game)
    {
        SpeechLabel Task(string name) => new SpeechLabel(name);
        SpeechLabel Place(string name) => new SpeechLabel(name, SpeechLabelForm.Place);
        switch (game)
        {
            case "Cafe": return ("wash-cups", Task("컵 설거지"), "greet", Task("손님 안내"),
                "컵 설거지 때문에 손님 안내는 못 해요.", "손님 안내 때문에 컵 설거지는 못 해요.");
            case "Rpg": return ("catalogue", Task("서고 정리"), "translate", Task("통역"),
                "서고 정리 때문에 통역은 못 해요.", "통역 때문에 서고 정리는 못 해요.");
            case "Survival": return ("repair-tent", Task("천막 수리"), "filter-water", Place("펌프"),
                "천막 수리 때문에 펌프에는 못 가요.", "펌프 때문에 천막 수리는 못 해요.");
            case "Strategy": return ("resupply", Task("보급"), "reroute", Place("다리"),
                "보급 때문에 다리에는 못 가요.", "다리 때문에 보급은 못 해요.");
            case "Life": return ("weed", Task("김매기"), "return-book", Place("도서관"),
                "김매기 때문에 도서관에는 못 가요.", "도서관 때문에 김매기는 못 해요.");
            case "Sports": return ("mark", Task("측면 수비"), "intercept", Task("가로채기"),
                "측면 수비 때문에 가로채기는 못 해요.", "가로채기 때문에 측면 수비는 못 해요.");
            case "Rhythm": return ("pulse", Task("박자 연주"), "melody", Task("선율 연주"),
                "박자 연주 때문에 선율 연주는 못 해요.", "선율 연주 때문에 박자 연주는 못 해요.");
            default: throw new Exception("No names for " + game);
        }
    }

    // Says what a test asks for, or the first line the kit allows.
    private sealed class AnswerModel : IDialogueModel
    {
        public string? Line { get; set; }
        public DialoguePrompt? Last { get; set; }
        public Task<string?> GenerateAsync(DialoguePrompt prompt, CancellationToken token)
        {
            Last = prompt;
            return Task.FromResult<string?>(Line ?? prompt.Lines?[0] ?? "글쎄요.");
        }
    }

    // The words come from the game's real decision about its own duties. The game supplies two names and no sentences.
    private static void RecordedAnswer(string game)
    {
        var (_, task, _, _, _, _) = Named(game);
        using var actor = new NpcAgent("lead");
        var chat = new Conversation(actor.Id, "player");
        chat.Hear("player", "벌써 다 끝났지?");
        var state = ActivityState.NotStarted;
        var scene = new SpeechScene(new SpeechProfile("해솔", "침착함", "존댓말"), "player", "은재", "진행 확인")
            { ReadRecord = () => SpeechRecord.Activity(task.Name, state) };
        var model = new ProbeModel();
        var service = new DialogueService(model);
        var old = actor.TryBeginSpeech(chat, scene, service)!;
        state = ActivityState.Cancelled;
        if (actor.TryPresentSpeech(old, chat, scene, out _)) throw new Exception("Stale activity record");
        var turn = actor.TryBeginSpeech(chat, scene, service)!;
        if (!actor.TryPresentSpeech(turn, chat, scene, out var line) || line!.Source != DialogueSource.Record ||
            !line.Text.Contains(task.Name) || !line.Text.Contains("취소") || model.Calls != 0 ||
            Npc.Autonomy.Conversation.Restore(actor.Id, "player", chat.Capture()).Lines.Last().Text != line.Text)
            throw new Exception("Expected current record without inference");
        var other = Named(game).PressingName;
        scene = scene with {
            ReadRecord = null,
            ReadRecords = () => new[] { SpeechRecord.Activity(other.Name, ActivityState.Completed),
                SpeechRecord.Activity(task.Name, state) }
        };
        chat.Hear("player", $"{task.Name}도 다 마쳤지?");
        var automatic = actor.TryBeginSpeech(chat, scene, service)!;
        if (!actor.TryPresentSpeech(automatic, chat, scene, out var found) || found!.Source != DialogueSource.Record ||
            found.Text != line.Text || model.Calls != 0) throw new Exception("Question did not select the active record");
        Console.WriteLine($"RECORD_PASS {game} stale=discarded restore=1 calls=0 lookup=true");
    }

    private static void GroundedAnswers(string game, Func<int, Opportunity[]> duties)
    {
        var (routineId, routineName, pressingId, pressingName, refusal, swapped) = Named(game);
        var jobs = duties(100);
        if (jobs[0].Id != routineId || jobs[1].Id != pressingId) throw new Exception("These are not the duties of " + game);
        var routine = jobs[0] with { Policy = jobs[0].Policy! with { Serves = new Relief("calm", 80) } };
        int shown = 0, rejected = 0;

        void Run(RequestAnswer expected, long? until, int urgency)
        {
            var pressing = jobs[1] with { Goal = jobs[1].Goal with { Until = until } };
            var known = new[] { routine, pressing };
            using var npc = new NpcAgent("worker", new[] { new Need("calm", Threshold: 1, Level: 100) });
            var agenda = new SharedAgenda();
            if (!agenda.TryPlan(1, routine.Id, npc.Id, 0, 9) || !npc.TryStart(npc.Decide(new[] { routine }), _ => true)) throw new Exception("Routine did not start");
            var request = new AgendaRequest(pressing, "lead", urgency);
            npc.TryAnswer(agenda, request, known, _ => true, out var decision);
            if (decision.Answer != expected) throw new Exception("Unexpected decision: " + decision);
            bool open = true;
            SpeechScene Scene(string listener, SpeechAnswer? answer) => new SpeechScene(new SpeechProfile("봄", "침착함", "존댓말"), listener, "민호", "일하는 중이다")
            {
                WhileWorking = true,
                Facts = new SpeechFacts(s => s.Cue != null ? null : s.Id == pressingId ? pressingName : s.Id == routineId && open ? routineName : null) { Answer = answer }
            };
            var model = new AnswerModel();
            var service = new DialogueService(model);
            string? Say(Npc.Autonomy.Conversation chat, string heard, SpeechAnswer? answer, string? line, Action? meanwhile = null)
            {
                chat.Hear(chat.Second, heard);
                (model.Line, model.Last) = (line, null);
                // The model's slot is released just after its answer, so ask again like a game would on a later frame.
                for (int i = 0; ; i++)
                {
                    var turn = npc.TryBeginSpeech(chat, Scene(chat.Second, answer), service);
                    if (turn == null) return null;
                    turn.Ready.GetAwaiter().GetResult();
                    if (turn.Source == DialogueSource.Busy && i < 1000)
                    {
                        npc.TryPresentSpeech(turn, chat, Scene(chat.Second, answer), out _);
                        Thread.Sleep(1);
                        continue;
                    }
                    if (turn.Answer != null && model.Last!.Messages!.Any(m => m.Content.Contains(routineId) || m.Content.Contains(pressingId) ||
                        m.Content.Contains("lead") || m.Content.Contains(decision.Reason))) throw new Exception("An internal ID reached the model");
                    meanwhile?.Invoke();
                    npc.TryPresentSpeech(turn, chat, Scene(chat.Second, answer), out var result);
                    if (result == null) rejected++;
                    else shown++;
                    return result?.Text;
                }
            }

            var talk = new Npc.Autonomy.Conversation(npc.Id, "lead");
            var real = new SpeechAnswer(decision, agenda, request, known);
            string agree = $"{routineName.Name} 대신 ";
            string spoken = expected == RequestAnswer.Decline ? refusal : expected == RequestAnswer.Defer ? "지금은 " + refusal.Substring(0, refusal.Length - 2) + "니까 나중에 다시 말해 주세요." : "";
            foreach (var wrong in new[] { swapped, refusal + " 그래도 할게요.", expected == RequestAnswer.Accept ? refusal : agree + "지금 할게요." })
                if (Say(talk, "지금 해 주세요.", real, wrong) != null) throw new Exception("A false claim was shown: " + wrong);
            var said = Say(talk, "지금 해 주세요.", real, expected == RequestAnswer.Accept ? null : spoken);
            if (expected == RequestAnswer.Accept ? said == null || !said.StartsWith(agree + pressingName.Name) || !said.EndsWith("게요.") : said != spoken)
                throw new Exception("The true answer was dropped: " + said);

            // Only this conversation remembers what was said, and only while it is true and public.
            var stranger = new Npc.Autonomy.Conversation(npc.Id, "other");
            if (Say(stranger, "왜요?", null, null) == null || model.Last!.Lines != null || model.Last.Messages!.Any(m => m.Content.Contains(routineName.Name)))
                throw new Exception("Someone else inherited the reason");
            var why = Say(talk, "왜요?", null, null);
            if (why == null || !why.StartsWith(routineName.Name + (expected == RequestAnswer.Accept ? "보다 " + pressingName.Name : " 때문이에요.")))
                throw new Exception("The reason was not kept: " + why);
            if (Say(talk, "왜요?", null, null, () => open = false) != null) throw new Exception("A withdrawn reason was shown");
            open = true;
            var (work, token) = (npc.Execution.Current, npc.CurrentToken);
            if (work?.ActionId != (expected == RequestAnswer.Accept ? pressingId : routineId)) throw new Exception("Talking changed the work");
            // Finishing the work or giving up the plan ends the reason as well.
            if (Say(talk, "지금 해 주세요.", real, null, () => npc.TryCancel(token)) != null || Say(talk, "왜요?", real, null) != null)
                throw new Exception("An answer outlived its decision");
        }

        long busy = routine.Policy!.Duration;
        Run(RequestAnswer.Decline, busy, 0);
        Run(RequestAnswer.Defer, null, 0);
        Run(RequestAnswer.Accept, busy, 100);
        if (shown != 9 || rejected != 15) throw new Exception($"Unexpected speech count: shown={shown} rejected={rejected}");
        Console.WriteLine($"SPEECH_FACT_PASS {game} reason={routineId} request={pressingId} decline=1 defer=1 accept=1 why=3 shown={shown} rejected={rejected} model=probe");
    }

    // Someone asks for the game's second duty while the worker is busy with the first. The same code serves the player and another NPC.
    // Words only report the book. The duty itself starts at the agreed hour, on its own target, and only its real end changes anyone's trust.
    private static void Promises(string game, Func<int, Opportunity[]> duties)
    {
        var (_, routineName, _, pressingName, refusal, _) = Named(game);
        var jobs = duties(100);
        var (routine, pressing) = (jobs[0] with { Policy = jobs[0].Policy! with { Serves = new Relief("calm", 80) } }, jobs[1]);
        var known = new[] { routine, pressing };
        bool place = pressingName.Form == SpeechLabelForm.Place;
        string counterLine = "지금은 " + refusal.Substring(0, refusal.Length - 5) + (place ? "못 가지만 저녁에는 갈 수 있어요." : "못 하지만 저녁에는 할 수 있어요.");

        string Run(string who, string ending, bool reload)
        {
            var board = new WorkBoard();
            var npc = new NpcAgent("worker", new[] { new Need("calm", Threshold: 1, Level: 100) }, board: board);
            using var mate = new NpcAgent("mate");
            var agenda = new SharedAgenda();
            var book = new PromiseBook(agenda);
            var log = new List<string>();
            void Load()
            {
                if (!reload) return;
                var (self, plans, deals, old) = (PortSave.RoundTrip(npc.Capture(game)), PortSave.RoundTrip(agenda.Capture()), PortSave.RoundTrip(book.Capture()), npc.CurrentToken);
                npc.Dispose();
                board = new WorkBoard();
                npc = NpcAgent.Restore(game, self.Execution.NpcId, self, board);
                agenda = SharedAgenda.Restore(plans);
                book = PromiseBook.Restore(deals, agenda, npc);
                if (npc.TryComplete(old, _ => true)) throw new Exception("A token from before the load finished the promise");
            }
            void At(long tick)
            {
                npc.AdvanceTo(tick);
                mate.AdvanceTo(tick);
                agenda.AdvanceTo(tick);
            }
            void Finish(Opportunity job)
            {
                if (!npc.TryComplete(npc.CurrentToken, a => a.ActionId == job.Id && a.TargetId == job.TargetId)) throw new Exception("Wrong work was finished");
            }
            string? Say(SpeechAnswer? answer)
            {
                var chat = new Npc.Autonomy.Conversation(npc.Id, who);
                chat.Hear(who, "도와줄 수 있어요?");
                var scene = new SpeechScene(new SpeechProfile("봄", "침착함", "존댓말"), who, "민호", "일하는 중이다")
                {
                    WhileWorking = true,
                    Facts = new SpeechFacts(s => s.Kind == SpeechSubjectKind.Time ? new SpeechLabel("저녁") : s.Id == pressing.Id ? pressingName : s.Id == routine.Id ? routineName : null) { Answer = answer }
                };
                var turn = npc.TryBeginSpeech(chat, scene, new DialogueService(new AnswerModel()));
                if (turn == null) return null;
                turn.Ready.GetAwaiter().GetResult();
                return npc.TryPresentSpeech(turn, chat, scene, out var line) ? line!.Text : null;
            }
            JobOffer Ask(long id) => new JobOffer(id, who, npc.Id, pressing.Id, pressing.TargetId);
            // What the NPC who asked would now do for the worker in return.
            long Goodwill() => mate.WeighRequest(agenda, new AgendaRequest(pressing, npc.Id), known).Total;
            void Settle(DealResult end)
            {
                log.Add(end.End + ":" + end.Reason);
                if (end.Deed != null && who == mate.Id) log.Add(mate.ObserveDeed(mate.Journal.LastId + 1, end.Deed, 50) + ":" + mate.ObserveDeed(mate.Journal.LastId + 1, end.Deed, 50));
            }

            if (!npc.TryStart(npc.Decide(new[] { routine }), _ => true)) throw new Exception("Routine did not start");
            var (token, calm) = (npc.CurrentToken, Goodwill());
            var closed = book.Offer(npc, Ask(1), new[] { routine, duties(0)[1] }, _ => true);
            var unclear = book.Offer(npc, new JobOffer(2, who, npc.Id, pressing.Id), known, _ => true);
            var counter = book.Offer(npc, Ask(3), known, _ => true);
            if (closed.Status != OfferStatus.Unavailable || unclear.Reason != "ambiguous" || counter.Status != OfferStatus.Countered || counter.Deal!.StartsAt != 3 ||
                book.Offer(npc, Ask(3), known, _ => true).Status != OfferStatus.Ignored || book.Agree(counter.Deal, "stranger", npc, known).Status != OfferStatus.Ignored ||
                npc.CurrentToken != token || agenda.Capture().Activities.Count != 0) throw new Exception("An open question moved someone: " + counter.Status + ":" + counter.Reason);
            if (Say(counter.Speech) != counterLine) throw new Exception("The counteroffer was not said: " + Say(counter.Speech));
            Load();
            // The player presses a button. The NPC weighs the offered hour by its own rules.
            if (who == mate.Id && !mate.WouldAgree(book.Find(3)!, pressing)) throw new Exception("The NPC did not want its own errand done");
            if (book.Agree(counter.Deal with { StartsAt = 5, Until = 6 }, who, npc, known).Status != OfferStatus.Ignored) throw new Exception("Agreed to an hour nobody offered");
            var booked = book.Agree(counter.Deal, who, npc, known);
            var said = Say(booked.Speech);
            if (booked.Status != OfferStatus.Booked || book.Agree(counter.Deal, who, npc, known).Status != OfferStatus.Ignored || said == null ||
                !said.StartsWith("저녁에 " + pressingName.Name) || !said.EndsWith("게요.") || Say(counter.Speech) != null) throw new Exception("The promise was not made once: " + said);
            Load();
            At(2);
            if (book.Due(npc.Id) != null || book.Begin(3, npc, known, _ => true).Status != OfferStatus.Ignored || npc.Execution.Current?.ActionId != routine.Id)
                throw new Exception("Started before the hour");
            At(3);
            Finish(routine);
            if (board.OwnerOf(pressing.TargetId!) != null) throw new Exception("A promise reserved the target early");
            if (ending == "host") Settle(book.Cancel(3, npc)!);
            if (ending == "breaks") Settle(book.Withdraw(3, npc.Id, npc)!);
            long hurt = Goodwill();
            if (ending == "breaks" && book.Offer(npc, Ask(4), known, _ => true).Status != OfferStatus.Started) throw new Exception("No chance to make up");
            if (ending == "keeps" && book.Begin(book.Due(npc.Id)!.Offer.Id, npc, known, _ => true).Status != OfferStatus.Started) throw new Exception("The hour came and nobody started");
            if (ending != "host")
            {
                if (npc.Execution.Current is not { } job || (job.ActionId, job.TargetId, job.Order.RequesterId) != (pressing.Id, pressing.TargetId, who) ||
                    board.OwnerOf(pressing.TargetId!) != npc.Id || book.Begin(3, npc, known, _ => true).Status != OfferStatus.Ignored || book.Settle(npc).Count != 0)
                    throw new Exception("The promise became some other work");
                Load();
                At(4);
                Finish(pressing);
                // Evidence is not saved, so the book refuses to save until the result was handed over.
                bool refused = false;
                try { book.Capture(); }
                catch (InvalidOperationException) { refused = true; }
                if (!refused) throw new Exception("Saved a finished promise without its result");
                Settle(book.Settle(npc).Single());
            }
            Load();
            if (book.Settle(npc).Count != 0 || book.Deals.Count != 0 || agenda.Capture().Activities.Count != 0 || npc.Execution.Current != null) throw new Exception("Something was left over");
            log.Add("goodwill" + (hurt - calm) + "/" + (Goodwill() - calm));
            npc.Dispose();
            return string.Join(",", log);
        }

        foreach (var (who, ending, expected) in new[] {
            ("lead", "keeps", "Kept:completed,goodwill0/0"), ("lead", "breaks", "Broken:withdrawn,Kept:completed,goodwill0/0"), ("lead", "host", "Excused:cancelled,goodwill0/0"),
            ("mate", "keeps", "Kept:completed,Kept:None,goodwill0/50"), ("mate", "breaks", "Broken:withdrawn,Broken:None,Kept:completed,Repaired:None,goodwill-50/0"),
            ("mate", "host", "Excused:cancelled,goodwill0/0") })
            foreach (bool reload in new[] { false, true })
            {
                var run = Run(who, ending, reload);
                if (run != expected) throw new Exception($"Promise to {who} ({ending}, reload={reload}): {run}");
            }
        Console.WriteLine($"PROMISE_PASS {game} job={pressing.Id} target={pressing.TargetId} asked_during={routine.Id} counter=3 player=kept,broken,cancelled npc=kept,repaired,cancelled " +
            "goodwill=+50,-50>0,0 early=0 twice=0 restored=continuous model=probe");
    }

    // Speaks only from the prompt it was given: the motive the game made public, or how far the speaker trusts the listener.
    private sealed class MonthModel : IDialogueModel
    {
        public string Prompt { get; private set; } = "";
        public Task<string?> GenerateAsync(DialoguePrompt prompt, CancellationToken token)
        {
            Prompt = string.Join("\n", prompt.Messages!.Select(m => m.Content));
            var motive = Prompt.Split('\n').FirstOrDefault(l => l.StartsWith("[내 속마음] "));
            return Task.FromResult<string?>(motive != null ? motive.Substring(8) + "." : Prompt.Contains("(신뢰)") ? "늘 고마워요." : "네, 말씀하세요.");
        }
    }

    // "Broken:1 Alone:2-11 Repaired:12" from one word per day.
    private static string Spans(IReadOnlyList<string> days)
    {
        var spans = new List<string>();
        for (int first = 0, i = 1; i <= days.Count; i++)
        {
            if (i < days.Count && days[i] == days[first]) continue;
            spans.Add(days[first] + ":" + (first + 1) + (i - first > 1 ? "-" + i : ""));
            first = i;
        }
        return string.Join(" ", spans);
    }

    // Thirty days with the same calendar, offers and news. Only what the worker really gets done differs between the runs, never a line of script.
    // Every evening the mate chooses between asking the worker for the game's second duty and managing alone. Days 12 and 24 are busy.
    private static void SharedMonth(string game, Func<int, Opportunity[]> duties)
    {
        const int Days = 30, Length = 10;
        int saves = 0, forgotten = 0;
        var jobs = duties(100);
        var (routine, favour) = (jobs[0], jobs[1]);
        string label = Named(game).PressingName.Name, hurt = "봄이 " + label + " 일을 맡고도 끝내지 않아 서운하다";

        (string Story, string Said, string Mood, string Scores, string Minds, string State) Live(Func<int, bool> fails, bool learns, bool otherLetDown, bool reload)
        {
            var board = new WorkBoard();
            NpcAgent mate = new NpcAgent("mate", board: board), worker = new NpcAgent("worker", board: board), other = new NpcAgent("other", board: board);
            var agenda = new SharedAgenda();
            var book = new PromiseBook(agenda);
            List<string> story = new List<string>(), said = new List<string>(), mood = new List<string>(), scores = new List<string>();
            var known = new[] { routine, favour };
            string? lesson = learns ? "rely-on:worker" : null;
            long firstBroken = 0;
            int begun = 0, routines = 0;

            void Must(bool ok, string what) { if (!ok) throw new Exception($"Month of {game}: {what} on day {story.Count + 1}, tick {agenda.Tick}"); }
            void At(long tick)
            {
                foreach (var npc in new[] { mate, worker, other }) npc.AdvanceTo(tick);
                agenda.AdvanceTo(tick);
            }
            void Load()
            {
                if (!reload) return;
                var saved = new[] { mate, worker, other }.Select(n => PortSave.RoundTrip(n.Capture(game))).ToArray();
                var (plans, deals, old) = (PortSave.RoundTrip(agenda.Capture()), PortSave.RoundTrip(book.Capture()), worker.CurrentToken);
                foreach (var npc in new[] { mate, worker, other }) npc.Dispose();
                board = new WorkBoard();
                mate = NpcAgent.Restore(game, "mate", saved[0], board);
                worker = NpcAgent.Restore(game, "worker", saved[1], board);
                other = NpcAgent.Restore(game, "other", saved[2], board);
                agenda = SharedAgenda.Restore(plans);
                book = PromiseBook.Restore(deals, agenda, mate, worker, other);
                Must(!worker.TryComplete(old, _ => true), "a token from before the load worked");
                saves++;
            }
            void Do(NpcAgent npc, Opportunity job) => Must(npc.TryStart(npc.Decide(new[] { job }), _ => true), job.Id + " did not start");
            void Finish(NpcAgent npc) => Must(npc.TryComplete(npc.CurrentToken, _ => true), "work was not finished");
            void Promise(string who, long at) => Must(book.Offer(worker, new JobOffer(book.LastId + 1, who, worker.Id, favour.Id, favour.TargetId) { StartsAt = at },
                known, _ => true).Status == OfferStatus.Booked, "no promise to " + who);
            // The real work and its real end. Nobody learns of it here.
            DealResult Carry(bool fail)
            {
                Must(book.Due(worker.Id) is { } due && book.Begin(due.Offer.Id, worker, known, _ => true).Status == OfferStatus.Started, "the promise did not begin");
                begun++;
                At(agenda.Tick + favour.Policy!.Duration);
                if (fail) Must(worker.TryFail(worker.CurrentToken, "dropped"), "the work did not fail");
                else Finish(worker);
                var end = book.Settle(worker).Single();
                Must(end.End == (fail ? DealEnd.Broken : DealEnd.Kept) && book.Settle(worker).Count == 0, "wrong or repeated end");
                return end;
            }
            long Weigh(NpcAgent npc, string asker) => npc.WeighRequest(agenda, new AgendaRequest(favour, asker), known).Total;
            string Mind(NpcAgent npc) => npc.Id + "[" + string.Join(",", new[] { "mate", "worker", "other" }.Where(id => id != npc.Id).Select(id =>
                id + "=" + npc.Trust.Get(id) + "/" + npc.Bonds.Where(b => b.PartnerId == id).Sum(b => b.Open.Count))) + "]";
            string Minds() => Mind(mate) + Mind(worker) + Mind(other) + string.Join(",", mate.Lessons.Select(l => l.Level));
            string Talk(string listener, string name)
            {
                var model = new MonthModel();
                var chat = new Npc.Autonomy.Conversation(mate.Id, listener);
                chat.Hear(listener, label + " 이야기 좀 해요. 다 제 마음 같지는 않네요. 미안해요.");
                var scene = new SpeechScene(new SpeechProfile("연우", "꼼꼼함", "존댓말"), listener, name, "하루 일을 마쳤다")
                    { Motive = cue => cue.Kind == SpeechCueKind.Conflict && cue.Id == favour.Id ? hurt : null };
                var before = Minds();
                var turn = mate.TryBeginSpeech(chat, scene, new DialogueService(model)) ?? throw new Exception("Month of " + game + ": nothing to say");
                turn.Ready.GetAwaiter().GetResult();
                Must(mate.TryPresentSpeech(turn, chat, scene, out var line), "the line was dropped");
                Must(Minds() == before, "words changed what someone thinks");
                Must(!new[] { "worker", "mate", "npc.deed", "rely-on", favour.Id }.Any(model.Prompt.Contains), "an internal ID reached the model");
                if (listener == worker.Id) mood.Add(model.Prompt.Contains("서운함") ? "sore" : "calm");
                return line!.Text == hurt + "." ? "hurt" : line.Text.StartsWith("늘") ? "thanks" : "plain";
            }

            long plain = Weigh(mate, "other");
            if (otherLetDown)
            {
                // The same broken promise, made to someone else. The mate even hears how it ended.
                Promise("other", 2);
                At(2);
                var end = Carry(fail: true);
                Must(other.ObserveDeed(1, end.Deed!, 20) == DeedEffect.Broken && mate.ObserveDeed(1, end.Deed!, 20) == DeedEffect.None, "blamed for someone else's promise");
                Load();
            }
            for (int day = 1; day <= Days; day++)
            {
                long evening = day * Length;
                bool busy = day == 12 || day == 24;
                At(evening);
                for (int i = 0; i < 7; i++) mate.Observe(new Experience(mate.Journal.LastId + 1, evening, "crowd", "news", 80));
                Must(worker.Pursue(new[] { routine }, _ => true).Step == PursuitStep.Started, "the routine did not start");

                var ask = new Opportunity("ask-worker", worker.Id, new Goal("share", 0), _ => Evaluation.Allow(busy ? 90 : 50, "could help"),
                    new ActionPolicy(Duration: 1) { Teaches = lesson }) { Partner = worker.Id };
                var alone = new Opportunity("alone", null, new Goal("manage", 0), _ => Evaluation.Allow(25, "slower"), new ActionPolicy(Duration: 1));
                var plan = mate.Decide(new[] { ask, alone });
                bool asked = plan.Selected?.Id == ask.Id;
                if (day == 2 || day == 12 || day == 13 || day == 24 || day == 30)
                    scores.Add(day + "=" + (plan.Scores.TryGetValue(ask.Id, out var s) ? (s.Rule + s.Bond + s.Lesson).ToString() : "conflict"));
                Must(mate.TryStart(plan, _ => true), "the choice was not carried out");
                At(evening + 1);
                Finish(mate);
                if (asked) Promise(mate.Id, evening + 5);

                // Overnight the routine is half done and the promise is only a reservation.
                Load();
                Must(worker.Pursue(new[] { routine }, _ => true).Step == PursuitStep.Kept, "the routine was restarted");
                At(evening + 3);
                Finish(worker);
                routines++;

                At(evening + 5);
                string effect = "Alone";
                bool kept = false;
                if (asked)
                {
                    var end = Carry(fails(day));
                    kept = end.End == DealEnd.Kept;
                    // By the time of the repair, news has long pushed the broken promise out of the journal. The bond still knows.
                    if (kept && firstBroken != 0 && day >= 12 && story[0] == "Broken" && !story.Contains("Repaired"))
                    {
                        Must(mate.Journal.History.All(row => row.Event.Id != firstBroken) && mate.Bonds.Single().Open.Count == 1, "the old wrong was not the forgotten one");
                        forgotten++;
                    }
                    var result = mate.ObserveDeed(mate.Journal.LastId + 1, end.Deed!, 20);
                    effect = result.ToString();
                    if (result == DeedEffect.Broken)
                    {
                        if (firstBroken == 0) firstBroken = mate.Journal.LastId;
                        mate.Observe(new Experience(mate.Journal.LastId + 1, mate.Tick, worker.Id, "let-down", 20, 48, TargetId: mate.Id), feeling: new EmotionChange("서운함", 50, 1));
                    }
                    var once = Minds();
                    Must(mate.ObserveDeed(mate.Journal.LastId + 1, end.Deed!, 20) == DeedEffect.None && Minds() == once, "one deed counted twice");
                }
                // The mate's own shift, with or without the help. This is the only thing the mate learns from.
                At(evening + 6);
                Do(mate, new Opportunity("shift", null, new Goal("shift", 0), _ => Evaluation.Allow(10, "open"), new ActionPolicy(Duration: 1) { Teaches = asked ? lesson : null }));
                At(evening + 7);
                Finish(mate);
                Must(mate.LearnFrom(mate.LastDeed!, kept ? 60 : -60) == (asked && learns) && !mate.LearnFrom(mate.LastDeed!, 60), "wrong lesson");
                Must(Talk("other", "도윤") == "plain" && Weigh(mate, "other") == plain, "someone uninvolved was treated differently");
                said.Add(Talk(worker.Id, "봄"));
                story.Add(effect);
                Load();
            }
            Must(book.Deals.Count == 0 && agenda.Capture().Activities.Count == 0 && worker.Execution.Current == null && routines == Days &&
                begun == story.Count(e => e != "Alone") + (otherLetDown ? 1 : 0) && mate.Journal.History.Count <= 64, "work was lost, repeated or left over");
            var state = string.Join("|", new[] { mate, worker, other }.Select(n => n.Execution.Version + "/" + n.Execution.Last + "/" + n.Journal.LastId + "/" + n.Journal.History.Count +
                "/" + n.LastSpokeAt + "/" + string.Join(",", n.Lessons) + "/" + string.Join(",", n.UsedMotives) + "/" + string.Join(",", n.Bonds.Select(b => b.PartnerId + b.LastDeed))));
            var run = (Spans(story), Spans(said), Spans(mood), string.Join(",", scores), Minds(), state);
            foreach (var npc in new[] { mate, worker, other }) npc.Dispose();
            return run;
        }

        const string calmWorker = "worker[mate=50/0,other=50/0]", calmOther = "other[mate=50/0,worker=50/0]";
        foreach (var (name, fails, learns, letDown, story, said, mood, scores, minds) in new (string, Func<int, bool>, bool, bool, string, string, string, string, string)[] {
            ("honored", _ => false, true, false, "Kept:1-30", "thanks:1-30", "calm:1-30", "2=85,12=199,13=160,24=200,30=160", "mate[worker=100/0,other=50/0]" + calmWorker + calmOther + "60"),
            ("failed", _ => true, true, false, "Broken:1 Alone:2-11 Broken:12 Alone:13-30", "hurt:1-30", "sore:1-5 calm:6-11 sore:12-16 calm:17-30",
                "2=15,12=55,13=conflict,24=23,30=conflict", "mate[worker=10/2,other=50/0]" + calmWorker + calmOther + "-27"),
            ("repaired", day => day == 1, true, false, "Broken:1 Alone:2-11 Repaired:12 Kept:13-30", "hurt:1-11 plain:12 thanks:13-30", "sore:1-5 calm:6-30",
                "2=15,12=55,13=54,24=199,30=160", "mate[worker=100/0,other=50/0]" + calmWorker + calmOther + "60"),
            ("failed_without_learning", _ => true, false, false, "Broken:1-2 Alone:3-11 Broken:12 Alone:13-23 Broken:24 Alone:25-30", "hurt:1-30", "sore:1-10 calm:11 sore:12-16 calm:17-23 sore:24-28 calm:29-30",
                "2=30,12=50,13=conflict,24=40,30=conflict", "mate[worker=0/4,other=50/0]" + calmWorker + calmOther),
            ("repaired_without_learning", day => day == 1, false, false, "Broken:1 Repaired:2 Kept:3-30", "hurt:1 plain:2 thanks:3-30", "sore:1-5 calm:6-30",
                "2=30,12=140,13=100,24=140,30=100", "mate[worker=100/0,other=50/0]" + calmWorker + calmOther),
            ("other_let_down", _ => false, true, true, "Kept:1-30", "thanks:1-30", "calm:1-30", "2=85,12=199,13=160,24=200,30=160",
                "mate[worker=100/0,other=50/0]" + calmWorker + "other[mate=50/0,worker=30/1]60") })
        {
            var live = Live(fails, learns, letDown, false);
            Console.WriteLine($"MONTH_RUN {game} {name} story=[{live.Story}] said=[{live.Said}] mood=[{live.Mood}] ask_vs_alone25=[{live.Scores}] minds={live.Minds}");
            if ((live.Story, live.Said, live.Mood, live.Scores, live.Minds) != (story, said, mood, scores, minds)) throw new Exception($"Month of {game}: {name} went differently");
            var loaded = Live(fails, learns, letDown, true);
            if (loaded != live) throw new Exception($"Month of {game}: loading changed {name}: {live} / {loaded}");
        }
        // The repaired run, live and loaded, must really have met a wrong that its journal no longer held.
        if (forgotten != 2) throw new Exception($"Month of {game}: repaired {forgotten} forgotten wrongs");
        Console.WriteLine($"MONTH_PASS {game} favour={favour.Id} days={Days} runs=6 saves={saves} repaired_after_forgetting={forgotten} twice=0 restarted=0 restored=continuous model=probe");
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
        var constrained = System.Diagnostics.Stopwatch.StartNew();
        while (!turns[1].Ready.IsCompleted)
        {
            queue.Pump(SpeechPriority.Nearby, allowPredictions: false);
            if (constrained.ElapsedMilliseconds > 10000) throw new TimeoutException("Nearby speech was starved");
            Thread.Sleep(1);
        }
        if (!turns[2].Ready.IsCompleted || turns[0].Ready.IsCompleted || model.Prompts.Length != 7)
            throw new Exception("CPU budget ignored the player's or nearby NPC's priority");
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

    // Reads the known start of a prompt until the test lets it go, even after it was told to stop.
    private sealed class SlowReader : IPreparableDialogueModel
    {
        private readonly object _sync = new object();
        private readonly TaskCompletionSource<bool> _gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly List<SpeechMessage[]> _read = new List<SpeechMessage[]>();
        private readonly List<DialoguePrompt> _asked = new List<DialoguePrompt>();
        private CancellationToken _token;
        private bool _working, _overlapped;
        public SpeechMessage[][] Read { get { lock (_sync) return _read.ToArray(); } }
        public DialoguePrompt[] Asked { get { lock (_sync) return _asked.ToArray(); } }
        public bool Stopped { get { lock (_sync) return _token.IsCancellationRequested; } }
        public bool Overlapped { get { lock (_sync) return _overlapped; } }
        public void Release() => _gate.TrySetResult(true);

        public async Task PrepareAsync(IReadOnlyList<SpeechMessage> messages, CancellationToken token)
        {
            lock (_sync)
            {
                _overlapped |= _working;
                _working = true;
                _token = token;
                _read.Add(messages.ToArray());
            }
            await _gate.Task.ConfigureAwait(false);
            lock (_sync) _working = false;
        }

        public Task<string?> GenerateAsync(DialoguePrompt prompt, CancellationToken token)
        {
            lock (_sync)
            {
                _overlapped |= _working;
                _asked.Add(prompt);
                return Task.FromResult<string?>(QueueModel.Line(_asked.Count));
            }
        }
    }

    // Stands in for a game loop that is blocked. Work posted to it never runs, so a library that needs it would hang.
    private sealed class BlockedLoop : SynchronizationContext
    {
        private int _posts;
        public int Posts => Volatile.Read(ref _posts);
        public override void Post(SendOrPostCallback callback, object? state) => Interlocked.Increment(ref _posts);
        public override void Send(SendOrPostCallback callback, object? state) => throw new InvalidOperationException("The game loop is blocked");
    }

    // The player walks up during the game's own work. The model may read ahead, but only the player's real words lead to a line.
    private static void PreparedSpeech(string game, Func<int, Opportunity[]> duties)
    {
        var host = SynchronizationContext.Current;
        var loop = new BlockedLoop();
        var model = new SlowReader();
        SynchronizationContext.SetSynchronizationContext(loop);
        try { PreparedSpeech(game, duties, model); }
        finally
        {
            model.Release();
            SynchronizationContext.SetSynchronizationContext(host);
        }
        if (loop.Posts != 0) throw new Exception("Speech needed the game loop to continue");
        Console.WriteLine($"PREPARE_PASS {game} during={duties(0)[0].Id} then={duties(100)[1].Id} read=2 early=0 effects=3 preempted=1 stale=0 shown=2 offline=1 loop_posts=0 model=probe");
    }

    private static void PreparedSpeech(string game, Func<int, Opportunity[]> duties, SlowReader model)
    {
        var (routineId, routineName, pressingId, pressingName, _, _) = Named(game);
        var calm = duties(0);
        var busy = duties(100);
        using var npc = new NpcAgent(game + ".worker");
        using var helper = new NpcAgent(game + ".helper");
        var chat = new Npc.Autonomy.Conversation(npc.Id, "player");
        var scene = new SpeechScene(new SpeechProfile("봄", "침착함", "존댓말"), "player", "민호", routineName.Name + " 중이다") { WhileWorking = true };
        var service = new DialogueService(model);
        int effects = 0;

        void Wait(Func<bool> done, string what)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (!done())
            {
                if (clock.ElapsedMilliseconds > 10000) throw new TimeoutException(what);
                Thread.Sleep(1);
            }
        }
        void Finish(NpcAgent agent, string id)
        {
            if (!agent.TryComplete(agent.CurrentToken, a => a.ActionId == id)) throw new Exception("Lost the work: " + id);
            effects++;
        }
        // The model's slot is released just after its answer, so ask again like a game would on a later frame.
        SpeechTurn Ask()
        {
            SpeechTurn? turn = null;
            Wait(() =>
            {
                turn = npc.TryBeginSpeech(chat, scene, service) ?? throw new Exception("The player got no turn");
                Wait(() => turn.Ready.IsCompleted, "The answer did not finish");
                if (turn.Source != DialogueSource.Busy) return true;
                npc.TryPresentSpeech(turn, chat, scene, out _);
                return false;
            }, "The model stayed busy");
            return turn!;
        }
        void Show(SpeechTurn turn, int call)
        {
            if (!npc.TryPresentSpeech(turn, chat, scene, out var line) || line?.Text != QueueModel.Line(call) || model.Asked.Length != call)
                throw new Exception("Expected exactly one display of generation " + call);
        }
        void SameStart(int read, int asked, string words)
        {
            var messages = model.Asked[asked].Messages!;
            if (!messages.Take(messages.Count - 1).SequenceEqual(model.Read[read]) || messages.Last().Content != words ||
                model.Read[read].Any(m => m.Content.Contains(words)))
                throw new Exception("The prepared start is not the known start of the real prompt");
        }

        if (npc.Pursue(calm, _ => true).Step != PursuitStep.Started || npc.Execution.Current?.ActionId != routineId ||
            helper.Pursue(busy, _ => true).Step != PursuitStep.Started || helper.Execution.Current?.ActionId != pressingId)
            throw new Exception("These are not the duties of " + game);
        var work = npc.CurrentToken;

        // Without a model, or with one that cannot prepare, the game simply goes on.
        if (npc.TryPrepareSpeech(chat, scene, new DialogueService()) || npc.TryPrepareSpeech(chat, scene, new DialogueService(new ProbeModel())))
            throw new Exception("Prepared without a model that can");

        // Reading ahead is silent and changes nothing.
        var remaining = npc.Execution.Current!.Remaining;
        if (!npc.TryPrepareSpeech(chat, scene, service)) throw new Exception("Preparation was refused");
        Wait(() => model.Read.Length == 1, "Preparation did not start");
        if (model.Asked.Length != 0 || chat.Lines.Count != 0 || npc.LastSpokeAt != null || npc.CurrentToken != work ||
            npc.Execution.Current?.Remaining != remaining || npc.Tick != 0 || npc.Journal.LastId != 0)
            throw new Exception("Preparation spoke or changed the game");

        // The model is still reading while both characters work on.
        npc.AdvanceTo(1);
        helper.AdvanceTo(1);
        Finish(helper, pressingId);
        if (npc.CurrentToken != work || npc.Execution.Current?.Remaining != remaining - 1 || model.Stopped || model.Asked.Length != 0)
            throw new Exception("A slow model held up the game");

        // Real words stop the reading. The answer waits until the model is free, not until the preparation is complete.
        var first = pressingName.Name + ", 지금 될까요?";
        chat.Hear("player", first);
        var reply = npc.TryBeginSpeech(chat, scene, service) ?? throw new Exception("The player had to wait for a preparation");
        Wait(() => model.Stopped, "The player did not stop the preparation");
        if (reply.Ready.IsCompleted || model.Asked.Length != 0 || npc.TryPresentSpeech(reply, chat, scene, out _) || chat.Lines.Count != 1)
            throw new Exception("A line appeared early");
        model.Release();
        Wait(() => reply.Ready.IsCompleted, "The answer did not finish");
        Show(reply, 1);
        SameStart(0, 0, first);

        // Prepared again and answered, but the work changes before the line is shown.
        npc.AdvanceTo(2);
        Wait(() => npc.TryPrepareSpeech(chat, scene, service), "Could not prepare again");
        Wait(() => model.Read.Length == 2, "The second preparation did not start");
        var second = routineName.Name + ", 얼마나 남았어요?";
        chat.Hear("player", second);
        var old = Ask();
        if (old.Source != DialogueSource.Model) throw new Exception("Missing answer: " + old.Source);
        SameStart(1, 1, second);
        npc.AdvanceTo(3);
        Finish(npc, routineId);
        if (npc.Pursue(busy, _ => true).Step != PursuitStep.Started || npc.Execution.Current?.ActionId != pressingId) throw new Exception("The work did not change");
        if (npc.TryPresentSpeech(old, chat, scene, out _) || chat.Lines.Last().Text != second) throw new Exception("An answer from the old work was shown");

        scene = scene with { Situation = pressingName.Name + " 중이다" };
        if (npc.TryPrepareSpeech(chat, scene, service)) throw new Exception("Prepared for words that were already said");
        Show(Ask(), 3);
        var now = model.Asked[2].Messages![0].Content;
        if (!now.Contains(scene.Situation) || now.Contains(routineName.Name + " 중이다") || chat.Lines.Any(l => l.Text == QueueModel.Line(2)))
            throw new Exception("The old work survived");
        npc.AdvanceTo(4);
        Finish(npc, pressingId);
        if (npc.TryComplete(work, _ => true) || effects != 3 || model.Read.Length != 2 || chat.Lines.Count != 4 || model.Overlapped)
            throw new Exception("Unexpected effects or model calls");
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

    // The game's own duties, each stopped halfway in four ways. A duty that only names a need nobody has must not pass for a v1.0.0 save.
    private static void SaveVersions(string game, Func<int, Opportunity[]> duties)
    {
        var actor = game + ".saver";
        int legacy = 0, refused = 0, effects = 0;

        NpcAgent Stop(Opportunity duty, string how)
        {
            var npc = new NpcAgent(actor);
            npc.Observe(new Experience(1, 0, "partner", duty.Id, 40, TargetId: actor), 10);
            if (!npc.TryStart(npc.Decide(new[] { duty }), _ => true)) throw new Exception("Duty did not start: " + duty.Id);
            if (how == "paused" && !npc.TryPause(npc.CurrentToken) || how == "retry" && !npc.TryFail(npc.CurrentToken, "missed"))
                throw new Exception("Duty did not stop: " + how);
            return npc;
        }

        string Finish(NpcAgent npc, Opportunity duty)
        {
            if (npc.Execution.Suspended != null && !npc.TryResume(npc.SuspendedToken, _ => true)) throw new Exception("Not resumed");
            if (npc.Execution.Current!.Phase == ActionPhase.AwaitingConsent && !npc.TryApprove(npc.CurrentToken, _ => true)) throw new Exception("Not approved");
            if (npc.Execution.Current!.Phase == ActionPhase.RetryWait)
            {
                npc.AdvanceTo(npc.Tick + npc.Execution.Current.RetryIn);
                if (!npc.TryRetry(npc.CurrentToken, _ => true)) throw new Exception("Not retried");
            }
            npc.AdvanceTo(npc.Tick + npc.Execution.Current!.Remaining);
            var token = npc.CurrentToken;
            if (!npc.TryComplete(token, a => a.ActionId == duty.Id && a.TargetId == duty.TargetId) || npc.TryComplete(token, _ => true))
                throw new Exception("Lost or repeated effect");
            effects++;
            return npc.Execution.Version + " " + npc.Tick + " " + npc.Execution.Last + " " + npc.Trust.Get("partner") + " " + npc.Execution.Cooldowns.Count();
        }

        void Refuse(AgentSnapshot bad, string who)
        {
            try { NpcAgent.Restore(game, who, PortSave.RoundTrip(bad)).Dispose(); }
            catch (InvalidDataException) { refused++; return; }
            throw new Exception("A save with the wrong version or owner was opened");
        }

        var jobs = duties(100);
        foreach (var job in new[] { jobs[0], jobs[1] })
        foreach (var how in new[] { "running", "paused", "retry", "consent" })
        {
            var plain = job with { Goal = job.Goal with { StartsAt = 0, Until = null }, Policy = job.Policy! with { MaxRetries = 1, NeedsConsent = how == "consent" } };
            var serving = plain with { Policy = plain.Policy! with { Serves = new Relief("calm", 80) } };
            var ends = new List<string>();
            foreach (var duty in new[] { plain, serving })
            {
                using var live = Stop(duty, how);
                var saved = PortSave.RoundTrip(live.Capture(game));
                var (late, paused) = (live.CurrentToken, live.SuspendedToken);
                bool raised = duty == serving;
                if (saved.Version != (raised ? 3 : 2) || saved.FindV100Losses().Count != (raised ? 1 : 0)) throw new Exception("Wrong save version: " + how);
                ends.Add(Finish(live, duty));
                // The older number for the same contents, as source builds before 1.0.1 wrote it.
                foreach (var file in raised ? new[] { saved, saved with { Version = 2 } } : new[] { saved })
                {
                    using var loaded = NpcAgent.Restore(game, actor, file);
                    if (loaded.TryCancel(late) || loaded.TryCancel(paused)) throw new Exception("A token from before the load worked");
                    if (loaded.Capture(game).Version != saved.Version) throw new Exception("Saving again kept the wrong number");
                    ends.Add(Finish(loaded, duty));
                    if (loaded.Capture(game).Version != 2) throw new Exception("Finished work still needs the new format");
                    if (file.Version != saved.Version) legacy++;
                }
                Refuse(saved, actor + ".other");
                Refuse(raised ? saved with { Version = 1, Recollections = null } : saved with { Version = 3 }, actor);
            }
            if (ends.Distinct().Count() != 1) throw new Exception($"Loading changed {job.Id}, {how}: {string.Join(" | ", ends)}");
            using var learning = Stop(serving with { Policy = serving.Policy! with { Teaches = job.Id } }, how);
            Refuse(learning.Capture(game) with { Version = 2 }, actor);
        }
        Console.WriteLine($"SAVE_VERSION_PASS {game} duties={jobs[0].Id},{jobs[1].Id} states=4 legacy_read={legacy} refused={refused} effects={effects}");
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
