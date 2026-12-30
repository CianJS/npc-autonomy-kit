using System.Diagnostics;
using Npc.Autonomy;
using Npc.Decision;
using Xunit;

namespace Tests;

public sealed class StrategyTests
{
    [Fact]
    public async Task LoadingDoesNotSpendAModelCallOrTheFirstGamesBudget()
    {
        var model = new Model((_, _) => Task.FromResult<IReadOnlyList<int>?>([]));
        using var advisor = new StrategyAdvisor(model);
        using var npc = new NpcAgent("prepare");
        var tasks = Enumerable.Range(0, 8).Select(_ => StrategyAdvisor.PrepareAsync()).ToArray();
        Assert.All(tasks, task => Assert.Same(tasks[0], task));
        await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(8));
        Assert.False(advisor.IsBusy);
        Assert.Equal(0, model.Calls);
        var first = Ask(advisor, npc)!;
        await first.Ready.WaitAsync(TimeSpan.FromSeconds(8));
        Assert.Equal(StrategyOutcome.NoIdea, first.Outcome);
        Assert.Null(first.SearchFailure);
        Assert.Equal(1, model.Calls);
        Assert.Same(tasks[0], StrategyAdvisor.PrepareAsync());
    }

    private sealed class Model(Func<StrategyProblem, CancellationToken, Task<IReadOnlyList<int>?>> answer) : IStrategyModel
    {
        public int Calls;
        public Task<IReadOnlyList<int>?> ProposeAsync(StrategyProblem problem, CancellationToken token)
        {
            Interlocked.Increment(ref Calls);
            return answer(problem, token);
        }
    }

    private static Model Answers(params int[]? order) => new((_, _) => Task.FromResult<IReadOnlyList<int>?>(order));

    private static readonly Goal Music = new("music", 0) { Aim = new([new("playing")]) };
    private static Opportunity Play(Goal goal) => new("play", "piano", goal, _ => Evaluation.Allow(1, "ok"))
        { Step = new([new("tuned")], [new("playing", 1)]) };
    private static StrategyPrimitive[] Offer() =>
    [
        new("tune", "piano", "피아노 조율", new([new("fork")], [new("tuned", 1, true)])),
        new("sweep", "stage", "무대 청소", new([], [new("dust", -1)])),
        new("play", "piano", "피아노 연주", new([new("tuned")], [new("playing", 1)])),
        new("borrow", "shop", "소리굽쇠 빌리기", new([], [new("fork", 1)]))
    ];
    private static Dictionary<string, int> World() => new() { ["tuned"] = 0, ["fork"] = 0, ["playing"] = 0, ["secret"] = 7 };
    private static string Label(string fact) => fact switch
        { "tuned" => "조율됨", "fork" => "소리굽쇠", "playing" => "연주 중", "dust" => "먼지", _ => throw new InvalidOperationException(fact) };

    private static StrategyRequest? Ask(StrategyAdvisor advisor, NpcAgent npc, Dictionary<string, int>? world = null,
        StrategyPrimitive[]? offer = null, Func<string, string>? label = null, bool spareTime = true) =>
        advisor.TryRequest(npc, npc.Decide([Play(Music)], world ?? World()), "music", offer ?? Offer(), label ?? Label, spareTime);

    private static async Task Until(Func<bool> done)
    {
        var clock = Stopwatch.StartNew();
        while (!done())
        {
            Assert.True(clock.ElapsedMilliseconds < 8000, "Timed out.");
            await Task.Delay(5);
        }
    }

    [Fact]
    public async Task EquallyUsefulToolsAreStableWithinAnNpcAndNotFixedAcrossTheCast()
    {
        using var advisor = new StrategyAdvisor(planWhenDeferred: true, cooldownMilliseconds: 0, restMilliseconds: 0);
        var first = new Dictionary<string, int>();
        for (int i = 0; i < 64; i++)
        {
            using var npc = new NpcAgent("player-" + i);
            string? chosen = null;
            foreach (bool reverse in new[] { false, true })
            {
                var options = Offer();
                var original = options[3];
                options[3] = original with { Id = reverse ? "q" : "b" };
                options[1] = original with { Id = reverse ? "b" : "q", TargetId = "hall", Label = "소리굽쇠 가져오기" };
                if (reverse) Array.Reverse(options);
                var request = Ask(advisor, npc, offer: options, spareTime: false)!;
                await request.Ready.WaitAsync(TimeSpan.FromSeconds(8));
                await Until(() => !advisor.IsBusy);
                Assert.True(request.FromPlanner);
                Assert.Equal(3, request.Steps.Count);
                var label = request.Steps[0].Label;
                if (chosen != null) Assert.Equal(chosen, label);
                chosen = label;
            }
            first[chosen!] = first.GetValueOrDefault(chosen!) + 1;
        }
        Assert.Equal(2, first.Count);
        Assert.All(first.Values, count => Assert.InRange(count, 16, 48));
    }

    private static Task Done(StrategyRequest request) => request.Ready.WaitAsync(TimeSpan.FromSeconds(8));

    private static StrategyInput Current(NpcAgent npc) => new(npc.Decide([Play(Music)], World()), Music.Id, Offer(), Label);

    [Fact]
    public async Task PendingActorsAreCoalescedAndInspectedOnlyOnTheirOwnFrame()
    {
        using var queue = new CpuStrategyQueue(capacity: 2);
        using var one = new NpcAgent("one");
        using var two = new NpcAgent("two");
        using var three = new NpcAgent("three");
        bool missing = false;
        Assert.True(queue.TryEnqueue(one, () => throw new Exception("outdated callback")));
        Assert.True(queue.TryEnqueue(two, () => Current(two) with { Offered = missing ? [Offer()[2]] : Offer() }));
        Assert.True(queue.TryEnqueue(one, () => Current(one)));
        Assert.False(queue.TryEnqueue(three, () => Current(three)));
        Assert.Null(queue.Step(0, spareCpu: false));
        Assert.Equal(2, queue.Waiting);
        var first = queue.Step(1, spareCpu: true)!;
        await Done(first);
        await Until(() => !queue.IsBusy);
        Assert.Equal(("one", StrategyOutcome.Proposed), (first.Problem.NpcId, first.Outcome));
        Assert.Null(queue.Step(1, spareCpu: true));
        missing = true;
        var second = queue.Step(2, spareCpu: true)!;
        await Done(second);
        await Until(() => !queue.IsBusy);
        Assert.Equal("two", second.Problem.NpcId);
        Assert.Equal(StrategySearchFailure.NoRoute, second.SearchFailure);
        Assert.True(queue.TryEnqueue(one, () => Current(one)));
        Assert.Null(queue.Step(3, true)); // 같은 장면의 재계산 제한
        Assert.Equal(0, queue.Waiting);
    }

    [Fact]
    public void QueueIgnoresDeparturesStalePlansAndReentrantCancellation()
    {
        using var npc = new NpcAgent("player");
        using var gone = new NpcAgent("gone");
        using var queue = new CpuStrategyQueue();
        Assert.True(queue.TryEnqueue(npc, () => throw new Exception("cancelled")));
        queue.Cancel(npc);
        Assert.Equal(0, queue.Waiting);
        Assert.True(queue.TryEnqueue(gone, () => throw new Exception("disposed")));
        gone.Dispose();
        Assert.Null(queue.Step(1, true));
        var old = Current(npc);
        Assert.True(queue.TryEnqueue(npc, () => old));
        _ = Current(npc);
        Assert.Null(queue.Step(2, true));
        Assert.True(queue.TryEnqueue(npc, () =>
        {
            Assert.Null(queue.Step(20, true));
            queue.Cancel(npc);
            return Current(npc);
        }));
        Assert.Null(queue.Step(3, true));
        Assert.False(queue.IsBusy);
        Assert.True(queue.TryEnqueue(npc, () => Current(npc) with { FactLabel = id => { queue.Dispose(); return id; } }));
        Assert.Null(queue.Step(4, true));
        Assert.False(queue.TryEnqueue(npc, () => Current(npc)));
    }

    [Theory]
    [InlineData(1, 512)]
    [InlineData(512, 1)]
    public async Task QueueRespectsBothBudgets(int states, int maxStates)
    {
        using var queue = new CpuStrategyQueue(maxStates: states);
        using var npc = new NpcAgent("player");
        var goal = Music with { Aim = Music.Aim! with { MaxStates = maxStates } };
        Assert.True(queue.TryEnqueue(npc, () => new(npc.Decide([Play(goal)], World()), goal.Id, Offer(), Label)));
        var request = queue.Step(0, true)!;
        await Done(request);
        Assert.Equal(StrategySearchFailure.BudgetExhausted, request.SearchFailure);
        Assert.Throws<ArgumentOutOfRangeException>(() => new CpuStrategyQueue(maxStates: 513));
    }

    [Theory]
    [InlineData(1, 8, StrategySearchFailure.BudgetExhausted)]
    [InlineData(64, 2, StrategySearchFailure.BudgetExhausted)]
    [InlineData(64, 3, null)]
    public async Task ExtraSearchReportsItsOwnBudgetSeparatelyFromTheOriginalImpasse(int states, int steps, StrategySearchFailure? failure)
    {
        using var npc = new NpcAgent("player");
        using var advisor = new StrategyAdvisor(planWhenDeferred: true);
        var goal = Music with { Aim = Music.Aim! with { MaxStates = states, MaxSteps = steps } };
        var request = advisor.TryRequest(npc, npc.Decide([Play(goal)], World()), goal.Id, Offer(), Label)!;
        await Done(request);
        Assert.Equal(PlanImpasse.NoRoute, request.Problem.Impasse);
        Assert.Equal(failure, request.SearchFailure);
        Assert.Equal(failure == null ? StrategyOutcome.Proposed : StrategyOutcome.NoIdea, request.Outcome);
    }

    [Fact]
    public async Task SeparatePrerequisitesPreserveCostAndTieOrderWithinASmallerBudget()
    {
        string[] keys = ["red", "orange", "blue", "green"];
        var world = World();
        foreach (var key in keys) world[key] = 0;
        var offered = keys.Select(k => new StrategyPrimitive(k, null, k, new([new(k, 0, 1)], [new(k, 1)])))
            .Append(new("finish", null, "finish", new(keys.Select(k => new FactRange(k, 2)).ToArray(), [new("playing", 1)])))
            .ToArray();
        async Task<StrategyRequest> Search(Aim aim)
        {
            using var npc = new NpcAgent("player");
            using var queue = new CpuStrategyQueue(maxStates: 128);
            var goal = Music with { Aim = aim };
            Assert.True(queue.TryEnqueue(npc, () => new(npc.Decide([Play(goal)], world), goal.Id, offered, k => k)));
            var request = queue.Step(0, true)!;
            await Done(request);
            return request;
        }
        var limit = Music.Aim! with { MaxSteps = 9, MaxStates = 9 };
        var old = await Search(limit with { MaxStates = 128, FocusSearch = false });
        var current = await Search(limit);
        Assert.Equal(9, current.Steps.Count);
        Assert.Equal(old.Steps.Select(s => s.Id), current.Steps.Select(s => s.Id));
        Assert.Equal(StrategySearchFailure.BudgetExhausted, (await Search(limit with { MaxStates = 8 })).SearchFailure);
        Assert.Equal(StrategySearchFailure.BudgetExhausted, (await Search(limit with { FocusSearch = false })).SearchFailure);

        // Reading another condition couples the tasks. The cheap path must still compete with the shortcut.
        offered = [.. offered, new("skip", null, "skip", new([new("blue", 1)], [new("green", 2, true)], 9))];
        var coupled = await Search(limit with { MaxStates = 128 });
        Assert.Equal(old.Steps.Select(s => s.Id), coupled.Steps.Select(s => s.Id));
    }

    [Fact]
    public async Task APathWithAnUnknownSideEffectIsNotReportedAsAnExhaustedSearch()
    {
        using var npc = new NpcAgent("player");
        using var advisor = new StrategyAdvisor(planWhenDeferred: true);
        StrategyPrimitive shortcut = new("start", null, "start", new([], [new("playing", 1, true), new("dust", 1)]));
        var request = Ask(advisor, npc, offer: [shortcut])!;
        await Done(request);
        Assert.Equal(StrategyOutcome.NoIdea, request.Outcome);
        Assert.Equal(StrategySearchFailure.InvalidPath, request.SearchFailure);
        Assert.Empty(request.Steps);
    }

    [Theory]
    [InlineData(null, 1, true)]
    [InlineData(int.MaxValue, 1, true)]
    [InlineData(int.MinValue, -1, true)]
    [InlineData(0, 1, false)]
    public async Task FocusedSearchKeepsPreparationForArithmeticOnASideFact(int? initial, int delta, bool prepare)
    {
        var world = World();
        if (initial.HasValue) world["count"] = initial.Value;
        var goal = Music with { Aim = Music.Aim! with { FocusSearch = true } };
        StrategyPrimitive[] offered = [
            new("prepare", null, "prepare", new([], [new("count", 0, true)])),
            new("start", null, "start", new([], [new("playing", 1, true), new("count", delta)])),
            new("other", null, "other", new([], [new("dust", -1)]))];
        using var npc = new NpcAgent("player");
        using var advisor = new StrategyAdvisor(planWhenDeferred: true);
        var request = advisor.TryRequest(npc, npc.Decide([Play(goal)], world), goal.Id, offered, f => f)!;
        await Done(request);
        Assert.Equal(3, request.Problem.Candidates.Count);
        Assert.Equal(StrategyOutcome.Proposed, request.Outcome);
        Assert.Equal(prepare ? new[] { "prepare", "start" } : new[] { "start" }, request.Steps.Select(p => p.Id));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(0, true)]
    public async Task AFixedGateIsReconsideredOnTheNextSnapshotAndAllProducersCompete(int permit, bool obtainable)
    {
        var world = World();
        world["permit"] = permit;
        var goal = Music with { Aim = Music.Aim! with { FocusSearch = true } };
        var offered = new List<StrategyPrimitive> {
            new("slow", null, "slow", new([], [new("playing", 1, true)], 6)),
            new("fast", null, "fast", new([new("permit")], [new("playing", 1, true)])) };
        if (obtainable) offered.Add(new("ask", null, "ask", new([], [new("permit", 1, true)])));
        using var npc = new NpcAgent("player");
        using var advisor = new StrategyAdvisor(planWhenDeferred: true);
        var request = advisor.TryRequest(npc, npc.Decide([Play(goal)], world), goal.Id, offered, f => f)!;
        await Done(request);
        Assert.Equal(obtainable ? new[] { "ask", "fast" } : new[] { permit == 1 ? "fast" : "slow" }, request.Steps.Select(p => p.Id));
    }

    [Theory]
    [InlineData("reachable")]
    [InlineData("achieved")]
    [InlineData("forbidden")]
    [InlineData("ordered")]
    [InlineData("other goal")]
    [InlineData("later")]
    [InlineData("just achieved")]
    [InlineData("under load")]
    [InlineData("nothing offered")]
    [InlineData("disposed")]
    public void OnlyAGoalFoundBlockedJustNowReachesTheModel(string how)
    {
        var model = Answers(0);
        using var advisor = new StrategyAdvisor(model);
        using var npc = new NpcAgent("a");
        var world = World();
        if (how == "reachable") world["tuned"] = 1;
        if (how == "achieved") world["playing"] = 1;
        var play = Play(Music);
        if (how == "forbidden") play = play with { Evaluate = _ => Evaluation.Block("closed") };
        var plan = npc.Decide([play], world, how == "ordered" ? "play" : null, how == "ordered" ? "player" : null);
        if (how == "later") npc.AdvanceTo(1);
        if (how == "just achieved") world["playing"] = 1;
        if (how == "disposed") npc.Dispose();
        Assert.Null(advisor.TryRequest(npc, plan, how == "other goal" ? "rest" : "music",
            how == "nothing offered" ? [] : Offer(), Label, spareTime: how != "under load"));
        Assert.False(advisor.IsBusy);
        Assert.Equal(0, model.Calls);
    }

    [Theory]
    [InlineData(PlanImpasse.NoRoute)]
    [InlineData(PlanImpasse.BudgetExhausted)]
    public async Task ABlockedGoalGetsAnInertOrderOfTheOfferedPrimitives(PlanImpasse impasse)
    {
        using var npc = new NpcAgent("a");
        // 두 단계가 필요한 목표를 한 단계까지만 찾으면 한도에 걸린다.
        var goal = impasse == PlanImpasse.NoRoute ? Music : Music with { Aim = Music.Aim! with { MaxSteps = 1 } };
        var tune = Play(goal) with { Id = "tune", Step = new([], [new("tuned", 1)]) };
        var plan = npc.Decide(impasse == PlanImpasse.NoRoute ? [Play(goal)] : [Play(goal), tune], World());
        Assert.Equal(impasse, plan.Impasses["music"]);
        using (var none = new StrategyAdvisor()) Assert.Null(none.TryRequest(npc, plan, "music", Offer(), Label));

        // 순서를 섞은 목록에서 번호가 아니라 신원으로 고른다.
        string[] wanted = ["borrow", "tune", "play", "play"];
        var model = new Model((p, _) => Task.FromResult<IReadOnlyList<int>?>(
            wanted.Select(id => p.Primitives.ToList().FindIndex(x => x.Id == id)).ToArray()));
        using var advisor = new StrategyAdvisor(model);
        var before = npc.Execution;
        var request = advisor.TryRequest(npc, plan, "music", Offer(), Label)!;
        await Done(request);
        Assert.Equal((StrategyOutcome.Proposed, impasse), (request.Outcome, request.Problem.Impasse));
        Assert.Equal(["borrow/shop", "tune/piano", "play/piano", "play/piano"], request.Steps.Select(s => s.Id + "/" + s.TargetId));
        Assert.All(request.Steps, s => Assert.Contains(s, request.Problem.Primitives));
        Assert.Same(before, npc.Execution);
        Assert.Equal(1, model.Calls);
    }

    [Fact]
    public async Task TheSnapshotIsCopiedSortedAndHoldsOnlyWhatTheNpcKnowsAboutThisGoal()
    {
        var hold = new TaskCompletionSource<IReadOnlyList<int>?>();
        using var advisor = new StrategyAdvisor(new Model((_, _) => hold.Task));
        using var npc = new NpcAgent("a");
        var (world, offer) = (World(), Offer());
        FactRange[] needs = [new("fork")];
        offer[0] = offer[0] with { Step = new(needs, [new("tuned", 1, true)]) };
        var request = Ask(advisor, npc, world, offer)!;
        var problem = request.Problem;
        world["fork"] = 9;
        needs[0] = new("dust");
        offer[1] = offer[0];

        Assert.Equal(["borrow", "play", "sweep", "tune"], problem.Primitives.Select(p => p.Id));
        Assert.Equal("fork", problem.Primitives[3].Step.Requires[0].Fact);
        Assert.Equal(["fork=0", "playing=0", "tuned=0"], problem.Facts.OrderBy(f => f.Key).Select(f => f.Key + "=" + f.Value));
        Assert.Equal(["dust", "fork", "playing", "tuned"], problem.FactLabels.Keys); // 먼지는 이름만 있고 값은 모른다.
        Assert.Equal(("a", "music", 0L, "playing"), (problem.NpcId, problem.GoalId, problem.Tick, problem.Aim.Done[0].Fact));
        Assert.Throws<NotSupportedException>(() => ((IList<StrategyPrimitive>)problem.Primitives)[0] = offer[0]);
        hold.SetResult(null);
        await Done(request);
    }

    [Theory]
    [InlineData("same identity")]
    [InlineData("too many primitives")]
    [InlineData("too many terms")]
    [InlineData("too many facts")]
    [InlineData("long label")]
    [InlineData("quote")]
    [InlineData("chat token")]
    [InlineData("new line")]
    [InlineData("shared fact label")]
    [InlineData("bad step")]
    [InlineData("wrong npc")]
    public void MalformedOrOversizedInputIsRefusedBeforeTheModel(string how)
    {
        var model = Answers(0);
        using var advisor = new StrategyAdvisor(model);
        using var npc = new NpcAgent("a");
        using var other = new NpcAgent("b");
        StrategyPrimitive Named(string label) => new("x", null, label, new([], []));
        StrategyPrimitive Wide(string id, int facts) => new(id, null, id, new([], [.. Enumerable.Range(0, facts).Select(i => new FactChange(id + i, 1))]));
        StrategyPrimitive[] offer = how switch
        {
            "same identity" => [.. Offer(), Offer()[0] with { Label = "다른 이름" }],
            "too many primitives" => [.. Enumerable.Range(0, StrategyProblem.MaxPrimitives + 1).Select(i => Named("x") with { Id = "x" + i })],
            "too many terms" => [Wide("w", StrategyProblem.MaxTerms + 1)],
            "too many facts" => [Wide("p", 6), Wide("q", 6), Wide("r", 6), Wide("s", 6)],
            "long label" => [Named(new string('가', StrategyProblem.MaxLabelLength + 1))],
            "quote" => [Named("문\" 지시")],
            "chat token" => [Named("<|eot_id|>")],
            "new line" => [Named("문\n답")],
            "bad step" => [Named("문") with { Step = new([new("fork", 3, 1)], []) }],
            _ => Offer()
        };
        Func<string, string> label = how == "shared fact label" ? _ => "같음" : how.StartsWith("too many") ? f => f : Label;
        var plan = (how == "wrong npc" ? other : npc).Decide([Play(Music)], World());
        Assert.Throws<ArgumentException>(() => advisor.TryRequest(npc, plan, "music", offer, label));
        Assert.False(advisor.IsBusy);
        Assert.Equal(0, model.Calls);
    }

    [Theory]
    [InlineData(null, StrategyOutcome.Invalid)]
    [InlineData("", StrategyOutcome.NoIdea)]
    [InlineData("0,1,4", StrategyOutcome.Invalid)]
    [InlineData("0,-1", StrategyOutcome.Invalid)]
    [InlineData("0,0,0,0,0,0,0,0,0,0,0,0", StrategyOutcome.Proposed)]
    [InlineData("0,0,0,0,0,0,0,0,0,0,0,0,0", StrategyOutcome.Invalid)]
    [InlineData("throw", StrategyOutcome.Unavailable)]
    public async Task AnAnswerIsTakenWholeOrNotAtAll(string? answer, StrategyOutcome expected)
    {
        var model = answer == "throw" ? new Model((_, _) => throw new InvalidOperationException())
            : Answers(answer?.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToArray());
        using var advisor = new StrategyAdvisor(model);
        using var npc = new NpcAgent("a");
        var request = Ask(advisor, npc)!;
        await Done(request);
        Assert.Equal((expected, expected == StrategyOutcome.Proposed ? 12 : 0), (request.Outcome, request.Steps.Count));
        await Until(() => !advisor.IsBusy);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AStuckModelNeverBlocksTheGameAndKeepsTheOnlySlot(bool synchronous)
    {
        using var release = new ManualResetEventSlim();
        int running = 0, most = 0;
        var model = new Model(async (_, _) =>
        {
            most = Math.Max(most, Interlocked.Increment(ref running));
            // 취소를 무시한다.
            if (synchronous) release.Wait();
            else while (!release.IsSet) await Task.Delay(5);
            Interlocked.Decrement(ref running);
            return new[] { 0 };
        });
        using var advisor = new StrategyAdvisor(model, timeoutMilliseconds: 150, cooldownMilliseconds: 0, restMilliseconds: 0);
        using var npc = new NpcAgent("a");
        using var other = new NpcAgent("b");
        StrategyRequest first;
        try
        {
            var clock = Stopwatch.StartNew();
            first = Ask(advisor, npc)!;
            Assert.Equal(StrategyOutcome.Pending, first.Outcome);
            for (int i = 0; i < 50; i++) Assert.Null(Ask(advisor, other));
            Assert.True(clock.ElapsedMilliseconds < 1000, $"The game waited {clock.ElapsedMilliseconds}ms.");
            await Done(first);
            Assert.Equal(StrategyOutcome.Timeout, first.Outcome);
            await Task.Delay(50);
            Assert.True(advisor.IsBusy);
            Assert.Null(Ask(advisor, other));
        }
        finally { release.Set(); }
        await Until(() => !advisor.IsBusy);
        Assert.Equal((StrategyOutcome.Timeout, 0), (first.Outcome, first.Steps.Count)); // 늦은 답은 쓰지 않는다.
        var next = Ask(advisor, other)!;
        await Done(next);
        Assert.Equal((StrategyOutcome.Proposed, 2, 1), (next.Outcome, model.Calls, most));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellingReturnsAtOnceEvenWhenTheModelsOwnCallbackIsSlow(bool dispose)
    {
        using var release = new ManualResetEventSlim();
        var started = new TaskCompletionSource();
        int game = Environment.CurrentManagedThreadId, callback = 0;
        var model = new Model(async (_, token) =>
        {
            var stopped = new TaskCompletionSource();
            using var registration = token.Register(() =>
            {
                callback = Environment.CurrentManagedThreadId;
                release.Wait();
                stopped.SetResult();
            });
            started.SetResult();
            await stopped.Task;
            throw new OperationCanceledException(token);
        });
        var advisor = new StrategyAdvisor(model, cooldownMilliseconds: 0, restMilliseconds: 0);
        using var npc = new NpcAgent("a");
        var request = Ask(advisor, npc)!;
        await started.Task.WaitAsync(TimeSpan.FromSeconds(8));
        try
        {
            game = Environment.CurrentManagedThreadId;
            var clock = Stopwatch.StartNew();
            if (dispose) advisor.Dispose();
            else request.Cancel();
            Assert.Equal(StrategyOutcome.Cancelled, request.Outcome);
            Assert.True(clock.ElapsedMilliseconds < 1000);
            // 이 스레드를 놓지 않고 기다려 콜백이 다른 스레드에서 도는 것을 확인한다.
            Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref callback) != 0, 8000));
            Assert.NotEqual(game, callback);
            Assert.True(advisor.IsBusy);
        }
        finally { release.Set(); }
        await Until(() => !advisor.IsBusy);
        Assert.Equal(StrategyOutcome.Cancelled, request.Outcome);
        Assert.Equal(dispose, Ask(advisor, npc) == null);
        advisor.Dispose();
    }

    [Fact]
    public async Task TheSameSceneWaitsButAnotherOwnerOrAChangedSceneDoesNot()
    {
        var model = Answers();
        using var advisor = new StrategyAdvisor(model, cooldownMilliseconds: 600000, restMilliseconds: 0);
        using var npc = new NpcAgent("a");
        using var other = new NpcAgent("b");
        async Task Sent(StrategyRequest? request)
        {
            await Done(request!);
            await Until(() => !advisor.IsBusy);
        }
        await Sent(Ask(advisor, npc));
        npc.AdvanceTo(5);
        // 시각, 넘긴 순서, 목표와 무관한 사실만 달라졌다.
        var world = World();
        world["secret"] = 8;
        Assert.Null(Ask(advisor, npc, world, [.. Offer().Reverse()]));
        await Sent(Ask(advisor, other));
        world["dust"] = 3;
        await Sent(Ask(advisor, npc, world));
        await Sent(Ask(advisor, npc, world, Offer()[1..]));
        Assert.Null(Ask(advisor, npc, world));
        Assert.Equal(4, model.Calls);
    }

    [Fact]
    public async Task EveryRequestIsFollowedByARestAndYieldsToDialogue()
    {
        var model = Answers();
        using var npc = new NpcAgent("a");
        using var other = new NpcAgent("b");
        using (var resting = new StrategyAdvisor(model, cooldownMilliseconds: 0, restMilliseconds: 600000))
        {
            await Done(Ask(resting, npc)!);
            await Until(() => !resting.IsBusy);
            Assert.Null(Ask(resting, other));
        }

        var speech = new Speech();
        var dialogue = new DialogueService(speech, timeoutMilliseconds: 8000);
        using var advisor = new StrategyAdvisor(model, dialogue: dialogue);
        var reply = dialogue.ReplyAsync(new("인사", "반말"), "기본");
        Assert.Null(Ask(advisor, npc));
        speech.Line.SetResult("반가워!");
        Assert.Equal(new DialogueResult("반가워!", DialogueSource.Model), await reply);
        StrategyRequest? request = null;
        await Until(() => (request = Ask(advisor, npc)) != null);
        await Done(request!);
        Assert.Equal(2, model.Calls);
    }

    [Theory]
    [InlineData("decided again")]
    [InlineData("ordered since")]
    [InlineData("invalidated")]
    [InlineData("work cancelled")]
    [InlineData("another host")]
    [InlineData("restored host")]
    [InlineData("invalidated by a label")]
    [InlineData("decided again by a label")]
    public void APlanThatIsForeignOrSupersededInTheSameTickNeverReachesTheModel(string how)
    {
        var model = Answers(0);
        using var advisor = new StrategyAdvisor(model);
        using var npc = new NpcAgent("a");
        var world = World();
        world["fork"] = 42; // 다른 세계의 값이 새어 나가면 안 된다.
        var work = new Opportunity("work", null, new("job", 0), _ => Evaluation.Allow(1, "ok"));
        Opportunity[] options = [Play(Music), work];
        var plan = npc.Pursue(options, _ => true, world).Plan!;
        Assert.Equal(PlanImpasse.NoRoute, plan.Impasses["music"]);
        using var twin = how == "restored host" ? NpcAgent.Restore("g", "a", npc.Capture("g")) : new NpcAgent("a");
        var asked = npc;
        Func<string, string> label = Label;
        switch (how)
        {
            case "decided again": npc.Pursue(options, _ => true, World()); break;
            case "ordered since": npc.Decide(options, World(), "play", "player"); break;
            case "invalidated": npc.Invalidate(); break;
            case "work cancelled": Assert.True(npc.TryCancel(npc.CurrentToken)); break;
            case "invalidated by a label": label = f => { npc.Invalidate(); return Label(f); }; break;
            case "decided again by a label": label = f => { npc.Decide(options, World()); return Label(f); }; break;
            default:
                // 같은 시각에 그 NPC 자신도 막혀 있지만 다른 판단이다.
                Assert.Single(twin.Pursue(options, _ => true, World()).Plan!.Impasses);
                asked = twin;
                break;
        }
        Assert.Equal(plan.Decision.NpcId, asked.Id);
        Assert.Null(advisor.TryRequest(asked, plan, "music", Offer(), label));
        Assert.False(advisor.IsBusy);
        Assert.Equal(0, model.Calls);
    }

    [Fact]
    public async Task EveryPursuitThatReportsAnImpasseCanStillAsk()
    {
        using var advisor = new StrategyAdvisor(Answers(0), cooldownMilliseconds: 0, restMilliseconds: 0);
        using var npc = new NpcAgent("a");
        Opportunity Do(string id, int score) => new(id, null, new(id, 0), _ => Evaluation.Allow(score, "ok"));
        async Task<Plan> Turn(PursuitStep expected, params Opportunity[] options)
        {
            var pursuit = npc.Pursue([Play(Music), .. options], a => a.ActionId != "refused", World());
            Assert.Equal(expected, pursuit.Step);
            var request = advisor.TryRequest(npc, pursuit.Plan!, "music", Offer(), Label);
            Assert.NotNull(request);
            await Done(request);
            await Until(() => !advisor.IsBusy);
            return pursuit.Plan!;
        }
        await Turn(PursuitStep.Idle);
        var started = await Turn(PursuitStep.Started, Do("work", 1));
        await Turn(PursuitStep.Kept, Do("work", 1));
        Assert.Null(advisor.TryRequest(npc, started, "music", Offer(), Label));
        // 급한 일을 시작하지 못해 하던 일로 돌아가면, 그사이의 판단이 아니라 돌려준 판단이 최신이다.
        await Turn(PursuitStep.Resumed, Do("work", 1), Do("refused", 90));
    }

    [Theory]
    [InlineData("cancelled", StrategyOutcome.Cancelled)]
    [InlineData("disposed", StrategyOutcome.Cancelled)]
    [InlineData("late", StrategyOutcome.Timeout)]
    public async Task ARequestThatEndsWhileItsDispatchIsQueuedNeverCallsTheModel(string how, StrategyOutcome expected)
    {
        var model = Answers(0);
        using var advisor = new StrategyAdvisor(model, how == "late" ? 200 : 8000, cooldownMilliseconds: 0, restMilliseconds: 0);
        using var npc = new NpcAgent("a");
        var sent = new TaskCompletionSource<StrategyRequest>(TaskCreationOptions.RunContinuationsAsynchronously);
        int entered = 0;
        // 스레드 풀이 이 문맥의 작업을 막 실행하려는 순간에 불린다. 첫 번째는 요청 전체, 두 번째는 모델을 부를 작업이다.
        var flow = new AsyncLocal<string?>(change =>
        {
            if (!change.ThreadContextChanged || change.CurrentValue == null || Interlocked.Increment(ref entered) != 2) return;
            var request = sent.Task.Result;
            if (how == "cancelled") request.Cancel();
            else if (how == "disposed") advisor.Dispose();
            else request.Ready.Wait(8000);
        });
        flow.Value = "request";
        var made = Ask(advisor, npc)!;
        flow.Value = null;
        sent.SetResult(made);
        await Done(made);
        await Until(() => !advisor.IsBusy);
        Assert.True(Volatile.Read(ref entered) >= 2);
        Assert.Equal((expected, 0), (made.Outcome, model.Calls));
        if (how == "disposed") return;
        var next = Ask(advisor, npc)!;
        await Done(next);
        Assert.Equal((StrategyOutcome.Proposed, 1), (next.Outcome, model.Calls));
    }

    private sealed class Speech : IDialogueModel
    {
        public TaskCompletionSource<string?> Line { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<string?> GenerateAsync(DialoguePrompt prompt, CancellationToken token) => Line.Task;
    }
}
