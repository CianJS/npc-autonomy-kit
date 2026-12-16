using Npc.Decision;
using Npc.Execution;
using Npc.Persistence;
using Samples.Shared;

namespace Samples.Rpg;

public sealed record BridgeState(bool Open, int Fatigue, int? Trust, IReadOnlyList<Memory> Memories);

public sealed class Companion : NpcHost<BridgeState>
{
    private const string Key = "rpg";
    protected override string Game => Key;
    public string? ActiveAction => Runner.State.Current?.ActionId;

    public Companion(string npcId) : base(npcId, new(true, 20, null, [])) { }
    private Companion(Checkpoint<GameState<BridgeState>> data) : base(data)
    {
        CheckPolicies();
        if (Runner.State.Current is { TargetId: not "bridge" } || Runner.State.Suspended is { TargetId: not "bridge" }
            || World.Trust is < 0 or > 100 || World.Fatigue is < 0 or > 100 || World.Memories == null
            || World.Memories.Any(m => m == null)
            || new[] { Runner.State.Pending, Runner.State.Current?.Order, Runner.State.Suspended?.Order }
                .Any(i => i != null && (i.TargetId != "bridge" || i.RequesterId != "player")))
            throw new InvalidDataException("Invalid bridge state.");
        foreach (var entry in Actor.Journal.History)
            if (entry.Resolution is { } proof && (entry.Event.Kind != "left" || proof.Kind != "reconciled"))
                throw new InvalidDataException("Invalid reconciliation.");
    }

    public static Companion Load(string json) => new(Checkpoint<GameState<BridgeState>>.Load(Key, json));

    protected override ActionPolicy? Policy(string action) => action switch
    {
        "suggest" => new(Duration: 2, Cooldown: 4, NeedsConsent: true),
        "cross" => new(Duration: 3, Cooldown: 2, MaxRetries: 1, RetryDelay: 2),
        "scout" or "rest" or "talk" or "cool_off" => new(Duration: 1),
        "follow" => new(),
        _ => null
    };

    protected override bool IsValid(Activity job) => job.ActionId switch
    {
        "cross" or "suggest" => World.Open,
        "scout" => !World.Open,
        _ => true
    };

    public void SetBridge(bool open) => UpdateWorld(World with { Open = open });
    protected override Actor Interpret(WorldEvent occurrence) => RpgStory.Observe(Actor, occurrence);

    // 원래 샘플처럼 게임이 직접 수치와 사건을 제공할 수도 있다.
    public NpcInput Observe(bool open, int trust, int fatigue, string? request, params Memory[] memories)
    {
        var revision = ObserveWorld(new(open, fatigue, trust, Array.AsReadOnly(memories.ToArray())),
            request, "bridge", "player");
        return Input(revision, request);
    }

    private NpcInput Input(long revision, string? request) => new(Actor.Id, revision, request,
        new Dictionary<string, int>
        {
            ["open"] = World.Open ? 1 : 0, ["trust"] = World.Trust!.Value, ["fatigue"] = World.Fatigue
        }.AsReadOnly(), World.Memories);

    public Decision Plan(string? request, bool? open = null)
    {
        var revision = ObserveWorld(new(open ?? World.Open, 20, null, []), request, "bridge", "player");
        return Evaluate(revision, Runner.State.Pending!);
    }

    protected override Decision Evaluate(long revision, Intent order) => World.Trust == null
        ? RpgStory.Choose(Actor, revision, order.RequestedId, World.Open, Runner)
        : new Decider().Decide(Input(revision, order.RequestedId), Runner.Filter(RpgRules.All, order.TargetId));
}
