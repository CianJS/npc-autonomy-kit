using Npc.Decision;
using Npc.Execution;

namespace Npc.Autonomy;

/// <summary>
/// 게임이 구현하는 연결 창구. 한 세계의 NPC가 함께 쓸 수 있다. Apply만 세계를 바꾸고 나머지는 읽기만 한다.
/// 나머지는 아직 시작하지 않은 일에도, 한 번에 여러 번도 불린다.
/// </summary>
public interface INpcWorld
{
    /// <summary>이 NPC가 지금 고려할 행동. 하던 일은 끝날 때까지 목록에 남긴다.</summary>
    IReadOnlyList<Opportunity> Options(NpcAgent npc);

    /// <summary>이 NPC가 아는 사실. 여러 단계 계획을 쓰지 않으면 null이어도 된다.</summary>
    IReadOnlyDictionary<string, int>? Facts(NpcAgent npc);

    /// <summary>npc가 이 일을 해도 되는지의 최종 답. 시작할 때와 효과를 내기 직전에도 묻는다.</summary>
    bool Allows(NpcAgent npc, Activity job);

    /// <summary>
    /// 실제로 끝난 일 하나의 효과. Completed와 최종 Failed에 한 번씩만 불린다. 취소되거나 거부된 일에는 불리지 않는다.
    /// 얼마나 잘됐는지를 -100~100으로 돌려주면 ActionPolicy.Teaches의 상황에서 배운다. 0이면 배우지 않는다.
    /// </summary>
    int Apply(NpcAgent npc, Deed deed);
}

/// <summary>Helper에게 Action을 TargetId에서 해 달라고 하는 부탁. 후보의 TargetId는 Helper.Id다. Helper의 후보와 허락도 같은 INpcWorld에 묻는다.</summary>
public sealed record Errand(NpcAgent Helper, string Action, string? TargetId);

/// <summary>
/// NpcAgent 하나를 세계에 연결한다. 시간 진행, 완료, 효과, 학습, 재시도, 다음 일의 순서를 지킨다.
/// 상태는 모두 Agent에 있으므로 Agent만 저장하고, 복원한 뒤 새로 만든다. 게임 스레드에서 부른다.
/// </summary>
public sealed class NpcDriver
{
    private readonly INpcWorld _world;
    private readonly bool _finishOnTime;
    private readonly Func<Activity, bool> _allows;
    private bool _running;

    public NpcAgent Agent { get; }

    /// <summary>가장 최근에 전하려 한 부탁의 답. 저장하지 않는다.</summary>
    public Handoff? LastAnswer { get; private set; }

    /// <param name="finishOnTime">false이면 Step이 일을 끝내지 않는다. 애니메이션이나 도착 콜백에서 TryFinish를 부른다.</param>
    public NpcDriver(NpcAgent agent, INpcWorld world, bool finishOnTime = true)
    {
        ArgumentNullException.ThrowIfNull(agent);
        ArgumentNullException.ThrowIfNull(world);
        (Agent, _world, _finishOnTime) = (agent, world, finishOnTime);
        _allows = job => world.Allows(agent, job);
    }

    /// <summary>
    /// 게임의 절대 시각까지 진행하고 끝난 일의 효과를 낸 뒤 다음 일을 고른다. 같은 시각에 다시 불러도 효과는 한 번이다.
    /// 여러 NPC가 있으면 모두의 Agent.AdvanceTo(tick)를 먼저 부른다. 콜백을 쓰는 게임은 호출할 때마다 Agent.CurrentToken을 새로 읽는다.
    /// </summary>
    public Pursuit Step(long tick) => Run(() =>
    {
        Agent.AdvanceTo(tick);
        if (_finishOnTime) Finish(Agent.CurrentToken);
        // 자기 효과로 세계를 떠난 NPC는 더 고르지 않는다.
        if (Agent.Disposed) return new Pursuit(PursuitStep.Idle, null);
        // 다른 주체가 맡은 대상은 기다리지 않고 다른 일을 찾는다. 목록에서 사라진 일은 다시 시작하지 않는다.
        if (Agent.Execution.Current is { Phase: ActionPhase.RetryWait, RetryIn: 0 } retry && Offered(retry) != null)
            Agent.TryRetry(Agent.CurrentToken, _allows, cancelIfReserved: true);
        return Agent.Pursue(Options(), _allows, _world.Facts(Agent));
    });

    /// <summary>시작할 때 읽어 둔 토큰의 동작이 실제로 끝났다. 늦거나 중복된 호출, 거부된 일은 false이고 효과가 없다.</summary>
    public bool TryFinish(Guid token) => Run(() => Finish(token));

    /// <summary>
    /// 하던 일이 실패했다. 재시도가 남아 있으면 Step이 다시 시작하고, 없으면 Failed로 Apply를 부른다.
    /// 그사이 게임이 거두거나 금지한 일은 실패가 아니라 취소로 끝나며 false이고 효과도 재시도도 없다.
    /// </summary>
    public bool TryFail(Guid token, string reason) => Run(() =>
    {
        if (token == Guid.Empty || token != Agent.CurrentToken ||
            Agent.Execution.Current is not { Phase: ActionPhase.Running } job || Offered(job) == null) return false;
        if (!_allows(job))
        {
            Agent.TryCancel(token, "invalid");
            return false;
        }
        if (!Agent.TryFail(token, reason)) return false;
        if (Agent.Execution.Current == null) Settle();
        return true;
    });

    /// <summary>플레이어가 동의했다. 거절은 Agent.TryCancel로 전한다.</summary>
    public bool TryApprove(Guid token) => Run(() => Agent.TryApprove(token, _allows));

    private bool Finish(Guid token)
    {
        if (token == Guid.Empty || token != Agent.CurrentToken ||
            Agent.Execution.Current is not { Phase: ActionPhase.Running, Remaining: 0 } job) return false;
        if (Offered(job) is not { } option) return false;
        if (!(option.Asks is { } errand ? Deliver(token, job, errand) : Agent.TryComplete(token, _allows))) return false;
        Settle();
        return true;
    }

    // 목록에서 사라진 현재 일은 부탁이었는지도 알 수 없으므로 효과 없이 취소하고 null을 돌려준다.
    private Opportunity? Offered(Activity job)
    {
        var option = Options().FirstOrDefault(o => o.Id == job.ActionId && o.TargetId == job.TargetId);
        if (option == null) Agent.TryCancel(Agent.CurrentToken, "not_offered");
        return option;
    }

    private bool Deliver(Guid token, Activity job, Errand errand)
    {
        var helper = errand.Helper;
        // 상대의 시계가 뒤처져 있으면 이번 틱이 맡은 일의 시간으로 잘못 계산된다.
        if (!helper.Disposed && helper.Tick < Agent.Tick) helper.AdvanceTo(Agent.Tick);
        LastAnswer = Agent.Ask(token, job.ActionId, helper, helper.Disposed ? Array.Empty<Opportunity>() : _world.Options(helper),
            errand.Action, errand.TargetId, a => _world.Allows(ReferenceEquals(a, job) ? Agent : helper, a),
            helper.Disposed ? null : _world.Facts(helper));
        if (LastAnswer.Status == HandoffStatus.Rejected) Agent.TryCancel(token, "invalid");
        return LastAnswer.Delivered;
    }

    // 완료나 실패가 확정된 뒤에만 부른다. Apply가 예외를 내도 그 일은 이미 끝났으므로 효과가 되풀이되지 않는다.
    private void Settle()
    {
        var deed = Agent.LastDeed!;
        int result = _world.Apply(Agent, deed);
        if (result != 0 && !Agent.Disposed) Agent.LearnFrom(deed, result);
    }

    private IReadOnlyList<Opportunity> Options()
    {
        var options = _world.Options(Agent);
        foreach (var option in options)
            if (option.Asks is { } errand && (errand.Helper.Id != option.TargetId || !Agent.CanAsk(errand.Helper)))
                throw new ArgumentException($"'{option.Id}' must target its helper, another NPC on the same board.");
        return options;
    }

    private T Run<T>(Func<T> body)
    {
        if (_running) throw new InvalidOperationException("The driver was called from its own world callback.");
        _running = true;
        try { return body(); }
        finally { _running = false; }
    }
}

public sealed partial class NpcAgent
{
    internal bool Disposed => _disposed;
    internal bool CanAsk(NpcAgent helper) => helper.Id != Id && ReferenceEquals(_board, helper._board);
}
