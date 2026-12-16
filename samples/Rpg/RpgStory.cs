using Npc.Decision;
using Samples.Shared;

namespace Samples.Rpg;

public static class RpgStory
{
    // 이 게임은 1틱이 게임 속 한 시간이다. 신뢰와 순간적인 분노는 별도로 다룬다.
    public static Actor Observe(Actor actor, WorldEvent occurrence) => actor.Observe(occurrence, e =>
        (e.Kind, e.Resolves) switch
        {
            ("left", null) => new(95, -20, new("anger", 90, 15), Lifetime: 168),
            ("waited", null) => new(60, 15, Lifetime: 72),
            ("reconciled", long id) when actor.Journal.History.Any(x =>
                x.Event.Id == id && x.Event.Kind == "left") => new(70, Emotion: new("anger", -30, 15), Lifetime: 48),
            _ => throw new ArgumentException("Unknown event or invalid reconciliation.")
        });

    private static readonly IActionRule[] Rules =
    [
        .. RpgRules.All,
        new ActionRule("talk", input => input.RequestedId != "talk" ? Evaluation.Block("inactive")
            : input.Facts["anger"] >= 60 ? Evaluation.Refuse("angry") : Evaluation.Allow(50, "talk")),
        new ActionRule("cool_off", input => input.RequestedId == "talk" && input.Facts["anger"] >= 60
            ? Evaluation.Allow(110, "needs_space") : Evaluation.Block("inactive"))
    ];

    public static Decision Choose(Actor actor, long revision, string? request, bool open = true)
    {
        var facts = new Dictionary<string, int>
        {
            ["trust"] = actor.Trust.Get("player"), ["anger"] = actor.Emotions.Get("player", "anger"),
            ["fatigue"] = 20, ["open"] = open ? 1 : 0
        };
        var input = new NpcInput(actor.Id, revision, request, facts, actor.Recall("player", "left"));
        return new Decider().Decide(input, Rules);
    }

    public static void Run()
    {
        var ally = new Actor("ally");
        var absent = new Actor("other", initialTrust: 30);
        long revision = 0;
        void Show(string label, Actor actor, string command)
        {
            var d = Choose(actor, ++revision, command);
            var cause = d.Trace.Single(x => x.Id == command).Evaluation.EvidenceId;
            Console.WriteLine($"[{label}] {actor.Id} 신뢰={actor.Trust.Get("player")} " +
                $"분노={actor.Emotions.Get("player", "anger")} {command} → {d.Command} " +
                $"{d.SelectedId} ({d.Reason}) 근거={cause ?? "-"}");
        }

        Show("출발 전", ally, "cross");
        var left = new WorldEvent(1, 1, "left", "player", [ally.Id]);
        ally = Observe(ally, left);
        absent = Observe(absent, left);
        Show("혼자 남은 직후", ally, "talk");
        ally = Actor.Load(ally.Save()).AdvanceTo(25);
        Show("다음 날", ally, "talk");
        Show("다시 다리 앞", ally, "cross");
        Show("사건을 모르는 동료", absent.AdvanceTo(25), "cross");
        // 게임에서 화해가 성립한 경우에만 원인 사건을 해결한다. 제안만으로 처리하지 않는다.
        ally = Observe(ally, new(2, 26, "reconciled", "player", [ally.Id], Resolves: left.Id));
        Show("화해 후 같은 신뢰", ally, "cross");
        ally = Observe(ally, new(3, 27, "waited", "player", [ally.Id]));
        Show("약속을 지킨 뒤", ally, "cross");
    }
}
