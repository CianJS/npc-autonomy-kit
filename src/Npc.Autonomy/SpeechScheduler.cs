using System.Diagnostics;
using Npc.Memory;

namespace Npc.Autonomy;

/// <summary>뒤에 있을수록 먼저 생성한다. 같은 우선순위는 들어온 순서를 따른다.</summary>
public enum SpeechPriority { Background, Nearby, Player }

/// <summary>
/// 선택 사항. 한 세계의 생성 대화를 우선순위대로 한 건씩 보내고, 곧 필요할 대사를 미리 생성한다.
/// 모든 호출은 게임 스레드에서 한다. 직접 호출하는 TryBeginSpeech와 DialogueService의 동작은 바꾸지 않는다.
/// 예측은 표시·기록·저장하지 않으며 NPC를 대화 중으로 만들지도 않는다.
/// </summary>
public sealed class SpeechScheduler : IDisposable
{
    // Turn이 없으면 예측이다. Draft는 시작한 생성이며 NPC의 대기 중인 발화로 등록하지 않는다.
    private sealed class Job(NpcAgent agent, Conversation conversation, SpeechScene scene,
        Func<Experience, string?>? describe, SpeechPriority priority, long expires)
    {
        public NpcAgent Agent { get; } = agent;
        public Conversation Conversation { get; } = conversation;
        public SpeechLine? Last { get; } = conversation.Last;
        public SpeechScene Scene { get; set; } = scene;
        public Func<Experience, string?>? Describe { get; set; } = describe;
        public SpeechPriority Priority { get; set; } = priority;
        public long Expires { get; set; } = expires;
        public SpeechTurn? Turn { get; init; }
        public TaskCompletionSource<DialogueResult>? Reply { get; init; }
        public SpeechTurn? Draft { get; set; }
        public CancellationTokenSource? Stop { get; set; }
        public bool Predicted { get; set; }
        // 실제 요청은 우선순위와 관계없이 모든 예측보다 앞선다.
        public int Rank => (Turn != null ? 3 : 0) + (int)Priority;
    }

    private readonly DialogueService _service;
    private readonly int _timeout;
    private readonly int _lifetime;
    private readonly int _capacity;
    private readonly List<Job> _jobs = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private bool _working;
    private bool _disposed;

    /// <param name="service">직접 호출과도 공유할 수 있는 세계의 대화 서비스.</param>
    /// <param name="timeoutMilliseconds">생성 한 건의 제한 시간.</param>
    /// <param name="lifetimeMilliseconds">
    /// 실제 시간 기준. 예측은 마지막 Prefetch부터, 요청은 접수부터 답이 준비될 때까지, 준비된 답은 그때부터 표시까지의 상한이다.
    /// </param>
    /// <param name="capacity">기다리는 요청과 보관 중인 예측을 합친 상한.</param>
    public SpeechScheduler(DialogueService service, int timeoutMilliseconds = 12000,
        int lifetimeMilliseconds = 30000, int capacity = 16)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(timeoutMilliseconds);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(lifetimeMilliseconds);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        _service = service;
        _timeout = timeoutMilliseconds;
        _lifetime = lifetimeMilliseconds;
        _capacity = capacity;
    }

    /// <summary>
    /// 곧 필요할 대사를 미리 생성하도록 등록한다. NPC와 대화마다 하나만 두며, 같은 맥락이면 기한만 늘리고 달라졌으면 교체한다.
    /// 이 맥락의 예측이 대기·생성·보관 중이면 true다. 실패한 예측은 기한이 지날 때까지 다시 시도하지 않는다.
    /// 지금 말할 수 없거나 새로 꺼낼 동기가 없는 장면이면 false이고, 이 대화의 이전 예측도 거둔다.
    /// </summary>
    public bool Prefetch(NpcAgent agent, Conversation conversation, SpeechScene scene,
        SpeechPriority priority = SpeechPriority.Nearby, Func<Experience, string?>? describe = null)
    {
        Check(agent, conversation, scene, priority);
        // 다른 답을 기다리는 동안 새로 등록하지는 않지만, 이미 있는 예측은 지금 장면에 맞춘다.
        if (_disposed || _working) return false;
        _working = true;
        try
        {
            Sweep();
            if (agent.IsAwaitingDialogue && FindPrediction(agent, conversation) == null) return false;
            var context = scene.ReadRecord == null ? agent.PrepareSpeech(conversation, scene, describe) : null;
            if (context?.Record != null) context = null;
            var old = Refresh(agent, conversation, scene, describe, context);
            if (context == null || _disposed || agent.IsAwaitingDialogue) return false;

            if (old != null)
            {
                if (old.Draft != null && Failed(old.Draft)) return false;
                (old.Priority, old.Expires) = (priority, _clock.ElapsedMilliseconds + _lifetime);
                return true;
            }
            var job = new Job(agent, conversation, scene, describe, priority, _clock.ElapsedMilliseconds + _lifetime);
            if (!MakeRoom(job)) return false;
            _jobs.Add(job);
            return true;
        }
        finally { _working = false; }
    }

    /// <summary>
    /// 실제 발화를 요청한다. TryBeginSpeech와 같은 조건을 검사하고, 받은 턴은 NpcAgent.TryPresentSpeech로 표시한다.
    /// 맥락이 같은 예측은 한 번만 이어받고 다르면 버린다. 서비스가 사용 중이면 Busy로 끝내지 않고 기다린다.
    /// 같은 NPC의 더 낮은 우선순위 요청은 취소하고 대신한다.
    /// </summary>
    public SpeechTurn? Request(NpcAgent agent, Conversation conversation, SpeechScene scene,
        SpeechPriority priority = SpeechPriority.Player, Func<Experience, string?>? describe = null,
        CancellationToken cancellationToken = default)
    {
        Check(agent, conversation, scene, priority);
        if (_disposed || _working || cancellationToken.IsCancellationRequested) return null;
        _working = true;
        try
        {
            Sweep();
            var context = agent.PrepareSpeech(conversation, scene, describe);
            var prediction = Refresh(agent, conversation, scene, describe, context);
            if (context == null || _disposed || cancellationToken.IsCancellationRequested) return null;

            var earlier = _jobs.Find(j => j.Turn != null && j.Agent == agent);
            if (earlier != null && earlier.Priority < priority) Remove(earlier);
            var reply = new TaskCompletionSource<DialogueResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            var turn = agent.ReserveSpeech(conversation, scene, context, describe, reply.Task, cancellationToken);
            if (turn == null) return null;

            var job = new Job(agent, conversation, scene, describe, priority, _clock.ElapsedMilliseconds + _lifetime)
                { Turn = turn, Reply = reply };
            if (prediction?.Draft is { } draft && !Failed(draft))
            {
                (job.Draft, job.Stop, job.Predicted) = (draft, prediction.Stop, true);
                turn.Activity.Draft = draft.Activity;
                _jobs.Remove(prediction);
            }
            else if (prediction != null) Remove(prediction);
            if (!MakeRoom(job))
            {
                Remove(job);
                return null;
            }
            _jobs.Add(job);
            if (context.Record is { } record)
            {
                turn.Overdue = () => _clock.ElapsedMilliseconds >= job.Expires;
                reply.TrySetResult(record.Reply(context.Profile));
            }
            else Deliver(job);
            return turn;
        }
        finally { _working = false; }
    }

    /// <summary>
    /// 프레임마다 한 번 호출한다. 끝난 생성을 요청에 전달하고 다음 생성을 최대 한 건 시작하며, 기다리지 않는다.
    /// spareTime이 false면 Player 우선순위의 실제 요청만 새로 시작한다. 이미 시작한 생성은 멈추지 않는다.
    /// </summary>
    public void Pump(bool spareTime = true) => Pump(spareTime ? SpeechPriority.Background : SpeechPriority.Player, spareTime);

    /// <summary>
    /// 지정한 우선순위 이상만 새로 시작한다. CPU를 게임과 나눠 쓰면 Nearby와 false로
    /// 화면 근처의 실제 요청만 받고, 먼 대화와 예측은 여유가 생길 때까지 보류할 수 있다.
    /// 대기 중에도 만료·취소를 처리하며 진행 중인 실제 생성은 끊지 않는다.
    /// </summary>
    public void Pump(SpeechPriority minimumPriority, bool allowPredictions)
    {
        if (minimumPriority is < SpeechPriority.Background or > SpeechPriority.Player)
            throw new ArgumentOutOfRangeException(nameof(minimumPriority));
        if (_disposed || _working) return;
        _working = true;
        try
        {
            Sweep();
            Job? next = null;
            foreach (var job in _jobs)
                if (job.Draft == null && job.Turn?.Ready.IsCompleted != true &&
                    job.Priority >= minimumPriority && (allowPredictions || job.Turn != null) &&
                    (next == null || job.Rank > next.Rank)) next = job;
            // 쓰일지 모르는 예측이 플레이어를 위한 준비를 밀어내지 않는다.
            if (next == null || next.Turn == null && _service.IsPreparing) return;
            if (!_service.IsBusy) Start(next);
            else if (next.Turn != null)
            {
                // 실제 요청이 기다리면 쓰일지 모르는 예측을 취소한다. 모델이 멈출 때까지 새 생성은 겹치지 않는다.
                var running = _jobs.Find(static j => j.Turn == null && j.Draft is { Ready.IsCompleted: false });
                if (running != null && running.Priority <= next.Priority) Remove(running);
            }
        }
        finally { _working = false; }
    }

    /// <summary>세계를 닫거나 불러올 때 호출한다. 예측과 아직 표시하지 않은 요청을 모두 취소한다.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        while (_jobs.Count > 0) Remove(_jobs[^1]);
    }

    private static void Check(NpcAgent agent, Conversation conversation, SpeechScene scene, SpeechPriority priority)
    {
        ArgumentNullException.ThrowIfNull(agent);
        ArgumentNullException.ThrowIfNull(conversation);
        ArgumentNullException.ThrowIfNull(scene);
        if (!Enum.IsDefined(priority)) throw new ArgumentOutOfRangeException(nameof(priority));
    }

    private Job? FindPrediction(NpcAgent agent, Conversation conversation) =>
        _jobs.Find(j => j.Turn == null && j.Agent == agent && j.Conversation == conversation);

    // 지금 장면과 맥락이 다른 예측은 거두고, 같으면 새 함수로 바꿔 돌려준다. 숨긴 동기가 옛 함수로 모델에 가지 않게 한다.
    private Job? Refresh(NpcAgent agent, Conversation conversation, SpeechScene scene, Func<Experience, string?>? describe,
        SpeechContext? context)
    {
        if (FindPrediction(agent, conversation) is not { } old) return null;
        if (context == null || !(old.Draft == null ? scene.Matches(old.Scene) : agent.SameSpeech(old.Draft, scene, context)))
        {
            Remove(old);
            return null;
        }
        (old.Scene, old.Describe) = (scene, describe);
        return old;
    }

    private void Sweep()
    {
        for (int i = _jobs.Count - 1; i >= 0; i--)
        {
            var job = _jobs[i];
            // 일하며 말하던 NPC가 그 일을 취소하거나 멈췄다 이었으면 기다리던 요청도 이전 행동의 말이다.
            bool valid = job.Turn != null ? job.Agent.Awaiting(job.Turn) && job.Turn.ActionToken == job.Agent.CurrentToken
                : job.Agent.CanPrepareSpeech(job.Conversation, job.Scene) &&
                    ReferenceEquals(job.Last, job.Conversation.Last) &&
                    (job.Draft == null || job.Draft.ActionToken == job.Agent.CurrentToken);
            if (!valid) Remove(job);
            else if (_clock.ElapsedMilliseconds >= job.Expires)
            {
                job.Reply?.TrySetResult(new(string.Empty, DialogueSource.Timeout));
                Remove(job);
            }
            else Deliver(job);
        }
    }

    private void Start(Job job)
    {
        var stop = job.Stop = new CancellationTokenSource();
        SpeechTurn? draft = null;
        try
        {
            // 예측과 달리 실제 요청은 접수 뒤 기한이 늘어나지 않는다. 다음 프레임이 늦어도 슬롯을 오래 붙잡지 않는다.
            int timeout = job.Turn == null ? _timeout :
                (int)Math.Max(1, Math.Min(_timeout, job.Expires - _clock.ElapsedMilliseconds));
            draft = job.Agent.DraftSpeech(job.Conversation, job.Scene, _service, job.Describe, timeout, stop.Token);
        }
        finally
        {
            // describe가 예외를 던진 작업도 프레임마다 되풀이하지 않는다.
            if (draft == null) Remove(job);
        }
        // 직접 호출이 먼저 슬롯을 차지했으면 순서를 유지하고 다음 프레임에 다시 본다.
        if (draft == null || draft.Source == DialogueSource.Busy) return;
        job.Draft = draft;
        if (job.Turn != null)
        {
            job.Turn.Context = draft.Context;
            job.Turn.Activity.Draft = draft.Activity;
        }
    }

    private void Deliver(Job job)
    {
        if (job.Turn == null || job.Turn.Ready.IsCompleted || job.Draft is not { Ready.IsCompleted: true } draft) return;
        if (job.Predicted && Failed(draft))
        {
            // 예측의 실패를 실제 요청의 실패로 돌리지 않는다. 현재 맥락으로 한 번 새로 생성한다.
            (job.Draft, job.Predicted) = (null, false);
            job.Turn.Activity.Draft = null;
            return;
        }
        // 표시가 Pump보다 늦을 수 있으므로 기한을 턴에도 남겨 TryPresentSpeech가 직접 확인하게 한다.
        long expires = job.Expires = _clock.ElapsedMilliseconds + _lifetime;
        job.Turn.Overdue = () => _clock.ElapsedMilliseconds >= expires;
        if (draft.Ready.IsCompletedSuccessfully) job.Reply!.TrySetResult(draft.Reply.GetAwaiter().GetResult());
        else job.Reply!.TrySetCanceled();
    }

    // TryPresentSpeech에서 반드시 거절될 결과다. 장면만 되풀이한 말은 세지 않는다. 같은 입력을 자동으로 다시 생성하게 되기 때문이다.
    private static bool Failed(SpeechTurn draft)
    {
        if (!draft.Ready.IsCompleted) return false;
        if (draft.Source is not (DialogueSource.Model or DialogueSource.Memory)) return true;
        var text = draft.Reply.GetAwaiter().GetResult().Text;
        return !Conversation.ValidSpeech(text) || draft.Conversation.Lines.Any(l => l.Text == text);
    }

    private bool MakeRoom(Job incoming)
    {
        if (_jobs.Count < _capacity) return true;
        var weakest = _jobs[0];
        foreach (var job in _jobs)
            if (job.Rank < weakest.Rank) weakest = job;
        if (weakest.Rank >= incoming.Rank) return false;
        Remove(weakest);
        return true;
    }

    private void Remove(Job job)
    {
        _jobs.Remove(job);
        job.Stop?.Cancel();
        if (job.Turn == null) return;
        job.Agent.DiscardReaction(job.Turn);
        job.Reply!.TrySetCanceled();
    }
}

public sealed partial class NpcAgent
{
    internal bool IsAwaitingDialogue => HasPendingDialogue;

    internal bool CanPrepareSpeech(Conversation conversation, SpeechScene scene) =>
        !_disposed && scene.CanTalk && CanSpeakDuring(scene) && conversation.CanSpeak(Id, scene.Listener);

    /// <summary>
    /// 읽기만 한다. 지금 말할 수 없거나 공개 함수가 대화·행동 상태를 바꿨으면 null이다.
    /// 예측을 유지하는 동안 프레임마다 불릴 수 있으므로 프롬프트는 생성을 시작할 때만 만든다.
    /// </summary>
    internal SpeechContext? PrepareSpeech(Conversation conversation, SpeechScene scene, Func<Experience, string?>? describe)
    {
        if (!CanPrepareSpeech(conversation, scene)) return null;
        var last = conversation.Last;
        var action = CurrentToken;
        var context = ContextFor(conversation, scene, describe);
        if (context == null || !CanPrepareSpeech(conversation, scene) || !ReferenceEquals(last, conversation.Last) ||
            action != CurrentToken) return null;
        ValidateSpeech(scene, context);
        return context;
    }

    internal SpeechTurn? DraftSpeech(Conversation conversation, SpeechScene scene, DialogueService service,
        Func<Experience, string?>? describe, int timeoutMilliseconds, CancellationToken cancellationToken)
    {
        var context = PrepareSpeech(conversation, scene, describe);
        if (context == null || context.Record != null) return null;
        var activity = new DialogueActivity();
        var reply = service.SpeakAsync(MakeSpeechPrompt(conversation, scene, context), timeoutMilliseconds, cancellationToken, activity);
        return new SpeechTurn(this, activity, conversation, scene, context, describe, reply, cancellationToken, CurrentToken);
    }

    internal SpeechTurn? ReserveSpeech(Conversation conversation, SpeechScene scene, SpeechContext context,
        Func<Experience, string?>? describe, Task<DialogueResult> reply, CancellationToken cancellationToken)
    {
        if (HasPendingDialogue) return null;
        return _pendingSpeech = new SpeechTurn(this, new DialogueActivity(), conversation, scene, context, describe, reply,
            cancellationToken, CurrentToken);
    }

    // 감정이 자연 감쇠해도 모델에 준 표현이 같으면 같은 맥락이다. 그 밖의 차이는 새로 생성한다.
    internal bool SameSpeech(SpeechTurn draft, SpeechScene scene, SpeechContext context) =>
        draft.IsCurrent && scene.Matches(draft.Scene) && draft.ActionToken == CurrentToken &&
        Mood(context) == Mood(draft.Context) && context with { Intensity = draft.Context.Intensity } == draft.Context;
}
