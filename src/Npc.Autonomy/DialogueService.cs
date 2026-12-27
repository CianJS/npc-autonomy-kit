namespace Npc.Autonomy;

public enum DialogueSource { Model, Cache, Disabled, Busy, Timeout, Invalid, Unavailable }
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
    {
        ArgumentNullException.ThrowIfNull(prompt);
        ArgumentException.ThrowIfNullOrWhiteSpace(fallback);
        return await ProduceAsync(prompt, fallback, _timeout, cancellationToken).ConfigureAwait(false);
    }

    // 생성 대화에는 미리 작성한 대사를 요구하지 않는다. 실패한 턴은 표시 단계에서 버린다.
    internal Task<DialogueResult> SpeakAsync(DialoguePrompt prompt, int timeout, CancellationToken token) =>
        ProduceAsync(prompt, string.Empty, timeout, token);

    private async Task<DialogueResult> ProduceAsync(DialoguePrompt prompt, string fallback, int timeout,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_model == null) return new(fallback, DialogueSource.Disabled);

        // 프롬프트에는 제어 문자가 없어 장면·말투·후보 경계가 서로 섞이지 않는다.
        var cache = _capacity > 0 && prompt.Messages == null;
        var key = !cache ? "" : prompt.Scene + "\0" + prompt.Voice + "\0" + string.Join("\0", prompt.Choices);
        lock (_cache)
        {
            if (cache && _cache.TryGetValue(key, out var hit)) return new(hit, DialogueSource.Cache);
            if (_busy) return new(fallback, DialogueSource.Busy);
            _busy = true;
        }

        var timer = System.Diagnostics.Stopwatch.StartNew();
        // 모델 토큰은 기한·호출자 토큰과 분리한다. 타이머와 게임 스레드의 취소가 모델의 느린 취소 콜백을 실행하지 않는다.
        var stop = new CancellationTokenSource();
        var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);
        var pending = Task.Run(async () =>
        {
            try
            {
                stop.Token.ThrowIfCancellationRequested();
                var line = await _model.GenerateAsync(prompt, stop.Token).ConfigureAwait(false);
                return prompt.Accepts(line) ? new DialogueResult(line!, DialogueSource.Model)
                    : new DialogueResult(fallback, DialogueSource.Invalid);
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
