using System.Text.Json;
using Npc.Autonomy;
using Xunit;

namespace Tests;

public sealed class SharedAgendaTests
{
    [Fact]
    public void ConsentIsPerGuestAndCannotDoubleBookOrReplay()
    {
        var agenda = new SharedAgenda();
        Assert.True(agenda.TryInvite(1, "walk", "a", 5, 10, "b", "c"));
        Assert.True(agenda.TryInvite(2, "practice", "d", 8, 11, "b"));
        Assert.Equal(1, agenda.FindConflict("a", 4, 6)!.Id);
        Assert.Null(agenda.FindConflict("b", 4, 11));
        Assert.False(agenda.Find(1)!.Includes("b"));
        Assert.False(agenda.TryRespond(1, "outsider", true));
        Assert.True(agenda.TryRespond(1, "c", false));
        Assert.False(agenda.TryRespond(1, "c", true));
        Assert.True(agenda.TryRespond(1, "b", true));
        Assert.Equal(1, agenda.FindConflict("b", 4, 11)!.Id);
        Assert.Null(agenda.FindConflict("b", 3, 5));
        Assert.Null(agenda.FindConflict("b", 10, 11));
        Assert.False(agenda.TryRespond(2, "b", true));
        Assert.False(agenda.TryInvite(3, "work", "b", 9, 11, "e"));
        Assert.True(agenda.TryInvite(3, "work", "b", 10, 11, "e"));
        Assert.False(agenda.TryComplete(1, _ => true));
        agenda.AdvanceTo(5);
        Assert.False(agenda.TryComplete(1, _ => false));
        Assert.True(agenda.TryComplete(1, p => p.Includes("a") && p.Includes("b") && !p.Includes("c")));
        Assert.Null(agenda.FindConflict("b", 5, 10));
        Assert.False(agenda.TryComplete(1, _ => true));
        Assert.False(agenda.TryInvite(1, "walk", "a", 5, 10, "b"));
        Assert.False(agenda.TryComplete(2, _ => true));
        agenda.AdvanceTo(11);
        Assert.Empty(agenda.Capture().Activities);
        Assert.False(agenda.TryRespond(2, "b", true));
        Assert.Throws<ArgumentOutOfRangeException>(() => agenda.AdvanceTo(1));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OneReminderSurvivesSaveAndPlayerRemainsFreeToDecline(bool keep)
    {
        var original = new SharedAgenda();
        Assert.True(original.TryInvite(1, "break", "cook", 2, 9, "owner"));
        Assert.True(original.TryRespond(1, "owner", true));
        var before = original.Capture();
        Assert.True(original.TryRequestChange(1, "owner"));
        Assert.Equal(InvitationStatus.Accepted, before.Activities[0].Guests["owner"]);
        var saved = JsonSerializer.Serialize(original.Capture());
        var agenda = SharedAgenda.Restore(JsonSerializer.Deserialize<SharedAgendaSnapshot>(saved)!);
        Assert.False(agenda.TryRequestChange(1, "owner"));
        Assert.False(agenda.TryRespond(1, "owner", true));
        Assert.False(agenda.TryInvite(2, "train", "owner", 2, 6, "trainer"));
        agenda.AdvanceTo(2);
        Assert.False(agenda.TryComplete(1, _ => true));
        Assert.True(agenda.TryReconfirm(1, "owner", keep));
        Assert.False(agenda.TryReconfirm(1, "owner", !keep));
        Assert.False(agenda.TryRequestChange(1, "owner"));
        Assert.Equal(!keep, agenda.TryInvite(2, "train", "owner", 2, 6, "trainer"));
        Assert.Equal(keep, agenda.TryComplete(1, _ => true));
    }

    [Fact]
    public void WithdrawalAndCancellationReleaseOnlyTheirOwnReservations()
    {
        var agenda = new SharedAgenda();
        Assert.True(agenda.TryInvite(1, "meeting", "a", 0, 10, "b", "c"));
        Assert.True(agenda.TryRespond(1, "b", true));
        Assert.True(agenda.TryRespond(1, "c", true));
        Assert.False(agenda.TryWithdraw(1, "a"));
        Assert.True(agenda.TryWithdraw(1, "b"));
        Assert.False(agenda.TryWithdraw(1, "b"));
        Assert.False(agenda.TryInvite(2, "visit", "c", 0, 5, "a"));
        Assert.True(agenda.TryInvite(2, "visit", "b", 0, 5, "c"));
        Assert.False(agenda.TryRespond(2, "c", true));
        Assert.True(agenda.TryCancel(1));
        Assert.True(agenda.TryRespond(2, "c", true));
        Assert.False(agenda.TryCancel(1));
    }

    [Fact]
    public void RestoreRejectsBadTimesGuestsAndHiddenOverlaps()
    {
        var agenda = new SharedAgenda();
        Assert.False(agenda.TryInvite(1, "walk", "a", 1, 2, "a"));
        Assert.False(agenda.TryInvite(1, "walk", "a", 1, 2, "b", "b"));
        Assert.True(agenda.TryInvite(1, "walk", "a", 1, 2, "b"));
        Assert.True(agenda.TryRespond(1, "b", true));
        var saved = agenda.Capture();
        var first = saved.Activities[0];
        void Reject(params SharedActivity[] activities) => Assert.Throws<InvalidDataException>(() =>
            SharedAgenda.Restore(saved with { LastId = 2, Activities = activities }));
        Reject(first, first);
        Reject(first with { Until = 1 });
        Reject(first with { Id = 3 });
        Reject(first with { Guests = new Dictionary<string, InvitationStatus> { ["b"] = (InvitationStatus)99 } });
        Reject(first, first with { Id = 2, Organizer = "c" });
        Reject(first, first with { Id = 2, Organizer = "b", Guests = new Dictionary<string, InvitationStatus> { ["d"] = InvitationStatus.Invited } });
    }
}
