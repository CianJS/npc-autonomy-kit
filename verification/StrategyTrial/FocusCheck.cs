using Npc.Autonomy;

// 같은 게임 자료와 배우로 두 모드를 비교한다. 후보를 미리 줄이거나 정답 순서를 제공하지 않는다.
internal static class FocusCheck
{
    public static async Task<int> Run(Case[] games)
    {
        if (games.Select(c => c.Name).Distinct().Count() != 7 || games.Any(c => c.Perturb == null)) return 2;
        foreach (var extra in new[] { 0, 4, 8 })
        {
            int before = 0, after = 0, total = 0, originalBefore = 0, originalAfter = 0;
            foreach (var game in games)
            foreach (bool changed in new[] { false, true })
            foreach (var actor in extra == 8 ? Enumerable.Range(0, 8).Select(i => "held" + i).Prepend("trial") : ["trial"])
            {
                var item = AddWork(game, extra);
                var baseline = await Play(item, changed, actor, false);
                var focused = await Play(item, changed, actor, true);
                if (baseline != null) before++;
                if (focused != null) after++;
                if (actor == "trial")
                {
                    if (baseline != null) originalBefore++;
                    if (focused != null) originalAfter++;
                }
                total++;
                if (focused == null || baseline != null && focused != baseline)
                {
                    Console.WriteLine($"FOCUS_FAIL game={game.Name} changed={changed} actor={actor} extra={extra} before={baseline} after={focused}");
                    return 1;
                }
            }
            Console.WriteLine($"FOCUS_CONFIRMED extra={extra} before={before} after={after} total={total} original={originalBefore}->{originalAfter} cases={games.Length * 2}");
        }
        return 0;
    }

    private static async Task<string?> Play(Case item, bool changed, string actor, bool focus)
    {
        var scene = new Scene(item with { Aim = item.Aim with { FocusSearch = focus } }, changed, actor);
        using var npc = scene.NewAgent();
        using var advisor = new StrategyAdvisor(planWhenDeferred: true);
        var request = scene.Ask(npc, scene.Regular, advisor, spareTime: false, memory: new(scene.Name, actor)).Request
            ?? throw new InvalidOperationException("No request");
        await request.Ready;
        var result = Follower.Run(new World(scene), npc, request, Control.Live);
        if (!request.FromPlanner || result is not { Sound: true } ||
            request.Outcome is not (StrategyOutcome.Proposed or StrategyOutcome.NoIdea) ||
            !result.Success && (request.Outcome != StrategyOutcome.NoIdea || result.World.Events != 0))
            throw new InvalidOperationException($"Invalid run {scene.Name} {request.Outcome} {result?.State}");
        return result.Success ? string.Join(",", request.Steps.Select(p => $"{p.Id}/{p.TargetId}/{p.Step.Cost}")) : null;
    }

    private static Case AddWork(Case game, int count)
    {
        var facts = new Dictionary<string, int>(game.Facts);
        var names = new Dictionary<string, string>(game.Names);
        var work = game.Extras.ToList();
        for (int i = 0; i < count; i++)
        {
            string id = "side" + i;
            facts.Add(id, 0);
            names.Add(id, "정리 여부 " + i);
            work.Add(new(id, null, "정리 " + i, new([new(id, 0, 0)], [new(id, 1, true)])));
        }
        return game with { Facts = facts, Names = names, Extras = work };
    }
}
