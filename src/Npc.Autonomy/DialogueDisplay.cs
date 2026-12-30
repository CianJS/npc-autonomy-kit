using System.Diagnostics;

namespace Npc.Autonomy;

/// <summary>플레이어별 표시 설정. 대사 생성, 검증, 기록에는 영향을 주지 않는다.</summary>
public sealed class DialogueDisplaySettings
{
    public bool ShowModelIndicator { get; set; } = true;
    public bool ShowResponseTime { get; set; }
}

public enum ModelIndicator { Hidden, Generating, Generated }

/// <summary>게임이 그릴 표식과 요청부터 표시 승인까지의 시간. 표시할 시간이 없으면 null이다.</summary>
public readonly record struct DialogueDisplayState(ModelIndicator Indicator, long? ResponseMilliseconds);

internal sealed class DialogueActivity
{
    private readonly long _requested = Stopwatch.GetTimestamp();
    private long? _presented;
    // 모델 호출은 작업 스레드에서, 대기열과 표시는 게임 스레드에서 갱신한다.
    internal volatile bool Generating;
    internal DialogueActivity? Draft { get; set; }

    internal void Presented() =>
        _presented = (long)((Stopwatch.GetTimestamp() - _requested) * (1000.0 / Stopwatch.Frequency));

    internal DialogueDisplayState Read(DialogueDisplaySettings settings, bool pending)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (_presented is long elapsed)
            return new(settings.ShowModelIndicator ? ModelIndicator.Generated : ModelIndicator.Hidden,
                settings.ShowResponseTime ? elapsed : null);
        return pending && settings.ShowModelIndicator && (Draft ?? this).Generating
            ? new(ModelIndicator.Generating, null) : default;
    }
}
