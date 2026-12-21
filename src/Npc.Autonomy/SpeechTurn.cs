using Npc.Decision;
using Npc.Memory;

namespace Npc.Autonomy;

/// <summary>게임이 지금 두 사람에게 공개한 사실. Situation에는 대사가 아닌 현재 장면을 넣는다.</summary>
public sealed record SpeechScene(SpeechProfile Speaker, string Listener, string ListenerName, string Situation,
    bool CanTalk = true, string? Intent = null, CommandResult RequestOutcome = CommandResult.None);

public sealed class SpeechTurn
{
    internal Conversation Conversation { get; }
    internal SpeechScene Scene { get; }
    internal SpeechContext Context { get; }
    internal Func<Experience, string?>? Describe { get; }
    internal Task<DialogueResult> Reply { get; }
    private readonly SpeechLine? _last;
    private readonly CancellationToken _token;
    internal bool IsCurrent => !_token.IsCancellationRequested && ReferenceEquals(_last, Conversation.Last);
    public Task Ready => Reply;
    public DialogueSource? Source => Reply.IsCompletedSuccessfully ? Reply.Result.Source : null;

    internal SpeechTurn(Conversation conversation, SpeechScene scene, SpeechContext context,
        Func<Experience, string?>? describe, Task<DialogueResult> reply, CancellationToken token)
    {
        Conversation = conversation;
        Scene = scene;
        Context = context;
        Describe = describe;
        Reply = reply;
        _last = conversation.Last;
        _token = token;
    }
}

public sealed partial class NpcAgent
{
    private SpeechTurn? _pendingSpeech;

    /// <summary>발화가 없으면 먼저 말을 걸고, 있으면 그 말에 답한다. 모델에 넘길 자료는 여기서 복사한다.</summary>
    public SpeechTurn? TryBeginSpeech(Conversation conversation, SpeechScene scene, DialogueService service,
        Func<Experience, string?>? describe = null, int timeoutMilliseconds = 12000,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(conversation);
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(service);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(timeoutMilliseconds);
        if (_disposed || !scene.CanTalk || !Idle || HasPendingDialogue || cancellationToken.IsCancellationRequested ||
            !conversation.CanSpeak(Id, scene.Listener)) return null;

        var context = DescribeForSpeech(scene.Listener, scene.Speaker, describe, conversation.Last?.Text);
        var prompt = MakeSpeechPrompt(conversation, scene, context);
        var reply = service.SpeakAsync(prompt, timeoutMilliseconds, cancellationToken);
        return _pendingSpeech = new SpeechTurn(conversation, scene, context, describe, reply, cancellationToken);
    }

    /// <summary>게임 스레드에서 대화창에 표시할 때 한 번 호출한다. 미표시 응답은 기록하지 않는다.</summary>
    public bool TryPresentSpeech(SpeechTurn turn, Conversation conversation, SpeechScene scene, out DialogueResult? line,
        Func<string, bool>? approve = null)
    {
        line = null;
        if (_disposed || _pendingSpeech == null || turn != _pendingSpeech) return false;
        bool ValidTurn() => _pendingSpeech == turn && conversation == turn.Conversation &&
            turn.IsCurrent && Idle && scene == turn.Scene &&
            conversation.CanSpeak(Id, scene.Listener);
        if (ValidTurn() && !turn.Ready.IsCompleted) return false;
        try
        {
            if (!ValidTurn() || turn.Source != DialogueSource.Model) return false;
            var reply = turn.Reply.GetAwaiter().GetResult();
            if (!Conversation.ValidSpeech(reply.Text) || conversation.Lines.Any(l => l.Text == reply.Text) ||
                approve != null && (!approve(reply.Text) || !ValidTurn())) return false;

            var context = DescribeForSpeech(scene.Listener, scene.Speaker, turn.Describe, conversation.Last?.Text);
            // 생성이 오래 걸려도 같은 감정의 자연 감쇠만으로는 답을 버리지 않는다.
            if (!ValidTurn() || context with { Intensity = turn.Context.Intensity } != turn.Context) return false;
            conversation.Record(Id, reply.Text);
            LastSpokeAt = Tick;
            InvalidatePlan();
            line = reply;
            return true;
        }
        finally
        {
            if (_pendingSpeech == turn) _pendingSpeech = null;
        }
    }

    private static string Mood(SpeechContext context) => context.Emotion == null ? "평온" :
        (context.Intensity >= 65 ? "강한 " : context.Intensity < 30 ? "약한 " : "") + context.Emotion;

    private DialoguePrompt MakeSpeechPrompt(Conversation conversation, SpeechScene scene, SpeechContext context)
    {
        var profile = scene.Speaker;
        DialoguePrompt.Validate(profile.Name, 32);
        DialoguePrompt.Validate(profile.Personality, 80);
        DialoguePrompt.Validate(profile.Voice, 40);
        DialoguePrompt.Validate(scene.ListenerName, 32);
        DialoguePrompt.Validate(scene.Situation, 160);
        if (scene.Intent != null) DialoguePrompt.Validate(scene.Intent, 80);
        if (context.Emotion != null) DialoguePrompt.Validate(context.Emotion, 32);
        if (context.Memory != null) DialoguePrompt.Validate(context.Memory, 120);

        var trust = context.Trust < 40 ? "경계" : context.Trust >= 65 ? "신뢰" : "보통";
        bool polite = profile.Voice.Contains("존댓말", StringComparison.Ordinal);
        var role = polite ? $"당신은 {profile.Name} 입니다." : $"너는 {profile.Name}.";
        var outcome = scene.RequestOutcome switch
        {
            CommandResult.None => "",
            CommandResult.Accepted => "\n상대의 요청을 수락했습니다. 내가 할 일을 말하세요.",
            CommandResult.Refused => "\n상대의 요청을 거절했습니다. 할 수 없는 이유를 내 상황에 근거해 말하세요.",
            CommandResult.Unavailable => "\n현재 요청을 실행할 수 없습니다. 할 수 없는 이유를 내 상황에 근거해 말하세요.",
            _ => throw new ArgumentOutOfRangeException(nameof(scene))
        };
        var instruction = $"한국어 일상 대화. {role}\n[나] {profile.Name} ({profile.Personality}). 반드시 {profile.Voice}.\n" +
            $"[대화 상대] {scene.ListenerName} ({trust})\n[내 기분] {Mood(context)}\n[내 상황] {scene.Situation}" +
            (context.Memory == null ? "" : $"\n[내 기억] {context.Memory}") +
            (scene.Intent == null ? "" : $"\n[내 결정] {scene.Intent}") + outcome +
            "\n사실과 명칭을 바꾸지 말고 " + (polite ? "존댓말로 짧게 답하세요." : "짧게 대답해.");
        var messages = new List<SpeechMessage> { new("system", instruction) };
        if (conversation.Last == null)
            messages.Add(new("user", $"({profile.Name}의 차례. {scene.ListenerName}에게 먼저 말 걸기. {scene.Intent})"));
        else
            foreach (var entry in conversation.Lines)
                messages.Add(new(entry.Speaker == Id ? "assistant" : "user", entry.Text));
        bool automatic = conversation.Last == null || conversation.AutomaticTurns > 0;
        return DialoguePrompt.Speech(scene, messages.ToArray(), automatic);
    }
}
