using System.Text.Json;
using Npc.Autonomy;
using Npc.Decision;
using Npc.Execution;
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
        agenda = SharedAgenda.Restore(agenda.Capture());   // 아직 답하지 않은 초대는 겹쳐도 불러온다.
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

    [Fact]
    public void AnOwnPlanKeepsTheSameIdsAndTimesAsAPromise()
    {
        var agenda = new SharedAgenda();
        Assert.False(agenda.TryInvite(1, "market", "nuri", 5, 9));   // 손님 없는 약속은 자기 일정이 되지 않는다.
        Assert.True(agenda.TryPlan(1, "spa", "nuri", 5, 9));
        Assert.False(agenda.TryPlan(1, "spa", "nuri", 9, 12));
        Assert.False(agenda.TryPlan(2, "nap", "nuri", 8, 10));
        Assert.False(agenda.TryComplete(1, _ => true));
        agenda.AdvanceTo(5);
        Assert.True(agenda.TryMarkInsisted(1, "nuri"));
        Assert.False(agenda.TryComplete(1, _ => false));
        Assert.True(agenda.TryComplete(1, _ => true));
        Assert.False(agenda.TryComplete(1, _ => true));
        Assert.False(agenda.TryMarkInsisted(1, "nuri"));
        Assert.False(agenda.TryPlan(1, "spa", "nuri", 10, 14));
        Assert.False(agenda.TryPlan(2, "spa", "nuri", 4, 9));
        Assert.True(agenda.TryPlan(2, "spa", "nuri", 5, 9));
        agenda.AdvanceTo(9);
        Assert.Null(agenda.Find(2));
    }

    private static SharedAgenda WithGuest(InvitationStatus? status, bool guestsOptional)
    {
        var guests = new Dictionary<string, InvitationStatus>();
        if (status is { } known) guests["guest"] = known;
        return SharedAgenda.Restore(new(0, 1, [new(1, "spa", "host", 0, 9, guests) { GuestsOptional = guestsOptional }]));
    }

    [Theory]
    [InlineData(InvitationStatus.Invited, false)]
    [InlineData(InvitationStatus.Accepted, true)]
    [InlineData(InvitationStatus.Declined, false)]
    [InlineData(InvitationStatus.Reconsidering, false)]
    [InlineData(InvitationStatus.Reconfirmed, true)]
    [InlineData(InvitationStatus.JoinRequested, false)]
    public void AGuestHoldsBackAPromiseButNeverAnOwnPlan(InvitationStatus status, bool promiseCompletes)
    {
        Assert.Equal(promiseCompletes, WithGuest(status, guestsOptional: false).TryComplete(1, _ => true));
        Assert.True(WithGuest(status, guestsOptional: true).TryComplete(1, _ => true));
    }

    // 여기 적은 열다섯 가지만 된다. 나머지 조합은 모두 false이고 아무것도 바뀌지 않는다.
    [Fact]
    public void OnlyTheListedAnswersChangeAGuest()
    {
        var calls = new Dictionary<string, Func<SharedAgenda, bool>>
        {
            ["invite"] = a => a.TryInviteGuest(1, "host", "guest"),
            ["accept"] = a => a.TryRespond(1, "guest", true),
            ["decline"] = a => a.TryRespond(1, "guest", false),
            ["reconsider"] = a => a.TryRequestChange(1, "guest"),
            ["keep"] = a => a.TryReconfirm(1, "guest", true),
            ["drop"] = a => a.TryReconfirm(1, "guest", false),
            ["ask"] = a => a.TryRequestJoin(1, "guest"),
            ["admit"] = a => a.TryAnswerJoin(1, "host", "guest", true),
            ["turn away"] = a => a.TryAnswerJoin(1, "host", "guest", false),
            ["withdraw"] = a => a.TryWithdraw(1, "guest")
        };
        var allowed = new Dictionary<(InvitationStatus? From, string Call), InvitationStatus>
        {
            [(null, "invite")] = InvitationStatus.Invited,
            [(null, "ask")] = InvitationStatus.JoinRequested,
            [(InvitationStatus.Invited, "accept")] = InvitationStatus.Accepted,
            [(InvitationStatus.Invited, "decline")] = InvitationStatus.Declined,
            [(InvitationStatus.Accepted, "reconsider")] = InvitationStatus.Reconsidering,
            [(InvitationStatus.Accepted, "withdraw")] = InvitationStatus.Declined,
            [(InvitationStatus.Declined, "invite")] = InvitationStatus.Invited,
            [(InvitationStatus.Declined, "ask")] = InvitationStatus.JoinRequested,
            [(InvitationStatus.Reconsidering, "keep")] = InvitationStatus.Reconfirmed,
            [(InvitationStatus.Reconsidering, "drop")] = InvitationStatus.Declined,
            [(InvitationStatus.Reconsidering, "withdraw")] = InvitationStatus.Declined,
            [(InvitationStatus.Reconfirmed, "withdraw")] = InvitationStatus.Declined,
            [(InvitationStatus.JoinRequested, "admit")] = InvitationStatus.Accepted,
            [(InvitationStatus.JoinRequested, "turn away")] = InvitationStatus.Declined,
            [(InvitationStatus.JoinRequested, "withdraw")] = InvitationStatus.Declined
        };
        foreach (var from in Enum.GetValues<InvitationStatus>().Cast<InvitationStatus?>().Prepend(null))
            foreach (var (call, run) in calls)
            {
                var agenda = WithGuest(from, guestsOptional: true);
                bool changes = allowed.TryGetValue((from, call), out var next);
                Assert.Equal((from, call, changes), (from, call, run(agenda)));
                InvitationStatus? now = agenda.Find(1)!.Guests.TryGetValue("guest", out var status) ? status : null;
                Assert.Equal((from, call, changes ? next : from), (from, call, now));
            }
    }

    [Fact]
    public void OnlyTheOrganizerLetsSomeoneIn()
    {
        var agenda = new SharedAgenda();
        Assert.True(agenda.TryPlan(1, "spa", "nuri", 10, 20));
        Assert.True(agenda.TryInviteGuest(1, "nuri", "dami"));
        Assert.True(agenda.TryRespond(1, "dami", true));
        for (int i = 0; i < 2; i++)   // 거절당해도 또 청할 수 있다.
        {
            Assert.True(agenda.TryRequestJoin(1, "player"));
            foreach (var actor in new[] { "player", "dami", "outsider" })
                Assert.False(agenda.TryAnswerJoin(1, actor, "player", true) || agenda.TryAnswerJoin(1, actor, "player", false));
            Assert.False(agenda.Find(1)!.Includes("player"));
            Assert.Null(agenda.FindConflict("player", 0, 30));   // 답을 기다리는 동안 시간이 묶이지 않는다.
            Assert.True(agenda.TryAnswerJoin(1, "nuri", "player", false));
            foreach (var actor in new[] { "player", "dami", "outsider" }) Assert.False(agenda.TryInviteGuest(1, actor, "player"));
        }
        Assert.False(agenda.TryMarkInsisted(1, "dami") || agenda.TryMarkInsisted(1, "outsider"));
        Assert.False(agenda.TryRequestJoin(1, "nuri"));
        Assert.False(agenda.TryInviteGuest(1, "nuri", "nuri"));
        Assert.False(agenda.TryRequestJoin(9, "player") || agenda.TryInviteGuest(9, "nuri", "player") || agenda.TryAnswerJoin(9, "nuri", "player", true));
        Assert.Throws<ArgumentException>(() => agenda.TryRequestJoin(1, " "));
        Assert.Throws<ArgumentException>(() => agenda.TryInviteGuest(1, "nuri", " "));
    }

    [Fact]
    public void ALateYesNeverDoubleBooksTheVisitor()
    {
        var agenda = new SharedAgenda();
        Assert.True(agenda.TryPlan(1, "fishing", "player", 10, 20));
        Assert.True(agenda.TryInvite(2, "market", "doyun", 15, 25, "sodam"));
        Assert.True(agenda.TryRespond(2, "sodam", true));
        // 다른 약속이 있어도 초대하거나 청할 수는 있다. 자리를 확정할 때만 겹침을 본다.
        Assert.True(agenda.TryInviteGuest(1, "player", "sodam"));
        Assert.False(agenda.TryRespond(1, "sodam", true));
        Assert.True(agenda.TryRespond(1, "sodam", false));
        Assert.True(agenda.TryRequestJoin(1, "sodam"));
        Assert.False(agenda.TryAnswerJoin(1, "player", "sodam", true));
        Assert.Equal(InvitationStatus.JoinRequested, agenda.Find(1)!.Guests["sodam"]);
        Assert.True(agenda.TryAnswerJoin(1, "player", "sodam", false));   // 받아들일 수 없어도 거절은 할 수 있다.
        Assert.True(agenda.TryRequestJoin(1, "sodam"));
        Assert.True(agenda.TryWithdraw(2, "sodam"));
        Assert.True(agenda.TryAnswerJoin(1, "player", "sodam", true));
        Assert.Equal(1, agenda.FindConflict("sodam", 15, 25)!.Id);
    }

    [Fact]
    public void InvitingOneMoreKeepsEveryOtherAnswerAndEarlierSaves()
    {
        var agenda = new SharedAgenda();
        Assert.True(agenda.TryInvite(1, "market", "doyun", 0, 9, "a", "b", "c", "d"));
        Assert.True(agenda.TryRespond(1, "a", true));
        Assert.True(agenda.TryRequestChange(1, "a"));
        Assert.True(agenda.TryRespond(1, "b", true));
        Assert.True(agenda.TryRespond(1, "c", false));
        var before = agenda.Capture().Activities[0];
        Assert.True(agenda.TryMarkInsisted(1, "doyun"));
        Assert.True(agenda.TryInviteGuest(1, "doyun", "e"));
        Assert.True(agenda.TryRequestJoin(1, "f"));
        var now = agenda.Find(1)!;
        Assert.Equal([InvitationStatus.Reconsidering, InvitationStatus.Accepted, InvitationStatus.Declined, InvitationStatus.Invited,
            InvitationStatus.Invited, InvitationStatus.JoinRequested], "abcdef".Select(guest => now.Guests[guest.ToString()]));
        Assert.Equal((4, false, true), (before.Guests.Count, before.Insisted, now.Insisted));
        Assert.True(agenda.TryAnswerJoin(1, "doyun", "f", true));
        Assert.False(agenda.TryComplete(1, _ => true));   // b와 f가 함께 가도 a의 답을 기다린다.
    }

    private static Opportunity Job(string id, int score, bool consent = false) =>
        new(id, null, new(id, 0), _ => Evaluation.Allow(score, "free"), new ActionPolicy(9, NeedsConsent: consent));

    // 비질을 하거나, 비질을 멈추고 온천에 가 있게 한다.
    private static void Busy(NpcAgent npc, string? doing)
    {
        if (doing != null) npc.Pursue([Job("sweep", 10)], _ => true);
        if (doing == "spa") npc.Pursue([Job("sweep", 10), Job("spa", 50)], _ => true);
        Assert.Equal((doing, doing == "spa" ? "sweep" : null), (npc.Execution.Current?.ActionId, npc.Execution.Suspended?.ActionId));
    }

    private static (Activity?, Activity?, Guid, Guid, Outcome?, Deed?, int) Work(NpcAgent npc) => (npc.Execution.Current, npc.Execution.Suspended,
        npc.CurrentToken, npc.SuspendedToken, npc.Execution.Last, npc.LastDeed, npc.Execution.Cooldowns.Count());

    private static int Refused(NpcAgent npc) => npc.Recollections.TryGetValue("refused", out var memory) ? (int)memory.Count : 0;

    // 예제의 Order를 그대로 부른다. 쉴 때, 일할 때, 하던 일을 멈추고 온천에 가 있을 때 모두 한 번 거절한다.
    [Theory]
    [InlineData(null)]
    [InlineData("sweep")]
    [InlineData("spa")]
    public void AnOrganizerHoldsOnceEvenAfterLoadingThenFollows(string? doing)
    {
        var agenda = new SharedAgenda();
        Assert.True(agenda.TryPlan(1, "spa", "nuri", 0, 16));
        using var nuri = new NpcAgent("nuri");
        Busy(nuri, doing);
        var work = Work(nuri);
        Assert.Equal("own_plan", OwnPlanScene.Order(nuri, agenda));
        Assert.Equal(work, Work(nuri));

        var saved = JsonSerializer.Serialize(agenda.Capture());
        agenda = SharedAgenda.Restore(JsonSerializer.Deserialize<SharedAgendaSnapshot>(saved)!);
        Assert.Equal("invalid", OwnPlanScene.Order(nuri, agenda, _ => false));
        Assert.Equal(work, Work(nuri));   // 시작하지 못하면 하던 일도 멈춰 둔 일도 토큰까지 그대로다.
        Assert.Equal(1, Refused(nuri));   // 게임이 막은 일은 거절로 세지 않는다.
        Assert.NotNull(agenda.Find(1));
        Assert.NotEqual(PursuitStep.Busy, nuri.Pursue([Job("sweep", 10), Job("spa", 50)], _ => true).Step);

        Assert.Null(OwnPlanScene.Order(nuri, agenda));
        Assert.Equal("storage", nuri.Execution.Current!.ActionId);
        Assert.Null(nuri.Execution.Suspended);
        Assert.Null(agenda.Find(1));
        Assert.Equal("busy", OwnPlanScene.Order(nuri, agenda));
        Assert.Equal(1, Refused(nuri));
    }

    // 이의를 낸 뒤에 키트가 다툼을 이유로 거절해도 온천도, 멈춰 둔 비질도 잃지 않는다.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ALateConflictLeavesBothJobsAlone(bool reload)
    {
        using var player = new NpcAgent("player");
        Assert.True(player.TryStart(player.Decide([Job("fetch", 10)], request: "fetch", requester: "nuri"), _ => true));
        Assert.True(player.TryFail(player.CurrentToken, "forgot"));
        var agenda = new SharedAgenda();
        Assert.True(agenda.TryPlan(1, "spa", "nuri", 0, 16));
        var nuri = new NpcAgent("nuri", preferences: new Dictionary<string, int> { ["order"] = -50 });
        Assert.Equal(DeedEffect.Broken, nuri.ObserveDeed(1, player.LastDeed!, 5));
        Busy(nuri, "spa");
        Assert.Equal("own_plan", OwnPlanScene.Order(nuri, agenda));
        if (reload)
        {
            var saved = JsonSerializer.Deserialize<AgentSnapshot>(JsonSerializer.Serialize(nuri.Capture("inn")))!;
            nuri.Dispose();
            nuri = NpcAgent.Restore("inn", "nuri", saved);
            agenda = SharedAgenda.Restore(agenda.Capture());
        }
        using var _ = nuri;

        var work = Work(nuri);
        for (int refused = 2; refused < 4; refused++)
        {
            Assert.Equal("conflict", OwnPlanScene.Order(nuri, agenda));
            Assert.Equal(work, Work(nuri));
            Assert.Equal(refused, Refused(nuri));
        }
        Assert.NotNull(agenda.Find(1));

        // 부탁받기 전에 받아 둔 토큰으로 온천을 마치고, 남은 비질로 돌아간다.
        nuri.AdvanceTo(9);
        Assert.True(nuri.TryComplete(work.Item3, job => job.ActionId == "spa"));
        Assert.Equal(PursuitStep.Resumed, nuri.Pursue([Job("sweep", 10)], _ => true).Step);
    }

    [Fact]
    public void AJobWaitingForConsentIsNotReplaced()
    {
        var agenda = new SharedAgenda();
        using var nuri = new NpcAgent("nuri");
        Busy(nuri, "sweep");
        Assert.True(nuri.TryPause(nuri.CurrentToken));
        Assert.True(nuri.TryStart(nuri.Decide([Job("deal", 10, consent: true)]), _ => true));
        var work = Work(nuri);
        Assert.Equal("busy", OwnPlanScene.Order(nuri, agenda));
        Assert.Equal(work, Work(nuri));
        Assert.Equal(0, Refused(nuri));
    }

    // 자기 일정이 생기기 전의 저장본이다. 숫자로 적힌 상태를 그대로 읽고, 함께해야 하는 약속으로 본다.
    [Fact]
    public void ASaveFromBeforeOwnPlansLoadsAsAPromise()
    {
        const string old = """
            {"Tick":0,"LastId":1,"Activities":[{"Id":1,"ActionId":"market","Organizer":"doyun","StartsAt":0,"Until":9,
            "Guests":{"a":0,"b":1,"c":2,"d":3,"e":4}}]}
            """;
        var promise = SharedAgenda.Restore(JsonSerializer.Deserialize<SharedAgendaSnapshot>(old)!).Find(1)!;
        Assert.Equal([InvitationStatus.Invited, InvitationStatus.Accepted, InvitationStatus.Declined, InvitationStatus.Reconsidering,
            InvitationStatus.Reconfirmed], "abcde".Select(guest => promise.Guests[guest.ToString()]));
        Assert.False(promise.GuestsOptional || promise.Insisted);
    }

    [Fact]
    public void RestoreRejectsBrokenOwnPlans()
    {
        var agenda = new SharedAgenda();
        Assert.True(agenda.TryInvite(1, "market", "doyun", 0, 9, "dami"));
        Assert.True(agenda.TryRespond(1, "dami", true));
        Assert.True(agenda.TryPlan(2, "spa", "nuri", 0, 9));
        var saved = agenda.Capture();
        var spa = saved.Activities[1];
        void Reject(SharedActivity broken) => Assert.Throws<InvalidDataException>(() =>
            SharedAgenda.Restore(saved with { Activities = [saved.Activities[0], broken] }));
        SharedActivity With(string who, InvitationStatus status) => spa with { Guests = new Dictionary<string, InvitationStatus> { [who] = status } };
        Reject(spa with { GuestsOptional = false });
        Reject(spa with { Guests = null! });
        Reject(With("nuri", InvitationStatus.JoinRequested));
        Reject(With(" ", InvitationStatus.JoinRequested));
        Reject(With("sodam", InvitationStatus.JoinRequested + 1));
        Reject(With("dami", InvitationStatus.Accepted));   // 다미는 야시장에 묶여 있다.
        Assert.Equal(2, SharedAgenda.Restore(saved).FindConflict("nuri", 0, 9)!.Id);
    }
}
