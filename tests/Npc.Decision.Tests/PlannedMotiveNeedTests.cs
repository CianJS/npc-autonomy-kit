using Npc.Autonomy;
using Npc.Decision;
using Npc.Execution;
using Npc.Memory;
using Xunit;

namespace Tests;

// docs/ports.md: 나설 이유를 따질 때 Serves와 Aim.Need가 가리키는 급한 욕구 중 가장 높은 하나만 센다.
public sealed class PlannedMotiveNeedTests
{
    private const int Importance = 10;

    private static readonly Goal Warm = new("warm-up", 0) { Aim = new Aim([new FactRange("warm")], Need: "cold") };

    private static Opportunity Fetch(int rule, string? serves) => new("fetch", "shelf", Warm, _ => Evaluation.Allow(rule, "ready"),
        new ActionPolicy(1, Cooldown: 0) { Serves = serves == null ? null : new Relief(serves, 10) })
        { Step = new PlanStep([], [new FactChange("warm", 1)]), Incident = new Incident(1, Within: 9) };

    private static NpcAgent Npc(Need food, int cold)
    {
        var npc = new NpcAgent("a", [food, new Need("cold", Level: cold)]);
        Assert.True(npc.Observe(new Experience(1, 0, "guest", "shiver", Importance)));
        return npc;
    }

    // 합치면 -90과 -70도 통과하고, 낮은 쪽이나 한쪽만 보면 -89가 막힌다.
    [Theory]
    [InlineData("food", 80, 50, 60, -89, "ready")]      // Serves가 더 높다.
    [InlineData("food", 80, 50, 60, -90, "no_motive")]
    [InlineData("food", 60, 50, 80, -89, "ready")]      // Aim.Need가 더 높다.
    [InlineData("food", 60, 50, 80, -90, "no_motive")]
    [InlineData("food", 80, 90, 60, -69, "ready")]      // 더 높아도 급하지 않으면 세지 않는다.
    [InlineData("food", 80, 90, 60, -70, "no_motive")]
    [InlineData("cold", 0, 50, 60, -69, "ready")]       // 같은 욕구를 가리킨다.
    [InlineData("cold", 0, 50, 60, -70, "no_motive")]
    public void OnlyTheHighestPressingNeedIsCounted(string serves, int food, int threshold, int cold, int rule, string reason)
    {
        using var npc = Npc(new Need("food", threshold, food), cold);
        var plan = npc.Decide([Fetch(rule, serves)], new Dictionary<string, int> { ["warm"] = 0 });
        var fetch = Assert.Single(plan.Decision.Trace).Evaluation;
        Assert.Equal((reason, reason == "ready" ? "fetch" : null), (fetch.Reason, plan.Selected?.Id));
        if (reason == "ready") Assert.Equal(1, fetch.Score);
    }

    [Theory]
    [InlineData(-69, "ready")]
    [InlineData(-70, "no_motive")]
    public void AnAimsNeedIsAMotiveWhileAnotherNeedIsTheGoalButAddsNoScore(int rule, string reason)
    {
        using var npc = Npc(new Need("food", Level: 90), cold: 60);
        var eat = new Opportunity("eat", "table", new Goal("day", 0), _ => Evaluation.Allow(0, "free"),
            new ActionPolicy(1) { Serves = new Relief("food", 80) });
        var plan = npc.Decide([Fetch(rule, serves: null), eat], new Dictionary<string, int> { ["warm"] = 0 });
        var fetch = plan.Decision.Trace.Single(t => t.Id == "fetch").Evaluation;
        Assert.Equal((reason, "eat", "food"), (fetch.Reason, plan.Selected?.Id, npc.CurrentGoal?.Need));
        if (reason == "ready") Assert.Equal((rule + Importance, 0), (fetch.Score, plan.Scores["fetch"].Need));
    }

    // 다툼은 -45, 높은 욕구는 80이다. 규칙 -34면 합계가 1, -35면 0이다.
    [Theory]
    [InlineData(80, 60, false, -34, "ready")]       // Serves가 더 높다.
    [InlineData(80, 60, false, -35, "conflict")]
    [InlineData(60, 80, false, -34, "ready")]       // Aim.Need가 더 높다.
    [InlineData(60, 80, false, -35, "conflict")]
    [InlineData(80, 60, true, -34, "ready")]
    [InlineData(80, 60, true, -35, "conflict")]
    [InlineData(60, 80, true, -34, "ready")]
    [InlineData(60, 80, true, -35, "conflict")]
    public void AnOpenQuarrelIsWeighedAgainstOnlyTheHighestPressingNeed(int food, int cold, bool ordered, int rule, string reason)
    {
        using var b = new NpcAgent("b");
        var job = new Opportunity("carry", "pots", new Goal("day", 0), _ => Evaluation.Allow(30, "free"), new ActionPolicy(1));
        Assert.True(b.TryStart(b.Decide([job], request: "carry", requester: "a"), _ => true));
        Assert.True(b.TryFail(b.CurrentToken, "dropped"));
        using var npc = new NpcAgent("a", [new Need("food", Level: food), new Need("cold", Level: cold)]);
        Assert.Equal(DeedEffect.Broken, npc.ObserveDeed(1, b.LastDeed!, 45));
        npc.Decide([]);
        Assert.Equal(food > cold ? "food" : "cold", npc.CurrentGoal!.Need);

        var world = new Dictionary<string, int> { ["warm"] = 0 };
        var option = Fetch(rule, "food") with { Incident = null };
        var plan = ordered ? npc.Decide([option], world, request: "fetch", requester: "b")
            : npc.Decide([option with { Partner = "b" }], world);
        var fetch = Assert.Single(plan.Decision.Trace).Evaluation;
        Assert.Equal((reason, reason == "ready" ? "fetch" : null), (fetch.Reason, plan.Selected?.Id));
        if (reason == "ready") Assert.Equal((1, -45, 80), (fetch.Score, plan.Scores["fetch"].Bond, plan.Scores["fetch"].Need));
        if (ordered) Assert.Equal(reason == "ready" ? CommandResult.Accepted : CommandResult.Refused, plan.Decision.Command);
    }
}
