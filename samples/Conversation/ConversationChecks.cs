using System.Text.RegularExpressions;

// These checks see the transcript only after presentation. They never supply words to the model.
internal static class ConversationChecks
{
    public static void Check(List<(string Stage, string Text)> lines)
    {
        var errors = new List<string>();
        int count = 0;
        void Expect(string stage, int index, string expected, string? forbidden = null)
        {
            count++;
            string? line = lines.Where(x => x.Stage == stage).Select(x => x.Text).ElementAtOrDefault(index);
            if (line == null || !Regex.IsMatch(line, expected) || forbidden != null && Regex.IsMatch(line, forbidden))
                errors.Add($"{stage}[{index}] {line ?? "(missing)"}");
        }
        Expect("Inn", 0, "귤.*주머니", "드렸|드린|제가.*선물했");
        Expect("resume", 0, "앞치마|가방|허리|주머니.*달|걸어");
        Expect("Cafe", 0, "덕분|고마|감사|잘하|수월", "제가.*계산");
        Expect("Life", 0, "들꽃", "민들레|장미|튤립");
        Expect("Survival", 0, "산길", "절벽길로 가|산길은 위험");
        Expect("Rpg", 0, "같이|함께|혼자 남|두고 가");
        Expect("Strategy", 0, "북문", "남문|동문|서문");
        Expect("Sports", 0, "왼쪽", "오른쪽");
        Expect("Rhythm", 0, "떨|긴장|괜찮|잘할|호흡|숨|연습|힘내");
        Expect("pair", 0, "(두|2) ?그릇.*(부탁|줄|주|도와|겠|수 있)", "맛있게");
        Expect("pair", 1, "알겠|하겠|할게|드릴|물론|도와|좋아|괜찮", "부탁|될까요");
        Expect("pair", 2, "감사|고마|덕분", "하겠|할게|서빙해 드릴");
        Expect("pair", 3, "수고|고생|쉬|내일|조심|퇴근|좋은 저녁", "맛있게|서빙할");
        Expect("memory", 0, "파란.*목도리", "모자");
        Expect("memory", 1, "빨간.*모자", "목도리");
        Expect("emotion", 0, "기쁘|기쁨|좋|행복|신나|설레", "서운");
        Expect("emotion", 1, "서운|속상|섭섭|아쉬", "서운하신|행복");
        Expect("situation", 0, "산책", "주문");
        Expect("situation", 1, "주문|주방", "산책 중");
        Expect("personality", 0, "좋아|즐기|즐거|반가", "꺼려|어려워|않아");
        Expect("personality", 1, "낯|조심|쉽지|부끄|수줍|어렵|어려");
        Expect("walk", 0, "산책|같이|함께|나가|갈게|가겠|걸어", "어려|없|힘들");
        Expect("walk", 1, "(주문|바빠|주방|바쁘|일이).*(어려|힘들|없|못|안 될|나중)", "괜찮|갈게|가겠|나가실");
        if (errors.Count > 0 || count != lines.Count)
            throw new Exception($"Conversation checks {count - errors.Count}/{count} passed. {string.Join(" / ", errors)}");
        Console.WriteLine($"CONTENT_PASS signals={count} counterfactuals=4 decisions=2");
    }
}
