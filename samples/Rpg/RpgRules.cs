using Npc.Decision;

namespace Samples.Rpg;

public static class RpgRules
{
    public static IReadOnlyList<IActionRule> All { get; } = Array.AsReadOnly<IActionRule>(
    [
        Rule("follow", _ => Evaluation.Allow(40, "follow")),
        Rule("rest", input => input.Facts["fatigue"] >= 60
            ? Evaluation.Allow(input.Facts["fatigue"], "rest")
            : Evaluation.Block("inactive")),
        Rule("cross", Cross),
        Rule("suggest", input => RefusalEvidence(input) is not null
            ? Evaluation.Allow(120, "suggest")
            : Evaluation.Block("inactive"))
    ]);

    // 선택 확장. 기본 후보 목록과 기존 검증 데이터는 바꾸지 않는다.
    public static IActionRule Scout { get; } = Rule("scout", input =>
        input.Facts["open"] == 0 && input.RequestedId is null
            ? Evaluation.Allow(55, "check_detour")
            : Evaluation.Block("inactive"));

    private static IActionRule Rule(string id, Func<NpcInput, Evaluation> evaluate) =>
        new ActionRule(id, input =>
        {
            var f = input.Facts;
            if (!f.TryGetValue("open", out int open) || !f.TryGetValue("trust", out int trust)
                || !f.TryGetValue("fatigue", out int fatigue))
                return Evaluation.Block("missing_fact");
            if (open is not (0 or 1) || trust is < 0 or > 100 || fatigue is < 0 or > 100)
                return Evaluation.Block("invalid_fact");
            return evaluate(input);
        });

    private static Evaluation Cross(NpcInput input)
    {
        if (input.RequestedId != "cross")
            return Evaluation.Block("inactive");
        if (input.Facts["open"] == 0)
            return Evaluation.Block("blocked_path");

        var evidence = RefusalEvidence(input);
        return evidence is not null
            ? Evaluation.Refuse("left_behind", evidence)
            : Evaluation.Allow(50, "cross");
    }

    private static string? RefusalEvidence(NpcInput input)
    {
        if (input.RequestedId != "cross" || input.Facts["open"] == 0 || input.Facts["trust"] >= 40)
            return null;

        // 사건 ID가 아닌 관찰 순서가 시간순이다.
        return input.Memories.LastOrDefault(m => m is { Kind: "left", SubjectId: "player" })?.EventId;
    }
}
