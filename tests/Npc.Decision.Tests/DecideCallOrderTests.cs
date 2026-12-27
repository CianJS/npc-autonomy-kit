using Npc.Autonomy;
using Npc.Decision;
using Xunit;

namespace Tests;

// 단계가 있는 후보와 없는 후보를 섞어도 게임의 평가 함수를 부르는 순서와 횟수가 바뀌지 않아야 한다.
public sealed class DecideCallOrderTests
{
    private static (Plan Plan, string Calls) Decide(long startsAt)
    {
        var calls = new List<string>();
        var fire = new Goal("fire", 0, startsAt) { Aim = new Aim([new FactRange("warm")]) };
        var day = new Goal("day", 0);
        Opportunity Job(string id, Goal goal, int score, PlanStep? step = null) => new(id, null, goal, _ =>
        {
            calls.Add(id);
            return Evaluation.Allow(score, "ready");
        }) { Step = step };

        using var npc = new NpcAgent("a");
        var plan = npc.Decide([
            Job("work", day, 3),
            Job("light", fire, 0, new([new FactRange("wood")], [new FactChange("warm", 1)])),
            Job("alarm", day, 5),
            Job("chop", fire, 10, new([], [new FactChange("wood", 1)]))
        ], new Dictionary<string, int> { ["wood"] = 0, ["warm"] = 0 });
        return (plan, string.Join(" ", calls));
    }

    private static string Reasons(Plan plan) => string.Join(" ", plan.Decision.Trace.Select(t => $"{t.Id}:{t.Evaluation.Reason}"));

    // 판단은 ID 순이다. 처음 열린 단계에서 경로를 한 번 찾느라 chop 뒤에 단계 후보만 받은 순서로 다시 묻는다.
    [Fact]
    public void OnlyTheFirstOpenStepSearchesTheRouteAndPlainJobsAreAskedOnce()
    {
        var (plan, calls) = Decide(startsAt: 0);
        Assert.Equal("alarm chop light chop light work", calls);
        Assert.Equal("alarm:ready chop:ready light:not_next work:ready", Reasons(plan));
        Assert.Equal("chop", plan.Selected!.Id);
        Assert.Equal(["chop", "light"], plan.Routes["fire"]);
        Assert.Equal(["alarm", "chop", "work"], plan.Scores.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void StepsWhoseGoalHasNotBegunNeverSearchARoute()
    {
        var (plan, calls) = Decide(startsAt: 5);
        Assert.Equal("alarm work", calls);
        Assert.Equal("alarm:ready chop:goal_pending light:goal_pending work:ready", Reasons(plan));
        Assert.Equal("alarm", plan.Selected!.Id);
        Assert.Empty(plan.Routes);
    }
}
