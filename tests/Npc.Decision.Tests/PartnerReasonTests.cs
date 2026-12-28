using System.Text.Json;
using Npc.Autonomy;
using Npc.Decision;
using Npc.Execution;
using Npc.Memory;
using Xunit;

namespace Tests;

// 누리는 민호(player)에게 먼저 부탁하는 편이지만, 어제 민호가 부탁을 지나쳤다면 오늘은 다미에게 간다.
public sealed class PartnerReasonTests
{
    private const string True = "어제 부탁을 지나친 일 때문에 다미에게 먼저 부탁하기로 했어요.";
    private static readonly Persona Nuri = new("누리", "존댓말", new Trait("정이 많음"),
        new Trait("무시당하면 오래 기억함", memories: new Dictionary<string, int> { ["passed-by"] = -50, ["turned-down"] = -20 }));

    private static Opportunity Ask(string id, string partner, int score, string goal = "help") =>
        new(id, partner, new(goal, 0), _ => Evaluation.Allow(score, "heavy"), new ActionPolicy(2)) { Partner = partner };
    private static readonly Opportunity[] Options = { Ask("ask-player", "player", 60), Ask("ask-dami", "dami", 50) };

    private static NpcAgent Npc(string? past = null, PerceptionType seen = PerceptionType.Direct, int importance = 80)
    {
        var npc = new NpcAgent("nuri") { Persona = Nuri };
        if (past != null) npc.Observe(new Experience(1, 0, "player", past, importance, TargetId: seen == PerceptionType.Direct ? "nuri" : "cleo", Perception: seen));
        return npc;
    }

    private static SpeechLabel? Names(SpeechSubject s) => s switch
    {
        { Kind: SpeechSubjectKind.Memory, Id: "passed-by" } => new("어제 부탁을 지나친 일"),
        { Kind: SpeechSubjectKind.Partner, Id: "dami" } => new("다미"),
        _ => null
    };

    private static SpeechScene Scene(string listener, Func<SpeechSubject, SpeechLabel?>? names = null, bool partner = true) =>
        new(Nuri.Profile, listener, "민호", "여관 마당에 있다")
        {
            WhileWorking = true,
            Facts = new SpeechFacts(names ?? Names) { Partner = partner ? new PartnerQuestion("ask-dami", Options) : null }
        };

    private sealed class Model(string? line = null) : IDialogueModel
    {
        public TaskCompletionSource? Gate { get; init; }
        public DialoguePrompt? Last { get; private set; }
        public async Task<string?> GenerateAsync(DialoguePrompt prompt, CancellationToken token)
        {
            Last = prompt;
            if (Gate != null) await Gate.Task;
            return line ?? prompt.Lines?[0] ?? "글쎄요.";
        }
    }

    [Fact]
    public void TheReasonIsTheMemoryThatReallyTurnedTheChoice()
    {
        using var fresh = Npc();
        Assert.Equal("ask-player", fresh.Decide(Options).Selected!.Id);
        Assert.Null(fresh.WhyNot("player", "ask-dami", Options));

        using var hurt = Npc("passed-by");
        Assert.Equal("ask-dami", hurt.Decide(Options).Selected!.Id);
        Assert.Equal(new PartnerReason("ask-dami", "dami", "player", "passed-by", 1, -40), hurt.WhyNot("player", "ask-dami", Options));
        Assert.Null(hurt.WhyNot("dami", "ask-dami", Options));
        Assert.Null(hurt.WhyNot("cleo", "ask-dami", Options));
        Assert.Empty(hurt.Bonds);   // 지나친 부탁은 어긴 약속이 아니다.
        Assert.Equal(50, hurt.Trust.Get("player"));

        using var refused = Npc("turned-down");
        Assert.Equal("ask-dami", refused.Decide(Options).Selected!.Id);
        Assert.Equal(("turned-down", -16), refused.WhyNot("player", "ask-dami", Options) is { } no ? (no.Kind, no.Points) : default);
    }

    [Fact]
    public void ACoincidenceIsNotBlamedOnTheListener()
    {
        using var npc = Npc("passed-by");
        PartnerReason? Why(params Opportunity[] options) => npc.WhyNot("player", "ask-dami", options);
        Assert.Null(Why(Ask("ask-player", "player", 40), Options[1]));                          // 어제 일이 없었어도 다미였다.
        Assert.Null(Why(Options[0] with { Evaluate = _ => Evaluation.Block("away") }, Options[1]));
        Assert.Null(Why(Ask("ask-player", "player", 60, "chat"), Options[1]));                 // 다른 목표의 후보다.
        Assert.Null(Why(Options[1]));
        Assert.Null(Why(Options[0], Ask("ask-dami", "dami", 10)));                             // 지금은 민호가 앞선다.

        using var witness = Npc("passed-by", PerceptionType.Witness);
        using var heard = Npc("passed-by", PerceptionType.Hearsay);
        foreach (var other in new[] { witness, heard })
        {
            Assert.Equal("ask-player", other.Decide(Options).Selected!.Id);
            Assert.Null(other.WhyNot("player", "ask-dami", Options));
        }

        using var ordered = Npc("passed-by");
        Assert.True(ordered.TryStart(ordered.Decide(Options, request: "ask-dami", requester: "boss"), _ => true));
        Assert.Null(ordered.WhyNot("player", "ask-dami", Options));
    }

    [Theory]
    [InlineData(null, True)]
    [InlineData("어제 부탁을 지나친 일 때문이에요.", "어제 부탁을 지나친 일 때문이에요.")]
    [InlineData("민호 씨가 약속을 어겨서 그래요.", null)]
    [InlineData("다미가 부탁을 지나쳤어요.", null)]
    [InlineData("그냥 다미가 더 좋아요.", null)]
    public async Task OnlyTheTrueReasonIsShown(string? generated, string? shown)
    {
        using var npc = Npc("passed-by");
        Assert.True(npc.TryStart(npc.Decide(Options), _ => true));
        var token = npc.CurrentToken;
        var chat = new Conversation("nuri", "player");
        chat.Hear("player", "왜?");
        var model = new Model(generated ?? True);
        var turn = npc.TryBeginSpeech(chat, Scene("player"), new DialogueService(model))!;
        Assert.Null(turn.Answer);
        await turn.Ready;
        Assert.Equal(shown != null, npc.TryPresentSpeech(turn, chat, Scene("player"), out var line));
        Assert.Equal(shown, line?.Text);
        Assert.Equal(token, npc.CurrentToken);
        Assert.Equal(4, model.Last!.Lines!.Count);
        Assert.DoesNotContain(model.Last.Messages!, m => m.Content.Contains("passed-by") || m.Content.Contains("dami") || m.Content.Contains("player"));

        if (shown == null) return;
        chat.Hear("player", "왜요?");
        var again = npc.TryBeginSpeech(chat, Scene("player"), new DialogueService(new Model()))!;
        await again.Ready;
        Assert.True(npc.TryPresentSpeech(again, chat, Scene("player"), out var next));
        Assert.NotEqual(shown, next!.Text);
    }

    [Fact]
    public async Task NobodyElseHearsItAndAHiddenReasonIsNotReplacedByAnInventedOne()
    {
        using var npc = Npc("passed-by");
        var service = new DialogueService(new Model());
        Conversation Heard(string listener, string text)
        {
            var talk = new Conversation("nuri", listener);
            talk.Hear(listener, text);
            return talk;
        }
        Assert.Null(npc.TryBeginSpeech(Heard("dami", "왜?"), Scene("dami"), service));
        Assert.Null(npc.TryBeginSpeech(Heard("cleo", "왜?"), Scene("cleo"), service));
        Assert.Null(npc.TryBeginSpeech(Heard("player", "왜?"), Scene("player", _ => null), service));
        // 이유를 묻지 않았으면 평소처럼 대화한다.
        var weather = Heard("player", "오늘 날씨 좋네요.");
        var small = npc.TryBeginSpeech(weather, Scene("player"), service)!;
        await small.Ready;
        Assert.True(npc.TryPresentSpeech(small, weather, Scene("player"), out var free));
        Assert.Equal("글쎄요.", free!.Text);

        var model = new Model();
        var chat = Heard("player", "왜?");
        var turn = npc.TryBeginSpeech(chat, Scene("player", s => s.Kind == SpeechSubjectKind.Partner ? null : Names(s)), new DialogueService(model))!;
        await turn.Ready;
        Assert.Equal(3, model.Last!.Lines!.Count);
        Assert.DoesNotContain(model.Last.Messages!, m => m.Content.Contains("다미"));
    }

    [Theory]
    [InlineData("repaired")]
    [InlineData("hidden")]
    [InlineData("other_listener")]
    [InlineData("restored")]
    [InlineData("spoke_again")]
    public async Task ALateReasonIsDropped(string change)
    {
        using var npc = Npc("passed-by");
        var gate = new TaskCompletionSource();
        var chat = new Conversation("nuri", "player");
        chat.Hear("player", "왜?");
        var turn = npc.TryBeginSpeech(chat, Scene("player"), new DialogueService(new Model { Gate = gate }))!;
        var (speaker, where, scene) = (npc, chat, Scene("player"));
        switch (change)
        {
            case "repaired": npc.Observe(new Experience(2, 0, "player", "helped", 60, TargetId: "nuri"), 10, resolves: 1); break;
            case "hidden": scene = Scene("player", _ => null); break;
            case "other_listener": (where, scene) = (new Conversation("nuri", "cleo"), Scene("cleo")); break;
            case "restored": speaker = Load(npc); break;
            case "spoke_again": chat.Hear("player", "아니에요."); break;
        }
        gate.SetResult();
        await turn.Ready;
        Assert.False(speaker.TryPresentSpeech(turn, where, scene, out var line));
        Assert.Null(line);
        Assert.Null(speaker.LastSpokeAt);
    }

    [Fact]
    public void ARealRepairReturnsTheChoiceAndSurvivesASave()
    {
        using var hurt = Load(Npc("passed-by"));
        Assert.Equal(("ask-dami", 1L), (hurt.Decide(Options).Selected!.Id, hurt.WhyNot("player", "ask-dami", Options)!.EventId));
        hurt.Observe(new Experience(2, 0, "player", "helped", 60, TargetId: "nuri"), 10, resolves: 1);
        using var repaired = Load(hurt);
        Assert.Equal("ask-player", repaired.Decide(Options).Selected!.Id);
        Assert.Null(repaired.WhyNot("player", "ask-dami", Options));
        Assert.Equal(60, repaired.Trust.Get("player"));
    }

    // 셋째 사람이 실제로 뽑혔다면 민호의 일은 참이어도 이유가 아니다. 그 기억이 없어도 60은 70에 진다.
    [Fact]
    public void AnUnselectedAlternativeIsNeverExplained()
    {
        using var npc = Npc("passed-by");
        Opportunity[] three = [.. Options, Ask("ask-cleo", "cleo", 70)];
        Assert.Equal("ask-cleo", npc.Decide(three).Selected!.Id);
        Assert.Null(npc.WhyNot("player", "ask-dami", three));
        Assert.Null(npc.WhyNot("player", "ask-cleo", three));
    }

    [Fact]
    public void AnotherRunningJobIsNotTheChoiceBeingExplained()
    {
        using var npc = Npc("passed-by");
        Assert.True(npc.TryStart(npc.Decide([.. Options, Ask("ask-cleo", "cleo", 70)]), _ => true));
        Assert.Null(npc.WhyNot("player", "ask-dami", Options));
    }

    [Fact]
    public void AmbiguousIdsAreNotExplained()
    {
        using var npc = Npc("passed-by");
        Assert.Null(npc.WhyNot("player", "ask-dami", [.. Options, Ask("ask-dami", "cleo", 45)]));
    }

    // 둘 가운데 하나만 없었어도 결과는 같았으므로 어느 한 사건을 탓하지 않는다.
    [Fact]
    public void RepeatedEventsAreOneKindNotOneCulprit()
    {
        using var npc = Npc("passed-by");
        npc.Observe(new Experience(2, 0, "player", "passed-by", 80, TargetId: "nuri"));
        var why = npc.WhyNot("player", "ask-dami", Options)!;
        Assert.Equal("passed-by", why.Kind);
        Assert.Null(why.EventId);

        // 작은 일이 더 있어도 큰 일 하나만 없었다면 민호였다.
        using var once = Npc("passed-by");
        once.Observe(new Experience(2, 0, "player", "passed-by", 10, TargetId: "nuri"));
        Assert.Equal(1, once.WhyNot("player", "ask-dami", Options)!.EventId);
    }

    // 60-8-8은 50에 지지만 어느 하나만 없어도 52로 이긴다. 둘 중 하나만 골라 그것 때문이라고 하지 않는다.
    [Theory]
    [InlineData(16, 40)]
    [InlineData(18, 40)]
    [InlineData(16, 45)]
    public void TwoKindsThatEachTurnTheChoiceAreNotReducedToOne(int passed, int refused)
    {
        foreach (bool refusedFirst in new[] { false, true })
        {
            using var npc = refusedFirst ? Npc("turned-down", importance: refused) : Npc("passed-by", importance: passed);
            Assert.Equal("ask-player", npc.Decide(Options).Selected!.Id);
            npc.Observe(refusedFirst ? new Experience(2, 0, "player", "passed-by", passed, TargetId: "nuri")
                : new Experience(2, 0, "player", "turned-down", refused, TargetId: "nuri"));
            Assert.Equal("ask-dami", npc.Decide(Options).Selected!.Id);
            Assert.Null(npc.WhyNot("player", "ask-dami", Options));

            var model = new Model();
            var chat = new Conversation("nuri", "player");
            chat.Hear("player", "왜?");
            Assert.Null(npc.TryBeginSpeech(chat, Scene("player", NameBoth), new DialogueService(model)));
            Assert.Null(model.Last);
        }
    }

    // 60-12-8=40. 다미가 50이면 지나친 일만 결과를 가르고, 45로 내려가면 거절한 일도 혼자서 가른다.
    [Theory]
    [InlineData(50, true)]
    [InlineData(45, false)]
    public async Task ASecondKindThatBeginsToMatterMeanwhileSilencesTheLine(int later, bool shown)
    {
        using var npc = Npc("passed-by", importance: 24);
        npc.Observe(new Experience(2, 0, "player", "turned-down", 40, TargetId: "nuri"));
        int score = 50;
        Opportunity[] options = [Options[0], Options[1] with { Evaluate = _ => Evaluation.Allow(score, "heavy") }];
        Assert.Equal(("passed-by", 1L), npc.WhyNot("player", "ask-dami", options) is { } why ? (why.Kind, why.EventId) : default);
        var scene = Scene("player") with { Facts = new SpeechFacts(NameBoth) { Partner = new PartnerQuestion("ask-dami", options) } };
        var gate = new TaskCompletionSource();
        var chat = new Conversation("nuri", "player");
        chat.Hear("player", "왜?");
        var turn = npc.TryBeginSpeech(chat, scene, new DialogueService(new Model { Gate = gate }))!;
        score = later;
        gate.SetResult();
        await turn.Ready;
        Assert.Equal("ask-dami", npc.Decide(options).Selected!.Id);
        Assert.Equal(shown, npc.TryPresentSpeech(turn, chat, scene, out var line));
        Assert.Equal(shown, line != null);
    }

    private static SpeechLabel? NameBoth(SpeechSubject s) =>
        s is { Kind: SpeechSubjectKind.Memory, Id: "turned-down" } ? new("부탁을 거절한 일") : Names(s);

    [Fact]
    public async Task TheLabelIsAskedAboutTheRightPersonAndEvent()
    {
        using var npc = Npc("passed-by");
        var asked = new List<SpeechSubject>();
        var scene = Scene("player", s => { asked.Add(s); return Names(s); });
        var chat = new Conversation("nuri", "player");
        chat.Hear("player", "왜?");
        var gate = new TaskCompletionSource();
        var turn = npc.TryBeginSpeech(chat, scene, new DialogueService(new Model { Gate = gate }))!;
        Assert.Contains(asked, s => s.Kind == SpeechSubjectKind.Memory && s.Id == "passed-by" && s.TargetId == "player" && s.EventId == 1);
        // 그사이 또 지나쳤다면 “어제 일” 하나 때문이라는 말은 더는 맞지 않는다.
        npc.Observe(new Experience(2, 0, "player", "passed-by", 80, TargetId: "nuri"));
        gate.SetResult();
        await turn.Ready;
        Assert.False(npc.TryPresentSpeech(turn, chat, scene, out _));
    }

    [Fact]
    public void WhatTheGameForbidsOrOrdersIsNotAGrudge()
    {
        using var npc = Npc("passed-by");
        Assert.NotNull(npc.WhyNot("player", "ask-dami", Options, valid: _ => true));
        Assert.Null(npc.WhyNot("player", "ask-dami", Options, valid: a => a.TargetId != "player"));   // 어차피 민호에게는 갈 수 없었다.
        Assert.Null(npc.WhyNot("player", "ask-dami", Options, valid: a => a.TargetId != "dami"));

        // 다미에게 갈 수 없어 클레오가 뽑혔을 때도 실제 선택만 설명한다.
        Opportunity[] three = [.. Options, Ask("ask-cleo", "cleo", 45)];
        Assert.Equal("cleo", npc.WhyNot("player", "ask-cleo", three, valid: a => a.TargetId != "dami")?.Partner);
        Assert.Null(npc.WhyNot("player", "ask-cleo", three));

        npc.Decide(Options, request: "ask-dami", requester: "boss");   // 받았지만 아직 시작하지 않은 명령
        Assert.Null(npc.WhyNot("player", "ask-dami", Options));
    }

    [Fact]
    public void PlansAndABrokenPromiseAreLeftToTheirOwnExplanations()
    {
        using var npc = Npc("passed-by");
        var plan = new Goal("roof", 0) { Aim = new Aim([new FactRange("roof")]) };
        Opportunity Step(int score) => new("cut", "wood", plan, _ => Evaluation.Allow(score, "wood"))
            { Step = new PlanStep([], [new FactChange("roof", 1)]) };
        Assert.Equal("passed-by", npc.WhyNot("player", "ask-dami", [.. Options, Step(30)])?.Kind);
        Assert.Null(npc.WhyNot("player", "ask-dami", [.. Options, Step(55)]));
        Assert.Null(npc.WhyNot("player", "ask-dami", [Options[0], Options[1] with { Goal = plan, Step = new PlanStep([], [new FactChange("roof", 1)]) }]));

        using var let = new NpcAgent("nuri") { Persona = new Persona("누리", "존댓말", new Trait("약속을 중시함",
            memories: new Dictionary<string, int> { ["npc.deed.broken"] = -50 })) };
        using var worker = new NpcAgent("player");
        Assert.True(worker.TryStart(worker.Decide([Ask("air", "blankets", 40)], request: "air", requester: "nuri"), _ => true));
        Assert.True(worker.TryFail(worker.CurrentToken, "forgot"));
        Assert.Equal(DeedEffect.Broken, let.ObserveDeed(1, worker.LastDeed!, 9));
        Assert.Equal("ask-dami", let.Decide(Options).Selected!.Id);   // 60-9-4 < 50 < 60-9. 성격이 뺀 점수가 갈랐어도 지나친 일로 말하지 않는다.
        Assert.Single(let.Bonds);
        Assert.Null(let.WhyNot("player", "ask-dami", Options));
    }

    // 욕구가 목표를 정하는 실제 판단과 같은 답을 내는지, 세 사람과 저장본에서 확인한다.
    [Theory]
    [InlineData(0, "ask-dami", true)]
    [InlineData(100, "nap", false)]
    public void TheQueryAgreesWithTheRealDecision(int tired, string selected, bool explained)
    {
        using var first = new NpcAgent("nuri", [new Need("rest", Level: tired)]) { Persona = Nuri };
        first.Observe(new Experience(1, 0, "player", "passed-by", 80, TargetId: "nuri"));
        using var npc = Load(first);
        Opportunity[] options = [.. Options, Ask("ask-cleo", "cleo", 45),
            new("nap", "bed", new("day", 0), _ => Evaluation.Allow(10, "free"), new ActionPolicy(1) { Serves = new Relief("rest", 80) })];
        Assert.Equal(explained, npc.WhyNot("player", "ask-dami", options) != null);
        var plan = npc.Decide(options);
        Assert.Equal(selected, plan.Selected!.Id);
        Assert.Equal(explained, npc.WhyNot("player", "ask-dami", options) != null);
        Assert.True(npc.TryStart(plan, _ => true));
        using var loaded = Load(npc);
        Assert.Equal(npc.WhyNot("player", "ask-dami", options), loaded.WhyNot("player", "ask-dami", options));
        Assert.Equal(explained, loaded.WhyNot("player", "ask-dami", options) != null);
    }

    [Fact]
    public void AskingWhyDoesNotSpendThePlan()
    {
        using var npc = Npc("passed-by");
        Opportunity[] three = [.. Options, Ask("ask-cleo", "cleo", 45)];
        var plan = npc.Decide(three);
        Assert.Equal("passed-by", npc.WhyNot("player", "ask-dami", three)?.Kind);
        Assert.Null(npc.WhyNot("player", "ask-dami", [.. three, Ask("ask-bo", "bo", 90)]));
        Assert.True(npc.TryStart(plan, _ => true));
        Assert.Equal("ask-dami", npc.Execution.Current!.ActionId);
        Assert.Equal("passed-by", npc.WhyNot("player", "ask-dami", three)?.Kind);   // 하고 있는 일도 같은 이유로 설명한다.
    }

    [Theory]
    [InlineData(45, true)]
    [InlineData(70, false)]
    public async Task AThirdPersonAppearingMeanwhileIsWeighedAtDisplay(int score, bool shown)
    {
        using var npc = Npc("passed-by");
        bool here = false;
        var cleo = Ask("ask-cleo", "cleo", score) with { Evaluate = _ => here ? Evaluation.Allow(score, "free") : Evaluation.Block("away") };
        Opportunity[] options = [.. Options, cleo];
        var scene = Scene("player") with { Facts = new SpeechFacts(Names) { Partner = new PartnerQuestion("ask-dami", options) } };
        var gate = new TaskCompletionSource();
        var chat = new Conversation("nuri", "player");
        chat.Hear("player", "왜?");
        var turn = npc.TryBeginSpeech(chat, scene, new DialogueService(new Model { Gate = gate }))!;
        here = true;
        gate.SetResult();
        await turn.Ready;
        Assert.Equal(shown, npc.TryPresentSpeech(turn, chat, scene, out _));
    }

    // 누가 뽑혔고 부탁이 누구에게 전해졌는지는 장면이 직접 확인한다. 모델이 거짓을 말하면 행동은 같고 말만 빠진다.
    [Theory]
    [InlineData("AfterHandoff", false)]
    [InlineData("AfterHandoff", true)]
    [InlineData("EnRoute", false)]
    [InlineData("WordsOnly", false)]
    [InlineData("None", false)]
    public async Task TheShowcaseSaysOnlyWhatItsStateSupports(string help, bool damiDrops)
    {
        var way = Enum.Parse<PlayerHelp>(help);
        foreach (bool everyTick in new[] { false, true })
        {
            Assert.Equal(2, await PartnerScene.Run(new DialogueService(new Model()), offline: false, way, damiDrops, everyTick));
            Assert.Equal(0, await PartnerScene.Run(new DialogueService(new Model("민호 씨가 약속을 어겨서 그래요.")), offline: false, way, damiDrops, everyTick));
            Assert.Equal(0, await PartnerScene.Run(new DialogueService(), offline: true, way, damiDrops, everyTick));
        }
    }

    private static NpcAgent Load(NpcAgent npc)
    {
        var saved = JsonSerializer.Deserialize<AgentSnapshot>(JsonSerializer.Serialize(npc.Capture("inn")))!;
        var next = NpcAgent.Restore("inn", "nuri", saved);
        next.Persona = Nuri;
        return next;
    }
}
