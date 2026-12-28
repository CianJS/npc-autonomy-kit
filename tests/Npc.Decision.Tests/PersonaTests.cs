using System.Text.Json;
using Npc.Autonomy;
using Npc.Decision;
using Npc.Execution;
using Npc.Memory;
using Xunit;

namespace Tests;

public sealed class PersonaTests
{
    private static Dictionary<string, int> Points(string key, int value) => new() { [key] = value };

    private static readonly Trait Grateful = new("은혜를 잊지 않음", feelings: Points("고마움", 100), manner: "고마워서 살갑게 대함"),
        Grudging = new("거짓말을 싫어함", memories: Points("lied", -100), manner: "속은 일이 남아 말이 짧음");
    private static readonly Persona Careful = new("에이다", "존댓말", new("겁이 많음", Points("risk", -60)), Grateful, Grudging),
        Bold = new("보", "반말", new("모험을 즐김", Points("risk", 40)), Grateful, Grudging);

    private static Opportunity Job(string id, int score, int risk = 0, long ticks = 2) =>
        new(id, id, new(id, 0), _ => Evaluation.Allow(score, "open"), new ActionPolicy(ticks)) { Qualities = risk == 0 ? null : Points("risk", risk) };

    private static readonly Opportunity Mend = Job("mend", 30), Cliff = Job("cliff", 50, risk: 80);

    private static NpcAgent Agent(Persona? persona, WorkBoard? board = null) => new("npc", board: board) { Persona = persona };
    private static string Json(NpcAgent npc) => JsonSerializer.Serialize(npc.Capture("game"));

    private static RequestDecision Ask(NpcAgent npc, string requester = "cleo")
    {
        var agenda = new SharedAgenda(npc.Tick);
        Assert.True(agenda.TryPlan(1, "mend", npc.Id, npc.Tick, npc.Tick + 9));
        return npc.WeighRequest(agenda, new(Cliff, requester), [Mend]);
    }

    private sealed class Model : IDialogueModel
    {
        public string Seen = "";
        public Task<string?> GenerateAsync(DialoguePrompt prompt, CancellationToken token)
        {
            Seen = prompt.Messages![0].Content;
            return Task.FromResult<string?>("그래요, 알겠어요.");
        }
    }

    private static string Prompt(NpcAgent npc, string listener, SpeechProfile? speaker = null, SpeechFocus? focus = null)
    {
        var model = new Model();
        var chat = new Conversation(npc.Id, listener);
        chat.Hear(listener, "같이 갈래요?");
        var scene = new SpeechScene(speaker ?? npc.Persona!.Profile, listener, "상대", "마당에 있다") { Focus = focus };
        var turn = npc.TryBeginSpeech(chat, scene, new DialogueService(model));
        Assert.NotNull(turn);
        turn.Ready.GetAwaiter().GetResult();
        npc.Invalidate();
        Assert.NotEmpty(model.Seen);
        return model.Seen;
    }

    [Fact]
    public void OneDefinitionDecidesTheActionThePlanTheAnswerAndTheLine()
    {
        foreach (var (persona, chosen, points, answer) in new[] {
            (Careful, "mend", -48, RequestAnswer.Defer), (Bold, "cliff", 32, RequestAnswer.Accept) })
        {
            using var npc = Agent(persona);
            var plan = npc.Decide([Mend, Cliff]);
            Assert.Equal(chosen, plan.Selected!.Id);
            Assert.Equal((points, 0), (plan.Scores["cliff"].Persona, plan.Scores["mend"].Persona));
            Assert.Equal([new PersonaReason(persona.Traits[0].Description, "risk", points)], plan.Scores["cliff"].PersonaReasons!);
            Assert.Equal(chosen, npc.ChoosePlan(new SharedAgenda(), [new(Mend, 2, 6), new(Cliff, 2, 6)]).Selected!.Slot.Activity.Id);
            var weighed = Ask(npc);
            Assert.Equal((answer, 50L + points), (weighed.Answer, weighed.Total));
            Assert.Contains($"({persona.Traits[0].Description}, 은혜를 잊지 않음, 거짓말을 싫어함)", Prompt(npc, "cleo"));
        }
    }

    [Fact]
    public void ABoldOneVolunteersWhereOthersSeeNoReason()
    {
        var rescue = Job("rescue", -30, risk: 80) with { Incident = new(1, 5) };
        foreach (var (persona, goes) in new[] { (null, false), (Careful, false), (Bold, true) })
        {
            using var npc = Agent(persona);
            npc.Observe(new(1, 0, "cleo", "fell", 10, Perception: PerceptionType.Witness));
            Assert.Equal(goes ? "rescue" : null, npc.Decide([rescue]).Selected?.Id);
        }
    }

    [Fact]
    public void AFeelingCountsOnlyTowardThePersonItIsAbout()
    {
        using var npc = Agent(Careful);
        npc.Observe(new(1, 0, "cleo", "gift", 10, TargetId: "npc"), feeling: new("고마움", 80, 1));
        var cleo = Ask(npc);
        Assert.Equal((RequestAnswer.Accept, 82L, 32), (cleo.Answer, cleo.Total, cleo.Score!.Persona));
        Assert.Equal((RequestAnswer.Defer, 2L), (Ask(npc, "dan").Answer, Ask(npc, "dan").Total));
        Assert.Contains("[내 태도] 고마워서 살갑게 대함\n", Prompt(npc, "cleo"));
        Assert.DoesNotContain("고마", Prompt(npc, "dan"));
        Assert.Contains("내 태도는 고마워서 살갑게 대함.", Prompt(npc, "cleo", focus: new("절벽")));
        // 함께할 상대로 적은 일에도 같은 사람의 감정만 쓴다.
        var plan = npc.Decide([Mend with { Id = "with-cleo", Partner = "cleo" }, Mend with { Id = "with-dan", Partner = "dan" }]);
        Assert.Equal((80, 0), (plan.Scores["with-cleo"].Persona, plan.Scores["with-dan"].Persona));

        npc.AdvanceTo(80);   // 감정이 사라지면 행동과 말이 함께 돌아온다.
        Assert.Equal(RequestAnswer.Defer, Ask(npc).Answer);
        Assert.DoesNotContain("태도", Prompt(npc, "cleo"));
    }

    [Theory]
    [InlineData(PerceptionType.Direct, true)]
    [InlineData(PerceptionType.Witness, false)]
    [InlineData(PerceptionType.Hearsay, false)]
    public void OnlyAnUnresolvedMemoryOfOnesOwnCounts(PerceptionType perception, bool hurt)
    {
        using var npc = Agent(Bold);
        npc.Observe(new(1, 0, "cleo", "lied", 90, TargetId: hurt ? "npc" : "dan", Perception: perception));
        var answer = Ask(npc);
        Assert.Equal(hurt ? (RequestAnswer.Decline, "unwilling", -8L) : (RequestAnswer.Accept, "outweighs", 82L), (answer.Answer, answer.Reason, answer.Total));
        Assert.Equal(hurt, Prompt(npc, "cleo").Contains("속은 일이 남아"));
        Assert.Equal(RequestAnswer.Accept, Ask(npc, "dan").Answer);
        Assert.DoesNotContain("속은 일", Prompt(npc, "dan"));

        if (!hurt) return;   // 당사자만 화해할 수 있다.
        npc.Observe(new(2, 0, "cleo", "confessed", 50, TargetId: "npc"), resolves: 1);
        Assert.Equal(RequestAnswer.Accept, Ask(npc).Answer);
        Assert.DoesNotContain("속은 일", Prompt(npc, "cleo"));
    }

    [Fact]
    public async Task ARepairWhileTheLineIsBeingMadeDropsIt()
    {
        foreach (bool repaired in new[] { false, true })
        {
            using var npc = Agent(Bold);
            npc.Observe(new(1, 0, "cleo", "lied", 90, TargetId: "npc"));
            var chat = new Conversation(npc.Id, "cleo");
            var scene = new SpeechScene(Bold.Profile, "cleo", "클레오", "마당에 있다");
            var turn = npc.TryBeginSpeech(chat, scene, new DialogueService(new Model()))!;
            await turn.Ready;
            if (repaired) npc.Observe(new(2, 0, "cleo", "confessed", 50, TargetId: "npc"), resolves: 1);
            Assert.Equal(!repaired, npc.TryPresentSpeech(turn, chat, scene, out _));
        }
    }

    [Fact]
    public void TheDefinitionStaysWithTheGameAndTheSaveDoesNotChange()
    {
        using var npc = Agent(Bold);
        npc.Observe(new(1, 0, "cleo", "lied", 90, TargetId: "npc"));
        var (weighed, prompt, saved) = (Ask(npc), Prompt(npc, "cleo"), Json(npc));
        npc.Persona = null;
        Assert.Equal(saved, Json(npc));

        using var loaded = NpcAgent.Restore("game", "npc", JsonSerializer.Deserialize<AgentSnapshot>(saved)!);
        Assert.Equal((50L, 0), (Ask(loaded).Total, Ask(loaded).Score!.Persona));   // 다시 넣기 전에는 성격이 없는 NPC다.
        loaded.Persona = Bold;
        var again = Ask(loaded);
        Assert.Equal((weighed.Answer, weighed.Reason, weighed.Total), (again.Answer, again.Reason, again.Total));
        Assert.Equal(weighed.Score!.PersonaReasons!, again.Score!.PersonaReasons!);
        Assert.Equal(prompt, Prompt(loaded, "cleo"));
    }

    [Fact]
    public void TheSceneCannotContradictThePersonaAndNonusersKeepTheirPrompt()
    {
        var written = new SpeechProfile("에이다", "겁이 없음", "반말");
        using var npc = Agent(Careful);
        var prompt = Prompt(npc, "cleo", written);
        Assert.DoesNotContain("겁이 없음", prompt);
        Assert.Contains("겁이 많음", prompt);
        Assert.Contains("반드시 반말", prompt);   // 말투는 상대에 맞춰 장면에서 바꿀 수 있다.

        using var plain = Agent(null);
        plain.Observe(new(1, 0, "cleo", "lied", 90, TargetId: "npc"), feeling: new("고마움", 80, 1));
        Assert.Contains("(겁이 없음)", Prompt(plain, "cleo", written));
        Assert.DoesNotContain("태도", Prompt(plain, "cleo", written));
        var plan = plain.Decide([Mend, Cliff]);
        Assert.Equal(("cliff", 0, true), (plan.Selected!.Id, plan.Scores["cliff"].Persona, plan.Scores["cliff"].PersonaReasons == null));
    }

    [Fact]
    public void ACommandStaysACommandAndANewPersonaKeepsTheWork()
    {
        using var npc = Agent(Careful);
        var before = npc.Decide([Mend, Cliff]);
        npc.Persona = Bold;
        Assert.False(npc.TryStart(before, _ => true));

        npc.Persona = new("에이다", "존댓말", new Trait("겁이 아주 많음", Points("risk", -100)));
        var order = npc.Decide([Mend, Cliff], request: "cliff", requester: "cleo");
        Assert.Equal((CommandResult.Accepted, "cliff"), (order.Decision.Command, order.Selected!.Id));
        Assert.True(npc.TryStart(order, _ => true));
        var token = npc.CurrentToken;
        npc.Persona = Bold;
        npc.AdvanceTo(2);
        Assert.True(npc.TryComplete(token, _ => true));
    }

    [Fact]
    public void ABadDefinitionFailsWhenItIsMade()
    {
        Assert.ThrowsAny<ArgumentException>(() => new Persona("에이다", "존댓말"));
        Assert.ThrowsAny<ArgumentException>(() => new Persona("에이다", "존댓말", new Trait(new string('가', 50)), new Trait(new string('나', 50))));
        Assert.ThrowsAny<ArgumentException>(() => new Trait("두 줄\n성격"));
        Assert.ThrowsAny<ArgumentException>(() => new Trait("겁이 많음", Points("risk", 101)));
        Assert.ThrowsAny<ArgumentException>(() => new Trait("겁이 많음", Points("risk", 1), manner: "언제 보일지 모름"));
        using var npc = Agent(Careful);
        Assert.Throws<ArgumentException>(() => npc.Decide([Job("bad", 1, risk: 101)]));
        var source = Points("risk", 10);
        var trait = new Trait("용감함", source);
        source["risk"] = -10;
        Assert.Equal(10, trait.Work["risk"]);
    }
}
