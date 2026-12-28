using Npc.Execution;

namespace Npc.Autonomy;

/// <summary>한 상황에서 직접 겪은 결과가 남긴 경향. Level은 -100(피함)~100(선호), LearnedAt은 마지막으로 배운 시각이다.</summary>
public sealed record Lesson(string Key, int Level, long LearnedAt);

public sealed partial class NpcAgent
{
    internal const int MaxLessons = 64;
    // 더는 배울 수 없는 마지막 일. 이미 배웠거나, 그 뒤에 다른 일을 시작하거나 재개했다. 그 일을 다시 멈춰도 풀리지 않는다.
    private Deed? _spent;
    // TryFail로 끝난 마지막 일. 나머지 Failed는 valid가 거부한 것이다. 사유는 게임이 자유롭게 적으므로 구별에 쓰지 않는다.
    private Deed? _failed;
    // 전략 단계는 Apply의 평점과 별개로 적어 둔 효과를 세계에서 확인한 뒤에만 성공으로 배운다.
    internal Deed? UnverifiedStep { get; set; }

    /// <summary>직접 해 본 일의 결과에서 배운 것. 일지와 따로 보관하므로 사건을 잊은 뒤에도 남는다.</summary>
    public IReadOnlyList<Lesson> Lessons { get; private set; } = Array.Empty<Lesson>();

    /// <summary>
    /// 일이 끝난 직후, 다른 일을 시작하거나 재개하거나 저장하기 전에 이 NPC의 LastDeed와 실제 결과(-100~100, 0 제외)를 넘긴다.
    /// ActionPolicy.Teaches에 적은 상황의 경향이 결과 쪽으로 남은 거리의 1/4만큼 움직인다. 배웠을 때만 true다.
    /// 취소, 게임의 거부, 이미 배운 일, 다른 NPC의 일, 불러오기 전의 일에서는 배우지 않는다. 실패를 성공으로 배우지도 않는다.
    /// </summary>
    public bool LearnFrom(Deed deed, int result)
    {
        EnsureAlive();
        ArgumentNullException.ThrowIfNull(deed);
        if (result is 0 or < -100 or > 100) throw new ArgumentOutOfRangeException(nameof(result));
        // LastDeed는 저장하지 않으므로 같은 객체인지만 보면 복원 전의 결과와 남의 결과가 함께 걸러진다.
        if (!ReferenceEquals(deed, LastDeed) || ReferenceEquals(deed, _spent) || deed.Teaches is not { } key ||
            result > 0 && ReferenceEquals(deed, UnverifiedStep))
            return false;
        // valid의 거부로 끝난 일은 솜씨나 상황의 결과가 아니다.
        bool failed = deed.Status == EndStatus.Failed;
        if (deed.Status == EndStatus.Cancelled || failed && (result > 0 || !ReferenceEquals(deed, _failed))) return false;

        int old = LessonFor(key), gap = result - old;
        int level = old + Math.Sign(gap) * ((Math.Abs(gap) + 3) / 4);
        // 예상보다 덜 나쁜 실패도 성공의 증거는 아니다.
        if (failed) level = Math.Min(old, level);
        InvalidatePlan();
        Lessons = CopyLessons(Lessons.Where(l => l.Key != key).OrderByDescending(l => l.LearnedAt).ThenBy(l => l.Key, StringComparer.Ordinal)
            .Take(MaxLessons - 1).Append(new(key, level, Tick)));
        _spent = deed;
        return true;
    }

    private int LessonFor(string? key)
    {
        foreach (var lesson in Lessons)
            if (lesson.Key == key) return lesson.Level;
        return 0;
    }

    private static IReadOnlyList<Lesson> CopyLessons(IEnumerable<Lesson> source) =>
        Array.AsReadOnly(source.OrderBy(l => l.Key, StringComparer.Ordinal).ToArray());

    internal static void ValidateLessons(IReadOnlyList<Lesson> lessons, long tick)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        if (lessons.Count > MaxLessons || lessons.Any(l => l == null || string.IsNullOrWhiteSpace(l.Key) || !keys.Add(l.Key) ||
            l.Level is < -100 or > 100 || l.LearnedAt < 0 || l.LearnedAt > tick))
            throw new InvalidDataException("Invalid lesson.");
    }
}
