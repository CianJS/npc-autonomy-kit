namespace Npc.Autonomy;

// 자유 생성 결과는 근거 전체와 일치하는 표현만 그대로 내보낸다. 주체·수량·부정어를 빼고 비교하지 않는다.
internal sealed record RecallCheck(string SafeReply, string? Evidence)
{
    internal bool Supports(string line)
    {
        if (line == SafeReply) return true;
        if (Evidence == null || !Conversation.ValidSpeech(line)) return false;
        var plain = line.TrimEnd('.', '!', '~');
        if (plain == Evidence) return true;
        if (!Evidence.EndsWith("다", StringComparison.Ordinal)) return false;
        string stem = Evidence[..^1];
        return plain == stem + "어" || plain == stem + "어요" || plain == stem + "습니다";
    }
}

public sealed partial class NpcAgent
{
    private static bool ChecksClaim(string text) => AsksForConfirmation(text) ||
        IsRecordQuestion(text) && (text.Contains("몇") || WordsOf(text).Any(word =>
            word.StartsWith("얼마", StringComparison.Ordinal) && !word.StartsWith("얼마나", StringComparison.Ordinal)) || text.Contains("누가") ||
        text.Contains("누구") || text.Contains("상태") || text.Contains("직접") || text.Contains("맞아") ||
        AsksAboutCompletion(text) || text.Contains("전부") || text.Contains("샀") ||
        text.Contains("에게") || text.Contains("한테") || text.Contains("주인") || text.Contains("소유"));

    private static bool AsksAboutCompletion(string text) => text.Contains("취소") || text.Contains("완료") ||
        text.Contains("끝냈") || text.Contains("끝났") || text.Contains("마쳤");

    private static RecallCheck CheckRecall(SpeechContext context, SpeechScene scene, string text)
    {
        var words = WordsOf(text);
        bool ambiguous = false;
        string? Match(string? source)
        {
            if (source == null) return null;
            string? match = null;
            foreach (var part in source.Split('.'))
            {
                var sentence = part.Trim();
                if (sentence.Length == 0 || !sentence.EndsWith("다", StringComparison.Ordinal)) continue;
                var terms = WordsOf(sentence);
                if (!terms.Any(term => term.Length >= 2 && SubjectWord(term) &&
                    words.Any(word => word.Length >= 2 && SubjectWord(word) &&
                        word[0] == term[0] && word[1] == term[1] && SameWord(term, word)))) continue;
                if (match == sentence) continue;
                if (match != null)
                {
                    ambiguous = true;
                    return null;
                }
                match = sentence;
            }
            return match;
        }

        // 현재 상태가 질문의 주제를 직접 다루면 과거의 약속보다 우선한다.
        var evidence = Match(scene.Situation) ?? (ambiguous || context.MemoryTied ? null : Match(context.Memory));
        if (evidence != null)
        {
            bool polite = Polite(context.Profile);
            // 과거형과 있다/없다는 사실을 유지한 채 어미만 바꾼다. 그 밖의 서술은 직접 인용한다.
            string line = evidence.Length >= 2 && ((evidence[^2] - '가') % 28 == 20 || evidence[^2] == '없')
                ? evidence[..^1] + (polite ? "어요." : "어.")
                : evidence + (polite ? "고 기억해요." : "고 기억해.");
            if (polite && line.StartsWith("나는 ", StringComparison.Ordinal)) line = "저는 " + line[3..];
            if (polite) line = line.Replace(" 내게 ", " 저에게 ").Replace(" 나는 ", " 저는 ");
            if (Conversation.ValidSpeech(line)) return new(line, evidence);
        }
        return new(SpeechRecord.Unknown.Reply(context.Profile).Text, null);
    }

    // 한국어 확인 질문과 사실을 묻는 의문문만 검색한다. 권유·취향·작업 지시는 대화와 실행의 원래 경로에 둔다.
    private static bool IsRecordQuestion(string text)
    {
        string q = text.TrimEnd('?', '!', '.', '…', '~');
        if (q.EndsWith("할까", StringComparison.Ordinal) || q.EndsWith("갈까", StringComparison.Ordinal) ||
            q.EndsWith("줄래", StringComparison.Ordinal) || q.Contains("좋아하") || q.Contains("싫어하") ||
            q.Contains("기분") || q.Contains("괜찮") || q.Contains("잘했") || q.Contains("생각해")) return false;
        if (AsksForConfirmation(text)) return true;
        if (!text.EndsWith("?", StringComparison.Ordinal) && !q.EndsWith("지", StringComparison.Ordinal) &&
            !q.EndsWith("나요", StringComparison.Ordinal) && !q.EndsWith("니", StringComparison.Ordinal)) return false;
        return q.Contains("기억") || q.Contains("맞아") || q.Contains("상태") || q.Contains("됐") ||
            q.Contains("했") || q.Contains("받았") || q.Contains("줬") || q.Contains("봤") ||
            q.Contains("거야") || q.Contains("였") || AsksAboutCompletion(q) ||
            q.Contains("주인") || q.Contains("소유") || q.Contains("수량") || q.Contains("담당") ||
            WordsOf(q).Any(word => word is "누가" or "몇" or "무슨" or "어느" or "어떤" or "뭘" ||
                word.StartsWith("누구", StringComparison.Ordinal) || word.StartsWith("몇", StringComparison.Ordinal) ||
                word.StartsWith("얼마", StringComparison.Ordinal) || word.StartsWith("어디", StringComparison.Ordinal) ||
                word.StartsWith("뭐", StringComparison.Ordinal) || word.StartsWith("언제", StringComparison.Ordinal));
    }

    // 이름의 일부가 우연히 겹치거나 수량·시점만 같아 다른 항목을 읽는 일을 피한다.
    private static bool SubjectWord(string word) => !char.IsDigit(word[0]) &&
        word is not ("그날" or "지난" or "오늘" or "어제" or "내일" or "지금" or "우리" or "내가" or "네가" or "나는" or "아까");

    private static int SubjectScore(List<string> question, string labels)
    {
        int score = 0, time = 0;
        var terms = WordsOf(labels);
        for (int i = 0; i < terms.Count; i++)
        {
            var term = terms[i];
            if (terms.IndexOf(term) != i) continue;
            foreach (var word in question)
            {
                if (!word.StartsWith(term, StringComparison.Ordinal)) continue;
                if (!EndsAt(word, term.Length) && word[term.Length..] is not ("도" or "하고" or "에도" or "에서의" or "인가요" or "이지")) continue;
                if (SubjectWord(term)) score++;
                else if (term is "오늘" or "어제" or "내일" or "아까") time = 1;
                break;
            }
        }
        return score == 0 ? 0 : score * 2 + time;
    }

    private SpeechRecord FindRecord(SpeechScene scene, string text)
    {
        var words = WordsOf(text);
        int best = 0;
        SpeechRecord? selected = null;
        bool ambiguous = false;

        void Consider(SpeechRecord record, bool current)
        {
            int score = SubjectScore(words, record.Topics);
            if (score == 0) return;
            // 같은 주제면 과거 경험보다 현재 장부를 우선한다. 서로 다른 동점 답을 등록 순서로 고르지 않는다.
            score = score * 2 + (current ? 1 : 0);
            if (score > best) (best, selected, ambiguous) = (score, record, false);
            else if (score == best && selected != record) ambiguous = true;
        }

        if (scene.ReadRecords != null)
        {
            int count = 0;
            foreach (var record in scene.ReadRecords())
            {
                if (++count > 64) return SpeechRecord.Unknown;
                Consider(record, true);
            }
        }
        if (scene.RecallRecord != null)
            foreach (var memory in SpeakableMemories(scene.Listener))
                if (scene.RecallRecord(memory) is { } record) Consider(record, false);

        return ambiguous || selected == null ? SpeechRecord.Unknown : selected;
    }
}
