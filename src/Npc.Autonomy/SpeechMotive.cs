using Npc.Decision;
using Npc.Execution;
using Npc.Memory;

namespace Npc.Autonomy;

/// <summary>NPC가 말할 이유. 상대가 어긴 약속, 스스로 세운 목표, 지금 하는 일 순으로 먼저 고른다.</summary>
public enum SpeechCueKind { Conflict, Goal, Work }

/// <summary>
/// 이 NPC가 실제로 가진 동기 하나. 게임이 공개할 문장으로 바꾸며 ID는 모델에 보내지 않는다.
/// Id는 어긴 행동, 욕구, 하는 행동의 ID다. Since는 같은 일이 다시 생긴 것을 구별하는 값으로 각각 어긴 사건의 순번, 목표를 세운 시각, 일의 순번이다.
/// </summary>
public sealed record SpeechCue(SpeechCueKind Kind, string Id, string? TargetId, long Since)
{
    /// <summary>부탁이나 명령을 받아들여 하는 일이면 부탁한 쪽이다.</summary>
    public string? RequesterId { get; init; }
}

/// <summary>한 상대에게 이미 말한 동기. NPC와 함께 저장되어 불러온 뒤에도 같은 말을 먼저 꺼내지 않는다.</summary>
public sealed record UsedMotive(string Listener, SpeechCueKind Kind, string Id, long Since);

public sealed partial class NpcAgent
{
    /// <summary>표시한 말의 동기 중 아직 끝나지 않은 것. 목표가 끝나면 바로, 약속이 회복되거나 일이 끝나면 다음에 말할 때 지운다.</summary>
    public IReadOnlyList<UsedMotive> UsedMotives { get; private set; } = Array.Empty<UsedMotive>();

    // 듣는 상대가 모르는 다른 사람과의 다툼은 내놓지 않는다.
    private IEnumerable<SpeechCue> CuesFor(string listener)
    {
        if (ConflictWith(listener) is { } broken)
            yield return new(SpeechCueKind.Conflict, broken.ActionId, broken.TargetId, broken.EventId);
        if (CurrentGoal is { } goal) yield return new(SpeechCueKind.Goal, goal.Need, null, goal.FormedAt);
        if (Execution.Current is { Phase: ActionPhase.Running } job)
            yield return new(SpeechCueKind.Work, job.ActionId, job.TargetId, job.Order.Id)
                { RequesterId = job.Command == CommandResult.Accepted ? job.Order.RequesterId : null };
    }

    // 말할 수 없으면 null이다. 상대가 꺼낸 이야기, 아직 말하지 않은 동기, 정해진 순서로 하나만 고른다.
    private SpeechContext? ContextFor(Conversation conversation, SpeechScene scene, Func<Experience, string?>? describe)
    {
        var last = conversation.Last;
        var context = DescribeForSpeech(scene.Listener, scene.Speaker, describe, last?.Text);
        if (scene.Motive is { } explain)
        {
            var words = new TopicWords(last?.Text);
            int best = 0;
            foreach (var cue in CuesFor(scene.Listener))
            {
                var text = explain(cue)?.Trim();
                if (text is null || text.Length == 0) continue;
                bool used = UsedMotives.Contains(Used(scene.Listener, cue));
                int rank = words.CountIn(text) * 2 + (used ? 0 : 1);
                if (rank <= best) continue;
                best = rank;
                context = context with { Cue = cue, Motive = text, GoalRun = cue.Kind == SpeechCueKind.Goal ? _goalRun : 0 };
            }
        }
        return last == null && scene.OnlyNewMotive && context.Cue == null ? null : context;
    }

    // 새 동기가 생겨도 이미 만든 말은 유효하다. 그 말의 동기가 끝났거나, 지금 장면이 숨기거나 달리 설명할 때만 버린다.
    private bool MotiveHolds(SpeechScene scene, SpeechContext context) => context.Cue is not { } cue ||
        CuesFor(scene.Listener).Contains(cue) && (cue.Kind != SpeechCueKind.Goal || context.GoalRun == _goalRun) &&
        scene.Motive?.Invoke(cue)?.Trim() == context.Motive;

    private static UsedMotive Used(string listener, SpeechCue cue) => new(listener, cue.Kind, cue.Id, cue.Since);

    private void MarkUsed(string listener, SpeechCue cue)
    {
        var used = Used(listener, cue);
        UsedMotives = CopyUsed(UsedMotives.Where(u => u != used && (u.Kind switch
        {
            SpeechCueKind.Conflict => IsConflict(u.Since),
            SpeechCueKind.Goal => CurrentGoal is { } goal && goal.Need == u.Id && goal.FormedAt == u.Since,
            _ => Execution.Current?.Order.Id == u.Since || Execution.Suspended?.Order.Id == u.Since
        })).Append(used));
    }

    private static IReadOnlyList<UsedMotive> CopyUsed(IEnumerable<UsedMotive> source) => Array.AsReadOnly(source.ToArray());

    internal static void ValidateUsedMotives(AgentSnapshot data)
    {
        var seen = new HashSet<UsedMotive>();
        foreach (var used in data.UsedMotives!)
            if (used == null || string.IsNullOrWhiteSpace(used.Listener) || used.Listener == data.Execution.NpcId ||
                string.IsNullOrWhiteSpace(used.Id) || !Enum.IsDefined(used.Kind) || !seen.Add(used) || used.Since < 0 ||
                used.Since > (used.Kind switch
                {
                    SpeechCueKind.Conflict => data.Journal.LastId,
                    SpeechCueKind.Goal => data.Execution.Tick,
                    _ => data.Execution.Version
                }))
                throw new InvalidDataException("Invalid used motive.");
    }
}
