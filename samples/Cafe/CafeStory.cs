using Npc.Decision;
using Samples.Shared;

namespace Samples.Cafe;

public static class CafeStory
{
    public static Actor Observe(Actor actor, WorldEvent occurrence) => actor.Observe(occurrence, e =>
        (e.Kind, e.Resolves) switch
        {
            ("covered", null) => new(75, 15, new("gratitude", 60, 10), Lifetime: 24),
            ("missed_shift", null) => new(85, -30, Lifetime: 48),
            _ => throw new ArgumentException("Unknown shift event.")
        });

    private static readonly IActionRule[] Rules =
    [
        .. CafeRules.All,
        new ActionRule("help", input =>
        {
            if (input.Facts["fatigue"] >= 90) return Evaluation.Block("exhausted");
            if (input.Facts["trust"] < 60) return Evaluation.Block("low_trust");
            var cause = input.Memories.LastOrDefault();
            if (cause is null) return Evaluation.Block("no_recent_help");
            return new Evaluation(Eligibility.Allowed, 55 + input.Facts["gratitude"] / 2, "return_favor", cause.EventId);
        })
    ];

    // 손님이 대기 중이고 동료도 도움이 필요한 상황에서 다음 업무를 고른다.
    public static Decision Choose(Actor actor, long revision, string colleague, int fatigue = 70)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(fatigue);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(fatigue, 100);
        var facts = new Dictionary<string, int>
        {
            ["customer"] = 1, ["duty"] = 50, ["fatigue"] = fatigue,
            ["trust"] = actor.Trust.Get(colleague), ["gratitude"] = actor.Emotions.Get(colleague, "gratitude")
        };
        var input = new NpcInput(actor.Id, revision, null, facts, actor.Recall(colleague, "covered"));
        return new Decider().Decide(input, Rules);
    }

    public static void Run()
    {
        var employee = new Actor("A");
        long revision = 0;
        void Show(string label, string colleague)
        {
            var d = Choose(employee, ++revision, colleague);
            var help = d.Trace.Single(x => x.Id == "help").Evaluation;
            Console.WriteLine($"[{label}] A→{colleague} 신뢰={employee.Trust.Get(colleague)} " +
                $"고마움={employee.Emotions.Get(colleague, "gratitude")} 행동={d.SelectedId} " +
                $"도움 점수={help.Score} ({help.Reason}) 근거={help.EvidenceId ?? "-"}");
        }

        Show("교대 전", "B");
        employee = Observe(employee, new(1, 1, "covered", "B", ["A"]));
        Show("B가 대신 일해준 직후", "B");
        Show("관련 없는 동료", "C");
        employee = Actor.Load(employee.Save()).AdvanceTo(7);
        Show("감정이 가라앉은 뒤", "B");
        employee = employee.AdvanceTo(25);
        Show("기억 만료 후", "B");
    }
}
