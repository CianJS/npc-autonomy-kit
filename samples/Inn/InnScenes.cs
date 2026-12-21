using System.Text.Json;
using Npc.Autonomy;
using Npc.Decision;
using Npc.Execution;
using Npc.Memory;

namespace Inn;

public sealed record InnResult(string[] Lines, string FirstJob, int Refusals, int Served, int Trust, int GiftMentions,
    string State, DialogueSource[] Sources);

/// <summary>
/// 작은 여관의 직원 누리를 따라가는 세 장면. 플레이어는 주인 고담이다. 누리의 행동은 WorkBoard·Pursue·TryComplete로,
/// 말은 확정한 사실과 승인된 짧은 표현 후보로 만든다. 모델이 느리거나 없어도 행동·기억·관계는 같고 표현만 기본 후보로 바뀐다.
/// </summary>
public static class InnScenes
{
    private const string GameId = "inn-scenes";
    private const string Staff = "nuri";
    private const string Owner = "godam";
    private const string Colleague = "dami";
    private const string Asked = "asked:godam";
    private const string Refused = "refused:godam";
    private const string Agreed = "agreed:godam";
    private const string Helped = "helped:godam";
    private const string Gift = "gift:godam";
    private const string Suggest = "suggest:counter";

    private static DialogueTopic Topic(string key, string feeling, Func<DialogueContext, DialogueLine?> compose) =>
        new(key, feeling, "outgoing", compose);

    private static DialogueLine Line(string fact, string scene, string voice, string first, string second) =>
        new(fact, new DialoguePrompt(scene, voice, first, second));

    private static string Times(long count) => count switch
    {
        1 => "한",
        2 => "두",
        3 => "세",
        4 => "네",
        5 => "다섯",
        6 => "여섯",
        _ => count.ToString()
    };

    private static string Nth(long count) => count == 1 ? "첫" : Times(count) + " 번째";

    public static async Task<InnResult> RunAsync(DialogueService service, bool playerGreets, bool playerHelps,
        Func<IReadOnlyList<string>, bool>? answer = null)
    {
        ArgumentNullException.ThrowIfNull(service);
        var lines = new List<string>();
        var sources = new List<DialogueSource>();
        var board = new WorkBoard();
        var nuri = new NpcAgent(Staff, board: board);
        using var dami = new NpcAgent(Colleague, board: board);
        var refusalIds = new List<long>();
        long nuriEvents = 0;
        int dirty = 3, served = 0, giftMentions = 0, helpedServes = 0, servedAfterDeal = 0;
        bool guestSeated = false, agreed = false, helping = false;
        string firstJob = "";

        int Count(string key) => nuri.Recollections.TryGetValue(key, out var memory) ? (int)memory.Count : 0;

        // 게임 세계가 지금도 그 일을 허용하는지 읽기만 한다.
        bool Valid(Activity job) => job.ActionId switch
        {
            "greet" => !guestSeated,
            SharedShift.Tidy => dirty > 0,
            Suggest => !agreed,
            _ => true
        };

        async Task<bool> Say(NpcAgent speaker, string name, string listener, DialogueTopic topic)
        {
            var turn = speaker.TryBeginDialogue(listener, true, new[] { topic }, service);
            if (turn == null) return false;
            await turn.Ready;
            if (!speaker.TryPresentDialogue(turn, listener, true, out var line) || line == null)
                throw new InvalidOperationException("A prepared line could not be shown.");
            lines.Add(name + ": " + line.Text);
            sources.Add(line.Source);
            return true;
        }

        // 1. 고담(플레이어)이 맡은 일을 피해 누리가 남은 일을 스스로 고른다.
        lines.Add("— 첫째 장면 · 장날 아침 —");
        bool foodOnTable = playerGreets;
        string ownerTask = playerGreets ? "guest:1" : "tray:1";
        string sharedKey = playerGreets ? "greeted:godam" : "carried:godam";
        if (playerGreets)
        {
            lines.Add("(수제비는 이미 상에 올라 있다. 장 보러 온 손님이 들어서자 고담이 먼저 나간다.)");
            lines.Add("고담: 어서 오세요! 창가 자리로 앉으시지요.");
        }
        else lines.Add("(고담이 김 오르는 수제비 쟁반을 들고 나오는데, 장 보러 온 첫 손님이 문간에 들어선다.)");
        using (board.TryReserve(ownerTask, Owner) ?? throw new InvalidOperationException("The owner's task was taken."))
        {
            Opportunity[] opening =
            {
                new("carry", "tray:1", new Goal("hall", 10),
                    _ => foodOnTable ? Evaluation.Block("already served") : Evaluation.Allow(70, "food ready"),
                    new ActionPolicy(Duration: 1)),
                new("greet", "guest:1", new Goal("hall", 10),
                    _ => guestSeated ? Evaluation.Block("seated") : Evaluation.Allow(60, "guest at the door"),
                    new ActionPolicy(Duration: 1)),
                new(SharedShift.Tidy, "bowls", new Goal("tidy", 0),
                    _ => dirty > 0 ? Evaluation.Allow(35, "empty bowls") : Evaluation.Block("clear"),
                    new ActionPolicy(Duration: 1))
            };
            if (nuri.Pursue(opening, Valid).Step != PursuitStep.Started)
                throw new InvalidOperationException("The staff found nothing to do.");
            firstJob = nuri.Execution.Current!.ActionId;
            var token = nuri.CurrentToken;
            nuri.AdvanceTo(nuri.Tick + 1);
            if (!nuri.TryComplete(token, Valid)) throw new InvalidOperationException("The first job was not confirmed.");
            if (firstJob == "greet")
            {
                lines.Add("(누리가 손님을 창가로 모시고 보리차를 따른다. 그사이 고담이 수제비를 내려놓는다.)");
                foodOnTable = true;
            }
            else
            {
                dirty = 0;
                lines.Add("(누리는 앞 손님이 남긴 빈 그릇을 걷고 창가 상을 닦는다.)");
            }
            guestSeated = true;
        }
        nuri.Remember(sharedKey, new Experience(++nuriEvents, nuri.Tick, Owner,
            playerGreets ? "greeted-guest" : "carried-food", 30));
        await Say(nuri, "누리", Owner, Topic(sharedKey, "warm", _ => firstJob == "greet"
            ? Line("창가 손님은 제가 맡을게요.", "주인이 음식을 내는 사이 손님을 자리로 모셨다.",
                "밝은 존댓말", "주문 받아 올게요.", "보리차는 더 채워 둘게요.")
            : Line("창가 상 비워 뒀어요.", "주인이 손님을 맞는 사이 빈 그릇을 치우고 상을 닦았다.",
                "차분한 존댓말", "그리로 모시면 돼요.", "바로 앉으셔도 돼요.")));
        lines.Add("고담: 손발이 척척 맞는구나.");
        nuri.AdvanceTo(nuri.Tick + 1);

        // 2. 붐비는 점심: 혼자 서빙을 거듭한 경험이 도움 요청을 만든다. 거절은 누리가 직접 센다.
        lines.Add("— 둘째 장면 · 장날 점심 —");
        var requestTopic = Topic(Asked, "hurt", _ => Count(Refused) == 0
                ? Line("사장님, 손님이 밀려요.", "장부를 보는 주인에게 서빙을 도와 달라고 처음 부탁한다.",
                    "다급한 존댓말", "이 상만 같이 들어 주세요.", "잠깐만 손 좀 빌려 주세요.")
                : Line("사장님, 한 번만 더 부탁드려요.",
                    "앞서 " + Times(Count(Refused)) + " 번 거절당한 뒤 다시 도움을 청한다.",
                    "조심스러운 존댓말", "두 상이 한꺼번에 나왔어요.", "이번 것만 같이 들어 주세요."));
        var counterTopic = Topic(Refused, "hurt", context =>
            Line("그럼 계산대에서 장부 보면서 셈만 받아 주실래요?", "도움을 " + Times(context.Memory.Count) + " 번 거절한 주인에게 다른 방법을 제안한다.",
                "차분한 존댓말", "상은 제가 다 낼게요.", "나르는 건 제가 할게요."));
        var helpedTopic = Topic(Helped, "warm", _ => Count(Refused) > 0
            ? Line("둘이 드니까 금방이네요.", "거절했던 주인이 사과하고 함께 서빙했다.",
                "누그러진 존댓말", "아까 일은 괜찮아요.", "다음에도 이렇게 해요.")
            : Line("같이 드니까 금방이네요.", "주인이 부탁을 받아 함께 서빙했다.",
                "밝은 존댓말", "고마워요, 사장님.", "덕분에 한숨 돌렸어요."));

        string Solo() => agreed ? "(고담이 계산대에서 셈을 받는 사이, 누리가 " + Nth(served) + " 상을 낸다.)"
            : refusalIds.Count > 0 ? "(누리가 혼자 " + Nth(served) + " 상을 낸다. 고담은 장부에서 눈을 떼지 못한다.)"
            : served == 1 ? "(누리가 첫 국밥 상을 낸다. 문간으로 손님이 계속 들어선다.)"
            : "(주문이 밀린다. 누리가 혼자 " + Nth(served) + " 상까지 낸다.)";

        Opportunity[] HallDuties()
        {
            int refusals = refusalIds.Count; // 아직 풀리지 않은 거절만 판단에 쓴다.
            var duties = new List<Opportunity>();
            foreach (var option in SharedShift.Duties(nuri, Owner, "table:" + (served + 1), waiting: 2, bowlsDirty: dirty > 0))
                duties.Add(option.Id == SharedShift.AskFor(Owner) && refusals >= 2
                    ? option with { Evaluate = _ => Evaluation.Refuse("asked enough") }
                    : option);
            duties.Add(new Opportunity(Suggest, Owner, new Goal("hall", 10),
                _ => refusals >= 2 && !agreed ? Evaluation.Allow(55, "lighten the load") : Evaluation.Block("not needed"),
                new ActionPolicy(Duration: 1, Cooldown: SharedShift.SupportGap)));
            return duties.ToArray();
        }

        async Task<string> Round()
        {
            if (nuri.Pursue(HallDuties(), Valid).Step != PursuitStep.Started)
                throw new InvalidOperationException("The staff found nothing to do.");
            var job = nuri.Execution.Current!.ActionId;
            var token = nuri.CurrentToken;
            nuri.AdvanceTo(nuri.Tick + 1);
            bool shared = helping && job == SharedShift.Serve;
            long eventId = job == SharedShift.Serve ? ++nuriEvents : 0;
            if (!SharedShift.Finish(nuri, token, Valid, Owner, shared, eventId))
                throw new InvalidOperationException("A finished job was not confirmed.");
            switch (job)
            {
                case SharedShift.Serve:
                    served++;
                    dirty++;
                    if (agreed) servedAfterDeal++;
                    if (!shared)
                    {
                        lines.Add(Solo());
                        break;
                    }
                    // 약속이 아니라 실제로 함께 낸 뒤에만 도움과 화해를 기억하고, 남은 거절을 해결된 일로 닫는다.
                    helpedServes++;
                    lines.Add("(누리와 고담이 국밥을 나눠 들고 " + Nth(served) + " 상을 낸다.)");
                    nuri.Remember(Helped, new Experience(++nuriEvents, nuri.Tick, Owner, "served-together", 40,
                        TargetId: Staff), refusalIds.Count > 0 ? 10 : 5, new EmotionChange("warm", 30, 1));
                    foreach (var refusal in refusalIds)
                        nuri.Observe(new Experience(++nuriEvents, nuri.Tick, Owner, "made-amends", 30, TargetId: Staff),
                            resolves: refusal);
                    refusalIds.Clear();
                    await Say(nuri, "누리", Owner, helpedTopic);
                    break;
                case SharedShift.Tidy:
                    lines.Add("(빈 그릇이 " + dirty + "개까지 쌓이자 누리가 잠깐 손을 돌려 걷어 낸다.)");
                    dirty = 0;
                    break;
                case Suggest:
                    lines.Add("(장부와 문간 사이를 오가는 고담 곁으로 누리가 다가간다.)");
                    await Say(nuri, "누리", Owner, counterTopic);
                    lines.Add("고담: 그래, 계산대라면 장부 보면서도 하겠다.");
                    agreed = true;
                    nuri.Remember(Agreed, new Experience(++nuriEvents, nuri.Tick, Owner, "took-counter", 30, TargetId: Staff), 2);
                    break;
                default:
                    bool first = Count(Refused) == 0;
                    lines.Add(first ? "(문간까지 손님이 줄을 선다. 누리가 쟁반을 든 채 고담을 부른다.)"
                        : "(국밥 두 상이 한꺼번에 나온다. 누리가 다시 고담을 돌아본다.)");
                    nuri.Remember(Asked, new Experience(++nuriEvents, nuri.Tick, Owner, "asked-for-help", 30));
                    if (!await Say(nuri, "누리", Owner, requestTopic))
                        throw new InvalidOperationException("No request to answer.");
                    if (answer != null) playerHelps = answer(lines);
                    if (playerHelps)
                    {
                        lines.Add("고담: 그래, 장부는 이따 보마. 쟁반 이리 다오.");
                        helping = true; // 아직 약속일 뿐이다. 함께 낸 뒤에 기억한다.
                    }
                    else
                    {
                        lines.Add(first ? "고담: 지금은 장부 맞추느라 손을 못 떼겠다."
                            : "고담: 미안하다, 오늘은 정말 짬이 안 나.");
                        long refusal = ++nuriEvents;
                        nuri.Remember(Refused, new Experience(refusal, nuri.Tick, Owner, "refused-help", 40,
                            TargetId: Staff), -4, new EmotionChange("hurt", 20, 1));
                        refusalIds.Add(refusal);
                        lines.Add(first ? "(누리는 쟁반을 고쳐 들고 혼자 나간다.)"
                            : "(누리가 두 상을 번갈아 보더니 쟁반을 내려놓는다.)");
                    }
                    break;
            }
            nuri.AdvanceTo(nuri.Tick + 1);
            return job;
        }

        for (int round = 1; !(playerHelps ? helpedServes > 0 : servedAfterDeal > 0); round++)
        {
            if (round > 12) throw new InvalidOperationException("The lunch rush did not settle.");
            await Round();
        }
        if (!playerHelps)
        {
            lines.Add("(점심 셈이 한고비를 넘기자 고담이 장부를 덮고 계산대에서 나와 앞치마를 두른다.)");
            lines.Add("고담: 누리야, 아까 " + Times(Count(Refused)) + " 번이나 거절해서 미안하다. 이번 상은 같이 들자.");
            helping = true;
            if (await Round() != SharedShift.Serve || helpedServes == 0)
                throw new InvalidOperationException("The staff did not serve with the owner.");
        }

        // 3. 장 마감 뒤: 받은 선물은 받은 사람만, 준 사람에게 한 번 떠올린다.
        lines.Add("— 셋째 장면 · 장이 파한 뒤 —");
        lines.Add("(장터가 조용해진 저녁, 고담이 작은 향주머니를 누리에게 건넨다. 설거지하던 다미가 돌아본다.)");
        lines.Add("고담: 장에서 말린 귤껍질을 좀 샀다. 오늘 고생했으니 앞치마에 달아 두렴.");
        long giftId = ++nuriEvents;
        nuri.Remember(Gift, new Experience(giftId, nuri.Tick, Owner, "gave-sachet", 60, TargetId: Staff),
            5, new EmotionChange("warm", 40, 1));
        dami.AdvanceTo(nuri.Tick);
        dami.Remember(Gift, new Experience(1, dami.Tick, Owner, "gave-sachet", 60, TargetId: Staff,
            Perception: PerceptionType.Witness));

        // 선물보다 중요하고 만료되지 않는 일이 쌓여 선물은 짧은 일지에서 밀려난다. 장기 기억에는 남는다.
        string[] kinds = { "booked-wedding-feast", "settled-market-debt", "roof-repaired", "inspector-visited" };
        for (int i = 1; i <= 72; i++)
        {
            nuri.AdvanceTo(nuri.Tick + 1);
            nuri.Observe(new Experience(++nuriEvents, nuri.Tick, "guest:" + (i % 9 + 1), kinds[i % kinds.Length],
                61 + i * 7 % 40));
        }
        dami.AdvanceTo(nuri.Tick);
        lines.Add("(혼례 잔치 예약에 지붕 수리까지 겹쳐, 며칠이 정신없이 지나간다.)");
        if (nuri.Journal.History.Any(entry => entry.Event.Id == giftId) || !nuri.Recollections.ContainsKey(Gift))
            throw new InvalidOperationException("The gift should live only in long-term memory now.");

        var saved = JsonSerializer.Serialize(nuri.Capture(GameId));
        nuri.Dispose();
        nuri = NpcAgent.Restore(GameId, Staff,
            JsonSerializer.Deserialize<AgentSnapshot>(saved) ?? throw new InvalidOperationException("Empty save."), board);

        var giftTopic = Topic(Gift, "warm", context => context.Trust < 40 ? null
            : Line("지난 장날에 주신 향주머니예요.", "귤 향을 알아챈 주인에게, 그에게 받은 선물을 떠올려 말한다.",
                "수줍은 존댓말", "아직 앞치마에 달고 다녀요.", "향이 꽤 오래가네요."));
        // 준 사람이 아닌 다미에게, 지켜보기만 한 다미가 고담에게 하는 회상은 열리지 않는다.
        if (await Say(nuri, "누리", Colleague, giftTopic) || await Say(dami, "다미", Owner, giftTopic))
            throw new InvalidOperationException("The gift was recalled by the wrong person.");
        lines.Add("(한가한 오후, 누리에게서 국자를 받아 들던 고담이 어디선가 나는 귤 향에 고개를 든다.)");
        for (int attempt = 0; attempt < 2; attempt++)
            if (await Say(nuri, "누리", Owner, giftTopic)) giftMentions++;
        if (giftMentions > 0) lines.Add("고담: 그 냄새였구나. 잘 어울린다.");

        int refused = Count(Refused);
        var state = JsonSerializer.Serialize(new
        {
            firstJob,
            ownerTask,
            guestSeated,
            foodOnTable,
            bowlsLeft = dirty,
            served,
            refused,
            coveredCounter = agreed,
            servedTogether = helpedServes,
            giftMentions,
            staff = nuri.Capture(GameId),
            witness = dami.Capture(GameId)
        });
        var result = new InnResult(lines.ToArray(), firstJob, refused, served, nuri.Trust.Get(Owner), giftMentions,
            state, sources.ToArray());
        nuri.Dispose();
        return result;
    }
}
