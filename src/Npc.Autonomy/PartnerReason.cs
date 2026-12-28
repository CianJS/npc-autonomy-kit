using Npc.Decision;
using Npc.Execution;
using Npc.Memory;

namespace Npc.Autonomy;

/// <summary>
/// PassedOver 대신 Partner를 고르게 한 기억의 종류. Kind는 PassedOver가 이 NPC에게 직접 한 미해결 Experience의 종류이고, Points는 성격이 그 종류로 뺀 점수다.
/// EventId는 그 사건 하나만 없었어도 PassedOver를 골랐을 때만 있다. 같은 일이 되풀이되어 어느 하나의 탓이라고 할 수 없으면 null이며, 이때는 Kind 전체가 이유다.
/// 내부 설명용이며 대사에는 게임이 붙인 이름만 쓴다.
/// </summary>
public sealed record PartnerReason(string ActionId, string Partner, string PassedOver, string Kind, long? EventId, int Points);

/// <summary>
/// “왜 나 말고 그 사람이야?”에 답할 자료. Chosen은 NPC가 실제로 고른 후보의 ID여야 하며, 하는 일이 있으면 Execution.Current.ActionId를 넣는다.
/// Options는 고를 때처럼 빠짐없이 만든 후보다. 표시할 때는 그때의 후보로 새로 만든다. Chosen은 믿지 않고 요청과 표시 때마다 다시 확인하므로 저장하지 않는다.
/// </summary>
public sealed record PartnerQuestion(string Chosen, IReadOnlyList<Opportunity> Options)
{
    public IReadOnlyDictionary<string, int>? Facts { get; init; }
    /// <summary>후보의 평가 함수가 모르는 마지막 허락. INpcWorld.Allows나 Pursue의 valid와 같은 것을 넣는다.</summary>
    public Func<Activity, bool>? Allows { get; init; }
}

public sealed partial class NpcAgent
{
    /// <summary>
    /// chosen이 지금도 실제 선택이고, passedOver와의 한 가지 기억만 없었다면 passedOver를 골랐을 때 그 기억을 돌려준다.
    /// 둘만 견주지 않고 모든 후보로 실제 판단을 두 번 한다. 다른 후보가 앞서거나, 다른 일을 하고 있거나, 명령받은 일이거나, 규칙이나 valid가 막았거나,
    /// ID가 겹치거나, 여러 단계 계획의 후보이거나, 여러 종류의 이유가 겹쳤거나, 이미 해결됐으면 null이다.
    /// 읽기만 하므로 먼저 받아 둔 Plan도 그대로 시작할 수 있다. 맡고도 어긴 약속은 SpeechCueKind.Conflict로 말한다.
    /// </summary>
    public PartnerReason? WhyNot(string passedOver, string chosen, IReadOnlyList<Opportunity> options,
        IReadOnlyDictionary<string, int>? facts = null, Func<Activity, bool>? valid = null)
    {
        EnsureAlive();
        ArgumentException.ThrowIfNullOrWhiteSpace(passedOver);
        ArgumentException.ThrowIfNullOrWhiteSpace(chosen);
        ArgumentNullException.ThrowIfNull(options);
        var index = new Dictionary<string, Opportunity>(options.Count, StringComparer.Ordinal);
        bool ambiguous = false;
        foreach (var option in options)
        {
            Check(option, nameof(options));
            ambiguous |= !index.TryAdd(option.Id, option);
        }
        static bool Planned(Opportunity option) => option.Step != null || option.Goal.Aim != null;
        if (_persona == null || ambiguous || !index.TryGetValue(chosen, out var taken) || Planned(taken) ||
            taken.Partner is not { } partner || partner == passedOver) return null;
        var current = Execution.Current;
        if (Execution.Pending is { RequestedId: not null } || current != null &&
            (current.Command != CommandResult.None || current.ActionId != chosen || current.TargetId != taken.TargetId)) return null;
        // 계획의 단계는 경로를 따지지 않고 견준다. 경쟁자를 더 세울 뿐이어서 없는 이유를 만들지 않는다. 다만 욕구의 목표가 걸리면 알 수 없다.
        if (options.Any(o => Planned(o) && Needs.Any(n => n.Pressing && Helps(o, n.Id)))) return null;

        Evaluation Open(Opportunity option, NpcInput input)
        {
            bool running = current != null && option.Id == current.ActionId && option.TargetId == current.TargetId;
            var evaluation = Gate(running ? AsStarted(option, current!) : option, input);
            return evaluation.Status != Eligibility.Allowed || valid == null || valid(running ? current! : Attempt(option, evaluation))
                ? evaluation : Evaluation.Block("invalid");
        }
        var input = Read(0, null, facts);
        var open = Hold(options.Select(o => (IActionRule)new ActionRule(o.Id, i => Open(o, i))).ToArray(), id => index[id].TargetId, current);
        var drive = Needs.Count == 0 ? null : ChooseNeed(options, open, input, DefaultMargin);
        var rows = open.Select(rule => (Option: index[rule.Id], Evaluation: rule.Evaluate(input))).Select(row => (row.Option, Evaluation:
            row.Evaluation.Status != Eligibility.Allowed ? row.Evaluation
                : row.Evaluation with { Score = checked((int)Rate(row.Option, row.Evaluation, drive, row.Option.Partner).Total) })).ToArray();
        // 그 기억이 passedOver의 후보에서 뺀 점수를 돌려주고 같은 규칙으로 다시 고른다.
        Opportunity? Winner(int returned) => Decider.Decide(input, rows.Select(row => (IActionRule)new ActionRule(row.Option.Id, _ =>
            row.Option.Partner == passedOver && row.Evaluation.Status == Eligibility.Allowed
                ? row.Evaluation with { Score = checked(row.Evaluation.Score + returned) } : row.Evaluation)).ToArray()).SelectedId is { } id ? index[id] : null;
        bool Turns(int returned) => Winner(returned) is { } other && other.Partner == passedOver && other.Goal.Id == taken.Goal.Id && !Planned(other);
        if (Winner(0) != taken) return null;

        PartnerReason? reason = null;
        foreach (var kind in _persona.Traits.SelectMany(t => t.Memories.Keys).Distinct(StringComparer.Ordinal).OrderBy(k => k, StringComparer.Ordinal))
        {
            if (kind == BrokenDeed) continue;
            int Lost(int weight) => _persona.Traits.Sum(t => t.Memories.TryGetValue(kind, out int value) ? value * weight / 100 : 0);
            // Weight처럼 가장 큰 하나만 점수에 들어간다. 그 하나를 빼면 다음으로 큰 것이 대신한다.
            var events = SpeakableMemories(passedOver).Where(e => e.Kind == kind).OrderByDescending(e => e.Importance).ToArray();
            if (events.Length == 0) continue;
            int points = Lost(events[0].Importance);
            if (points >= 0 || !Turns(-points)) continue;
            // 다른 종류도 혼자서 결과를 가르면 크기나 순서로 하나를 골라 탓하지 않는다.
            if (reason != null) return null;
            int rest = events.Length == 1 ? 0 : Lost(events[1].Importance);
            reason = new(chosen, partner, passedOver, kind, Turns(rest - points) ? events[0].Id : null, points);
        }
        return reason;
    }

    // 듣는 사람이 밀려난 당사자일 때만 말한다. 이유가 없거나 숨겼으면 null이고, 지어낼 수 있는 자유 생성으로 넘기지 않는다.
    private SpeechFact? GroundChoice(PartnerQuestion question, SpeechScene scene)
    {
        if (WhyNot(scene.Listener, question.Chosen, question.Options, question.Facts, question.Allows) is not { } why) return null;
        var subject = new SpeechSubject(SpeechSubjectKind.Memory, why.Kind, why.PassedOver) { EventId = why.EventId };
        if (scene.Facts!.Label(subject) is not { } reason) return null;
        return new(new(why.ActionId, why.Partner, 0, why.Kind, subject, why.EventId, null), RequestAnswer.Decline, reason, reason, false, false)
            { Why = true, Choice = true, Instead = scene.Facts.Label(new(SpeechSubjectKind.Partner, why.Partner))?.Name };
    }
}
