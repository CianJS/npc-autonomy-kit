using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Npc.Autonomy;
using Npc.LocalLlm;
using Xunit;

namespace Tests;

public sealed class AdaptiveLlamaCppTests
{
    [Theory]
    [InlineData(0, 18084)]
    [InlineData(65536, 18084)]
    [InlineData(18083, 0)]
    [InlineData(18083, 65536)]
    [InlineData(18083, 18083)]
    public void RejectsIllegalOrSharedPorts(int gpuPort, int reliefPort) =>
        Assert.ThrowsAny<ArgumentException>(() => new AdaptiveLlamaCppModel(gpuPort, reliefPort));

    [Fact]
    public void UsesReliefUntilFreshLoadStaysLowAndAgainWhenItGoesStale()
    {
        using var rig = new Rig();
        Assert.Equal(0, rig.Model.LastDecision.Number);
        Assert.Equal(LlamaRoute.Relief, rig.Model.Select());
        Assert.Null(rig.Model.LastDecision.Gpu);
        Assert.Null(rig.Model.LastDecision.SampleAge);

        rig.Hold(0.3, 0.2, 0.5);
        Assert.Equal(LlamaRoute.Relief, rig.Model.Select());
        rig.Hold(0.3, 0.2, 0.25);
        Assert.Equal(LlamaRoute.Gpu, rig.Model.Select());

        rig.Now += 1;
        Assert.Equal(LlamaRoute.Gpu, rig.Model.Select());
        rig.Now += 0.25;
        Assert.Equal(LlamaRoute.Relief, rig.Model.Select());
        var last = rig.Model.LastDecision;
        Assert.Equal(5, last.Number);
        Assert.Equal(0.3, last.Cpu);
        Assert.Equal(0.2, last.Gpu);
        Assert.Equal(TimeSpan.FromSeconds(1.25), last.SampleAge);

        // 끊겼던 센서의 첫 표본만으로는 돌아가지 않는다.
        rig.Hold(0.3, 0.2, 0.5);
        Assert.Equal(LlamaRoute.Relief, rig.Model.Select());
        rig.Hold(0.3, 0.2, 0.25);
        Assert.Equal(LlamaRoute.Gpu, rig.Model.Select());
    }

    [Fact]
    public void FirstTurnAfterABusyWarmupUsesTheGpuOnceLightLoadHeldForFourIntervals()
    {
        using var rig = new Rig();
        rig.Hold(0.5, 0.9, 1.25);
        // 0.2초에 가장 가까운 2진 간격. 표본 네 개로는 모자라고 다섯 개째에 0.75초가 찬다.
        rig.Hold(0.047, 0.099, 0.5625, step: 0.1875);
        Assert.Equal(LlamaRoute.Relief, rig.Model.Select());
        rig.Hold(0.047, 0.099, 0.1875, step: 0.1875);
        Assert.Equal(LlamaRoute.Gpu, rig.Model.Select());
    }

    // 8회 렌더링에서 관찰한 범위(0.70..0.776)의 값이다. 표본별 시각과 순서는 저장소에 없어 0.25초 간격으로 되풀이한다.
    [Theory]
    [InlineData(0.026)]
    [InlineData(0.176)]
    [InlineData(0.50)]
    [InlineData(0.599)]
    public void ObservedModerateGpuReturnsToTheGpuAndStaysWhileTheCpuHasRoom(double cpu)
    {
        using var rig = new Rig();
        var observed = new[] { 0.70, 0.703, 0.73, 0.743, 0.776 };
        for (int round = 0; round < 2; round++)
        {
            rig.Model.ReportLoad(0.2, 0.95);
            Assert.Equal(LlamaRoute.Relief, rig.Model.Select());
            for (int i = 0; i < 120; i++)
            {
                rig.Model.ReportLoad(cpu, observed[i % observed.Length]);
                Assert.Equal(i * 0.25 >= 0.75 ? LlamaRoute.Gpu : LlamaRoute.Relief, rig.Model.Select());
                rig.Now += 0.25;
            }
        }
    }

    // 9회 렌더링처럼 GPU가 계속 높은 상황을 본뜬 값이며 실측 기록이 아니다. 0.75초보다 짧게 내려가는 표본도 섞는다.
    [Theory]
    [InlineData(0.026)]
    [InlineData(0.176)]
    [InlineData(0.499)]
    public void SustainedHighGpuMovesToReliefOnceAndStays(double cpu)
    {
        using var rig = new Rig();
        rig.Model.ReportLoad(0.6, 0.2);
        rig.Hold(cpu, 0.80, 0.25);
        Assert.Equal(LlamaRoute.Gpu, rig.Model.Select());
        rig.Hold(cpu, 0.82, 0.25);
        Assert.Equal(LlamaRoute.Relief, rig.Model.Select());
        var high = new[] { 0.86, 0.79, 0.81, 0.77, 0.84, 0.78 };
        for (int i = 0; i < 120; i++)
        {
            rig.Hold(cpu, high[i % high.Length], 0.25);
            Assert.Equal(LlamaRoute.Relief, rig.Model.Select());
        }
    }

    [Theory]
    [InlineData(1.000, 0.735)] // 4K에서 Relief의 답이 늦었던 다섯 표본.
    [InlineData(0.997, 0.734)]
    [InlineData(0.740, 0.748)]
    [InlineData(0.788, 0.738)]
    [InlineData(0.910, 0.742)]
    [InlineData(0.60, 0.20)]
    [InlineData(0.60, 0.779)]
    [InlineData(0.90, 0.78)] // GPU가 0.78 이상이면 CPU가 0.90부터여야 바로 옮긴다.
    [InlineData(0.90, 1.00)]
    [InlineData(0.981, 0.78)]
    [InlineData(0.981, 0.81)]
    [InlineData(1.00, 1.00)]
    public void BusyCpuLeavesReliefOnTheFirstSampleEvenWhenTheGpuIsFull(double cpu, double gpu)
    {
        using var rig = new Rig();
        rig.Model.ReportLoad(0.2, 0.95);
        Assert.Equal(LlamaRoute.Relief, rig.Model.Select());
        rig.Now += 0.25;
        rig.Model.ReportLoad(cpu, gpu);
        Assert.Equal(LlamaRoute.Gpu, rig.Model.Select());
        rig.Hold(cpu, gpu, 10);
        Assert.Equal(LlamaRoute.Gpu, rig.Model.Select());
    }

    // 0.705/0.806은 4K 실측에서 GPU 서버를 고르고 프레임이 밀린 요청의 부하 값이다. 그 앞 표본의 수와 이력은 모른다.
    // 표본 하나짜리 펄스는 이 테스트가 만든 상황이며, 실측에서 확인한 전환 원인이 아니다.
    [Theory]
    [InlineData(0.705, 0.806)]
    [InlineData(0.60, 0.78)]
    [InlineData(0.60, 1.00)]
    [InlineData(0.89999, 0.78)]
    [InlineData(0.89999, 1.00)]
    public void BusyCpuPulsesWhileTheGpuIsHighStayOnRelief(double cpu, double gpu)
    {
        using var rig = new Rig();
        for (int i = 0; i < 40; i++)
        {
            rig.Model.ReportLoad(0.3, 0.84);
            Assert.Equal(LlamaRoute.Relief, rig.Model.Select());
            rig.Now += 0.25;
            rig.Model.ReportLoad(cpu, gpu);
            Assert.Equal(LlamaRoute.Relief, rig.Model.Select());
            rig.Now += 0.25;
        }
    }

    [Theory]
    [InlineData(0.3, 0.5, 0.7, 0.85)]
    [InlineData(0.7, 0.85, 0.3, 0.5)]
    public void LowGpuAndBusyCpuShareOneContinuousWait(double cpuA, double gpuA, double cpuB, double gpuB)
    {
        using var rig = new Rig();
        for (int i = 0; i < 4; i++)
        {
            if (i % 2 == 0) rig.Model.ReportLoad(cpuA, gpuA);
            else rig.Model.ReportLoad(cpuB, gpuB);
            Assert.Equal(i == 3 ? LlamaRoute.Gpu : LlamaRoute.Relief, rig.Model.Select());
            rig.Now += 0.25;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InterruptedLoadRestartsTheBusyCpuWait(bool invalid)
    {
        using var rig = new Rig();
        rig.Hold(0.7, 0.85, 0.5);
        if (invalid) rig.Model.ReportLoad(double.NaN, 0.85);
        else rig.Now += 1.25;
        rig.Hold(0.7, 0.85, 0.5);
        Assert.Equal(LlamaRoute.Relief, rig.Model.Select());
        rig.Hold(0.7, 0.85, 0.25);
        Assert.Equal(LlamaRoute.Gpu, rig.Model.Select());
    }

    [Fact]
    public void BusyCpuSkipsTheRecoveryAfterStaleAndInvalidLoad()
    {
        using var rig = new Rig();
        rig.Model.ReportLoad(1, 0.95);
        Assert.Equal(LlamaRoute.Gpu, rig.Model.Select());

        rig.Now += 1.25;
        Assert.Equal(LlamaRoute.Relief, rig.Model.Select());
        rig.Model.ReportLoad(0.59, 0.735); // CPU가 0.60 미만이면 끊긴 뒤의 첫 표본만으로는 돌아가지 않는다.
        Assert.Equal(LlamaRoute.Relief, rig.Model.Select());
        rig.Model.ReportLoad(0.6, 0.95); // GPU가 높으면 0.60도 첫 표본만으로는 부족하다.
        Assert.Equal(LlamaRoute.Relief, rig.Model.Select());
        rig.Model.ReportLoad(0.9, 0.95);
        Assert.Equal(LlamaRoute.Gpu, rig.Model.Select());

        rig.Model.ReportLoad(double.NaN, 0.735);
        Assert.Equal(LlamaRoute.Relief, rig.Model.Select());
        rig.Model.ReportLoad(1, 1);
        Assert.Equal(LlamaRoute.Gpu, rig.Model.Select());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InterruptedLoadDiscardsThePendingTransitionInEitherDirection(bool invalid)
    {
        using var rig = new Rig();
        rig.Hold(0.2, 0.2, 0.5);
        Interrupt();
        RecoverFromTheStart();

        rig.Hold(0.2, 0.85, 0.25);
        Assert.Equal(LlamaRoute.Gpu, rig.Model.Select());
        Interrupt();
        RecoverFromTheStart();

        // 끊기기 전에 GPU 서버를 썼더라도 시작할 때와 같다. 0.40초를 채우지 않아도 Relief에 남는다.
        Interrupt();
        rig.Model.ReportLoad(0.2, 0.85);
        Assert.Equal(LlamaRoute.Relief, rig.Model.Select());

        void Interrupt()
        {
            if (invalid) rig.Model.ReportLoad(double.NaN, 0.2);
            else rig.Now += 1.25;
            Assert.Equal(LlamaRoute.Relief, rig.Model.Select());
        }

        void RecoverFromTheStart()
        {
            rig.Hold(0.2, 0.2, 0.5);
            Assert.Equal(LlamaRoute.Relief, rig.Model.Select());
            rig.Hold(0.2, 0.2, 0.25);
            Assert.Equal(LlamaRoute.Gpu, rig.Model.Select());
        }
    }

    [Fact]
    public void ReportsExactlyOneSecondApartKeepThePendingTransition()
    {
        using var rig = new Rig();
        rig.Hold(0.2, 0.2, 1, step: 1);
        Assert.Equal(LlamaRoute.Gpu, rig.Model.Select());
        rig.Hold(0.2, 0.85, 1, step: 1);
        Assert.Equal(LlamaRoute.Relief, rig.Model.Select());
    }

    [Fact]
    public void AnImmediateMoveDoesNotLeaveAnOldClockBehind()
    {
        using var rig = new Rig();
        rig.Hold(0.2, 0.7, 0.5);
        Assert.Equal(LlamaRoute.Relief, rig.Model.Select());
        rig.Model.ReportLoad(0.6, 0.7);
        Assert.Equal(LlamaRoute.Gpu, rig.Model.Select());
        rig.Hold(0.2, 0.85, 0.25); // 앞선 회복 시간 0.5초가 남았다면 여기서 Relief로 간다.
        Assert.Equal(LlamaRoute.Gpu, rig.Model.Select());

        rig.Model.ReportLoad(0.6, 0.85); // 바쁜 CPU는 Relief로 가려던 시간도 버린다.
        rig.Hold(0.2, 0.85, 0.25);
        Assert.Equal(LlamaRoute.Gpu, rig.Model.Select());

        rig.Model.ReportLoad(0.2, 0.95);
        Assert.Equal(LlamaRoute.Relief, rig.Model.Select());
        rig.Hold(0.2, 0.7, 0.5); // 앞선 0.25초가 남았다면 여기서 GPU로 돌아간다.
        Assert.Equal(LlamaRoute.Relief, rig.Model.Select());
        rig.Hold(0.2, 0.7, 0.25);
        Assert.Equal(LlamaRoute.Gpu, rig.Model.Select());
    }

    [Theory]
    [InlineData(double.NaN, 0.2)]
    [InlineData(0.2, double.NaN)]
    [InlineData(double.PositiveInfinity, 0.2)]
    [InlineData(0.2, double.NegativeInfinity)]
    [InlineData(-0.01, 0.2)]
    [InlineData(0.2, 1.01)]
    public void InvalidLoadFallsBackToReliefUntilValidLoadStaysLow(double cpu, double gpu)
    {
        using var rig = new Rig();
        rig.Hold(0.2, 0.2, 0.75);
        Assert.Equal(LlamaRoute.Gpu, rig.Model.Select());
        rig.Model.ReportLoad(cpu, gpu);
        Assert.Equal(LlamaRoute.Relief, rig.Model.Select());
        Assert.Null(rig.Model.LastDecision.Cpu);
        rig.Model.ReportLoad(0.2, 0.2);
        Assert.Equal(LlamaRoute.Relief, rig.Model.Select());
        rig.Hold(0.2, 0.2, 0.75);
        Assert.Equal(LlamaRoute.Gpu, rig.Model.Select());
    }

    [Theory]
    [InlineData(LlamaRoute.Gpu, 0.499, 0.799, LlamaRoute.Gpu, LlamaRoute.Gpu)]
    [InlineData(LlamaRoute.Gpu, 0.499, 0.80, LlamaRoute.Gpu, LlamaRoute.Relief)]
    [InlineData(LlamaRoute.Gpu, 0.499, 0.899, LlamaRoute.Gpu, LlamaRoute.Relief)]
    [InlineData(LlamaRoute.Gpu, 0.499, 0.90, LlamaRoute.Relief, LlamaRoute.Relief)]
    [InlineData(LlamaRoute.Gpu, 0.50, 0.80, LlamaRoute.Gpu, LlamaRoute.Gpu)]
    [InlineData(LlamaRoute.Gpu, 0.50, 0.90, LlamaRoute.Gpu, LlamaRoute.Gpu)]
    [InlineData(LlamaRoute.Gpu, 0.599, 1.00, LlamaRoute.Gpu, LlamaRoute.Gpu)]
    [InlineData(LlamaRoute.Gpu, 0.60, 1.00, LlamaRoute.Gpu, LlamaRoute.Gpu)]
    [InlineData(LlamaRoute.Relief, 0.499, 0.779, LlamaRoute.Relief, LlamaRoute.Gpu)]
    [InlineData(LlamaRoute.Relief, 0.499, 0.78, LlamaRoute.Relief, LlamaRoute.Relief)]
    [InlineData(LlamaRoute.Relief, 0.599, 0.779, LlamaRoute.Relief, LlamaRoute.Gpu)]
    [InlineData(LlamaRoute.Relief, 0.599, 0.78, LlamaRoute.Relief, LlamaRoute.Relief)]
    [InlineData(LlamaRoute.Relief, 0.599, 1.00, LlamaRoute.Relief, LlamaRoute.Relief)]
    [InlineData(LlamaRoute.Relief, 0.60, 0.779, LlamaRoute.Gpu, LlamaRoute.Gpu)]
    [InlineData(LlamaRoute.Relief, 0.60, 0.78, LlamaRoute.Relief, LlamaRoute.Gpu)]
    [InlineData(LlamaRoute.Relief, 0.60, 0.80, LlamaRoute.Relief, LlamaRoute.Gpu)]
    [InlineData(LlamaRoute.Relief, 0.60, 0.90, LlamaRoute.Relief, LlamaRoute.Gpu)]
    [InlineData(LlamaRoute.Relief, 0.89999, 1.00, LlamaRoute.Relief, LlamaRoute.Gpu)]
    [InlineData(LlamaRoute.Relief, 0.90, 1.00, LlamaRoute.Gpu, LlamaRoute.Gpu)]
    public void LimitsDecideTheFirstSampleAndTheSustainedLoad(LlamaRoute from, double cpu, double gpu,
        LlamaRoute first, LlamaRoute sustained)
    {
        using var rig = new Rig();
        rig.StartOn(from);
        rig.Model.ReportLoad(cpu, gpu);
        Assert.Equal(first, rig.Model.Select());
        rig.Hold(cpu, gpu, 10);
        Assert.Equal(sustained, rig.Model.Select());
    }

    [Theory]
    [InlineData(LlamaRoute.Gpu, 0.2, 0.80, 0.40, 1)]
    [InlineData(LlamaRoute.Gpu, 0.2, 0.80, 0.40, 400)]
    [InlineData(LlamaRoute.Relief, 0.2, 0.779, 0.75, 1)]
    [InlineData(LlamaRoute.Relief, 0.2, 0.779, 0.75, 400)]
    [InlineData(LlamaRoute.Relief, 0.60, 0.78, 0.75, 1)]
    [InlineData(LlamaRoute.Relief, 0.60, 0.78, 0.75, 400)]
    [InlineData(LlamaRoute.Relief, 0.89999, 1.00, 0.75, 1)]
    [InlineData(LlamaRoute.Relief, 0.89999, 1.00, 0.75, 400)]
    public void TransitionsWaitForTheExactElapsedTimeHoweverOftenLoadIsReported(LlamaRoute from, double cpu,
        double gpu, double seconds, int reports)
    {
        using var rig = new Rig { Now = 0 }; // 0에서 시작해야 0.40초도 반올림 없이 잰다.
        rig.StartOn(from);
        for (int i = 0; i < reports; i++)
        {
            rig.Now = seconds * i / reports;
            rig.Model.ReportLoad(cpu, gpu);
            Assert.Equal(from, rig.Model.Select());
        }
        rig.Now = Math.BitDecrement(seconds);
        rig.Model.ReportLoad(cpu, gpu);
        Assert.Equal(from, rig.Model.Select());
        rig.Now = seconds;
        rig.Model.ReportLoad(cpu, gpu);
        Assert.NotEqual(from, rig.Model.Select());
    }

    [Fact]
    public void SpikesAndNoiseAroundTheLimitsDoNotFlap()
    {
        using var rig = new Rig();
        rig.StartOn(LlamaRoute.Gpu);
        Stays(LlamaRoute.Gpu, (0.2, 0.899), (0.2, 0.3));
        Stays(LlamaRoute.Gpu, (0.2, 0.80), (0.2, 0.79));
        Stays(LlamaRoute.Gpu, (0.49, 0.85), (0.50, 0.95));
        Stays(LlamaRoute.Gpu, (0.60, 0.95), (0.59, 0.95));

        rig.StartOn(LlamaRoute.Relief);
        Stays(LlamaRoute.Relief, (0.2, 0.77), (0.2, 0.78));
        Stays(LlamaRoute.Relief, (0.2, 0.90), (0.2, 0.89));
        Stays(LlamaRoute.Relief, (0.2, 0.3), (0.2, 0.80));
        Stays(LlamaRoute.Relief, (0.59, 0.77), (0.49, 0.95));

        void Stays(LlamaRoute route, params (double Cpu, double Gpu)[] samples)
        {
            for (int i = 0; i < 40; i++)
            {
                var (cpu, gpu) = samples[i % samples.Length];
                rig.Hold(cpu, gpu, 0.25);
                Assert.Equal(route, rig.Model.Select());
            }
        }
    }

    [Fact]
    public void ParallelReportsNeverMixTwoSamplesInOneDecision()
    {
        using var rig = new Rig();
        rig.Model.ReportLoad(0, 0);
        Parallel.For(0, 10000, i =>
        {
            double load = i % 100 / 100.0;
            rig.Model.ReportLoad(load, load);
            rig.Model.Select();
            var seen = rig.Model.LastDecision;
            Assert.Equal(seen.Cpu, seen.Gpu);
        });
        Assert.Equal(10000, rig.Model.LastDecision.Number);
    }

    [Fact]
    public async Task EachTransitionSendsTheSamePayloadOnceToTheChosenLoopbackPort()
    {
        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        using var plainServer = Listen(out int plainPort);
        using var plain = new LlamaCppModel(plainPort);
        var expected = await Talk(new DialogueService(plain), plainServer, guard.Token);

        using var gpu = Listen(out int gpuPort);
        using var relief = Listen(out int reliefPort);
        using var rig = new Rig(gpuPort, reliefPort);
        var service = new DialogueService(rig.Model);

        Assert.Equal(expected, await Talk(service, relief, guard.Token));
        Check(1, LlamaRoute.Relief);
        rig.Hold(0.3, 0.2, 0.75);
        Assert.Equal(expected, await Talk(service, gpu, guard.Token));
        Check(2, LlamaRoute.Gpu);
        Assert.Equal(0.2, rig.Model.LastDecision.Gpu);
        rig.Model.ReportLoad(0.2, 0.73);
        Assert.Equal(expected, await Talk(service, gpu, guard.Token));
        Check(3, LlamaRoute.Gpu);
        Assert.Equal(0.73, rig.Model.LastDecision.Gpu);
        rig.Hold(0.2, 0.85, 0.5);
        Assert.Equal(expected, await Talk(service, relief, guard.Token));
        Check(4, LlamaRoute.Relief);
        rig.Model.ReportLoad(1, 0.95);
        Assert.Equal(expected, await Talk(service, gpu, guard.Token));
        Check(5, LlamaRoute.Gpu);
        rig.Model.ReportLoad(0.2, 0.95);
        Assert.Equal(expected, await Talk(service, relief, guard.Token));
        Check(6, LlamaRoute.Relief);
        rig.Hold(0.2, 0.73, 0.75);
        Assert.Equal(expected, await Talk(service, gpu, guard.Token));
        Check(7, LlamaRoute.Gpu);

        void Check(long number, LlamaRoute route)
        {
            Assert.Equal(number, rig.Model.LastDecision.Number);
            Assert.Equal(route, rig.Model.LastDecision.Route);
            Assert.False(rig.Model.LastDecision.AvoidedFailure);
            Assert.False(gpu.Pending());
            Assert.False(relief.Pending());
        }
    }

    [Fact]
    public async Task CancelledRequestDrainsOnItsOwnLaneBeforeTheOtherLaneIsUsed()
    {
        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        using var gpu = Listen(out int gpuPort);
        using var relief = Listen(out int reliefPort);
        using var rig = new Rig(gpuPort, reliefPort);
        using var cancel = new CancellationTokenSource();
        var service = new DialogueService(rig.Model, timeoutMilliseconds: 8000);
        var prompt = new DialoguePrompt("인사", "반말", "고마워!", "반가워.");

        rig.Hold(0.2, 0.2, 1.5);
        var first = service.ReplyAsync(prompt, "기본", cancel.Token);
        using (var client = await gpu.AcceptTcpClientAsync(guard.Token))
        using (var stream = client.GetStream())
        {
            await ReadRequest(stream, guard.Token);
            cancel.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.WaitAsync(guard.Token));
            rig.Model.ReportLoad(0.2, 0.95);
            await Task.Delay(100, guard.Token); // 취소가 연결을 끊는다면 이 사이에 슬롯이 풀린다.
            Assert.Equal(new DialogueResult("기본", DialogueSource.Busy), await service.ReplyAsync(prompt, "기본"));
            Assert.Equal(1, rig.Model.LastDecision.Number);
            Assert.False(relief.Pending());
            await Respond(stream, new { content = "A", stop_type = "eos", truncated = false }, guard.Token);
        }

        Task<DialogueResult> next;
        while (true)
        {
            next = service.ReplyAsync(prompt, "기본");
            if (!next.IsCompleted || (await next).Source != DialogueSource.Busy) break;
            await Task.Delay(5, guard.Token);
        }
        await Serve(relief, new { content = "B", stop_type = "eos", truncated = false }, guard.Token);
        Assert.Equal(new DialogueResult("반가워.", DialogueSource.Model), await next.WaitAsync(guard.Token));
        Assert.Equal(2, rig.Model.LastDecision.Number);
        Assert.False(rig.Model.LastDecision.AvoidedFailure); // 취소는 서버 실패가 아니다.
        Assert.False(gpu.Pending());
    }

    [Fact]
    public async Task SaturationMovesOnlyTheNextRequestAndStillAvoidsAFailedGpu()
    {
        var prompt = new DialoguePrompt("인사", "반말", "고마워!", "반가워.");
        var answer = new { content = "B", stop_type = "eos", truncated = false };
        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        using var gpu = Listen(out int gpuPort);
        using var relief = Listen(out int reliefPort);
        using var rig = new Rig(gpuPort, reliefPort);

        rig.Model.ReportLoad(0.2, 0.735);
        var first = rig.Model.GenerateAsync(prompt, CancellationToken.None);
        using (var client = await relief.AcceptTcpClientAsync(guard.Token))
        using (var stream = client.GetStream())
        {
            await ReadRequest(stream, guard.Token);
            rig.Model.ReportLoad(1, 0.735);
            Assert.Equal(LlamaRoute.Relief, rig.Model.LastDecision.Route);
            Assert.Equal(0.2, rig.Model.LastDecision.Cpu);
            await Respond(stream, answer, guard.Token);
            Assert.Equal("반가워.", await first.WaitAsync(guard.Token));
        }
        Assert.Equal(1, rig.Model.LastDecision.Number);
        Assert.False(gpu.Pending());

        var second = rig.Model.GenerateAsync(prompt, CancellationToken.None);
        await Serve(gpu, new { }, guard.Token, "503 Service Unavailable");
        await Assert.ThrowsAsync<HttpRequestException>(() => second.WaitAsync(guard.Token));
        Assert.Equal(2, rig.Model.LastDecision.Number);
        Assert.False(relief.Pending()); // 실패한 요청을 다른 서버로 다시 보내지 않는다.

        rig.Model.ReportLoad(1, 0.735);
        Assert.Equal(LlamaRoute.Relief, rig.Model.Select());
        Assert.True(rig.Model.LastDecision.AvoidedFailure);
        rig.Now += 5;
        rig.Model.ReportLoad(1, 0.735);
        Assert.Equal(LlamaRoute.Gpu, rig.Model.Select());
        Assert.False(rig.Model.LastDecision.AvoidedFailure);
    }

    [Fact]
    public async Task AlreadyCancelledRequestIsNotDispatched()
    {
        using var rig = new Rig();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            rig.Model.GenerateAsync(new("인사", "반말"), new CancellationToken(true)));
        Assert.Equal(0, rig.Model.LastDecision.Number);
    }

    [Fact]
    public async Task FailedLaneRestsWithoutARetryEvenWhileTheGpuIsCritical()
    {
        var prompt = new DialoguePrompt("인사", "반말", "고마워!", "반가워.");
        var answer = new { content = "B", stop_type = "eos", truncated = false };
        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        using var gpu = Listen(out int gpuPort);
        using var relief = Listen(out int reliefPort);
        using var rig = new Rig(gpuPort, reliefPort);

        await Fail(relief);
        Check(1, LlamaRoute.Relief, avoided: false);
        Assert.Equal(LlamaRoute.Gpu, rig.Model.Select()); // 부하 표본이 없어도 피한다.
        Check(2, LlamaRoute.Gpu, avoided: true);

        rig.Model.ReportLoad(0.2, 0.95);
        await Succeed(gpu);
        Check(3, LlamaRoute.Gpu, avoided: true);
        Assert.Equal(0.95, rig.Model.LastDecision.Gpu);

        rig.Now += 4.75;
        rig.Model.ReportLoad(0.2, 0.95);
        Assert.Equal(LlamaRoute.Gpu, rig.Model.Select());
        rig.Now += 0.25;
        await Succeed(relief);
        Check(5, LlamaRoute.Relief, avoided: false);

        // 두 서버가 모두 쉬는 중이면 부하로 고른 서버를 쓴다.
        await Fail(relief);
        await Fail(gpu);
        Check(7, LlamaRoute.Gpu, avoided: true);
        Assert.Equal(LlamaRoute.Relief, rig.Model.Select());
        Assert.False(rig.Model.LastDecision.AvoidedFailure);

        async Task Fail(TcpListener lane)
        {
            var turn = rig.Model.GenerateAsync(prompt, CancellationToken.None);
            await Serve(lane, new { }, guard.Token, "503 Service Unavailable");
            await Assert.ThrowsAsync<HttpRequestException>(() => turn.WaitAsync(guard.Token));
        }

        async Task Succeed(TcpListener lane)
        {
            var turn = rig.Model.GenerateAsync(prompt, CancellationToken.None);
            await Serve(lane, answer, guard.Token);
            Assert.Equal("반가워.", await turn.WaitAsync(guard.Token));
        }

        void Check(long number, LlamaRoute route, bool avoided)
        {
            Assert.Equal(number, rig.Model.LastDecision.Number);
            Assert.Equal(route, rig.Model.LastDecision.Route);
            Assert.Equal(avoided, rig.Model.LastDecision.AvoidedFailure);
            Assert.False(gpu.Pending());
            Assert.False(relief.Pending());
        }
    }

    // The clock only moves when a test moves it. Steps are binary fractions, so sums stay exact.
    private sealed class Rig : IDisposable
    {
        public double Now = 100;
        public AdaptiveLlamaCppModel Model { get; }

        public Rig(int gpuPort = 18083, int reliefPort = 18084) =>
            Model = new AdaptiveLlamaCppModel(gpuPort, reliefPort, () => Now);

        // 한 표본으로 바로 옮기는 두 조건을 쓴다. 기다리던 전환도 함께 비워진다.
        public void StartOn(LlamaRoute route)
        {
            if (route == LlamaRoute.Gpu) Model.ReportLoad(0.6, 0.2);
            else Model.ReportLoad(0.2, 0.95);
            Assert.Equal(route, Model.Select());
        }

        public void Hold(double cpu, double gpu, double seconds, double step = 0.25)
        {
            Model.ReportLoad(cpu, gpu);
            for (double t = 0; t < seconds; t += step)
            {
                Now += step;
                Model.ReportLoad(cpu, gpu);
            }
        }

        public void Dispose() => Model.Dispose();
    }

    // One focused turn with the same context every time. Returns the raw request body.
    private static async Task<string> Talk(DialogueService service, TcpListener lane, CancellationToken token)
    {
        using var actor = new NpcAgent("speaker");
        var chat = new Conversation(actor.Id, "player");
        chat.Hear("player", "무엇이 불편하니?");
        var scene = new SpeechScene(new("현", "이른 출근", "존댓말"), "player", "민호", "늦은 저녁")
            { Focus = new("소리", SpeechForm.Request, firstPerson: true) };
        var turn = actor.TryBeginSpeech(chat, scene, service)!;
        const string answer = "제가 피곤해서 소리를 줄여 주세요.";
        var request = await Serve(lane, new { content = answer, stop_type = "eos", truncated = false }, token);
        await turn.Ready.WaitAsync(token);
        Assert.True(actor.TryPresentSpeech(turn, chat, scene, out var shown));
        Assert.Equal(answer, shown!.Text);
        return request;
    }

    private static async Task<string> Serve(TcpListener lane, object response, CancellationToken token,
        string status = "200 OK")
    {
        using var client = await lane.AcceptTcpClientAsync(token);
        Assert.Equal(IPAddress.Loopback, ((IPEndPoint)client.Client.RemoteEndPoint!).Address);
        using var stream = client.GetStream();
        var request = await ReadRequest(stream, token);
        await Respond(stream, response, token, status);
        return request;
    }

    private static TcpListener Listen(out int port)
    {
        var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        port = ((IPEndPoint)server.LocalEndpoint).Port;
        return server;
    }

    private static async Task<string> ReadRequest(NetworkStream stream, CancellationToken token)
    {
        // Read a byte per character so Content-Length also works for UTF-8 Korean.
        using var reader = new StreamReader(stream, Encoding.Latin1, false, 1024, leaveOpen: true);
        Assert.Equal("POST /completion HTTP/1.1", await reader.ReadLineAsync(token));
        int length = 0;
        while (await reader.ReadLineAsync(token) is { Length: > 0 } header)
            if (header.StartsWith("Content-Length: ")) length = int.Parse(header[16..]);
        Assert.InRange(length, 1, 16384);
        var body = new char[length];
        Assert.Equal(length, await reader.ReadBlockAsync(body, token));
        return Encoding.UTF8.GetString(Encoding.Latin1.GetBytes(body));
    }

    private static async Task Respond(NetworkStream stream, object response, CancellationToken token,
        string status = "200 OK")
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(response);
        await stream.WriteAsync(Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {status}\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\n\r\n"), token);
        await stream.WriteAsync(bytes, token);
    }
}
