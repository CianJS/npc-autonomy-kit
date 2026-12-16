namespace Npc.Decision;

/// <summary>입력 한 건을 평가한다. NPC, 게임, 호출 간에 상태를 공유하지 않는다.</summary>
public sealed class Decider : IDecider
{
    public Decision Decide(NpcInput input, IReadOnlyList<IActionRule> rules)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentException.ThrowIfNullOrWhiteSpace(input.NpcId);
        ArgumentNullException.ThrowIfNull(input.Facts);
        ArgumentNullException.ThrowIfNull(input.Memories);
        ArgumentNullException.ThrowIfNull(rules);

        // 모든 ID 검사를 마친 후에만 게임별 규칙을 호출한다.
        var sorted = new SortedDictionary<string, IActionRule>(StringComparer.Ordinal);
        foreach (var rule in rules)
        {
            ArgumentNullException.ThrowIfNull(rule);
            var id = rule.Id;
            if (string.IsNullOrWhiteSpace(id) || !sorted.TryAdd(id, rule))
                throw new ArgumentException($"Invalid or duplicate action ID: '{id}'.", nameof(rules));
        }

        var trace = new List<Trace>(sorted.Count);
        Trace? best = null;
        Trace? requested = null;
        foreach (var (id, rule) in sorted)
        {
            var evaluation = rule.Evaluate(input);
            if (evaluation is null || !Enum.IsDefined(evaluation.Status)
                || string.IsNullOrWhiteSpace(evaluation.Reason))
                throw new InvalidOperationException($"Invalid evaluation from '{id}'.");

            var row = new Trace(id, evaluation);
            trace.Add(row);
            if (id == input.RequestedId)
                requested = row;

            // 동점이면 먼저 평가한 Ordinal 최소 ID를 유지한다. 음수 점수도 허용한다.
            if (evaluation.Status == Eligibility.Allowed &&
                (best is null || evaluation.Score > best.Evaluation.Score))
                best = row;
        }

        var command = requested?.Evaluation.Status switch
        {
            Eligibility.Allowed => CommandResult.Accepted,
            Eligibility.Refused => CommandResult.Refused,
            Eligibility.Blocked => CommandResult.Unavailable,
            _ => input.RequestedId is null ? CommandResult.None : CommandResult.Unavailable
        };

        var selected = command == CommandResult.Accepted ? requested : best;
        var reason = input.RequestedId is null
            ? selected?.Evaluation.Reason ?? "no_action"
            : requested?.Evaluation.Reason ?? "unknown_request";

        return new Decision(input.NpcId, input.Revision, selected?.Id, command, reason, trace.AsReadOnly());
    }
}
