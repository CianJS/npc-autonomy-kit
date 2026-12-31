using Npc.Memory;
using Xunit;

namespace Autonomy.Tests;

// 동점 기억의 "나중 항목 우선"이 ID 내림차순과 같으려면 복원 이력이 ID 오름차순이고 중복이 없어야 한다.
public class ContinuityTests
{
    [Theory]
    [InlineData(2, new long[] { 5, 9 })]
    [InlineData(1, new long[] { 9 })]
    public void RestoredTiesRecallHighestIdsInAscendingOrder(int limit, long[] expected)
    {
        var book = Restore(2, 5, 9);

        Assert.Equal(expected, book.RecallWhere(_ => true, limit).Select(e => e.Id));
    }

    [Theory]
    [InlineData(new long[] { 9, 5, 2 })]
    [InlineData(new long[] { 2, 5, 5 })]
    public void RestoreRejectsDescendingOrDuplicateIds(long[] ids) =>
        Assert.Throws<ArgumentException>(() => Restore(ids));

    // 시각·중요도·고정 여부를 같게 두어 ID만 선택과 거부를 가른다.
    private static MemoryJournal Restore(params long[] ids) => new(capacity: 64, lastId: 9, tick: 1,
        history: ids.Select(id => new Entry(new Experience(id, 1, "player", "left", 50))).ToArray());
}
