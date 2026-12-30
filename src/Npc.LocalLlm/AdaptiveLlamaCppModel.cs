using System.Diagnostics;
using System.Runtime.CompilerServices;
using Npc.Autonomy;

[assembly: InternalsVisibleTo("Npc.LocalLlm.Tests")]

namespace Npc.LocalLlm;

/// <summary>요청을 보낸 서버. Relief는 렌더링 GPU를 덜 쓰도록 게임이 띄운 CPU 또는 혼합 서버다.</summary>
public enum LlamaRoute { Relief, Gpu }

/// <summary>요청 하나를 보낼 때의 선택과 그때 쓴 부하 표본. 이후 표본이 바뀌어도 그대로다.</summary>
public readonly struct LlamaRouteDecision
{
    /// <summary>1부터 늘어나는 요청 번호. 0이면 아직 보낸 요청이 없다.</summary>
    public long Number { get; }
    public LlamaRoute Route { get; }
    /// <summary>마지막 유효 표본의 CPU 사용률. 표본이 없거나 잘못된 표본을 받은 직후면 null이다.</summary>
    public double? Cpu { get; }
    public double? Gpu { get; }
    /// <summary>표본의 나이. 1초를 넘으면 부하를 모르는 것으로 보고 골랐다.</summary>
    public TimeSpan? SampleAge { get; }
    /// <summary>
    /// 부하로 고른 서버가 5초 안에 전송에 실패해, 부하와 관계없이 다른 서버로 보냈다. GPU가 한계여도 Route가 Gpu일 수 있다.
    /// 실패한 요청을 다시 보냈다는 뜻이 아니다. 두 서버가 모두 실패했으면 부하로 고른 서버를 그대로 쓰고 false다.
    /// 작업자 두 개를 쓸 때는 5초와 관계없이, 부하로 고른 작업자가 이미 끝나 남은 작업자로 보냈다는 뜻이다.
    /// </summary>
    public bool AvoidedFailure { get; }
    public InferenceReason Reason { get; }
    /// <summary>렌더링 명령 제출에 양보한 계획 시간. 실제 스레드 대기는 이보다 길 수 있다.</summary>
    public int StartDelayMilliseconds { get; }

    internal LlamaRouteDecision(long number, LlamaRoute route, double? cpu, double? gpu, TimeSpan? sampleAge,
        bool avoidedFailure, InferenceReason reason, int startDelayMilliseconds)
    {
        Number = number;
        Route = route;
        Cpu = cpu;
        Gpu = gpu;
        SampleAge = sampleAge;
        AvoidedFailure = avoidedFailure;
        Reason = reason;
        StartDelayMilliseconds = startDelayMilliseconds;
    }
}

/// <summary>
/// 같은 모델을 띄운 로컬 서버 두 개 중 하나를 요청마다 최근 부하로 고른다. DialogueService 하나에서 공유한다.
/// 한 요청은 한 서버에만 한 번 보내며, 어느 쪽이든 프롬프트·문법·생성 설정이 같다.
/// </summary>
public sealed class AdaptiveLlamaCppModel : IDialogueModel, IDisposable
{
    // Relief는 CPU를 많이 쓴다. 이미 바쁜 CPU에 그 연산까지 얹지 않도록, GPU가 함께 붐벼도 CPU를 먼저 본다.
    // 다만 GPU 서버로 옮기면 붐비는 렌더링이 밀리므로, GPU가 높을 때는 바쁜 CPU 표본 하나가 아니라 이어진 부하나 한계에 가까운 CPU를 본다.
    // CPU가 한가해도 GPU가 잠깐 높아진 것만으로는 느린 Relief로 옮기지 않고, 높은 상태가 이어지거나 한계에 가까울 때만 옮긴다.
    // 들어가는 값과 나오는 값, 기다리는 시간을 벌려 경계 근처의 표본에 흔들리지 않게 한다.
    private const double LowGpu = 0.78, HighGpu = 0.80, ExtremeGpu = 0.90;
    private const double SpareCpu = 0.50, BusyCpu = 0.60, ExtremeCpu = 0.90;
    // 작업자 두 개를 쓸 때의 GPU 경계. GPU 작업자도 프레임에 맞춰 늦추므로 GPU를 먼저 쓰고, 높은 상태가 이어질 때만 옮긴다.
    // Relief 작업자의 연산도 CPU 사용률에 들어가므로, 옮긴 뒤에는 CPU가 한계일 때만 CPU를 이유로 돌아온다.
    private const double PacedLowGpu = 0.62, PacedHighGpu = 0.72, PacedExtremeGpu = 0.84;
    // 초 단위.
    private const double Stale = 1, ToRelief = 0.40, ToGpu = 0.75, FailureRest = 5;

    private readonly object _gate = new();
    private readonly Func<double> _clock;
    private readonly IDialogueModel _gpuLane;
    private readonly IDialogueModel _reliefLane;
    private readonly bool _paced;
    private readonly InferenceTiming _timing = new();
    private readonly double[] _failedAt = { double.NegativeInfinity, double.NegativeInfinity };
    private LlamaRoute _route = LlamaRoute.Relief;
    private double _cpu, _gpu;
    private double _sampledAt = double.NegativeInfinity;
    // 지금 서버를 떠날 조건이 이어지기 시작한 시각. 기다리는 전환이 없으면 양의 무한대다.
    private double _leavingSince = double.PositiveInfinity;
    private LlamaRouteDecision _last;

    public AdaptiveLlamaCppModel(int gpuPort = 18083, int reliefPort = 18084)
        : this(gpuPort, reliefPort, () => (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency) { }

    // clock은 단조 증가하는 초. 테스트가 기다리지 않고 시간을 넘길 때만 바꾼다.
    internal AdaptiveLlamaCppModel(int gpuPort, int reliefPort, Func<double> clock)
    {
        if (gpuPort is < 1 or > 65535) throw new ArgumentOutOfRangeException(nameof(gpuPort));
        if (reliefPort is < 1 or > 65535) throw new ArgumentOutOfRangeException(nameof(reliefPort));
        if (gpuPort == reliefPort) throw new ArgumentException("Expected two different ports.", nameof(reliefPort));
        _clock = clock;
        // 경로를 바꿔도 생성 형식을 유지한다. 응답 기한은 장치 선택에서만 사용한다.
        _gpuLane = new LlamaCppModel(gpuPort, singleSentence: false, adaptToBudget: false);
        _reliefLane = new LlamaCppModel(reliefPort, singleSentence: false, adaptToBudget: false);
    }

    /// <summary>
    /// 서버 대신 이미 준비된 작업자 두 개를 쓴다. 생성 대화만 받는다. 생성자가 성공하면 두 작업자를 함께 해제하며,
    /// 예외를 던지면 호출자가 해제한다. 프레임은 두 작업자의 ReportFrame에 각각 알리고, 부하는 새 표본마다 ReportLoad에 알린다.
    /// 끝난 작업자는 다시 쓰지 않고 이후 요청을 남은 작업자로 보낸다.
    /// </summary>
    /// <param name="gpu">레이어를 하나 이상 GPU에 올린 작업자.</param>
    /// <param name="relief">CPU만 쓰는 작업자(gpuLayers 0).</param>
    public AdaptiveLlamaCppModel(PacedLlamaCppModel gpu, PacedLlamaCppModel relief)
        : this(gpu, relief, () => (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency) { }

    internal AdaptiveLlamaCppModel(PacedLlamaCppModel gpu, PacedLlamaCppModel relief, Func<double> clock)
    {
        if (gpu == null) throw new ArgumentNullException(nameof(gpu));
        if (relief == null) throw new ArgumentNullException(nameof(relief));
        // 두 조건을 모두 만족하면 같은 작업자일 수 없다.
        if (gpu.GpuLayers == 0) throw new ArgumentException("Expected a worker with GPU layers.", nameof(gpu));
        if (relief.GpuLayers != 0) throw new ArgumentException("Expected a CPU-only worker.", nameof(relief));
        _clock = clock;
        _gpuLane = gpu;
        _reliefLane = relief;
        _paced = true;
    }

    // 부하를 모를 때 쓰는 쪽.
    private LlamaRoute Fallback => _paced ? LlamaRoute.Gpu : LlamaRoute.Relief;

    /// <summary>가장 최근에 보낸 요청의 선택. 캐시나 혼잡으로 보내지 않은 요청은 남지 않는다.</summary>
    public LlamaRouteDecision LastDecision
    {
        get { lock (_gate) return _last; }
    }

    /// <summary>
    /// 선택 사항. 직전 프레임 전체 시간, 게임이 허용하는 답변 시간, GPU를 실제로 기다린 시간과 목표 프레임 시간을 ms로 알린다.
    /// 보고가 끊기면 기존 부하 기준만 쓴다. 응답 예산은 경로 선택용이며 취소 기한은 DialogueService에서 정한다.
    /// 두 작업자의 ReportFrame 및 장치 사용률 ReportLoad와 별도로 호출한다.
    /// </summary>
    public void ReportFrame(double frameMilliseconds, double responseBudgetMilliseconds,
        double gpuQueueWaitMilliseconds = 0, double targetFrameMilliseconds = 1000d / 60)
    {
        lock (_gate) _timing.Report(_clock(), frameMilliseconds, gpuQueueWaitMilliseconds,
            targetFrameMilliseconds, responseBudgetMilliseconds);
    }

    /// <summary>
    /// 부하를 0..1로 알린다(100%가 1). 약 0.2초 평균값을 권하며, 어느 스레드에서 더 자주 불러도 된다.
    /// NaN이나 범위를 벗어난 값을 받으면 이전 표본도 버린다. 유효한 표본이 없거나 1초 넘게 끊기면 Relief를 쓴다.
    /// CPU가 0.90 이상이면 GPU 부하와 관계없이, 0.60 이상이면 GPU가 0.78 미만일 때 바로 GPU 서버를 쓴다.
    /// Relief가 바쁜 CPU를 더 누르지 않게 하려는 것이다.
    /// CPU가 0.50 미만이면 GPU가 0.90 이상일 때 바로, 0.80 이상일 때는 0.40초 이어지면 Relief로 옮긴다.
    /// Relief에서는 GPU가 0.78 미만이거나 CPU가 0.60 이상인 상태가 0.75초 이어지면 GPU 서버로 돌아간다.
    /// 그동안 두 이유가 번갈아 나와도 이어진 것으로 본다. 나머지 표본은 지금 서버를 유지하고 기다리던 시간을 버린다.
    /// 시간은 표본 수가 아니라 실제로 흐른 시간이며, 표본이 끊기거나 잘못되면
    /// 그 전에 GPU 서버를 썼더라도 Relief에서 처음부터 다시 잰다.
    /// 최근 실패한 서버를 피할 때는 이 선택과 다를 수 있다.
    /// <para>
    /// 작업자 두 개를 쓸 때는 기준이 다르다. 유효한 표본이 없거나 1초 넘게 끊기면 GPU 작업자를 쓴다.
    /// GPU가 0.72 이상이고 CPU가 0.50 미만이거나, GPU가 0.84 이상이고 CPU가 0.90 미만인 상태가 0.40초 이어지면 Relief로 옮긴다.
    /// GPU가 0.62 미만인 상태가 0.75초 이어지거나 CPU가 0.90 이상이면 GPU 작업자로 돌아간다.
    /// </para>
    /// </summary>
    /// <param name="cpu">PC 전체의 CPU 사용률.</param>
    /// <param name="gpu">
    /// 게임 프로세스의 렌더링 GPU 사용률(WindowsInferenceLoad의 방식) 또는 장치 전체의 GPU 사용률. 한 세션에서는 하나만 쓴다.
    /// 장치 전체 값에는 GPU 서버의 생성 부하도 들어가므로 Relief로 더 자주 옮긴다.
    /// </param>
    public void ReportLoad(double cpu, double gpu)
    {
        lock (_gate)
        {
            double now = _clock();
            // NaN은 모든 비교가 거짓이라 여기서 함께 걸러진다.
            if (!(cpu >= 0 && cpu <= 1 && gpu >= 0 && gpu <= 1))
            {
                _sampledAt = double.NegativeInfinity; // 다음 유효 표본이 끊긴 뒤의 첫 표본으로 처리된다.
                return;
            }
            if (now - _sampledAt > Stale) MoveTo(Fallback);
            _cpu = cpu;
            _gpu = gpu;
            _sampledAt = now;

            // 두 서버의 부담이 분명히 갈릴 때는 기다리지 않는다. 둘 다 한계에 가까우면 CPU를 지키는 쪽이 먼저다.
            if (cpu >= ExtremeCpu || (!_paced && cpu >= BusyCpu && gpu < LowGpu))
            {
                MoveTo(LlamaRoute.Gpu);
                return;
            }
            if (!_paced && cpu < SpareCpu && gpu >= ExtremeGpu)
            {
                MoveTo(LlamaRoute.Relief);
                return;
            }

            bool onGpu = _route == LlamaRoute.Gpu;
            bool leaving = _paced
                ? onGpu ? gpu >= PacedExtremeGpu || (cpu < SpareCpu && gpu >= PacedHighGpu) : gpu < PacedLowGpu
                : onGpu ? cpu < SpareCpu && gpu >= HighGpu : gpu < LowGpu || cpu >= BusyCpu;
            if (leaving)
            {
                _leavingSince = Math.Min(_leavingSince, now);
                if (now - _leavingSince >= (onGpu ? ToRelief : ToGpu))
                    MoveTo(onGpu ? LlamaRoute.Relief : LlamaRoute.Gpu);
            }
            else _leavingSince = double.PositiveInfinity;
        }
    }

    // 시계 하나를 두 방향이 함께 쓰므로, 서버를 정할 때마다 비워 반대 방향의 대기 시간으로 새지 않게 한다.
    private void MoveTo(LlamaRoute route)
    {
        _route = route;
        _leavingSince = double.PositiveInfinity;
    }

    /// <summary>
    /// 서버 하나를 골라 한 번 요청한다. LlamaCppModel을 직접 호출할 때와 달리, 취소해도 보낸 요청의 응답을
    /// 끝까지 받은 뒤 취소로 끝난다. DialogueService가 그동안 슬롯을 쥐므로 두 서버가 함께 생성하지 않는다.
    /// </summary>
    public async Task<string?> GenerateAsync(DialoguePrompt prompt, CancellationToken cancellationToken)
    {
        if (prompt == null) throw new ArgumentNullException(nameof(prompt));
        cancellationToken.ThrowIfCancellationRequested();
        var decision = Decide();
        var route = decision.Route;
        if (decision.StartDelayMilliseconds > 0)
            await Task.Delay(decision.StartDelayMilliseconds, cancellationToken).ConfigureAwait(false);
        double started = _clock();
        try
        {
            var line = await Lane(route).GenerateAsync(prompt, cancellationToken).ConfigureAwait(false);
            lock (_gate)
            {
                _failedAt[(int)route] = double.NegativeInfinity;
                double now = _clock();
                if (line != null) _timing.Completed(route, now, (now - started) * 1000,
                    decision.SampleAge?.TotalSeconds <= Stale ? decision.Gpu : null,
                    pacedRescue: _paced && decision.Reason == InferenceReason.ResponseBudget);
            }
            return line;
        }
        // 호출자의 취소는 OperationCanceledException이고, TaskCanceledException은 HttpClient 제한 시간을 넘긴 경우다.
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            lock (_gate) _failedAt[(int)route] = _clock();
            throw;
        }
    }

    internal LlamaRoute Select() => Decide().Route;

    private LlamaRouteDecision Decide()
    {
        lock (_gate)
        {
            double now = _clock();
            double age = now - _sampledAt;
            var route = age <= Stale ? _route : Fallback;
            var reason = InferenceReason.Load;
            int delay = 0;
            if (age <= Stale) (route, reason, delay) = _timing.Choose(route, now, _cpu, _gpu);
            var other = route == LlamaRoute.Gpu ? LlamaRoute.Relief : LlamaRoute.Gpu;
            // 실패한 서버는 5초 쉬게 한다. 그동안의 대사를 모두 잃지 않도록 GPU가 한계여도 남은 서버를 쓴다.
            bool avoid = Resting(route, now) && !Resting(other, now);
            if (avoid) (route, reason, delay) = (other, InferenceReason.Failure, 0);
            bool sampled = !double.IsInfinity(age);
            _last = new LlamaRouteDecision(_last.Number + 1, route, sampled ? _cpu : (double?)null,
                sampled ? _gpu : (double?)null, sampled ? TimeSpan.FromSeconds(age) : (TimeSpan?)null, avoid, reason, delay);
            return _last;
        }
    }

    private IDialogueModel Lane(LlamaRoute route) => route == LlamaRoute.Gpu ? _gpuLane : _reliefLane;

    // 작업자는 끝나면 되살아나지 않으므로 시간으로 재지 않는다. 취소나 늦은 응답은 끝난 것이 아니다.
    private bool Resting(LlamaRoute route, double now) =>
        Lane(route) is PacedLlamaCppModel worker ? worker.HasStopped : now - _failedAt[(int)route] < FailureRest;

    public void Dispose()
    {
        ((IDisposable)_gpuLane).Dispose();
        ((IDisposable)_reliefLane).Dispose();
    }
}
