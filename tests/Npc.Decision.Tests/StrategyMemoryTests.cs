using System.Text.Json;
using Npc.Autonomy;
using Npc.Decision;
using Npc.Execution;
using Xunit;

namespace Tests;

/// <summary>차를 내야 하는데 끓인 차가 없다. 주전자와 냄비는 평소 후보에 없고, 내기만 게임의 평소 후보다.</summary>
public sealed class StrategyMemoryTests
{
    private const string Kettle = "kettle", Pot = "pot", Serve = "serve", Prefix = "npc.strategy:";

    // 답은 정해 둔 것이다. 모델의 품질이 아니라 기억과 요청이 오가는 길을 본다.
    private sealed class Model : IStrategyModel
    {
        public readonly List<StrategyProblem> Asked = [];
        public string? First = Kettle;
        public Task<IReadOnlyList<int>?> ProposeAsync(StrategyProblem problem, CancellationToken token)
        {
            Asked.Add(problem);
            return Task.FromResult<IReadOnlyList<int>?>(First == null ? [] : [IndexOf(problem, First), IndexOf(problem, Serve)]);
        }
    }

    private sealed class Stuck(Task<IReadOnlyList<int>?> answer) : IStrategyModel
    {
        public Task<IReadOnlyList<int>?> ProposeAsync(StrategyProblem problem, CancellationToken token) => answer;
    }

    private static int IndexOf(StrategyProblem problem, string id) => problem.Primitives.ToList().FindIndex(p => p.Id == id);

    private sealed class Kitchen : IStrategyWorld
    {
        private static readonly PlanStep Boil = new([new("water")], [new("tea", 1), new("water", -1)]), Give = new([new("tea")], [new("served", 1), new("tea", -1)]);
        public readonly Dictionary<string, int> Known = new() { ["served"] = 0, ["tea"] = 0, ["water"] = 5 };
        public readonly HashSet<string> Gone = [];
        public readonly List<string> Applied = [];
        public readonly Goal Goal = new("tea", 10) { Aim = new([new("served")]) };
        public ActionPolicy Policy = new(2, Cooldown: 0);
        public string? Partner;
        public Func<Activity, bool> Allow = _ => true;
        public Func<Deed, bool> Works = _ => true;
        public int Rating;
        public Func<StrategyPrimitive, StrategyPrimitive> Change = p => p;

        public IReadOnlyList<Opportunity> Options(NpcAgent npc) =>
            [new(Serve, "guest", Goal, _ => Evaluation.Allow(10, "waiting"), new(1, Cooldown: 0)) { Step = Give }];
        public IReadOnlyDictionary<string, int> Facts(NpcAgent npc) => Known;
        public bool Allows(NpcAgent npc, Activity job) => Allow(job);
        public IReadOnlyList<StrategyPrimitive> Primitives(NpcAgent npc, string goalId) =>
            new StrategyPrimitive[] { new(Pot, "hearth", "냄비로 끓이기", Boil), new(Kettle, "stove", "주전자로 끓이기", Boil), new(Serve, "guest", "차 내기", Give) }
                .Where(p => !Gone.Contains(p.Id)).Select(Change).ToArray();
        public Opportunity? Action(NpcAgent npc, StrategyPrimitive p) => new(p.Id, p.TargetId, Goal, _ => Evaluation.Allow(10, "ok"), Policy) { Partner = Partner };

        public int Apply(NpcAgent npc, Deed deed)
        {
            if (deed.Status == EndStatus.Failed) return 0;
            if (!Works(deed)) return Rating;
            Applied.Add(deed.ActionId);
            foreach (var e in Primitives(npc, "tea").Single(p => deed.ActionId == (p.Id == Serve ? p.Id : p.ActionId)).Step.Effects) Known[e.Fact] += e.Value;
            return Rating;
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheGameCanOptInToABoundedSearchWithoutInference(bool online)
    {
        using var t = new Table();
        Assert.Null(t.Ask(spareTime: false));
        Assert.Null(t.Ask(t.Offline));
        using var advisor = new StrategyAdvisor(online ? t.Model : null, planWhenDeferred: true);
        var request = t.Ask(advisor, spareTime: !online)!;
        await request.Ready.WaitAsync(TimeSpan.FromSeconds(8));
        Assert.True(request.FromPlanner);
        Assert.False(request.FromMemory);
        Assert.Equal(0, t.Memory.Count);
        Assert.Empty(t.World.Applied);
        Assert.Equal(StrategyState.Confirmed, t.Finish(request).State);
        Assert.Equal(2, t.World.Applied.Count);
        Assert.Equal(1, t.Memory.Count);
        t.Again();
        var again = t.Ask(advisor, spareTime: false)!;
        Assert.True(again.FromMemory);
        Assert.False(again.FromPlanner);
        Assert.Equal(StrategyState.Confirmed, t.Finish(again).State);
        Assert.Empty(t.Model.Asked);
    }

    [Fact]
    public async Task ADeferredSearchSkipsTheRefusedActionAndStillChecksAvailability()
    {
        using var t = new Table();
        t.World.Policy = t.World.Policy with { NeedsConsent = true };
        var run = t.Driver.Follow(await t.Fresh());
        t.Driver.Step(t.Npc.Tick);
        Assert.True(t.Npc.TryCancel(t.Npc.CurrentToken, "declined"));
        t.Driver.Step(t.Npc.Tick + 1);
        Assert.Equal(StrategyState.Vetoed, run.State);
        t.World.Policy = t.World.Policy with { NeedsConsent = false };
        using var advisor = new StrategyAdvisor(t.Model, planWhenDeferred: true);
        var request = t.Ask(advisor, spareTime: false)!;
        await request.Ready.WaitAsync(TimeSpan.FromSeconds(8));
        Assert.Equal([Pot, Serve], request.Steps.Select(p => p.Id));
        t.World.Gone.Add(Pot);
        Assert.Equal(StrategyState.Unavailable, t.Finish(request).State);
        Assert.Empty(t.World.Applied);
        Assert.Single(t.Model.Asked);
        Assert.Equal(0, t.Memory.Count);
    }

    [Fact]
    public async Task ADeferredMissDoesNotSuppressOrOverrideTheFirstModelAnswer()
    {
        using var t = new Table();
        t.Model.First = null;
        using var advisor = new StrategyAdvisor(t.Model, restMilliseconds: 0, planWhenDeferred: true);
        t.World.Gone.UnionWith([Pot, Kettle]);
        var deferred = t.Ask(advisor, spareTime: false)!;
        await deferred.Ready.WaitAsync(TimeSpan.FromSeconds(8));
        Assert.Equal(StrategyOutcome.NoIdea, deferred.Outcome);
        Assert.True(SpinWait.SpinUntil(() => !advisor.IsBusy, 8000));
        Assert.Null(t.Ask(advisor, spareTime: false));
        var online = t.Ask(advisor)!;
        await online.Ready.WaitAsync(TimeSpan.FromSeconds(8));
        Assert.False(online.FromPlanner);
        Assert.Equal(StrategyOutcome.NoIdea, online.Outcome);
        Assert.True(SpinWait.SpinUntil(() => !advisor.IsBusy, 8000));
        t.World.Gone.Clear();
        var solvable = t.Ask(advisor)!;
        await solvable.Ready.WaitAsync(TimeSpan.FromSeconds(8));
        Assert.False(solvable.FromPlanner);
        Assert.Equal(StrategyOutcome.NoIdea, solvable.Outcome);
        Assert.Equal(2, t.Model.Asked.Count);
        Assert.Empty(t.World.Applied);
    }

    [Fact]
    public async Task ARefusalSurvivesRepeatedQuestionsAndRejectsAnOldProposal()
    {
        using var t = new Table();
        var stale = await t.Fresh();
        t.World.Policy = t.World.Policy with { NeedsConsent = true };
        var run = t.Driver.Follow(await t.Fresh());
        t.Driver.Step(t.Npc.Tick);
        Assert.True(t.Npc.TryCancel(t.Npc.CurrentToken, "declined"));
        t.Driver.Step(t.Npc.Tick + 1);
        Assert.Equal(StrategyState.Vetoed, run.State);
        t.World.Policy = t.World.Policy with { NeedsConsent = false };
        var delayed = t.Finish(stale);
        Assert.Equal(StrategyState.Vetoed, delayed.State);
        Assert.Equal(StrategyCause.Refused, Assert.Single(t.Memory.Setbacks).Cause);
        t.Memory = StrategyMemory.Restore("g", "host", Json(t.Memory.Capture()));
        for (int i = 0; i <= StrategyMemory.MaxShown; i++)
        {
            var refused = await t.Fresh();
            Assert.Equal(StrategyOutcome.Invalid, refused.Outcome);
            Assert.Empty(refused.Steps);
            Assert.False(refused.FromMemory);
        }
        Assert.Empty(t.World.Applied);
        t.Model.First = Pot;
        Assert.Equal(StrategyState.Confirmed, t.Finish(await t.Fresh()).State);
        Assert.Equal(StrategyCause.Refused, Assert.Single(t.Memory.Setbacks).Cause);
    }

    [Fact]
    public async Task AnOldSuccessCannotBringBackARefusedLaterStep()
    {
        using var t = new Table();
        await t.Learn();
        var saved = Json(t.Memory.Capture()) with { Setbacks = [new("tea", Serve, "guest", StrategyCause.Refused)] };
        t.Memory = StrategyMemory.Restore("g", "host", saved);
        Assert.Null(t.Ask(t.Offline));
        var denied = await t.Fresh();
        Assert.Equal(StrategyOutcome.Invalid, denied.Outcome);
        Assert.Empty(denied.Steps);
        using var advisor = new StrategyAdvisor(planWhenDeferred: true);
        var deferred = t.Ask(advisor)!;
        await deferred.Ready.WaitAsync(TimeSpan.FromSeconds(8));
        Assert.True(deferred.FromPlanner);
        Assert.Equal(StrategyOutcome.NoIdea, deferred.Outcome);
        Assert.Equal(2, t.World.Applied.Count);
    }

    private sealed class Table : IDisposable
    {
        public readonly Kitchen World = new();
        public readonly Model Model = new();
        public readonly StrategyAdvisor Advisor, Offline = new(cooldownMilliseconds: 0);
        public StrategyMemory Memory;
        public NpcAgent Npc;
        public NpcDriver Driver;

        public Table(int cooldown = 0, StrategyMemory? memory = null, Persona? persona = null)
        {
            Memory = memory ?? new("g", "host");
            Advisor = new(Model, cooldownMilliseconds: cooldown, restMilliseconds: 0);
            Npc = new("host") { Persona = persona };
            Driver = new(Npc, World);
        }

        public void Use(NpcAgent npc)
        {
            Npc.Dispose();
            (Npc, Driver) = (npc, new(npc, World));
        }

        public StrategyRequest? Ask(StrategyAdvisor? advisor = null, bool spareTime = true) => Driver.Step(Npc.Tick).Plan is not { } plan ? null
            : (advisor ?? Advisor).TryRequest(Npc, plan, "tea", World.Primitives(Npc, "tea"), fact => fact, spareTime, Memory);

        /// <summary>모델에 새로 묻고 답과 빈자리를 기다린다.</summary>
        public async Task<StrategyRequest> Fresh()
        {
            var request = Ask()!;
            Assert.False(request.FromMemory);
            await request.Ready.WaitAsync(TimeSpan.FromSeconds(8));
            Assert.True(SpinWait.SpinUntil(() => !Advisor.IsBusy, 8000));
            return request;
        }

        public StrategyRun Finish(StrategyRequest request)
        {
            var run = Driver.Follow(request);
            for (int i = 0; run.IsActive; i++)
            {
                Assert.True(i < 20, "The run did not end.");
                Driver.Step(Npc.Tick + 1);
            }
            return run;
        }

        /// <summary>처음 한 번은 모델의 제안으로 실제로 해낸다. 그 뒤 손님이 다시 온다.</summary>
        public async Task Learn()
        {
            var run = Finish(await Fresh());
            Assert.Equal((StrategyState.Confirmed, false), (run.State, run.FromMemory));
            Again();
        }

        public void Again() => World.Known["served"] = 0;

        public StrategyRequest Recalled()
        {
            var request = Ask(Offline)!;
            Assert.Equal((true, StrategyOutcome.Proposed, false), (request.FromMemory, request.Outcome, Offline.IsBusy));
            return request;
        }

        public void Dispose()
        {
            Advisor.Dispose();
            Offline.Dispose();
            Npc.Dispose();
        }
    }

    private static Persona Person(string trait, int points = 10) => new("누리", "존댓말", new Trait(trait, new Dictionary<string, int> { ["quiet"] = points }));

    [Fact]
    public async Task SwitchingAdvisorsCannotSkipTheRestOfAnInterruptedPlan()
    {
        using var t = new Table();
        await t.Learn();
        // 먼저 연 서비스에서 잰 시간이 다른 서비스의 대기 시간보다 길다.
        await Task.Delay(800);
        using var recent = new StrategyAdvisor(cooldownMilliseconds: 600);
        var run = t.Driver.Follow(t.Ask(recent)!);
        run.Cancel();
        Assert.Equal(StrategyState.Cancelled, run.State);
        Assert.Null(t.Ask(t.Offline));
    }

    [Fact]
    public async Task AFormerPersonasProposalDoesNotTeachTheNewPersona()
    {
        using var t = new Table(persona: Person("조용함"));
        var request = await t.Fresh();
        t.Npc.Persona = Person("활달함");
        Assert.Equal(StrategyState.Unavailable, t.Finish(request).State);
        Assert.Equal(0, t.Memory.Count);
        Assert.Empty(t.Memory.Setbacks);
        Assert.Empty(t.World.Applied);
    }

    [Fact]
    public async Task AnUnknownGuestIsNotBlamedForTheLastGuestsRefusal()
    {
        using var t = new Table();
        t.World.Partner = "mina";
        t.World.Policy = t.World.Policy with { NeedsConsent = true };
        var run = t.Driver.Follow(await t.Fresh());
        t.Driver.Step(t.Npc.Tick);
        Assert.True(t.Npc.TryCancel(t.Npc.CurrentToken, "declined"));
        t.Driver.Step(t.Npc.Tick + 1);
        Assert.Equal(StrategyState.Vetoed, run.State);
        Assert.Equal(StrategyCause.Refused, Assert.Single(t.Memory.Setbacks).Cause);
        t.World.Partner = "jun";
        Assert.Empty((await t.Fresh()).Problem.Setbacks);
        Assert.Equal(0, Assert.Single(t.Memory.Setbacks).Shown);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    public async Task AHiddenEffectCannotTeachAPositiveLesson(int rating)
    {
        using var t = new Table();
        t.World.Policy = t.World.Policy with { Teaches = "hot" };
        t.World.Rating = rating;
        t.World.Works = _ => false;
        var run = t.Finish(await t.Fresh());
        Assert.Equal(StrategyState.Unconfirmed, run.State);
        Assert.Empty(t.Npc.Lessons);
        Assert.False(t.Npc.LearnFrom(t.Npc.LastDeed!, 100));
        Assert.Equal(0, t.Memory.Count);
    }

    [Fact]
    public async Task RefusedConsentSurvivesChurnSaveAndReplanningUntilExplicitRetry()
    {
        using var t = new Table();
        t.World.Change = p => p.Id == Serve ? p : p with { Partner = t.World.Partner };
        t.World.Partner = "mina";
        t.World.Policy = t.World.Policy with { NeedsConsent = true };
        var refused = t.Driver.Follow(await t.Fresh());
        t.Driver.Step(t.Npc.Tick);
        Assert.True(t.Npc.TryCancel(t.Npc.CurrentToken, "declined"));
        t.Driver.Step(t.Npc.Tick + 1);
        Assert.Equal(StrategyState.Vetoed, refused.State);
        t.World.Policy = t.World.Policy with { NeedsConsent = false };
        for (int i = 0; i < StrategyMemory.MaxSetbacks + 4; i++)
        {
            t.World.Partner = "guest" + i;
            var attempt = t.Driver.Follow(await t.Fresh());
            t.Driver.Step(t.Npc.Tick);
            Assert.True(t.Driver.TryFail(t.Npc.CurrentToken, "spilled"));
            t.Driver.Step(t.Npc.Tick + 1);
            Assert.Equal(StrategyState.Failed, attempt.State);
        }
        t.Memory = StrategyMemory.Restore("g", "host", Json(t.Memory.Capture()));
        t.World.Partner = "mina";
        var again = await t.Fresh();
        Assert.DoesNotContain(IndexOf(again.Problem, Kettle), again.Problem.Candidates);
        Assert.Equal(StrategyOutcome.Invalid, again.Outcome);
        Assert.Equal(StrategyState.NotProposed, t.Finish(again).State);
        Assert.Empty(t.World.Applied);
        Assert.Equal(StrategyMemory.MaxSetbacks, t.Memory.Setbacks.Count(s => s.Cause == StrategyCause.Failed));
        t.Memory.Forget("tea");
        Assert.Equal(StrategyCause.Refused, Assert.Single(t.Memory.Setbacks).Cause);
        using var planner = new StrategyAdvisor(planWhenDeferred: true);
        var alternate = t.Ask(planner)!;
        await alternate.Ready.WaitAsync(TimeSpan.FromSeconds(8));
        Assert.Equal([Pot, Serve], alternate.Steps.Select(p => p.Id));
        Assert.True(t.Memory.AllowRetry("tea", Kettle, "stove", "mina"));
        t.World.Policy = t.World.Policy with { NeedsConsent = true };
        var allowed = t.Driver.Follow(await t.Fresh());
        t.Driver.Step(t.Npc.Tick);
        Assert.True(allowed.IsActive);
        Assert.Equal(ActionPhase.AwaitingConsent, t.Npc.Execution.Current?.Phase);
        Assert.Empty(t.World.Applied);
    }

    [Fact]
    public void LegacyRefusalsMigrateAndManyPartnersDoNotDisplaceEachOther()
    {
        var first = new StrategySetback("tea", Kettle, "stove", StrategyCause.Refused, Partner: "mina");
        var old = new StrategyMemorySnapshot(1, "g", "host", [], [first]);
        var migrated = StrategyMemory.Restore("g", "host", Json(old)).Capture();
        Assert.Equal(2, migrated.Version);
        Assert.Empty(migrated.Setbacks);
        Assert.Equal(first, Assert.Single(migrated.Refusals!));
        var many = Enumerable.Range(0, 1024).Select(i => first with { Partner = "guest" + i }).ToArray();
        var loaded = StrategyMemory.Restore("g", "host", Json(migrated with { Refusals = [first, .. many] }));
        Assert.True(loaded.AllowRetry("tea", Kettle, "stove", "guest777"));
        Assert.False(loaded.AllowRetry("tea", Kettle, "stove", "guest777"));
        var restored = StrategyMemory.Restore("g", "host", Json(loaded.Capture()));
        Assert.Equal(1024, restored.Setbacks.Count);
        Assert.Contains(first, restored.Setbacks);
        Assert.Throws<InvalidDataException>(() => StrategyMemory.Restore("g", "host", migrated with { Version = 1 }));
        Assert.Throws<InvalidDataException>(() => StrategyMemory.Restore("g", "host", migrated with { Refusals = null }));
        Assert.Throws<InvalidDataException>(() => StrategyMemory.Restore("g", "host", migrated with { Refusals = [first, first] }));
        Assert.Throws<InvalidDataException>(() => StrategyMemory.Restore("g", "host", migrated with { Setbacks = [first] }));
        Assert.Throws<InvalidDataException>(() => StrategyMemory.Restore("g", "host", migrated with {
            Setbacks = [first with { Cause = StrategyCause.Failed }] }));
        Assert.Throws<InvalidDataException>(() => StrategyMemory.Restore("g", "host", migrated with {
            Refusals = [first with { Cause = StrategyCause.Failed }] }));
    }

    [Fact]
    public async Task ARefusalBlocksOnlyThatGuestEvenAfterAReload()
    {
        using var t = new Table();
        t.World.Partner = "mina";
        t.World.Change = p => p.Id == Serve ? p : p with { Partner = t.World.Partner };
        t.World.Policy = t.World.Policy with { NeedsConsent = true };
        var run = t.Driver.Follow(await t.Fresh());
        t.Driver.Step(t.Npc.Tick);
        Assert.True(t.Npc.TryCancel(t.Npc.CurrentToken, "declined"));
        t.Driver.Step(t.Npc.Tick + 1);
        Assert.Equal(StrategyState.Vetoed, run.State);
        t.Memory = StrategyMemory.Restore("g", "host", Json(t.Memory.Capture()));
        Assert.Equal("mina", Assert.Single(t.Memory.Setbacks).Partner);

        t.World.Partner = "jun";
        t.World.Policy = t.World.Policy with { NeedsConsent = false };
        var other = await t.Fresh();
        Assert.Empty(other.Problem.Setbacks);
        Assert.Equal(StrategyState.Confirmed, t.Finish(other).State);
        Assert.Equal(0, Assert.Single(t.Memory.Setbacks).Shown);
        t.Again();

        t.World.Partner = "mina";
        var same = await t.Fresh();
        Assert.Equal(StrategyCause.Refused, same.Problem.Setbacks[IndexOf(same.Problem, Kettle)]);
        Assert.DoesNotContain(IndexOf(same.Problem, Kettle), same.Problem.Candidates);
        Assert.Equal(StrategyOutcome.Invalid, same.Outcome);
        Assert.Equal(StrategyState.NotProposed, t.Finish(same).State);
        Assert.False(t.Memory.AllowRetry("tea", Kettle, "stove", "jun"));
        Assert.False(t.Memory.AllowRetry("tea", Kettle, "other", "mina"));
        Assert.False(t.Memory.AllowRetry("tea", Pot, "stove", "mina"));
        Assert.False(t.Memory.AllowRetry("milk", Kettle, "stove", "mina"));
        Assert.True(t.Memory.AllowRetry("tea", Kettle, "stove", "mina"));
        Assert.Equal(StrategyState.Confirmed, t.Finish(await t.Fresh()).State);
        Assert.Empty(t.Memory.Setbacks);
        Assert.Equal(2, t.Memory.Count);
    }

    [Fact]
    public async Task CannotAskForConsentWhenALatePartnerCannotBeSaved()
    {
        using var t = new Table();
        t.World.Partner = new string('p', StrategyProblem.MaxIdLength + 1);
        t.World.Policy = t.World.Policy with { NeedsConsent = true };
        Assert.Equal(StrategyState.Unavailable, t.Finish(await t.Fresh()).State);
        Assert.Null(t.Npc.Execution.Current);
        Assert.Empty(t.World.Applied);
    }

    [Fact]
    public async Task AClaimedPartnerMustMatchTheWorld()
    {
        using var t = new Table();
        t.World.Change = p => p.Id == Serve ? p : p with { Partner = "mina" };
        t.World.Partner = "jun";
        Assert.Equal(StrategyState.Unavailable, t.Finish(await t.Fresh()).State);
        Assert.Empty(t.World.Applied);
        Assert.Empty(t.Memory.Setbacks);
    }

    [Fact]
    public async Task AVerifiedIntermediateStepCanStillTeach()
    {
        using var t = new Table();
        t.World.Policy = t.World.Policy with { Teaches = "hot" };
        t.World.Rating = 100;
        t.World.Works = d => d.ActionId != Serve;
        var run = t.Finish(await t.Fresh());
        Assert.Equal((StrategyState.Unconfirmed, 1, 0), (run.State, run.Completed, t.Memory.Count));
        Assert.Equal(25, Assert.Single(t.Npc.Lessons).Level);
    }

    [Theory]
    [InlineData("no model")]
    [InlineData("under load")]
    [InlineData("model busy")]
    public async Task AnAchievedOrderIsRepeatedWithoutTheModel(string how)
    {
        using var t = new Table(cooldown: 600000);
        await t.Learn();
        Assert.Equal(1, t.Memory.Count);
        var hold = new TaskCompletionSource<IReadOnlyList<int>?>();
        using var busy = new StrategyAdvisor(new Stuck(hold.Task));
        using var other = new Table();
        other.Memory = new("g", "host");
        if (how == "model busy") Assert.NotNull(other.Ask(busy));
        for (int round = 0; round < 3; round++)
        {
            var request = how switch { "no model" => t.Ask(t.Offline), "under load" => t.Ask(spareTime: false), _ => t.Ask(busy) };
            Assert.True(request!.FromMemory);
            var run = t.Finish(request);
            Assert.Equal((StrategyState.Confirmed, true, 2), (run.State, run.FromMemory, run.Completed));
            t.Again();
        }
        Assert.Equal(Enumerable.Repeat(new[] { Prefix + Kettle, Serve }, 4).SelectMany(x => x), t.World.Applied);
        Assert.Equal((1, 1, 1), (t.World.Known["water"], t.Model.Asked.Count, t.Memory.Count));
        hold.SetResult(null);
    }

    [Theory]
    [InlineData("only proposed")]
    [InlineData("half done")]
    [InlineData("helped")]
    [InlineData("served by someone")]
    [InlineData("npc left")]
    [InlineData("failed")]
    [InlineData("last effect missing")]
    public async Task NothingLessThanAFullConfirmedRunIsLearned(string how)
    {
        using var t = new Table();
        var request = await t.Fresh();
        if (how != "only proposed")
        {
            if (how == "last effect missing") t.World.Works = d => d.ActionId != Serve;
            var run = t.Driver.Follow(request);
            t.Driver.Step(0);
            switch (how)
            {
                case "half done": while (run.Completed == 0) t.Driver.Step(t.Npc.Tick + 1); run.Cancel(); break;
                case "helped": t.World.Known["tea"] = 1; break;
                case "served by someone": t.World.Known["served"] = 1; break;
                case "npc left": t.Npc.Dispose(); break;
                case "failed": Assert.True(t.Driver.TryFail(t.Npc.CurrentToken, "spilled")); break;
            }
            if (how != "npc left") for (int i = 1; i < 9; i++) t.Driver.Step(t.Npc.Tick + 1);
            Assert.False(run.IsActive);
            Assert.NotEqual(StrategyState.Confirmed, run.State);
        }
        Assert.Equal(0, t.Memory.Count);
        Assert.Equal(how is "failed" or "last effect missing" ? 1 : 0, t.Memory.Setbacks.Count);
    }

    [Theory]
    [InlineData("later", true)]
    [InlineData("less water", true)]
    [InlineData("unrelated fact", true)]
    [InlineData("new label", true)]
    [InlineData("same persona from game data", true)]
    [InlineData("other persona", false)]
    [InlineData("other persona points", false)]
    [InlineData("no persona", false)]
    [InlineData("other preference", false)]
    [InlineData("no water", false)]
    [InlineData("unknown water", false)]
    [InlineData("other effect", false)]
    [InlineData("other cost", false)]
    [InlineData("other target", false)]
    [InlineData("gone", false)]
    [InlineData("forged seal", false)]
    [InlineData("another game", false)]
    public async Task OnlyTheSameSceneBringsTheOrderBack(string how, bool expected)
    {
        using var t = new Table(persona: Person("조용함"));
        await t.Learn();
        StrategyPrimitive Kettles(StrategyPrimitive p, Func<StrategyPrimitive, StrategyPrimitive> change) => p.Id == Kettle ? change(p) : p;
        switch (how)
        {
            case "later": t.Driver.Step(t.Npc.Tick + 50); break;
            case "less water": t.World.Known["water"] = 1; break;
            case "unrelated fact": t.World.Known["rain"] = 1; break;
            case "new label": t.World.Change = p => p with { Label = p.Label + "." }; break;
            case "same persona from game data": t.Npc.Persona = Person("조용함"); break;
            case "other persona": t.Npc.Persona = Person("활달함"); break;
            case "other persona points": t.Npc.Persona = Person("조용함", 11); break;
            case "no persona": t.Npc.Persona = null; break;
            case "other preference": t.Use(new("host", preferences: new Dictionary<string, int> { ["tea"] = 5 }) { Persona = Person("조용함") }); break;
            case "no water": t.World.Known["water"] = 0; break;
            case "unknown water": t.World.Known.Remove("water"); break;
            case "other effect": t.World.Change = p => Kettles(p, k => k with { Step = k.Step with { Effects = [new("tea", 2), new("water", -1)] } }); break;
            case "other cost": t.World.Change = p => Kettles(p, k => k with { Step = k.Step with { Cost = 2 } }); break;
            case "other target": t.World.Change = p => Kettles(p, k => k with { TargetId = "stove:2" }); break;
            case "gone": t.World.Gone.Add(Kettle); break;
            case "forged seal":
                var saved = t.Memory.Capture();
                t.Memory = StrategyMemory.Restore("g", "host", saved with { Strategies = [saved.Strategies[0] with { Seal = new string('A', 44) }] });
                break;
            case "another game": // 머리말만 바꿔 옮긴 저장본은 읽히더라도 맞지 않는다.
                t.Memory = StrategyMemory.Restore("g2", "host", t.Memory.Capture() with { Game = "g2" });
                break;
        }
        var request = t.Ask(t.Offline);
        Assert.Equal(expected, request != null);
        Assert.Equal(1, t.Memory.Count); // 맞지 않는 장면이라고 잊지는 않는다.
        if (request != null) Assert.Equal(StrategyState.Confirmed, t.Finish(request).State);
    }

    [Theory]
    [InlineData("player refuses", StrategyState.Vetoed, StrategyCause.Refused)]
    [InlineData("forbidden before", StrategyState.Vetoed, StrategyCause.Forbidden)]
    [InlineData("forbidden midway", StrategyState.Vetoed, StrategyCause.Forbidden)]
    [InlineData("fails", StrategyState.Failed, StrategyCause.Failed)]
    [InlineData("no effect", StrategyState.Unconfirmed, StrategyCause.Unconfirmed)]
    public async Task AFailedReuseIsForgottenAndItsReasonReachesTheNextRequest(string how, StrategyState state, StrategyCause cause)
    {
        using var t = new Table();
        await t.Learn();
        var (w, water) = (t.World, t.World.Known["water"]);
        if (how == "player refuses") w.Policy = w.Policy with { NeedsConsent = true };
        if (how == "no effect") w.Works = _ => false;
        var request = t.Recalled();
        if (how == "forbidden before") w.Allow = _ => false;
        var run = t.Driver.Follow(request);
        t.Driver.Step(t.Npc.Tick);
        if (how == "player refuses") Assert.True(t.Npc.TryCancel(t.Npc.CurrentToken, "비밀 이유"));
        if (how == "forbidden midway") w.Allow = _ => false;
        if (how == "fails") Assert.True(t.Driver.TryFail(t.Npc.CurrentToken, "비밀 이유"));
        for (int i = 0; i < 4; i++) t.Driver.Step(t.Npc.Tick + 1);
        Assert.Equal((state, 0, water, 0), (run.State, run.Completed, w.Known["water"], t.Memory.Count));
        Assert.Equal([new StrategySetback("tea", Kettle, "stove", cause)], t.Memory.Setbacks);

        // 상황이 돌아와도 잊은 순서는 나오지 않는다. 모델은 까닭을 받지만 모든 행동을 그대로 고를 수 있다.
        (w.Policy, w.Allow, w.Works) = (new(2, Cooldown: 0), _ => true, _ => true);
        Assert.Null(t.Ask(t.Offline));
        t.Model.First = Pot;
        var next = await t.Fresh();
        Assert.Equal(3, next.Problem.Primitives.Count);
        Assert.Equal([new(IndexOf(next.Problem, Kettle), cause)], next.Problem.Setbacks);
        Assert.Equal(StrategyState.Confirmed, t.Finish(next).State);
        Assert.Equal((2, 1), (t.Model.Asked.Count, t.Memory.Count));
        t.Again();
        Assert.Equal(Pot, t.Recalled().Steps[0].Id);
    }

    [Fact]
    public async Task AVanishedObjectLeavesNoEffectAndNothingToWarnAbout()
    {
        using var t = new Table();
        await t.Learn();
        var request = t.Recalled();
        t.World.Gone.Add(Kettle);
        Assert.Equal(StrategyState.Unavailable, t.Driver.Follow(request).State);
        Assert.Equal((2, 0), (t.World.Applied.Count, t.Memory.Count));
        t.Model.First = Pot;
        var next = await t.Fresh();
        Assert.Empty(next.Problem.Setbacks); // 지금 없는 행동은 이름도 까닭도 싣지 않는다.
        Assert.Equal(StrategyState.Confirmed, t.Finish(next).State);
    }

    [Fact]
    public async Task ADifferentPartnerOrASwitchedCharacterStopsTheReuse()
    {
        using var t = new Table();
        t.World.Partner = "mina";
        await t.Learn();
        t.World.Partner = "jun";
        var refused = t.Driver.Follow(t.Recalled());
        Assert.Equal((StrategyState.Unavailable, 0, 0), (refused.State, t.Memory.Count, t.Memory.Setbacks.Count));

        await t.Learn(); // 새 상대와는 새로 묻고 새로 배운다.
        Assert.Equal((2, "jun"), (t.Model.Asked.Count, t.Memory.Capture().Strategies.Single().Steps[0].Partner));
        var run = t.Driver.Follow(t.Recalled());
        t.Driver.Step(t.Npc.Tick);
        int done = t.World.Applied.Count;
        t.World.Partner = "mina";
        for (int i = 0; i < 4; i++) t.Driver.Step(t.Npc.Tick + 1);
        Assert.Equal((StrategyState.Unavailable, 0, done, 0), (run.State, run.Completed, t.World.Applied.Count, t.Memory.Count));

        await t.Learn();
        var request = t.Recalled();
        t.Npc.Persona = Person("활달함");
        Assert.Equal(StrategyState.Unavailable, t.Driver.Follow(request).State);
        Assert.Empty(t.Memory.Setbacks);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AHostInterruptIsNoVerdictAndIsNotReplayedAtOnce(bool consent)
    {
        using var t = new Table(cooldown: 600000);
        await t.Learn();
        t.World.Policy = t.World.Policy with { NeedsConsent = consent };
        var run = t.Driver.Follow(t.Ask()!);
        t.Driver.Step(t.Npc.Tick);
        t.Npc.Stop("cutscene"); // 동의를 기다리던 중이어도 상대가 거절한 것은 아니다.
        for (int i = 0; i < 50; i++)
        {
            t.Driver.Step(t.Npc.Tick + 1);
            Assert.Null(t.Ask());
        }
        Assert.Equal((consent ? StrategyState.Vetoed : StrategyState.Cancelled, 2), (run.State, t.World.Applied.Count));
        Assert.Equal((1, 1, 0), (t.Model.Asked.Count, t.Memory.Count, t.Memory.Setbacks.Count));
        // 쉬는 시간은 저장하지 않는다. 불러온 세계에서는 다시 확인하고 쓴다.
        t.World.Policy = t.World.Policy with { NeedsConsent = false };
        t.Memory = StrategyMemory.Restore("g", "host", t.Memory.Capture());
        Assert.Equal(StrategyState.Confirmed, t.Finish(t.Recalled()).State);
    }

    [Fact]
    public async Task AStubbornProposalDoesNotLoop()
    {
        using var t = new Table(cooldown: 600000);
        t.World.Works = _ => false;
        for (int i = 0; i < 50; i++)
        {
            if (t.Ask() is not { } request) continue;
            await request.Ready.WaitAsync(TimeSpan.FromSeconds(8));
            Assert.True(SpinWait.SpinUntil(() => !t.Advisor.IsBusy, 8000));
            Assert.Equal(StrategyState.Unconfirmed, t.Finish(request).State);
        }
        // 처음 한 번과, 까닭을 새로 알게 된 뒤 한 번. 같은 까닭으로는 쉬는 시간이 지나야 묻는다.
        Assert.Equal([0, 1], t.Model.Asked.Select(p => p.Setbacks.Count));
        Assert.Empty(t.World.Applied);
    }

    [Fact]
    public async Task ATemporaryRestrictionFadesInsteadOfBlockingTheGoalForever()
    {
        var saved = new StrategyMemorySnapshot(1, "g", "host", [], [new("tea", Kettle, "stove", StrategyCause.Forbidden), new("tea", Pot, "elsewhere", StrategyCause.Failed)]);
        using var t = new Table(memory: StrategyMemory.Restore("g", "host", saved), persona: Person("조용함"));
        t.Model.First = null;
        for (int i = 0; i < 4; i++) Assert.Equal(StrategyOutcome.NoIdea, (await t.Fresh()).Outcome);
        Assert.Equal([1, 1, 1, 0], t.Model.Asked.Select(p => p.Setbacks.Count)); // 다른 대상에서 생긴 까닭은 싣지 않는다.
        Assert.All(t.Model.Asked, p => Assert.Equal("조용함", p.Personality));
        Assert.Equal(Pot, t.Memory.Setbacks.Single().ActionId);
    }

    [Fact]
    public async Task AChangedCharacterIsAnotherSceneForTheModelToo()
    {
        using var t = new Table(cooldown: 600000);
        t.Model.First = null;
        await t.Fresh();
        Assert.Null(t.Ask());
        t.Npc.Persona = Person("활달함");
        Assert.Equal("활달함", (await t.Fresh()).Problem.Personality);
        t.Npc.Persona = Person("활달함");
        Assert.Null(t.Ask());
    }

    private static T Json<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value))!;

    [Fact]
    public async Task ASavedMemoryServesTheRestoredNpc()
    {
        using var t = new Table(persona: Person("조용함"));
        await t.Learn();
        var text = JsonSerializer.Serialize(t.Memory.Capture());
        foreach (var hidden in new[] { "water", "주전자", "조용함" }) Assert.DoesNotContain(hidden, text);
        // NPC 저장 형식은 그대로다. 기억은 따로 저장하고 성격은 게임 자료에서 다시 넣는다.
        Assert.Equal(2, t.Npc.Capture("g").Version);
        var saved = Json(t.Npc.Capture("g"));
        t.Memory = StrategyMemory.Restore("g", "host", Json(t.Memory.Capture()));
        t.Use(NpcAgent.Restore("g", "host", saved));
        t.Npc.Persona = Person("조용함");
        Assert.Equal(StrategyState.Confirmed, t.Finish(t.Recalled()).State);

        t.Again();
        t.World.Works = _ => false;
        Assert.Equal(StrategyState.Unconfirmed, t.Finish(t.Recalled()).State);
        t.Memory = StrategyMemory.Restore("g", "host", Json(t.Memory.Capture()));
        Assert.Equal(StrategyCause.Unconfirmed, (await t.Fresh()).Problem.Setbacks.Single().Value);
        Assert.Single(t.Model.Asked.Skip(1));
    }

    [Theory]
    [InlineData("version")]
    [InlineData("game")]
    [InlineData("npc")]
    [InlineData("missing list")]
    [InlineData("too many strategies")]
    [InlineData("too many setbacks")]
    [InlineData("null strategy")]
    [InlineData("same seal twice")]
    [InlineData("short seal")]
    [InlineData("no steps")]
    [InlineData("too many steps")]
    [InlineData("blank step")]
    [InlineData("long target")]
    [InlineData("unknown cause")]
    [InlineData("empty partner")]
    [InlineData("negative count")]
    [InlineData("used up count")]
    [InlineData("same setback twice")]
    public void AForeignOrMalformedSaveIsRefusedWhole(string how)
    {
        LearnedStrategy Row(int i) => new("tea", i.ToString().PadLeft(44, 'x'), [new(Kettle, "stove", null), new(Serve, "guest", "mina")]);
        StrategySetback Bad(int i) => new("tea", "a" + i, null, StrategyCause.Failed);
        var good = new StrategyMemorySnapshot(1, "g", "host", [Row(0), Row(1)], [Bad(0)]);
        Assert.Equal((2, 1), (StrategyMemory.Restore("g", "host", Json(good)).Count, StrategyMemory.Restore("g", "host", good).Setbacks.Count));
        var bad = how switch
        {
            "version" => good with { Version = 2 },
            "game" => good with { Game = "other" },
            "npc" => good with { Npc = "other" },
            "missing list" => good with { Setbacks = null! },
            "too many strategies" => good with { Strategies = [.. Enumerable.Range(0, StrategyMemory.MaxCapacity + 1).Select(Row)] },
            "too many setbacks" => good with { Setbacks = [.. Enumerable.Range(0, StrategyMemory.MaxSetbacks + 1).Select(Bad)] },
            "null strategy" => good with { Strategies = [null!] },
            "same seal twice" => good with { Strategies = [Row(0), Row(0)] },
            "short seal" => good with { Strategies = [Row(0) with { Seal = "x" }] },
            "no steps" => good with { Strategies = [Row(0) with { Steps = [] }] },
            "too many steps" => good with { Strategies = [Row(0) with { Steps = [.. Enumerable.Repeat(new LearnedStep(Kettle, null, null), StrategyProblem.MaxSteps + 1)] }] },
            "blank step" => good with { Strategies = [Row(0) with { Steps = [new(" ", null, null)] }] },
            "long target" => good with { Strategies = [Row(0) with { Steps = [new(Kettle, new string('x', StrategyProblem.MaxIdLength + 1), null)] }] },
            "unknown cause" => good with { Setbacks = [Bad(0) with { Cause = (StrategyCause)99 }] },
            "empty partner" => good with { Setbacks = [Bad(0) with { Partner = "   " }] },
            "negative count" => good with { Setbacks = [Bad(0) with { Shown = -1 }] },
            "used up count" => good with { Setbacks = [Bad(0) with { Shown = StrategyMemory.MaxShown }] },
            _ => good with { Setbacks = [Bad(0), Bad(0) with { Cause = StrategyCause.Refused }] }
        };
        Assert.Throws<InvalidDataException>(() => StrategyMemory.Restore("g", "host", Json(bad)));
    }

    [Fact]
    public async Task TheMemoryIsBoundedOwnedAndCanBeCleared()
    {
        using var t = new Table(memory: new("g", "host", capacity: 1), persona: Person("조용함"));
        await t.Learn();
        t.Npc.Persona = Person("활달함");
        await t.Learn(); // 가장 오래전에 확인한 것을 잊는다.
        Assert.Equal(1, t.Memory.Count);
        t.Npc.Persona = Person("조용함");
        Assert.Null(t.Ask(t.Offline));
        t.Npc.Persona = Person("활달함");
        Assert.NotNull(t.Ask(t.Offline));

        LearnedStrategy Row(int i) => new("goal" + i, i.ToString().PadLeft(44, 'x'), [new(Kettle, null, null)]);
        var trimmed = StrategyMemory.Restore("g", "host", new(1, "g", "host", [.. Enumerable.Range(0, 5).Select(Row)], []), capacity: 2);
        Assert.Equal(["goal3", "goal4"], trimmed.Capture().Strategies.Select(s => s.GoalId));
        trimmed.Forget("goal3");
        Assert.Equal(1, trimmed.Count);

        t.Memory = new("g", "someone-else");
        Assert.Throws<ArgumentException>(() => t.Ask());
        Assert.Throws<ArgumentOutOfRangeException>(() => new StrategyMemory("g", "host", StrategyMemory.MaxCapacity + 1));
    }
}
