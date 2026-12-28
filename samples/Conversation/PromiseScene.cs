using System.Text.Json;
using Npc.Autonomy;
using Npc.Decision;
using Npc.Execution;

// 민호(플레이어)와 다미(NPC)가 비질하는 누리에게 일을 부탁한다. 누리가 제안한 시각에 두 사람이 동의하면 그때 실제로 한다.
// 부탁마다 다른 분기나 대사는 없다. 플레이어의 동의만 버튼에서 온다.
internal static class PromiseScene
{
    private const string Player = "player";
    private static readonly SpeechProfile Nuri = new("누리", "부지런하지만 낯을 가리는 여관 직원", "부드러운 존댓말");
    private static readonly Opportunity[] Jobs = { Job("sweep", "yard", 40, 4), Job("storage", "warehouse", 30, 2), Job("laundry", "blankets", 30, 2) };

    private static Opportunity Job(string id, string target, int score, int ticks) =>
        new(id, target, new("work", 0), _ => Evaluation.Allow(score, "useful"), new ActionPolicy(ticks));

    private static SpeechLabel? Names(SpeechSubject subject) => subject switch
    {
        { Kind: SpeechSubjectKind.Action, Id: "sweep" } => new("비질"),
        { Kind: SpeechSubjectKind.Action, Id: "storage" } => new("창고", SpeechLabelForm.Place),
        { Kind: SpeechSubjectKind.Action, Id: "laundry" } => new("이불 빨래"),
        { Kind: SpeechSubjectKind.Time, Id: "4" } => new("점심"),
        { Kind: SpeechSubjectKind.Time, Id: "6" } => new("저녁"),
        _ => null
    };

    /// <summary>표시한 말의 수를 돌려준다. 모델이 없으면 0이고 행동은 같다.</summary>
    public static async Task<int> Run(DialogueService service, bool offline)
    {
        int said = 0;
        var log = new List<string>();
        var agenda = new SharedAgenda();
        var book = new PromiseBook(agenda);
        var nuri = new NpcAgent("nuri");
        using var dami = new NpcAgent("dami");
        var others = new Dictionary<string, NpcAgent> { [dami.Id] = dami };

        void Note(string text)
        {
            log.Add(text);
            Console.WriteLine($"[{agenda.Tick}] {text}");
        }
        async Task Say(Conversation chat, SpeechAnswer? answer)
        {
            var scene = new SpeechScene(Nuri, chat.Second, chat.Second == Player ? "민호" : "다미", "여관 마당에서 일하는 중이다")
                { WhileWorking = true, Facts = new SpeechFacts(Names) { Answer = answer } };
            var turn = nuri.TryBeginSpeech(chat, scene, service);
            if (turn == null) return;
            await turn.Ready;
            if (!nuri.TryPresentSpeech(turn, chat, scene, out var line)) return;
            said++;
            Console.WriteLine($"누리  {line!.Text}");
        }
        // 대화 메뉴나 해석기가 확정한 부탁이 들어오는 곳. 누가 무엇을 부탁하든 같다.
        async Task Ask(string who, string action, string target, string text, Func<Deal, bool> confirms)
        {
            var chat = new Conversation(nuri.Id, who);
            chat.Hear(who, text);
            var reply = book.Offer(nuri, new JobOffer(book.LastId + 1, who, nuri.Id, action, target), Jobs, _ => true);
            Note($"{who} {action} {reply.Status}");
            await Say(chat, reply.Speech);
            if (reply.Deal is not { Stage: DealStage.Countered } counter) return;

            if (!confirms(counter))
            {
                book.Withdraw(counter.Offer.Id, who, nuri);
                return;
            }
            chat.Hear(who, "좋아요, 그때 부탁해요.");
            reply = book.Agree(counter, who, nuri, Jobs);
            Note($"{who} {action} {reply.Status}@{reply.Deal?.StartsAt}");
            await Say(chat, reply.Speech);
        }

        nuri.TryStart(nuri.Decide(new[] { Jobs[0] }), _ => true);
        for (int tick = 0; tick <= 8; tick++)
        {
            nuri.AdvanceTo(tick);
            dami.AdvanceTo(tick);
            agenda.AdvanceTo(tick);
            if (nuri.Execution.Current is { Remaining: 0 } && nuri.TryComplete(nuri.CurrentToken, _ => true)) Note("nuri finished " + nuri.LastDeed!.ActionId);
            foreach (var end in book.Settle(nuri))
            {
                Note($"{end.Deal.Offer.Requester} {end.Deal.Offer.ActionId} {end.End}");
                if (end.Deed != null && others.TryGetValue(end.Deal.Offer.Requester, out var npc)) npc.ObserveDeed(npc.Journal.LastId + 1, end.Deed, 20);
            }
            if (book.Due(nuri.Id) is { } due) Note($"nuri {book.Begin(due.Offer.Id, nuri, Jobs, _ => true).Status} {due.Offer.ActionId}");
            if (tick == 1) await Ask(Player, "storage", "warehouse", "창고에 같이 가 줄래요?",
                counter => counter.StartsAt <= 4);   // 민호는 점심까지면 좋다고 버튼을 누른다.
            if (tick == 2) await Ask(dami.Id, "laundry", "blankets", "이불 빨래를 부탁해도 될까요?",
                counter => dami.WouldAgree(counter, Jobs[2]));
            if (tick != 5) continue;

            // 한 약속은 하는 중이고 다른 약속은 기다리는 중이다. 셋을 같은 시점에 저장한다.
            var (self, plans, deals) = (Copy(nuri.Capture("inn")), Copy(agenda.Capture()), Copy(book.Capture()));
            nuri.Dispose();
            nuri = NpcAgent.Restore("inn", "nuri", self);
            agenda = SharedAgenda.Restore(plans);
            book = PromiseBook.Restore(deals, agenda, nuri);
        }
        nuri.Dispose();
        const string expected = "player storage Countered,player storage Booked@4,dami laundry Countered,dami laundry Booked@6,nuri finished sweep,nuri Started storage," +
            "nuri finished storage,player storage Kept,nuri Started laundry,nuri finished laundry,dami laundry Kept";
        if (string.Join(",", log) != expected || dami.Trust.Get("nuri") != 70 || offline && said != 0) throw new Exception("A promise was not carried out: " + string.Join(",", log));
        Console.WriteLine($"PROMISE_SCENE_PASS shown={said} promised=2 kept=2");
        return said;
    }

    private static T Copy<T>(T state) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(state))!;
}
