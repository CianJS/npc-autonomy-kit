using Npc.Decision;
using Npc.Execution;
using Npc.Persistence;

namespace Samples.Shared;

public sealed record GameState<T>(Actor Actor, T World) : INpcState where T : class
{
    string INpcState.Id => Actor?.Id ?? throw new InvalidDataException("Missing actor.");
    long INpcState.Tick => Actor.Journal.Tick;
}

/// <summary>샘플 두 게임이 공유하는 연결 코드. 명령과 콜백은 게임 스레드에서 순서대로 처리한다.</summary>
public abstract class NpcHost<T> where T : class
{
    public Actor Actor { get; private set; }
    public T World { get; private set; }
    public ActionRunner Runner { get; }
    public bool AwaitingConsent => Runner.State.Current?.Phase == ActionPhase.AwaitingConsent;
    protected abstract string Game { get; }
    protected abstract ActionPolicy? Policy(string action);
    protected virtual string? ResolveTarget(string action) => Runner.State.Pending?.TargetId;
    protected abstract bool IsValid(Activity job);
    protected abstract Actor Interpret(WorldEvent occurrence);
    protected abstract Decision Evaluate(long revision, Intent order);

    protected NpcHost(string id, T world)
    {
        Actor = new(id);
        World = world;
        Runner = new(id);
    }

    protected NpcHost(Checkpoint<GameState<T>> data)
    {
        Actor = data.State.Actor;
        World = data.State.World ?? throw new InvalidDataException("Missing world state.");
        Runner = new(data.Execution);
    }

    protected void CheckPolicies()
    {
        foreach (var job in new[] { Runner.State.Current, Runner.State.Suspended })
            if (job != null && Policy(job.ActionId) != job.Policy)
                throw new InvalidDataException("Unknown action or changed policy.");
        foreach (var item in Runner.State.Cooldowns)
            if (Policy(item.ActionId) is not { } rule || item.Remaining > rule.Cooldown)
                throw new InvalidDataException("Invalid cooldown.");
        if (Runner.State.Last is { } last && Policy(last.ActionId) == null)
            throw new InvalidDataException("Unknown previous action.");
    }

    public string Save() => Checkpoint<GameState<T>>.Save(Game, new(Actor, World), Runner);

    public void Receive(WorldEvent occurrence)
    {
        var changed = Interpret(occurrence);
        if (ReferenceEquals(changed, Actor)) return;
        if (changed.Journal.Tick == Runner.State.Tick) Runner.Invalidate();
        else Runner.AdvanceTo(changed.Journal.Tick);
        Actor = changed;
    }

    public void AdvanceTo(long tick)
    {
        var next = Actor.AdvanceTo(tick);
        Runner.AdvanceTo(tick);
        Actor = next;
    }

    protected void UpdateWorld(T world)
    {
        if (EqualityComparer<T>.Default.Equals(World, world)) return;
        Runner.Invalidate();
        World = world;
    }

    protected long ObserveWorld(T world, string? request, string target, string? requester)
    {
        var revision = Runner.Observe(request, target, requester);
        World = world;
        return revision;
    }

    public Decision Reevaluate() => Evaluate(Runner.Reissue(), Runner.State.Pending!);

    public bool TryStart(Decision decision) => decision.SelectedId is { } id && Policy(id) is { } policy
        && Runner.TryStart(decision, policy, IsValid, ResolveTarget);
    public bool TryApprove(Guid token) => Runner.TryApprove(token, IsValid);
    public bool TryComplete(Guid token) => Runner.TryComplete(token, IsValid);
    public bool TryResume(Guid token) => Runner.TryResume(token, IsValid);
    public bool TryRetry(Guid token) => Runner.TryRetry(token, IsValid);
    public bool TryPause(Guid token) => Runner.TryPause(token);
    public bool TryCancel(Guid token) => Runner.TryCancel(token);
    public bool TryFail(Guid token, string reason) => Runner.TryFail(token, reason);

    // 기존 독립 장면 종료용. 미승인 제안이나 진행 중인 작업은 취소로 남긴다.
    public void Finish()
    {
        var token = Runner.CurrentToken;
        if (!TryComplete(token) && !TryCancel(token)) Runner.Invalidate();
    }
}
