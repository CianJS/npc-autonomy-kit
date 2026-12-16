using Npc.Execution;
using Npc.Memory;
using Npc.Decision;
using Samples.Shared;

namespace Samples.Rpg;

public static class RpgStory
{
    // 이 게임은 1틱이 게임 속 한 시간이다. 신뢰와 순간적인 분노는 별도로 다룬다.
    public static Actor Observe(Actor actor, WorldEvent occurrence) =>
        actor.Observe(occurrence, e =>
        {
            var role = e.Perspective(actor.Id);
            var cause = actor.Journal.History.FirstOrDefault(x => x.Event.Id == e.Resolves);
            return (e.Kind, e.Resolves, role) switch
            {
                ("left", null, PerceptionType.Direct) => new(95, -20, new("anger", 90, 15), Lifetime: 168),
                ("left", null, PerceptionType.Witness) => new(60, -5, new("anger", 15, 5), Lifetime: 72),
                ("left", null, _) => new(25, Lifetime: 24),
                ("waited", null, PerceptionType.Direct) => new(60, 15, Lifetime: 72),
                ("waited", null, _) => new(30, Lifetime: 24),
                ("reconciled", not null, _) when cause == null || cause.Event.Kind == "left" =>
                    new(70, Emotion: role == PerceptionType.Direct ? new("anger", -30, 15) : null, Lifetime: 48),
                _ => throw new ArgumentException("Unknown event or invalid reconciliation.")
            };
        });

    private static readonly IActionRule[] Rules =
    [
        .. RpgRules.All,
        new ActionRule("talk", input => input.RequestedId != "talk" ? Evaluation.Block("inactive")
            : input.Facts["anger"] >= 60 ? Evaluation.Refuse("angry",
                input.Memories.LastOrDefault(m => m.Kind == "anger")?.EventId) : Evaluation.Allow(50, "talk")),
        new ActionRule("cool_off", input => input.RequestedId == "talk" && input.Facts["anger"] >= 60
            ? Evaluation.Allow(110, "needs_space") : Evaluation.Block("inactive"))
    ];

    public static Decision Choose(Actor actor, long revision, string? request, bool open = true, ActionRunner? runner = null)
    {
        var facts = new Dictionary<string, int>
        {
            ["trust"] = actor.Trust.Get("player"), ["anger"] = actor.Emotions.Get("player", "anger"),
            ["fatigue"] = 20, ["open"] = open ? 1 : 0
        };
        var memories = actor.Recall("player", "left").ToList();
        var anger = actor.Emotions.Active.FirstOrDefault(f => f.SubjectId == "player" && f.Kind == "anger");
        if (anger?.SourceEventId is long id)
            memories.Add(new(FormattableString.Invariant($"E{id}"), "anger", "player"));
        var input = new NpcInput(actor.Id, revision, request, facts, memories);
        return new Decider().Decide(input, runner?.Filter(Rules, "bridge") ?? Rules);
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

    public static void RunLifecycle()
    {
        var ally = new Companion("ally");
        var witness = new Companion("witness");
        var listener = new Companion("listener");
        var incident = new WorldEvent(1, 1, "left", "player", ["witness"], TargetId: "ally",
            Listeners: ["listener"], LocationId: "bridge");
        foreach (var npc in new[] { ally, witness, listener })
        {
            npc.Receive(incident);
            var role = npc.Actor.Journal.History.Single().Event.Perception;
            Console.WriteLine($"[{role}] 신뢰={npc.Actor.Trust.Get("player")} 다리 건너기={npc.Plan("cross").Command}");
        }
        if (!ally.TryStart(ally.Reevaluate()) || !ally.AwaitingConsent)
            throw new InvalidOperationException("동행 제안이 필요함");
        var before = ally.Runner.CurrentToken;
        var restored = Companion.Load(ally.Save());
        if (!restored.AwaitingConsent || restored.TryApprove(before) || !restored.TryApprove(restored.Runner.CurrentToken))
            throw new InvalidOperationException("승인 상태 오류");
        restored.AdvanceTo(2);
        if (!restored.TryPause(restored.Runner.CurrentToken)) throw new InvalidOperationException("중단 실패");
        restored.AdvanceTo(12);
        Console.WriteLine($"[복원 후 승인·중단] 남은 시간={restored.Runner.State.Suspended!.Remaining}틱");
        if (!restored.TryResume(restored.Runner.SuspendedToken)) throw new InvalidOperationException("재개 실패");
        var token = restored.Runner.CurrentToken;
        restored.AdvanceTo(13);
        if (!restored.TryComplete(token) || restored.TryComplete(token)) throw new InvalidOperationException("완료 오류");
        Console.WriteLine($"[동행 완료] {restored.Runner.State.Last!.Status}  중복 실행 차단");
    }
}
