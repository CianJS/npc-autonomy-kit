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
        if (scene.ReadRecord != null)
        {
            if (last == null) return null;
            if (scene.HasRecords || scene.Facts != null || scene.Motive != null || HasOwnPurpose(scene))
                throw new ArgumentException("A record is the sole basis for a reply.", nameof(scene));
        }
        var context = PublicContext(scene, describe, last?.Text);
        if (scene.ReadRecord != null || context.Record != null) return context.Record == null ? null : context;
        // 더는 사실이 아닌 말은 대화 기록만 보고 이어 말하지 못하게 턴을 만들지 않는다.
        if (TryGround(conversation, scene, out _, out var fact)) return fact == null ? null : context with { Fact = fact };
        if (scene.Motive != null || scene.Facts != null)
        {
            var told = scene.Facts == null ? null : conversation.ToldBy(Id)?.Context;
            bool why = AsksWhy(conversation, scene);
            if (why && told?.Cue != null && !HasOwnPurpose(scene))
            {
                // 이유를 물은 동기만 이어 간다. 질문에 다른 일의 이름이 있어도 바꾸지 않는다.
                context = context with { Cue = told.Cue, Motive = told.Motive, GoalRun = told.GoalRun };
                return MotiveHolds(scene, context) ? context : null;
            }
            var words = new TopicWords(last?.Text);
            int best = 0;
            foreach (var cue in CuesFor(scene.Listener))
            {
                var text = Explain(scene, cue);
                if (text is null || text.Length == 0) continue;
                // 방금 말한 동기는 화제가 바뀌지 않는 한 이어 간다. 이유를 물었는데 말한 동기가 없으면 아무 동기나 이유로 대지 않는다.
                bool same = cue == told?.Cue && (cue.Kind != SpeechCueKind.Goal || told.GoalRun == _goalRun);
                bool used = why || UsedMotives.Contains(Used(scene.Listener, cue));
                int rank = words.CountIn(text) * 3 + (same ? 2 : used ? 0 : 1);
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
        Explain(scene, cue) == context.Motive;

    // 명사 뒤의 조사와 서술·연결 어미. 여기 없는 꼴은 다른 낱말로 보아 말을 그대로 둔다. 부정, 부탁, 추측은 일부러 넣지 않았다.
    private static readonly HashSet<string> Particles = new(StringComparer.Ordinal)
        { "이", "가", "은", "는", "을", "를", "에", "에서", "에게", "한테", "께", "의", "와", "과", "로", "으로" };
    private static readonly HashSet<string> Endings = new(StringComparer.Ordinal)
    {
        "다", "고", "아", "어", "아요", "어요", "아서", "어서", "네", "네요", "지", "지요", "죠", "는데", "은데", "는다", "습니다",
        "았다", "었다", "았어", "었어", "았어요", "었어요", "았습니다", "었습니다", "이다", "야", "이야", "예요", "이에요", "입니다"
    };
    private static readonly HashSet<string> Myself = new(StringComparer.Ordinal) { "나", "난", "나는", "내가", "저", "전", "저는", "제가" };

    /// <summary>
    /// 동기만 말해 달라고 한 첫마디가 동기는 빼고 장면 설명만 되풀이했는지 본다. 뜻을 판정하지 않으므로 확실할 때만 참이다.
    /// 장면에 없는 낱말, 동기와 이어지는 낱말, 물음표가 하나라도 있으면 거짓이다.
    /// </summary>
    private static bool OnlyRepeatsScene(SpeechTurn turn, string line)
    {
        var scene = turn.Scene;
        // MakeSpeechPrompt가 동기를 직접 부탁하는 조건과 같다. 대답이거나 다른 할 말이 있으면 동기가 없어도 된다.
        if (turn.Context.Motive is not { } motive || turn.Conversation.Last != null || scene.Intent != null || scene.Focus != null ||
            scene.RequestOutcome != CommandResult.None || line.Contains('?')) return false;

        List<string> setting = WordsOf(scene.Situation), reason = WordsOf(motive), names = WordsOf(scene.ListenerName), spoken = WordsOf(line);
        bool Kept(string w) => spoken.Any(s => SameWord(s, w));
        // 장면의 부정을 빼면 반대말이다.
        if (setting.Any(w => (w == "안" || w[0] is '못' or '않' or '없' || w.StartsWith("아니", StringComparison.Ordinal)) && !Kept(w))) return false;
        bool repeated = false;
        foreach (var word in spoken)
        {
            if (word == "지금" || names.Any(n => word == n || word == n + "아" || word == n + "야")) continue;
            if (Myself.Contains(word))
            {
                // 장면의 주어를 빼고 자신을 넣었다면 되풀이가 아니라 다른 말이다.
                if (setting.Any(w => w.Length > 1 && w[^1] is '이' or '가' or '은' or '는' && !Kept(w))) return false;
                continue;
            }
            if (!setting.Any(w => SameWord(w, word))) return false;
            if (word[0] == '있' && EndsAt(word, 1)) continue; // 동기에도 흔한 말이라 겹쳐도 동기를 말한 것은 아니다.
            if (reason.Any(w => SameWord(w, word) || MayBeSameWord(word, w))) return false;
            repeated = true;
        }
        return repeated;
    }

    private static List<string> WordsOf(string text)
    {
        var words = new List<string>();
        int start = 0;
        for (int i = 0; i <= text.Length; i++)
        {
            if (i < text.Length && char.IsLetterOrDigit(text[i])) continue;
            if (i > start) words.Add(text[start..i]);
            start = i + 1;
        }
        return words;
    }

    private static bool EndsAt(string word, int stem) =>
        stem == word.Length || Particles.Contains(word[stem..]) || Endings.Contains(word[stem..]);

    private static bool SameWord(string a, string b)
    {
        int stem = 0;
        while (stem < a.Length && stem < b.Length && a[stem] == b[stem]) stem++;
        for (; stem > 0; stem--)
            if (EndsAt(a, stem) && EndsAt(b, stem)) return true;
        return false;
    }

    // 춥다·추워서, 아프다·아파서처럼 활용으로 글자가 바뀐 동기를 놓치지 않도록 넉넉하게 본다. 겹쳐 보이면 말을 버리지 않는다.
    private static bool MayBeSameWord(string word, string other)
    {
        if (Open(word[0]) != Open(other[0]) || word.Length < 2 || other.Length < 2) return false;
        return Endings.Contains(word[1..]) || Initial(word[1]) == Initial(other[1]);
    }

    private static bool IsSyllable(char c) => c is >= '가' and <= '힣';
    private static int Open(char c) => IsSyllable(c) ? c - (c - '가') % 28 : c; // 받침을 뺀 글자
    private static int Initial(char c) => IsSyllable(c) ? (c - '가') / 588 : c; // 첫소리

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
