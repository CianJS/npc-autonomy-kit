using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Npc.Autonomy;
using Npc.Decision;
using Npc.Execution;

#nullable enable
// The game's own two duties become two steps of one goal: the second needs the first, and the first needs a supply of that game.
// Only a goal that was really searched and found closed counts as an impasse, and only an impasse may reach the strategy provider.
// The provider here is a test double, not a model. Its proposal stays data: nobody starts it and the world does not change.
public static class StrategyScenarios
{
    private const string GoalId = "strategy";

    private static string Supply(string game)
    {
        switch (game)
        {
            case "Cafe": return "soap";
            case "Rpg": return "ink";
            case "Survival": return "canvas";
            case "Strategy": return "wagons";
            case "Life": return "gloves";
            case "Sports": return "stamina";
            case "Rhythm": return "metronome";
            default: throw new Exception("No supply for " + game);
        }
    }

    // A model the host has connected. An impasse alone must not reach it.
    private sealed class CountingModel : IDialogueModel
    {
        public int Calls;
        public Task<string?> GenerateAsync(DialoguePrompt prompt, CancellationToken token)
        {
            Interlocked.Increment(ref Calls);
            return Task.FromResult<string?>("...");
        }
    }

    // Answers with a fixed list of IDs, but only through the positions the snapshot gave them. Waits while Hold is set.
    private sealed class ScriptedStrategy : IStrategyModel
    {
        private readonly string[] _order;
        public int Calls;
        public Task? Hold;
        public ScriptedStrategy(params string[] order) { _order = order; }

        public async Task<IReadOnlyList<int>?> ProposeAsync(StrategyProblem problem, CancellationToken token)
        {
            Interlocked.Increment(ref Calls);
            if (Hold != null) await Hold.ConfigureAwait(false);
            var ids = problem.Primitives.Select(p => p.Id).ToList();
            return _order.Select(id => ids.IndexOf(id)).ToArray();
        }
    }

    public static void Verify(string game, Func<int, Opportunity[]> duties)
    {
        var supply = Supply(game);
        var jobs = duties(100);
        var (first, second) = (jobs[0], jobs[1]);

        Opportunity[] Steps(Opportunity[] from, int maxSteps = 8, int maxStates = 512, string? need = null)
        {
            var goal = new Goal(GoalId, 0) { Aim = new Aim(new[] { new FactRange(second.Id) }, need, maxSteps, maxStates) };
            return new[]
            {
                from[0] with { Goal = goal, Step = new PlanStep(new[] { new FactRange(supply) }, new[] { new FactChange(first.Id, 1), new FactChange(supply, -1) }) },
                from[1] with { Goal = goal, Step = new PlanStep(new[] { new FactRange(first.Id) }, new[] { new FactChange(second.Id, 1) }) }
            };
        }
        Dictionary<string, int> World(int stock, int done = 0) => new Dictionary<string, int> { [supply] = stock, [first.Id] = 0, [second.Id] = done };
        void Must(bool ok, string what) { if (!ok) throw new Exception($"Strategy of {game}: {what}"); }

        // What the world offers beyond the planned duties: a way to get the supply and something that does not help.
        var fetch = "fetch-" + supply;
        var primitives = new[]
        {
            new StrategyPrimitive(second.Id, second.TargetId, second.Id, Steps(jobs)[1].Step!),
            new StrategyPrimitive("stroll", null, "take a walk", new PlanStep(new FactRange[0], new[] { new FactChange("calm", 1) })),
            new StrategyPrimitive(first.Id, first.TargetId, first.Id, Steps(jobs)[0].Step!),
            new StrategyPrimitive(fetch, "storage", "bring " + supply, new PlanStep(new FactRange[0], new[] { new FactChange(supply, 1) }))
        };
        var wanted = new[] { fetch, first.Id, second.Id };
        var strategy = new ScriptedStrategy(wanted);
        int proposed = 0;
        void Proposed(StrategyRequest? made)
        {
            Must(made != null && made.Ready.Wait(8000) && made.Outcome == StrategyOutcome.Proposed &&
                made.Steps.Select(s => s.Id).SequenceEqual(wanted) && made.Steps[1].TargetId == first.TargetId, "the proposal was lost");
            proposed++;
        }

        // Each question goes to a fresh worker, so no earlier answer can leak in.
        using var advisor = new StrategyAdvisor(strategy, cooldownMilliseconds: 0, restMilliseconds: 0);
        StrategyRequest? sent = null;
        Plan Ask(Opportunity[] options, Dictionary<string, int> world, string? request = null, WorkBoard? board = null)
        {
            Must(SpinWait.SpinUntil(() => !advisor.IsBusy, 8000), "the strategy slot was not released");
            using var npc = new NpcAgent("worker", board: board);
            var plan = npc.Decide(options, world, request, request == null ? null : "lead");
            sent = advisor.TryRequest(npc, plan, GoalId, primitives, fact => fact);
            return plan;
        }
        int noRoute = 0, budget = 0, quiet = 0;
        void Stuck(PlanImpasse expected, Plan plan)
        {
            Must(plan.Selected == null && plan.Routes.Count == 0 && plan.Impasses.Count == 1 && plan.Impasses[GoalId] == expected, "expected " + expected);
            Proposed(sent);
            if (expected == PlanImpasse.NoRoute) noRoute++;
            else budget++;
        }
        void Quiet(string what, Plan plan)
        {
            Must(plan.Impasses.Count == 0, "false impasse when " + what);
            Must(sent == null, "a strategy was asked for when " + what);
            quiet++;
        }

        var steps = Steps(jobs);
        void CheckSearch(int limit, StrategyPrimitive[] offered, StrategySearchFailure expected)
        {
            using var local = new StrategyAdvisor(planWhenDeferred: true);
            using var worker = new NpcAgent("worker");
            var plan = worker.Decide(Steps(jobs, maxStates: limit), World(0));
            var request = local.TryRequest(worker, plan, GoalId, offered, fact => fact);
            Must(request != null && request.Ready.Wait(8000) && request.FromPlanner &&
                request.Problem.Impasse == PlanImpasse.NoRoute && request.Outcome == StrategyOutcome.NoIdea &&
                request.SearchFailure == expected && request.Steps.Count == 0, "missing search reason " + expected);
        }
        CheckSearch(64, new[] { primitives[0], primitives[2] }, StrategySearchFailure.NoRoute);
        CheckSearch(1, primitives, StrategySearchFailure.BudgetExhausted);
        Console.WriteLine($"SEARCH_PASS {game} no_route=1 budget=1");
        void CheckFocus()
        {
            using var worker = new NpcAgent("worker");
            using var queue = new CpuStrategyQueue();
            var world = World(0);
            var many = primitives.ToList();
            for (int i = 0; i < 8; i++)
            {
                var name = "unrelated" + i;
                world[name] = 0;
                many.Add(new StrategyPrimitive(name, null, name, new PlanStep(
                    new[] { new FactRange(name, 0, 0) }, new[] { new FactChange(name, 1, true) })));
            }
            var goal = steps[0].Goal with { Aim = steps[0].Goal.Aim! with { FocusSearch = true } };
            Must(queue.TryEnqueue(worker, () => new StrategyInput(worker.Decide(steps.Select(o => o with { Goal = goal }).ToArray(), world),
                GoalId, many, fact => fact)), "could not queue CPU search");
            Must(queue.Step(0, false) == null && queue.Waiting == 1, "used a busy frame");
            var request = queue.Step(1, true);
            Must(request != null && request.Ready.Wait(8000) && request.Problem.Candidates.Count == many.Count &&
                request.Steps.Select(p => p.Id).SequenceEqual(wanted), "lost route in a busy world");
            Console.WriteLine($"FOCUS_PASS {game} independent=8 steps=3");
        }
        CheckFocus();
        Stuck(PlanImpasse.NoRoute, Ask(steps, World(0)));
        Stuck(PlanImpasse.BudgetExhausted, Ask(Steps(jobs, maxSteps: 1), World(1)));
        Stuck(PlanImpasse.BudgetExhausted, Ask(Steps(jobs, maxStates: 1), World(1)));

        var open = Ask(steps, World(1));
        Must(open.Selected?.Id == first.Id && open.Routes[GoalId].SequenceEqual(new[] { first.Id, second.Id }), "the open route was not found");
        Quiet("reachable", open);
        Quiet("achieved", Ask(steps, World(0, done: 1)));
        Quiet("nobody needs it", Ask(Steps(jobs, need: "calm"), World(0)));
        // At rest the game itself forbids its second duty.
        Quiet("not allowed", Ask(new[] { Steps(duties(0))[1] }, World(0)));
        Quiet("no such goal", Ask(jobs, World(0)));
        var order = Ask(steps, World(0), request: second.Id);
        Must(order.Decision.Command == CommandResult.Unavailable, "an impossible order was accepted");
        Quiet("ordered", order);
        var board = new WorkBoard();
        using (board.TryReserve(first.TargetId!, "player")) Quiet("someone else is using it", Ask(steps, World(1), board: board));

        // A blocked goal never stops the day. When the supply really arrives, the same facts open the route again.
        var model = new CountingModel();
        using var speech = new SpeechScheduler(new DialogueService(model));
        var world = World(0);
        var daily = first with { Id = first.Id + "-daily", TargetId = null, Goal = new Goal("daily", 0) };
        var options = steps.Append(daily).ToArray();
        var worker = new NpcAgent("worker", board: new WorkBoard());
        var effects = new List<string>();
        // The usual limits: the worker asks on every turn, but the blocked scene is sent once.
        using var helper = new StrategyAdvisor(strategy);
        var hold = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        strategy.Hold = hold.Task;
        StrategyRequest? idea = null;
        Pursuit Turn()
        {
            speech.Pump();
            var turn = worker.Pursue(options, _ => true, world);
            var next = helper.TryRequest(worker, turn.Plan!, GoalId, primitives, fact => fact);
            Must(next == null || idea == null, "the same blocked scene was sent twice");
            idea = next ?? idea;
            return turn;
        }
        void Blocked(PursuitStep step, Pursuit turn) => Must(turn.Step == step && worker.Execution.Current?.ActionId == daily.Id &&
            turn.Plan!.Impasses[GoalId] == PlanImpasse.NoRoute, "the blocked goal disturbed ordinary work");
        Blocked(PursuitStep.Started, Turn());
        worker.AdvanceTo(1);
        Blocked(PursuitStep.Kept, Turn());
        var saved = PortSave.RoundTrip(worker.Capture(game));
        worker.Dispose();
        worker = NpcAgent.Restore(game, "worker", saved, new WorkBoard());
        Blocked(PursuitStep.Kept, Turn());
        Must(idea != null && idea.Outcome == StrategyOutcome.Pending && helper.IsBusy, "work waited for the proposal");
        hold.SetResult(true);
        Proposed(idea);
        Blocked(PursuitStep.Kept, Turn());
        Must(world[supply] == 0 && world[first.Id] == 0 && world[second.Id] == 0, "a proposal changed the world");

        world[supply] = 1;
        for (int tick = 1; world[second.Id] == 0; tick++)
        {
            Must(tick < 20, "the opened route was not finished");
            worker.AdvanceTo(tick);
            if (worker.Execution.Current is { Remaining: 0 } job)
            {
                Must(worker.TryComplete(worker.CurrentToken, a => a.ActionId == job.ActionId), "work was not finished");
                effects.Add(job.ActionId);
                if (options.Single(o => o.Id == job.ActionId).Step is { } step)
                    foreach (var change in step.Effects) world[change.Fact] += change.Value;
            }
            Must(Turn().Plan!.Impasses.Count == 0, "an impasse outlived its cause");
        }
        worker.Dispose();
        Must(effects.SequenceEqual(new[] { daily.Id, first.Id, second.Id }) && world[supply] == 0, "wrong effects: " + string.Join(",", effects));
        Must(model.Calls == 0, "planning called the dialogue model");
        Must(strategy.Calls == proposed, "the strategy provider was called without a blocked goal");
        Console.WriteLine($"STRATEGY_PASS {game} route={first.Id}>{second.Id} supply={supply} no_route={noRoute} budget={budget} quiet={quiet} effects={effects.Count} model_calls={model.Calls} asked={strategy.Calls} proposed={proposed}");
        Substitute(game, first);
        Follow(game, first);
        Reuse(game, first);
        Retry(game, first);
    }

    // Two reusable interactions of one game and the things lying around in it. Only the game knows these names.
    private sealed class Props
    {
        public string Prepare = "", PrepareLabel = "", Ready = "", Apply = "", ApplyLabel = "", Done = "", Can = "", Measure = "";
        public int Least;
        public string[] Targets = new string[0];
        // The usual tool, a substitute, one too weak, one of another kind, one hidden, one owned by somebody else. Each is "id=label".
        public string[] Things = new string[0];
    }

    private static Props PropsOf(string game)
    {
        switch (game)
        {
            case "Cafe": return new Props { Prepare = "soak", PrepareLabel = "{tool} 적시기", Ready = "wet", Apply = "scrub", ApplyLabel = "{tool} 들고 {target} 닦기", Done = "clean",
                Can = "scrubs", Measure = "stiffness", Least = 3, Targets = new[] { "machine=커피 머신", "oven=오븐" },
                Things = new[] { "brush=솔", "loofah=수세미", "napkin=냅킨", "teacup=찻잔", "sponge=숨은 스펀지", "towel=손님 수건" } };
            case "Rpg": return new Props { Prepare = "wedge", PrepareLabel = "{tool} 끼우기", Ready = "wedged", Apply = "pry", ApplyLabel = "{tool} 써서 {target} 열기", Done = "open",
                Can = "levers", Measure = "length", Least = 40, Targets = new[] { "crypt=지하묘지 문", "cell=감방 문" },
                Things = new[] { "crowbar=쇠지레", "spear=부러진 창", "dagger=단검", "torch=횃불", "beam=숨은 들보", "halberd=경비병 미늘창" } };
            case "Survival": return new Props { Prepare = "stretch", PrepareLabel = "{tool} 펼치기", Ready = "spread", Apply = "cover", ApplyLabel = "{tool} 써서 {target} 덮기", Done = "sealed",
                Can = "sheds", Measure = "area", Least = 6, Targets = new[] { "roof=지붕 구멍", "woodpile=장작더미" },
                Things = new[] { "tarp=방수포", "sail=낡은 돛", "leaf=큰 잎", "stone=돌", "hide=묻힌 가죽", "tent=이웃 천막" } };
            case "Strategy": return new Props { Prepare = "haul", PrepareLabel = "{tool} 끌어오기", Ready = "hauled", Apply = "span", ApplyLabel = "{tool} 놓아 {target} 잇기", Done = "passable",
                Can = "bridges", Measure = "strength", Least = 20, Targets = new[] { "ravine=북쪽 협곡", "moat=성 해자" },
                Things = new[] { "pontoon=부교", "gate=떼어 낸 성문", "plank=얇은 널", "banner=깃발", "raft=미발견 뗏목", "siegetower=동맹 공성탑" } };
            case "Life": return new Props { Prepare = "carry", PrepareLabel = "{tool} 나르기", Ready = "here", Apply = "block", ApplyLabel = "{tool} 세워 {target} 막기", Done = "closed",
                Can = "stands", Measure = "height", Least = 80, Targets = new[] { "gap=울타리 틈", "coop=닭장 입구" },
                Things = new[] { "panel=울타리 판", "bench=헌 벤치", "basket=바구니", "hose=호스", "door=창고 속 문짝", "cart=이웃 수레" } };
            case "Sports": return new Props { Prepare = "weigh", PrepareLabel = "{tool} 무게 채우기", Ready = "weighted", Apply = "mark", ApplyLabel = "{tool} 놓고 {target} 표시", Done = "marked",
                Can = "visible", Measure = "size", Least = 25, Targets = new[] { "lane=훈련 레인", "corner=코너 구역" },
                Things = new[] { "cone=훈련 콘", "jug=큰 물통", "cup=종이컵", "whistle=호루라기", "flag=잃어버린 깃발", "hurdle=상대 팀 허들" } };
            case "Rhythm": return new Props { Prepare = "tune", PrepareLabel = "{tool} 조율하기", Ready = "tuned", Apply = "cue", ApplyLabel = "{tool} 쳐서 {target} 신호", Done = "cued",
                Can = "sounds", Measure = "loudness", Least = 70, Targets = new[] { "chorus=후렴", "bridge=간주" },
                Things = new[] { "snare=작은북", "bucket=양동이", "triangle=트라이앵글", "score=악보", "gong=무대 뒤 징", "timpani=옆 밴드 팀파니" } };
            default: throw new Exception("No props for " + game);
        }
    }

    private static bool Holds(IEnumerable<FactRange> ranges, IReadOnlyDictionary<string, int> facts) =>
        ranges.All(r => facts.TryGetValue(r.Fact, out int value) && value >= r.Min && value <= r.Max);

    private static Dictionary<string, int> After(PlanStep step, IReadOnlyDictionary<string, int> facts)
    {
        var after = facts.ToDictionary(f => f.Key, f => f.Value);
        foreach (var e in step.Effects)
            if (e.Set) after[e.Fact] = e.Value;
            else if (after.TryGetValue(e.Fact, out int old)) after[e.Fact] = old + e.Value;
        return after;
    }

    // Stands in for the model: it searches the snapshot it was given and knows no game, ID or usual order.
    private sealed class SearchingStrategy : IStrategyModel
    {
        public int Calls;

        public Task<IReadOnlyList<int>?> ProposeAsync(StrategyProblem problem, CancellationToken token)
        {
            Interlocked.Increment(ref Calls);
            var open = new Queue<(Dictionary<string, int> Facts, int[] Order)>();
            var seen = new HashSet<string>();
            open.Enqueue((problem.Facts.ToDictionary(f => f.Key, f => f.Value), new int[0]));
            while (open.Count > 0)
            {
                var (facts, order) = open.Dequeue();
                if (Holds(problem.Aim.Done, facts)) return Task.FromResult<IReadOnlyList<int>?>(order);
                if (order.Length == StrategyProblem.MaxSteps ||
                    !seen.Add(string.Join(";", facts.OrderBy(f => f.Key, StringComparer.Ordinal).Select(f => f.Key + "=" + f.Value)))) continue;
                foreach (int i in problem.Candidates)
                    if (Holds(problem.Primitives[i].Step.Requires, facts))
                        open.Enqueue((After(problem.Primitives[i].Step, facts), order.Append(i).ToArray()));
            }
            return Task.FromResult<IReadOnlyList<int>?>(new int[0]);
        }
    }

    private static string Id(string thing) => thing.Split('=')[0];
    private static string Name(string thing) => thing.Split('=')[1];

    private static WorldObject ToolOf(Props props, int at, string can, int measure) => new WorldObject(Id(props.Things[at]), Name(props.Things[at]), new[] { can },
        new Dictionary<string, int> { [props.Measure] = measure, [props.Ready] = 0 });

    private static WorldObject[] PlacesOf(Props props) => props.Targets.Select(t =>
        new WorldObject(Id(t), Name(t), new[] { "place" }, new Dictionary<string, int> { [props.Done] = 0 })).ToArray();

    private static Affordance[] VerbsOf(Props props)
    {
        var tool = new ObjectSlot("tool", props.Can);
        return new[]
        {
            new Affordance(props.Prepare, props.PrepareLabel,
                tool with { Requires = new[] { new FactRange(props.Ready, 0, 0) }, Effects = new[] { new FactChange(props.Ready, 1, Set: true) } }),
            new Affordance(props.Apply, props.ApplyLabel,
                new ObjectSlot("target", "place") { Requires = new[] { new FactRange(props.Done, 0, 0) }, Effects = new[] { new FactChange(props.Done, 1) } },
                tool with { Fits = new[] { new FactRange(props.Measure, props.Least) }, Requires = new[] { new FactRange(props.Ready) },
                    Effects = new[] { new FactChange(props.Ready, 0, Set: true) } })
        };
    }

    // The smallest host that opts in. It owns the things, the rules and the only place where the world changes.
    private sealed class Host : IStrategyWorld
    {
        private readonly Affordances _verbs;
        private readonly Opportunity _duty;
        private readonly PlanStep _last;
        private readonly Goal _goal;
        public readonly List<WorldObject> Things;
        public readonly List<string> Effects = new List<string>();
        public int DutyDone;
        public bool Permits = true;
        public bool NeedsConsent;

        public Host(Props props, Opportunity duty)
        {
            _verbs = new Affordances(VerbsOf(props));
            var places = PlacesOf(props);
            Things = places.Append(ToolOf(props, 1, props.Can, props.Least)).ToList();
            _goal = new Goal("prepared-duty", 0) { Aim = new Aim(new[] { new FactRange(duty.Id) }) };
            _last = new PlanStep(new[] { new FactRange(WorldObject.Fact(places[0].Id, props.Done)) }, new[] { new FactChange(duty.Id, 1) });
            _duty = duty with { Goal = _goal, Step = _last };
        }

        public string GoalId => _goal.Id;
        public WorldObject Tool => Things[2];
        public int Read(int thing, string property) => Things[thing].Properties![property];

        // The same trouble comes back: the place is undone and the duty waits again.
        public void ComeBack(string done)
        {
            DutyDone = 0;
            var values = Things[0].Properties!.ToDictionary(p => p.Key, p => p.Value);
            values[done] = 0;
            Things[0] = Things[0] with { Properties = values };
        }

        public IReadOnlyList<Opportunity> Options(NpcAgent npc) => new[] { _duty };

        public IReadOnlyDictionary<string, int>? Facts(NpcAgent npc)
        {
            var facts = new Dictionary<string, int> { [_duty.Id] = DutyDone };
            if (!Affordances.AddFacts(facts, Things)) throw new Exception("Too many things.");
            return facts;
        }

        public bool Allows(NpcAgent npc, Activity job) => Permits;

        public IReadOnlyList<StrategyPrimitive> Primitives(NpcAgent npc, string goalId) =>
            _verbs.Bind(npc.Id, Things).Primitives.Append(new StrategyPrimitive(_duty.Id, _duty.TargetId, _duty.Id, _last)).ToArray();

        public Opportunity? Action(NpcAgent npc, StrategyPrimitive primitive) =>
            new Opportunity(primitive.Id, primitive.TargetId, _goal, _ => Evaluation.Allow(30, "makes do"), new ActionPolicy(2, Cooldown: 0, NeedsConsent: NeedsConsent));

        public int Apply(NpcAgent npc, Deed deed)
        {
            Effects.Add(deed.ActionId);
            if (deed.ActionId == _duty.Id)
            {
                DutyDone++;
                return 0;
            }
            var done = Primitives(npc, _goal.Id).Single(p => p.ActionId == deed.ActionId && p.TargetId == deed.TargetId);
            for (int i = 0; i < Things.Count; i++)
            {
                var values = Things[i].Properties!.ToDictionary(p => p.Key, p => p.Value);
                foreach (var change in done.Step.Effects)
                    foreach (var name in values.Keys.ToArray())
                        if (WorldObject.Fact(Things[i].Id, name) == change.Fact) values[name] = change.Set ? change.Value : values[name] + change.Value;
                Things[i] = Things[i] with { Properties = values };
            }
            return 0;
        }
    }

    // One scripted answer is followed to its observed end. Every other one meets a world that changed, before or during the work.
    // Both tools work. Reversing their IDs and declaration order must not change which one is proposed.
    private static void Retry(string game, Opportunity duty)
    {
        void Must(bool ok, string what) { if (!ok) throw new Exception($"Strategy retry of {game}: {what}"); }
        var preparation = StrategyAdvisor.PrepareAsync();
        Must(preparation.Wait(8000) && ReferenceEquals(preparation, StrategyAdvisor.PrepareAsync()), "preparation was not shared");
        string? first = null;
        var props = PropsOf(game);
        foreach (var reverse in new[] { false, true })
        {
            using var npc = new NpcAgent("worker", board: new WorkBoard());
            var world = new Host(props, duty) { NeedsConsent = true };
            world.Things.Add(ToolOf(props, 0, props.Can, props.Least));
            if (reverse)
            {
                var a = world.Things[2];
                var b = world.Things[3];
                world.Things[2] = b with { Id = a.Id };
                world.Things[3] = a with { Id = b.Id };
            }
            var driver = new NpcDriver(npc, world);
            var memory = new StrategyMemory(game, npc.Id);
            var provider = new SearchingStrategy();
            using var advisor = new StrategyAdvisor(provider, restMilliseconds: 0, planWhenDeferred: true);
            StrategyRequest Ask()
            {
                Must(SpinWait.SpinUntil(() => !advisor.IsBusy, 8000), "still busy");
                var plan = driver.Step(npc.Tick + 1).Plan!;
                var tools = world.Primitives(npc, world.GoalId);
                var request = advisor.TryRequest(npc, plan, world.GoalId, reverse ? tools.Reverse().ToArray() : tools,
                    fact => fact, spareTime: false, memory: memory);
                Must(request != null && request.Ready.Wait(8000) && request.FromPlanner && request.Steps.Count == 3, "no new route");
                return request!;
            }

            var before = Ask();
            var declined = before.Steps[0];
            first ??= declined.Label;
            Must(first == declined.Label, "an internal tool ID decided the tie");
            var original = driver.Follow(before);
            driver.Step(npc.Tick);
            var token = npc.CurrentToken;
            Must(npc.Execution.Current?.Phase == ActionPhase.AwaitingConsent && npc.TryCancel(token, "declined"), "no consent prompt");
            driver.Step(npc.Tick + 1);
            Must(original.State == StrategyState.Vetoed && !driver.TryApprove(token) && world.Effects.Count == 0, "refusal had an effect");
            var saved = memory.Capture();
            Must(saved.Version == 2 && saved.Refusals?.Count == 1, "consent sharing the transient queue");
            var failures = Enumerable.Range(0, StrategyMemory.MaxSetbacks)
                .Select(i => new StrategySetback("unrelated", "other" + i, null, StrategyCause.Failed)).ToArray();
            memory = StrategyMemory.Restore(game, npc.Id, PortSave.RoundTrip(saved with { Setbacks = failures }));
            memory.Forget("unrelated");
            memory.Forget(world.GoalId);
            Must(memory.Setbacks.Count == 1, "clearing a plan cleared consent");
            var after = Ask();
            Must(after.Steps[0].Label != first && !after.Steps.Any(p => p.Id == declined.Id && p.TargetId == declined.TargetId), "asked for the same tool");
            var run = driver.Follow(after);
            int approvals = 0;
            for (int n = 0; n < 40 && run.IsActive; n++)
            {
                driver.Step(npc.Tick + 1);
                if (npc.Execution.Current?.Phase != ActionPhase.AwaitingConsent) continue;
                Must(driver.TryApprove(npc.CurrentToken), "new consent was ignored");
                approvals++;
            }
            Must(run.State == StrategyState.Confirmed && approvals >= 2 && provider.Calls == 0 && world.DutyDone == 1 &&
                 world.Effects.Count == 3 && memory.Count == 1 && memory.Setbacks.Single().Cause == StrategyCause.Refused,
                 "alternative was not confirmed: " + run.State);
        }
        Console.WriteLine($"RETRY_PASS {game} permutations=2 repeated=0 alternatives=2 provider_calls=0");
    }

    private static void Follow(string game, Opportunity duty)
    {
        void Must(bool ok, string what) { if (!ok) throw new Exception($"Strategy run of {game}: {what}"); }
        var props = PropsOf(game);
        int refused = 0, aborted = 0, effects = 0, duplicates = 0;
        using var advisor = new StrategyAdvisor(new SearchingStrategy(), cooldownMilliseconds: 0, restMilliseconds: 0);

        (Host World, NpcAgent Npc, NpcDriver Driver, StrategyRequest Request) Ask(WorkBoard board)
        {
            Must(SpinWait.SpinUntil(() => !advisor.IsBusy, 8000), "the strategy slot was not released");
            var world = new Host(props, duty);
            var npc = new NpcAgent("worker", board: board);
            var driver = new NpcDriver(npc, world);
            var request = advisor.TryRequest(npc, driver.Step(0).Plan!, world.GoalId, world.Primitives(npc, world.GoalId), fact => fact);
            Must(request != null && request.Ready.Wait(8000) && request.Outcome == StrategyOutcome.Proposed && request.Steps.Count == 3, "no proposal");
            return (world, npc, driver, request!);
        }

        void Refuse(StrategyState expected, Action<Host> change)
        {
            var (world, npc, driver, request) = Ask(new WorkBoard());
            change(world);
            Must(driver.Follow(request).State == expected && driver.Follow(request).State == StrategyState.Used, "expected " + expected);
            for (int tick = 1; tick < 9; tick++) driver.Step(tick);
            Must(world.Effects.Count == 0 && npc.Execution.Current == null, "a refused proposal was carried out");
            npc.Dispose();
            refused++;
        }

        // The first step is under way when the world changes. Whatever happens next, it leaves no effect and no claim.
        void Abort(StrategyState expected, Action<Host, NpcAgent> change)
        {
            var board = new WorkBoard();
            var (world, npc, driver, request) = Ask(board);
            var run = driver.Follow(request);
            driver.Step(0);
            var token = npc.CurrentToken;
            Must(npc.Execution.Current?.ActionId == run.Steps[0].ActionId && board.OwnerOf(world.Tool.Id) == npc.Id, "the first step did not start");
            change(world, npc);
            for (int tick = 1; tick < 9; tick++) driver.Step(tick);
            Must(run.State == expected && run.Completed == 0, "expected " + expected + ", got " + run.State);
            Must(!driver.TryFinish(token) && world.Effects.Count == 0 && board.OwnerOf(Id(props.Things[1])) == null, "an aborted step left something");
            npc.Dispose();
            aborted++;
        }

        {
            var board = new WorkBoard();
            var (world, npc, driver, request) = Ask(board);
            using var twin = new NpcAgent("worker");
            Must(new NpcDriver(twin, world).Follow(request).State == StrategyState.WrongNpc, "another NPC took the proposal");
            refused++;
            var run = driver.Follow(request);
            for (int tick = 0; run.IsActive; tick++)
            {
                Must(tick < 40, "the proposal was not finished: " + run.State);
                driver.Step(tick);
                driver.Step(tick);
                // The second step works on the place and also needs the tool.
                if (npc.Execution.Current?.ActionId == run.Steps[1].ActionId)
                    Must(board.OwnerOf(world.Things[0].Id) == npc.Id && board.OwnerOf(world.Tool.Id) == npc.Id, "a thing in use was not reserved");
            }
            Must(run.State == StrategyState.Confirmed && run.Completed == 3, "not confirmed: " + run.State);
            Must(world.Effects.SequenceEqual(new[] { run.Steps[0].ActionId, run.Steps[1].ActionId, duty.Id }), "wrong order: " + string.Join(",", world.Effects));
            Must(world.DutyDone == 1 && world.Read(0, props.Done) == 1 && world.Read(1, props.Done) == 0 && world.Read(2, props.Ready) == 0, "wrong world");
            Must(board.OwnerOf(world.Tool.Id) == null && board.OwnerOf(world.Things[0].Id) == null, "a claim was kept");
            // The work is over, so further turns must not repeat any of it.
            for (int tick = 40; tick < 50; tick++) driver.Step(tick);
            effects = world.Effects.Count;
            duplicates = effects - world.Effects.Distinct().Count();
            npc.Dispose();
        }

        Refuse(StrategyState.Infeasible, w => w.Things.RemoveAt(2));
        Refuse(StrategyState.Unavailable, w => w.Things[2] = w.Tool with { Owner = "someone-else" });
        Refuse(StrategyState.Vetoed, w => w.Permits = false);
        Refuse(StrategyState.Superseded, w => w.DutyDone = 1);
        Abort(StrategyState.Unavailable, (w, npc) => w.Things[2] = w.Tool with { Owner = "someone-else" });
        Abort(StrategyState.Vetoed, (w, npc) => w.Permits = false);
        Abort(StrategyState.Cancelled, (w, npc) => npc.Stop("cutscene"));

        // A saved step comes back without its proposal, so an ordinary driver must not finish it.
        {
            var (world, npc, driver, request) = Ask(new WorkBoard());
            driver.Follow(request);
            driver.Step(0);
            var saved = PortSave.RoundTrip(npc.Capture(game));
            Must(saved.Execution.Current != null, "nothing was saved");
            npc.Dispose();
            using var loaded = NpcAgent.Restore(game, "worker", saved, new WorkBoard());
            var next = new NpcDriver(loaded, world);
            for (int tick = 1; tick < 9; tick++) next.Step(tick);
            Must(next.Strategy == null && loaded.Execution.Current == null && world.Effects.Count == 0, "a loaded step was carried out");
            Must(next.Follow(request).State == StrategyState.WrongNpc, "a proposal outlived its world");
            aborted++;
        }
        Console.WriteLine($"FOLLOW_PASS {game} provider=scripted steps=3 effects={effects} duplicates={duplicates} refused={refused} aborted={aborted}");
    }

    // One order is really achieved with the provider. Afterwards only the saved memory answers: no provider is connected and none is needed.
    private static void Reuse(string game, Opportunity duty)
    {
        void Must(bool ok, string what) { if (!ok) throw new Exception($"Strategy memory of {game}: {what}"); }
        var props = PropsOf(game);
        var provider = new SearchingStrategy();
        using var online = new StrategyAdvisor(provider, cooldownMilliseconds: 0, restMilliseconds: 0);
        using var offline = new StrategyAdvisor(cooldownMilliseconds: 0);
        var world = new Host(props, duty);
        var npc = new NpcAgent("worker", board: new WorkBoard());
        var driver = new NpcDriver(npc, world);
        var memory = new StrategyMemory(game, npc.Id);

        // The duty may still be cooling down, so the goal is asked about as soon as it is really blocked.
        StrategyRequest? Ask(StrategyAdvisor advisor)
        {
            for (int i = 0; i < 200; i++)
            {
                var plan = driver.Step(npc.Tick + 1).Plan;
                if (plan != null && plan.Impasses.ContainsKey(world.GoalId))
                    return advisor.TryRequest(npc, plan, world.GoalId, world.Primitives(npc, world.GoalId), fact => fact, spareTime: advisor == online, memory: memory);
            }
            throw new Exception($"Strategy memory of {game}: the goal was not blocked again");
        }
        StrategyRequest Recall()
        {
            world.ComeBack(props.Done);
            var request = Ask(offline);
            Must(request != null && request.FromMemory && request.Outcome == StrategyOutcome.Proposed && !offline.IsBusy, "the achieved order was not remembered");
            return request!;
        }
        void Achieve(StrategyRequest request, bool remembered)
        {
            int before = world.Effects.Count;
            var run = driver.Follow(request);
            for (int i = 0; run.IsActive; i++)
            {
                Must(i < 40, "the order was not finished");
                driver.Step(npc.Tick + 1);
            }
            Must(run.State == StrategyState.Confirmed && run.FromMemory == remembered && world.DutyDone == 1 && world.Effects.Count == before + 3,
                "not achieved: " + run.State);
        }

        var first = Ask(online);
        Must(first != null && !first.FromMemory && first.Ready.Wait(8000) && first.Outcome == StrategyOutcome.Proposed && memory.Count == 0, "a proposal was taken for an achievement");
        Achieve(first!, remembered: false);
        Must(memory.Count == 1, "the achievement was not learned");

        // Both saves pass the host's own serializer. The memory of another game or NPC is refused.
        var saved = PortSave.RoundTrip(memory.Capture());
        var body = PortSave.RoundTrip(npc.Capture(game));
        npc.Dispose();
        npc = NpcAgent.Restore(game, "worker", body, new WorkBoard());
        driver = new NpcDriver(npc, world);
        foreach (var owner in new[] { (game + "-2", "worker"), (game, "other") })
        {
            try { StrategyMemory.Restore(owner.Item1, owner.Item2, saved); }
            catch (System.IO.InvalidDataException) { continue; }
            throw new Exception($"Strategy memory of {game}: a foreign save was read");
        }
        memory = StrategyMemory.Restore(game, "worker", saved);
        int reused = 0;
        for (; reused < 2; reused++) Achieve(Recall(), remembered: true);
        int effects = world.Effects.Count, forgotten = 0;

        // The tool goes to somebody else after the order was recalled.
        var lost = Recall();
        var tool = world.Tool;
        world.Things[2] = tool with { Owner = "someone-else" };
        Must(driver.Follow(lost).State == StrategyState.Unavailable, "a missing tool was used");
        world.Things[2] = tool;
        Must(memory.Count == 0 && Ask(offline) == null, "a broken order was kept");
        forgotten++;

        // The save still knows the order. This time the game forbids it while the first step is under way.
        memory = StrategyMemory.Restore(game, "worker", saved);
        var denied = driver.Follow(Recall());
        driver.Step(npc.Tick);
        Must(npc.Execution.Current?.ActionId == denied.Steps[0].ActionId, "the first step did not start");
        world.Permits = false;
        for (int i = 0; i < 9; i++) driver.Step(npc.Tick + 1);
        Must(denied.State == StrategyState.Vetoed && denied.Completed == 0, "a forbidden order went on: " + denied.State);
        world.Permits = true;
        Must(memory.Count == 0 && Ask(offline) == null, "a forbidden order was kept");
        Must(memory.Setbacks.Single().Cause == StrategyCause.Forbidden && memory.Setbacks[0].ActionId == denied.Steps[0].Id, "the reason was lost");
        forgotten++;
        Must(world.Effects.Count == effects && world.DutyDone == 0 && npc.Execution.Current == null, "a refused order left an effect");
        Console.WriteLine($"REUSE_PASS {game} provider=scripted effects={effects} reused={reused} forgotten={forgotten} provider_calls={provider.Calls}");

        // With no remembered route and no inference budget the same game can opt in to a short, separate search.
        memory.Forget(world.GoalId);
        using var local = new StrategyAdvisor(provider, planWhenDeferred: true);
        var extra = Ask(local);
        Must(extra != null && extra.FromPlanner && !extra.FromMemory && extra.Ready.Wait(8000) && extra.Outcome == StrategyOutcome.Proposed,
            "no deferred plan: " + extra?.Outcome);
        Achieve(extra!, remembered: false);
        Must(memory.Count == 1 && provider.Calls == 1, "a model call was spent on a deferred search");
        Console.WriteLine($"PLAN_PASS {game} effects={world.Effects.Count - effects} provider_calls={provider.Calls - 1}");
        npc.Dispose();
    }

    // The game's own duty waits for one thing in its world. The templates name no object, so whatever fits right now is what gets offered.
    private static void Substitute(string game, Opportunity duty)
    {
        void Must(bool ok, string what) { if (!ok) throw new Exception($"Affordance of {game}: {what}"); }
        var props = PropsOf(game);
        WorldObject Tool(int at, string can, int measure) => ToolOf(props, at, can, measure);
        var verbs = VerbsOf(props);
        var places = PlacesOf(props);
        var usual = Tool(0, props.Can, props.Least + 2);
        var other = Tool(1, props.Can, props.Least);
        var decoys = new[]
        {
            Tool(2, props.Can, props.Least - 1),
            Tool(3, "other", props.Least + 9),
            Tool(4, props.Can, props.Least + 9) with { Available = false },
            Tool(5, props.Can, props.Least + 9) with { Owner = "someone-else" }
        };

        // Only this place opens the duty. The second one takes the same action but must not count.
        var goal = new Goal("prepared-duty", 0) { Aim = new Aim(new[] { new FactRange(duty.Id) }) };
        var last = new PlanStep(new[] { new FactRange(WorldObject.Fact(places[0].Id, props.Done)) }, new[] { new FactChange(duty.Id, 1) });
        using var advisor = new StrategyAdvisor(new SearchingStrategy(), cooldownMilliseconds: 0, restMilliseconds: 0);
        int scenes = 0;

        (string Words, string[] Steps, int Offered) Ask(bool backwards, params WorldObject[] tools)
        {
            scenes++;
            var things = places.Concat(decoys).Concat(tools).ToArray();
            var templates = verbs.ToArray();
            if (backwards)
            {
                Array.Reverse(things);
                Array.Reverse(templates);
            }
            var facts = new Dictionary<string, int> { [duty.Id] = 0 };
            Must(Affordances.AddFacts(facts, things), "too many things");
            using var npc = new NpcAgent("worker");
            var step = duty with { Goal = goal, Step = last };
            var bound = new Affordances(templates).Bind(npc.Id, things);
            Must(!bound.Overflow, "too many actions");

            // The regular planner composes the same steps with the game's own one, without any model.
            var planned = npc.Decide(bound.Primitives.Select(p => new Opportunity(p.Id, p.TargetId, goal, _ => Evaluation.Allow(1, "free")) { Step = p.Step })
                .Append(step).ToArray(), facts);
            Must(tools.Length == 0 ? planned.Impasses[goal.Id] == PlanImpasse.NoRoute : planned.Routes[goal.Id].Count == 3, "the planner disagrees");

            Must(SpinWait.SpinUntil(() => !advisor.IsBusy, 8000), "the strategy slot was not released");
            var plan = npc.Decide(new[] { step }, facts);
            var offered = bound.Primitives.Append(new StrategyPrimitive(duty.Id, duty.TargetId, duty.Id, last)).ToArray();
            var request = advisor.TryRequest(npc, plan, goal.Id, offered, f => bound.LabelOf(f, name => name));
            Must(request != null && request.Ready.Wait(8000), "the blocked duty was not asked");
            Must(request!.Outcome == (tools.Length == 0 ? StrategyOutcome.NoIdea : StrategyOutcome.Proposed), "unexpected " + request.Outcome);
            IReadOnlyDictionary<string, int> world = facts;
            foreach (var next in request.Steps)
            {
                Must(Holds(next.Step.Requires, world), "a proposed step was not ready");
                world = After(next.Step, world);
            }
            Must(tools.Length == 0 || world[duty.Id] == 1 && world[WorldObject.Fact(places[1].Id, props.Done)] == 0, "the wrong place was changed");
            return (string.Join("\n", request.Problem.Primitives.Select(p => p.Label).Concat(request.Problem.FactLabels.Values)),
                request.Steps.Select(s => s.Id).ToArray(), offered.Length);
        }

        string[] Route(WorldObject with) => new[] { $"{props.Prepare}({with.Id})", $"{props.Apply}({places[0].Id},{with.Id})", duty.Id };
        void Same((string Words, string[] Steps, int Offered) a, (string Words, string[] Steps, int Offered) b) =>
            Must(a.Words == b.Words && a.Steps.SequenceEqual(b.Steps), "the input order changed the question");

        var both = Ask(false, usual, other);
        Same(both, Ask(true, usual, other));
        Must(both.Offered == 8 && both.Words.Contains(usual.Label) && both.Words.Contains(other.Label), "a usable thing was not offered");
        var ordinary = Ask(false, usual);
        Same(ordinary, Ask(true, usual));
        Must(ordinary.Steps.SequenceEqual(Route(usual)) && !ordinary.Words.Contains(other.Label), "the usual thing was not used");
        var instead = Ask(false, other);
        Same(instead, Ask(true, other));
        Must(instead.Steps.SequenceEqual(Route(other)) && !instead.Words.Contains(usual.Label), "the substitute was not used");
        var none = Ask(false);
        Same(none, Ask(true));
        Must(none.Offered == 2 && !none.Words.Contains(usual.Label) && !none.Words.Contains(other.Label), "a missing thing was offered");
        foreach (var hidden in decoys.Skip(1))
            Must(!both.Words.Contains(hidden.Label) && !none.Words.Contains(hidden.Label), "the model was told about " + hidden.Id);
        Console.WriteLine($"AFFORD_PASS {game} verbs={props.Prepare}>{props.Apply} usual={usual.Id} substitute={other.Id} offered={both.Offered},{ordinary.Offered},{instead.Offered},{none.Offered} scenes={scenes}");
    }
}
