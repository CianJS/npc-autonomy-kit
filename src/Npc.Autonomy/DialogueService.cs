namespace Npc.Autonomy;

public enum DialogueSource { Model, Cache, Disabled, Busy, Timeout, Invalid, Unavailable }
public sealed record DialogueResult(string Text, DialogueSource Source);

/// <summary>한 세계의 NPC가 공유한다. 여분 요청은 기다리지 않고 게임이 제공한 기본 대사를 사용한다.</summary>
public sealed class DialogueService
{
    private readonly IDialogueModel? _model;
    private readonly int _timeout;
    private readonly int _capacity;
    private readonly Dictionary<string, string> _cache = new(StringComparer.Ordinal);
    private readonly Queue<string> _order = new();
    private bool _busy;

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
        cancellationToken.ThrowIfCancellationRequested();
        if (_model == null) return new(fallback, DialogueSource.Disabled);

        // 프롬프트에는 제어 문자가 없어 장면·말투·후보 경계가 서로 섞이지 않는다.
        var key = _capacity == 0 ? "" : prompt.Scene + "\0" + prompt.Voice + "\0" + string.Join("\0", prompt.Choices);
        lock (_cache)
        {
            if (_cache.TryGetValue(key, out var hit)) return new(hit, DialogueSource.Cache);
            if (_busy) return new(fallback, DialogueSource.Busy);
            _busy = true;
        }

        var timer = System.Diagnostics.Stopwatch.StartNew();
        var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var expired = Task.Delay(Timeout.Infinite, stop.Token);
        stop.CancelAfter(_timeout);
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
            await Task.WhenAny(expired, pending).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (stop.IsCancellationRequested || timer.ElapsedMilliseconds >= _timeout)
                return new(fallback, DialogueSource.Timeout);
            var result = await pending.ConfigureAwait(false);
            if (_capacity > 0 && result.Source == DialogueSource.Model)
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
            // 취소를 무시하는 모델도 이전 작업이 끝날 때까지 슬롯 하나만 쓸 수 있다.
            if (pending.IsCompleted) Release(stop);
            else _ = pending.ContinueWith(_ => Release(stop), CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
    }

    private void Release(CancellationTokenSource stop)
    {
        stop.Dispose();
        lock (_cache) _busy = false;
    }
}
