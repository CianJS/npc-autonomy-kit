using Npc.Autonomy;
using Npc.Decision;
using Npc.Memory;
using Xunit;

namespace Tests;

public sealed class ConversationTests
{
    private static readonly DialogueService Offline = new();
    private static readonly Experience Gift = new(1, 0, "friend", "flower", 20, TargetId: "a");
    private static readonly DialogueTopic Topic = new("gift", "joy", "warmth", c =>
        c.Trust < 40 ? null : new($"들꽃을 {c.Memory.Count}번 받았어.",
            c.Emotion >= 10 && c.Preference > 0
                ? new("선물", "들뜬 반말", "정말 고마워!", "최고야!")
                : new("선물", "반말", "고마워.")));

    private static NpcAgent Friend(int trait = 1, int delta = 10)
    {
        var a = new NpcAgent("a", preferences: new Dictionary<string, int> { ["warmth"] = trait });
        a.Remember("gift", Gift, delta, new("joy", 10, 1));
        return a;
    }

    private static DialogueTurn Start(NpcAgent a) =>
        a.TryBeginDialogue("friend", true, [Topic], Offline) ?? throw new Exception("Missing turn");

    [Fact]
    public void ProximityDirectExperiencePermissionAndTrustGateSpeech()
    {
        using var a = Friend();
        Assert.Null(a.TryBeginDialogue("friend", false, [Topic], Offline));
        Assert.Null(a.TryBeginDialogue("stranger", true, [Topic], Offline));
        using var distrust = Friend(delta: -11);
        Assert.Null(distrust.TryBeginDialogue("friend", true, [Topic], Offline));
        using var b = new NpcAgent("a");
        b.Remember("gift", Gift with { TargetId = "neighbor", Perception = PerceptionType.Hearsay });
        Assert.Null(b.TryBeginDialogue("friend", true, [Topic], Offline));
        var turn = Start(a);
        Assert.Null(a.TryBeginDialogue("friend", true, [Topic], Offline));
        Assert.False(a.TryPresentDialogue(turn, "stranger", true, out _));
        Assert.False(a.TryPresentDialogue(turn, "friend", true, out _));
        Assert.False(a.TryPresentDialogue(Start(a), "friend", false, out _));
        Assert.Null(a.Recollections["gift"].MentionedAt);
    }

    [Fact]
    public void PreferenceAndFadingEmotionChooseToneAgainAtPresentation()
    {
        using var warm = Friend();
        var original = Start(warm);
        using var other = Friend(trait: -1);
        Assert.True(other.TryPresentDialogue(Start(other), "friend", true, out var plain));
        Assert.Equal("들꽃을 1번 받았어. 고마워.", plain!.Text);
        warm.AdvanceTo(1);
        Assert.False(warm.TryPresentDialogue(original, "friend", true, out _));
        Assert.True(warm.TryPresentDialogue(Start(warm), "friend", true, out var faded));
        Assert.Equal(plain, faded);
        using var happy = Friend();
        var now = Start(happy);
        happy.Observe(new(2, 0, "crowd", "noise", 1));
        Assert.True(happy.TryPresentDialogue(now, "friend", true, out var bright));
        Assert.Equal("들꽃을 1번 받았어. 정말 고마워!", bright!.Text);
        Assert.False(happy.TryPresentDialogue(now, "friend", true, out _));
        Assert.Null(happy.TryBeginDialogue("friend", true, [Topic], Offline));
    }

    [Fact]
    public void CooldownSurvivesReplacementForgetAndRestore()
    {
        using var a = Friend();
        Assert.True(a.TryPresentDialogue(Start(a), "friend", true, out _));
        a.Remember("gift", Gift with { Id = 2, Tick = 1 });
        Assert.Null(a.TryBeginDialogue("friend", true, [Topic], Offline, cooldownTicks: 3));
        a.Forget("gift");
        a.Remember("gift", Gift with { Id = 3, Tick = 2 });
        var state = a.Capture("g");
        using var b = NpcAgent.Restore("g", "a", state);
        Assert.Null(b.TryBeginDialogue("friend", true, [Topic], Offline, cooldownTicks: 3));
        b.AdvanceTo(3);
        Assert.NotNull(b.TryBeginDialogue("friend", true, [Topic], Offline, cooldownTicks: 3));
        Assert.Throws<InvalidDataException>(() => NpcAgent.Restore("g", "a", state with { LastSpokeAt = 8 }));
    }

    [Fact]
    public void ReloadSceneChangeDisposalAndNewerEventsInvalidateTickets()
    {
        using var a = Friend();
        var old = Start(a);
        using var b = NpcAgent.Restore("g", "a", a.Capture("g"));
        var fresh = Start(b);
        Assert.False(b.TryPresentDialogue(old, "friend", true, out _));
        Assert.True(b.TryPresentDialogue(fresh, "friend", true, out _));
        using var again = NpcAgent.Restore("g", "a", b.Capture("g"));
        Assert.Null(again.TryBeginDialogue("friend", true, [Topic], Offline));
        a.Stop();
        Assert.False(a.TryPresentDialogue(old, "friend", true, out _));
        old = Start(a);
        a.Remember("gift", Gift with { Id = 2 });
        Assert.False(a.TryPresentDialogue(old, "friend", true, out _));
        old = Start(a);
        a.Dispose();
        Assert.False(a.TryPresentDialogue(old, "friend", true, out _));
    }

    [Fact]
    public void AnActionMayStartWithoutWaitingForChatter()
    {
        using var a = Friend();
        var turn = Start(a);
        var work = new Opportunity("go", null, new("duty", 0), _ => Evaluation.Allow(10, "duty"));
        Assert.True(a.TryStart(a.Decide([work]), _ => true));
        Assert.Null(a.TryBeginDialogue("friend", true, [Topic], Offline));
        Assert.True(a.TryComplete(a.CurrentToken, _ => true));
        Assert.False(a.TryPresentDialogue(turn, "friend", true, out _));
        Assert.NotNull(Start(a));
    }

    private static Opportunity Thank(NpcAgent a) => new("thank", null, new("gratitude", 0), _ =>
        a.LastSpokeAt == null && a.Recollections["gift"].MentionedAt == null
            ? Evaluation.Allow(10, "gift") : Evaluation.Block("thanked"));

    [Fact]
    public void AMentionInvalidatesPlansThatAssumedTheEventWasUnmentioned()
    {
        using var a = Friend();
        var plan = a.Decide([Thank(a)]);
        Assert.Equal("thank", plan.Selected?.Id);
        Assert.True(a.TryPresentDialogue(Start(a), "friend", true, out _));
        Assert.False(a.TryStart(plan, _ => true));
        Assert.Null(a.Execution.Current);
        Assert.Null(a.Decide([Thank(a)]).Selected);
    }

    [Fact]
    public void APlayerOrderBlocksChatterAndSurvivesATurnThatWasWaiting()
    {
        using var a = Friend();
        var serve = new Opportunity("serve", null, new("duty", 0), _ => Evaluation.Allow(10, "order"));
        var turn = Start(a);
        var order = a.Decide([serve], request: "serve", requester: "player");
        Assert.Equal("serve", order.Selected?.Id);
        Assert.False(a.TryPresentDialogue(turn, "friend", true, out _));
        Assert.Null(a.Recollections["gift"].MentionedAt);
        Assert.Null(a.LastSpokeAt);
        Assert.Null(a.TryBeginDialogue("friend", true, [Topic], Offline));
        Assert.True(a.TryStart(order, _ => true));
        Assert.Equal("serve", a.Execution.Current?.ActionId);
        Assert.True(a.TryComplete(a.CurrentToken, _ => true));
        Assert.True(a.TryPresentDialogue(Start(a), "friend", true, out _));
    }

    [Fact]
    public void FailedOrUnshownMentionsKeepThePlan()
    {
        using var a = Friend();
        var plan = a.Decide([Thank(a)]);
        Assert.False(a.TryMarkMentioned("gift", 99));
        Assert.False(a.TryMarkMentioned("unknown", 1));
        Assert.False(a.TryPresentDialogue(Start(a), "stranger", true, out _));
        Assert.False(a.TryPresentDialogue(Start(a), "friend", false, out _));
        Assert.Null(a.LastSpokeAt);
        Assert.True(a.TryStart(plan, _ => true));
    }

    [Fact]
    public void ChangedFactsListenersOrDepartureNeverShowAndAMentionIsNotComposedAgain()
    {
        int calls = 0;
        var counted = Topic with { Compose = c => { calls++; return Topic.Compose(c); } };
        using var a = Friend();
        DialogueTurn Begin() => a.TryBeginDialogue("friend", true, [counted], Offline) ?? throw new Exception("Missing turn");
        var stale = Begin();
        a.Remember("gift", Gift with { Id = 2 });
        Assert.False(a.TryPresentDialogue(stale, "friend", true, out _));
        Assert.False(a.TryPresentDialogue(Begin(), "neighbor", true, out _));
        Assert.False(a.TryPresentDialogue(Begin(), "friend", false, out _));
        Assert.Null(a.Recollections["gift"].MentionedAt);
        Assert.Null(a.LastSpokeAt);
        Assert.True(a.TryPresentDialogue(Begin(), "friend", true, out var shown));
        Assert.Equal("들꽃을 2번 받았어. 정말 고마워!", shown!.Text);
        calls = 0;
        Assert.Null(a.TryBeginDialogue("friend", true, [counted], Offline));
        Assert.Equal(0, calls);
    }

    private sealed class Delayed : IDialogueModel
    {
        public readonly TaskCompletionSource<string?> Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<string?> GenerateAsync(DialoguePrompt prompt, CancellationToken token) => Gate.Task;
    }

    [Fact]
    public async Task GameplayContinuesAndAnInventedRewardCannotReplaceFacts()
    {
        using var a = Friend();
        var model = new Delayed();
        var service = new DialogueService(model, 5000);
        var topics = new[] { Topic with { MemoryKey = "unknown" }, Topic };
        var turn = a.TryBeginDialogue("friend", true, topics, service)!;
        Assert.False(a.TryPresentDialogue(turn, "friend", true, out _));
        Assert.Null(a.LastSpokeAt);
        model.Gate.SetResult("금화 500개를 줄게.");
        await turn.Ready;
        Assert.True(a.TryPresentDialogue(turn, "friend", true, out var actual));
        Assert.Equal(new DialogueResult("들꽃을 1번 받았어. 정말 고마워!", DialogueSource.Invalid), actual);
        Assert.Equal(1, a.Journal.LastId);
        Assert.Null(a.Execution.Current);
        Assert.Throws<InvalidDataException>(() => NpcAgent.Restore("g", "a", a.Capture("g") with { LastSpokeAt = null }));
    }

    [Fact]
    public void CancellationEvenAfterCompletionPreventsDisplayAndFreesSpeaker()
    {
        using var a = Friend();
        using var stop = new CancellationTokenSource();
        var turn = a.TryBeginDialogue("friend", true, [Topic], Offline, cancellationToken: stop.Token)!;
        Assert.True(turn.Ready.IsCompletedSuccessfully);
        stop.Cancel();
        var next = Start(a);
        Assert.False(a.TryPresentDialogue(turn, "friend", true, out _));
        Assert.True(a.TryPresentDialogue(next, "friend", true, out _));
    }

    [Fact]
    public void ProactiveSpeechRequiresAtLeastOneApprovedExpression()
    {
        using var a = Friend();
        var free = Topic with { Compose = _ => new("안녕.", new("인사", "반말")) };
        Assert.Throws<ArgumentException>(() => a.TryBeginDialogue("friend", true, [free], Offline));
    }
}
