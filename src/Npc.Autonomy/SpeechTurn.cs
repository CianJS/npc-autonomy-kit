using Npc.Decision;
using Npc.Execution;
using Npc.Memory;

namespace Npc.Autonomy;

/// <summary>게임이 지금 두 사람에게 공개한 사실. Situation에는 대사가 아닌 현재 장면을 넣는다.</summary>
public sealed record SpeechScene(SpeechProfile Speaker, string Listener, string ListenerName, string Situation,
    bool CanTalk = true, string? Intent = null, CommandResult RequestOutcome = CommandResult.None)
{
    /// <summary>게임이 대화와 병행해도 되는 동작으로 확인한 경우에만 켠다.</summary>
    public bool WhileWorking { get; init; }
    public SpeechFocus? Focus { get; init; }
}

public sealed class SpeechTurn
{
    internal Conversation Conversation { get; }
    internal SpeechScene Scene { get; }
    // SpeechScheduler에서 기다린 턴은 생성을 시작할 때의 맥락과 행동으로 갱신한다.
    internal SpeechContext Context { get; set; }
    internal Func<Experience, string?>? Describe { get; }
    internal Task<DialogueResult> Reply { get; }
    internal Guid ActionToken { get; set; }
    internal long? ReactionEvent { get; set; }
    private readonly SpeechLine? _last;
    private readonly CancellationToken _token;
    internal bool IsCurrent => !_token.IsCancellationRequested && ReferenceEquals(_last, Conversation.Last);
    public Task Ready => Reply;
    public DialogueSource? Source => Reply.IsCompletedSuccessfully ? Reply.Result.Source : null;

    internal SpeechTurn(Conversation conversation, SpeechScene scene, SpeechContext context,
        Func<Experience, string?>? describe, Task<DialogueResult> reply, CancellationToken token, Guid actionToken)
    {
        Conversation = conversation;
        Scene = scene;
        Context = context;
        Describe = describe;
        Reply = reply;
        _last = conversation.Last;
        _token = token;
        ActionToken = actionToken;
    }
}

public sealed partial class NpcAgent
{
    private SpeechTurn? _pendingSpeech;

    private bool CanSpeakDuring(SpeechScene scene) => Idle ||
        scene.WhileWorking && Execution.Current?.Phase == ActionPhase.Running &&
        Execution.Suspended == null && Execution.Pending?.RequestedId == null;

    internal bool Awaiting(SpeechTurn turn) => _pendingSpeech == turn && turn.IsCurrent;

    /// <summary>
    /// 선택 사항. 로딩 중 한 번 호출하고 await하면 첫 대화의 코드 초기화 비용 일부를 미리 치른다.
    /// 임시 NPC와 고정 응답으로 요청부터 표시까지 거친다. 실제 모델을 호출하거나 준비하지 않으며 기존 NPC와 대화는 바꾸지 않는다.
    /// 끝까지 거치지 못하면 <see cref="InvalidOperationException"/>으로 알린다.
    /// </summary>
    public static async Task WarmUpSpeechAsync()
    {
        using var npc = new NpcAgent("speaker");
        var conversation = new Conversation(npc.Id, "listener");
        conversation.Hear("listener", "안녕하세요?");
        var scene = new SpeechScene(new("화자", "차분함", "존댓말"), "listener", "상대", "대화 준비");
        var turn = npc.TryBeginSpeech(conversation, scene, new DialogueService(new WarmUpModel()))!;
        // 임시 NPC는 이 메서드만 쓰므로 나머지는 게임 스레드로 돌아가지 않고 처리한다.
        await turn.Ready.ConfigureAwait(false);
        if (!npc.TryPresentSpeech(turn, conversation, scene, out _))
            throw new InvalidOperationException($"Speech warm-up did not complete: {turn.Source}.");
    }

    private sealed class WarmUpModel : IDialogueModel
    {
        public Task<string?> GenerateAsync(DialoguePrompt prompt, CancellationToken cancellationToken) =>
            Task.FromResult<string?>("네, 반갑습니다.");
    }

    /// <summary>발화가 없으면 먼저 말을 걸고, 있으면 그 말에 답한다. 모델에 넘길 자료는 여기서 복사한다.</summary>
    public SpeechTurn? TryBeginSpeech(Conversation conversation, SpeechScene scene, DialogueService service,
        Func<Experience, string?>? describe = null, int timeoutMilliseconds = 12000,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(conversation);
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(service);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(timeoutMilliseconds);
        if (_disposed || !scene.CanTalk || !CanSpeakDuring(scene) || HasPendingDialogue || cancellationToken.IsCancellationRequested ||
            !conversation.CanSpeak(Id, scene.Listener)) return null;

        var context = DescribeForSpeech(scene.Listener, scene.Speaker, describe, conversation.Last?.Text);
        var prompt = MakeSpeechPrompt(conversation, scene, context);
        var reply = service.SpeakAsync(prompt, timeoutMilliseconds, cancellationToken);
        return _pendingSpeech = new SpeechTurn(conversation, scene, context, describe, reply, cancellationToken, CurrentToken);
    }

    /// <summary>게임 스레드에서 대화창에 표시할 때 한 번 호출한다. 미표시 응답은 기록하지 않는다.</summary>
    public bool TryPresentSpeech(SpeechTurn turn, Conversation conversation, SpeechScene scene, out DialogueResult? line,
        Func<string, bool>? approve = null)
    {
        line = null;
        if (_disposed || _pendingSpeech == null || turn != _pendingSpeech) return false;
        bool ValidTurn() => _pendingSpeech == turn && conversation == turn.Conversation &&
            turn.IsCurrent && scene == turn.Scene && CanSpeakDuring(scene) && CurrentToken == turn.ActionToken &&
            (turn.ReactionEvent is not long eventId || Perceived(eventId)) &&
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
        if (scene.Focus != null && scene.RequestOutcome != CommandResult.None)
            throw new ArgumentException("Choose a speech focus or a command response.", nameof(scene));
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
        var instruction = scene.Focus == null
            ? $"한국어 일상 대화. {role}\n[나] {profile.Name} ({profile.Personality}). 반드시 {profile.Voice}.\n" +
            $"[대화 상대] {scene.ListenerName} ({trust})\n[내 기분] {Mood(context)}\n[내 상황] {scene.Situation}" +
            (context.Memory == null ? "" : $"\n[내 기억] {context.Memory}") +
            (scene.Intent == null ? "" : $"\n[내 결정] {scene.Intent}") + outcome +
            "\n사실과 명칭을 바꾸지 말고 " + (polite ? "존댓말로 짧게 답하세요." : "짧게 대답해.")
            : $"당신은 {profile.Name}, {profile.Personality}. {profile.Voice}.\n" +
                $"내 기분은 {Mood(context)}. 상대는 {scene.ListenerName}({trust}).\n{scene.Situation}" +
                (context.Memory == null ? "" : $"\n내 기억은 {context.Memory}");
        string? opening = null;
        if (scene.Focus is { } focus)
        {
            var form = focus.Form switch
            {
                SpeechForm.Question => "질문",
                SpeechForm.Request => "부탁",
                _ => "대사"
            };
            var goal = $"내 입장에서 ‘{focus.Topic}’을 넣어 {form} 한 문장만. 인사와 소개 생략." +
                (scene.Intent == null ? "" : $"\n{scene.Intent}");
            if (conversation.Last == null) opening = goal;
            else instruction += "\n" + goal;
        }
        var messages = new List<SpeechMessage> { new("system", instruction) };
        if (conversation.Last == null)
            messages.Add(new("user", opening ?? $"({profile.Name}의 차례. {scene.ListenerName}에게 먼저 말 걸기. {scene.Intent})"));
        else
            foreach (var entry in conversation.Lines)
                messages.Add(new(entry.Speaker == Id ? "assistant" : "user", entry.Text));
        bool automatic = conversation.Last == null || conversation.AutomaticTurns > 0;
        return DialoguePrompt.Speech(scene, messages.ToArray(), automatic);
    }
}
