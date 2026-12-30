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

    /// <summary>
    /// NPC가 가진 동기를 이 상대에게 말해도 되는 120자 이내의 문장으로 바꾼다. 숨길 동기는 null을 돌려준다.
    /// 요청과 표시 때 여러 번 불리므로 상태를 읽기만 한다. 함수가 바뀐 것만으로는 다른 장면이 아니지만,
    /// 표시할 때 넘긴 장면의 함수가 그 동기를 숨기거나 다른 문장을 돌려주면 이미 만든 말도 버린다.
    /// </summary>
    public Func<SpeechCue, string?>? Motive { get; init; }
    /// <summary>켜면 이 상대에게 아직 말하지 않은 동기가 있을 때만 먼저 말을 건다. 대답에는 영향이 없다.</summary>
    public bool OnlyNewMotive { get; init; }

    /// <summary>선택 사항. 게임이 공개한 이름으로 실제 동기와 부탁에 대한 답을 말하게 한다. Motive처럼 표시할 때의 장면으로 다시 확인한다.</summary>
    public SpeechFacts? Facts { get; init; }

    /// <summary>
    /// 중요한 질문에만 지정한다. 요청과 표시 때 현재 공개 가능한 게임 기록을 읽고 다르면 답을 버린다.
    /// null을 반환하면 묵비하고, Unknown이면 모른다고 답한다. 모델은 호출하지 않는다.
    /// </summary>
    public Func<SpeechRecord?>? ReadRecord { get; init; }

    /// <summary>두 사람에게 지금 공개할 수 있는 장부 항목을 최대 64건 읽는다. 질문으로 직접 고르지 않는다.</summary>
    public Func<IEnumerable<SpeechRecord>>? ReadRecords { get; init; }

    /// <summary>직접 겪은 미해결·미만료 기억을 현재 상대에게 공개 가능한 사실로 바꾼다. 숨길 기억은 null이다.</summary>
    public Func<Experience, SpeechRecord?>? RecallRecord { get; init; }

    internal bool HasRecords => ReadRecords != null || RecallRecord != null;

    internal bool Matches(SpeechScene other) => this == other || (ReadRecord == null) == (other.ReadRecord == null) &&
        (ReadRecords == null, RecallRecord == null) == (other.ReadRecords == null, other.RecallRecord == null) &&
        this with { Motive = other.Motive, Facts = other.Facts, ReadRecord = other.ReadRecord,
            ReadRecords = other.ReadRecords, RecallRecord = other.RecallRecord } == other &&
        (Facts != null, Facts?.Answer != null, Facts?.AskedWhy, Facts?.Partner != null) ==
        (other.Facts != null, other.Facts?.Answer != null, other.Facts?.AskedWhy, other.Facts?.Partner != null);
}

public sealed class SpeechTurn
{
    private readonly NpcAgent _speaker;
    internal DialogueActivity Activity { get; }
    internal Conversation Conversation { get; }
    internal SpeechScene Scene { get; }
    // SpeechScheduler에서 기다린 턴은 생성을 시작할 때의 맥락으로 갱신한다. 행동은 요청할 때의 것이어야 한다.
    internal SpeechContext Context { get; set; }
    internal Func<Experience, string?>? Describe { get; }
    internal Task<DialogueResult> Reply { get; }
    internal Guid ActionToken { get; }
    internal long? ReactionEvent { get; set; }
    // SpeechScheduler가 준비된 답에 정한 표시 기한. 직접 요청한 턴에는 없다.
    internal Func<bool>? Overdue { get; set; }
    private readonly SpeechLine? _last;
    private readonly CancellationToken _token;
    internal bool IsCurrent => !_token.IsCancellationRequested && ReferenceEquals(_last, Conversation.Last) && Overdue?.Invoke() != true;
    public Task Ready => Reply;
    public DialogueSource? Source => Reply.IsCompletedSuccessfully ? Reply.Result.Source : null;
    /// <summary>게임 스레드에서 읽는다. 대기열과 미승인 응답에는 생성 완료 표식을 붙이지 않는다.</summary>
    public DialogueDisplayState GetDisplay(DialogueDisplaySettings settings) =>
        Activity.Read(settings, !Ready.IsCompleted && _speaker.Awaiting(this) && ActionToken == _speaker.CurrentToken);
    /// <summary>이 말에 쓴 동기. 게임이 표정이나 기록에 쓸 수 있다.</summary>
    public SpeechCue? Cue => Context.Cue;
    /// <summary>실제 답을 정해진 문장 틀로 전하는 턴이면 그 답이다. 자유롭게 생성하거나 다른 상대를 고른 이유를 말하는 턴이면 null이다.</summary>
    public RequestAnswer? Answer => Context.Fact is { Choice: false } fact ? fact.Answer : null;

    internal SpeechTurn(NpcAgent speaker, DialogueActivity activity, Conversation conversation, SpeechScene scene, SpeechContext context,
        Func<Experience, string?>? describe, Task<DialogueResult> reply, CancellationToken token, Guid actionToken)
    {
        _speaker = speaker;
        Activity = activity;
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

    private static readonly Lazy<Task> SpeechPreparation = new(() => Task.Run(PrepareSpeechCoreAsync));

    /// <summary>
    /// 선택 사항. 로딩 중 한 번 호출하고 await하면 첫 대화의 코드 초기화 비용 일부를 미리 치른다.
    /// 임시 NPC와 고정 응답으로 요청부터 표시까지 거친다. 실제 모델을 호출하거나 준비하지 않으며 기존 NPC와 대화는 바꾸지 않는다.
    /// 같은 런타임의 호출은 준비 작업 하나를 공유한다. 끝까지 거치지 못하면 <see cref="InvalidOperationException"/>으로 알린다.
    /// </summary>
    public static Task WarmUpSpeechAsync() => SpeechPreparation.Value;

    private static async Task PrepareSpeechCoreAsync()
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

        if (ContextFor(conversation, scene, describe) is not { } context) return null;
        ValidateSpeech(scene, context);
        var activity = new DialogueActivity();
        var reply = context.Record is { } record
            ? Task.FromResult(record.Reply(context.Profile))
            : service.SpeakAsync(MakeSpeechPrompt(conversation, scene, context), timeoutMilliseconds, cancellationToken, activity);
        return _pendingSpeech = new SpeechTurn(this, activity, conversation, scene, context, describe, reply, cancellationToken, CurrentToken);
    }

    /// <summary>게임 스레드에서 대화창에 표시할 때 한 번 호출한다. 미표시 응답은 기록하지 않는다.</summary>
    public bool TryPresentSpeech(SpeechTurn turn, Conversation conversation, SpeechScene scene, out DialogueResult? line,
        Func<string, bool>? approve = null)
    {
        line = null;
        if (_disposed || _pendingSpeech == null || turn != _pendingSpeech) return false;
        bool ValidTurn() => _pendingSpeech == turn && conversation == turn.Conversation &&
            turn.IsCurrent && scene.Matches(turn.Scene) && CanSpeakDuring(scene) && CurrentToken == turn.ActionToken &&
            (turn.ReactionEvent is not long eventId || Perceived(eventId)) &&
            conversation.CanSpeak(Id, scene.Listener);
        if (ValidTurn() && !turn.Ready.IsCompleted) return false;
        try
        {
            if (!ValidTurn() || (turn.Context.Record == null
                ? turn.Source is not (DialogueSource.Model or DialogueSource.Memory)
                : turn.Source != DialogueSource.Record)) return false;
            var reply = turn.Reply.GetAwaiter().GetResult();
            // 플레이어가 다시 물으면 같은 장부 답을 줄 수 있다. NPC끼리의 반복과 모델의 복창은 계속 막는다.
            bool recheck = reply.Source is DialogueSource.Record or DialogueSource.Memory && conversation.AutomaticTurns == 0;
            if (!Conversation.ValidSpeech(reply.Text) || (!recheck && conversation.Lines.Any(l => l.Text == reply.Text)) ||
                OnlyRepeatsScene(turn, reply.Text) ||
                approve != null && (!approve(reply.Text) || !ValidTurn())) return false;

            var context = PublicContext(scene, turn.Describe, conversation.Last?.Text);
            SpeechAnswer? answer = null;
            bool holds = MotiveHolds(scene, turn.Context) && FactHolds(conversation, scene, turn.Context, reply.Text, out answer);
            // 생성이 오래 걸려도 같은 감정의 자연 감쇠만으로는 답을 버리지 않는다.
            if (!ValidTurn() || !holds || context with { Intensity = turn.Context.Intensity, Cue = turn.Context.Cue,
                Motive = turn.Context.Motive, GoalRun = turn.Context.GoalRun, Fact = turn.Context.Fact } != turn.Context) return false;
            conversation.Record(Id, reply.Text);
            if (scene.Facts != null && (answer != null || turn.Cue != null)) conversation.Tell(turn.Context, answer);
            LastSpokeAt = Tick;
            if (turn.Cue is { } cue) MarkUsed(scene.Listener, cue);
            InvalidatePlan();
            line = reply;
            if (reply.Source == DialogueSource.Model) turn.Activity.Presented();
            return true;
        }
        finally
        {
            if (_pendingSpeech == turn) _pendingSpeech = null;
        }
    }

    private static string Mood(SpeechContext context) => context.MoodHidden ? "밝히지 않음" : context.Emotion == null ? "평온" :
        (context.Intensity >= 65 ? "강한 " : context.Intensity < 30 ? "약한 " : "") + context.Emotion;

    // 프롬프트를 만들지 않는 예약과 예측도 잘못된 장면은 바로 알린다.
    private static void ValidateSpeech(SpeechScene scene, SpeechContext context)
    {
        var profile = context.Profile;
        DialoguePrompt.Validate(profile.Name, 32);
        DialoguePrompt.Validate(profile.Personality, 80);
        DialoguePrompt.Validate(profile.Voice, 40);
        DialoguePrompt.Validate(scene.ListenerName, 32);
        DialoguePrompt.Validate(scene.Situation, 160);
        if (scene.Intent != null) DialoguePrompt.Validate(scene.Intent, 80);
        if (scene.Focus != null && scene.RequestOutcome != CommandResult.None)
            throw new ArgumentException("Choose a speech focus or a command response.", nameof(scene));
        if (context.Fact != null && (scene.Focus != null || scene.Intent != null || scene.RequestOutcome != CommandResult.None))
            throw new ArgumentException("A grounded answer already carries the decision.", nameof(scene));
        if (context.Emotion != null) DialoguePrompt.Validate(context.Emotion, 32);
        if (context.Memory != null) DialoguePrompt.Validate(context.Memory, 120);
        if (context.Motive != null) DialoguePrompt.Validate(context.Motive, 120);
        if (scene.RequestOutcome is < CommandResult.None or > CommandResult.Unavailable) throw new ArgumentOutOfRangeException(nameof(scene));
    }

    private DialoguePrompt MakeSpeechPrompt(Conversation conversation, SpeechScene scene, SpeechContext context)
    {
        var profile = context.Profile;
        var trust = context.Trust < 40 ? "경계" : context.Trust >= 65 ? "신뢰" : "보통";
        bool polite = Polite(profile);
        // 이미 한 말은 표시되지 않으므로 고르지 못하게 한다.
        var lines = context.Fact?.Lines(polite).Where(line => conversation.Lines.All(l => l.Text != line)).ToArray();
        var role = polite ? $"당신은 {profile.Name} 입니다." : $"너는 {profile.Name}.";
        var outcome = scene.RequestOutcome switch
        {
            CommandResult.None => "",
            CommandResult.Accepted => "\n상대의 요청을 수락했습니다. 내가 할 일을 말하세요.",
            CommandResult.Refused => "\n상대의 요청을 거절했습니다. 할 수 없는 이유를 내 상황에 근거해 말하세요.",
            _ => "\n현재 요청을 실행할 수 없습니다. 할 수 없는 이유를 내 상황에 근거해 말하세요."
        };
        var instruction = scene.Focus == null
            ? $"한국어 일상 대화. {role}\n[나] {profile.Name} ({profile.Personality}). 반드시 {profile.Voice}.\n" +
            $"[대화 상대] {scene.ListenerName} ({trust})\n[내 기분] {Mood(context)}" +
            (context.Manner == null ? "" : $"\n[내 태도] {context.Manner}") + $"\n[내 상황] {scene.Situation}" +
            (context.Memory == null ? "" : $"\n[내 기억] {context.Memory}") +
            (context.Motive == null ? "" : $"\n[내 속마음] {context.Motive}") +
            (scene.Intent == null ? "" : $"\n[내 결정] {scene.Intent}") + outcome +
            "\n사실과 명칭을 바꾸지 말고 " + (polite ? "존댓말로 짧게 답하세요." : "짧게 대답해.")
            : $"당신은 {profile.Name}, {profile.Personality}. {profile.Voice}.\n" +
                $"내 기분은 {Mood(context)}. 상대는 {scene.ListenerName}({trust}).\n" +
                (context.Manner == null ? "" : $"내 태도는 {context.Manner}.\n") + scene.Situation +
                (context.Memory == null ? "" : $"\n내 기억은 {context.Memory}") +
                (context.Motive == null ? "" : $"\n내 속마음은 {context.Motive}");
        string? opening = null;
        if (lines != null)
        {
            instruction += $"\n{context.Fact!.Statement}";
            var choose = "아래에서 내 성격과 기분에 맞는 말 하나를 골라 글자를 바꾸지 말고 그대로 말하세요.\n" + string.Join("\n", lines);
            if (conversation.Last == null) opening = choose;
            else instruction += "\n" + choose;
        }
        else if (scene.Focus is { } focus)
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
        // 작은 모델은 속마음이 시스템 글에만 있으면 인사나 잡담을 한다. 옮길 문장을 마지막 요청에 직접 넣는다.
        else if (conversation.Last == null && context.Motive != null && scene.Intent == null && scene.RequestOutcome == CommandResult.None)
            opening = !polite && context.Cue?.Kind == SpeechCueKind.Goal
                // 반말에서는 주어 없는 욕구를 두고 장면만 설명하기도 했다. 역할문과 같은 반말로 부탁하고 속마음을 맨 끝에 둔다.
                ? $"너는 {profile.Name} 본인이야. {scene.ListenerName}에게 직접 말해. 말투는 {profile.Voice}.\n" +
                $"아래 속마음은 {scene.ListenerName}의 것이 아니라 {profile.Name} 자신의 것이고, 빠진 주어는 ‘나’야. " +
                "주변 장면 말고 이 속마음을 내가 하는 말로 바꿔. " +
                "누가 무엇을 했는지, 원인, 상태, 바람을 그대로 담아 자연스러운 대사 한 문장만 말해. 없는 일은 지어내지 마. 인사, 설명, 군말 생략.\n" +
                $"‘나’({profile.Name})의 속마음: {context.Motive}"
                : $"{scene.ListenerName}에게 직접 하는 말로 속마음 바꾸기. 말하는 사람은 {profile.Name} 본인, 말투는 {profile.Voice}.\n" +
                $"속마음: {context.Motive}\n" +
                // 욕구를 적은 문장에는 주어가 없을 때가 많아, 작은 모델이 상대의 것으로 말하거나 원인을 지어냈다.
                (context.Cue?.Kind != SpeechCueKind.Goal ? "" :
                    $"이 상태와 바람은 {scene.ListenerName}의 것이 아니라 {profile.Name} 자신의 것. 주어가 없으면 모두 {profile.Name} 자신이므로 1인칭으로 말하기. " +
                    "적힌 원인, 상태, 바람을 그대로 담고, 없는 행위자를 지어내거나 원인을 주변 상황으로 바꾸지 않기.\n") +
                "누가 무엇을 했고 하지 않았는지, 어떤 감정인지 뜻을 그대로 담아 자연스러운 대사 한 문장만. 인사, 설명, 군말 생략.";
        var messages = new List<SpeechMessage> { new("system", instruction) };
        if (conversation.Last == null)
            messages.Add(new("user", opening ?? $"({profile.Name}의 차례. {scene.ListenerName}에게 먼저 말 걸기. {scene.Intent ?? (context.Motive == null ? null : "속마음에서 우러난 말")})"));
        else
            foreach (var entry in conversation.Lines)
                messages.Add(new(entry.Speaker == Id ? "assistant" : "user", entry.Text));
        bool automatic = conversation.Last == null || conversation.AutomaticTurns > 0;
        // 기록과 준비한 앞부분은 그대로 두고, 기억에 대한 대답에만 질문 뒤에 근거를 덧붙인다.
        string? guide = !automatic && context.Memory != null && lines == null && scene.Focus == null &&
            scene.Intent == null && scene.RequestOutcome == CommandResult.None && context.Motive == null &&
            AsksForConfirmation(conversation.Last!.Text)
            ? $"[{scene.ListenerName}의 말] {conversation.Last.Text}\n[사실 확인] {context.Memory}. {scene.Situation}.\n" +
              $"위 사실에서 나는 {profile.Name}. 질문이 틀리면 바로잡고, 알 수 없으면 모른다고 대답해. " +
              $"인사나 소개 없이 {profile.Voice}로 짧게 답해."
            : null;
        var check = !automatic && lines == null && !HasOwnPurpose(scene) && context.Motive == null &&
            scene.Facts == null && ChecksClaim(conversation.Last!.Text)
            ? CheckRecall(context, scene, conversation.Last.Text) : null;
        return DialoguePrompt.Speech(scene, messages.ToArray(), automatic, lines, guide, check);
    }

    // 확인하는 말끝에만 힌트를 붙인다. 열린 질문이나 취향을 묻는 말까지 과거 사건에 묶지 않는다.
    // 이 휴리스틱에는 실행 권한이나 사실 판정을 맡기지 않는다.
    private static bool AsksForConfirmation(string text)
    {
        string question = text.TrimEnd('?', '!', '.', '…', '~');
        bool Ends(string ending) => question.EndsWith(ending, StringComparison.Ordinal);
        if (!(Ends("지") || Ends("죠") || Ends("지요") || Ends("잖아") || Ends("잖아요") ||
              Ends("맞나") || Ends("맞아") || Ends("맞아요") || Ends("맞나요"))) return false;
        // 의견·선호를 묻는 종결어는 사실 관계를 확인하는 질문으로 취급하지 않는다.
        string last = question[(question.LastIndexOf(' ') + 1)..];
        if (last.StartsWith("지냈", StringComparison.Ordinal) || last.StartsWith("지내", StringComparison.Ordinal) ||
            last.StartsWith("괜찮", StringComparison.Ordinal) || last.StartsWith("좋겠", StringComparison.Ordinal) ||
            last.StartsWith("잘했", StringComparison.Ordinal) || last.StartsWith("좋아하", StringComparison.Ordinal) ||
            last.StartsWith("싫어하", StringComparison.Ordinal) || last.StartsWith("멋지", StringComparison.Ordinal)) return false;
        foreach (string word in WordsOf(question))
            if (word.StartsWith("뭐", StringComparison.Ordinal) || word.StartsWith("어디", StringComparison.Ordinal) ||
                word.StartsWith("누구", StringComparison.Ordinal) || word.StartsWith("어떻", StringComparison.Ordinal) ||
                word.StartsWith("어떻게", StringComparison.Ordinal) || word.StartsWith("언제", StringComparison.Ordinal) ||
                word is "누가" or "왜" or "몇" or "어느" or "무슨") return false;
        return true;
    }
}
