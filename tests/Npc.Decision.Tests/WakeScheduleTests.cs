using Npc.Autonomy;
using Xunit;

namespace Tests;

public sealed class WakeScheduleTests
{
    [Fact]
    public void Fires_in_tick_then_ordinal_order_and_jumps_to_until()
    {
        var schedule = new WakeSchedule();
        schedule.Schedule("b", 5);
        schedule.Schedule("a", 5);
        schedule.Schedule("c", 3);
        var seen = new List<WakeUp>();

        Assert.Equal(3, schedule.AdvanceTo(10, 10, seen.Add));

        Assert.Equal(new[] { new WakeUp("c", 3), new WakeUp("a", 5), new WakeUp("b", 5) }, seen);
        Assert.Equal(10, schedule.Tick);
        Assert.Null(schedule.NextTick);
    }

    [Fact]
    public void Replaces_existing_alarm_and_cancels()
    {
        var schedule = new WakeSchedule();
        schedule.Schedule("a", 5);
        schedule.Schedule("a", 8);
        Assert.Equal(1, schedule.Count);
        Assert.Equal(8, schedule.NextTick);

        Assert.Equal(0, schedule.AdvanceTo(6, 1, _ => throw new InvalidOperationException()));
        Assert.Equal(6, schedule.Tick);
        Assert.True(schedule.Cancel("a"));
        Assert.False(schedule.Cancel("a"));
        Assert.Equal(0, schedule.Count);
    }

    [Fact]
    public void IdlePollDoesNotHideEarlierInsertionsReplacementsOrCancellations()
    {
        var schedule = new WakeSchedule();
        schedule.Schedule("a", 8);
        Assert.Equal(0, schedule.AdvanceTo(1, 1, _ => throw new InvalidOperationException()));
        schedule.Schedule("b", 4);
        Assert.Equal(4, schedule.NextTick);
        schedule.Schedule("b", 10);
        Assert.Equal(8, schedule.NextTick);
        Assert.True(schedule.Cancel("a"));
        Assert.Equal(10, schedule.NextTick);
        Assert.Equal(1, schedule.AdvanceTo(10, 1, wake =>
        {
            Assert.Equal("b", wake.AgentId);
            Assert.Null(schedule.NextTick);
            schedule.Schedule("a", 11);
        }));
        Assert.Equal(11, schedule.NextTick);
    }

    [Fact]
    public void Empty_jump_is_constant_work()
    {
        var schedule = new WakeSchedule();
        Assert.Equal(0, schedule.AdvanceTo(1_000_000_000_000, 1, _ => { }));
        Assert.Equal(1_000_000_000_000, schedule.Tick);
    }

    [Fact]
    public void Budget_stops_mid_tie_and_resumes_after_restore()
    {
        var schedule = new WakeSchedule();
        schedule.Schedule("c", 5);
        schedule.Schedule("a", 5);
        schedule.Schedule("b", 5);
        var seen = new List<string>();

        Assert.Equal(1, schedule.AdvanceTo(10, 1, w => seen.Add(w.AgentId)));
        Assert.Equal(5, schedule.Tick);

        var saved = schedule.Capture();
        Assert.Equal(new[] { new WakeUp("b", 5), new WakeUp("c", 5) }, saved.Pending);
        var restored = WakeSchedule.Restore(saved);
        Assert.Equal(5, restored.Tick);

        Assert.Equal(2, restored.AdvanceTo(10, 5, w => seen.Add(w.AgentId)));
        Assert.Equal(new[] { "a", "b", "c" }, seen);
        Assert.Equal(10, restored.Tick);
    }

    [Fact]
    public void Budget_exactly_consumed_without_remaining_due_jumps()
    {
        var schedule = new WakeSchedule();
        schedule.Schedule("a", 2);
        schedule.Schedule("b", 20);
        Assert.Equal(1, schedule.AdvanceTo(10, 1, _ => { }));
        Assert.Equal(10, schedule.Tick);
    }

    [Fact]
    public void Callback_can_reschedule_and_sees_alarm_tick()
    {
        var schedule = new WakeSchedule();
        schedule.Schedule("a", 2);
        var ticks = new List<long>();

        schedule.AdvanceTo(10, 10, w =>
        {
            Assert.Equal(w.Tick, schedule.Tick);
            ticks.Add(w.Tick);
            schedule.Schedule(w.AgentId, w.Tick + 3);
        });

        Assert.Equal(new long[] { 2, 5, 8 }, ticks);
        Assert.Equal(10, schedule.Tick);
        Assert.Equal(11, schedule.NextTick);
        Assert.Equal(1, schedule.Count);
    }

    [Fact]
    public void Callback_can_cancel_other_agent()
    {
        var schedule = new WakeSchedule();
        schedule.Schedule("a", 1);
        schedule.Schedule("b", 2);
        var seen = new List<string>();
        schedule.AdvanceTo(5, 5, w => { seen.Add(w.AgentId); schedule.Cancel("b"); });
        Assert.Equal(new[] { "a" }, seen);
    }

    [Fact]
    public void Throwing_callback_consumes_alarm_once()
    {
        var schedule = new WakeSchedule();
        schedule.Schedule("a", 1);
        schedule.Schedule("b", 2);

        Assert.Throws<InvalidOperationException>(() => schedule.AdvanceTo(5, 5, _ => throw new InvalidOperationException()));
        Assert.Equal(1, schedule.Tick);
        Assert.Equal(1, schedule.Count);

        var seen = new List<string>();
        Assert.Equal(1, schedule.AdvanceTo(5, 5, w => seen.Add(w.AgentId)));
        Assert.Equal(new[] { "b" }, seen);
    }

    [Fact]
    public void Rejects_invalid_use()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new WakeSchedule(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => WakeSchedule.Restore(new(-1, Array.Empty<WakeUp>())));
        var schedule = new WakeSchedule(5);
        Assert.Throws<ArgumentOutOfRangeException>(() => schedule.Schedule("a", 5));
        Assert.Throws<ArgumentException>(() => schedule.Schedule(" ", 6));
        Assert.Throws<ArgumentOutOfRangeException>(() => schedule.AdvanceTo(4, 1, _ => { }));
        Assert.Throws<ArgumentOutOfRangeException>(() => schedule.AdvanceTo(6, 0, _ => { }));

        schedule.Schedule("a", 6);
        Assert.Throws<InvalidOperationException>(() => schedule.AdvanceTo(6, 1, _ => schedule.AdvanceTo(6, 1, _ => { })));
    }

    [Fact]
    public void ReplacingOneAgentDoesNotLeaveStaleAlarms()
    {
        var schedule = new WakeSchedule();
        for (int n = 1; n <= 1000; n++) schedule.Schedule("guest", n);
        Assert.Equal(1, schedule.AdvanceTo(2000, 1, w => Assert.Equal(1000, w.Tick)));
        Assert.Equal(0, schedule.Count);
        Assert.Null(schedule.NextTick);
    }

    [Fact]
    public void Snapshot_is_detached()
    {
        var schedule = new WakeSchedule();
        schedule.Schedule("a", 3);
        var saved = schedule.Capture();
        schedule.Schedule("b", 4);
        schedule.AdvanceTo(10, 10, _ => { });

        Assert.Equal(0, saved.Tick);
        Assert.Equal(new[] { new WakeUp("a", 3) }, saved.Pending);
    }

    [Fact]
    public void Restore_validates_entries()
    {
        Assert.Throws<ArgumentException>(() => WakeSchedule.Restore(new WakeScheduleSnapshot(0, new[] { new WakeUp("a", 1), new WakeUp("a", 2) })));
        Assert.Throws<ArgumentException>(() => WakeSchedule.Restore(new WakeScheduleSnapshot(5, new[] { new WakeUp("a", 4) })));
        Assert.Throws<ArgumentException>(() => WakeSchedule.Restore(new WakeScheduleSnapshot(0, new WakeUp[] { null! })));
        Assert.Throws<ArgumentException>(() => WakeSchedule.Restore(new WakeScheduleSnapshot(0, new[] { new WakeUp("", 1) })));
        Assert.ThrowsAny<ArgumentException>(() => WakeSchedule.Restore(new WakeScheduleSnapshot(0, null!)));
    }
}
