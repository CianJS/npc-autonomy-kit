namespace Npc.Autonomy;

/// <summary>게임 스레드에서 허용한 문맥만 담는다. 모델에는 NPC 객체나 실행 토큰을 넘기지 않는다.</summary>
public sealed class DialoguePrompt
{
    public string Scene { get; }
    public string Voice { get; }
    public IReadOnlyList<string> Choices { get; }

    public DialoguePrompt(string scene, string voice, params string[] choices)
    {
        Validate(scene, 240);
        Validate(voice, 80);
        ArgumentNullException.ThrowIfNull(choices);
        if (choices.Length > 16) throw new ArgumentOutOfRangeException(nameof(choices));
        foreach (var choice in choices)
        {
            Validate(choice, 96);
            if (choice.Contains('<') || choice.Contains('>')) throw new ArgumentException("Expected plain text.");
        }
        Scene = scene;
        Voice = voice;
        Choices = Array.AsReadOnly((string[])choices.Clone());
    }

    private static void Validate(string value, int limit)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        if (value.Length > limit || value != value.Trim() || value.Any(char.IsControl) ||
            value.Contains("<|") || value.Contains("|>"))
            throw new ArgumentException("Expected short, single-line dialogue text.");
    }

    public bool Accepts(string? line) =>
        !string.IsNullOrWhiteSpace(line) && line!.Length <= 96 && line == line.Trim()
        && !line.Any(char.IsControl) && !line.Contains('<') && !line.Contains('>')
        && (Choices.Count == 0 || Choices.Contains(line, StringComparer.Ordinal));
}

public interface IDialogueModel
{
    Task<string?> GenerateAsync(DialoguePrompt prompt, CancellationToken cancellationToken);
}
