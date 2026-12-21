using Npc.Decision;

namespace Npc.Autonomy;

/// <summary>게임 스레드에서 허용한 문맥만 담는다. 모델에는 NPC 객체나 실행 토큰을 넘기지 않는다.</summary>
public sealed class DialoguePrompt
{
    public string Scene { get; }
    public string Voice { get; }
    public IReadOnlyList<string> Choices { get; }
    /// <summary>생성 대화의 역할별 입력. 선택형 대화와 기존 단문 요청에서는 null이다.</summary>
    public IReadOnlyList<SpeechMessage>? Messages { get; private init; }
    public bool IsAutomatic { get; private init; }
    /// <summary>처리한 요청이 있을 때만 수락 여부를 모델에 알린다. 실행 권한은 주지 않는다.</summary>
    public bool? RequestAccepted { get; private init; }

    internal static DialoguePrompt Speech(SpeechScene scene, SpeechMessage[] messages, bool automatic) =>
        new(scene.Situation, scene.Speaker.Voice)
        {
            Messages = Array.AsReadOnly(messages),
            IsAutomatic = automatic,
            RequestAccepted = scene.RequestOutcome == CommandResult.None ? null : scene.RequestOutcome == CommandResult.Accepted
        };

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

    internal static void Validate(string value, int limit)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        if (value.Length > limit || value != value.Trim() || value.Any(BreaksLine) ||
            value.Contains("<|") || value.Contains("|>"))
            throw new ArgumentException("Expected short, single-line dialogue text.");
    }

    // U+2028, U+2029는 제어 문자가 아니지만 줄을 나눈다.
    private static bool BreaksLine(char c) => char.IsControl(c) || c is '\u2028' or '\u2029';

    public bool Accepts(string? line) =>
        !string.IsNullOrWhiteSpace(line) && line!.Length <= 96 && line == line.Trim()
        && !line.Any(BreaksLine) && !line.Contains('<') && !line.Contains('>')
        && (Choices.Count == 0 || Choices.Contains(line, StringComparer.Ordinal));
}

public sealed record SpeechMessage(string Role, string Content);

public interface IDialogueModel
{
    Task<string?> GenerateAsync(DialoguePrompt prompt, CancellationToken cancellationToken);
}
