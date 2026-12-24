using Npc.Autonomy;
using Npc.Decision;
using Npc.Execution;
using Npc.Memory;
using Xunit;

namespace Tests;

// docs/ports.md: Aim.Need가 급하면 모든 단계에 욕구 점수를 더하고, Serves는 마지막 단계에만 붙인다.
// 개입과 다툼은 그 합계가 0 이하일 때만 막는다.
public sealed class PlannedMotiveTests
{
    private const int Cold = 60, Importance = 10, Breach = 45;

    private static readonly Goal Warm = new("warm-up", 0) { Aim = new Aim([new FactRange("warm")], Need: "cold") };

    private static Dictionary<string, int> World() => new() { ["blanket"] = 0, ["warm"] = 0 };

    private static Opportunity Fetch(int rule, bool serves = false) => new("fetch", "shelf", Warm, _ => Evaluation.Allow(rule, "ready"),
        new ActionPolicy(1, Cooldown: 0) { Serves = serves ? new Relief("cold", 10) : null })
        { Step = new PlanStep([], [new FactChange("blanket", 1)]) };

    private static readonly Opportunity Wrap = new("wrap", "bed", Warm, _ => Evaluation.Allow(10, "ready"),
        new ActionPolicy(1, Cooldown: 0) { Serves = new Relief("cold", 80) })
        { Step = new PlanStep([new FactRange("blanket")], [new FactChange("warm", 1)]) };

    private static Opportunity Seen(Opportunity option) => option with { Incident = new Incident(1, Within: 9) };

    private static NpcAgent Shivering(int level = Cold)
    {
        var npc = new NpcAgent("a", [new Need("cold", Level: level)]);
        Assert.True(npc.Observe(new Experience(1, 0, "guest", "shiver", Importance)));
        return npc;
    }

    private static NpcAgent LetDownByB()
    {
        using var b = new NpcAgent("b");
        var job = new Opportunity("carry", "pots", new Goal("day", 0), _ => Evaluation.Allow(30, "free"), new ActionPolicy(1));
        Assert.True(b.TryStart(b.Decide([job], request: "carry", requester: "a"), _ => true));
        Assert.True(b.TryFail(b.CurrentToken, "dropped"));
        var npc = new NpcAgent("a", [new Need("cold", Level: Cold)]);
        Assert.Equal(DeedEffect.Broken, npc.ObserveDeed(1, b.LastDeed!, Breach));
        return npc;
    }

    private static Evaluation Of(Plan plan, string id) => plan.Decision.Trace.Single(t => t.Id == id).Evaluation;

    [Theory]
    [InlineData("no incident", false)]
    [InlineData("no incident", true)]
    [InlineData("serves", false)]
    [InlineData("serves", true)]
    [InlineData("goal need", false)]
    [InlineData("goal need", true)]
    public void TheSameTotalStartsWhicheverWayTheNeedCounts(string shape, bool pursue)
    {
        // 사건이 없으면 중요도만큼 규칙 점수를 올려 합계를 맞춘다.
        var fetch = shape == "no incident" ? Fetch(-20 + Importance) : Seen(Fetch(-20, serves: shape == "serves"));
        using var npc = Shivering();
        var plan = pursue ? npc.Pursue([fetch, Wrap], _ => true, World()).Plan! : npc.Decide([fetch, Wrap], World());
        Assert.Equal(("ready", 50, "fetch"), (Of(plan, "fetch").Reason, Of(plan, "fetch").Score, plan.Selected?.Id));
        Assert.Equal((Cold, "cold"), (plan.Scores["fetch"].Need, npc.CurrentGoal!.Need));
        Assert.Equal(["fetch", "wrap"], plan.Routes["warm-up"]);
        if (pursue) Assert.Equal("fetch", npc.Execution.Current!.ActionId);
    }

    // 급한 욕구는 Serves와 Aim.Need가 함께 가리켜도 한 번만 센다. 두 번 세면 -70도 통과한다.
    [Theory]
    [InlineData("serves", -69, "ready")]
    [InlineData("serves", -70, "no_motive")]
    [InlineData("goal need", -69, "ready")]
    [InlineData("goal need", -70, "no_motive")]
    public void OnlyATotalAboveZeroIsAMotive(string shape, int rule, string reason)
    {
        using var npc = Shivering();
        var plan = npc.Decide([Seen(Fetch(rule, serves: shape == "serves")), Wrap], World());
        Assert.Equal((reason, reason == "ready" ? "fetch" : null), (Of(plan, "fetch").Reason, plan.Selected?.Id));
    }

    [Theory]
    [InlineData(50, -20, "ready")]
    [InlineData(49, -20, "no_motive")]
    [InlineData(49, 0, "need_quiet")]
    public void TheGoalsNeedIsAMotiveOnlyWhilePressing(int level, int rule, string reason)
    {
        using var npc = Shivering(level);
        var plan = npc.Decide([Seen(Fetch(rule)), Wrap], World());
        Assert.Equal((reason, reason == "ready" ? "fetch" : null), (Of(plan, "fetch").Reason, plan.Selected?.Id));
    }

    [Theory]
    [InlineData("serves")]
    [InlineData("goal need")]
    public void ALaterInterventionKeepsItsPlaceInTheRoute(string shape)
    {
        var wrap = Seen(Wrap) with { Evaluate = _ => Evaluation.Allow(-20, "ready") };
        if (shape == "goal need") wrap = wrap with { Policy = new ActionPolicy(1, Cooldown: 0) };
        using var npc = Shivering();
        var plan = npc.Decide([Fetch(10), wrap], World());
        Assert.Equal(("ready", "not_next", "fetch"), (Of(plan, "fetch").Reason, Of(plan, "wrap").Reason, plan.Selected?.Id));
    }

    [Theory]
    [InlineData("serves")]
    [InlineData("goal need")]
    public void AnOrderedInterventionCountsTheGoalsNeed(string shape)
    {
        using var npc = Shivering();
        npc.Decide([]);
        Assert.Equal("cold", npc.CurrentGoal!.Need);
        var plan = npc.Decide([Seen(Fetch(-20, serves: shape == "serves")), Wrap], World(), request: "fetch", requester: "player");
        Assert.Equal((CommandResult.Accepted, "ready", "fetch"), (plan.Decision.Command, Of(plan, "fetch").Reason, plan.Selected?.Id));
    }

    // 신뢰는 5로 떨어져 -45다. 규칙 -14면 합계가 1, -15면 0이다.
    [Theory]
    [InlineData("serves", false, -14, "ready")]
    [InlineData("serves", false, -15, "conflict")]
    [InlineData("goal need", false, -14, "ready")]
    [InlineData("goal need", false, -15, "conflict")]
    [InlineData("serves", true, -14, "ready")]
    [InlineData("serves", true, -15, "conflict")]
    [InlineData("goal need", true, -14, "ready")]
    [InlineData("goal need", true, -15, "conflict")]
    public void AQuarrelIsWeighedAgainstTheGoalsNeed(string shape, bool ordered, int rule, string reason)
    {
        using var npc = LetDownByB();
        npc.Decide([]);
        Assert.Equal("cold", npc.CurrentGoal!.Need);
        var fetch = Fetch(rule, serves: shape == "serves");
        var plan = ordered ? npc.Decide([fetch, Wrap], World(), request: "fetch", requester: "b")
            : npc.Decide([fetch with { Partner = "b" }, Wrap], World());
        Assert.Equal((reason, reason == "ready" ? "fetch" : null), (Of(plan, "fetch").Reason, plan.Selected?.Id));
        if (reason == "ready") Assert.Equal((1, -Breach), (Of(plan, "fetch").Score, plan.Scores["fetch"].Bond));
        if (ordered) Assert.Equal(reason == "ready" ? CommandResult.Accepted : CommandResult.Refused, plan.Decision.Command);
    }
}
