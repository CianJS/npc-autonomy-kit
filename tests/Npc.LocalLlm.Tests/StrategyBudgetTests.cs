using Npc.Autonomy;
using Npc.Decision;
using Npc.LocalLlm;
using Xunit;

namespace Tests;

public sealed class StrategyBudgetTests
{
    private const double Frame = 1000.0 / 60;

    // 실제로 기다리지 않는다. 부하는 WindowsInferenceLoad처럼 약 0.2초마다 알린다.
    private sealed class Game
    {
        public readonly StrategyBudget Budget;
        public double Now = 100;
        public bool LoadStopped;
        private int _frames;

        public Game(bool cpuOnly = false) => Budget = new(cpuOnly, () => Now);

        public bool Next(double frame = Frame, double cpu = 0.2, double gpu = 0.3, double wait = 0)
        {
            Now += frame / 1000;
            if (!LoadStopped && _frames++ % 12 == 0) Budget.ReportLoad(cpu, gpu);
            Budget.ReportFrame(frame, wait);
            return Budget.HasSpareTime;
        }

        // 여유가 생길 때까지 걸린 초.
        public double Settle()
        {
            double start = Now;
            while (!Next()) Assert.True(Now - start < 5, "Never quiet.");
            return Now - start;
        }
    }

    [Fact]
    public void NothingIsAllowedBeforeASecondOfQuietFrames()
    {
        var game = new Game();
        Assert.False(game.Budget.HasSpareTime);
        game.Budget.ReportLoad(0, 0);
        Assert.False(game.Budget.HasSpareTime);
        Assert.InRange(game.Settle(), 0.99, 1.1);
    }

    [Theory]
    [InlineData(40, 0.2, 0.3, 0)]
    [InlineData(19, 0.2, 0.3, 0)]
    [InlineData(Frame, 0.95, 0.3, 0)]
    [InlineData(Frame, 0.2, 0.8, 0)]
    [InlineData(Frame, 0.2, 0.3, 2)]
    public void BusyFramesOrDevicesCloseItAndQuietOpensItOnce(double frame, double cpu, double gpu, double wait)
    {
        var game = new Game();
        game.Settle();
        for (int i = 0; i < 60; i++) game.Next(frame, cpu, gpu, wait);
        for (int i = 0; i < 300; i++) Assert.False(game.Next(frame, cpu, gpu, wait));
        Assert.InRange(game.Settle(), 1, 2.5);
        for (int i = 0; i < 600; i++) Assert.True(game.Next());
    }

    [Fact]
    public void OneSlowFrameClosesItAtOnce()
    {
        var game = new Game();
        game.Settle();
        Assert.False(game.Next(30));
        Assert.InRange(game.Settle(), 1, 2);
    }

    [Theory]
    [InlineData(0.80, 0.50)]
    [InlineData(0.76, 0.66)]
    public void LoadAroundTheLimitDoesNotFlicker(double high, double low)
    {
        var game = new Game();
        for (int i = 0; i < 1200; i++) Assert.False(game.Next(gpu: i / 12 % 2 == 0 ? high : low));
        Assert.InRange(game.Settle(), 1, 2);
    }

    [Fact]
    public void StaleFramesAreNotHeadroom()
    {
        var game = new Game();
        game.Settle();
        game.Now += 0.3;
        game.Budget.ReportLoad(0.2, 0.3);
        Assert.False(game.Budget.HasSpareTime);
        foreach (double bad in new[] { 0, -1, double.NaN, double.PositiveInfinity }) game.Budget.ReportFrame(bad);
        Assert.False(game.Budget.HasSpareTime);
        Assert.InRange(game.Settle(), 0.99, 1.1);
    }

    [Fact]
    public void StaleLoadIsNotHeadroomUntilFreshOrWithdrawn()
    {
        var game = new Game();
        game.Settle();
        game.LoadStopped = true;
        for (int i = 0; i < 75; i++) game.Next();
        for (int i = 0; i < 300; i++) Assert.False(game.Next());
        game.LoadStopped = false;
        Assert.InRange(game.Settle(), 0.99, 1.3);

        game.LoadStopped = true;
        for (int i = 0; i < 75; i++) game.Next();
        Assert.False(game.Next());
        game.Budget.ReportLoad(-1, -1);
        Assert.InRange(game.Settle(), 0.99, 1.1);
        for (int i = 0; i < 300; i++) Assert.True(game.Next());
    }

    [Fact]
    public void ALoadGapBetweenFramesAlsoRestartsTheQuietPeriod()
    {
        var game = new Game();
        game.Settle();
        game.LoadStopped = true;
        game.Budget.ReportLoad(0.2, 0.3);
        for (int i = 0; i < 60; i++) Assert.True(game.Next(16.5));

        game.Now += Frame / 1000; // The sensor recovers just after its sample expires, before the next frame.
        Assert.False(game.Budget.HasSpareTime);
        game.Budget.ReportLoad(0.2, 0.3);
        game.Budget.ReportFrame(Frame);
        Assert.False(game.Budget.HasSpareTime);
        game.LoadStopped = false;
        Assert.InRange(game.Settle(), 0.99, 1.1);
    }

    [Fact]
    public void FramesAloneAreEnoughWithoutASensor()
    {
        var game = new Game { LoadStopped = true };
        Assert.InRange(game.Settle(), 0.99, 1.1);
        Assert.False(game.Next(30));
    }

    [Fact]
    public void ACpuOnlyServerIgnoresTheGpuButNotTheCpu()
    {
        var game = new Game(cpuOnly: true);
        game.Settle();
        for (int i = 0; i < 120; i++) Assert.True(game.Next(gpu: 1, wait: 10));
        for (int i = 0; i < 12; i++) game.Next(cpu: 0.95);
        Assert.False(game.Next(cpu: 0.95));
    }

    private sealed class Model : IStrategyModel
    {
        public int Calls;
        public Task<IReadOnlyList<int>?> ProposeAsync(StrategyProblem problem, CancellationToken token)
        {
            Interlocked.Increment(ref Calls);
            return Task.FromResult<IReadOnlyList<int>?>([0]);
        }
    }

    [Fact]
    public async Task ABusyGameNeverCallsTheModelOrAllocatesAndAQuietOneAsksOnce()
    {
        var game = new Game();
        var model = new Model();
        using var advisor = new StrategyAdvisor(model);
        using var npc = new NpcAgent("a");
        var goal = new Goal("open", 0) { Aim = new([new("opened")]) };
        var pry = new PlanStep([new("bar")], [new("opened", 1)]);
        StrategyPrimitive[] offer = [new("pry", null, "문 비틀기", pry), new("take", null, "지렛대 들기", new([], [new("bar", 1)]))];
        var plan = npc.Decide([new Opportunity("pry", null, goal, _ => Evaluation.Allow(1, "ok")) { Step = pry }],
            new Dictionary<string, int> { ["bar"] = 0, ["opened"] = 0 });
        Func<string, string> label = f => f;
        StrategyRequest? Ask() => advisor.TryRequest(npc, plan, "open", offer, label, game.Budget.HasSpareTime);

        for (int i = 0; i < 60; i++) game.Next(gpu: 0.95); // 준비 실행. 이 뒤로는 할당이 없어야 한다.
        Assert.Null(Ask());
        long before = GC.GetAllocatedBytesForCurrentThread();
        int sent = 0;
        for (int i = 0; i < 600; i++)
        {
            // 문서의 순서대로 여유를 먼저 본다. TryRequest는 spareTime이 false여도 작은 객체를 만든다.
            if (game.Next(gpu: 0.95) && Ask() != null) sent++;
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal((0, 0, 0L), (sent, model.Calls, allocated));
        // 먼저 보지 않고 매번 불러도 모델에는 가지 않는다.
        for (int i = 0; i < 600; i++)
        {
            game.Next(gpu: 0.95);
            Assert.Null(Ask());
        }
        Assert.Equal(0, model.Calls);

        game.Settle();
        var request = Ask();
        Assert.NotNull(request);
        await request.Ready.WaitAsync(TimeSpan.FromSeconds(8));
        Assert.Equal(StrategyOutcome.Proposed, request.Outcome);
        // 같은 장면은 여유가 있어도 다시 묻지 않는다.
        for (int i = 0; i < 300; i++)
        {
            Assert.True(game.Next());
            Assert.Null(Ask());
        }
        Assert.Equal(1, model.Calls);
    }
}
