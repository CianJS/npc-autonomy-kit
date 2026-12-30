namespace Npc.LocalLlm;

/// <summary>부하 표본만으로 고른 경로에 최근 실제 프레임과 응답 시간까지 반영한 이유.</summary>
public enum InferenceReason { Load, FramePressure, ResponseBudget, Failure }

// AdaptiveLlamaCppModel의 잠금 아래에서만 사용한다. 시계는 초, 게임이 보고하는 시간은 ms다.
internal sealed class InferenceTiming
{
    private const double FrameAge = .25, HistoryAge = 15, LoadChange = .20;
    private double _last = double.NegativeInfinity;
    private double _target, _budget, _pressure, _blocked;
    private double? _graphicsLoad;
    private bool _pacedRescue;
    private readonly double[] _cost = new double[2], _at = new double[2], _deviation = new double[2];

    internal void Report(double now, double frame, double wait, double target, double budget)
    {
        if (!(target > 0) || double.IsInfinity(target)) throw new ArgumentOutOfRangeException(nameof(target));
        if (!(budget > 0) || double.IsInfinity(budget)) throw new ArgumentOutOfRangeException(nameof(budget));
        if (!(frame > 0) || double.IsInfinity(frame)) return;
        if (now - _last > FrameAge || _target != target)
        {
            _blocked = _pressure = 0;
            _pacedRescue = false;
        }
        _last = now;
        _target = target;
        _budget = budget;
        // 한 번의 긴 멈춤은 무시하고, 밀림이 해소된 직후 다른 장치로 왕복하지 않는다.
        bool blocked = wait > target * .03 && !double.IsInfinity(wait);
        _blocked = Pressure(_blocked, blocked);
        _pressure = Pressure(_pressure, frame > target * 1.04);
        if (_blocked >= 3 || _pressure >= 3) _pacedRescue = false;
    }

    private static double Pressure(double value, bool busy) => Math.Clamp(value + (busy ? 1 : -.25), 0, 8);

    internal void Completed(LlamaRoute route, double now, double milliseconds, double? gpuAtStart = null,
        bool pacedRescue = false)
    {
        int lane = (int)route;
        _pacedRescue = pacedRescue && route == LlamaRoute.Gpu && gpuAtStart.HasValue &&
            _blocked < 3 && _pressure < 3 && now - _last <= FrameAge;
        double old = Recent(route, now);
        if (route == LlamaRoute.Gpu)
        {
            if (gpuAtStart is double load && _graphicsLoad is double previous && Math.Abs(previous - load) >= LoadChange)
                old = 0;
            _graphicsLoad = gpuAtStart;
        }
        // 답변마다 달라지는 길이를 최근 예측 오차로 추정한다. 오래되거나 부하가 달라진 표본은 버린다.
        _deviation[lane] = old == 0 ? 0 : (_deviation[lane] * 3 + Math.Abs(milliseconds - old)) / 4;
        // 느려진 표본은 즉시, 다시 빨라진 경우에는 점진적으로 반영한다.
        _cost[lane] = Math.Max(milliseconds, (old + milliseconds) / 2);
        _at[lane] = now;
    }

    private double Recent(LlamaRoute route, double now) =>
        now - _at[(int)route] <= HistoryAge ? _cost[(int)route] : 0;

    internal (LlamaRoute Route, InferenceReason Reason, int Delay) Choose(
        LlamaRoute initial, double now, double cpu, double gpu)
    {
        if (now - _last > FrameAge || cpu >= .90) return (initial, InferenceReason.Load, 0);
        bool stressed = _blocked >= 3 || _pressure >= 3 && gpu >= .60;
        double room = _budget - _target;
        double graphics = Recent(LlamaRoute.Gpu, now), relief = Recent(LlamaRoute.Relief, now);
        // 큐가 비고 부하도 내려갔으면 이전 고부하 구간의 지연으로 새 요청까지 CPU에 묶지 않는다.
        if (!stressed && _graphicsLoad - gpu >= LoadChange) graphics = 0;
        if (stressed && cpu < .50 && (relief == 0 || relief <= room || graphics > room))
            return (LlamaRoute.Relief, InferenceReason.FramePressure, 0);

        // 경로를 비교할 때만 오차 여유를 둔다. 실제 큐 밀림과 첫 프레임 양보 시간은 관측값을 따른다.
        double gpuEstimate = graphics == 0 ? 0 : graphics + 3 * _deviation[(int)LlamaRoute.Gpu];
        double cpuEstimate = relief == 0 ? 0 : relief + 3 * _deviation[(int)LlamaRoute.Relief];
        if (initial == LlamaRoute.Gpu && gpuEstimate > 0 && gpuEstimate > room && cpu < .50 && cpuEstimate < gpuEstimate)
            return (LlamaRoute.Relief, InferenceReason.ResponseBudget, 0);
        // 기한 때문에 전환한 속도 조절 작업자가 같은 부하에서 기한을 지키고 있다면,
        // 쓰지 않은 CPU의 표본 만료나 답변 길이의 차이만으로 다시 옮기지 않는다.
        bool keepingPace = _pacedRescue && graphics > 0 && graphics <= room &&
            _graphicsLoad is double atStart && Math.Abs(gpu - atStart) < LoadChange;
        if (initial == LlamaRoute.Relief && !stressed && gpu < .90 &&
            (keepingPace || cpuEstimate > 0 && cpuEstimate > room && gpuEstimate < cpuEstimate))
            return (LlamaRoute.Gpu, InferenceReason.ResponseBudget, 0);

        // GPU 경합 중에도 CPU로 옮길 수 없으면 렌더 명령 제출을 위해 첫 프레임의 일부만 양보한다.
        double head = Math.Min(5, _target * .3) - (now - _last) * 1000;
        int delay = initial == LlamaRoute.Gpu && (stressed || gpu >= .75) && graphics > 0
            ? (int)Math.Max(0, Math.Min(head, room - graphics)) : 0;
        return (initial, InferenceReason.Load, delay);
    }
}
