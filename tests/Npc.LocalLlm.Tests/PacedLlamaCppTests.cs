using System.IO.Pipes;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Npc.Autonomy;
using Npc.Decision;
using Npc.LocalLlm;
using Xunit;

namespace Tests;

// 실제 작업자나 모델은 실행하지 않는다. 같은 프로세스의 파이프로 규약만 확인한다.
public sealed class PacedLlamaCppTests
{
    private const double Frame = 1000.0 / 60;

    [Fact]
    public void SteadySixtyFramesNeverSlowGeneration()
    {
        var run = new Frames(33);
        for (int i = 0; i < 1200; i++) Assert.Equal(0, run.Next(i % 2 == 0 ? Frame - 1.5 : Frame + 1.5, 0.5, 0.7));
    }

    [Fact]
    public void SevereFrameHoldsBrieflyThenRecoversOneLevelAtATime()
    {
        var run = new Frames(33);
        run.Next(Frame);
        Assert.Equal(3, run.Next(40));
        var levels = Enumerable.Range(0, 60).Select(_ => run.Next(Frame)).ToArray();
        Assert.InRange(levels.Count(l => l == 3), 1, 3);
        Assert.InRange(levels.Count(l => l == 2), 10, 20);
        Assert.InRange(levels.Count(l => l == 1), 10, 20);
        Assert.Equal(levels.OrderByDescending(l => l), levels);
        Assert.Equal(0, levels[^1]);
    }

    [Fact]
    public void AGameThatIsAlwaysSlowStillLetsGenerationProgress()
    {
        var run = new Frames(33);
        var levels = Enumerable.Range(0, 300).Select(_ => run.Next(1000.0 / 30)).ToArray();
        Assert.All(levels, l => Assert.InRange(l, 2, 3));
        Assert.InRange(levels.Count(l => l == 3), 1, 90);
    }

    [Fact]
    public void PersistentPressureSlowsWithoutHoldingAndOneSlightlyLateFrameDoesNot()
    {
        var run = new Frames(33);
        run.Next(Frame);
        Assert.Equal(0, run.Next(19));
        var levels = Enumerable.Range(0, 60).Select(_ => run.Next(19)).ToArray();
        Assert.Contains(1, levels);
        Assert.Equal(2, levels[^1]);
        Assert.DoesNotContain(3, levels);
        for (int i = 0; i < 60; i++) run.Next(Frame);
        Assert.Equal(0, run.Next(Frame));
        Assert.Equal(2, run.Next(21));
    }

    [Theory]
    [InlineData(33, 1.0, 0.2, 0)]
    [InlineData(33, 0.2, 0.95, 1)]
    [InlineData(33, 1.0, 0.70, 0)]
    [InlineData(33, 0.2, 0.749, 0)]
    [InlineData(33, 0.2, 0.75, 1)]
    [InlineData(32, 0.2, 0.75, 0)]
    [InlineData(0, 0.95, 0.2, 1)]
    [InlineData(0, 0.2, 1.0, 0)]
    [InlineData(8, 0.95, 0.2, 1)]
    [InlineData(8, 0.2, 0.95, 1)]
    [InlineData(8, 0.89, 0.89, 0)]
    [InlineData(8, -1, -1, 0)]
    [InlineData(8, double.NaN, 1.01, 0)]
    [InlineData(8, double.PositiveInfinity, 0.95, 1)]
    public void OnlyValidLoadOnTheWorkersOwnHardwareSlowsAnOnTimeGame(int layers, double cpu, double gpu, int level)
    {
        var run = new Frames(layers);
        for (int i = 0; i < 60; i++) Assert.Equal(level, run.Next(Frame, cpu, gpu));
        for (int i = 0; i < 20; i++) run.Next(Frame);
        Assert.Equal(0, run.Next(Frame));
    }

    [Fact]
    public void FullGpuLoadAroundTheLimitDoesNotFlicker()
    {
        var run = new Frames(33);
        Assert.Equal(1, run.Next(Frame, 0.2, 0.75));
        var loads = new[] { 0.70, 0.62, 0.858, 0.742 };
        // 각 부하를 단계가 내려가는 시간보다 길게 유지한다.
        for (int i = 0; i < 1200; i++) Assert.Equal(1, run.Next(Frame, 0.2, loads[i / 30 % loads.Length]));
    }

    [Fact]
    public void FullGpuLoadReleasesBelowTheLowerLimitAndReentersOnlyAtTheUpperOne()
    {
        var run = new Frames(33);
        for (int round = 0; round < 2; round++)
        {
            Assert.Equal(1, run.Next(Frame, 0.2, 0.75));
            Assert.Equal(1, run.Next(Frame, 0.2, 0.619)); // 풀려도 단계는 평소처럼 천천히 내려간다.
            for (int i = 0; i < 20; i++) run.Next(Frame, 0.2, 0.749);
            for (int i = 0; i < 60; i++) Assert.Equal(0, run.Next(Frame, 0.2, 0.749));
        }
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1.01)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void UnknownGpuLoadReleasesFullGpuPacing(double unknown)
    {
        var run = new Frames(33);
        run.Next(Frame, 0.2, 0.9);
        Assert.Equal(1, run.Next(Frame, 0.2, unknown));
        for (int i = 0; i < 20; i++) run.Next(Frame, 0.2, 0.70);
        Assert.Equal(0, run.Next(Frame, 0.2, 0.70));
        Assert.Equal(1, run.Next(Frame, 0.2, 0.75));
    }

    [Fact]
    public void AStaleReportReleasesFullGpuPacing()
    {
        var run = new Frames(33);
        Assert.Equal(1, run.Next(Frame, 0.2, 0.9));
        run.Now += 0.3;
        Assert.Equal(0, run.Next(Frame, 0.2, 0.70));
        Assert.Equal(1, run.Next(Frame, 0.2, 0.75));
    }

    [Fact]
    public void LateFramesAndPartialGpuWorkersDoNotKeepPacingBelowTheirLimit()
    {
        var full = new Frames(33);
        Assert.Equal(3, full.Next(40, 0.2, 0.70));
        for (int i = 0; i < 60; i++) full.Next(Frame, 0.2, 0.70);
        Assert.Equal(0, full.Next(Frame, 0.2, 0.70));

        var partial = new Frames(8);
        Assert.Equal(1, partial.Next(Frame, 0.2, 0.90));
        for (int i = 0; i < 20; i++) partial.Next(Frame, 0.2, 0.89);
        Assert.Equal(0, partial.Next(Frame, 0.2, 0.89));
    }

    [Fact]
    public void MissingAndInvalidFramesCannotStallGeneration()
    {
        var run = new Frames(33);
        Assert.Equal(0, run.Budget.LevelAt(run.Now));
        foreach (var invalid in new[] { 0, -1, double.NaN, double.PositiveInfinity, double.NegativeInfinity })
            Assert.Equal(0, run.Next(invalid));
        Assert.Equal(3, run.Next(40));
        for (int i = 0; i < 20; i++) run.Next(double.NaN); // 잘못된 표본은 오래된 단계를 연장하지 않는다.
        Assert.Equal(0, run.Budget.LevelAt(run.Now));
        Assert.Equal(0, run.Next(Frame));

        run.Now += 1;
        Assert.Equal(3, run.Next(1000));
        Assert.Equal(3, run.Budget.LevelAt(run.Now + 0.2));
        Assert.Equal(0, run.Budget.LevelAt(run.Now + 0.3));
    }

    [Theory]
    [InlineData(33)]
    [InlineData(8)]
    public void SixtyFramesWithABlockedGpuSlowGenerationUntilTheWaitEnds(int layers)
    {
        var run = new Frames(layers);
        Assert.Equal(0, run.Next(Frame, wait: 0.499));
        Assert.Equal(2, run.Next(Frame, wait: 0.5));
        for (int i = 0; i < 60; i++) Assert.Equal(2, run.Next(Frame, wait: 3.499));
        // 대기가 프레임 평균에 섞였다면 더 늦게 풀린다.
        var levels = Enumerable.Range(0, 60).Select(_ => run.Next(Frame)).ToArray();
        Assert.InRange(levels.Count(l => l == 2), 10, 20);
        Assert.InRange(levels.Count(l => l == 1), 10, 20);
        Assert.Equal(levels.OrderByDescending(l => l), levels);
        Assert.Equal(0, levels[^1]);
    }

    [Theory]
    [InlineData(3.5)]
    [InlineData(13.15)]
    public void ALongGpuWaitHoldsExactlyLikeASevereFrame(double wait)
    {
        FrameBudget severe = new(33), blocked = new(33);
        var levels = new List<int>();
        for (int i = 0; i < 300; i++)
        {
            double now = 100 + i * Frame / 1000;
            severe.Report(25, -1, -1, now);
            blocked.Report(Frame, -1, -1, now, wait);
            levels.Add(blocked.LevelAt(now));
            Assert.Equal(severe.LevelAt(now), levels[^1]);
        }
        Assert.Equal(3, levels[0]);
        Assert.All(levels, l => Assert.InRange(l, 2, 3));
        Assert.InRange(levels.Count(l => l == 3), 1, 90);
    }

    [Fact]
    public void GpuWaitsAndSevereFramesShareOneCooldown()
    {
        var run = new Frames(33);
        Assert.Equal(3, run.Next(40));
        for (int i = 0; i < 10; i++) run.Next(Frame);
        Assert.Equal(2, run.Next(Frame, wait: 13.15));
        for (int i = 0; i < 10; i++) run.Next(Frame);
        Assert.Equal(3, run.Next(Frame, wait: 13.15));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-13.15)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void MissingAndInvalidGpuWaitsLeaveTheOtherSignalsAlone(double wait)
    {
        var run = new Frames(33);
        for (int i = 0; i < 60; i++) Assert.Equal(0, run.Next(Frame, 0.2, 0.7, wait));
        Assert.Equal(1, run.Next(Frame, 0.2, 0.75, wait));
        Assert.Equal(3, run.Next(40, 0.2, 0.7, wait));
    }

    [Fact]
    public void IdleCpuWorkerAccountsForGraphicsWaitWithoutIgnoringCpuPressure()
    {
        var cpu = new Frames(0);
        for (int i = 0; i < 10; i++) Assert.Equal(0, cpu.Next(27, .3, .8, wait: 13));
        Assert.Equal(3, cpu.Next(27, .92, .8, wait: 13));
        Assert.Equal(3, new Frames(0).Next(27, .3, .8, wait: double.NaN));
        Assert.Equal(3, new Frames(0).Next(27, .3, .8, wait: 40));
        Assert.Equal(3, new Frames(0).Next(27, .3, .8, wait: 1));
        Assert.Equal(3, new Frames(33).Next(27, .3, .8, wait: 13));
    }

    [Fact]
    public void GpuWaitsNeedAGpuWorkerAndAValidFrame()
    {
        var cpuOnly = new Frames(0);
        for (int i = 0; i < 60; i++) Assert.Equal(0, cpuOnly.Next(Frame, wait: 13.15));
        Assert.Equal(3, cpuOnly.Next(40, wait: 13.15));

        Assert.Equal(0, new Frames(33).Next(double.NaN, wait: 13.15));
    }

    [Fact]
    public async Task SendsTheLevelForAGpuWaitDuringARequest()
    {
        using var rig = new Rig();
        using var relief = new Rig(gpuLayers: 0);
        var turn = rig.Model.GenerateAsync(await Prompt(), CancellationToken.None);
        await rig.ReadRequest();
        rig.Model.ReportFrame(Frame, gpuQueueWaitMilliseconds: 13.15);
        Assert.Equal("F 3", await rig.Read());
        rig.Now += 0.05;
        rig.Model.ReportFrame(Frame, gpuQueueWaitMilliseconds: 0.5);
        Assert.Equal("F 2", await rig.Read());
        rig.Now += 0.3;
        rig.Model.ReportFrame(Frame);
        Assert.Equal("F 0", await rig.Read());
        rig.Send($"R 1 {Reply("맛있었어요.", "eos")}");
        Assert.Equal("맛있었어요.", await turn.WaitAsync(Guard));

        relief.Model.ReportFrame(Frame, gpuQueueWaitMilliseconds: 13.15);
        Assert.Equal(0, relief.Model.LastLevel);
    }

    [Fact]
    public async Task SendsTheExactHttpBodyOnOneLine()
    {
        using var rig = new Rig();
        long id = 0;
        foreach (var (voice, change) in new (string, Func<SpeechScene, SpeechScene>)[]
        {
            ("존댓말", s => s),
            ("반말", s => s),
            ("존댓말", s => s with { RequestOutcome = CommandResult.Accepted }),
            ("반말", s => s with { RequestOutcome = CommandResult.Refused }),
            ("존댓말", s => s with { Focus = new("소리", SpeechForm.Question) }),
            ("존댓말", s => s with { Focus = new("소리", SpeechForm.Request, firstPerson: true) })
        })
        {
            var prompt = await Prompt(voice, change);
            var turn = rig.Model.GenerateAsync(prompt, CancellationToken.None);
            Assert.Equal("F 0", await rig.Read());
            var line = await rig.Read();
            Assert.StartsWith($"G {++id} {{", line);
            var body = line[$"G {id} ".Length..];
            Assert.Equal(await HttpBody(prompt), body);
            var json = JsonSerializer.Deserialize<JsonElement>(body);
            Assert.Contains("아침 \"먹었어\"?", json.GetProperty("prompt").GetString());
            Assert.Equal(1.06, json.GetProperty("repeat_penalty").GetDouble());
            Assert.Equal(0, json.GetProperty("temperature").GetDouble());
            Assert.True(json.GetProperty("cache_prompt").GetBoolean());
            rig.Send($"R {id} {Reply("네.", "cancelled")}");
            Assert.Null(await turn.WaitAsync(Guard));
        }
    }

    [Theory]
    [InlineData(" 죽을 먹었어요.\\n", "eos", "false", "죽을 먹었어요.")]
    [InlineData("죽을 먹었어요.", "word", "false", "죽을 먹었어요.")]
    [InlineData("죽을 먹었", "limit", "false", null)]
    [InlineData("죽을 먹었어요.", "cancelled", "false", null)]
    [InlineData("", "error", "false", null)]
    [InlineData("죽을 먹었어요.", "eos", "true", null)]
    [InlineData("죽을 먹었어요.", "eos", "null", null)]
    [InlineData("<b>죽</b>", "eos", "false", null)]
    [InlineData(" ", "eos", "false", null)]
    public async Task AcceptsOnlyTheRepliesHttpWouldAccept(string content, string stop, string truncated, string? expected)
    {
        using var rig = new Rig();
        var turn = rig.Model.GenerateAsync(await Prompt(), CancellationToken.None);
        await rig.ReadRequest();
        rig.Send($"R 1 {Reply(content, stop, truncated)}");
        Assert.Equal(expected, await turn.WaitAsync(Guard));
        Assert.Equal(1, rig.Model.CompletedRequests);
    }

    [Fact]
    public async Task ReportsFramesDuringARequestAndDrainsTheCancelledReplyBeforeTheNext()
    {
        using var rig = new Rig();
        using var cancel = new CancellationTokenSource();
        var prompt = await Prompt();
        rig.Model.ReportFrame(40); // 요청이 없으면 보내지 않지만 단계는 정해진다.
        Assert.Equal(3, rig.Model.LastLevel);
        var first = rig.Model.GenerateAsync(prompt, cancel.Token);
        Assert.Equal("F 3", await rig.Read());
        Assert.StartsWith("G 1 ", await rig.Read());
        await Assert.ThrowsAsync<InvalidOperationException>(() => rig.Model.GenerateAsync(prompt, CancellationToken.None));

        rig.Now += 0.05;
        rig.Model.ReportFrame(Frame);
        Assert.Equal("F 2", await rig.Read());
        cancel.Cancel();
        Assert.Equal("C 1", await rig.Read());
        await Task.Delay(50);
        Assert.False(first.IsCompleted);
        rig.Send($"R 1 {Reply("죽을 먹었어요.", "eos")}");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.WaitAsync(Guard));

        rig.Now += 0.3;
        Assert.Equal(0, rig.Model.LastLevel);
        var second = rig.Model.GenerateAsync(prompt, CancellationToken.None);
        Assert.Equal("F 0", await rig.Read());
        Assert.StartsWith("G 2 ", await rig.Read());
        rig.Send($"R 2 {Reply("맛있었어요.", "eos")}\r");
        Assert.Equal("맛있었어요.", await second.WaitAsync(Guard));
        Assert.Equal(2, rig.Model.CompletedRequests);
        Assert.Equal(14, rig.Model.TotalTokens);
        Assert.Equal(18, rig.Model.TotalSteps);
        Assert.Equal(4, rig.Model.TotalWaits);
        Assert.Equal(25, rig.Model.TotalWaitMilliseconds);
    }

    [Fact]
    public async Task ABlockedWorkerNeitherBlocksFramesNorAccumulatesThem()
    {
        using var rig = new Rig();
        using var cancel = new CancellationTokenSource();
        var turn = rig.Model.GenerateAsync(await Prompt(), cancel.Token);
        const int reports = 100_000;
        // 아무도 읽지 않아 파이프가 찬 상태다. 쓰기를 기다린다면 여기서 끝나지 않는다.
        await Task.Run(() =>
        {
            for (int i = 0; i < reports; i++) rig.Model.ReportFrame(Frame);
        }).WaitAsync(Guard);
        cancel.Cancel();
        int frames = 0;
        for (string line; (line = await rig.Read()) != "C 1";)
            if (line.StartsWith("F ", StringComparison.Ordinal)) frames++;
        Assert.InRange(frames, 1, reports / 10);
        rig.Send($"R 1 {Reply("", "cancelled")}");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => turn.WaitAsync(Guard));
    }

    [Theory]
    [InlineData("hello")]
    [InlineData("READY")]
    [InlineData("R 2 {\"content\":\"죽을 먹었어요.\",\"stop_type\":\"eos\",\"truncated\":false}")]
    [InlineData("R -1 {\"content\":\"죽을 먹었어요.\",\"stop_type\":\"eos\",\"truncated\":false}")]
    [InlineData("R 1 {\"content\":\"죽을")]
    [InlineData("R 1 null")]
    [InlineData(null)] // 연결이 끊긴다.
    public async Task AProtocolFaultOrDisconnectionStopsTheWorkerForGood(string? output)
    {
        using var rig = new Rig();
        var prompt = await Prompt();
        var turn = rig.Model.GenerateAsync(prompt, CancellationToken.None);
        await rig.ReadRequest();
        if (output == null) rig.Disconnect("R 1 {\"content\":\"죽을 먹었어요.\"");
        else rig.Send(output);
        await Assert.ThrowsAnyAsync<Exception>(() => turn.WaitAsync(Guard));
        await rig.Stopped.WaitAsync(Guard);
        Assert.Null(await rig.ReadOrEnd());
        await Assert.ThrowsAsync<InvalidOperationException>(() => rig.Model.GenerateAsync(prompt, CancellationToken.None));
        Assert.Equal(0, rig.Model.CompletedRequests);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ASlowRequestIsCancelledAndAnUnresponsiveWorkerIsStopped(bool responds)
    {
        using var rig = new Rig();
        rig.Model.RequestLimit = TimeSpan.FromMilliseconds(50);
        if (!responds) rig.Model.DrainLimit = TimeSpan.FromMilliseconds(500);
        var turn = rig.Model.GenerateAsync(await Prompt(), CancellationToken.None);
        await rig.ReadRequest();
        Assert.Equal("C 1", await rig.Read());
        if (responds)
        {
            rig.Send($"R 1 {Reply("죽을", "cancelled")}");
            Assert.Null(await turn.WaitAsync(Guard));
            Assert.False(rig.Stopped.IsCompleted);
        }
        else
        {
            await Assert.ThrowsAsync<TimeoutException>(() => turn.WaitAsync(Guard));
            await rig.Stopped.WaitAsync(Guard);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASuccessfulReplyAfterTheRequestLimitIsDroppedAndTheWorkerStaysUsable(bool callerCancels)
    {
        using var rig = new Rig();
        using var cancel = new CancellationTokenSource();
        var prompt = await Prompt();
        rig.Model.RequestLimit = TimeSpan.FromMilliseconds(50);
        var late = rig.Model.GenerateAsync(prompt, cancel.Token);
        await rig.ReadRequest();
        Assert.Equal("C 1", await rig.Read()); // 제한 시간이 이미 지났다.
        rig.Model.RequestLimit = TimeSpan.FromSeconds(30);
        await Assert.ThrowsAsync<InvalidOperationException>(() => rig.Model.GenerateAsync(prompt, CancellationToken.None));
        if (callerCancels) cancel.Cancel();
        rig.Send($"R 1 {Reply("죽을 먹었어요.", "eos")}");
        if (callerCancels) await Assert.ThrowsAnyAsync<OperationCanceledException>(() => late.WaitAsync(Guard));
        else Assert.Null(await late.WaitAsync(Guard));
        Assert.False(rig.Stopped.IsCompleted);

        var next = rig.Model.GenerateAsync(prompt, CancellationToken.None);
        Assert.Equal("F 0", await rig.Read());
        Assert.StartsWith("G 2 ", await rig.Read());
        rig.Send($"R 2 {Reply("맛있었어요.", "eos")}");
        Assert.Equal("맛있었어요.", await next.WaitAsync(Guard));
        Assert.Equal(2, rig.Model.CompletedRequests);
    }

    [Fact]
    public async Task DisposeEndsThePendingRequestAndClosesTheWorkerInput()
    {
        using var rig = new Rig();
        var prompt = await Prompt();
        var turn = rig.Model.GenerateAsync(prompt, CancellationToken.None);
        await rig.ReadRequest();
        rig.Model.Dispose();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => turn.WaitAsync(Guard));
        Assert.Null(await rig.ReadOrEnd());
        Assert.True(rig.Stopped.IsCompleted);
        rig.Model.ReportFrame(Frame);
        rig.Model.Dispose();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => rig.Model.GenerateAsync(prompt, CancellationToken.None));
    }

    [Fact]
    public async Task RejectsAnythingButReadyAsTheFirstLine()
    {
        using var rig = new Rig("loading");
        await Assert.ThrowsAsync<InvalidDataException>(() => rig.Model.Ready.WaitAsync(Guard));
        await rig.Stopped.WaitAsync(Guard);
    }

    [Fact]
    public async Task RejectsSelectionAndAlreadyCancelledRequestsWithoutSendingThem()
    {
        using var rig = new Rig();
        var prompt = await Prompt();
        await Assert.ThrowsAsync<ArgumentException>(() =>
            rig.Model.GenerateAsync(new DialoguePrompt("인사", "반말", "고마워!"), CancellationToken.None));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            rig.Model.GenerateAsync(prompt, new CancellationToken(true)));
        rig.Model.Dispose();
        Assert.Null(await rig.ReadOrEnd());
    }

    [Fact]
    public async Task RejectsInvalidStartArgumentsBeforeStartingAnything()
    {
        var missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "Npc.PacedWorker.exe");
        await Assert.ThrowsAsync<ArgumentNullException>(() => PacedLlamaCppModel.StartAsync(null!));
        foreach (int layers in new[] { -1, 34 })
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => PacedLlamaCppModel.StartAsync(missing, layers));
        foreach (int threads in new[] { 0, 65 })
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => PacedLlamaCppModel.StartAsync(missing, 33, threads));
        if (!OperatingSystem.IsWindows()) return;
        foreach (var path in new[]
        {
            "", "Npc.PacedWorker.exe", @"C:Npc.PacedWorker.exe", @"\worker\Npc.PacedWorker.exe",
            @"\\server\share\Npc.PacedWorker.exe", @"\\?\C:\worker\Npc.PacedWorker.exe",
            Path.Combine(Path.GetTempPath(), "other.exe")
        })
            await Assert.ThrowsAsync<ArgumentException>(() => PacedLlamaCppModel.StartAsync(path));
        await Assert.ThrowsAsync<FileNotFoundException>(() => PacedLlamaCppModel.StartAsync(missing));
    }

    [Fact]
    public void RoutingTakesOneGpuAndOneCpuWorkerAndOwnsThemOnlyOnSuccess()
    {
        using var gpu = new Rig();
        using var partial = new Rig(gpuLayers: 8);
        using var relief = new Rig(gpuLayers: 0);
        Assert.Throws<ArgumentNullException>(() => new AdaptiveLlamaCppModel(null!, relief.Model));
        Assert.Throws<ArgumentNullException>(() => new AdaptiveLlamaCppModel(gpu.Model, null!));
        foreach (var (first, second) in new[] { (gpu, gpu), (relief, relief), (gpu, partial), (relief, gpu) })
            Assert.Throws<ArgumentException>(() => new AdaptiveLlamaCppModel(first.Model, second.Model));
        Assert.False(gpu.Stopped.IsCompleted || partial.Stopped.IsCompleted || relief.Stopped.IsCompleted);

        new AdaptiveLlamaCppModel(partial.Model, relief.Model).Dispose();
        Assert.True(partial.Stopped.IsCompleted && relief.Stopped.IsCompleted);
        Assert.False(gpu.Stopped.IsCompleted);
    }

    [Theory]
    [InlineData(LlamaRoute.Gpu, 0.499, 0.719, LlamaRoute.Gpu, LlamaRoute.Gpu)]
    [InlineData(LlamaRoute.Gpu, 0.499, 0.72, LlamaRoute.Gpu, LlamaRoute.Relief)]
    [InlineData(LlamaRoute.Gpu, 0.50, 0.72, LlamaRoute.Gpu, LlamaRoute.Gpu)]
    [InlineData(LlamaRoute.Gpu, 0.50, 0.839, LlamaRoute.Gpu, LlamaRoute.Gpu)]
    [InlineData(LlamaRoute.Gpu, 0.50, 0.84, LlamaRoute.Gpu, LlamaRoute.Relief)]
    [InlineData(LlamaRoute.Gpu, 0.899, 1.00, LlamaRoute.Gpu, LlamaRoute.Relief)]
    [InlineData(LlamaRoute.Gpu, 0.90, 1.00, LlamaRoute.Gpu, LlamaRoute.Gpu)]
    [InlineData(LlamaRoute.Relief, 0.2, 0.619, LlamaRoute.Relief, LlamaRoute.Gpu)]
    [InlineData(LlamaRoute.Relief, 0.2, 0.62, LlamaRoute.Relief, LlamaRoute.Relief)]
    [InlineData(LlamaRoute.Relief, 0.899, 0.62, LlamaRoute.Relief, LlamaRoute.Relief)]
    [InlineData(LlamaRoute.Relief, 0.90, 0.62, LlamaRoute.Gpu, LlamaRoute.Gpu)]
    [InlineData(LlamaRoute.Relief, 0.90, 1.00, LlamaRoute.Gpu, LlamaRoute.Gpu)]
    public void PacedLimitsDecideTheFirstSampleAndTheSustainedLoad(LlamaRoute from, double cpu, double gpu,
        LlamaRoute first, LlamaRoute sustained)
    {
        using var pair = new Pair();
        pair.Prefer(from);
        Assert.Equal(from, pair.Model.Select());
        pair.Model.ReportLoad(cpu, gpu);
        Assert.Equal(first, pair.Model.Select());
        pair.Hold(cpu, gpu, 10);
        Assert.Equal(sustained, pair.Model.Select());
    }

    [Fact]
    public void PacedRoutingIgnoresShortGpuPeaksAndDips()
    {
        using var pair = new Pair();
        for (int i = 0; i < 40; i++)
        {
            pair.Hold(0.2, i % 2 == 0 ? 0.90 : 0.70, 0.25);
            Assert.Equal(LlamaRoute.Gpu, pair.Model.Select());
        }
        pair.Hold(0.2, 0.75, 0.5);
        Assert.Equal(LlamaRoute.Relief, pair.Model.Select());
        var busy = new[] { 0.75, 0.90, 0.61, 0.82, 0.63 };
        for (int i = 0; i < 40; i++)
        {
            pair.Hold(0.6, busy[i % busy.Length], 0.25);
            Assert.Equal(LlamaRoute.Relief, pair.Model.Select());
        }
        pair.Hold(0.2, 0.5, 0.5);
        Assert.Equal(LlamaRoute.Relief, pair.Model.Select());
        pair.Hold(0.2, 0.5, 0.25);
        Assert.Equal(LlamaRoute.Gpu, pair.Model.Select());
    }

    [Fact]
    public void PacedRoutingUsesTheGpuWhileLoadIsMissingStaleOrInvalid()
    {
        using var pair = new Pair();
        Assert.Equal(LlamaRoute.Gpu, pair.Model.Select());
        Assert.Null(pair.Model.LastDecision.SampleAge);

        pair.Prefer(LlamaRoute.Relief);
        pair.Now += 1;
        Assert.Equal(LlamaRoute.Relief, pair.Model.Select());
        pair.Now += 0.25;
        Assert.Equal(LlamaRoute.Gpu, pair.Model.Select());
        Assert.Equal(TimeSpan.FromSeconds(1.25), pair.Model.LastDecision.SampleAge);
        pair.Model.ReportLoad(0.2, 0.9); // 끊긴 뒤에는 처음부터 다시 잰다.
        Assert.Equal(LlamaRoute.Gpu, pair.Model.Select());
        pair.Hold(0.2, 0.9, 0.5);
        Assert.Equal(LlamaRoute.Relief, pair.Model.Select());

        pair.Model.ReportLoad(0.2, double.NaN);
        Assert.Equal(LlamaRoute.Gpu, pair.Model.Select());
        Assert.Null(pair.Model.LastDecision.Gpu);
    }

    [Fact]
    public async Task CancelledPacedRequestDrainsAndDoesNotMarkItsWorkerBroken()
    {
        using var pair = new Pair();
        using var cancel = new CancellationTokenSource();
        var prompt = await Prompt();
        var first = pair.Model.GenerateAsync(prompt, cancel.Token);
        await pair.Gpu.ReadRequest();
        cancel.Cancel();
        Assert.Equal("C 1", await pair.Gpu.Read());
        Assert.False(first.IsCompleted);
        pair.Gpu.Send($"R 1 {Reply("", "cancelled")}");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.WaitAsync(Guard));
        Assert.Equal(LlamaRoute.Gpu, pair.Model.Select());
        Assert.False(pair.Model.LastDecision.AvoidedFailure);

        pair.Prefer(LlamaRoute.Relief);
        var second = pair.Model.GenerateAsync(prompt, CancellationToken.None);
        await pair.Relief.ReadRequest();
        pair.Prefer(LlamaRoute.Gpu); // 보낸 요청은 옮기지 않는다.
        Assert.Equal(LlamaRoute.Relief, pair.Model.LastDecision.Route);
        Assert.Equal(0.9, pair.Model.LastDecision.Gpu);
        pair.Relief.Send($"R 1 {Reply("맛있었어요.", "eos")}");
        Assert.Equal("맛있었어요.", await second.WaitAsync(Guard));
        Assert.Equal(1, pair.Gpu.Model.CompletedRequests);
        Assert.Equal(1, pair.Relief.Model.CompletedRequests);
    }

    [Theory]
    [InlineData(LlamaRoute.Gpu)]
    [InlineData(LlamaRoute.Relief)]
    public async Task ABrokenWorkerIsAvoidedForGoodWithoutReplayingItsRequest(LlamaRoute route)
    {
        using var pair = new Pair();
        var (broken, other) = route == LlamaRoute.Gpu ? (pair.Gpu, pair.Relief) : (pair.Relief, pair.Gpu);
        var prompt = await Prompt();
        pair.Prefer(route);
        var failed = pair.Model.GenerateAsync(prompt, CancellationToken.None);
        await broken.ReadRequest();
        broken.Disconnect("R 1 {");
        await Assert.ThrowsAsync<EndOfStreamException>(() => failed.WaitAsync(Guard));
        Assert.Equal(1, pair.Model.LastDecision.Number);

        pair.Now += 60;
        pair.Prefer(route);
        var next = pair.Model.GenerateAsync(prompt, CancellationToken.None);
        Assert.Equal("F 0", await other.Read()); // 실패한 요청을 다시 보냈다면 아래 번호가 2가 된다.
        Assert.StartsWith("G 1 ", await other.Read());
        other.Send($"R 1 {Reply("맛있었어요.", "eos")}");
        Assert.Equal("맛있었어요.", await next.WaitAsync(Guard));
        Assert.Equal(2, pair.Model.LastDecision.Number);
        Assert.NotEqual(route, pair.Model.LastDecision.Route);
        Assert.True(pair.Model.LastDecision.AvoidedFailure);

        other.Disconnect("");
        await other.Stopped.WaitAsync(Guard);
        await Assert.ThrowsAsync<InvalidOperationException>(() => pair.Model.GenerateAsync(prompt, CancellationToken.None));
        Assert.Equal(route, pair.Model.LastDecision.Route);
        Assert.False(pair.Model.LastDecision.AvoidedFailure);
    }

    [Fact]
    public async Task DisposingTheRouterEndsThePendingRequestAndBothWorkers()
    {
        using var pair = new Pair();
        var prompt = await Prompt();
        var turn = pair.Model.GenerateAsync(prompt, CancellationToken.None);
        await pair.Gpu.ReadRequest();
        pair.Model.Dispose();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => turn.WaitAsync(Guard));
        Assert.True(pair.Gpu.Stopped.IsCompleted && pair.Relief.Stopped.IsCompleted);
        pair.Model.ReportLoad(0.2, 0.2);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => pair.Model.GenerateAsync(prompt, CancellationToken.None));
    }

    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(8);

    // 표본 사이에 정확히 한 프레임씩 시간이 흐른다.
    private sealed class Frames(int gpuLayers)
    {
        public readonly FrameBudget Budget = new(gpuLayers);
        public double Now = 100;

        public int Next(double frame, double cpu = -1, double gpu = -1, double wait = 0)
        {
            Now += (frame > 0 && double.IsFinite(frame) ? frame : Frame) / 1000;
            Budget.Report(frame, cpu, gpu, Now, wait);
            return Budget.LevelAt(Now);
        }
    }

    // 작업자 쪽 파이프 끝을 쥔다. 시계는 테스트가 옮길 때만 움직인다.
    private sealed class Rig : IDisposable
    {
        private readonly AnonymousPipeServerStream _toWorker = new(PipeDirection.Out), _fromWorker = new(PipeDirection.Out);
        private readonly StreamReader _requests;
        private readonly TaskCompletionSource _stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public double Now = 100;
        public PacedLlamaCppModel Model { get; }
        public Task Stopped => _stopped.Task;

        public Rig(string first = "READY", int gpuLayers = 33)
        {
            _requests = new StreamReader(
                new AnonymousPipeClientStream(PipeDirection.In, _toWorker.ClientSafePipeHandle), new UTF8Encoding(false, true));
            Model = new PacedLlamaCppModel(_toWorker,
                new AnonymousPipeClientStream(PipeDirection.In, _fromWorker.ClientSafePipeHandle),
                gpuLayers, () => _stopped.TrySetResult(), () => Now);
            Send(first);
        }

        public Task<string?> ReadOrEnd() => Task.Run(() => _requests.ReadLine()).WaitAsync(Guard);

        public async Task<string> Read() => await ReadOrEnd() ?? throw new EndOfStreamException();

        public async Task ReadRequest()
        {
            Assert.StartsWith("F ", await Read());
            Assert.StartsWith("G ", await Read());
        }

        public void Send(string line)
        {
            _fromWorker.Write(Encoding.UTF8.GetBytes(line + "\n"));
            _fromWorker.Flush();
        }

        public void Disconnect(string partial)
        {
            _fromWorker.Write(Encoding.UTF8.GetBytes(partial));
            _fromWorker.Dispose();
        }

        public void Dispose()
        {
            Model.Dispose();
            _fromWorker.Dispose();
            _requests.Dispose();
        }
    }

    // 부하 시계는 두 작업자의 시계와 따로 움직인다. 간격은 2진 소수라 합이 정확하다.
    private sealed class Pair : IDisposable
    {
        public readonly Rig Gpu = new(), Relief = new(gpuLayers: 0);
        public double Now = 100;
        public AdaptiveLlamaCppModel Model { get; }

        public Pair() => Model = new AdaptiveLlamaCppModel(Gpu.Model, Relief.Model, () => Now);

        public void Hold(double cpu, double gpu, double seconds)
        {
            Model.ReportLoad(cpu, gpu);
            for (double t = 0; t < seconds; t += 0.25)
            {
                Now += 0.25;
                Model.ReportLoad(cpu, gpu);
            }
        }

        public void Prefer(LlamaRoute route)
        {
            if (route == LlamaRoute.Gpu) Model.ReportLoad(0.9, 0.5);
            else Hold(0.2, 0.9, 0.5);
        }

        public void Dispose()
        {
            Model.Dispose();
            Gpu.Dispose();
            Relief.Dispose();
        }
    }

    private static string Reply(string content, string stop, string truncated = "false") =>
        $"{{\"content\":\"{content}\",\"stop_type\":\"{stop}\",\"truncated\":{truncated}," +
        "\"tokens\":7,\"steps\":9,\"waits\":2,\"wait_ms\":12.5}";

    private sealed class Capture : IDialogueModel
    {
        public DialoguePrompt? Prompt;

        public Task<string?> GenerateAsync(DialoguePrompt prompt, CancellationToken cancellationToken)
        {
            Prompt = prompt;
            return Task.FromResult<string?>(null);
        }
    }

    private static async Task<DialoguePrompt> Prompt(string voice = "존댓말", Func<SpeechScene, SpeechScene>? change = null)
    {
        using var actor = new NpcAgent("speaker");
        var chat = new Conversation(actor.Id, "player");
        chat.Hear("player", "아침 \"먹었어\"?");
        var scene = new SpeechScene(new("누리", "수줍은 직원", voice), "player", "민호", "아침 식사");
        var capture = new Capture();
        await actor.TryBeginSpeech(chat, change?.Invoke(scene) ?? scene, new DialogueService(capture))!.Ready.WaitAsync(Guard);
        return capture.Prompt!;
    }

    // 기존 HTTP 모델이 같은 프롬프트로 실제 전송하는 본문.
    private static async Task<string> HttpBody(DialoguePrompt prompt)
    {
        using var guard = new CancellationTokenSource(Guard);
        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        using var model = new LlamaCppModel(((IPEndPoint)server.LocalEndpoint).Port);
        var turn = model.GenerateAsync(prompt, guard.Token);
        using var client = await server.AcceptTcpClientAsync(guard.Token);
        using var stream = client.GetStream();
        // Read a byte per character so Content-Length also works for UTF-8 Korean.
        using var reader = new StreamReader(stream, Encoding.Latin1, false, 1024, leaveOpen: true);
        int length = 0;
        while (await reader.ReadLineAsync(guard.Token) is { Length: > 0 } header)
            if (header.StartsWith("Content-Length: ")) length = int.Parse(header[16..]);
        Assert.InRange(length, 1, 16384);
        var body = new char[length];
        Assert.Equal(length, await reader.ReadBlockAsync(body, guard.Token));
        await stream.WriteAsync("HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\n{}"u8.ToArray(), guard.Token);
        Assert.Null(await turn);
        return Encoding.UTF8.GetString(Encoding.Latin1.GetBytes(body));
    }
}
