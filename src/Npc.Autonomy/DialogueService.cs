namespace Npc.Autonomy;

public enum DialogueSource { Model, Cache, Disabled, Busy, Timeout, Invalid, Unavailable, Record, Memory }
public sealed record DialogueResult(string Text, DialogueSource Source);

/// <summary>한 세계의 NPC가 공유한다. 혼잡할 때 기존 표현은 대체하고 생성 대화는 건너뛴다.</summary>
public sealed class DialogueService
{
    private readonly IDialogueModel? _model;
    private readonly int _timeout;
    private readonly int _capacity;
    private readonly Dictionary<string, string> _cache = new(StringComparer.Ordinal);
    private readonly Queue<string> _order = new();
    private bool _busy;
    // 가장 최근 맥락 하나만 기억한다. 모델이 이전 준비를 멈추는 동안 온 맥락은 이 자리를 덮어쓰므로 줄이 길어지지 않는다.
    // 대사 요청이 오면 비운다.
    private Preparation? _latest;
    // 지금 모델이 읽는 준비와 그 작업. 준비는 한 번에 하나만 모델에 보낸다.
    private Preparation? _active;
    private Task _preparing = Task.CompletedTask;

    private sealed class Preparation(IReadOnlyList<SpeechMessage> messages, int timeout, CancellationToken token)
    {
        public IReadOnlyList<SpeechMessage> Messages { get; } = messages;
        public int Timeout { get; } = timeout;
        public CancellationToken Token { get; } = token;
        public CancellationTokenSource Stop { get; } = new(); // 타이머가 없어 해제하지 않아도 된다.
        public bool Replaced { get; set; }
        public bool Failed { get; set; }

        /// <summary>모델의 취소 콜백이 돌 수 있으므로 스레드 풀에서만 부른다.</summary>
        public void Cancel()
        {
            try { Stop.Cancel(); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { }
        }
    }

    internal bool CanPrepare
    {
        get { lock (_cache) return _model is IPreparableDialogueModel && !_busy; }
    }

    internal bool IsPreparing
    {
        get { lock (_cache) return _active != null; }
    }

    /// <summary>기다리지 않는다. 맥락이 바뀌었으면 이전 준비가 멈춘 뒤에 가장 최근 것만 시작하므로 모델 호출은 겹치지 않는다.</summary>
    internal bool TryPrepare(IReadOnlyList<SpeechMessage> messages, int timeout, CancellationToken token)
    {
        if (_model is not IPreparableDialogueModel model || token.IsCancellationRequested) return false;
        lock (_cache)
        {
            if (_busy) return false;
            var old = _latest;
            if (old != null && !old.Token.IsCancellationRequested && old.Messages.SequenceEqual(messages)) return !old.Failed;
            var next = _latest = new Preparation(messages, timeout, token);
            if (_active == null)
            {
                _active = next;
                _preparing = Task.Run(() => PrepareLatestAsync(model, next));
            }
            else if (!_active.Replaced)
            {
                var running = _active;
                running.Replaced = true;
                _ = Task.Run(running.Cancel);
            }
            return true;
        }
    }

    private async Task PrepareLatestAsync(IPreparableDialogueModel model, Preparation next)
    {
        while (true)
        {
            await PrepareAsync(model, next).ConfigureAwait(false);
            lock (_cache)
            {
                if (_latest == null || _latest == next)
                {
                    _active = null;
                    return;
                }
                _active = next = _latest;
            }
        }
    }

    private async Task PrepareAsync(IPreparableDialogueModel model, Preparation next)
    {
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(next.Token);
            deadline.CancelAfter(next.Timeout);
            deadline.Token.ThrowIfCancellationRequested();
            next.Stop.Token.ThrowIfCancellationRequested();
            var work = model.PrepareAsync(next.Messages, next.Stop.Token);
            await Task.WhenAny(work, Task.Delay(Timeout.Infinite, deadline.Token)).ConfigureAwait(false);
            // 모델의 취소 콜백은 여기, 스레드 풀에서 돈다. 기한이 지나도 모델이 멈출 때까지는 준비 중으로 둔다.
            if (!work.IsCompleted) next.Cancel();
            await work.ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            lock (_cache) next.Failed = true;
        }
    }

    internal bool CanGenerate
    {
        get { lock (_cache) return _model != null && !_busy; }
    }

    internal bool IsBusy
    {
        get { lock (_cache) return _busy; }
    }

    public DialogueService(IDialogueModel? model = null, int timeoutMilliseconds = 700, int cacheCapacity = 64)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(timeoutMilliseconds);
        ArgumentOutOfRangeException.ThrowIfNegative(cacheCapacity);
        _model = model;
        _timeout = timeoutMilliseconds;
        _capacity = cacheCapacity;
    }

    public async Task<DialogueResult> ReplyAsync(DialoguePrompt prompt, string fallback,
        CancellationToken cancellationToken = default)
        => await ReplyAsync(prompt, fallback, cancellationToken, null).ConfigureAwait(false);

    internal Task<DialogueResult> ReplyAsync(DialoguePrompt prompt, string fallback,
        CancellationToken cancellationToken, DialogueActivity? activity)
    {
        ArgumentNullException.ThrowIfNull(prompt);
        ArgumentException.ThrowIfNullOrWhiteSpace(fallback);
        return ProduceAsync(prompt, fallback, _timeout, cancellationToken, activity);
    }

    // 생성 대화에는 미리 작성한 대사를 요구하지 않는다. 실패한 턴은 표시 단계에서 버린다.
    internal Task<DialogueResult> SpeakAsync(DialoguePrompt prompt, int timeout, CancellationToken token, DialogueActivity activity) =>
        ProduceAsync(prompt, string.Empty, timeout, token, activity);

    private async Task<DialogueResult> ProduceAsync(DialoguePrompt prompt, string fallback, int timeout,
        CancellationToken cancellationToken, DialogueActivity? activity)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_model == null) return new(fallback, DialogueSource.Disabled);

        // 프롬프트에는 제어 문자가 없어 장면·말투·후보 경계가 서로 섞이지 않는다.
        var cache = _capacity > 0 && prompt.Messages == null;
        var key = !cache ? "" : prompt.Scene + "\0" + prompt.Voice + "\0" + string.Join("\0", prompt.Choices);
        Preparation? active;
        Task preparing;
        lock (_cache)
        {
            if (cache && _cache.TryGetValue(key, out var hit)) return new(hit, DialogueSource.Cache);
            if (_busy) return new(fallback, DialogueSource.Busy);
            _busy = true;
            // 아직 시작하지 않은 준비는 여기서 버려진다.
            (active, preparing, _latest) = (_active, _preparing, null);
        }

        var timer = System.Diagnostics.Stopwatch.StartNew();
        // 모델 토큰은 기한·호출자 토큰과 분리한다. 타이머와 게임 스레드의 취소가 모델의 느린 취소 콜백을 실행하지 않는다.
        var stop = new CancellationTokenSource();
        var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);
        var expired = deadline.Token; // deadline을 해제한 뒤에도 취소 여부를 읽을 수 있다.
        var pending = Task.Run(async () =>
        {
            try
            {
                // 읽던 준비 하나만 멈추고 이어서 보낸다. 기다린 시간도 이 요청의 제한 시간에 든다.
                if (active != null)
                {
                    active.Cancel();
                    await Task.WhenAny(preparing).ConfigureAwait(false);
                }
                // stop은 스레드 풀에서 나중에 취소되므로 준비가 먼저 끝날 수 있다. 호출자가 이미 떠난 요청은 원래 조건으로 직접 걸러 낸다.
                long remaining = timeout - timer.ElapsedMilliseconds;
                if (cancellationToken.IsCancellationRequested || expired.IsCancellationRequested || remaining <= 0)
                    return new DialogueResult(fallback, DialogueSource.Timeout);
                string? line;
                if (activity != null) activity.Generating = true;
                var input = prompt.Messages == null ? prompt : prompt.WithBudget((int)remaining);
                try { line = await _model.GenerateAsync(input, stop.Token).ConfigureAwait(false); }
                finally { if (activity != null) activity.Generating = false; }
                if (!prompt.Accepts(line)) return new DialogueResult(fallback, DialogueSource.Invalid);
                if (prompt.Check is { } check && !check.Supports(line!))
                    return new DialogueResult(check.SafeReply, DialogueSource.Memory);
                return new DialogueResult(line!, DialogueSource.Model);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                return new DialogueResult(fallback, DialogueSource.Unavailable);
            }
        });
        try
        {
            // 성공하면 기한 타이머와 대기 등록을 바로 제거한다.
            using (deadline)
                await Task.WhenAny(pending, Task.Delay(Timeout.Infinite, deadline.Token)).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (!pending.IsCompleted || timer.ElapsedMilliseconds >= timeout)
                return new(fallback, DialogueSource.Timeout);
            var result = await pending.ConfigureAwait(false);
            if (cache && result.Source == DialogueSource.Model)
            {
                lock (_cache)
                {
                    if (_order.Count == _capacity) _cache.Remove(_order.Dequeue());
                    _cache.Add(key, result.Text);
                    _order.Enqueue(key);
                }
            }
            return result;
        }
        finally
        {
            _ = ReleaseAsync(pending, stop);
        }
    }

    private async Task ReleaseAsync(Task pending, CancellationTokenSource stop)
    {
        // 취소를 무시하거나 응답을 끝까지 받는 모델도 이전 작업과 취소 콜백이 끝날 때까지 슬롯 하나만 쓸 수 있다.
        try
        {
            // 모델의 취소 콜백은 Cancel을 부른 스레드에서 돈다. 게임 스레드를 막지 않도록 스레드 풀에서 취소한다.
            if (!pending.IsCompleted) await Task.Run(() => stop.Cancel()).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { }
        finally
        {
            await Task.WhenAny(pending).ConfigureAwait(false);
            stop.Dispose();
            lock (_cache) _busy = false;
        }
    }
}
