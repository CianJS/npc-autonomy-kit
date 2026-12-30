using Npc.Memory;

namespace Npc.Autonomy;

/// <summary>게임은 이 인물의 기억, 상대에 대한 신뢰·감정, 성향을 읽고 이번에 할 말이 없으면 null을 반환한다.</summary>
public sealed record DialogueContext(Recollection Memory, int Trust, int Emotion, int Preference);
public sealed record DialogueTopic(string MemoryKey, string EmotionKey, string PreferenceKey,
    Func<DialogueContext, DialogueLine?> Compose);

/// <summary>사실 부분은 게임이 확정한다. 말투에 맞춘 표현 후보 중 첫 번째가 기본 대사다.</summary>
public sealed record DialogueLine(string Fact, DialoguePrompt Expression);

public sealed class DialogueTurn
{
    private readonly NpcAgent _speaker;
    internal DialogueActivity Activity { get; }
    internal DialogueTopic Topic { get; }
    internal DialogueLine Line { get; }
    internal Task<DialogueResult> Reply { get; }
    internal CancellationToken Cancellation { get; }
    public string Listener { get; }
    public long EventId { get; }
    public Task Ready => Reply;

    /// <summary>게임 스레드에서 읽는다. 캐시와 기본 대사에는 모델 표식이나 시간이 없다.</summary>
    public DialogueDisplayState GetDisplay(DialogueDisplaySettings settings) =>
        Activity.Read(settings, !Ready.IsCompleted && _speaker.Awaiting(this));

    internal DialogueTurn(NpcAgent speaker, DialogueActivity activity, DialogueTopic topic, DialogueLine line, string listener, long eventId,
        Task<DialogueResult> reply, CancellationToken cancellation)
    {
        _speaker = speaker;
        Activity = activity;
        Topic = topic;
        Line = line;
        Listener = listener;
        EventId = eventId;
        Reply = reply;
        Cancellation = cancellation;
    }
}

public sealed partial class NpcAgent
{
    private DialogueTurn? _pendingTurn;
    internal bool Awaiting(DialogueTurn turn) => _pendingTurn == turn && !turn.Cancellation.IsCancellationRequested && Idle;
    public long? LastSpokeAt { get; private set; }

    /// <summary>게임이 허용한 순서로 주제를 검사한다. 접근·대화 동의 등은 게임이 canTalk로 전달한다.</summary>
    public DialogueTurn? TryBeginDialogue(string listener, bool canTalk, IReadOnlyList<DialogueTopic> topics,
        DialogueService service, long cooldownTicks = 0, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(listener);
        ArgumentNullException.ThrowIfNull(topics);
        ArgumentNullException.ThrowIfNull(service);
        ArgumentOutOfRangeException.ThrowIfNegative(cooldownTicks);
        if (_disposed || !canTalk || cancellationToken.IsCancellationRequested || listener == Id ||
            !Idle || HasPendingDialogue ||
            LastSpokeAt is long last && Tick - last < cooldownTicks) return null;

        foreach (var topic in topics)
        {
            ArgumentNullException.ThrowIfNull(topic);
            ArgumentNullException.ThrowIfNull(topic.Compose);
            ArgumentException.ThrowIfNullOrWhiteSpace(topic.MemoryKey);
            ArgumentException.ThrowIfNullOrWhiteSpace(topic.EmotionKey);
            ArgumentException.ThrowIfNullOrWhiteSpace(topic.PreferenceKey);
            if (!Recollections.TryGetValue(topic.MemoryKey, out var memory) || memory.MentionedAt != null ||
                memory.Latest.SubjectId != listener || memory.Latest.Perception != PerceptionType.Direct) continue;
            var line = Compose(topic, memory, listener);
            if (line == null) continue;
            ArgumentException.ThrowIfNullOrWhiteSpace(line.Fact);
            if (line.Expression?.Choices.Count is null or 0)
                throw new ArgumentException("A proactive line needs approved expressions.", nameof(topics));
            var activity = new DialogueActivity();
            var reply = service.ReplyAsync(line.Expression, line.Expression.Choices[0], cancellationToken, activity);
            return _pendingTurn = new DialogueTurn(this, activity, topic, line, listener, memory.Latest.Id, reply, cancellationToken);
        }
        return null;
    }

    /// <summary>게임 스레드에서 표시 직전에 호출한다. 준비 중이면 기다리지 않고 false를 반환한다.</summary>
    public bool TryPresentDialogue(DialogueTurn turn, string listener, bool canTalk, out DialogueResult? result)
    {
        result = null;
        if (_disposed || _pendingTurn == null || turn != _pendingTurn) return false;
        bool valid = canTalk && listener == turn.Listener && !turn.Cancellation.IsCancellationRequested && Idle;
        if (valid && !turn.Ready.IsCompleted) return false;
        _pendingTurn = null;
        if (!valid || !turn.Ready.IsCompletedSuccessfully ||
            !Recollections.TryGetValue(turn.Topic.MemoryKey, out var memory) ||
            memory.Latest.Id != turn.EventId || memory.MentionedAt != null) return false;

        var current = Compose(turn.Topic, memory, listener);
        var original = turn.Line.Expression;
        if (current?.Fact != turn.Line.Fact || current.Expression?.Scene != original.Scene ||
            current.Expression.Voice != original.Voice || !current.Expression.Choices.SequenceEqual(original.Choices) ||
            !TryMarkMentioned(turn.Topic.MemoryKey, turn.EventId)) return false;
        var reply = turn.Reply.GetAwaiter().GetResult();
        result = reply with { Text = turn.Line.Fact + " " + reply.Text };
        if (reply.Source == DialogueSource.Model) turn.Activity.Presented();
        return true;
    }

    // 명시적 요청이 기다리는 동안에는 끼어들지 않는다. 표시하면 언급 처리로 그 명령의 계획까지 무효화된다.
    private bool HasPendingDialogue => _pendingTurn is { Cancellation.IsCancellationRequested: false }
        || _pendingSpeech is { IsCurrent: true };

    private void DiscardDialogue()
    {
        _pendingTurn = null;
        _pendingSpeech = null;
    }

    private bool Idle => Execution.Current == null && Execution.Suspended == null &&
        Execution.Pending?.RequestedId == null;

    private DialogueLine? Compose(DialogueTopic topic, Recollection memory, string listener) =>
        topic.Compose(new(memory, Trust.Get(listener), Emotions.Get(listener, topic.EmotionKey),
            PreferenceFor(topic.PreferenceKey)));
}
