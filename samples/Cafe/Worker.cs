using System.Text.Json.Nodes;
using Npc.Decision;
using Npc.Execution;
using Npc.Persistence;
using Samples.Shared;

namespace Samples.Cafe;

public sealed record ShiftState(bool Customer, int Duty, int Fatigue, string? Colleague, string CustomerId = "customer");

public sealed class Worker : NpcHost<ShiftState>
{
    private const string Key = "cafe";
    protected override string Game => Key;
    public string? TaskInProgress => Runner.State.Current?.ActionId;
    public bool RequestedHelp => TaskInProgress == "handoff" && AwaitingConsent;

    public Worker(string id, int duty) : base(id, new(false, duty, 0, null)) { }
    private Worker(Checkpoint<GameState<ShiftState>> data) : base(data)
    {
        CheckPolicies();
        if (string.IsNullOrWhiteSpace(World.CustomerId) || World.Duty is < 0 or > 100 || World.Fatigue is < 0 or > 100
            || World.Colleague != null && string.IsNullOrWhiteSpace(World.Colleague)
            || Runner.State.Pending is { } pending
                && pending.TargetId != (World.Colleague ?? OrderTarget(pending.RequestedId, World.CustomerId))
            || Actor.Journal.History.Any(x => x.Resolution != null))
            throw new InvalidDataException("Invalid shift state.");
        foreach (var job in new[] { Runner.State.Current, Runner.State.Suspended })
            if (job != null && (job.TargetId == null
                || job.ActionId == "help" && job.TargetId != job.Order.TargetId
                || job.ActionId is "serve" or "handoff" && job.Order.RequesterId != null && job.TargetId != job.Order.TargetId
                || job.ActionId is "rest" or "tidy" && job.TargetId != Actor.Id))
                throw new InvalidDataException("Invalid shift target.");
    }

    public static Worker Load(string json)
    {
        try { return new(Checkpoint<GameState<ShiftState>>.Load(Key, json)); }
        catch (InvalidDataException) when (Upgrade05(json) is { } upgraded)
        {
            return new(Checkpoint<GameState<ShiftState>>.Load(Key, upgraded));
        }
    }

    private static bool SelfCare(string? action) => action is "rest" or "tidy";

    // 휴식·정리 명령은 처음부터 직원 본인을 대상으로 기록한다.
    private string OrderTarget(string? request, string customerId) => SelfCare(request) ? Actor.Id : customerId;

    // 0.5 카페는 휴식·정리 명령의 대상을 손님 주문으로 저장했다. 본인이 수행 중인 경우만 본인 대상으로 옮긴다.
    private static string? Upgrade05(string json)
    {
        if (JsonNode.Parse(json)?["Execution"] is not JsonObject execution || Text(execution["NpcId"]) is not { } self)
            return null;
        bool changed = false;
        void Normalize(JsonNode? node)
        {
            if (node is not JsonObject intent || !SelfCare(Text(intent["RequestedId"])) ||
                Text(intent["RequesterId"]) != "manager" || Text(intent["TargetId"]) is not { } target || target == self)
                return;
            intent["TargetId"] = self;
            changed = true;
        }
        // 미처리 요청은 세계가 바뀌면 무효화되므로 현재 주문으로 기록된 구버전 요청만 변환한다.
        if (execution["Pending"] is JsonObject pending &&
            Text(pending["TargetId"]) == Text(execution.Root["State"]?["World"]?["CustomerId"]))
            Normalize(pending);
        foreach (var key in new[] { "Current", "Suspended" })
            if (execution[key] is JsonObject job && job["Order"] is JsonObject order && SelfCare(Text(job["ActionId"]))
                && Text(job["ActionId"]) == Text(order["RequestedId"]) && Text(job["TargetId"]) == self)
                Normalize(order);
        return changed ? execution.Root.ToJsonString() : null;
    }

    private static string? Text(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue(out string? text) ? text : null;

    protected override ActionPolicy? Policy(string action) => action switch
    {
        "handoff" => new(Cooldown: 3, NeedsConsent: true),
        "help" => new(Duration: 1, Cooldown: 4, MaxRetries: 1, RetryDelay: 2),
        "serve" => new(Duration: 2, MaxRetries: 2),
        "rest" or "tidy" => new(Duration: 1),
        _ => null
    };

    internal static string? TargetFor(string action, string id, string customerId, string? colleague) =>
        action switch { "help" => colleague, "serve" or "handoff" => customerId, _ => id };

    protected override string? ResolveTarget(string action) =>
        TargetFor(action, Actor.Id, World.CustomerId, World.Colleague);

    protected override bool IsValid(Activity job) => job.ActionId switch
    {
        "serve" or "handoff" => World.Customer && job.TargetId == World.CustomerId,
        "help" => World.Colleague != null && job.TargetId == World.Colleague,
        _ => true
    };

    public void SetCustomer(bool present, string? customerId = null)
    {
        if (customerId != null) ArgumentException.ThrowIfNullOrWhiteSpace(customerId);
        UpdateWorld(World with { Customer = present, CustomerId = customerId ?? World.CustomerId });
    }
    public void SetColleague(string? id) => UpdateWorld(World with { Colleague = id });
    protected override Actor Interpret(WorldEvent occurrence) => CafeStory.Observe(Actor, occurrence);

    public NpcInput Observe(bool customer, int fatigue, string? request, string? customerId = null)
    {
        var id = customerId ?? World.CustomerId;
        var revision = ObserveWorld(new(customer, World.Duty, fatigue, null, id), request, OrderTarget(request, id), "manager");
        return Input(revision, request);
    }

    private NpcInput Input(long revision, string? request) => new(Actor.Id, revision, request,
        new Dictionary<string, int>
        {
            ["customer"] = World.Customer ? 1 : 0, ["duty"] = World.Duty, ["fatigue"] = World.Fatigue
        }.AsReadOnly(), []);

    public Decision PlanHelp(string colleague, int fatigue = 70, bool customer = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(colleague);
        var revision = ObserveWorld(new(customer, World.Duty, fatigue, colleague, World.CustomerId), null, colleague, null);
        return Evaluate(revision, Runner.State.Pending!);
    }

    public Decision Plan(bool customer, int fatigue, string? request, string? customerId = null)
    {
        var input = Observe(customer, fatigue, request, customerId);
        return new Decider().Decide(input, Runner.FilterByTarget(CafeRules.All, ResolveTarget));
    }

    protected override Decision Evaluate(long revision, Intent order) => World.Colleague is { } colleague
        ? CafeStory.Choose(Actor, revision, colleague, World.Fatigue, Runner, World.Duty, World.Customer, World.CustomerId)
        : new Decider().Decide(Input(revision, order.RequestedId), Runner.FilterByTarget(CafeRules.All, ResolveTarget));
}
