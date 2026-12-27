using System.Diagnostics;
using System.Text.Json;
using Npc.Autonomy;
using Npc.Decision;
using Npc.Execution;

// 거절할 기준과 후보, 화났을 때의 문장은 이 게임이 정한다. 키트는 일정과 동의, 이의를 낸 기록과 거절 횟수를 지킨다.
internal static class OwnPlanScene
{
    private const string Player = "player";
    private const long Errand = 8;   // 창고를 정리하는 데 걸리는 시간

    public static async Task Run(DialogueService service, bool offline, bool verify)
    {
        int shown = await Calm(service, offline, verify);
        long refused = Angry();
        if (verify && shown != (offline ? 0 : 1)) throw new Exception("Unexpected speech results.");
        Console.WriteLine($"OWN_PLAN_SCENE_PASS shown={shown} insisted=1 refused={refused} alone=1 together=1");
    }

    private static async Task<int> Calm(DialogueService service, bool offline, bool verify)
    {
        Console.WriteLine("[평온한 날]");
        var agenda = new SharedAgenda();
        using var nuri = new NpcAgent("nuri");
        using var dami = new NpcAgent("dami");
        Live(nuri, agenda, 0);
        if (!agenda.TryPlan(1, "spa", nuri.Id, 6, 16) || !agenda.TryInviteGuest(1, nuri.Id, dami.Id) || !agenda.TryRespond(1, dami.Id, true))
            throw new Exception("Missing plan.");
        Console.WriteLine("누리가 저녁에 온천에 가기로 하고 다미를 초대합니다. 다미가 수락합니다.");

        if (Order(dami, agenda) != null || agenda.Find(1) is not { Insisted: false } spa || spa.Includes(dami.Id))
            throw new Exception("Taking a guest away must not use up the organizer's objection.");
        Console.WriteLine("민호가 다미를 창고로 데려갑니다. 누리는 혼자라도 갈 생각입니다.");

        const string request = "누리 씨도 지금 창고 정리하러 같이 가요.";
        if (Order(nuri, agenda) != "own_plan" || nuri.Execution.Current?.ActionId != "sweep") throw new Exception("Expected one objection.");
        Console.WriteLine($"민호  {request}\n누리는 한 번 거절하고 마당을 마저 씁니다.");
        int shown = 0;
        if (!offline)
        {
            var chat = new Conversation(nuri.Id, Player);
            chat.Hear(Player, request);
            var scene = new SpeechScene(new("누리", "부지런하지만 낯을 가리는 여관 직원", "부드러운 존댓말"), Player, "민호",
                "오늘 저녁에 온천에 가려고 마당을 서둘러 쓸고 있다", Intent: "온천에 가기로 해서 창고에는 못 간다고 거절",
                RequestOutcome: CommandResult.Refused) { WhileWorking = true };
            var timer = Stopwatch.StartNew();
            var turn = nuri.TryBeginSpeech(chat, scene, service) ?? throw new Exception("No speech.");
            await turn.Ready;
            if (nuri.TryPresentSpeech(turn, chat, scene, out var line, text => text.Contains("온천"))) shown++;
            if (verify) Console.WriteLine($"SPEECH stage=own-plan source={turn.Source} shown={shown == 1} ms={timer.ElapsedMilliseconds}");
            if (line != null) Console.WriteLine($"누리  {line.Text}");
        }

        using var loaded = Reload(ref agenda, nuri);
        if (agenda.Find(1) is not { Insisted: true }) throw new Exception("Lost the plan or its objection.");
        if (Order(loaded, agenda) != null || loaded.Execution is not { Current.ActionId: "storage", Suspended: null } || agenda.Find(1) != null
            || Order(loaded, agenda) != "busy")
            throw new Exception("The second request must be followed.");
        Console.WriteLine("불러온 뒤 민호가 다시 부탁하자 누리는 온천을 포기하고 따라나섭니다.");
        return shown;
    }

    // 달라진 것은 감정과 신뢰뿐이다.
    private static long Angry()
    {
        Console.WriteLine("[화가 난 날]");
        var agenda = new SharedAgenda();
        using var nuri = new NpcAgent("nuri");
        nuri.Observe(new(1, 0, Player, "insult", 80, TargetId: nuri.Id), trustDelta: -30, feeling: new("anger", 90, 2));
        agenda.TryPlan(1, "spa", nuri.Id, 6, 16);
        Live(nuri, agenda, 0);
        Live(nuri, agenda, 6);
        for (int i = 0; i < 3; i++)
            if (Order(nuri, agenda) != "angry" || Join(nuri, agenda, 1) || agenda.Find(1)!.Insisted ||
                nuri.Execution is not { Current.ActionId: "spa", Suspended.ActionId: "sweep" })
                throw new Exception("An angry organizer gave in.");
        Console.WriteLine("누리가 비질을 멈추고 온천으로 나섭니다. 민호가 세 번 부르고 세 번 따라붙지만 모두 거절합니다.\n누리  오늘은 저 혼자 다녀올게요.");
        Return(nuri, agenda, 1, together: false);
        Console.WriteLine("누리가 혼자 온천에 다녀옵니다.");

        using var later = Reload(ref agenda, nuri);
        agenda.AdvanceTo(48);
        later.AdvanceTo(48);
        agenda.TryPlan(2, "spa", later.Id, 50, 60);
        if (later.Emotions.Get(Player, "anger") != 0 || Join(later, agenda, 2)) throw new Exception("Distrust was forgotten.");
        long refused = later.Recollections["refused"].Count;
        Console.WriteLine($"이틀 뒤 화는 풀렸지만 믿음은 돌아오지 않았습니다.\n누리  아직은 같이 가고 싶지 않아요. 벌써 {refused}번째 말씀드려요.");

        later.Observe(new(later.Journal.LastId + 1, 48, Player, "apology", 60, TargetId: later.Id), trustDelta: 40);
        if (refused != 7 || Grudge(later) != null || !agenda.TryInviteGuest(2, later.Id, Player) || !agenda.TryRespond(2, Player, true)) throw new Exception("Not invited again.");
        Live(later, agenda, 50);
        Return(later, agenda, 2, together: true);
        Console.WriteLine("민호가 사과하자 누리가 먼저 초대합니다. 두 사람이 함께 온천에 다녀옵니다.");
        return refused;
    }

    // 끝까지 거절할 이유다. 부탁과 합류에 같이 쓴다.
    private static string? Grudge(NpcAgent npc) => npc.Emotions.Get(Player, "anger") >= 40 ? "angry"
        : npc.Trust.Get(Player) < 40 ? "distrust" : null;

    // 민호가 창고 일을 부탁한다. 따라나서면 null, 아니면 따라나서지 않은 이유다.
    private static string? Order(NpcAgent npc, SharedAgenda agenda)
    {
        if (npc.Execution.Current?.ActionId == "storage") return "busy";   // 이미 하는 일을 또 부탁하면 이의도 횟수도 쓰지 않는다.
        long until = npc.Tick + Errand;
        var own = agenda.Capture().Activities.FirstOrDefault(a => a.Organizer == npc.Id && !a.Insisted
            && a.StartsAt < until && npc.Tick < a.Until);
        string? refusal = Grudge(npc) ?? (own != null ? "own_plan" : null);
        if (refusal != null)
        {
            // 거절할 때는 하던 일을 건드리지 않는다.
            if (refusal == "own_plan") agenda.TryMarkInsisted(own!.Id, npc.Id);
            CountRefusal(npc);
            return refusal;
        }

        // 일하는 중에는 새 일을 맡을 수 없으므로 하던 일을 멈춘다. 멈춰 둘 자리는 하나라서 전에 멈춘 일은 거둔다.
        if (npc.Execution.Current is { Phase: ActionPhase.Running }) npc.TryCancel(npc.SuspendedToken, "ordered");
        bool paused = npc.TryPause(npc.CurrentToken);
        var storage = new Opportunity("storage", null, new("order", 0), _ => Evaluation.Allow(50, "agreed"), new ActionPolicy(Errand));
        var plan = npc.Decide(new[] { storage }, request: "storage", requester: Player);
        if (!npc.TryStart(plan, _ => true))
        {
            npc.Invalidate();   // 시작하지 못한 부탁을 비워야 다음 일을 고를 수 있다.
            if (paused) npc.TryResume(npc.SuspendedToken, _ => true);
            if (plan.Decision.Command == CommandResult.Refused) CountRefusal(npc);   // 다투는 사이라 키트가 conflict로 거절했다.
            return plan.Decision.Command == CommandResult.Accepted ? "invalid" : plan.Decision.Reason;
        }

        // 따라나선 뒤에 멈춘 일과 겹친 일정을 비운다. 손님이면 자기만 빠지고 주인이면 일정을 없앤다.
        npc.TryCancel(npc.SuspendedToken, "ordered");
        while (agenda.FindConflict(npc.Id, npc.Tick, until) is { } missed)
            if (!agenda.TryWithdraw(missed.Id, npc.Id)) agenda.TryCancel(missed.Id);
        return null;
    }

    // 초대받지 않은 민호가 따라붙는다. 주인이 받아 준 뒤에만 동행이다.
    private static bool Join(NpcAgent owner, SharedAgenda agenda, long id)
    {
        bool welcome = Grudge(owner) == null;
        if (!agenda.TryRequestJoin(id, Player) || !agenda.TryAnswerJoin(id, owner.Id, Player, welcome)) throw new Exception("No request to answer.");
        if (!welcome) CountRefusal(owner);
        return agenda.Find(id)!.Includes(Player);
    }

    // 횟수는 일지와 따로 남으므로 중요도는 0으로 둔다.
    // 게임에 사건 순번이 따로 있으면 LastId + 1 대신 그 순번을 쓴다. 섞어 쓰면 다음 사건을 놓칠 수 있다.
    private static void CountRefusal(NpcAgent npc) =>
        npc.Remember("refused", new(npc.Journal.LastId + 1, npc.Tick, Player, "refused", 0, TargetId: npc.Id));

    // 평소에는 마당을 쓸고, 일정이 시작되면 비질을 멈추고 스스로 온천에 간다.
    private static void Live(NpcAgent npc, SharedAgenda agenda, long tick)
    {
        agenda.AdvanceTo(tick);
        npc.AdvanceTo(tick);
        var jobs = new List<Opportunity> { new("sweep", "yard", new("work", 0), _ => Evaluation.Allow(50, "dusty"), new ActionPolicy(9)) };
        if (agenda.FindConflict(npc.Id, tick, tick + 1) is { } plan)
            jobs.Add(new(plan.ActionId, null, new("plan", 20), _ => Evaluation.Allow(50, "planned"), new ActionPolicy(3)));
        npc.Pursue(jobs, _ => true);
    }

    // 온천에서 돌아온 뒤에 일정을 마친다.
    private static void Return(NpcAgent npc, SharedAgenda agenda, long id, bool together)
    {
        Live(npc, agenda, npc.Tick + 3);
        if (!npc.TryComplete(npc.CurrentToken, a => a.ActionId == "spa") || !agenda.TryComplete(id, a => a.Includes(Player) == together))
            throw new Exception("The visit did not finish.");
    }

    private static NpcAgent Reload(ref SharedAgenda agenda, NpcAgent npc)
    {
        var json = JsonSerializer.Serialize(new Save(agenda.Capture(), npc.Capture("inn")));
        var saved = JsonSerializer.Deserialize<Save>(json)!;
        agenda = SharedAgenda.Restore(saved.Agenda);
        return NpcAgent.Restore("inn", npc.Id, saved.Npc);
    }

    private sealed record Save(SharedAgendaSnapshot Agenda, AgentSnapshot Npc);
}
