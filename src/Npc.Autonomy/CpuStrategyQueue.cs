namespace Npc.Autonomy;

/// <summary>차례가 온 NPC의 최신 판단과 지금 허용된 행동. 게임 스레드에서만 읽는다.</summary>
public sealed record StrategyInput(Plan Plan, string GoalId, IReadOnlyList<StrategyPrimitive> Offered,
    Func<string, string> FactLabel, StrategyMemory? Memory = null);

/// <summary>
/// 세계마다 선택적으로 하나를 둔다. 모델이나 대화 슬롯을 쓰지 않고 한 프레임에 한 NPC까지, 한 번에 한 탐색만 시작한다.
/// 모든 공개 호출은 게임 스레드에서 한다. 대기 중에는 세계를 복사하지 않고 차례가 오면 다시 읽는다.
/// </summary>
public sealed class CpuStrategyQueue : IDisposable
{
    private sealed record Job(NpcAgent Npc, Func<StrategyInput?> Read);

    private readonly List<Job> _jobs = new();
    private readonly StrategyAdvisor _planner;
    private readonly int _capacity;
    private StrategyRequest? _active;
    private Job? _reading;
    private bool _cancelled, _closed;
    private long _lastFrame = -1;

    /// <param name="capacity">기다리는 NPC 수. 중복 요청은 원래 순서를 유지한다.</param>
    /// <param name="maxStates">탐색마다 펼칠 상태 수. 1~512, 목표 자체의 한도도 지킨다.</param>
    /// <param name="cooldownMilliseconds">같은 NPC의 같은 장면에 다시 계산을 허용하기까지의 시간.</param>
    public CpuStrategyQueue(int capacity = 32, int maxStates = 64, int cooldownMilliseconds = 30000)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        if (maxStates is < 1 or > 512) throw new ArgumentOutOfRangeException(nameof(maxStates));
        _capacity = capacity;
        _planner = new(cooldownMilliseconds: cooldownMilliseconds, restMilliseconds: 0, planWhenDeferred: true)
            { PlannerStates = maxStates };
    }

    public int Waiting => _jobs.Count;
    public bool IsBusy => _reading != null || _planner.IsBusy;

    /// <summary>대기 중이면 읽을 함수만 교체한다. 이미 계산 중이거나 자리가 없으면 false. 필요가 사라지면 read에서 null을 반환한다.</summary>
    public bool TryEnqueue(NpcAgent npc, Func<StrategyInput?> read)
    {
        ArgumentNullException.ThrowIfNull(npc);
        ArgumentNullException.ThrowIfNull(read);
        if (_closed || npc.IsDisposed || _reading?.Npc == npc ||
            _active?.Agent == npc && !_active.Ready.IsCompleted) return false;
        for (int i = 0; i < _jobs.Count; i++)
            if (_jobs[i].Npc == npc)
            {
                _jobs[i] = new(npc, read);
                return true;
            }
        if (_jobs.Count >= _capacity) return false;
        _jobs.Add(new(npc, read));
        return true;
    }

    /// <summary>
    /// 증가하는 렌더 또는 시뮬레이션 프레임 번호를 넘긴다. CPU 여유가 없거나 앞 작업이 남았으면 대기 순서를 유지한다.
    /// 반환한 요청은 Ready 이후 게임이 Follow로 재검증한다. 취소·해결·같은 장면의 휴식 중이면 요청 없이 차례를 마친다.
    /// </summary>
    public StrategyRequest? Step(long frame, bool spareCpu)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(frame);
        if (_closed || !spareCpu || frame <= _lastFrame || IsBusy) return null;
        _active = null;
        if (_jobs.Count == 0) return null;
        _lastFrame = frame;
        var job = _reading = _jobs[0];
        _jobs.RemoveAt(0);
        _cancelled = false;
        try
        {
            if (job.Npc.IsDisposed || job.Read() is not { } input || _cancelled || _closed || job.Npc.IsDisposed) return null;
            var request = _planner.TryRequest(job.Npc, input.Plan, input.GoalId, input.Offered, input.FactLabel,
                spareTime: false, memory: input.Memory);
            if (!_cancelled && !_closed && !job.Npc.IsDisposed) return _active = request;
            request?.Cancel();
            return null;
        }
        finally { _reading = null; }
    }

    /// <summary>퇴장하거나 세계가 바뀔 때 부른다. 이미 받은 결과는 게임에서도 폐기한다.</summary>
    public void Cancel(NpcAgent npc)
    {
        ArgumentNullException.ThrowIfNull(npc);
        if (_reading?.Npc == npc) _cancelled = true;
        if (_active?.Agent == npc) _active.Cancel();
        _jobs.RemoveAll(j => j.Npc == npc);
    }

    public void Dispose()
    {
        _closed = true;
        _jobs.Clear();
        _active = null;
        _planner.Dispose();
    }
}
