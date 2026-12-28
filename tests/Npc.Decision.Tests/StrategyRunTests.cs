using Npc.Autonomy;
using Npc.Decision;
using Npc.Execution;
using Xunit;
using Xunit.Abstractions;

namespace Tests;

/// <summary>기름이 없어 켜지 못하는 등. 채우고 붓는 일은 물건을 묶어 만든 행동이고, 켜기만 게임의 평소 후보다.</summary>
public sealed class StrategyRunTests(ITestOutputHelper output)
{
    private const string Fill = "fill(jug,vat)", Pour = "pour(lamp,jug)", Light = "light";
    private const string Filling = "npc.strategy:" + Fill, Pouring = "npc.strategy:" + Pour;

    private sealed class Model(params string[] order) : IStrategyModel
    {
        public int Calls;
        public Task<IReadOnlyList<int>?> ProposeAsync(StrategyProblem problem, CancellationToken token)
        {
            Calls++;
            var ids = problem.Primitives.Select(p => p.Id).ToList();
            return Task.FromResult<IReadOnlyList<int>?>(order.Select(id => ids.IndexOf(id)).ToArray());
        }
    }

    private sealed class Workshop : IStrategyWorld
    {
        private static readonly Affordances Verbs = new(
        [
            new("fill", "{jug} 채우기 {vat}",
                new ObjectSlot("jug", "holds") { Requires = [new("full", 0, 0)], Effects = [new("full", 1, true)] },
                new ObjectSlot("vat", "stores") { Requires = [new("level")], Effects = [new("level", -1)] }),
            new("pour", "{jug} 붓기 {lamp}",
                new ObjectSlot("lamp", "burns") { Effects = [new("oil", 1)] },
                new ObjectSlot("jug", "holds") { Requires = [new("full")], Effects = [new("full", 0, true)] })
        ]);

        public Dictionary<string, int> Known = new() { ["lit"] = 0, ["lamp#oil"] = 0, ["jug#full"] = 0, ["vat#level"] = 3 };
        public readonly HashSet<string> Gone = [];
        public readonly List<Opportunity> Others = [];
        /// <summary>물건을 묶지 않고 게임이 직접 적은 기본 행동.</summary>
        public readonly List<StrategyPrimitive> Extras = [];
        public readonly List<string> Applied = [];
        public Goal Goal = new("lamp", 10) { Aim = new([new("lit")]) };
        public ActionPolicy Policy = new(2, Cooldown: 0), LightPolicy = new(1, Cooldown: 0);
        public Func<Activity, bool> Allow = _ => true;
        public Func<string, Evaluation> Rule = _ => Evaluation.Allow(10, "dark");
        public Func<StrategyPrimitive, StrategyPrimitive> Change = p => p;
        public Func<Opportunity, Opportunity?> ChangeLight = o => o;
        public Func<Opportunity, Opportunity?> ChangeAction = o => o;
        public Func<Deed, bool> Works = _ => true;
        public bool Twice;
        public int Scans;

        private static readonly PlanStep LightStep = new([new("lamp#oil")], [new("lit", 1), new("lamp#oil", -1)]);

        public IReadOnlyList<Opportunity> Options(NpcAgent npc)
        {
            var light = ChangeLight(new(Light, "lamp", Goal, _ => Rule(Light), LightPolicy) { Step = LightStep });
            return light == null ? Others.ToArray() : [light, .. Others];
        }

        public IReadOnlyDictionary<string, int> Facts(NpcAgent npc) => Known;
        public bool Allows(NpcAgent npc, Activity job) => Allow(job);

        public IReadOnlyList<StrategyPrimitive> Primitives(NpcAgent npc, string goalId)
        {
            Scans++;
            WorldObject Thing(string id, string can, string property) => new(id, id, [can],
                Known.TryGetValue(id + "#" + property, out int value) ? new Dictionary<string, int> { [property] = value } : null) { Available = !Gone.Contains(id) };
            var made = Verbs.Bind(npc.Id, [Thing("lamp", "burns", "oil"), Thing("jug", "holds", "full"), Thing("vat", "stores", "level")]).Primitives
                .Append(new(Light, "lamp", "켜기", LightStep)).Concat(Extras).Select(Change).ToList();
            if (Twice) made.Add(made[0]);
            return made;
        }

        public Opportunity? Action(NpcAgent npc, StrategyPrimitive p) => ChangeAction(new(p.Id, p.TargetId, Goal, _ => Rule(p.Id), Policy));

        public int Apply(NpcAgent npc, Deed deed)
        {
            Applied.Add(deed.ActionId + (deed.Status == EndStatus.Failed ? "!" : ""));
            if (deed.Status == EndStatus.Failed || !Works(deed)) return 0;
            if (deed.ActionId == Filling) (Known["jug#full"], Known["vat#level"]) = (1, Known["vat#level"] - 1);
            if (deed.ActionId == Pouring) (Known["jug#full"], Known["lamp#oil"]) = (0, Known["lamp#oil"] + 1);
            if (Extras.Find(p => deed.ActionId == p.ActionId || deed.ActionId == p.Id) is { } extra)
                foreach (var e in extra.Step.Effects) Known[e.Fact] = e.Set ? e.Value : Known[e.Fact] + e.Value;
            if (deed.ActionId == Light) (Known["lit"], Known["lamp#oil"]) = (Known["lit"] + 1, Known["lamp#oil"] - 1);
            return 0;
        }
    }

    private sealed class Scene : IDisposable
    {
        public readonly Workshop World = new();
        public readonly WorkBoard Board = new();
        public readonly NpcAgent Npc;
        public readonly NpcDriver Driver;
        public readonly Model Model;
        public readonly StrategyAdvisor Advisor;

        public Scene(params string[] order)
        {
            Npc = new("keeper", board: Board);
            Driver = new(Npc, World);
            Model = new(order.Length == 0 ? [Fill, Pour, Light] : order);
            Advisor = new(Model, cooldownMilliseconds: 0, restMilliseconds: 0);
        }

        public StrategyRequest? TryAsk(Plan plan) => Advisor.TryRequest(Npc, plan, "lamp", World.Primitives(Npc, "lamp"), fact => fact);

        public async Task<StrategyRequest> Ask()
        {
            var request = TryAsk(Driver.Step(Npc.Tick).Plan!)!;
            await request.Ready.WaitAsync(TimeSpan.FromSeconds(8));
            Assert.Equal(StrategyOutcome.Proposed, request.Outcome);
            return request;
        }

        public async Task<StrategyRun> Start()
        {
            var run = Driver.Follow(await Ask());
            Assert.Equal(StrategyState.Following, run.State);
            Assert.Equal(PursuitStep.Started, Driver.Step(Npc.Tick).Step);
            Assert.Equal(Filling, Npc.Execution.Current!.ActionId);
            return run;
        }

        public void Finish(StrategyRun run, int limit = 30)
        {
            for (long tick = Npc.Tick; run.IsActive; tick++)
            {
                Assert.True(tick < limit, "The run did not end.");
                Driver.Step(tick);
            }
        }

        public void Free() => Assert.All(new[] { "jug", "vat", "lamp" }, id => Assert.Null(Board.OwnerOf(id)));

        public void Dispose()
        {
            Advisor.Dispose();
            Npc.Dispose();
        }
    }

    [Fact]
    public async Task TheConfirmedOrderRunsOnceThroughTheOrdinaryDriver()
    {
        using var s = new Scene();
        var run = await s.Start();
        Assert.Same(run, s.Driver.Strategy);
        // 대상뿐 아니라 함께 쓰는 통도 맡는다.
        Assert.Equal(("keeper", "keeper", null), (s.Board.OwnerOf("jug"), s.Board.OwnerOf("vat"), s.Board.OwnerOf("lamp")));
        int scans = s.World.Scans;
        for (int i = 0; i < 20; i++) Assert.Equal(PursuitStep.Kept, s.Driver.Step(1).Step);
        Assert.Equal(scans, s.World.Scans); // 하던 일을 유지하는 동안에는 물건을 다시 묶지 않는다.
        // 따르는 동안에는 같은 목표를 다시 묻지 않는다.
        Assert.Null(s.TryAsk(s.Driver.Step(1).Plan!));

        for (long tick = 2; run.IsActive; tick++)
        {
            Assert.True(tick < 20);
            s.Driver.Step(tick);
            s.Driver.Step(tick);
        }
        Assert.Equal((StrategyState.Confirmed, 3), (run.State, run.Completed));
        Assert.Equal([Filling, Pouring, Light], s.World.Applied);
        Assert.Equal((1, 0, 0, 2), (s.World.Known["lit"], s.World.Known["lamp#oil"], s.World.Known["jug#full"], s.World.Known["vat#level"]));
        Assert.Equal(1, s.Model.Calls);
        s.Free();
        Assert.Equal(PursuitStep.Idle, s.Driver.Step(20).Step);
    }

    [Theory]
    [InlineData("later tick")]
    [InlineData("unrelated fact")]
    [InlineData("more than needed")]
    [InlineData("new label")]
    public async Task AHealthyProposalSurvivesHarmlessChanges(string how)
    {
        using var s = new Scene();
        var request = await s.Ask();
        s.Driver.Step(7);
        if (how == "unrelated fact") s.World.Known["rain"] = 1;
        if (how == "more than needed") s.World.Known["vat#level"] = 9;
        if (how == "new label") s.World.Change = p => p with { Label = p.Label + "." };
        var run = s.Driver.Follow(request);
        s.Finish(run);
        Assert.Equal(StrategyState.Confirmed, run.State);
    }

    [Theory]
    [InlineData("another npc", StrategyState.WrongNpc)]
    [InlineData("reloaded npc", StrategyState.WrongNpc)]
    [InlineData("already filled", StrategyState.Infeasible)]
    [InlineData("empty vat", StrategyState.Infeasible)]
    [InlineData("unknown level", StrategyState.Infeasible)]
    [InlineData("overflow", StrategyState.Infeasible)]
    [InlineData("already lit", StrategyState.Superseded)]
    [InlineData("other aim", StrategyState.GoalChanged)]
    [InlineData("no goal", StrategyState.GoalChanged)]
    [InlineData("vat gone", StrategyState.Unavailable)]
    [InlineData("other effect", StrategyState.Unavailable)]
    [InlineData("other cost", StrategyState.Unavailable)]
    [InlineData("listed twice", StrategyState.Unavailable)]
    [InlineData("not mapped", StrategyState.Unavailable)]
    [InlineData("mapped elsewhere", StrategyState.Unavailable)]
    [InlineData("same ID as ordinary work", StrategyState.Unavailable)]
    [InlineData("ordinary work withdrawn", StrategyState.Unavailable)]
    [InlineData("ordinary work moved", StrategyState.Unavailable)]
    [InlineData("later step forbidden", StrategyState.Vetoed)]
    [InlineData("first step refused", StrategyState.Vetoed)]
    public async Task AStaleOrForbiddenProposalIsRefusedWithAReasonAndChangesNothing(string how, StrategyState expected)
    {
        using var s = new Scene();
        var request = await s.Ask();
        var w = s.World;
        using var twin = how == "reloaded npc" ? NpcAgent.Restore("g", "keeper", s.Npc.Capture("g")) : new NpcAgent("keeper");
        var driver = how.EndsWith("npc") ? new NpcDriver(twin, w) : s.Driver;
        switch (how)
        {
            case "already filled": w.Known["jug#full"] = 1; break;
            case "empty vat": w.Known["vat#level"] = 0; break;
            case "unknown level": w.Known.Remove("vat#level"); break;
            case "overflow": w.Known["lamp#oil"] = int.MaxValue; w.ChangeLight = o => o with { Evaluate = _ => Evaluation.Allow(1, "ok") }; break;
            case "already lit": w.Known["lit"] = 1; break;
            case "other aim": w.Goal = w.Goal with { Aim = new([new("lit", 2)]) }; break;
            case "no goal": w.ChangeLight = _ => null; break;
            case "vat gone": w.Gone.Add("vat"); break;
            case "other effect": w.Change = p => p.Id == Pour ? p with { Step = p.Step with { Effects = [new("lamp#oil", 2), new("jug#full", 0, true)] } } : p; break;
            case "other cost": w.Change = p => p.Id == Fill ? p with { Step = p.Step with { Cost = 9 } } : p; break;
            case "listed twice": w.Twice = true; break;
            case "not mapped": w.ChangeAction = _ => null; break;
            case "mapped elsewhere": w.ChangeAction = o => o with { TargetId = "vat" }; break;
            case "same ID as ordinary work": w.Others.Add(new(Pour, "lamp", new("chores", 0), _ => Evaluation.Block("closed"))); break;
            case "ordinary work withdrawn":
                w.ChangeLight = o => o with { Id = "polish" }; break;
            case "ordinary work moved": w.ChangeLight = o => o with { TargetId = "lamp:2" }; break;
            case "later step forbidden": w.Rule = id => id == Pour ? Evaluation.Refuse("dangerous") : Evaluation.Allow(10, "ok"); break;
            case "first step refused": w.Allow = _ => false; break;
        }
        var before = driver.Agent.Execution;
        var run = driver.Follow(request);
        Assert.Equal((expected, false, 0), (run.State, run.IsActive, run.Completed));
        Assert.Null(driver.Strategy);
        Assert.Same(before, driver.Agent.Execution);
        // 확인한 요청은 상황이 돌아와도 다시 쓰지 않는다. 남의 요청을 본 것은 쓴 것으로 치지 않는다.
        if (how.EndsWith("npc")) Assert.Equal(StrategyState.Following, s.Driver.Follow(request).State);
        else Assert.Equal(StrategyState.Used, driver.Follow(request).State);
        driver.Step(3);
        Assert.Empty(w.Applied);
    }

    [Theory]
    [InlineData("wrong order", Pour, Fill, Light)]
    [InlineData("too short", Fill, Pour)]
    [InlineData("tail after the goal", Fill, Pour, Light, Fill)]
    [InlineData("repeated step", Fill, Fill, Pour, Light)]
    public async Task TheOrderIsTakenAsProposedAndNeverRepaired(string _, params string[] order)
    {
        using var s = new Scene(order);
        Assert.Equal(StrategyState.Infeasible, s.Driver.Follow(await s.Ask()).State);
        s.Driver.Step(5);
        Assert.Empty(s.World.Applied);
    }

    private static void Offer(Workshop world, string id, FactRange[] requires, params FactChange[] effects)
    {
        world.Extras.Add(new(id, "bench", id, new(requires, effects)));
        foreach (var fact in requires.Select(r => r.Fact).Concat(effects.Select(e => e.Fact))) world.Known.TryAdd(fact, 0);
    }

    // 모두 규칙대로 할 수 있는 행동이다. 필요한지는 순서에 따라 다르다.
    private static void Stock(Workshop world)
    {
        world.Known["water"] = 5;
        Offer(world, "boil", [new("water")], new("water", -1), new("steam", 1));
        Offer(world, "draw", [new("water")], new("water", -1), new("pail", 1));
        Offer(world, "heat", [new("pail")], new("pail", -1), new("tea", 1));
        Offer(world, "tip", [], new FactChange("tilt", 1));
        Offer(world, "right", [], new FactChange("tilt", -1));
        Offer(world, "drip", [new("tilt", 0, 0)], new FactChange("lamp#oil", 1));
        Offer(world, "scoop", [], new FactChange("seed", 1));
        Offer(world, "press", [new("seed", 3)], new("seed", -3), new("lamp#oil", 1));
    }

    [Theory]
    [InlineData("prefix", "boil", Fill, Pour, Light)]
    [InlineData("middle", Fill, "boil", Pour, Light)]
    [InlineData("just before the end", Fill, Pour, "boil", Light)]
    [InlineData("chain", Fill, "draw", "heat", Pour, Light)]
    [InlineData("scattered chain", "draw", Fill, "heat", Pour, Light)]
    [InlineData("undone, but neither half can go alone", "tip", "right", "drip", Light)]
    [InlineData("two separate chains", "draw", "tip", "heat", "right", "drip", Light)]
    [InlineData("one too many", "scoop", "scoop", "scoop", "scoop", "press", Light)]
    [InlineData("second way", "drip", Fill, Pour, Light)]
    public async Task AProposalWithAnyDispensableStepIsRefusedWhole(string _, params string[] order)
    {
        using var s = new Scene(order);
        Stock(s.World);
        var before = new Dictionary<string, int>(s.World.Known);
        Assert.Equal(StrategyState.Infeasible, s.Driver.Follow(await s.Ask()).State);
        for (int tick = 1; tick < 9; tick++) s.Driver.Step(tick);
        Assert.Empty(s.World.Applied);
        Assert.Equal(before, s.World.Known);
    }

    [Fact]
    public async Task NeededRepeatsAreDoneAndStopWhenSomeoneMakesTheNextOneRedundant()
    {
        string[] order = ["scoop", "scoop", "scoop", "press", Light];
        using var s = new Scene(order);
        Stock(s.World);
        var run = s.Driver.Follow(await s.Ask());
        s.Finish(run);
        Assert.Equal((StrategyState.Confirmed, 5), (run.State, run.Completed));
        Assert.Equal(["npc.strategy:scoop", "npc.strategy:scoop", "npc.strategy:scoop", "npc.strategy:press", Light], s.World.Applied);

        using var other = new Scene(order);
        Stock(other.World);
        var helped = other.Driver.Follow(await other.Ask());
        other.Driver.Step(0);
        other.Driver.Step(2);
        Assert.Equal((1, "npc.strategy:scoop"), (helped.Completed, other.Npc.Execution.Current!.ActionId));
        other.World.Known["seed"] = 3; // 두 번째를 하는 동안 누가 나머지를 채웠다.
        other.Driver.Step(3);
        Assert.Equal((StrategyState.Superseded, 1), (helped.State, helped.Completed));
        for (int tick = 4; tick < 9; tick++) other.Driver.Step(tick);
        Assert.Equal((1, 3), (other.World.Applied.Count, other.World.Known["seed"]));
    }

    [Theory]
    [InlineData(10, StrategyState.Following)]
    [InlineData(9, StrategyState.Infeasible)] // 하나는 없어도 된다.
    public async Task TheLongestProposalIsCheckedInFullWithoutStallingAFrame(int needed, StrategyState expected)
    {
        using var s = new Scene([.. Enumerable.Repeat("scoop", 10), "sow", Light]);
        Stock(s.World);
        Offer(s.World, "sow", [new("seed", needed)], new("seed", -needed), new("lamp#oil", 1));
        // 첫 회는 준비 비용이 섞이므로 따로 적는다. 시간과 할당량은 기록만 하고 판정에 쓰지 않는다.
        for (int round = 0; round < 6; round++)
        {
            Assert.True(SpinWait.SpinUntil(() => !s.Advisor.IsBusy, 8000));
            var request = await s.Ask();
            Assert.Equal(StrategyProblem.MaxSteps, request.Steps.Count);
            long bytes = GC.GetAllocatedBytesForCurrentThread();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var run = s.Driver.Follow(request);
            clock.Stop();
            bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
            Assert.Equal(expected, run.State);
            output.WriteLine($"FOLLOW_COST needed={needed} round={round} us={clock.Elapsed.TotalMicroseconds:F0} bytes={bytes}");
            run.Cancel();
        }
    }

    [Theory]
    [InlineData("unknown stock")]
    [InlineData("full stock")]
    public async Task AStepThatOnlyMakesALaterChangePossibleIsNeeded(string how)
    {
        // 조건에는 적혀 있지 않지만, 준비를 빼면 모르는 수에 더하거나 범위를 넘으므로 나르기를 할 수 없다.
        using var s = new Scene("prepare", "deliver", Light);
        Offer(s.World, "prepare", [], how == "unknown stock" ? new FactChange("stock", 0, true) : new FactChange("stock", -1));
        Offer(s.World, "deliver", [], new("stock", 1), new("lamp#oil", 1));
        if (how == "unknown stock") s.World.Known.Remove("stock");
        else s.World.Known["stock"] = int.MaxValue;
        var run = s.Driver.Follow(await s.Ask());
        Assert.Equal(StrategyState.Following, run.State);
        s.Finish(run);
        Assert.Equal(StrategyState.Confirmed, run.State);
        Assert.Equal(["npc.strategy:prepare", "npc.strategy:deliver", Light], s.World.Applied);
        Assert.Equal(how == "unknown stock" ? 1 : int.MaxValue, s.World.Known["stock"]);
    }

    [Theory]
    [InlineData("count", "drip", Light)] // 모르던 수를 세어 두지만 뒤에서 쓰지 않는다.
    [InlineData("off", "on", "drip", Light)] // off를 빼면 on은 아무것도 바꾸지 않는다. 둘 다 없어도 된다.
    public async Task StricterReplayStillFindsWhatCanBeLeftOut(params string[] order)
    {
        using var s = new Scene(order);
        Stock(s.World);
        Offer(s.World, "count", [], new FactChange("stock", 0, true));
        Offer(s.World, "off", [], new FactChange("dial", 0, true));
        Offer(s.World, "on", [], new FactChange("dial", 1, true));
        s.World.Known.Remove("stock");
        s.World.Known["dial"] = 1;
        Assert.Equal(StrategyState.Infeasible, s.Driver.Follow(await s.Ask()).State);
        s.Driver.Step(5);
        Assert.Empty(s.World.Applied);
    }

    // wipe는 게임의 평소 후보다. planned이면 이 목표의 단계이고 아니면 계획과 무관한 잡일이다.
    private static Scene Wiping(bool planned)
    {
        var s = new Scene("wipe", "oil", Light);
        Offer(s.World, "wipe", [new("dust")], new("dust", -1), new("clean", 1));
        Offer(s.World, "oil", [new("clean")], new("clean", -1), new("lamp#oil", 1));
        s.World.Known["dust"] = 1;
        s.World.Others.Add(new("wipe", "bench", planned ? s.World.Goal : new("chores", 5),
            _ => s.World.Known["dust"] > 0 ? Evaluation.Allow(10, "dusty") : Evaluation.Block("clean"), new(2, Cooldown: 0))
            { Step = planned ? s.World.Extras[0].Step : null });
        return s;
    }

    [Theory]
    [InlineData("lost")]
    [InlineData("lost midway")]
    [InlineData("goal")]
    [InlineData("step kept, goal changed")]
    public async Task AnOrdinaryStepThatLosesItsPlanningContractIsNotRun(string how)
    {
        using var s = Wiping(planned: true);
        var request = await s.Ask();
        void Change() => s.World.Others[0] = how switch
        {
            "goal" => s.World.Others[0] with { Goal = new("lamp", 10), Step = null },
            "step kept, goal changed" => s.World.Others[0] with { Goal = new("chores", 5) { Aim = new([new("tidy")]) } },
            _ => s.World.Others[0] with { Goal = new("chores", 5), Step = null }
        };
        if (how != "lost midway") Change();
        var run = s.Driver.Follow(request);
        if (how == "lost midway")
        {
            s.Driver.Step(0);
            Assert.Equal("wipe", s.Npc.Execution.Current!.ActionId);
            Change();
            Assert.Equal(PursuitStep.Started, s.Driver.Step(1).Step); // 계약이 바뀐 일은 새 평소 일로 처음부터 한다.
            Assert.Equal(2, s.Npc.Execution.Current!.Remaining);
        }
        Assert.Equal((StrategyState.Unavailable, 0), (run.State, run.Completed));
        Assert.Empty(s.World.Applied);
    }

    [Fact]
    public async Task APlainOrdinaryStepMayBePartOfAProposalAsLongAsItStaysPlain()
    {
        using var s = Wiping(planned: false);
        var plain = s.World.Others[0];
        s.World.Others[0] = plain with { Evaluate = _ => Evaluation.Block("later") };
        var request = await s.Ask();
        s.World.Others[0] = plain;
        var run = s.Driver.Follow(request);
        s.Finish(run);
        Assert.Equal(StrategyState.Confirmed, run.State);
        Assert.Equal(["wipe", "npc.strategy:oil", Light], s.World.Applied);

        using var other = Wiping(planned: false);
        other.World.Others[0] = plain with { Evaluate = _ => Evaluation.Block("later") };
        request = await other.Ask();
        other.World.Others[0] = plain with { Goal = other.World.Goal, Step = other.World.Extras[0].Step, Evaluate = _ => Evaluation.Allow(1, "ok") };
        Assert.Equal(StrategyState.Unavailable, other.Driver.Follow(request).State);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASavedOrdinaryStepResumesOnlyWhenTheOrdinaryPlanChoseIt(bool routed)
    {
        using var s = Wiping(planned: true);
        var run = s.Driver.Follow(await s.Ask());
        for (int tick = 0; s.Npc.Execution.Current?.ActionId != (routed ? Light : "wipe"); tick++)
        {
            Assert.True(tick < 20);
            s.Driver.Step(tick);
        }
        Assert.True(run.IsActive);
        s.World.Applied.Clear();
        var saved = s.Npc.Capture("g");
        s.Npc.Dispose();
        using var npc = NpcAgent.Restore("g", "keeper", saved, new WorkBoard());
        var driver = new NpcDriver(npc, s.World);
        // 제안만 믿고 시작한 단계는 평소 계획에 길이 없으므로, 다 끝난 시각이어도 효과를 내지 않는다.
        driver.Step(npc.Tick + 5);
        Assert.Equal(routed ? [Light] : Array.Empty<string>(), s.World.Applied);
        Assert.Equal(routed ? "completed" : "strategy_lost", npc.LastDeed!.Reason);
        for (int i = 0; i < 5; i++) driver.Step(npc.Tick + 1);
        Assert.Equal(routed ? 1 : 0, s.World.Applied.Count);
    }

    private sealed class Legacy : INpcWorld
    {
        public int Applied;
        public IReadOnlyList<Opportunity> Options(NpcAgent npc) =>
            [new("npc.strategy:mine", "ore", new("work", 0), _ => Evaluation.Allow(1, "npc.strategy:orders"), new(2, Cooldown: 0, NeedsConsent: true))];
        public IReadOnlyDictionary<string, int>? Facts(NpcAgent npc) => null;
        public bool Allows(NpcAgent npc, Activity job) => true;
        public int Apply(NpcAgent npc, Deed deed) => Applied++;
    }

    [Fact]
    public void AGameThatNeverOptedInKeepsItsOwnIdsBeforeAndAfterASave()
    {
        var world = new Legacy();
        using var npc = new NpcAgent("miner");
        var driver = new NpcDriver(npc, world);
        Assert.Equal(PursuitStep.Started, driver.Step(0).Step);
        Assert.True(driver.TryApprove(npc.CurrentToken));
        driver.Step(2);
        Assert.Equal(1, world.Applied);
        using var loaded = NpcAgent.Restore("g", "miner", npc.Capture("g"));
        var next = new NpcDriver(loaded, world);
        next.Step(3);
        Assert.Equal(ActionPhase.AwaitingConsent, loaded.Execution.Current!.Phase);
        Assert.True(next.TryApprove(loaded.CurrentToken));
        using var again = NpcAgent.Restore("g", "miner", loaded.Capture("g"));
        new NpcDriver(again, world).Step(5);
        Assert.Equal(2, world.Applied);
    }

    [Fact]
    public async Task AnAnswerThatArrivesDuringFollowIsNeverSpentEmpty()
    {
        for (int i = 0; i < 300; i++)
        {
            using var s = new Scene();
            var answer = new TaskCompletionSource<IReadOnlyList<int>?>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var advisor = new StrategyAdvisor(new Waiting(answer.Task), cooldownMilliseconds: 0, restMilliseconds: 0);
            var request = advisor.TryRequest(s.Npc, s.Driver.Step(0).Plan!, "lamp", s.World.Primitives(s.Npc, "lamp"), f => f)!;
            var ids = request.Problem.Primitives.Select(p => p.Id).ToList();
            answer.SetResult(new[] { Fill, Pour, Light }.Select(id => ids.IndexOf(id)).ToArray());
            StrategyRun run;
            do run = s.Driver.Follow(request); while (run.State == StrategyState.NotProposed && !request.Ready.IsFaulted);
            Assert.Equal((StrategyState.Following, 3), (run.State, run.Steps.Count));
        }

        using var empty = new Scene();
        using var none = new StrategyAdvisor(new Waiting(Task.FromResult<IReadOnlyList<int>?>([])));
        var idea = none.TryRequest(empty.Npc, empty.Driver.Step(0).Plan!, "lamp", empty.World.Primitives(empty.Npc, "lamp"), f => f)!;
        await idea.Ready.WaitAsync(TimeSpan.FromSeconds(8));
        Assert.Equal((StrategyOutcome.NoIdea, StrategyState.NotProposed), (idea.Outcome, empty.Driver.Follow(idea).State));
    }

    [Fact]
    public async Task ARefusedTakeoverKeepsEveryClaimAndAnAcceptedOneDropsTheTools()
    {
        using var s = new Scene();
        var run = await s.Start();
        var order = new Opportunity("clean", "jug", new("chores", 0), _ => Evaluation.Allow(1, "ok"), new(1));
        Assert.False(s.Npc.TryTakeOver(order, "player", _ => false, out var _));
        Assert.Equal(("keeper", "keeper"), (s.Board.OwnerOf("jug"), s.Board.OwnerOf("vat")));
        Assert.True(run.IsActive);
        Assert.True(s.Npc.TryTakeOver(order, "player", _ => true, out var _));
        Assert.Equal(("keeper", null), (s.Board.OwnerOf("jug"), s.Board.OwnerOf("vat")));
        s.Driver.Step(1);
        Assert.Equal(StrategyState.Cancelled, run.State);
        s.Free();
    }

    [Fact]
    public async Task OnlyAnAnsweredRequestAndOneProposalAtATime()
    {
        using var s = new Scene();
        var first = await s.Ask();
        Assert.True(SpinWait.SpinUntil(() => !s.Advisor.IsBusy, 8000));
        var second = await s.Ask();
        var hold = new TaskCompletionSource<IReadOnlyList<int>?>();
        using var slow = new StrategyAdvisor(new Waiting(hold.Task));
        var pending = slow.TryRequest(s.Npc, s.Driver.Step(0).Plan!, "lamp", s.World.Primitives(s.Npc, "lamp"), f => f)!;
        Assert.Equal(StrategyState.NotProposed, s.Driver.Follow(pending).State);
        pending.Cancel();
        Assert.Equal(StrategyState.NotProposed, s.Driver.Follow(pending).State);
        hold.SetResult(null);

        var run = s.Driver.Follow(first);
        Assert.Equal(StrategyState.Busy, s.Driver.Follow(second).State);
        Assert.Same(run, s.Driver.Strategy);
        run.Cancel();
        Assert.Equal(StrategyState.Cancelled, run.State);
        // 바빠서 미룬 요청은 아직 쓰지 않았다.
        Assert.Equal(StrategyState.Following, s.Driver.Follow(second).State);
        Assert.Throws<InvalidOperationException>(() => new NpcDriver(s.Npc, new Plain()).Follow(second));
    }

    private sealed class Waiting(Task<IReadOnlyList<int>?> answer) : IStrategyModel
    {
        public Task<IReadOnlyList<int>?> ProposeAsync(StrategyProblem problem, CancellationToken token) => answer;
    }

    private sealed class Plain : INpcWorld
    {
        public IReadOnlyList<Opportunity> Options(NpcAgent npc) => [];
        public IReadOnlyDictionary<string, int>? Facts(NpcAgent npc) => null;
        public bool Allows(NpcAgent npc, Activity job) => true;
        public int Apply(NpcAgent npc, Deed deed) => throw new InvalidOperationException();
    }

    [Theory]
    [InlineData("vat gone", StrategyState.Unavailable)]
    [InlineData("other effect", StrategyState.Unavailable)]
    [InlineData("mapping withdrawn", StrategyState.Unavailable)]
    [InlineData("last step withdrawn", StrategyState.Unavailable)]
    [InlineData("filled by someone", StrategyState.Infeasible)]
    [InlineData("rule closed", StrategyState.Vetoed)]
    [InlineData("permission withdrawn", StrategyState.Vetoed)]
    [InlineData("consent now needed", StrategyState.Vetoed)]
    [InlineData("other aim", StrategyState.GoalChanged)]
    [InlineData("urgent work", StrategyState.Interrupted)]
    [InlineData("paused by the game", StrategyState.Interrupted)]
    [InlineData("taken over", StrategyState.Cancelled)]
    [InlineData("stopped", StrategyState.Cancelled)]
    [InlineData("cancelled by the game", StrategyState.Cancelled)]
    [InlineData("run cancelled", StrategyState.Cancelled)]
    public async Task AStepThatGoesStaleMidwayEndsWithoutItsEffect(string how, StrategyState expected)
    {
        using var s = new Scene();
        var (w, npc) = (s.World, s.Npc);
        var run = await s.Start();
        var token = npc.CurrentToken;
        s.Driver.Step(1);
        var alarm = new Opportunity("alarm", "bell", new("safety", 50), _ => Evaluation.Allow(90, "fire"), new(1));
        switch (how)
        {
            case "vat gone": w.Gone.Add("vat"); break;
            case "other effect": w.Change = p => p.Id == Pour ? p with { Step = p.Step with { Effects = [new("lamp#oil", 2), new("jug#full", 0, true)] } } : p; break;
            case "mapping withdrawn": w.ChangeAction = _ => null; break;
            case "last step withdrawn": w.ChangeLight = o => o with { Id = "polish" }; break;
            case "filled by someone": w.Known["jug#full"] = 1; break;
            case "rule closed": w.Rule = id => id == Fill ? Evaluation.Block("closed") : Evaluation.Allow(10, "ok"); break;
            case "permission withdrawn": w.Allow = a => a.ActionId != Filling; break;
            case "consent now needed": w.Policy = w.Policy with { NeedsConsent = true }; break;
            case "other aim": w.Goal = w.Goal with { Aim = new([new("lit", 2)]) }; break;
            case "urgent work": w.Others.Add(alarm); s.Driver.Step(1); break;
            case "paused by the game": Assert.True(npc.TryPause(token)); break;
            case "taken over": Assert.True(npc.TryTakeOver(alarm, "player", _ => true, out var _)); break;
            case "stopped": npc.Stop("cutscene"); break;
            case "cancelled by the game": Assert.True(npc.TryCancel(token, "bored")); break;
            case "run cancelled": run.Cancel(); break;
        }
        s.Driver.Step(2);
        Assert.Equal((expected, 0), (run.State, run.Completed));
        if (how == "stopped") Assert.Equal("cutscene", run.Reason);
        Assert.Equal(how == "urgent work" ? ["alarm"] : Array.Empty<string>(), w.Applied);
        Assert.False(s.Driver.TryFinish(token));
        Assert.Null(npc.Execution.Suspended);
        s.Free();
        // 제안이 끝나면 그 단계는 다시 나오지 않고 평소 판단만 남는다.
        for (int tick = 3; tick < 9; tick++) s.Driver.Step(tick);
        Assert.DoesNotContain(w.Applied, id => id is Filling or Pouring);
        Assert.Equal(3, w.Known["vat#level"]);
    }

    [Theory]
    [InlineData("nothing", StrategyState.Unconfirmed)]
    [InlineData("half", StrategyState.Unconfirmed)]
    [InlineData("throws", StrategyState.Unconfirmed)]
    [InlineData("failed", StrategyState.Failed)]
    public async Task ADoneStepCountsOnlyWhenItsEffectIsSeen(string how, StrategyState expected)
    {
        using var s = new Scene();
        var run = await s.Start();
        s.World.Works = _ => how switch
        {
            "half" => --s.World.Known["vat#level"] < 0,
            "throws" => throw new TimeoutException(),
            _ => false
        };
        if (how == "failed") Assert.True(s.Driver.TryFail(s.Npc.CurrentToken, "spilled"));
        else if (how == "throws") Assert.Throws<TimeoutException>(() => s.Driver.Step(2));
        s.Driver.Step(2);
        Assert.Equal((expected, 0), (run.State, run.Completed));
        Assert.Equal([how == "failed" ? Filling + "!" : Filling], s.World.Applied);
        for (int tick = 3; tick < 8; tick++) s.Driver.Step(tick);
        Assert.Single(s.World.Applied);
        s.Free();
    }

    [Theory]
    [InlineData("granted", StrategyState.Following)]
    [InlineData("denied", StrategyState.Vetoed)]
    [InlineData("vat gone", StrategyState.Unavailable)]
    [InlineData("forbidden", StrategyState.Vetoed)]
    [InlineData("filled by someone", StrategyState.Infeasible)]
    public async Task ConsentIsAskedOnceAndCheckedAgainstTheWorldWhenItArrives(string how, StrategyState expected)
    {
        using var s = new Scene();
        s.World.Policy = s.World.Policy with { NeedsConsent = true };
        var run = await s.Start();
        var asked = s.Npc.CurrentToken;
        for (int tick = 1; tick < 6; tick++) s.Driver.Step(tick);
        Assert.Equal((ActionPhase.AwaitingConsent, asked), (s.Npc.Execution.Current!.Phase, s.Npc.CurrentToken));
        Assert.Empty(s.World.Applied);
        if (how == "vat gone") s.World.Gone.Add("vat");
        if (how == "forbidden") s.World.Allow = _ => false;
        if (how == "filled by someone") s.World.Known["jug#full"] = 1;
        if (how == "denied") Assert.True(s.Npc.TryCancel(asked, "denied"));
        Assert.Equal(how == "granted", s.Driver.TryApprove(asked));
        s.Driver.Step(6);
        Assert.Equal(expected, run.State);
        Assert.False(s.Driver.TryApprove(asked));
        if (how == "granted")
        {
            s.Driver.Step(8);
            Assert.Equal((1, Pouring, ActionPhase.AwaitingConsent), (run.Completed, s.Npc.Execution.Current!.ActionId, s.Npc.Execution.Current.Phase));
            return;
        }
        for (int tick = 7; tick < 12; tick++) s.Driver.Step(tick);
        Assert.Null(s.Npc.Execution.Current); // 거절당한 뒤 다시 묻지 않는다.
        Assert.Empty(s.World.Applied);
        s.Free();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConsentCannotMoveToAnotherPartnerWithoutStrategyMemory(bool alreadyApproved)
    {
        using var s = new Scene();
        string partner = "mina";
        s.World.Policy = s.World.Policy with { NeedsConsent = true };
        s.World.ChangeAction = o => o with { Partner = partner };
        var run = await s.Start();
        var asked = s.Npc.CurrentToken;
        if (alreadyApproved) Assert.True(s.Driver.TryApprove(asked));

        partner = "jun";
        if (!alreadyApproved) Assert.False(s.Driver.TryApprove(asked));
        s.Driver.Step(2);
        Assert.Equal(StrategyState.Unavailable, run.State);
        Assert.Empty(s.World.Applied);
        Assert.Null(s.Npc.Execution.Current);
        s.Free();
    }

    [Fact]
    public async Task ALateFailureCannotBeAppliedToAnotherPartner()
    {
        using var s = new Scene();
        string partner = "mina";
        s.World.ChangeAction = o => o with { Partner = partner };
        var run = await s.Start();
        var token = s.Npc.CurrentToken;

        partner = "jun";
        Assert.False(s.Driver.TryFail(token, "spilled"));
        Assert.Equal(StrategyState.Unavailable, run.State);
        Assert.Empty(s.World.Applied);
        Assert.Null(s.Npc.Execution.Current);
        s.Free();
    }

    [Fact]
    public async Task TheOrdinaryLastStepKeepsItsOwnConsentAndRule()
    {
        using var s = new Scene();
        s.World.LightPolicy = s.World.LightPolicy with { NeedsConsent = true };
        var run = await s.Start();
        for (int tick = 1; tick < 10; tick++) s.Driver.Step(tick);
        // 대신 실행하는 이름이 아니라 평소 후보로 시작하고 그 정책대로 동의를 기다린다.
        Assert.Equal((2, Light, ActionPhase.AwaitingConsent), (run.Completed, s.Npc.Execution.Current!.ActionId, s.Npc.Execution.Current.Phase));
        Assert.True(s.Driver.TryApprove(s.Npc.CurrentToken));
        s.Finish(run);
        Assert.Equal(StrategyState.Confirmed, run.State);
        Assert.Equal([Filling, Pouring, Light], s.World.Applied);
    }

    [Theory]
    [InlineData("jug")]
    [InlineData("vat")] // 대상이 아니라 함께 쓰는 물건
    public async Task EveryObjectOfAStepIsReservedAndReleasedTogether(string taken)
    {
        using var s = new Scene();
        var request = await s.Ask();
        using (s.Board.TryReserve(taken, "player"))
        {
            var refused = s.Driver.Follow(request);
            s.Driver.Step(1);
            Assert.Equal(StrategyState.Reserved, refused.State);
            Assert.Null(s.Npc.Execution.Current);
            Assert.Equal("player", s.Board.OwnerOf(taken));
        }
        s.Free();

        Assert.True(SpinWait.SpinUntil(() => !s.Advisor.IsBusy, 8000));
        await s.Start();
        Assert.Null(s.Board.TryReserve(taken, "player"));
        // 플레이어가 함께 쓰던 통을 직접 시키면 그 예약을 이어받고 나머지는 반환한다.
        var order = new Opportunity("clean", "vat", new("chores", 0), _ => Evaluation.Allow(1, "ok"), new(1));
        Assert.True(s.Npc.TryTakeOver(order, "player", _ => true, out _));
        Assert.Equal(("keeper", null), (s.Board.OwnerOf("vat"), s.Board.OwnerOf("jug")));
        s.Npc.Dispose();
        s.Free();
    }

    [Fact]
    public async Task ARetryChecksAndReservesAgain()
    {
        using var s = new Scene();
        s.World.Policy = s.World.Policy with { MaxRetries = 1 };
        var run = await s.Start();
        var token = s.Npc.CurrentToken;
        Assert.True(s.Driver.TryFail(token, "slipped"));
        Assert.Equal((StrategyState.Following, ActionPhase.RetryWait), (run.State, s.Npc.Execution.Current!.Phase));
        s.Free();
        s.Driver.Step(1);
        Assert.Equal((ActionPhase.Running, "keeper"), (s.Npc.Execution.Current!.Phase, s.Board.OwnerOf("vat")));
        Assert.False(s.Driver.TryFinish(token));
        s.Finish(run);
        Assert.Equal(StrategyState.Confirmed, run.State);
        Assert.Equal([Filling, Pouring, Light], s.World.Applied);

        using var other = new Scene();
        other.World.Policy = other.World.Policy with { MaxRetries = 1 };
        var lost = await other.Start();
        Assert.True(other.Driver.TryFail(other.Npc.CurrentToken, "slipped"));
        using var claim = other.Board.TryReserve("vat", "player");
        other.Driver.Step(1);
        Assert.Equal(StrategyState.Reserved, lost.State);
        Assert.Empty(other.World.Applied);
    }

    [Fact]
    public async Task CompetingWorkGoesFirstAndAnOpenedRouteTakesOver()
    {
        using var s = new Scene();
        var request = await s.Ask();
        bool dirty = true;
        s.World.Others.Add(new("sweep", "floor", new("chores", 0), _ => dirty ? Evaluation.Allow(60, "dust") : Evaluation.Block("clean"), new(2)));
        var run = s.Driver.Follow(request);
        s.Driver.Step(0);
        Assert.Equal(("sweep", StrategyState.Following), (s.Npc.Execution.Current!.ActionId, run.State));
        dirty = false;
        s.Finish(run);
        Assert.Equal(StrategyState.Confirmed, run.State);
        Assert.Equal([Filling, Pouring, Light], s.World.Applied);

        using var other = new Scene();
        var opened = await other.Start();
        other.World.Known["lamp#oil"] = 1; // 누가 기름을 넣어 주었다.
        other.Driver.Step(1);
        Assert.Equal((StrategyState.Superseded, Light), (opened.State, other.Npc.Execution.Current!.ActionId));
        other.Driver.Step(2);
        Assert.Equal([Light], other.World.Applied);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASavedStepDoesNotReturnAsOrdinaryWork(bool consent)
    {
        using var s = new Scene();
        s.World.Policy = s.World.Policy with { NeedsConsent = consent };
        await s.Start();
        var saved = s.Npc.Capture("g");
        var old = s.Npc.CurrentToken;
        s.Npc.Dispose();

        var board = new WorkBoard();
        using var npc = NpcAgent.Restore("g", "keeper", saved, board);
        var driver = new NpcDriver(npc, s.World);
        // 이름이 같은 평소 행동이 생겨도 저장된 단계를 이어받지 않는다.
        s.World.Others.Add(new(Fill, "jug", new("chores", 0), _ => Evaluation.Block("closed")));
        Assert.False(driver.TryApprove(old));
        Assert.False(driver.TryApprove(npc.CurrentToken));
        driver.Step(9);
        Assert.Null(driver.Strategy);
        Assert.Null(npc.Execution.Current);
        Assert.Null(board.OwnerOf("jug"));
        driver.Step(10);
        Assert.Empty(s.World.Applied);
    }

    [Fact]
    public async Task ACallbackFinishesAStepOnceAndLateTokensDoNothing()
    {
        using var s = new Scene();
        var request = await s.Ask();
        var driver = new NpcDriver(s.Npc, s.World, finishOnTime: false);
        var run = driver.Follow(request);
        driver.Step(0);
        var token = s.Npc.CurrentToken;
        Assert.False(driver.TryFinish(token)); // 아직 움직이는 중이다.
        driver.Step(5);
        Assert.Empty(s.World.Applied);
        Assert.True(driver.TryFinish(token));
        Assert.Equal(1, run.Completed);
        Assert.False(driver.TryFinish(token));
        driver.Step(5);
        Assert.False(driver.TryFinish(token));
        // 콜백이 오기 직전에 물건이 사라지면 효과 없이 끝난다.
        driver.Step(9);
        s.World.Gone.Add("jug");
        Assert.False(driver.TryFinish(s.Npc.CurrentToken));
        Assert.Equal((StrategyState.Unavailable, 1), (run.State, run.Completed));
        Assert.Equal([Filling], s.World.Applied);
        s.Free();
    }
}
