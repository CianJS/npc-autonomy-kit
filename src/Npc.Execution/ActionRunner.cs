using Npc.Decision;

namespace Npc.Execution;

/// <summary>게임 스레드에서만 사용한다. 콜백은 게임의 현재 상태를 읽기만 한다.</summary>
public sealed class ActionRunner
{
    // 기존 판단기의 long Revision 계약을 유지한다. 저장한 논리 버전과 실행용 번호는 다르다.
    private static long _nextRevision = BitConverter.ToInt64(Guid.NewGuid().ToByteArray(), 0) & (long.MaxValue / 2);
    private long _revision;
    public Guid Generation { get; } = Guid.NewGuid();
    public Guid CurrentToken { get; private set; }
    public Guid SuspendedToken { get; private set; }
    public ExecutionState State { get; private set; }

    /// <summary>이 실행기가 가장 최근에 끝낸 일. State.Last와 같은 종료이며 저장하지 않으므로 복원 직후에는 없다.</summary>
    public Deed? LastDeed { get; private set; }

    public ActionRunner(string npcId, long tick = 0)
        : this(new ExecutionState(npcId, tick, 0, null, null, null, [], null)) { }

    public ActionRunner(ExecutionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        state.Validate();
#if NETSTANDARD2_1
        state = state with { Cooldowns = Array.AsReadOnly(state.Cooldowns.ToArray()) };
#endif
        State = state;
        // 복원 전의 명령 결과와 지연 콜백은 재사용할 수 없다.
        if (state.Current != null) CurrentToken = Guid.NewGuid();
        if (state.Suspended != null) SuspendedToken = Guid.NewGuid();
    }

    public long Observe(string? request, string? targetId = null, string? requesterId = null)
    {
        var order = new Intent(checked(State.Version + 1), request, targetId, requesterId);
        Set(State with { Pending = order }, retainOrder: true);
        return Reissue();
    }

    /// <summary>저장 직전의 미처리 요청을 같은 명령 ID로 다시 평가한다.</summary>
    public long Reissue()
    {
        if (State.Pending == null) throw new InvalidOperationException("No pending observation.");
        return _revision = Interlocked.Increment(ref _nextRevision);
    }

    public void Invalidate() => Set(State);

    public bool Available(string actionId, string? targetId) =>
        State.Current == null && !Matches(State.Suspended, actionId, targetId) && !Cooling(State, actionId, targetId);

    private static bool Cooling(ExecutionState state, string actionId, string? targetId)
    {
        foreach (var c in state.Cooldowns)
            if (c.ActionId == actionId && c.TargetId == targetId) return true;
        return false;
    }

    /// <summary>쿨다운에 걸린 후보를 점수 비교 전에 제외하여 차선 행동을 선택한다.</summary>
    public IReadOnlyList<IActionRule> Filter(IReadOnlyList<IActionRule> rules, string? targetId) =>
        FilterByTarget(rules, _ => targetId);

    public IReadOnlyList<IActionRule> FilterByTarget(IReadOnlyList<IActionRule> rules, Func<string, string?> target)
    {
        var state = State;
        if (state.Current == null && state.Suspended == null && !state.Cooldowns.Any()) return rules;
        return rules.Select(rule =>
        {
            string? targetId = target(rule.Id);
            string? reason = state.Current != null ? "busy"
                : Matches(state.Suspended, rule.Id, targetId) ? "suspended"
                : Cooling(state, rule.Id, targetId) ? "cooldown" : null;
            return reason == null ? rule : new ActionRule(rule.Id, _ => Evaluation.Block(reason));
        }).ToArray();
    }

    public bool TryStart(Npc.Decision.Decision decision, ActionPolicy policy, Func<Activity, bool> valid,
        Func<string, string?>? target = null) => TryStart(decision, policy, valid, target, null);

    public bool TryStart(Npc.Decision.Decision decision, ActionPolicy policy, Func<Activity, bool> valid,
        Func<string, string?>? target, long? goalUntil) => TryStart(decision, policy, valid, target, goalUntil, null);

    public bool TryStart(Npc.Decision.Decision decision, ActionPolicy policy, Func<Activity, bool> valid,
        Func<string, string?>? target, long? goalUntil, long? causeEventId)
    {
        ArgumentNullException.ThrowIfNull(decision);
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(valid);
        if (_revision == 0 || decision.Revision != _revision || decision.NpcId != State.NpcId
            || State.Pending is not { } order || decision.SelectedId is not { } action)
            return false;

        Trace? chosen = null, requested = null;
        for (int i = 0; i < decision.Trace.Count; i++)
        {
            var row = decision.Trace[i];
            if (row.Id == action)
            {
                if (chosen != null || row.Evaluation.Status != Eligibility.Allowed) return false;
                chosen = row;
            }
            if (row.Id == order.RequestedId) requested ??= row;
        }
        if (chosen == null) return false;
        string? targetId = target == null ? order.TargetId : target(action);
        if (goalUntil <= State.Tick || !Available(action, targetId)) return false;
        var expected = requested?.Evaluation.Status switch
        {
            Eligibility.Allowed => CommandResult.Accepted,
            Eligibility.Refused => CommandResult.Refused,
            _ => order.RequestedId == null ? CommandResult.None : CommandResult.Unavailable
        };
        if (decision.Command != expected || expected == CommandResult.Accepted && action != order.RequestedId)
            return false;
        var evidence = requested?.Evaluation.EvidenceId ?? chosen.Evaluation.EvidenceId;
        var job = new Activity(order, action, targetId, decision.Command, decision.Reason, policy,
            policy.NeedsConsent ? ActionPhase.AwaitingConsent : ActionPhase.Running, policy.Duration, 0, 0, null, false, evidence)
            { GoalUntil = goalUntil, CauseEventId = causeEventId };
        if (State.TargetMoved(job)) return false;
        if (!valid(job))
        {
            Invalidate();
            return false;
        }
        Set(State with { Current = job });
        CurrentToken = Guid.NewGuid();
        return true;
    }

    public bool TryApprove(Guid token, Func<Activity, bool> valid)
    {
        if (!Is(token, ActionPhase.AwaitingConsent)) return false;
        return Activate(State.Current! with { Phase = ActionPhase.Running, ConsentGranted = true }, valid);
    }

    public bool TryPause(Guid token)
    {
        if (!Is(token, ActionPhase.Running) || State.Suspended != null) return false;
        Set(State with { Suspended = State.Current, Current = null });
        SuspendedToken = Guid.NewGuid();
        CurrentToken = Guid.Empty;
        return true;
    }

    public bool TryResume(Guid token, Func<Activity, bool> valid)
    {
        if (token != SuspendedToken || State.Suspended is not { } paused || State.Current != null) return false;
        if (!valid(paused)) return Reject(paused, suspended: true);
        Set(State with { Current = paused, Suspended = null });
        SuspendedToken = Guid.Empty;
        CurrentToken = Guid.NewGuid();
        return true;
    }

    public bool TryFail(Guid token, string reason)
    {
        if (!Is(token, ActionPhase.Running)) return false;
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        var job = State.Current!;
        if (job.Retries >= job.Policy.MaxRetries)
            End(job, EndStatus.Failed, reason);
        else
        {
            Set(State with { Current = job with { Phase = ActionPhase.RetryWait,
                Remaining = job.Policy.Duration, RetryIn = job.Policy.RetryDelay, LastFailure = reason } });
            CurrentToken = Guid.NewGuid();
        }
        return true;
    }

    public bool TryRetry(Guid token, Func<Activity, bool> valid)
    {
        if (!Is(token, ActionPhase.RetryWait) || State.Current!.RetryIn > 0) return false;
        var job = State.Current;
        return Activate(job with { Phase = ActionPhase.Running, Retries = job.Retries + 1 }, valid);
    }

    /// <summary>true를 반환한 한 번만 게임 세계에 완료 효과를 적용한다.</summary>
    public bool TryComplete(Guid token, Func<Activity, bool> valid)
    {
        if (!Is(token, ActionPhase.Running) || State.Current!.Remaining != 0) return false;
        var job = State.Current;
        if (!valid(job)) return Reject(job);
        End(job, EndStatus.Completed, "completed");
        return true;
    }

    public bool TryCancel(Guid token, string reason = "cancelled")
    {
        if (token == Guid.Empty) return false;
        if (token == CurrentToken && State.Current != null) End(State.Current, EndStatus.Cancelled, reason);
        else if (token == SuspendedToken && State.Suspended != null)
            End(State.Suspended, EndStatus.Cancelled, reason, suspended: true);
        else return false;
        return true;
    }

    // PromiseBook이 양쪽이 동의한 약속을 어긴 것으로 끝낼 때만 쓴다. 게임에는 공개하지 않는다. 하던 일과 토큰, Last, LastDeed는 그대로다.
    internal Deed Forfeit(string actionId, string? targetId, string requesterId, string reason)
    {
        Invalidate();
        var job = new Activity(new(State.Version, actionId, targetId, requesterId), actionId, targetId, CommandResult.Accepted, reason,
            new ActionPolicy(), ActionPhase.Running, 0, 0, 0, null, false, null);
        return new(State.NpcId, job, new(State.Version, actionId, EndStatus.Cancelled, reason, State.Tick), State.Version);
    }

    public void AdvanceTo(long tick)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(tick, State.Tick);
        long delta = tick - State.Tick;
        if (delta == 0) return;
        var current = State.Current;
        current = current?.Phase switch
        {
            ActionPhase.Running => current with { Remaining = Math.Max(0, current.Remaining - delta) },
            ActionPhase.RetryWait => current with { RetryIn = Math.Max(0, current.RetryIn - delta) },
            _ => current
        };
        var next = State with
        {
            Tick = tick, Current = current,
            Cooldowns = !State.Cooldowns.Any() ? State.Cooldowns : [.. State.Cooldowns.Where(c => c.Remaining > delta)
                .Select(c => c with { Remaining = c.Remaining - delta })]
        };
        // 시간 점프도 순차 실행과 같은 시간순으로 쿨다운을 기록한다.
        if (next.Suspended?.GoalUntil is long first && first <= tick && first < current?.GoalUntil)
            next = Finish(next, next.Suspended, EndStatus.Cancelled, "goal_expired", first, true);
        if (current?.GoalUntil is long end && end <= tick)
            next = Finish(next, current, EndStatus.Cancelled, "goal_expired", end, false);
        if (next.Suspended?.GoalUntil is long pausedEnd && pausedEnd <= tick)
            next = Finish(next, next.Suspended, EndStatus.Cancelled, "goal_expired", pausedEnd, true);
        Set(next);
        if (next.Current == null) CurrentToken = Guid.Empty;
        if (next.Suspended == null) SuspendedToken = Guid.Empty;
    }

    private bool Is(Guid token, ActionPhase phase) =>
        token != Guid.Empty && token == CurrentToken && State.Current?.Phase == phase;

    private static bool Matches(Activity? job, string id, string? target) =>
        job != null && job.ActionId == id && job.TargetId == target;

    private bool Activate(Activity job, Func<Activity, bool> valid)
    {
        if (!valid(job)) return Reject(job);
        Set(State with { Current = job });
        CurrentToken = Guid.NewGuid();
        return true;
    }

    private bool Reject(Activity job, bool suspended = false)
    {
        End(job, EndStatus.Failed, "target_unavailable", suspended);
        return false;
    }

    private void End(Activity job, EndStatus status, string reason, bool suspended = false)
    {
        Set(Finish(State, job, status, reason, State.Tick, suspended));
        if (suspended) SuspendedToken = Guid.Empty;
        else CurrentToken = Guid.Empty;
    }

    private ExecutionState Finish(ExecutionState state, Activity job, EndStatus status,
        string reason, long endedAt, bool suspended)
    {
        // 여러 기한을 건너뛰어도 각 취소 시점부터 쿨다운을 재고 가장 늦은 결과를 보존한다.
        var cooldowns = state.Cooldowns;
        var remaining = job.Policy.Cooldown - (state.Tick - endedAt);
        if (remaining > 0)
#if NETSTANDARD2_1
            cooldowns = [.. cooldowns, new Cooldown(job.ActionId, job.TargetId, remaining)];
#else
            cooldowns = cooldowns.Add(new(job.ActionId, job.TargetId, remaining));
#endif
        var last = state.Last?.Tick > endedAt ? state.Last : new Outcome(job.Order.Id, job.ActionId, status, reason, endedAt);
        // 이어지는 Set이 버전을 하나 올리므로 종료마다 번호가 다르다.
        if (last != state.Last) LastDeed = new(state.NpcId, job, last, checked(state.Version + 1));
        return state with { Current = suspended ? state.Current : null, Suspended = suspended ? null : state.Suspended,
            Cooldowns = cooldowns, Last = last };
    }

    private void Set(ExecutionState next, bool retainOrder = false)
    {
        next = next with { Version = checked(State.Version + 1), Pending = retainOrder ? next.Pending : null };
        next.Validate();
        State = next;
        _revision = 0;
    }
}
