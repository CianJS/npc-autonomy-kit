#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npc.Autonomy;
using Npc.Memory;

public sealed class DialogueExample
{
    public string Genre { get; }
    public string Listener { get; }
    public DialoguePrompt Prompt { get; }
    public DialogueTopic[] Topics { get; }
    private readonly string _event;
    private readonly string _fact;

    public DialogueExample(string genre, string listener, string kind, string feeling, string fact, DialoguePrompt prompt)
    {
        Genre = genre;
        Listener = listener;
        _event = kind;
        _fact = fact;
        Prompt = prompt;
        Topics = new[] { new DialogueTopic(kind, feeling, "outgoing", Compose) };
    }

    private DialogueLine? Compose(DialogueContext state)
    {
        if (state.Memory.Latest.Kind != _event || state.Trust < 35) return null;
        var expression = state.Preference > 0 && state.Emotion >= 10 ? Prompt
            : new DialoguePrompt(Prompt.Scene, "차분한 존댓말", "그때가 생각나네요.", "문득 떠올랐어요.");
        return new DialogueLine(string.Format(_fact, state.Memory.Count), expression);
    }

    public NpcAgent CreateSpeaker()
    {
        var npc = new NpcAgent(Genre, preferences: new Dictionary<string, int> { ["outgoing"] = 8 });
        int count = Genre == "Rpg" ? 7 : 1;
        for (int i = 1; i <= count; i++)
        {
            var fact = new Experience(i, i, Listener, _event, 30, TargetId: npc.Id);
            npc.Remember(_event, fact, Genre == "Rpg" ? -1 : 12, new EmotionChange(Topics[0].EmotionKey, 90, 1));
        }
        if (Genre == "Life")
            for (int i = 2; i <= 73; i++) npc.Observe(new Experience(i, i, "town", "news", 80));
        return npc;
    }

    public async Task<DialogueResult> SpeakAsync(DialogueService service, CancellationToken token = default)
    {
        using var npc = CreateSpeaker();
        var turn = npc.TryBeginDialogue(Listener, true, Topics, service, cooldownTicks: 5, cancellationToken: token)
            ?? throw new InvalidOperationException(Genre);
        await turn.Ready;
        if (!npc.TryPresentDialogue(turn, Listener, true, out var line) || line == null ||
            npc.TryBeginDialogue(Listener, true, Topics, service) != null)
            throw new InvalidOperationException("Unexpected conversation state in " + Genre);
        var fact = string.Format(_fact, Genre == "Rpg" ? 7 : 1) + " ";
        if (!line.Text.StartsWith(fact, StringComparison.Ordinal) || !Prompt.Accepts(line.Text.Substring(fact.Length)))
            throw new InvalidOperationException("Unexpected dialogue in " + Genre);
        return line;
    }
}

public static class DialogueExamples
{
    public static IEnumerable<DialogueExample> All()
    {
        yield return new DialogueExample("Rpg", "leader", "left", "hurt", "나만 두고 간 게 벌써 {0}번째야.",
            new DialoguePrompt("이번에도 나 혼자 갈게.", "서운한 반말",
                "같이 가자.", "기다려 줘."));
        yield return new DialogueExample("Cafe", "cook", "covered", "thanks", "점심때 계산대를 맡아 주셨죠.",
            new DialoguePrompt("대신 계산했어요.", "다정한 존댓말",
                "고마워요!", "덕분에 살았어요."));
        yield return new DialogueExample("Survival", "scout", "rockfall", "fear", "절벽에서 돌이 떨어진다고 알려 줬지.",
            new DialoguePrompt("절벽에 돌이 떨어져!", "차분한 반말",
                "조심해!", "천천히 가자."));
        yield return new DialogueExample("Strategy", "general", "reinforce", "resolve", "북문으로 지원군을 보내 주셨군요.",
            new DialoguePrompt("북문에 지원군을 보냈습니다.", "단호한 존댓말",
                "힘냅시다.", "함께 버팁시다."));
        yield return new DialogueExample("Life", "neighbor", "wildflower", "joy", "봄에 네가 들꽃을 줬잖아.",
            new DialoguePrompt("내가 준 들꽃 기억나?", "수줍은 반말",
                "고마웠어.", "참 기뻤어."));
        yield return new DialogueExample("Sports", "back", "covered-lane", "pride", "내가 비운 자리를 네가 막아 줬잖아.",
            new DialoguePrompt("네 빈자리는 내가 막았어.", "활기찬 반말",
                "최고였어!", "멋졌어!"));
        yield return new DialogueExample("Rhythm", "partner", "kept-beat", "relief", "내가 박자를 놓쳤을 때 네가 잡아 줬지.",
            new DialoguePrompt("네 박자에 맞춰 쳤어.", "밝은 반말",
                "덕분에 살았어!", "고마워!"));
    }
}
