using Npc.Emotion;
using Npc.Memory;

namespace Npc.Autonomy;

/// <summary>게임이 정한 이름·성격·말투. 모델 입력에 쓰이므로 공개해도 되는 짧은 문장만 넣는다.</summary>
public sealed record SpeechProfile(string Name, string Personality, string Voice);

/// <summary>
/// 한 상대에게 말할 때의 공개 맥락. Memory는 게임의 describe가 돌려준 문장뿐이다.
/// MemoryId는 언급 처리 등 게임 내부용 순번이므로 모델 입력에 넣지 않는다.
/// </summary>
public sealed record SpeechContext(SpeechProfile Profile, int Trust, string? Emotion, int Intensity,
    string? Memory, long? MemoryId);

public sealed partial class NpcAgent
{
    private const int TopicScanLimit = 200;

    /// <summary>
    /// 게임 스레드에서 읽기만 한다. 상대가 행위자이고 본인이 직접 겪은 미해결·미만료 기억 중
    /// 주제와 겹치는 설명을 우선하고, 이어서 중요도·최신 순으로 하나를 고른다.
    /// 관찰·제3자·학습 기록은 describe에도 전달하지 않는다. describe가 null을 돌려주면 그 기억은 숨긴다.
    /// </summary>
    public SpeechContext DescribeForSpeech(string listener, SpeechProfile profile,
        Func<Experience, string?>? describe = null, string? topic = null)
    {
        EnsureAlive();
        ArgumentException.ThrowIfNullOrWhiteSpace(listener);
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentException.ThrowIfNullOrWhiteSpace(profile.Name);
        ArgumentException.ThrowIfNullOrWhiteSpace(profile.Personality);
        ArgumentException.ThrowIfNullOrWhiteSpace(profile.Voice);

        Feeling? mood = null;
        foreach (var f in Emotions.Active)
            if (f.SubjectId == listener && (mood == null || f.Intensity > mood.Intensity ||
                f.Intensity == mood.Intensity && string.CompareOrdinal(f.Kind, mood.Kind) < 0))
                mood = f;

        Experience? best = null;
        string? memory = null;
        if (describe != null)
        {
            var keys = Keywords(topic);
            int bestMatch = -1;
            foreach (var e in SpeakableMemories(listener))
            {
                var text = describe(e)?.Trim();
                if (text is null || text.Length == 0) continue;
                int match = Matches(keys, text);
                if (best == null || match > bestMatch || match == bestMatch && Precedes(e, best))
                    (best, bestMatch, memory) = (e, match, text);
            }
        }
        return new SpeechContext(profile, Trust.Get(listener), mood?.Kind, mood?.Intensity ?? 0, memory, best?.Id);
    }

    private static bool Precedes(Experience a, Experience b) =>
        a.Importance != b.Importance ? a.Importance > b.Importance
        : a.Tick != b.Tick ? a.Tick > b.Tick
        : a.Id > b.Id;

    // 일지와 장기 기억을 합친다. 같은 사건은 한 번만, 해결된 원인은 일지 근거나 장기 기억의 해결 표시로 제외한다.
    private IEnumerable<Experience> SpeakableMemories(string listener)
    {
        var closed = new HashSet<long>();
        foreach (var kept in Recollections.Values)
            if (kept.ResolvedBy != null) closed.Add(kept.Latest.Id);
        foreach (var row in Journal.History)
        {
            if (row.ResolvedBy != null) closed.Add(row.Event.Id);
            if (row.Resolves is long prior) closed.Add(prior);
        }
        var seen = new HashSet<long>();
        foreach (var row in Journal.History)
            if (Speakable(row.Event, listener, closed) && seen.Add(row.Event.Id)) yield return row.Event;
        foreach (var kept in Recollections.Values)
            if (Speakable(kept.Latest, listener, closed) && seen.Add(kept.Latest.Id)) yield return kept.Latest;
    }

    private bool Speakable(Experience e, string listener, HashSet<long> closed) =>
        e.SubjectId == listener && e.Perception == PerceptionType.Direct && (e.ObserverId ?? Id) == Id &&
        !IsFeedback(e) && !e.Expired(Tick) && !closed.Contains(e.Id);

    // 조사가 붙어도 겹치도록 단어 안의 두 글자 묶음을 비교한다. 긴 입력은 앞부분만 본다.
    private static HashSet<string> Keywords(string? topic)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        if (topic is null || string.IsNullOrWhiteSpace(topic)) return keys;
        var text = topic.Length > TopicScanLimit ? topic.Substring(0, TopicScanLimit) : topic;
        text = text.ToLowerInvariant();
        int start = -1;
        for (int i = 0; i <= text.Length; i++)
        {
            bool inWord = i < text.Length && char.IsLetterOrDigit(text[i]);
            if (inWord && start < 0) start = i;
            else if (!inWord && start >= 0)
            {
                for (int j = start; j + 1 < i; j++) keys.Add(text.Substring(j, 2));
                start = -1;
            }
        }
        return keys;
    }

    private static int Matches(HashSet<string> keys, string text)
    {
        if (keys.Count == 0) return 0;
        var lower = text.ToLowerInvariant();
        int count = 0;
        foreach (var key in keys)
            if (lower.Contains(key, StringComparison.Ordinal)) count++;
        return count;
    }
}
