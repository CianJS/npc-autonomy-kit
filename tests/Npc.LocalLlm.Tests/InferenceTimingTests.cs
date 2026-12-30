using Npc.LocalLlm;
using Xunit;

namespace Tests;

public sealed class InferenceTimingTests
{
    [Fact]
    public void ConsistentQueueWaitRoutesOffTheGpuEvenIfAverageLoadIsLow()
    {
        double now = 0;
        using var model = new AdaptiveLlamaCppModel(18083, 18084, () => now);
        model.ReportLoad(.65, .4);
        model.ReportLoad(.25, .4);
        model.ReportFrame(55, 2000, 10);
        Assert.Equal(LlamaRoute.Gpu, model.Select());
        for (int i = 0; i < 3; i++)
        {
            now += .016;
            model.ReportFrame(16, 2000, 1);
        }
        Assert.Equal(LlamaRoute.Relief, model.Select());
        Assert.Equal(InferenceReason.FramePressure, model.LastDecision.Reason);
        model.ReportLoad(.96, .9);
        Assert.Equal(LlamaRoute.Gpu, model.Select());
        now += .26;
        model.ReportLoad(.2, .4);
        Assert.Equal(LlamaRoute.Gpu, model.Select());
        Assert.Equal(InferenceReason.Load, model.LastDecision.Reason);
        Assert.Throws<ArgumentOutOfRangeException>(() => model.ReportFrame(16, double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => model.ReportFrame(16, 2000, 0, 0));
    }

    [Fact]
    public void IgnoresInvalidWaitSingleStallAndStaleLoad()
    {
        double now = 0;
        using var model = new AdaptiveLlamaCppModel(18083, 18084, () => now);
        model.ReportLoad(.6, .3);
        model.ReportLoad(.2, .65);
        foreach (double wait in new[] { double.NaN, double.PositiveInfinity, -1, 0 })
            model.ReportFrame(33, 2000, wait, 1000d / 30);
        Assert.Equal(LlamaRoute.Gpu, model.Select());
        model.ReportFrame(100, 2000, 50, 1000d / 30);
        Assert.Equal(LlamaRoute.Gpu, model.Select());
        now += 1.1;
        for (int i = 0; i < 4; i++) model.ReportFrame(50, 2000, 30);
        Assert.Equal(LlamaRoute.Relief, model.Select());
        Assert.Equal(InferenceReason.Load, model.LastDecision.Reason);
    }

    [Fact]
    public void OnlyUsesRecentEstimatesAndDoesNotMoveWorkToASaturatedDevice()
    {
        var timing = new InferenceTiming();
        timing.Report(1, 16, 0, 16, 500);
        timing.Completed(LlamaRoute.Relief, 1, 900);
        Assert.Equal((LlamaRoute.Gpu, InferenceReason.ResponseBudget, 0),
            timing.Choose(LlamaRoute.Relief, 1, .2, .8));
        Assert.Equal(LlamaRoute.Relief, timing.Choose(LlamaRoute.Relief, 1, .2, .99).Route);
        timing.Completed(LlamaRoute.Gpu, 1, 1100);
        Assert.Equal(LlamaRoute.Relief, timing.Choose(LlamaRoute.Gpu, 1, .2, .8).Route);
        Assert.Equal(LlamaRoute.Gpu, timing.Choose(LlamaRoute.Gpu, 1, .8, .8).Route);
        timing.Report(17, 16, 0, 16, 500);
        Assert.Equal(LlamaRoute.Gpu, timing.Choose(LlamaRoute.Gpu, 17, .2, .8).Route);
    }

    [Fact]
    public void LatencyVariationCanConsumeTheBudgetBeforeAnActualMiss()
    {
        var timing = new InferenceTiming();
        timing.Report(1, 16, 0, 16, 1100);
        timing.Completed(LlamaRoute.Relief, .5, 500);
        timing.Completed(LlamaRoute.Relief, 1, 900);
        Assert.Equal((LlamaRoute.Gpu, InferenceReason.ResponseBudget, 0),
            timing.Choose(LlamaRoute.Relief, 1, .25, .70));
        Assert.Equal(LlamaRoute.Relief, timing.Choose(LlamaRoute.Relief, 1, .25, .98).Route);
        for (int i = 0; i < 5; i++) timing.Report(1.01 + i * .02, 21, 4, 16, 1100);
        Assert.Equal(LlamaRoute.Relief, timing.Choose(LlamaRoute.Relief, 1.1, .25, .70).Route);
        timing.Report(2, 16, 0, 16, 1100);
        for (int i = 0; i < 8; i++) timing.Completed(LlamaRoute.Relief, 2, 800);
        Assert.Equal(LlamaRoute.Relief, timing.Choose(LlamaRoute.Relief, 2, .25, .70).Route);
        timing.Report(20, 16, 0, 16, 1100);
        Assert.Equal(LlamaRoute.Relief, timing.Choose(LlamaRoute.Relief, 20, .25, .70).Route);
    }

    [Fact]
    public void OnlyAKnownPacedRescueSurvivesExpiryOfTheOtherLane()
    {
        var timing = new InferenceTiming();
        timing.Report(0, 16, 0, 16, 1000);
        timing.Completed(LlamaRoute.Relief, 0, 1300);
        Assert.Equal(LlamaRoute.Gpu, timing.Choose(LlamaRoute.Relief, 0, .1, .74).Route);
        // 같은 부하에서 기한을 지켜 온 작업자는 반대편의 정보가 낡아도 계속 쓸 수 있다.
        for (int i = 1; i <= 16; i++)
        {
            for (int j = 0; j < 10; j++) timing.Report(i - .9 + j * .1, 16, 0, 16, 1000);
            timing.Completed(LlamaRoute.Gpu, i, 700, gpuAtStart: .74, pacedRescue: true);
        }
        Assert.Equal((LlamaRoute.Gpu, InferenceReason.ResponseBudget, 0),
            timing.Choose(LlamaRoute.Relief, 16, .1, .75));
        Assert.Equal(LlamaRoute.Relief, timing.Choose(LlamaRoute.Relief, 16, .1, .96).Route);
        Assert.Equal(LlamaRoute.Relief, timing.Choose(LlamaRoute.Relief, 16, .1, .51).Route);
        for (int i = 0; i < 4; i++) timing.Report(16.1, 22, 5, 16, 1000);
        Assert.Equal(LlamaRoute.Relief, timing.Choose(LlamaRoute.Relief, 16.1, .1, .75).Route);
        timing.Report(17, 16, 0, 16, 1000);
        Assert.Equal(LlamaRoute.Relief, timing.Choose(LlamaRoute.Relief, 17, .1, .75).Route);
        timing.Completed(LlamaRoute.Gpu, 17, 500, gpuAtStart: .74);
        Assert.Equal(LlamaRoute.Relief, timing.Choose(LlamaRoute.Relief, 17, .1, .75).Route);
        timing.Completed(LlamaRoute.Gpu, 17, 1500, gpuAtStart: .74, pacedRescue: true);
        Assert.Equal(LlamaRoute.Relief, timing.Choose(LlamaRoute.Relief, 17, .1, .75).Route);
    }

    [Fact]
    public void ReturnsToTheGpuWhenBothTheQueueAndRenderingLoadHaveCleared()
    {
        var timing = new InferenceTiming();
        for (int i = 0; i < 6; i++) timing.Report(i * .025, 25, 16, 1000d / 60, 2500);
        timing.Completed(LlamaRoute.Relief, .1, 1100);
        timing.Completed(LlamaRoute.Gpu, .15, 3100, gpuAtStart: .54);
        Assert.Equal(LlamaRoute.Relief, timing.Choose(LlamaRoute.Gpu, .16, .25, .54).Route);
        for (int i = 1; i <= 30; i++) timing.Report(.16 + i / 60d, 16.7, .02, 1000d / 60, 2500);
        Assert.Equal(LlamaRoute.Relief, timing.Choose(LlamaRoute.Gpu, .67, .25, .54).Route);
        Assert.Equal(LlamaRoute.Gpu, timing.Choose(LlamaRoute.Gpu, .67, .25, .10).Route);
        timing.Completed(LlamaRoute.Gpu, .70, 400, gpuAtStart: .10);
        timing.Report(.71, 16.7, .02, 1000d / 60, 800);
        Assert.Equal(LlamaRoute.Gpu, timing.Choose(LlamaRoute.Gpu, .72, .25, .12).Route);
    }

    [Fact]
    public void YieldsOnlyPartOfTheCurrentFrameAndWithinReplyBudget()
    {
        var timing = new InferenceTiming();
        timing.Report(0, 16, 0, 16, 500);
        Assert.Equal(0, timing.Choose(LlamaRoute.Gpu, 0, .7, .8).Delay);
        timing.Completed(LlamaRoute.Gpu, 0, 482);
        Assert.Equal(2, timing.Choose(LlamaRoute.Gpu, 0, .7, .8).Delay);
        Assert.Equal(0, timing.Choose(LlamaRoute.Gpu, .006, .7, .8).Delay);
        timing.Report(1, 16, 0, 16, 200);
        Assert.Equal(0, timing.Choose(LlamaRoute.Gpu, 1, .7, .8).Delay);
    }
}
