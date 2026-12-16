using Npc.Decision;

namespace Samples.Cafe;

public static class CafeRules
{
    public static IReadOnlyList<IActionRule> All { get; } = Array.AsReadOnly<IActionRule>(
    [
        Rule("serve", Serve),
        Rule("handoff", input => input.RequestedId == "serve"
            && input.Facts["customer"] == 1 && input.Facts["fatigue"] >= 90
            ? Evaluation.Allow(120, "handoff")
            : Evaluation.Block("inactive")),
        Rule("rest", input => input.Facts["fatigue"] >= 60
            ? Evaluation.Allow(input.Facts["fatigue"], "rest")
            : Evaluation.Block("inactive")),
        Rule("tidy", _ => Evaluation.Allow(30, "tidy"))
    ]);

    private static IActionRule Rule(string id, Func<NpcInput, Evaluation> evaluate) =>
        new ActionRule(id, input =>
        {
            var f = input.Facts;
            if (!f.TryGetValue("customer", out int customer) || !f.TryGetValue("duty", out int duty)
                || !f.TryGetValue("fatigue", out int fatigue))
                return Evaluation.Block("missing_fact");
            if (customer is not (0 or 1) || duty is < 0 or > 100 || fatigue is < 0 or > 100)
                return Evaluation.Block("invalid_fact");
            return evaluate(input);
        });

    private static Evaluation Serve(NpcInput input)
    {
        if (input.Facts["customer"] == 0)
            return Evaluation.Block("no_customer");
        if (input.Facts["fatigue"] >= 90)
            return Evaluation.Refuse("exhausted");
        return Evaluation.Allow(60 + input.Facts["duty"] / 5, "serve");
    }
}
