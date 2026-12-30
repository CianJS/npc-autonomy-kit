using Npc.Decision;
using Npc.Execution;

namespace Npc.Autonomy;

/// <summary>
/// 선택 사항. 모델의 제안을 따르게 할 게임만 INpcWorld 대신 구현한다. 두 함수 모두 지금의 세계를 읽기만 한다.
/// Allows와 Apply는 제안에서 나온 행동을 StrategyPrimitive.ActionId로 받는다.
/// </summary>
public interface IStrategyWorld : INpcWorld
{
    /// <summary>
    /// 지금 이 NPC가 goalId에 쓸 수 있는 기본 행동 전부. TryRequest에 넘긴 것과 같은 방법으로 새로 만든다.
    /// 제안을 받을 때와 단계를 시작, 승인, 재시도, 완료하기 직전에만 부른다.
    /// </summary>
    IReadOnlyList<StrategyPrimitive> Primitives(NpcAgent npc, string goalId);

    /// <summary>
    /// Options에 없는 기본 행동을 실제 행동으로 바꾼다. Id, TargetId, Goal.Id는 그대로 쓰고 평가 함수와 정책은 게임이 정한다.
    /// 허락하지 않으면 null이다. Options에 있는 행동은 여기로 오지 않고 원래 후보의 규칙과 정책을 따른다.
    /// </summary>
    Opportunity? Action(NpcAgent npc, StrategyPrimitive primitive);
}

public enum StrategyState
{
    Following,
    /// <summary>제안한 순서 그대로 끝났고, 단계마다 적은 결과와 목표를 세계에서 확인했다. 이것만 성공이다.</summary>
    Confirmed,
    /// <summary>목표를 이미 이뤘거나, 평소 계획이 다른 길을 찾았거나, 따르는 동안 세계가 바뀌어 남은 단계 일부가 필요 없어졌다.</summary>
    Superseded,
    /// <summary>아직 답이 없거나 순서를 받지 못한 요청.</summary>
    NotProposed,
    /// <summary>다른 NPC나 불러오기 전의 NPC가 물은 요청.</summary>
    WrongNpc,
    /// <summary>이미 한 번 확인한 요청.</summary>
    Used,
    /// <summary>다른 제안을 따르는 중이다. 끝난 뒤 다시 넘길 수 있다.</summary>
    Busy,
    /// <summary>목표가 사라졌거나 달라졌거나 그 욕구가 더는 급하지 않다.</summary>
    GoalChanged,
    /// <summary>
    /// 행동이나 물건이 사라졌거나, 조건·결과·비용이 달라졌거나, 평소 행동과 ID가 겹친다. StrategyMemory를 쓰면 함께할 상대나 장면이 달라졌을 때도 해당한다.
    /// </summary>
    Unavailable,
    /// <summary>지금 아는 사실에서는 그 순서대로 할 수 없거나, 목표에 이르지 않거나, 없어도 목표에 이르는 단계가 섞여 있다.</summary>
    Infeasible,
    /// <summary>평가 함수, 정책, Allows나 동의가 막았다.</summary>
    Vetoed,
    /// <summary>대상이나 함께 쓸 물건을 다른 주체가 맡고 있다.</summary>
    Reserved,
    /// <summary>하던 단계를 더 급한 일이 중단했다. 이어서 하지 않는다.</summary>
    Interrupted,
    /// <summary>단계가 최종 실패했다.</summary>
    Failed,
    /// <summary>단계는 끝났지만 적어 둔 결과가 세계에서 보이지 않는다.</summary>
    Unconfirmed,
    /// <summary>게임이 단계나 제안을 거뒀거나 기한이 지났다.</summary>
    Cancelled
}

/// <summary>
/// NpcDriver.Follow가 확인한 제안 하나. 다음 단계만 후보로 내놓고 고르기, 예약, 동의, 완료는 NpcAgent와 NpcDriver가 평소대로 한다.
/// 저장하지 않는다. 끝난 까닭은 State, 끝난 일의 사유는 Reason에 남는다.
/// </summary>
public sealed class StrategyRun
{
    private readonly NpcDriver _driver;
    private readonly NpcAgent _agent;
    private readonly IStrategyWorld _world;
    private readonly StrategyRequest _request;
    private readonly StrategyPath _path;
    // 지금 단계로 시작한 일의 명령 번호. 승인과 재시도를 거쳐도 같다.
    private long? _order;
    // 실행기에 거부를 돌려준 까닭. 그 호출이 끝난 뒤 제안을 끝낸다.
    private StrategyState? _refused;
    private bool _checked;
    // 장기 기억을 쓰지 않아도 동의를 다른 상대에게 넘기지 않도록 단계별 상대를 고정한다.
    private string?[]? _partners;
    // 기억에 남길 단계와 처음 확인한 장면.
    private int? _blamed;
    private StepPartner _blamedPartner;
    private string? _seal;
    // 행동의 잘못이 아니라 상대나 장면이 달라졌다.
    private bool _moved;
    private StrategyCause? _veto = StrategyCause.Forbidden;

    internal StrategyRun(NpcDriver driver, IStrategyWorld world, StrategyRequest request, IReadOnlyList<StrategyPrimitive> steps)
    {
        (_driver, _agent, _world, _request, Steps) = (driver, driver.Agent, world, request, steps);
        _path = new(request.Problem.Aim, steps);
        _partners = request.Recalled?.Steps.Select(s => s.Partner).ToArray();
    }

    private Aim Goal => _request.Problem.Aim;

    public string GoalId => _request.Problem.GoalId;
    public IReadOnlyList<StrategyPrimitive> Steps { get; }

    /// <summary>모델의 새 제안이 아니라 StrategyMemory에서 꺼낸 순서다.</summary>
    public bool FromMemory => _request.FromMemory;

    /// <summary>실제 결과까지 확인한 단계 수.</summary>
    public int Completed { get; private set; }

    public StrategyState State { get; private set; }

    /// <summary>단계로 하던 일이 도중에 끝났으면 그 일의 Deed.Reason.</summary>
    public string? Reason { get; private set; }

    public bool IsActive => State == StrategyState.Following && !_agent.Disposed;

    /// <summary>제안을 그만 따르고 하던 단계를 거둔다. INpcWorld 콜백 안에서는 부를 수 없다.</summary>
    public void Cancel() => _driver.Cancel(this);

    private StrategyPrimitive Next => Steps[Completed];
    private bool IsOrdinary(StrategyPrimitive step) => _request.Ordinary.ContainsKey(step.Id);
    private string NextId => IsOrdinary(Next) ? Next.Id : Next.ActionId;

    /// <summary>제안의 지금 단계로 하는 일. 플레이어의 명령으로 하는 같은 행동은 아니다.</summary>
    internal bool Owns(Activity job) => IsActive && job.Command == CommandResult.None && job.TargetId == Next.TargetId &&
        job.ActionId == NextId && (_order == null || _order == job.Order.Id);

    internal void Refuse(StrategyState state)
    {
        State = state;
        Remember();
    }

    internal void Begin() => _agent.Following = Next;
    internal void Renew() => _checked = false;

    /// <summary>평소 후보에 다음 단계 하나만 더한다. 이미 평소 후보이면 그 자리에서 표시만 한다.</summary>
    internal IReadOnlyList<Opportunity> Join(IReadOnlyList<Opportunity> options)
    {
        if (Ground(Next, options) is not { } next) return options;
        return IsOrdinary(Next) ? options.Select(o => o.Id == next.Id ? next : o).ToArray() : options.Append(next).ToArray();
    }

    /// <summary>
    /// 순서를 고치거나 다른 길을 찾지 않고, 남은 순서를 지금의 사실과 후보에 그대로 대 본다. 문제가 없으면 null이다.
    /// all이면 남은 행동 전부를 게임이 지금 내놓는 것과 비교하고 규칙도 묻는다. 기다리는 동안에는 다음 단계만 본다.
    /// </summary>
    private StrategyState? Check(bool all)
    {
        var options = _world.Options(_agent);
        var facts = Facts();
        if (!IsAim(AimOf(options))) return StrategyState.GoalChanged;
        if (NpcAgent.Holds(Goal.Done, facts)) return StrategyState.Superseded;
        if (_path.Judge(Completed, facts) is var flaw && flaw != PathFlaw.None)
        {
            _blamed = _path.Blamed;
            // 받을 때부터 군더더기가 있으면 잘못된 제안이고, 따르는 동안 생겼으면 세계가 먼저 바뀌어 필요 없어진 것이다.
            return flaw == PathFlaw.Dispensable && ReferenceEquals(_driver.Strategy, this) ? StrategyState.Superseded : StrategyState.Infeasible;
        }

        StrategyState Wrong(int at, StrategyState state)
        {
            _blamed = at;
            return state;
        }
        var offered = all ? _world.Primitives(_agent, GoalId) : null;
        var input = all ? _agent.Read(0, null, facts) : null;
        var partners = all && _partners == null ? new string?[Steps.Count] : null;
        for (int i = Completed; i < (all ? Steps.Count : Completed + 1); i++)
        {
            var step = Steps[i];
            if (offered != null && !Offers(offered, step) || Ground(step, options) is not { } option) return Wrong(i, StrategyState.Unavailable);
            // 실행 직전에 알려진 상대도 거절을 저장할 수 있는 신원이어야 한다.
            if (_request.Memory != null && option.Partner is { } who &&
                (string.IsNullOrWhiteSpace(who) || who.Length > StrategyProblem.MaxIdLength)) return Wrong(i, StrategyState.Unavailable);
            if (step.Partner != null && step.Partner != option.Partner ||
                _request.Ordinary.TryGetValue(step.Id, out var agreed) && agreed.Partner != option.Partner ||
                _partners != null && _partners[i] != option.Partner)
            {
                _moved = true;
                return StrategyState.Unavailable;
            }
            // 제안을 기다리는 사이의 거절과 실제 실행 때에야 알게 된 상대도 확인한다.
            if (_request.Memory?.Blocks(GoalId, step, option.Partner) == true)
            {
                _veto = null;
                return Wrong(i, StrategyState.Vetoed);
            }
            if (partners != null) partners[i] = option.Partner;
            if (input != null && option.Evaluate(input) is not { Status: Eligibility.Allowed })
            {
                _blamedPartner = new(true, option.Partner);
                return Wrong(i, StrategyState.Vetoed);
            }
            // 동의 없이 시작한 뒤 게임이 동의를 요구하게 됐다.
            if (i == Completed && option.Policy?.NeedsConsent == true &&
                _agent.Execution.Current is { Phase: not ActionPhase.AwaitingConsent, ConsentGranted: false } job && Owns(job)) return Wrong(i, StrategyState.Vetoed);
        }
        _partners ??= partners;
        return null;
    }

    /// <summary>첫 단계를 시작할 수 있는지 게임의 최종 허락까지 미리 묻는다. 기억에서 꺼낸 순서는 그사이 장면이 달라지지 않았는지도 본다.</summary>
    internal StrategyState? CheckStart()
    {
        _seal = _request.Recalled?.Seal;
        if (_request.Character is { } character && character != StrategyMemory.Character(_agent))
        {
            _moved = true;
            return StrategyState.Unavailable;
        }
        if (Check(all: true) is { } wrong) return wrong;
        if (_request.Memory is { } memory)
        {
            var scene = memory.Seal(_request.Problem, _request.Character!, Steps, _partners!, Facts());
            if (_seal != null && scene != _seal)
            {
                _moved = true;
                return StrategyState.Unavailable;
            }
            _seal = scene;
        }
        var first = Ground(Next, _world.Options(_agent))!;
        return _world.Allows(_agent, _agent.Attempt(first, first.Evaluate(_agent.Read(0, null, Facts())))) ? null : StrategyState.Vetoed;
    }

    /// <summary>
    /// 실행기가 이 단계를 시작, 승인, 재시도하기 직전. allowed는 게임의 답이다. 한 번의 창구 호출에서는 세계가 그대로이므로 전체 확인도 한 번만 한다.
    /// </summary>
    internal bool Admits(bool allowed, bool full)
    {
        var wrong = !allowed ? StrategyState.Vetoed : full && !_checked ? Check(all: true) : null;
        if (wrong != null) _refused = wrong;
        else _checked |= full;
        return wrong == null;
    }

    /// <summary>진행 중이거나 실패를 알릴 때는 현재 단계를 확인한다. 완료 직전에는 전체를 확인하고 예상 결과도 계산한다.</summary>
    internal bool Recheck(bool completing)
    {
        var wrong = Check(all: completing);
        if (wrong == null && completing && !_path.Predict(Completed, Facts())) wrong = StrategyState.Infeasible;
        if (wrong is not { } state) return true;
        End(state);
        return false;
    }

    /// <summary>게임이 효과를 낸 뒤. 예상이 아니라 다시 읽은 사실로만 다음 단계나 성공으로 넘어간다.</summary>
    internal void Confirm()
    {
        _order = null;
        _checked = false;
        if (_agent.Disposed)
        {
            End(StrategyState.Cancelled);
            return;
        }
        var facts = Facts();
        bool seen = _path.Shows(Next.Step, facts);
        if (seen) Completed++;
        if (!seen || Completed == Steps.Count && !NpcAgent.Holds(Goal.Done, facts)) End(StrategyState.Unconfirmed);
        else if (Completed == Steps.Count) End(StrategyState.Confirmed);
        else Begin();
    }

    /// <summary>Pursue가 고른 결과를 읽는다. 다음 단계가 막힌 까닭이 기다려서 풀릴 것이 아니면 끝낸다.</summary>
    internal void Observe(Pursuit pursuit)
    {
        if (!IsActive) return;
        var current = _agent.Execution.Current;
        if (_order is { } order)
        {
            // Pursue는 규칙이나 Allows가 막은 일만 거둔다.
            if (current?.Order.Id != order) End(Lost(StrategyState.Vetoed));
        }
        else if (current != null && Owns(current)) _order = current.Order.Id;
        else if (_refused is { } refused) End(refused);
        else if (pursuit.Plan is { } plan)
        {
            // 평소 계획이 같은 단계를 고르면 그대로 함께 간다.
            if (plan.Routes.TryGetValue(GoalId, out var route) && route[0] != NextId) End(StrategyState.Superseded);
            else if (plan.Decision.Trace.FirstOrDefault(t => t.Id == NextId)?.Evaluation is { Status: not Eligibility.Allowed } blocked &&
                blocked.Reason is not ("busy" or "suspended" or "cooldown" or "goal_pending"))
                End(Explain(blocked.Reason) ?? StrategyState.Vetoed);
        }
    }

    /// <summary>하던 단계가 게임의 취소, 기한 만료, 다른 명령 등으로 사라졌으면 끝낸다.</summary>
    internal void Sync()
    {
        if (IsActive && _order != null && _agent.Execution.Current?.Order.Id != _order) End(Lost(StrategyState.Cancelled));
    }

    internal void End(StrategyState state)
    {
        var order = _order;
        (State, _order) = (state, null);
        _agent.Following = null;
        Remember();
        // 확인이 끊긴 단계가 평소 일로 이어져 효과를 내지 못하게 함께 거둔다.
        if (order == null) return;
        if (_agent.Execution.Current?.Order.Id == order) _agent.TryCancel(_agent.CurrentToken, "strategy_ended");
        else if (_agent.Execution.Suspended?.Order.Id == order) _agent.TryCancel(_agent.SuspendedToken, "strategy_ended");
    }

    // 끝까지 확인한 순서만 배운다. 순서의 탓이면 잊고 까닭을 남긴다. 게임이 거뒀거나, 끼어든 일이 있거나, 남이 도운 것은 어느 쪽도 아니다.
    // 확인을 시작하지 않은 요청은 _seal이 없다.
    private void Remember()
    {
        if (_request.Memory is not { } memory) return;
        if (State == StrategyState.Confirmed) memory.Learn(GoalId, _seal!, Steps, _partners!);
        else if (_moved)
        {
            if (_seal != null) memory.Drop(_seal);
        }
        else if (Cause is { } cause)
        {
            int at = Math.Min(_blamed ?? Completed, Steps.Count - 1);
            var step = Steps[at];
            var partner = _partners != null ? new StepPartner(true, _partners[at])
                : step.Partner != null ? new StepPartner(true, step.Partner)
                : _request.Ordinary.TryGetValue(step.Id, out var known) ? new StepPartner(true, known.Partner) : _blamedPartner;
            memory.Fail(GoalId, _seal, step, partner, cause);
        }
    }

    private StrategyCause? Cause => State switch
    {
        StrategyState.Vetoed => _veto,
        StrategyState.Unavailable => StrategyCause.Unavailable,
        StrategyState.Infeasible => StrategyCause.Infeasible,
        StrategyState.Failed => StrategyCause.Failed,
        StrategyState.Unconfirmed => StrategyCause.Unconfirmed,
        _ => null
    };

    private StrategyState Lost(StrategyState otherwise)
    {
        if (_agent.Execution.Suspended?.Order.Id == _order) return StrategyState.Interrupted;
        var deed = _agent.LastDeed is { } last && last.OrderId == _order ? last : null;
        Reason = deed?.Reason;
        if (_refused is { } refused) return refused;
        if (deed == null) return otherwise;
        if (deed.Status == EndStatus.Failed) return StrategyState.Failed;
        if (Explain(deed.Reason) is { } known) return known;
        if (!deed.AwaitedConsent) return otherwise;
        _veto = ReferenceEquals(deed, _agent.Halted) ? null : StrategyCause.Refused;
        return StrategyState.Vetoed;
    }

    private static StrategyState? Explain(string reason) => reason switch
    {
        "not_next" or "goal_met" => StrategyState.Superseded,
        "need_quiet" => StrategyState.GoalChanged,
        "not_offered" => StrategyState.Unavailable,
        "invalid" => StrategyState.Vetoed,
        "reserved" => StrategyState.Reserved,
        "goal_expired" => StrategyState.Cancelled,
        _ => null
    };

    private IReadOnlyDictionary<string, int> Facts() => _world.Facts(_agent) ?? new Dictionary<string, int>();

    private Aim? AimOf(IReadOnlyList<Opportunity> options) => options.FirstOrDefault(o => o.Goal.Id == GoalId && o.Goal.Aim != null)?.Goal.Aim;

    private bool IsAim(Aim? aim) => aim != null && aim.Need == Goal.Need && aim.Done.SequenceEqual(Goal.Done);

    // 물을 때 평소 후보였던 행동은 끝까지 평소 후보로만 한다. 게임이 후보에서 뺀 행동을 다른 길로 되살리지 않는다.
    private Opportunity? Ground(StrategyPrimitive step, IReadOnlyList<Opportunity> options)
    {
        var known = options.FirstOrDefault(o => o.Id == step.Id || o.Id == step.ActionId);
        if (_request.Ordinary.TryGetValue(step.Id, out var agreed))
            return known != null && known.Id == step.Id && known.TargetId == step.TargetId && Keeps(agreed, known, step) ? known with { Proposed = true } : null;
        if (known != null || AimOf(options) is not { } aim || _world.Action(_agent, step) is not { } made || made.Id != step.Id ||
            made.TargetId != step.TargetId || made.Goal.Id != GoalId || made.Step != null && !Same(made.Step, step.Step)) return null;
        return made with { Id = step.ActionId, Goal = made.Goal with { Aim = aim }, Step = step.Step, Proposed = true };
    }

    // 이 목표의 단계였으면 같은 목표와 조건, 결과를 지킨 단계여야 하고, 처음부터 계획과 무관했으면 계속 그래야 한다.
    private bool Keeps(OrdinaryStep agreed, Opportunity known, StrategyPrimitive step) =>
        agreed.TargetId == known.TargetId && agreed.GoalId == known.Goal.Id && (agreed.Step == null
            ? known.Step == null && known.Goal.Aim == null
            : agreed.GoalId == GoalId && IsAim(known.Goal.Aim) && known.Step != null && Same(agreed.Step, step.Step) && Same(known.Step, step.Step));

    // 같은 신원이 정확히 하나 있고 물건, 조건, 결과, 비용이 물을 때와 같아야 한다. 이름표는 보지 않는다.
    private static bool Offers(IReadOnlyList<StrategyPrimitive> offered, StrategyPrimitive step)
    {
        var same = offered.Where(p => p.Id == step.Id && p.TargetId == step.TargetId).ToArray();
        return same.Length == 1 && same[0].Partner == step.Partner && same[0].Verb == step.Verb &&
            same[0].Objects.SequenceEqual(step.Objects) && Same(same[0].Step, step.Step);
    }

    private static bool Same(PlanStep a, PlanStep b) => a.Cost == b.Cost && a.Requires.SequenceEqual(b.Requires) && a.Effects.SequenceEqual(b.Effects);
}
