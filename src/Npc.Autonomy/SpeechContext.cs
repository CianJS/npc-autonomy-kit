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
    string? Memory, long? MemoryId)
{
    /// <summary>이번 말의 동기로 고른 단서와 게임이 붙인 문장. SpeechScene.Motive가 없으면 비어 있다.</summary>
    public SpeechCue? Cue { get; init; }
    public string? Motive { get; init; }
    /// <summary>이 상대에게 지금 드러나는 성격의 태도. Trait.Manner에서 온다.</summary>
    public string? Manner { get; init; }
    // 목표가 동기일 때 몇 번째로 세운 목표인지. 같은 틱에 같은 목표가 다시 생겨도 구별한다.
    internal long GoalRun { get; init; }
    // SpeechFacts.Answer에서 온 답. 있으면 동기 대신 이것만 말한다.
    internal SpeechFact? Fact { get; init; }
    internal SpeechRecord? Record { get; init; }
    internal bool MemoryTied { get; init; }
    internal bool MoodHidden { get; init; }
}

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
        // 행동을 정한 성격과 다른 설명으로 말하지 않게 한다. 이름과 말투는 상대마다 다를 수 있어 장면을 따른다.
        if (_persona != null) profile = profile with { Personality = _persona.Profile.Personality };

        Feeling? mood = null;
        foreach (var f in Emotions.Active)
            if (f.SubjectId == listener && (mood == null || f.Intensity > mood.Intensity ||
                f.Intensity == mood.Intensity && string.CompareOrdinal(f.Kind, mood.Kind) < 0))
                mood = f;

        Experience? best = null;
        string? memory = null;
        bool tied = false;
        if (describe != null)
        {
            var words = new TopicWords(topic);
            int bestMatch = -1;
            foreach (var e in SpeakableMemories(listener))
            {
                var text = describe(e)?.Trim();
                if (text is null || text.Length == 0) continue;
                int match = words.CountIn(text);
                if (match > bestMatch) tied = false;
                else if (match == bestMatch && text != memory) tied = true;
                if (best == null || match > bestMatch || match == bestMatch && Precedes(e, best))
                    (best, bestMatch, memory) = (e, match, text);
            }
        }
        return new SpeechContext(profile, Trust.Get(listener), mood?.Kind, mood?.Intensity ?? 0, memory, best?.Id)
            { Manner = MannerToward(listener), MemoryTied = tied };
    }

    private static bool Precedes(Experience a, Experience b) =>
        a.Importance != b.Importance ? a.Importance > b.Importance
        : a.Tick != b.Tick ? a.Tick > b.Tick
        : a.Id > b.Id;

    // 일지와 장기 기억을 합친다. 같은 사건은 한 번만, 해결된 원인은 일지 근거나 장기 기억의 해결 표시로 제외한다.
    private IEnumerable<Experience> SpeakableMemories(string listener)
    {
        var history = Journal.History;
        HashSet<long>? closed = null;
        foreach (var kept in Recollections.Values)
            if (kept.ResolvedBy != null) (closed ??= new()).Add(kept.Latest.Id);
        for (int i = 0; i < history.Count; i++)
        {
            var row = history[i];
            if (row.ResolvedBy != null) (closed ??= new()).Add(row.Event.Id);
            if (row.Resolves is long prior) (closed ??= new()).Add(prior);
        }
        for (int i = 0; i < history.Count; i++)
            if (Speakable(history[i].Event, listener, closed)) yield return history[i].Event;
        foreach (var kept in Recollections.Values)
            if (Speakable(kept.Latest, listener, closed) && !Records(history, kept.Latest.Id)) yield return kept.Latest;
    }

    private bool Speakable(Experience e, string listener, HashSet<long>? closed) =>
        e.SubjectId == listener && e.Perception == PerceptionType.Direct && (e.ObserverId ?? Id) == Id &&
        !IsFeedback(e) && !e.Expired(Tick) && closed?.Contains(e.Id) != true;

    // 일지는 항상 순번순이다.
    private static bool Records(IReadOnlyList<Entry> history, long id)
    {
        int low = 0, high = history.Count - 1;
        while (low <= high)
        {
            int middle = (low + high) / 2;
            long found = history[middle].Event.Id;
            if (found == id) return true;
            if (found < id) low = middle + 1;
            else high = middle - 1;
        }
        return false;
    }

    // 조사가 붙어도 겹치도록 단어 안의 두 글자 묶음을 비교한다. 긴 입력은 앞부분만 본다.
    // 대화 때마다 모든 기억과 비교하므로 글자 묶음을 문자열로 만들지 않는다.
    private sealed class TopicWords
    {
        // 값은 그 묶음을 마지막으로 센 문장의 번호다.
        private readonly Dictionary<int, int>? _pairs;
        // 대부분의 글자는 겹치지 않는다. 사전을 찾기 전에 여기서 거른다.
        private readonly bool[]? _maybe;
        private int _texts;

        public TopicWords(string? topic)
        {
            if (topic is null) return;
            int length = Math.Min(topic.Length, TopicScanLimit);
            char a = '\0';
            for (int i = 0; i < length; i++)
            {
                char b = Lower(topic[i]);
                if (char.IsLetterOrDigit(a) && char.IsLetterOrDigit(b))
                {
                    (_pairs ??= new())[a << 16 | b] = 0;
                    (_maybe ??= new bool[256])[Slot(a, b)] = true;
                }
                a = b;
            }
        }

        /// <summary>이 문장에 들어 있는 서로 다른 묶음의 수.</summary>
        public int CountIn(string text)
        {
            if (_pairs == null) return 0;
            int count = 0;
            _texts++;
            char a = '\0';
            foreach (char c in text)
            {
                char b = Lower(c);
                int pair = a << 16 | b;
                bool maybe = _maybe![Slot(a, b)];
                a = b;
                if (!maybe || !_pairs.TryGetValue(pair, out int counted) || counted == _texts) continue;
                _pairs[pair] = _texts;
                count++;
            }
            return count;
        }

        private static int Slot(char a, char b) => (a * 31 ^ b) & 255;

        // 한글에는 대소문자가 없다. 느린 일반 변환을 거치지 않는다.
        private static char Lower(char c) => c is >= '가' and <= '힣' or ' ' ? c : char.ToLowerInvariant(c);
    }
}
