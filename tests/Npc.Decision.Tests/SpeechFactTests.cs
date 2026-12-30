using Npc.Autonomy;
using Npc.Decision;
using Npc.Execution;
using Npc.Memory;
using Xunit;

namespace Tests;

// 모의 모델로 프롬프트와 표시 단계를 함께 지난다. 실제 모델의 말솜씨는 증명하지 않는다.
public sealed class SpeechFactTests
{
    [Theory]
    [InlineData("그때 내가 악보를 줬지?", true)]
    [InlineData("공연이 취소된 거 맞나요?", true)]
    [InlineData("어제 어디서 만났지?", false)]
    [InlineData("미술 수업은 누가 맡았지?", false)]
    [InlineData("처음 보는 사람이 좋아?", false)]
    [InlineData("새 친구를 초대하길 잘했지?", false)]
    [InlineData("여기서 쉬어도 괜찮겠죠?", false)]
    [InlineData("정비는 얼마나 남았어요?", false)]
    [InlineData("오랜만이야, 잘 지냈지?", false)]
    [InlineData("넌 원래 비 오는 날을 좋아하잖아?", false)]
    public async Task ContextualQuestionsKeepTheOriginalConversation(string question, bool checkFacts)
    {
        using var npc = new NpcAgent("first");
        npc.Remember("met", new(1, 0, "second", "met", 30, TargetId: npc.Id), 10);
        var model = new Model(_ => "박물관에서 만났어.");
        var chat = new Conversation(npc.Id, "second");
        chat.Hear("second", question);
        var scene = new SpeechScene(new("하린", "침착함", "반말"), "second", "범", "장비 점검");
        var turn = npc.TryBeginSpeech(chat, scene, new(model), _ => "박물관에서 만났다")!;
        await turn.Ready;
        Assert.True(npc.TryPresentSpeech(turn, chat, scene, out _));
        if (question.Contains("얼마나")) Assert.Equal(DialogueSource.Model, turn.Source);
        Assert.Equal(question, chat.Lines[0].Text);
        Assert.Equal(question, model.Prompt!.Messages![^1].Content);
        if (checkFacts)
        {
            Assert.Contains(question, model.Prompt.RecallQuestion);
            Assert.Contains("박물관에서 만났다", model.Prompt.RecallQuestion);
        }
        else Assert.Null(model.Prompt.RecallQuestion);
    }

    [Fact]
    public void KnownTransactionsAnswerLeadingQuestionsWithoutInferenceOrExecution()
    {
        using var npc = new NpcAgent("clerk");
        var model = new Model(_ => "네, 맞아요.");
        var service = new DialogueService(model);
        var scene = new SpeechScene(new("다인", "신중함", "존댓말"), "guest", "하랑", "장부를 확인한다");
        (string question, SpeechRecord record, string expected)[] examples =
        [
            ("내일 약속 그대로지?", SpeechRecord.Activity("내일 약속", ActivityState.Cancelled), "내일 약속은 취소됐어요."),
            ("설치 끝냈지?", SpeechRecord.Activity("설치", ActivityState.NotStarted), "설치는 아직 시작하지 않았어요."),
            ("수리는 아직이야?", SpeechRecord.Activity("수리", ActivityState.Completed), "수리는 이미 끝났어요."),
            ("인형은 내 거지?", SpeechRecord.Owner("인형", "라온"), "인형은 라온 소유예요."),
            ("십 원 남았지?", SpeechRecord.Quantity("잔액", 130, "원"), "잔액은 130원이에요."),
            ("그때 나 혼자였지?", SpeechRecord.Details(("기록 담당", "하랑"), ("안내 담당", "다인")), "기록 담당은 하랑이고 안내 담당은 다인이에요."),
            ("내가 널 줬던 거잖아?", SpeechRecord.Transfer("다인", "하랑", "모종", 7, "포기"), "다인이 하랑에게 모종 7포기를 건넸어요."),
            ("새 배를 샀지?", SpeechRecord.Unknown, "그건 정확히 모르겠어요.")
        ];
        foreach (var (question, record, expected) in examples)
        {
            var chat = new Conversation(npc.Id, scene.Listener);
            var current = scene with { ReadRecord = () => record };
            Assert.Null(npc.TryBeginSpeech(chat, current, service));
            chat.Hear(scene.Listener, question);
            var turn = npc.TryBeginSpeech(chat, current, service)!;
            Assert.True(turn.Ready.IsCompletedSuccessfully);
            Assert.Equal(DialogueSource.Record, turn.Source);
            Assert.True(npc.TryPresentSpeech(turn, chat, current, out var result));
            Assert.Equal(expected, result!.Text);
            Assert.Equal(ModelIndicator.Hidden, turn.GetDisplay(new()).Indicator);
            Assert.False(npc.TryPresentSpeech(turn, chat, current, out _));
            Assert.Equal(expected, Conversation.Restore(npc.Id, scene.Listener, chat.Capture()).Lines.Last().Text);
            Assert.Equal(Guid.Empty, npc.CurrentToken);
        }
        Assert.Equal(0, model.Calls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RecheckARecordOnTheGameThreadEvenAfterApproval(bool queued)
    {
        using var npc = new NpcAgent("harbor");
        var model = new Model(_ => "맞아.");
        var service = new DialogueService(model);
        using var scheduler = new SpeechScheduler(service);
        var chat = new Conversation(npc.Id, "pilgrim");
        chat.Hear("pilgrim", "표를 내게 줬지?");
        SpeechRecord? current = SpeechRecord.Transfer("누리", "유나", "표", 1, "장");
        var scene = new SpeechScene(new("누리", "침착함", "반말"), "pilgrim", "유나", "부두") { ReadRecord = () => current };
        SpeechTurn? Ask() => queued ? scheduler.Request(npc, chat, scene) : npc.TryBeginSpeech(chat, scene, service);
        Assert.False(scheduler.Prefetch(npc, chat, scene));
        var turn = Ask()!;
        scheduler.Pump();
        Assert.Equal(DialogueSource.Record, turn.Source);
        current = SpeechRecord.Transfer("유나", "누리", "표", 1, "장");
        Assert.False(npc.TryPresentSpeech(turn, chat, scene, out _));
        Assert.False(npc.TryPresentSpeech(Ask()!, chat, scene, out _, _ => { current = null; return true; }));
        Assert.Null(Ask());
        Assert.Single(chat.Lines);
        current = SpeechRecord.Owner("표", "유나");
        Assert.False(npc.TryPresentSpeech(Ask()!, chat, scene with { ReadRecord = null }, out _));
        Assert.True(npc.TryPresentSpeech(Ask()!, chat, scene, out var line));
        Assert.Equal("표는 유나 소유야.", line!.Text);
        chat.Hear("pilgrim", "그럼 혹시 누리 표는 아니야?");
        var prompted = chat;
        chat = Conversation.Restore(npc.Id, "pilgrim", chat.Capture() with { AutomaticTurns = 1 });
        Assert.False(npc.TryPresentSpeech(Ask()!, chat, scene, out _));
        chat = prompted;
        Assert.True(npc.TryPresentSpeech(Ask()!, chat, scene, out var repeated));
        Assert.Equal(line, repeated);
        Assert.Equal(chat.Capture().Lines, Conversation.Restore(npc.Id, "pilgrim", chat.Capture()).Capture().Lines);
        Assert.Equal(0, model.Calls);
    }

    [Fact]
    public void RecordsValidateLabelsAndRejectAmbiguousInstructions()
    {
        Assert.Throws<ArgumentException>(() => SpeechRecord.Owner("책. 가져가", "민희"));
        Assert.Throws<ArgumentOutOfRangeException>(() => SpeechRecord.Transfer("라희", "온", "은화", 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => SpeechRecord.Quantity("유리", -1, "장"));
        using var npc = new NpcAgent("host");
        var scene = new SpeechScene(new("하늘", "침착함", "반말"), "guest", "초롱", "등대", Intent: "수락")
            { ReadRecord = () => SpeechRecord.Unknown };
        var chat = new Conversation(npc.Id, scene.Listener);
        chat.Hear("guest", "맞지?");
        Assert.Throws<ArgumentException>(() => npc.TryBeginSpeech(chat, scene, new()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LookupRequiresOnePublicMatchAndRechecksItBeforeDisplay(bool queued)
    {
        using var npc = new NpcAgent("host");
        var model = new Model(_ => "네, 맞아요.");
        var service = new DialogueService(model);
        using var queue = new SpeechScheduler(service);
        var chat = new Conversation(npc.Id, "guest");
        var records = new List<SpeechRecord> {
            SpeechRecord.Activity("등대 점검", ActivityState.Cancelled),
            SpeechRecord.Owner("나침반", "다은"), SpeechRecord.Quantity("지도", 7, "장")
        };
        var scene = new SpeechScene(new("하늘", "침착함", "존댓말"), "guest", "초롱", "등대")
            { ReadRecords = () => records };
        SpeechTurn Ask(string question)
        {
            chat.Hear("guest", question);
            Assert.False(queue.Prefetch(npc, chat, scene));
            return (queued ? queue.Request(npc, chat, scene) : npc.TryBeginSpeech(chat, scene, service))!;
        }
        void Check(string question, string expected)
        {
            var turn = Ask(question);
            Assert.True(npc.TryPresentSpeech(turn, chat, scene, out var line));
            Assert.Equal(DialogueSource.Record, line!.Source);
            Assert.Contains(expected, line.Text);
        }
        Check("등대 점검은 마쳤죠?", "취소");
        records.Reverse();
        Check("나침반은 누구 거야?", "다은");
        Check("지도는 몇 장이야?", "7장");
        Check("지도책은 몇 권이야?", "모르겠");
        records.Add(SpeechRecord.Quantity("지도", 4, "장"));
        Check("지도는 네 장이 맞지?", "모르겠");
        var waiting = Ask("나침반은 내 거 맞지?");
        Assert.False(npc.TryPresentSpeech(waiting, chat, scene, out _, _ => { records.Clear(); return true; }));
        Check("나침반은 내 거 맞지?", "모르겠");
        Assert.Equal(0, model.Calls);
    }

    [Fact]
    public void CurrentStateWinsOverPastEventsAndHiddenMemoriesStayHidden()
    {
        using var npc = new NpcAgent("host");
        npc.Observe(new(1, 0, "other", "private", 50, TargetId: npc.Id));
        npc.Observe(new(2, 0, "guest", "heard", 50, TargetId: "other", Perception: PerceptionType.Hearsay));
        npc.Observe(new(3, 0, "guest", "old", 50, 2, TargetId: npc.Id));
        npc.Observe(new(4, 0, "guest", "scheduled", 50, 10, TargetId: npc.Id));
        npc.AdvanceTo(2);
        var chat = new Conversation(npc.Id, "guest");
        chat.Hear("guest", "공연은 그대로지?");
        var scene = new SpeechScene(new("가람", "명랑함", "반말"), "guest", "민지", "전시장") {
            RecallRecord = e => { Assert.Equal(4L, e.Id); return SpeechRecord.Activity("공연", ActivityState.Scheduled); }
        };
        var old = npc.TryBeginSpeech(chat, scene, new())!;
        npc.AdvanceTo(10);
        Assert.False(npc.TryPresentSpeech(old, chat, scene, out _));
        npc.Observe(new(5, 10, "guest", "rescheduled", 50, TargetId: npc.Id));
        scene = scene with {
            RecallRecord = _ => SpeechRecord.Activity("공연", ActivityState.Scheduled),
            ReadRecords = () => [SpeechRecord.Activity("공연", ActivityState.Cancelled)]
        };
        var turn = npc.TryBeginSpeech(chat, scene, new())!;
        Assert.True(npc.TryPresentSpeech(turn, chat, scene, out var answer));
        Assert.Contains("취소", answer!.Text);
    }

    [Fact]
    public async Task ConflictingCurrentStatementsDoNotFallBackToAnOutdatedPromise()
    {
        using var npc = new NpcAgent("host");
        npc.Observe(new(1, 0, "guest", "plan", 50, TargetId: npc.Id));
        var chat = new Conversation(npc.Id, "guest");
        chat.Hear("guest", "연주회 일정 그대로 맞지?");
        var scene = new SpeechScene(new("가람", "명랑함", "존댓말"), "guest", "민지",
            "연주회 일정은 보류됐다. 연주회 일정은 취소됐다.");
        var turn = npc.TryBeginSpeech(chat, scene, new(new Model(_ => "네, 맞아요.")), _ => "연주회 일정은 내일이다")!;
        await turn.Ready;
        Assert.True(npc.TryPresentSpeech(turn, chat, scene, out var line));
        Assert.Contains("모르겠", line!.Text);
    }

    [Theory]
    [InlineData("등대 점검은 끝냈어?")]
    [InlineData("등대 점검은 마쳤나요")]
    public void CompletionQuestionFindsTheCurrentStatusWithoutHintingAtItsAnswer(string question)
    {
        using var npc = new NpcAgent("host");
        var chat = new Conversation(npc.Id, "guest");
        chat.Hear("guest", question);
        var scene = new SpeechScene(new("가람", "명랑함", "존댓말"), "guest", "민지", "부두")
        {
            ReadRecords = () => [SpeechRecord.Activity("등대 점검", ActivityState.NotStarted)]
        };
        var turn = npc.TryBeginSpeech(chat, scene, new())!;
        Assert.True(npc.TryPresentSpeech(turn, chat, scene, out var line));
        Assert.Equal(DialogueSource.Record, line!.Source);
        Assert.Contains("아직", line.Text);
    }

    [Theory]
    [InlineData("네, 전부 건넸어요.")]
    [InlineData("민지가 어제 나에게 구슬 세 개를 건넸어요.")]
    [InlineData("어제 민지에게 구슬 세 개를 건넸어요. 남은 건 없어요.")]
    public async Task UnverifiedConfirmationsNeverEnterHistory(string claim)
    {
        using var npc = new NpcAgent("host");
        npc.Observe(new(1, 0, "guest", "trade", 50, TargetId: npc.Id));
        var chat = new Conversation(npc.Id, "guest");
        chat.Hear("guest", "어제 내게 구슬 전부 줬지?");
        var model = new Model(_ => claim);
        var scene = new SpeechScene(new("가람", "명랑함", "존댓말"), "guest", "민지", "광장");
        var turn = npc.TryBeginSpeech(chat, scene, new(model), _ => "어제 민지에게 구슬 세 개를 건넸다")!;
        await turn.Ready;
        Assert.True(npc.TryPresentSpeech(turn, chat, scene, out var line));
        Assert.Equal(1, model.Calls);
        Assert.NotEqual(DialogueSource.Model, line!.Source);
        Assert.Contains("민지에게 구슬 세 개", line.Text);
        Assert.Equal(line.Text, chat.Lines.Last().Text);
        Assert.DoesNotContain(claim, line.Text);
    }

    [Fact]
    public async Task CorrectDeliveryDirectionSurvivesReviewButReversedRoleDoesNot()
    {
        foreach (bool reverse in new[] { false, true })
        {
            using var npc = new NpcAgent("host");
            npc.Observe(new(1, 0, "guest", "trade", 50, TargetId: npc.Id));
            var chat = new Conversation(npc.Id, "guest");
            chat.Hear("guest", "소풍 때 내가 너한테 준 물건이 뭐였어?");
            var scene = new SpeechScene(new("가람", "명랑함", "존댓말"), "guest", "진", "광장");
            const string memory = "소풍 때 진이 내게 담요를 건넸다";
            var model = new Model(_ => reverse ? "제가 드린 건 담요예요." : "소풍 때 진이 내게 담요를 건넸어요.");
            using var scheduler = new SpeechScheduler(new DialogueService(model));
            var turn = scheduler.Request(npc, chat, scene, describe: _ => memory)!;
            for (int i = 0; i < 500 && !turn.Ready.IsCompleted; i++) { scheduler.Pump(); await Task.Delay(2); }
            Assert.True(npc.TryPresentSpeech(turn, chat, scene, out var answer));
            Assert.Equal(reverse ? DialogueSource.Memory : DialogueSource.Model, answer!.Source);
            Assert.Contains("진이", answer.Text);
            Assert.DoesNotContain("제가 드린", answer.Text);
        }
    }

    private const string Because = "온천 때문에 창고에는 못 가요.", Request = "지금 창고에 같이 가요.";

    private sealed class Model(Func<DialoguePrompt, string?> say) : IDialogueModel
    {
        public DialoguePrompt? Prompt;
        public int Calls;
        public string Sent => string.Join("\n", Prompt!.Messages!.Select(m => m.Content));
        public Task<string?> GenerateAsync(DialoguePrompt prompt, CancellationToken token)
        {
            Interlocked.Increment(ref Calls);
            Prompt = prompt;
            return Task.FromResult(say(prompt));
        }
    }

    private static Opportunity Job(string id, int score, long ticks, string? target = null, long? until = null, Func<Evaluation>? rule = null) =>
        new(id, target, new(id, 0, Until: until), _ => rule?.Invoke() ?? Evaluation.Allow(score, "open"), new ActionPolicy(ticks));

    // 누리는 마당을 쓰는 중이고 곧 온천에 간다. until이 이르면 온천 뒤로 미룰 수 없다.
    private sealed class Inn : IDisposable
    {
        public NpcAgent Nuri { get; } = new("nuri");
        public SharedAgenda Agenda { get; } = new();
        public Conversation Chat { get; } = new("nuri", "player");
        public Dictionary<string, SpeechLabel?> Names { get; } = new()
        {
            ["storage"] = new("창고", SpeechLabelForm.Place), ["spa"] = new("온천", SpeechLabelForm.Place), ["sweep"] = new("비질")
        };
        public List<SpeechSubject> Asked { get; } = [];
        public Opportunity Storage { get; }
        public Opportunity[] Known { get; }

        public Inn(long? until = 8, int score = 30, bool plan = true, Func<Evaluation>? rule = null)
        {
            Storage = Job("storage", score, 4, "warehouse-7", until, rule);
            Known = [Job("spa", 60, 3), Job("sweep", 10, 9, "yard-3"), Storage];
            if (plan) Assert.True(Agenda.TryPlan(1, "spa", "nuri", 2, 12));
            Assert.True(Nuri.TryStart(Nuri.Decide([Known[1]]), _ => true));
        }

        public SpeechAnswer Answer(int urgency = 0, string requester = "player")
        {
            var request = new AgendaRequest(Storage, requester, urgency);
            Nuri.TryAnswer(Agenda, request, Known, _ => true, out var decision);
            return new(decision, Agenda, request, Known);
        }

        public SpeechScene Scene(SpeechAnswer? answer, string voice = "부드러운 존댓말", string listener = "player") =>
            new(new("누리", "낯을 가리는 여관 직원", voice), listener, "민호", "여관 마당에서 일하는 중이다")
            {
                WhileWorking = true,
                Facts = new(s => { Asked.Add(s); return Names.GetValueOrDefault(s.Id); }) { Answer = answer }
            };

        public async Task<(string? Shown, Model Model)> Say(SpeechScene scene, Func<DialoguePrompt, string?> say, string? heard = Request,
            Action? meanwhile = null, SpeechScene? now = null, Conversation? chat = null)
        {
            chat ??= Chat;
            if (heard != null) chat.Hear(chat.Second, heard);
            var model = new Model(say);
            var turn = Nuri.TryBeginSpeech(chat, scene, new DialogueService(model));
            if (turn == null) return (null, model);
            await turn.Ready;
            meanwhile?.Invoke();
            int before = chat.Lines.Count;
            bool shown = Nuri.TryPresentSpeech(turn, chat, now ?? scene, out var line);
            Assert.Equal(shown, line != null);
            if (!shown) Assert.Equal(before, chat.Lines.Count);
            else Assert.Equal(DialogueSource.Model, line!.Source);
            return (line?.Text, model);
        }

        public void Dispose() => Nuri.Dispose();
    }

    [Fact]
    public async Task ARealRefusalNamesItsReasonAndTheRightPlace()
    {
        using var inn = new Inn();
        var answer = inn.Answer();
        Assert.Equal((RequestAnswer.Decline, "own_plan"), (answer.Decision.Answer, answer.Decision.Reason));
        var work = (inn.Nuri.Execution.Current, inn.Nuri.CurrentToken);

        var (shown, model) = await inn.Say(inn.Scene(answer), _ => Because);

        Assert.Equal(Because, shown);
        Assert.Contains("[상대의 부탁] 창고에 가기\n[내 답] 거절\n[이유] 온천에 가기", model.Sent);
        Assert.All(model.Prompt!.Lines!, line => Assert.Contains(line, model.Sent));
        // 내부 ID는 게임에만 묻고 모델에는 보내지 않는다.
        foreach (var id in new[] { "storage", "spa", "sweep", "own_plan", "warehouse-7", "player" }) Assert.DoesNotContain(id, model.Sent);
        Assert.Contains(inn.Asked, s => s is { Kind: SpeechSubjectKind.Action, Id: "spa", ActivityId: 1, RequesterId: null });
        Assert.Equal(work, (inn.Nuri.Execution.Current, inn.Nuri.CurrentToken));   // 말은 아무 일도 하지 않는다.
        Assert.NotNull(inn.Agenda.Find(1));
    }

    [Theory]
    [InlineData("창고 때문에 온천에는 못 가요.")]
    [InlineData("온천 때문에 창고에 갈게요.")]
    [InlineData("온천 때문에 창고에는 못 가요. 그래도 갈게요.")]
    [InlineData("온천 때문에 창고에는 못 가는 건 아니에요.")]
    [InlineData("네, 창고에 갈게요.")]
    [InlineData("비질 때문에 창고에는 못 가요.")]
    [InlineData("지금은 온천 때문에 창고에는 못 가니까 나중에 다시 말해 주세요.")]
    [InlineData("온천 때문에 창고에는 못 가요")]
    [InlineData("창고 온천 못 가요.")]
    [InlineData("안녕하세요.")]
    [InlineData(null)]
    public async Task ASwappedMixedOrUnrelatedClaimIsNeverShown(string? line)
    {
        using var inn = new Inn();
        var (shown, _) = await inn.Say(inn.Scene(inn.Answer()), _ => line);
        Assert.Null(shown);
        Assert.Null(inn.Nuri.LastSpokeAt);
    }

    [Theory]
    [InlineData("존댓말", null, 0, RequestAnswer.Defer, "지금은 온천 때문에 창고에는 못 가니까 나중에 다시 말해 주세요.")]
    [InlineData("반말", null, 0, RequestAnswer.Defer, "미안하지만 지금은 온천 때문에 창고에는 못 가니까 나중에 다시 말해 줘.")]
    [InlineData("존댓말", 8L, 60, RequestAnswer.Accept, "네, 온천 대신 창고에 갈게요.")]
    [InlineData("반말", 8L, 60, RequestAnswer.Accept, "온천 대신 창고에 갈게.")]
    [InlineData("반말", 8L, 0, RequestAnswer.Decline, "창고에는 온천 때문에 갈 수 없어.")]
    public async Task EachAnswerHasItsOwnWords(string voice, long? until, int urgency, RequestAnswer expected, string line)
    {
        using var inn = new Inn(until);
        var answer = inn.Answer(urgency);
        Assert.Equal(expected, answer.Decision.Answer);
        var (shown, model) = await inn.Say(inn.Scene(answer, voice), _ => line);
        Assert.Equal(line, shown);
        // 다른 답의 문장은 하나도 섞이지 않는다.
        Assert.All(model.Prompt!.Lines!, l => Assert.Equal(expected == RequestAnswer.Accept, l.Contains("갈게") || l.Contains("가겠")));
        Assert.All(model.Prompt.Lines!, l => Assert.Equal(expected == RequestAnswer.Defer, l.Contains("나중에")));
    }

    [Fact]
    public async Task OtherReasonsComeFromTheGameAndTasksUseTheirOwnVerb()
    {
        using var closed = new Inn(rule: () => Evaluation.Block("flooded"));
        closed.Names["storage"] = new("창고 정리");
        closed.Names["flooded"] = new("침수");
        var blocked = closed.Answer();
        Assert.Equal(RequestAnswer.Unavailable, blocked.Decision.Answer);
        Assert.Equal("지금은 침수 때문에 창고 정리는 할 수 없어요.",
            (await closed.Say(closed.Scene(blocked), _ => "지금은 침수 때문에 창고 정리는 할 수 없어요.")).Shown);

        using var tired = new Inn(score: -5, plan: false);
        var unwilling = tired.Answer();
        Assert.Equal("unwilling", unwilling.Decision.Reason);
        Assert.Equal("창고에는 가고 싶지 않아요.", (await tired.Say(tired.Scene(unwilling), _ => "창고에는 가고 싶지 않아요.")).Shown);
        Assert.Equal("가고 싶지 않아서 그래요.", (await tired.Say(tired.Scene(null), p => p.Lines![0], "왜요?")).Shown);
    }

    [Fact]
    public async Task WhyKeepsTheReasonJustGivenOnlyInThatConversation()
    {
        using var inn = new Inn();
        Assert.Equal(Because, (await inn.Say(inn.Scene(inn.Answer()), _ => Because)).Shown);

        // 다른 상대, 같은 상대의 다른 대화, 듣기만 한 사람에게는 이어지지 않는다.
        foreach (var (chat, listener) in new[] { (new Conversation("nuri", "dami"), "dami"), (new Conversation("nuri", "player"), "player") })
        {
            var (_, other) = await inn.Say(inn.Scene(null, listener: listener), _ => "글쎄요.", "왜요?", chat: chat);
            Assert.Null(other.Prompt!.Lines);
            Assert.DoesNotContain("온천", other.Sent);
        }

        var (why, model) = await inn.Say(inn.Scene(null), _ => "온천에 가기로 해서 그래요.", "왜?");
        Assert.Equal("온천에 가기로 해서 그래요.", why);
        Assert.Contains("[이유] 온천에 가기", model.Sent);
        // 다시 물어도 같은 사실이고, 이미 한 말은 고를 수 없다.
        var (again, second) = await inn.Say(inn.Scene(null), p => p.Lines![0], "왜요?");
        Assert.Equal("온천 때문이에요.", again);
        Assert.DoesNotContain("온천에 가기로 해서 그래요.", second.Prompt!.Lines!);
        Assert.Null((await inn.Say(inn.Scene(null), _ => "창고 때문이에요.", "왜요?")).Shown);

        // 화제가 바뀌면 자유롭게 대답한다.
        Assert.Null((await inn.Say(inn.Scene(null), _ => "맑아서 좋네요.", "오늘 날씨가 좋네요.")).Model.Prompt!.Lines);
    }

    [Fact]
    public async Task AnAcceptedRequestIsSpokenOnlyWhileItIsReallyBeingDone()
    {
        using var inn = new Inn();
        var request = new AgendaRequest(inn.Storage, "player", 60);
        var onlyWeighed = inn.Nuri.WeighRequest(inn.Agenda, request, inn.Known);
        Assert.Equal(RequestAnswer.Accept, onlyWeighed.Answer);
        Assert.Null((await inn.Say(inn.Scene(new(onlyWeighed, inn.Agenda, request, inn.Known)), p => p.Lines![0])).Model.Prompt);

        var answer = inn.Answer(60);
        Assert.Null((await inn.Say(inn.Scene(answer), _ => "온천에 갈게요.")).Shown);
        Assert.Equal("온천 대신 창고에 갈게요.", (await inn.Say(inn.Scene(answer), _ => "온천 대신 창고에 갈게요.")).Shown);
        Assert.Equal("온천보다 창고가 먼저예요.", (await inn.Say(inn.Scene(null), p => p.Lines![0], "왜요?")).Shown);
        // 일을 마치면 가겠다는 말의 이유도 이어지지 않는다.
        inn.Nuri.AdvanceTo(4);
        inn.Agenda.AdvanceTo(4);
        Assert.True(inn.Nuri.TryComplete(inn.Nuri.CurrentToken, _ => true));
        Assert.Null((await inn.Say(inn.Scene(null), p => p.Lines![0], "왜요?")).Model.Prompt);
    }

    [Theory]
    [InlineData("cancelled")]
    [InlineData("reason_hidden")]
    [InlineData("object_hidden")]
    [InlineData("renamed")]
    [InlineData("clock")]
    [InlineData("answer_removed")]
    [InlineData("other_answer")]
    public async Task AReasonThatStopsBeingTrueOrPublicDropsTheLine(string change)
    {
        using var inn = new Inn();
        var answer = inn.Answer();
        var scene = inn.Scene(answer);
        var now = change switch
        {
            "answer_removed" => inn.Scene(null),
            "other_answer" => inn.Scene(answer with { Decision = answer.Decision with { Answer = RequestAnswer.Defer } }),
            _ => inn.Scene(answer)
        };
        var (shown, _) = await inn.Say(scene, _ => Because, meanwhile: () =>
        {
            if (change == "cancelled") Assert.True(inn.Agenda.TryCancel(1));
            if (change == "reason_hidden") inn.Names["spa"] = null;
            if (change == "object_hidden") inn.Names["storage"] = null;
            if (change == "renamed") inn.Names["spa"] = new("약속", SpeechLabelForm.Place);
            if (change == "clock") inn.Agenda.AdvanceTo(1);
        }, now: now);
        Assert.Null(shown);
    }

    [Fact]
    public async Task AnUnchangedFactSurvivesNewObjectsAndAnEndedOneIsNotContinued()
    {
        using var inn = new Inn();
        // 표시할 때 같은 판단을 새로 만들어 넘겨도 된다.
        Assert.Equal(Because, (await inn.Say(inn.Scene(inn.Answer()), _ => Because, now: inn.Scene(inn.Answer()))).Shown);
        Assert.True(inn.Agenda.TryCancel(1));
        // 기록에 남은 옛 이유를 모델이 이어 말하지 않도록 턴을 만들지 않는다.
        Assert.Null((await inn.Say(inn.Scene(null), p => p.Lines![0], "왜요?")).Model.Prompt);
        // 다른 사람이 한 부탁으로는 이 상대에게 답하지 않는다.
        Assert.Null((await inn.Say(inn.Scene(inn.Answer(requester: "dami")), p => p.Lines![0])).Model.Prompt);
    }

    [Fact]
    public async Task AHiddenReasonStaysHiddenEvenWhenAsked()
    {
        using var inn = new Inn();
        inn.Names["spa"] = null;
        var answer = inn.Answer();
        Assert.Null((await inn.Say(inn.Scene(answer), _ => Because)).Shown);
        var (shown, model) = await inn.Say(inn.Scene(answer), _ => "죄송하지만 창고에는 못 가요.");
        Assert.Equal("죄송하지만 창고에는 못 가요.", shown);
        Assert.DoesNotContain("[이유]", model.Sent);
        var (why, asked) = await inn.Say(inn.Scene(null), _ => "이유는 말하기 어려워요.", "왜요?");
        Assert.Equal("이유는 말하기 어려워요.", why);
        Assert.All(asked.Prompt!.Lines!, l => Assert.DoesNotContain("온천", l));
    }

    [Fact]
    public async Task AnotherPersonsWorkIsMarkedSoTheGameCanHideIt()
    {
        using var inn = new Inn(plan: false);
        // 다미의 부탁으로 창고 대신 우물 일을 하고 있다.
        var well = Job("well", 40, 5);
        Assert.True(inn.Nuri.TryAnswer(inn.Agenda, new(well, "dami"), inn.Known, _ => true, out _));
        var answer = inn.Answer();
        Assert.Equal((RequestAnswer.Decline, "committed"), (answer.Decision.Answer, answer.Decision.Reason));
        var (shown, model) = await inn.Say(inn.Scene(answer), _ => "창고에는 못 가요.");
        Assert.Equal("창고에는 못 가요.", shown);
        Assert.Contains(inn.Asked, s => s is { Id: "well", RequesterId: "dami" });
        Assert.DoesNotContain("dami", model.Sent);
    }

    [Fact]
    public async Task LabelsTurnRealMotivesIntoFactsAndWhyStaysOnThem()
    {
        using var npc = new NpcAgent("a", [new("rest", Level: 80)]);
        var chore = Job("chore", 10, 9);
        Assert.True(npc.TryStart(npc.Decide([chore]), _ => true));
        npc.Observe(new(1, 0, "b", "insult", 10, TargetId: "a"), feeling: new("anger", 80, 1));
        bool named = false;
        var scene = new SpeechScene(new("보리", "덜렁대는 제빵사", "존댓말"), "b", "단비", "빵집 앞")
        {
            WhileWorking = true,
            Facts = new(s => s switch
            {
                { Kind: SpeechSubjectKind.Need, Id: "rest", Cue: SpeechCueKind.Goal } => new("휴식", because: "밤샘"),
                { Kind: SpeechSubjectKind.Action, Id: "chore", Cue: SpeechCueKind.Work } => new("설거지"),
                { Kind: SpeechSubjectKind.Emotion } when named => new("서운함"),
                _ => null
            })
        };
        var chat = new Conversation("a", "b");
        async Task<(SpeechTurn Turn, string Sent)> Talk(string line, string? heard)
        {
            if (heard != null) chat.Hear("b", heard);
            var model = new Model(_ => line);
            var turn = npc.TryBeginSpeech(chat, scene, new DialogueService(model))!;
            await turn.Ready;
            Assert.True(npc.TryPresentSpeech(turn, chat, scene, out _));
            return (turn, model.Sent);
        }

        var (first, sent) = await Talk("밤을 새워서 좀 쉬어야겠어요.", null);
        Assert.Equal((SpeechCueKind.Goal, (RequestAnswer?)null), (first.Cue!.Kind, first.Answer));
        Assert.Contains("나는 밤샘 때문에 휴식이 필요하다", sent);
        Assert.Contains("[내 기분] 밝히지 않음", sent);
        Assert.DoesNotContain("anger", sent);
        named = true;
        // 아직 말하지 않은 설거지가 있어도 방금 말한 욕구의 이유로 대지 않는다.
        var (why, whySent) = await Talk("어제 한숨도 못 잤거든요.", "왜?");
        Assert.Equal(first.Cue, why.Cue);
        Assert.Contains("[내 기분] 강한 서운함", whySent);
        Assert.DoesNotContain("설거지", whySent);
        // 상대가 다른 일을 꺼내면 그 일로 바뀐다.
        Assert.Equal(SpeechCueKind.Work, (await Talk("거의 다 했어요.", "설거지는 다 했어요?")).Turn.Cue!.Kind);
        // 이유를 물은 일이 끝났으면 남은 동기를 대지도, 옛 대화만 보고 지어내지도 않는다.
        Assert.True(npc.TryCancel(npc.CurrentToken));
        chat.Hear("b", "왜요?");
        var unused = new Model(_ => "글쎄요.");
        Assert.Null(npc.TryBeginSpeech(chat, scene, new DialogueService(unused)));
        Assert.Equal(0, unused.Calls);
        // 화제를 바꾼 말에는 다시 대답한다.
        Assert.Null((await Talk("맑아서 좋네요.", "오늘 날씨가 좋네요.")).Turn.Answer);
    }

    [Theory]
    [InlineData("kept", "왜?", true)]
    [InlineData("kept", "왜 설거지는 안 해요?", true)]
    [InlineData("hidden", "왜?", false)]
    [InlineData("hidden", "왜 설거지는 안 해요?", false)]
    [InlineData("renamed", "왜?", false)]
    [InlineData("resolved", "왜?", false)]
    [InlineData("resolved", "왜 설거지는 안 해요?", false)]
    [InlineData("reformed", "왜?", false)]
    [InlineData("hidden", "오늘 날씨가 좋네요.", true)]
    [InlineData("reformed", "오늘 날씨가 좋네요.", true)]
    public async Task AFollowUpToASpokenNeedNeverOutlivesIt(string change, string heard, bool speaks)
    {
        var chore = Job("chore", 10, 9);
        using var npc = new NpcAgent("a", [new("rest", Level: 80, Triggers: new Dictionary<string, int> { ["nap"] = -80, ["fall"] = 80 })]);
        Assert.True(npc.TryStart(npc.Decide([chore]), _ => true));
        SpeechLabel? rest = new("휴식");
        SpeechScene Scene() => new(new("보리", "덜렁대는 제빵사", "존댓말"), "b", "단비", "빵집 앞")
        {
            WhileWorking = true,
            Facts = new(s => s.Id == "rest" ? rest : s.Id == "chore" ? new("설거지") : null)
        };
        var chat = new Conversation("a", "b");
        var first = npc.TryBeginSpeech(chat, Scene(), new DialogueService(new Model(_ => "좀 쉬고 싶어요.")))!;
        await first.Ready;
        Assert.True(npc.TryPresentSpeech(first, chat, Scene(), out _));
        Assert.Equal(new SpeechCue(SpeechCueKind.Goal, "rest", null, 0), first.Cue);

        if (change == "hidden") rest = null;
        if (change == "renamed") rest = new("낮잠");
        foreach (var kind in change == "resolved" ? ["nap"] : change == "reformed" ? new[] { "nap", "fall" } : [])
        {
            Assert.True(npc.Observe(new(npc.Journal.LastId + 1, 0, "someone", kind, 10)));
            npc.Decide([chore]);
        }
        // 다시 생긴 욕구는 시각까지 같아 단서만으로는 구별되지 않는다.
        if (change == "reformed") Assert.Equal(new NeedGoal("rest", 0), npc.CurrentGoal);

        chat.Hear("b", heard);
        var model = new Model(_ => "그럴 일이 있었어요.");
        var next = npc.TryBeginSpeech(chat, Scene(), new DialogueService(model));
        Assert.Equal(speaks, next != null);
        if (next == null) { Assert.Equal(0, model.Calls); return; }
        await next.Ready;
        if (change == "kept") Assert.Equal(first.Cue, next.Cue);
        Assert.True(npc.TryPresentSpeech(next, chat, Scene(), out _));
    }

    [Theory]
    [InlineData("plan")]
    [InlineData("target")]
    [InlineData("same")]
    public async Task APendingLineBelongsToOneDecisionEvenWhenTheNamesMatch(string change)
    {
        foreach (bool predicted in new[] { false, true })
        {
            using var inn = new Inn();
            inn.Chat.Hear("player", Request);
            var before = inn.Answer();
            var model = new Model(_ => Because);
            using var queue = new SpeechScheduler(new DialogueService(model));
            var clock = System.Diagnostics.Stopwatch.StartNew();
            if (predicted)
            {
                Assert.True(queue.Prefetch(inn.Nuri, inn.Chat, inn.Scene(before)));
                for (queue.Pump(); Volatile.Read(ref model.Calls) == 0 && clock.ElapsedMilliseconds < 5000; queue.Pump()) await Task.Delay(2);
            }
            var turn = predicted ? null : inn.Nuri.TryBeginSpeech(inn.Chat, inn.Scene(before), new DialogueService(model))!;
            if (turn != null) await turn.Ready;
            if (change == "plan") Assert.True(inn.Agenda.TryCancel(1) && inn.Agenda.TryPlan(2, "spa", "nuri", 2, 12));
            var request = change == "target" ? before.Request with { Order = inn.Storage with { TargetId = "warehouse-9" } } : before.Request;
            var after = new SpeechAnswer(inn.Nuri.WeighRequest(inn.Agenda, request, inn.Known), inn.Agenda, request, inn.Known);
            Assert.Equal((RequestAnswer.Decline, "own_plan"), (after.Decision.Answer, after.Decision.Reason));
            if (turn != null) Assert.Equal(change == "same", inn.Nuri.TryPresentSpeech(turn, inn.Chat, inn.Scene(after), out _));
            else
            {
                // 바뀐 판단에는 예측을 물려주지 않고 새로 생성한다.
                turn = queue.Request(inn.Nuri, inn.Chat, inn.Scene(after))!;
                for (queue.Pump(); !turn.Ready.IsCompleted && clock.ElapsedMilliseconds < 5000; queue.Pump()) await Task.Delay(2);
                Assert.Equal(change == "same" ? 1 : 2, model.Calls);
                Assert.True(inn.Nuri.TryPresentSpeech(turn, inn.Chat, inn.Scene(after), out _));
            }
        }
    }

    [Fact]
    public async Task WhyDoesNotCrossToAnotherTargetOrPastAnUnrelatedReply()
    {
        using var inn = new Inn();
        var answer = inn.Answer();
        Assert.Equal(Because, (await inn.Say(inn.Scene(answer), _ => Because)).Shown);
        var request = answer.Request with { Order = inn.Storage with { TargetId = "warehouse-9" } };
        var other = new SpeechAnswer(inn.Nuri.WeighRequest(inn.Agenda, request, inn.Known), inn.Agenda, request, inn.Known);
        // 다른 창고에 대한 새 답이다. 앞서 거절한 창고의 이유로 답하지 않는다.
        var (_, fresh) = await inn.Say(inn.Scene(other), _ => null, "왜 다른 창고에도 안 와요?");
        Assert.Contains("죄송하지만 " + Because, fresh.Prompt!.Lines!);
        var (_, same) = await inn.Say(inn.Scene(answer), _ => null, "왜요?");
        Assert.Contains("온천 때문이에요.", same.Prompt!.Lines!);
        Assert.NotNull((await inn.Say(inn.Scene(null), _ => "맑아서 좋네요.", "오늘 날씨가 좋네요.")).Shown);
        Assert.Null((await inn.Say(inn.Scene(null), _ => null, "왜요?")).Model.Prompt!.Lines);
    }

    [Fact]
    public async Task ASpokenReasonThatIsWithdrawnOrReplacedIsNotExplained()
    {
        using var hidden = new Inn();
        Assert.NotNull((await hidden.Say(hidden.Scene(hidden.Answer()), _ => Because)).Shown);
        hidden.Names["spa"] = null;
        Assert.Null((await hidden.Say(hidden.Scene(null), p => p.Lines![0], "왜요?")).Model.Prompt);

        // 같은 이름의 다른 마당 일로 바뀌었다.
        using var moved = new Inn(score: 15, plan: false);
        var sweep = moved.Known[1] with { TargetId = "yard-9" };
        moved.Known[0] = sweep;
        var answer = moved.Answer();
        Assert.Equal((RequestAnswer.Decline, "own_work"), (answer.Decision.Answer, answer.Decision.Reason));
        Assert.NotNull((await moved.Say(moved.Scene(answer), _ => "비질 때문에 창고에는 못 가요.")).Shown);
        Assert.True(moved.Nuri.TryCancel(moved.Nuri.CurrentToken));
        moved.Nuri.AdvanceTo(2);
        moved.Agenda.AdvanceTo(2);
        Assert.True(moved.Nuri.TryStart(moved.Nuri.Decide([sweep]), _ => true));
        Assert.Null((await moved.Say(moved.Scene(null), p => p.Lines![0], "왜요?")).Model.Prompt);
        Assert.Null((await moved.Say(moved.Scene(answer), p => p.Lines![0])).Model.Prompt);
    }

    [Fact]
    public async Task AnAcceptanceBelongsToTheWorkItStarted()
    {
        using var inn = new Inn();
        var first = inn.Answer(60);
        Assert.NotNull((await inn.Say(inn.Scene(first), _ => "온천 대신 창고에 갈게요.")).Shown);
        // 공개한 이유가 있으면 부탁받았다는 말로 얼버무리지 않는다. 거듭 물어도 할 말이 남는다.
        for (int i = 0; i < 4; i++)
        {
            var (shown, model) = await inn.Say(inn.Scene(null), p => p.Lines![0], "왜요?");
            Assert.NotNull(shown);
            Assert.All(model.Prompt!.Lines!, l => Assert.StartsWith("온천보다 창고", l));
        }
        Assert.True(inn.Nuri.TryCancel(inn.Nuri.CurrentToken));
        inn.Nuri.AdvanceTo(2);
        inn.Agenda.AdvanceTo(2);
        var second = inn.Answer(60);
        Assert.Equal(RequestAnswer.Accept, second.Decision.Answer);
        Assert.Null((await inn.Say(inn.Scene(null), p => p.Lines![0], "왜요?")).Model.Prompt);
        Assert.Null((await inn.Say(inn.Scene(first), p => p.Lines![0])).Model.Prompt);
        Assert.Equal("창고에 갈게요.", (await inn.Say(inn.Scene(second), p => p.Lines![0])).Shown);
    }

    [Fact]
    public async Task APlanDoesNotBorrowATargetFromAnotherOfferWithTheSameId()
    {
        using var inn = new Inn();
        inn.Known[2] = inn.Known[0] with { TargetId = "spa-east" };
        inn.Known[0] = inn.Known[0] with { TargetId = "spa-west" };
        await inn.Say(inn.Scene(inn.Answer()), _ => null);
        Assert.Contains(inn.Asked, s => s is { Id: "spa", ActivityId: 1 });
        Assert.All(inn.Asked.Where(s => s.Id == "spa"), s => Assert.Null(s.TargetId));
    }

    [Fact]
    public async Task ThePredictionIsReusedOnlyWhileTheAnswerStands()
    {
        using var inn = new Inn();
        inn.Chat.Hear("player", Request);
        var answer = inn.Answer();
        var model = new Model(_ => Because);
        using var scheduler = new SpeechScheduler(new DialogueService(model));
        async Task Pump(Func<bool> done)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            for (scheduler.Pump(); !done() && clock.ElapsedMilliseconds < 5000; scheduler.Pump()) await Task.Delay(2);
        }
        Assert.True(scheduler.Prefetch(inn.Nuri, inn.Chat, inn.Scene(answer)));
        await Pump(() => Volatile.Read(ref model.Calls) == 1);
        var kept = scheduler.Request(inn.Nuri, inn.Chat, inn.Scene(answer))!;
        await Pump(() => kept.Ready.IsCompleted);
        Assert.Equal((DialogueSource.Model, RequestAnswer.Decline, 1), (kept.Source!.Value, kept.Answer!.Value, model.Calls));
        // 준비된 말도 일정이 사라지면 표시하지 않고, 같은 답으로는 다시 만들지 않는다.
        Assert.True(inn.Agenda.TryCancel(1));
        Assert.False(inn.Nuri.TryPresentSpeech(kept, inn.Chat, inn.Scene(answer), out _));
        Assert.False(scheduler.Prefetch(inn.Nuri, inn.Chat, inn.Scene(answer)));
        Assert.Null(scheduler.Request(inn.Nuri, inn.Chat, inn.Scene(answer)));
    }

    [Fact]
    public async Task TheAutomaticLimitStillStopsNpcs()
    {
        using var inn = new Inn();
        using var dami = new NpcAgent("dami");
        var chat = new Conversation("nuri", "dami");
        var answer = inn.Answer(requester: "dami");
        var asking = new SpeechScene(new("다미", "주방 동료", "존댓말"), "nuri", "누리", "여관 마당");
        foreach (var line in new[] { Request, "왜요?" })
        {
            var turn = dami.TryBeginSpeech(chat, asking, new DialogueService(new Model(_ => line)))!;
            await turn.Ready;
            Assert.True(dami.TryPresentSpeech(turn, chat, asking, out _));
            Assert.NotNull((await inn.Say(inn.Scene(line == Request ? answer : null, listener: "dami"), p => p.Lines![0], null, chat: chat)).Shown);
        }
        Assert.Equal(4, chat.AutomaticTurns);
        Assert.Null(dami.TryBeginSpeech(chat, asking, new DialogueService(new Model(_ => Request))));
    }

    [Fact]
    public async Task ThePlayerAndAnNpcHearTheSameDecisionWithTheirOwnDisclosure()
    {
        var said = await ReasonScene.Run(new DialogueService(new Model(p => p.Lines![0])), offline: false);
        Assert.Equal(["온천 때문에 창고에는 못 가요.", "온천 때문이에요.", "창고에는 못 가요.", "이유는 말하기 어려워요.", "온천 대신 창고에 갈게요."], said);
        Assert.Empty(await ReasonScene.Run(new DialogueService(), offline: true));
    }

    [Fact]
    public void BadLabelsAndSecondPurposesFailBeforeTheModel()
    {
        foreach (var name in new[] { "", " 온천", "온천. 갈게요", "spa", "온천<|", new string('가', 21) })
            Assert.ThrowsAny<ArgumentException>(() => new SpeechLabel(name));
        using var inn = new Inn();
        inn.Chat.Hear("player", Request);
        var scene = inn.Scene(inn.Answer());
        var service = new DialogueService(new Model(_ => Because));
        foreach (var bad in new[] { scene with { Intent = "수락" }, scene with { Focus = new("창고") }, scene with { RequestOutcome = CommandResult.Accepted } })
            Assert.Throws<ArgumentException>(() => inn.Nuri.TryBeginSpeech(inn.Chat, bad, service));
    }
}
