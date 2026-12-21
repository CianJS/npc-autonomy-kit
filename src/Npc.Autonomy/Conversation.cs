namespace Npc.Autonomy;

public sealed record SpeechLine(string Speaker, string Text);
public sealed record ConversationSnapshot(string First, string Second, IReadOnlyList<SpeechLine> Lines, int AutomaticTurns);

/// <summary>두 사람 사이에서 실제로 전달된 말만 담는다. 게임 스레드에서 사용한다.</summary>
public sealed class Conversation
{
    private const int HistoryLimit = 4;
    private const int AutomaticLimit = 4;
    private readonly List<SpeechLine> _lines = new();
    public string First { get; }
    public string Second { get; }
    public IReadOnlyList<SpeechLine> Lines { get; }
    public int AutomaticTurns { get; private set; }
    internal SpeechLine? Last => _lines.Count == 0 ? null : _lines[^1];

    public Conversation(string first, string second)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(first);
        ArgumentException.ThrowIfNullOrWhiteSpace(second);
        if (first == second) throw new ArgumentException("A conversation needs two distinct participants.");
        First = first;
        Second = second;
        Lines = _lines.AsReadOnly();
    }

    /// <summary>플레이어의 새 발화. 이전 입력에 대한 미표시 응답은 무효가 된다.</summary>
    public void Hear(string speaker, string text)
    {
        if (speaker != First && speaker != Second) throw new ArgumentException("Unknown speaker.", nameof(speaker));
        DialoguePrompt.Validate(text, 192);
        Append(new(speaker, text));
        AutomaticTurns = 0;
    }

    internal bool CanSpeak(string speaker, string listener) =>
        ((speaker == First && listener == Second) || (speaker == Second && listener == First)) &&
        Last?.Speaker != speaker && AutomaticTurns < AutomaticLimit;

    internal void Record(string speaker, string text)
    {
        Append(new(speaker, text));
        AutomaticTurns++;
    }

    private void Append(SpeechLine line)
    {
        if (_lines.Count == HistoryLimit) _lines.RemoveAt(0);
        _lines.Add(line);
    }

    public ConversationSnapshot Capture() => new(First, Second, _lines.ToArray(), AutomaticTurns);

    public static Conversation Restore(string first, string second, ConversationSnapshot saved)
    {
        ArgumentNullException.ThrowIfNull(saved);
        var conversation = new Conversation(first, second);
        if (saved.First != first || saved.Second != second || saved.Lines == null ||
            saved.Lines.Count > HistoryLimit || saved.AutomaticTurns is < 0 or > AutomaticLimit ||
            saved.AutomaticTurns > saved.Lines.Count)
            throw new InvalidDataException("Invalid conversation snapshot.");

        int start = saved.Lines.Count - saved.AutomaticTurns;
        for (int i = 0; i < saved.Lines.Count; i++)
        {
            var line = saved.Lines[i];
            if (line == null || line.Speaker != first && line.Speaker != second ||
                i >= start && (line.Speaker == conversation.Last?.Speaker || !ValidSpeech(line.Text)))
                throw new InvalidDataException("Invalid speaker or generated line.");
            try { DialoguePrompt.Validate(line.Text, 192); }
            catch (ArgumentException e) { throw new InvalidDataException("Invalid line.", e); }
            conversation.Append(line);
        }
        conversation.AutomaticTurns = saved.AutomaticTurns;
        return conversation;
    }

    // 출력은 한국어 평문이다. 다른 화자·제어문·마크업을 게임 입력으로 재사용하지 않는다.
    internal static bool ValidSpeech(string? value) =>
        value is { Length: > 1 and <= 96 } && value.Any(c => c is >= '가' and <= '힣') &&
        value.All(c => c is >= '가' and <= '힣' or >= '0' and <= '9' or ' ' or ',' or '.' or '!' or '?' or '…' or '~' or '-') &&
        value[^1] is '.' or '!' or '?' or '~' or '…';
}
