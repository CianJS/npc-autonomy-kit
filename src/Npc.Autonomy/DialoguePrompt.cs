using Npc.Decision;

namespace Npc.Autonomy;

public enum SpeechForm { Mention, Question, Request }

/// <summary>게임이 정한 핵심어와 문장 형식. 문장의 실제 뜻은 표시 전 approve에서 추가 확인한다.</summary>
public sealed record SpeechFocus
{
    public string Topic { get; }
    public SpeechForm Form { get; }
    public bool FirstPerson { get; }

    public SpeechFocus(string topic, SpeechForm form = SpeechForm.Mention, bool firstPerson = false)
    {
        DialoguePrompt.Validate(topic, 16);
        if (!Enum.IsDefined(form)) throw new ArgumentOutOfRangeException(nameof(form));
        if (topic.Any(c => c is not (>= '가' and <= '힣' or >= '0' and <= '9' or ' ')))
            throw new ArgumentException("Expected a Korean topic.", nameof(topic));
        Topic = topic;
        Form = form;
        FirstPerson = firstPerson;
    }

    internal bool Matches(string text, string? listener)
    {
        if (!text.Contains(Topic, StringComparison.Ordinal)) return false;
        if (FirstPerson)
        {
            if (text.Length < 4 || text[..3] is not ("제가 " or "저는 " or "내가 " or "나는 ")) return false;
            // 작은 모델이 상대의 이름으로 자신을 소개하는 경우를 제외한다.
            if (listener != null && text.AsSpan(3).StartsWith(listener.AsSpan(), StringComparison.Ordinal))
            {
                var after = text[(3 + listener.Length)..].TrimStart();
                if (after.StartsWith("입니다", StringComparison.Ordinal) || after.StartsWith("인데", StringComparison.Ordinal) ||
                    after.StartsWith("예요", StringComparison.Ordinal) || after.StartsWith("이에요", StringComparison.Ordinal))
                    return false;
            }
        }
        return Form switch
        {
            SpeechForm.Question => text.EndsWith("?", StringComparison.Ordinal),
            SpeechForm.Request => IsRequest(text[..^1]),
            _ => true
        };
    }

    private static bool IsRequest(string line) =>
        line.EndsWith("주세요", StringComparison.Ordinal) || line.EndsWith("주시겠어요", StringComparison.Ordinal) ||
        line.EndsWith("주실래요", StringComparison.Ordinal) || line.EndsWith("주실 수 있을까요", StringComparison.Ordinal) ||
        line.EndsWith("부탁드려요", StringComparison.Ordinal) || line.EndsWith("줄래", StringComparison.Ordinal) ||
        line.EndsWith("줘", StringComparison.Ordinal) || line.EndsWith("부탁해", StringComparison.Ordinal);
}

/// <summary>게임 스레드에서 허용한 문맥만 담는다. 모델에는 NPC 객체나 실행 토큰을 넘기지 않는다.</summary>
public sealed class DialoguePrompt
{
    public string Scene { get; }
    public string Voice { get; }
    public IReadOnlyList<string> Choices { get; }
    /// <summary>생성 대화의 역할별 입력. 선택형 대화와 기존 단문 요청에서는 null이다.</summary>
    public IReadOnlyList<SpeechMessage>? Messages { get; private init; }
    /// <summary>상대의 추측과 공개한 기억을 구분한 모델용 질문. 있으면 마지막 메시지 대신 쓰되 기록에는 남기지 않는다.</summary>
    public string? RecallQuestion { get; private init; }
    internal RecallCheck? Check { get; private init; }
    public bool IsAutomatic { get; private init; }
    /// <summary>모델을 부르는 시점에 남은 대화 시간이다. 기한을 전달하지 않은 직접 호출은 null이다.</summary>
    public int? RemainingMilliseconds { get; private set; }
    /// <summary>게임에서 전달할 의도나 동기·결정을 지정한 말이다. 시간에 맞춰 설명을 줄이지 않는다.</summary>
    public bool HasPurpose { get; private init; }

    internal DialoguePrompt WithBudget(int milliseconds)
    {
        var copy = (DialoguePrompt)MemberwiseClone();
        copy.RemainingMilliseconds = milliseconds;
        return copy;
    }
    /// <summary>처리한 요청이 있을 때만 수락 여부를 모델에 알린다. 실행 권한은 주지 않는다.</summary>
    public bool? RequestAccepted { get; private init; }
    public SpeechFocus? Focus { get; private init; }
    /// <summary>
    /// SpeechFacts.Answer나 Partner의 이유를 전하는 말이면 키트가 만든 문장 틀 전부다. 모델은 이 가운데 하나를 그대로 말해야 하며 다른 말은 받지 않는다.
    /// 자유롭게 생성하는 말이면 null이다.
    /// </summary>
    public IReadOnlyList<string>? Lines { get; private init; }
    private string? ListenerName { get; init; }

    internal static DialoguePrompt Speech(SpeechScene scene, SpeechMessage[] messages, bool automatic,
        IReadOnlyList<string>? lines = null, string? guide = null, RecallCheck? check = null) =>
        new(scene.Situation, scene.Speaker.Voice)
        {
            Lines = lines,
            RecallQuestion = guide,
            Check = check,
            Messages = Array.AsReadOnly(messages),
            Focus = scene.Focus,
            ListenerName = scene.ListenerName == scene.Speaker.Name ? null : scene.ListenerName,
            IsAutomatic = automatic,
            HasPurpose = scene.Intent != null || scene.Motive != null || scene.Facts != null ||
                scene.Focus != null || scene.RequestOutcome != CommandResult.None,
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
        bool valid = value.Length <= limit && value == value.Trim() && !value.Contains("<|") && !value.Contains("|>");
        for (int i = 0; valid && i < value.Length; i++) valid = !BreaksLine(value[i]);
        if (!valid) throw new ArgumentException("Expected short, single-line dialogue text.");
    }

    // U+2028, U+2029는 제어 문자가 아니지만 줄을 나눈다.
    private static bool BreaksLine(char c) => char.IsControl(c) || c is '\u2028' or '\u2029';

    public bool Accepts(string? line) =>
        !string.IsNullOrWhiteSpace(line) && line!.Length <= 96 && line == line.Trim()
        && !line.Any(BreaksLine) && !line.Contains('<') && !line.Contains('>')
        && (Focus == null || Focus.Matches(line, ListenerName))
        && (Lines == null || Lines.Contains(line, StringComparer.Ordinal))
        && (Choices.Count == 0 || Choices.Contains(line, StringComparer.Ordinal));
}

public sealed record SpeechMessage(string Role, string Content);

public interface IDialogueModel
{
    Task<string?> GenerateAsync(DialoguePrompt prompt, CancellationToken cancellationToken);
}
