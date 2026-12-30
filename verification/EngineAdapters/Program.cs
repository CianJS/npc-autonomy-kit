using System.Text.Json;
using Npc.Autonomy;
using Npc.Engine;

if (args is ["--crowd"])
{
    CrowdProbe.Run();
    return;
}

static void Check(bool condition, string why)
{
    if (!condition) throw new InvalidOperationException(why);
}

static void Reject(Action bad)
{
    try { bad(); }
    catch (Exception e) when (e is ArgumentException or InvalidDataException) { return; }
    throw new Exception("Accepted an invalid binding or save.");
}

static ActorSave RoundTrip(EngineAgent source) =>
    JsonSerializer.Deserialize<ActorSave>(JsonSerializer.Serialize(source.Capture()))!;

GameplayProbe.Run(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Games.txt")));
await DialogueProbe.Run();

var cases = new (string Game, string First, string Alternate, string Target)[]
{
    ("Cafe", "brew", "wash", "kettle"),
    ("Life", "deliver", "leave_note", "parcel"),
    ("Rhythm", "duet", "count_in", "stage"),
    ("Rpg", "treat", "fetch_aid", "patient"),
    ("Sports", "pass", "screen", "ball"),
    ("Strategy", "ferry", "cart", "cargo"),
    ("Survival", "filter", "boil", "water")
};

foreach (var (game, first, alt, target) in cases)
{
    // Nine prerequisite actions, with no other way to reach the last fact.
    ActorConfig Chain(int size = 9) => new()
    {
        Game = game, Id = "long-plan",
        Actions = Enumerable.Range(1, size).Select(i => new ActionConfig
        {
            Id = $"task{i}", Goal = $"p{size}", Requires = i == 1 ? [] : [$"p{i-1}"],
            Provides = [$"p{i}"], Cooldown = 0
        }).ToArray()
    };
    var limited = Chain();
    limited.MaxSteps = 8;
    using (var actor = new EngineAgent(limited))
        Check(actor.Step(0) && actor.Ticket == 0 && actor.LastPlanBlock == PlanBlock.BudgetExhausted, "silent depth cutoff");
    using (var actor = new EngineAgent(Chain()))
    {
        for (int i = 1; i <= 9; i++)
        {
            Check(actor.Step(i) && actor.ActionId == $"task{i}" && actor.LastPlanBlock == PlanBlock.None, "long plan");
            long token = actor.Ticket;
            Check(actor.Finish(token, true) && !actor.Finish(token, true) && actor.SetFact($"p{i}", true), "single effect");
        }
        Check(actor.Step(10) && actor.Ticket == 0 && actor.LastPlanBlock == PlanBlock.None, "finished plan");
    }
    var longer = Chain(17);
    using (var actor = new EngineAgent(longer))
        Check(actor.Step(0) && actor.Ticket == 0 && actor.LastPlanBlock == PlanBlock.BudgetExhausted, "default cutoff");
    longer.MaxSteps = 17;
    using (var actor = new EngineAgent(longer))
        Check(actor.Step(0) && actor.ActionId == "task1" && actor.LastPlanBlock == PlanBlock.None, "custom depth");
    var missing = Chain();
    missing.Actions[0].Requires = ["key"];
    using (var actor = new EngineAgent(missing))
    {
        Check(actor.Step(0) && actor.Ticket == 0 && actor.LastPlanBlock == PlanBlock.NoRoute, "missing fact");
        Check(actor.SetFact("key", true) && actor.Step(1) && actor.ActionId == "task1" &&
              actor.LastPlanBlock == PlanBlock.None, "replan after discovery");
    }
    var independent = Chain();
    for (int i = 0; i < 8; i++) independent.Actions[i].Requires = [];
    independent.Actions[8].Requires = Enumerable.Range(1,8).Select(i => $"p{i}").ToArray();
    independent.MaxStates = 9;
    using (var actor = new EngineAgent(independent))
        Check(actor.Step(0) && actor.ActionId == "task1", "independent prerequisites");
    independent.MaxStates = 8;
    using (var actor = new EngineAgent(independent))
        Check(actor.Step(0) && actor.LastPlanBlock == PlanBlock.BudgetExhausted, "state limit");
    Console.WriteLine($"ENGINE_DEPTH_PASS {game} done=9 withheld=0 diagnostic=true");

    ActorConfig Planned() => new()
    {
        Game = game, Id = "planner", FocusSearch = true,
        Actions = [
            new() { Id = first, Goal = "done", Consumes = [target], Provides = ["done"], NeedsConsent = true, Target = target },
            new() { Id = alt, Goal = "done", Requires = ["permission"], Provides = [target] },
            new() { Id = "detour", Goal = "done", Provides = ["done"], Cost = 4 }
        ]
    };
    using (var agent = new EngineAgent(Planned()))
    {
        Check(!agent.SetFact("typo", true) && agent.Step(0) && agent.ActionId == "detour", "missing permission");
        Check(agent.Cancel(agent.Ticket) && agent.SetFact("permission", true), "change permission");
        Check(agent.Step(1) && agent.ActionId == alt && agent.Finish(agent.Ticket, true), "cheaper preparation");
        var prepared = RoundTrip(agent);
        Check(prepared.Version == 2 && prepared.Facts![target] == 0, "prediction was applied to the game");
        Check(agent.SetFact(target, true) && agent.Step(2) && agent.ActionId == first, "next step");
        var approval = agent.Ticket;
        var saved = RoundTrip(agent);
        using var loaded = new EngineAgent(Planned(), save: saved);
        Check(loaded.Phase == ActorPhase.AwaitingConsent && !loaded.Consent(approval, true), "stale ticket");
        var current = loaded.Ticket;
        Check(loaded.SetFact(target, false) && loaded.Ticket == 0 && !loaded.Consent(current, true), "lost prerequisite");
        Check(loaded.Step(3) && loaded.ActionId == alt, "replan");
        Check(agent.Consent(approval, true) && agent.Finish(agent.Ticket, true) && agent.SetFact("done", true) &&
            agent.Step(3) && agent.Ticket == 0, "completed goal repeated");
        var changed = Planned();
        changed.Actions[1].Requires = [];
        Reject(() => new EngineAgent(changed, save: saved));
        saved.Facts![target] = 0;
        Reject(() => new EngineAgent(Planned(), save: saved));
        Console.WriteLine($"ENGINE_GOAL_PASS {game} path={alt}>{first} alternate=detour stale=0");
    }
    ActorConfig Profile(string id) => new()
    {
        Game = game, Id = id, Personality = "신중함",
        Actions = [
            new() { Id = first, Target = target, Partner = "민호", Priority = 5, Affinity = 20, NeedsConsent = true },
            new() { Id = alt, Priority = 15 }
        ]
    };
    using (var idle = new EngineAgent(Profile("offscreen")))
    {
        Check(idle.SetAvailable(first, false) && idle.SetAvailable(alt, false), "close");
        Check(idle.Step(0) && idle.Step(25) && idle.Ticket == 0 && idle.Tick == 25, "time stopped");
        Check(idle.SetAvailable(first, true) && idle.Step(26) && idle.ActionId == first, "wake");
        Check(idle.Consent(idle.Ticket, false) && idle.Step(27) && idle.Ticket == 0, "ignored refusal");
        Check(idle.AllowRetry(first) && idle.Step(28) && idle.ActionId == first, "retry did not wake");
    }
    var board = new WorkBoard();
    var config = Profile("누리");
    using var npc = new EngineAgent(config, board);
    config.Actions[0].Target = "changed";
    config.Actions[0].Priority = -90;
    Check(npc.Step(0) && npc.ActionId == first && npc.Phase == ActorPhase.AwaitingConsent, "personality");
    long asking = npc.Ticket;
    Check(!npc.Finish(asking, true) && npc.Step(0) && npc.Ticket == asking, "consent before effect");
    Check(board.OwnerOf(target) == "누리", "reservation missing");
    using var other = new EngineAgent(Profile("다미"), board);
    Check(other.Step(0) && other.ActionId == alt, "two NPCs got the same target");
    Check(other.Cancel(other.Ticket), "cancel");
    var waiting = RoundTrip(npc);
    Check(waiting.Version == 1 && waiting.Facts == null && waiting.Actions.All(a => a.Step == null), "legacy profile changed");
    Reject(() => new EngineAgent(Profile("누리"), board, waiting));
    Check(npc.Consent(asking, false) && !npc.Consent(asking, true) && board.OwnerOf(target) == null, "denial");
    Check(npc.SetAvailable(first, false) && npc.SetAvailable(first, true), "availability change");
    var declined = RoundTrip(npc);
    Check(npc.Step(1) && npc.ActionId == alt && !npc.Step(0), "declined or backwards tick");
    using var restored = new EngineAgent(Profile("누리"), board, declined);
    Check(restored.Step(1) && restored.ActionId == npc.ActionId && restored.Tick == npc.Tick, "decline on reload");
    Check(restored.Finish(restored.Ticket, true) && restored.AllowRetry(first) && !restored.AllowRetry(first), "explicit retry");
    Check(restored.Step(2) && restored.ActionId == first && !restored.Consent(asking, true), "stale consent");
    var fresh = restored.Ticket;
    Check(restored.Consent(fresh, true) && restored.Phase == ActorPhase.Running && !restored.Finish(fresh, true), "stale approval");
    var started = restored.Ticket;
    var busy = RoundTrip(restored);
    Check(restored.Finish(started, true, 80) && !restored.Finish(started, true, 80), "finish twice");
    Check(restored.Capture().Agent.Lessons?.Single().Level == 20 && board.OwnerOf(target) == null, "confirmed lesson");
    using var back = new EngineAgent(Profile("누리"), board, busy);
    Check(back.Phase == ActorPhase.Running && !back.Finish(started, true) && back.Finish(back.Ticket, true, 80), "resume");
    Check(back.Step(4) && restored.Step(4) && back.ActionId == first && restored.ActionId == alt, "restored claims");
    var stale = back.Ticket;
    Check(back.SetAvailable(first, false) && !back.Finish(stale, true) && board.OwnerOf(target) == null, "withdraw target");
    var moved = Profile("누리");
    moved.Actions[0].Partner = "다미";
    Reject(() => new EngineAgent(moved, board, busy));
    Reject(() => new EngineAgent(Profile("다미"), board, busy));
    Check(board.OwnerOf(target) == null, "invalid restore claimed a target");
    var broken = RoundTrip(npc);
    broken.Actions[0].Id = alt;
    Reject(() => new EngineAgent(Profile("누리"), board, broken));

    using var relation = new EngineAgent(Profile("지수"));
    Check(relation.Observe(1, "민호", -30) && !relation.Observe(1, "민호", 60), "duplicate observation");
    using var savedRelation = new EngineAgent(Profile("지수"), save: RoundTrip(relation));
    Check(savedRelation.Step(1) && savedRelation.ActionId == alt, "remembered partner");
    var lean = Profile("현");
    lean.Memories = [new() { Partner = "민호", TrustDelta = -30 }];
    using var seeded = new EngineAgent(lean);
    using var reloaded = new EngineAgent(lean, save: RoundTrip(seeded));
    Check(reloaded.LastEventId == 1 && !reloaded.Observe(1, "민호", 30) &&
        reloaded.Step(0) && reloaded.ActionId == alt, "initial memory applied once");
    lean.Memories = [];
    lean.Actions[0].Affinity = 0;
    using var cautious = new EngineAgent(lean);
    Check(cautious.Step(0) && cautious.ActionId == alt, "personality control");
    Console.WriteLine($"COMPONENT_PASS {game} preferred={first} blocked={alt} replay=true duplicates=0");
}

var hungry = new ActorConfig
{
    Id = "nuri", Need = "hunger", InitialNeed = 40, RisePerTick = 5,
    Actions = [new() { Id = "eat", Relief = 70 }, new() { Id = "tidy", Priority = 20 }]
};
using (var agent = new EngineAgent(hungry))
{
    Check(agent.Step(0) && agent.ActionId == "tidy" && agent.Finish(agent.Ticket, true), "low need");
    Check(agent.Step(2) && agent.ActionId == "eat" && agent.NeedLevel == 50, "need became urgent");
    Check(!agent.Finish(agent.Ticket, false, 50) && agent.Finish(agent.Ticket, false, -60), "failed action");
    Check(agent.NeedLevel == 50 && agent.Capture().Agent.Lessons?.Single().Level == -15, "failure taught success");
    Check(agent.Step(4) && agent.ActionId == "eat" && agent.Finish(agent.Ticket, true) && agent.NeedLevel == 0, "need relief");
    Check(!agent.SetPriority("missing", 0) && !agent.SetPriority("eat", 101), "invalid priority");
    Check(agent.SetPriority("eat", 50) && agent.Step(6) && agent.ActionId == "eat", "runtime change");
    agent.Dispose();
    Check(!agent.Step(7) && !agent.Finish(0, true), "disposed");
}
Reject(() => new EngineAgent(new ActorConfig { Actions = [new() { Id = "same" }, new() { Id = "same" }] }));
Console.WriteLine("COMPONENT_SUITE_PASS games=7 need=true learning=true partner=true");
