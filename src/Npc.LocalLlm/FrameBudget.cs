namespace Npc.LocalLlm;

/// <summary>60fps를 기준으로 최근 프레임에서 생성 속도 단계(0..3)를 정한다. 시각은 단조 증가하는 초다.</summary>
internal sealed class FrameBudget
{
    internal const int AllLayers = 33;

    // 밀리초. 60Hz 수직 동기화의 정상 프레임(약 16.7)과 작은 흔들림은 느린 프레임으로 보지 않는다.
    private const double Target = 1000.0 / 60, MildAverage = 17.5, HeavyAverage = 18.5, LateFrame = 20, SevereFrame = 25;
    // 모든 레이어를 GPU에 올린 작업자는 렌더링과 같은 큐를 오래 잡으므로, 프레임이 밀리기 전에 먼저 늦춘다.
    // 한번 늦추면 부하가 해제 기준 아래로 내려갈 때까지 유지해, 경계 근처에서 단계가 깜빡이지 않게 한다.
    private const double BusyLoad = 0.90, BusyFullGpu = 0.75, ReleaseFullGpu = 0.62;
    // 밀리초. 프레임 간격이 일정해도 게임이 GPU를 기다리며 막혔다면 렌더링이 이미 밀린 것이다.
    private const double BlockedWait = 0.5, SevereWait = 3.5;
    // 초. 계속 느린 게임에서도 생성이 멈추지 않도록 3단계는 짧게만, 간격을 두고 쓴다.
    private const double Stale = 0.25, Hold = 0.04, HoldEvery = 0.30, StepDown = 0.25;

    private readonly bool _usesCpu, _usesGpu;
    private readonly double _busyGpu;
    private bool _gpuBusy;
    private int _level;
    private double _average = Target;
    private double _reportedAt = double.NegativeInfinity;
    private double _heldAt = double.NegativeInfinity;
    private double _neededAt = double.NegativeInfinity;

    public FrameBudget(int gpuLayers)
    {
        _usesCpu = gpuLayers < AllLayers;
        _usesGpu = gpuLayers > 0;
        _busyGpu = _usesCpu ? BusyLoad : BusyFullGpu;
    }

    /// <summary>프레임 시간이 잘못되면 표본을 버리고, 부하나 GPU 대기가 잘못되면 그 값만 모르는 것으로 본다.</summary>
    public void Report(double frame, double cpu, double gpu, double now, double gpuWait = 0)
    {
        if (!(frame > 0) || double.IsInfinity(frame)) return;
        if (now - _reportedAt > Stale)
        {
            _average = Target;
            _level = 0;
            _gpuBusy = false;
        }
        _reportedAt = now;
        // CPU에 여유가 있을 때 GPU 큐만 기다린 시간까지 CPU 생성에 부과하지 않는다.
        if (!_usesGpu && cpu is >= 0 and < .50 && gpu is >= 0 and <= 1 && gpuWait > 0 && gpuWait <= frame)
            frame = Math.Max(Target, frame - gpuWait);
        // 멈춤 한 번이나 앞선 빠른 프레임이 평균을 오래 끌고 가지 않게 범위를 제한한다.
        _average = Math.Max(Target, _average + (Math.Min(frame, 2 * Target) - _average) * 0.1);
        if (!_usesGpu || double.IsInfinity(gpuWait)) gpuWait = 0; // 음수와 NaN은 아래 비교에서 걸러진다.
        if ((frame >= SevereFrame || gpuWait >= SevereWait) && now - _heldAt >= HoldEvery) _heldAt = now;

        // 모르는 부하는 IsBusy가 거르므로 유지 상태도 함께 풀린다.
        _gpuBusy = _usesGpu && IsBusy(gpu, _gpuBusy && !_usesCpu ? ReleaseFullGpu : _busyGpu);
        bool busy = _usesCpu && IsBusy(cpu, BusyLoad) || _gpuBusy;
        int needed = now - _heldAt < Hold ? 3
            : frame > LateFrame || _average > HeavyAverage || gpuWait >= BlockedWait ? 2
            : _average > MildAverage || busy ? 1 : 0;
        if (needed >= _level)
        {
            _level = needed;
            _neededAt = now;
        }
        else if (_level == 3 || now - _neededAt >= StepDown)
        {
            _level--;
            _neededAt = now;
        }
    }

    /// <summary>프레임 보고가 끊기면 생성을 늦추지 않는다.</summary>
    public int LevelAt(double now) => now - _reportedAt > Stale ? 0 : _level;

    private static bool IsBusy(double load, double limit) => load >= limit && load <= 1;
}
