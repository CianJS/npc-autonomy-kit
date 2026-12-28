using Npc.Autonomy;
using Npc.Decision;
using Npc.Execution;

// 게임은 이름과 공개 범위만 정한다. 거절하는 문장이나 이유를 적은 문장은 없다. 플레이어와 NPC의 부탁을 같은 코드로 처리한다.
internal static class ReasonScene
{
    private const string Player = "player", Dami = "dami";
    private static readonly SpeechProfile Nuri = new("누리", "부지런하지만 낯을 가리는 여관 직원", "부드러운 존댓말");
    private static readonly Opportunity Spa = new("spa", null, new("rest", 0), _ => Evaluation.Allow(60, "open"), new ActionPolicy(3));
    private static readonly Opportunity Sweep = new("sweep", "yard", new("work", 0), _ => Evaluation.Allow(10, "dusty"), new ActionPolicy(9));
    // 여덟 시 전에 끝내야 하는 창고 일이라 온천에 다녀온 뒤로 미룰 수 없다.
    private static readonly Opportunity Storage = new("storage", "warehouse", new("order", 0, Until: 8), _ => Evaluation.Allow(30, "boxes"), new ActionPolicy(4));
    private static readonly Opportunity[] Known = { Spa, Sweep, Storage };

    // 온천은 다미에게 아직 비밀이다.
    private static SpeechLabel? Names(SpeechSubject subject, string listener) => subject switch
    {
        { Kind: SpeechSubjectKind.Action, Id: "storage" } => new("창고", SpeechLabelForm.Place),
        { Kind: SpeechSubjectKind.Action, Id: "spa" } => listener == Dami ? null : new("온천", SpeechLabelForm.Place),
        { Kind: SpeechSubjectKind.Action, Id: "sweep" } => new("비질"),
        _ => null
    };

    /// <summary>표시한 말을 순서대로 돌려준다. 모델이 없으면 판단만 하고 비어 있다.</summary>
    public static async Task<IReadOnlyList<string>> Run(DialogueService service, bool offline)
    {
        var said = new List<string>();
        var agenda = new SharedAgenda();
        using var nuri = new NpcAgent("nuri");
        agenda.TryPlan(1, Spa.Id, nuri.Id, 2, 12);
        if (!nuri.TryStart(nuri.Decide(new[] { Sweep }), _ => true)) throw new Exception("Nothing to do.");

        async Task Say(Conversation chat, SpeechAnswer? answer, string name)
        {
            // 장면의 설명에는 상대가 몰라도 되는 일정을 적지 않는다.
            var scene = new SpeechScene(Nuri, chat.Second, name, "여관 마당에서 일하는 중이다")
            {
                WhileWorking = true,
                Facts = new SpeechFacts(s => Names(s, chat.Second)) { Answer = answer }
            };
            var turn = nuri.TryBeginSpeech(chat, scene, service);
            if (turn == null) return;
            await turn.Ready;
            if (!nuri.TryPresentSpeech(turn, chat, scene, out var line)) return;
            said.Add(line!.Text);
            Console.WriteLine($"누리  {line.Text}");
        }
        async Task<RequestDecision> Ask(Conversation chat, string name, int urgency, params string[] followUps)
        {
            string text = urgency >= 90 ? "큰일이에요. 지금 창고에 꼭 와 주세요!" : "지금 창고에 같이 가요.";
            Console.WriteLine($"{name}  {text}");
            chat.Hear(chat.Second, text);
            var request = new AgendaRequest(Storage, chat.Second, urgency);
            nuri.TryAnswer(agenda, request, Known, _ => true, out var decision);
            Console.WriteLine($"[판단] {decision.Answer} ({decision.Reason})");
            await Say(chat, new SpeechAnswer(decision, agenda, request, Known), name);
            foreach (var next in followUps)
            {
                Console.WriteLine($"{name}  {next}");
                chat.Hear(chat.Second, next);
                await Say(chat, null, name);   // 방금 전한 답은 이 대화가 기억한다.
            }
            return decision;
        }

        var player = new Conversation(nuri.Id, Player);
        var dami = new Conversation(nuri.Id, Dami);
        var refused = await Ask(player, "민호", 0, "왜요?");
        var hidden = await Ask(dami, "다미", 0, "왜요?");
        if (refused.Answer != RequestAnswer.Decline || hidden.Answer != RequestAnswer.Decline || nuri.Execution.Current?.ActionId != Sweep.Id ||
            agenda.Find(1) == null) throw new Exception("Talking about a refusal changed something.");
        var accepted = await Ask(player, "민호", 90);
        if (accepted.Answer != RequestAnswer.Accept || nuri.Execution.Current?.ActionId != Storage.Id || agenda.Find(1) != null)
            throw new Exception("The urgent request was not carried out.");
        if (offline && said.Count != 0) throw new Exception("Unexpected speech.");
        Console.WriteLine($"REASON_SCENE_PASS shown={said.Count} declined=2 accepted=1");
        return said;
    }
}
