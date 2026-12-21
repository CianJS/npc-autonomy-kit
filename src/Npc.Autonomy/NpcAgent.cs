using Npc.Decision;
using Npc.Emotion;
using Npc.Execution;
using Npc.Memory;
using Npc.Relationship;

namespace Npc.Autonomy;

/// <summary>한 NPC의 판단·실행 창구. 게임 스레드에서 호출하고, 평가·검증 콜백은 세계를 읽기만 한다.</summary>
public sealed partial class NpcAgent : IDisposable
{
    private static readonly Decider Decider = new();
    private static readonly IReadOnlyDictionary<string, int> EmptyFacts =
        new System.Collections.ObjectModel.ReadOnlyDictionary<string, int>(new Dictionary<string, int>());
    private static readonly ActionPolicy DefaultPolicy = new();
    private const string Positive = "npc.feedback.positive";
    private const string Negative = "npc.feedback.negative";
    internal static bool IsFeedback(Experience e) => e.Kind is Positive or Negative;
    private readonly ActionRunner _runner;
    private readonly WorkBoard? _board;
    private IDisposable? _claim;
    private bool _disposed;
    private Plan? _last;

    public NpcAgent(string id, long tick = 0, WorkBoard? board = null,
        IReadOnlyDictionary<string, int>? preferences = null)
    {
        Preferences = CopyPreferences(preferences);
        _runner = new ActionRunner(id, tick);
#if NETSTANDARD2_1
        Journal = new MemoryJournal(64, tick: tick, history: Array.Empty<Entry>());
        Trust = new TrustMap(50, new Dictionary<string, Trust>());
        Emotions = new EmotionState(tick, 0, Array.Empty<Feeling>());
#else
        Journal = new MemoryJournal().AdvanceTo(tick);
        Trust = new TrustMap();
        Emotions = new EmotionState().AdvanceTo(tick);
#endif
        _board = board;
    }

    private NpcAgent(AgentSnapshot data, WorkBoard? board)
    {
        Preferences = CopyPreferences(data.Preferences);
        LastSpokeAt = data.LastSpokeAt;
        if (data.Recollections is { Count: > 0 } saved)
            Recollections = InheritResolutions(CopyMemories(saved), data.Journal);
        _runner = new ActionRunner(data.Execution);
        _board = board;
        Journal = data.Journal;
        Trust = data.Trust;
        Emotions = data.Emotions;
        if (_board != null && Execution.Current is { TargetId: { } target, Phase: not ActionPhase.RetryWait })
            _claim = _board.TryReserve(target, Id) ?? throw new InvalidDataException("Conflicting target on load.");
    }

    public AgentSnapshot Capture(string game)
    {
        EnsureAlive();
        var data = new AgentSnapshot(AgentSnapshot.Schema, game, Execution, Journal, Trust, Emotions, Preferences)
            { Recollections = Recollections, LastSpokeAt = LastSpokeAt };
        data.Validate(game, Id);
        return data;
    }

    public static NpcAgent Restore(string game, string id, AgentSnapshot data, WorkBoard? board = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        data.Validate(game, id);
        return new NpcAgent(data, board);
    }

    public MemoryJournal Journal { get; private set; }
    public IReadOnlyDictionary<string, int> Preferences { get; }

    private static IReadOnlyDictionary<string, int> CopyPreferences(IReadOnlyDictionary<string, int>? values)
    {
        if (values == null || values.Count == 0) return EmptyFacts;
        var copy = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var pair in values)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(pair.Key);
            copy.Add(pair.Key, pair.Value);
        }
        return new System.Collections.ObjectModel.ReadOnlyDictionary<string, int>(copy);
    }

    public int PreferenceFor(string key) => Preferences.TryGetValue(key, out var points) ? points : 0;

    public TrustMap Trust { get; private set; }
    public EmotionState Emotions { get; private set; }
    public string Id => Execution.NpcId;
    public long Tick => Execution.Tick;
    public ExecutionState Execution => _runner.State;
    public Guid CurrentToken => _disposed ? Guid.Empty : _runner.CurrentToken;
    public Guid SuspendedToken => _disposed ? Guid.Empty : _runner.SuspendedToken;

    private void EnsureAlive()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(NpcAgent));
    }

    /// <summary>게임이 이 NPC에게 전달한 사건 하나를 원자적으로 반영한다. 재전송은 무시한다.</summary>
    public bool Observe(Experience fact, int trustDelta = 0, EmotionChange? feeling = null, long? resolves = null)
    {
        EnsureAlive();
        ArgumentNullException.ThrowIfNull(fact);
        if (IsFeedback(fact))
            throw new ArgumentException("Reserved learning event. Use Learn.", nameof(fact));
        return Apply(fact, trustDelta, feeling, resolves);
    }

    private bool Apply(Experience fact, int trustDelta, EmotionChange? feeling, long? resolves)
    {
        if (fact.ObserverId != null && fact.ObserverId != Id) throw new ArgumentException("Wrong observer.");
        if (fact.Id > 0 && fact.Id <= Journal.LastId) return false;
        var journal = Journal.Record(fact with { ObserverId = Id }, resolves);
        var trust = trustDelta == 0 ? Trust : Trust.Apply(fact.SubjectId, fact.Id, trustDelta);
        var emotions = feeling == null ? Emotions.AdvanceTo(fact.Tick)
            : Emotions.Apply(fact.Id, fact.Tick, fact.SubjectId, feeling.Kind, feeling.Delta, feeling.DecayPerTick);
        if (Tick == fact.Tick) InvalidatePlan();
        else AdvanceExecution(fact.Tick);
        (Journal, Trust, Emotions) = (journal, trust, emotions);
        if (resolves is long source) ResolveMemory(source, fact.Id);
        return true;
    }

    /// <summary>실제 결과가 확정된 뒤 호출한다. 같은 상황에서만 가감하고 시간이 지나면 영향이 약해진다.</summary>
    public bool Learn(long eventId, string key, int adjustment, long lifetime)
    {
        EnsureAlive();
        if (adjustment is 0 or < -100 or > 100) throw new ArgumentOutOfRangeException(nameof(adjustment));
        return Apply(new Experience(eventId, Tick, key, adjustment > 0 ? Positive : Negative,
            Math.Abs(adjustment), lifetime, TargetId: Id), 0, null, null);
    }

    public Plan Decide(IReadOnlyList<Opportunity> choices, IReadOnlyDictionary<string, int>? facts = null,
        string? request = null, string? requester = null) => Decide(choices, facts, request, requester, null);

    // held가 있으면 그 일도 다른 후보와 같은 기준으로 점수를 매긴다. 시작은 기존 실행기 검사가 막는다.
    private Plan Decide(IReadOnlyList<Opportunity> choices, IReadOnlyDictionary<string, int>? facts,
        string? request, string? requester, Activity? held)
    {
        EnsureAlive();
        ArgumentNullException.ThrowIfNull(choices);
        var index = new Dictionary<string, Opportunity>(choices.Count, StringComparer.Ordinal);
        var scores = new Dictionary<string, Score>(choices.Count, StringComparer.Ordinal);
        var rules = new IActionRule[choices.Count];
        for (int i = 0; i < choices.Count; i++)
        {
            var option = choices[i];
            ArgumentNullException.ThrowIfNull(option);
            ArgumentNullException.ThrowIfNull(option.Evaluate);
            ArgumentNullException.ThrowIfNull(option.Goal);
            ArgumentException.ThrowIfNullOrWhiteSpace(option.Goal.Id);
            ArgumentException.ThrowIfNullOrWhiteSpace(option.Id);
            if (option.TargetId != null) ArgumentException.ThrowIfNullOrWhiteSpace(option.TargetId);
            if (option.ExperienceKey != null) ArgumentException.ThrowIfNullOrWhiteSpace(option.ExperienceKey);
            if (option.PreferenceKey != null) ArgumentException.ThrowIfNullOrWhiteSpace(option.PreferenceKey);
            if (option.Goal.StartsAt < 0 || option.Goal.Until <= option.Goal.StartsAt)
                throw new ArgumentException("Invalid goal interval.", nameof(choices));
            index.Add(option.Id, option);
            rules[i] = new ActionRule(option.Id, input => Evaluate(option, input, scores));
        }

        string? Target(string key) => index.TryGetValue(key, out var choice) ? choice.TargetId : null;
        // 비교 전용 판단은 실행기와 _last를 바꾸지 않는다. revision 0은 시작할 수 없다.
        var revision = held != null ? 0 : _runner.Observe(request, request == null ? null : Target(request), requester);
        var memories = Journal.History.Count == 0 ? Array.Empty<Decision.Memory>() :
            Journal.RecallWhere(e => !IsFeedback(e), prioritizePinned: true)
                .Select(e => new Decision.Memory(e.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
                e.Kind, e.SubjectId)).ToArray();
        var input = new NpcInput(Id, revision, request, facts ?? EmptyFacts, memories);
        var result = Decider.Decide(input, held == null ? _runner.FilterByTarget(rules, Target) : Hold(rules, Target, held));
        var plan = new Plan(result, result.SelectedId == null ? null : index[result.SelectedId], scores);
        if (held == null) _last = plan;
        return plan;
    }

    private Evaluation Evaluate(Opportunity option, NpcInput input, Dictionary<string, Score> scores)
    {
        var goal = option.Goal;
        if (Tick < goal.StartsAt) return Evaluation.Block("goal_pending");
        if (Tick >= goal.Until) return Evaluation.Block("goal_expired");
        // 진행 중인 자기 일의 예약은 선점으로 보지 않는다.
        if (option.TargetId != null && _board?.OwnerOf(option.TargetId) != null
            && (_claim == null || Execution.Current?.TargetId != option.TargetId))
            return Evaluation.Block("reserved");
        var evaluation = option.Evaluate(input) ?? throw new InvalidOperationException("Missing evaluation.");
        if (evaluation.Status != Eligibility.Allowed) return evaluation;

        var score = new Score(goal.Id, evaluation.Score, goal.Priority,
            Preference: PreferenceFor(option.PreferenceKey ?? goal.Id));
        if (option.ExperienceKey != null) score = ApplyExperience(score, option.ExperienceKey);
        scores.Add(option.Id, score);
        long total = (long)evaluation.Score + goal.Priority + score.Preference + score.Learned;
        return evaluation with { Score = checked((int)total) };
    }

    private Score ApplyExperience(Score score, string key)
    {
        int total = 0;
        List<long>? proof = null;
        foreach (var row in Journal.History)
        {
            var e = row.Event;
            if (row.ResolvedBy != null || e.SubjectId != key || e.TargetId != Id ||
                e.Kind is not (Positive or Negative) || e.Lifetime is not long life) continue;
            int value = (int)((decimal)e.Importance * (life - (Tick - e.Tick)) / life);
            if (value == 0) continue;
            total += e.Kind == Positive ? value : -value;
            (proof ??= new List<long>()).Add(e.Id);
        }
        return score with { Learned = Math.Clamp(total, -100, 100), ExperienceIds = proof?.AsReadOnly() };
    }

    public bool TryStart(Plan plan, Func<Activity, bool> valid)
    {
        if (plan != _last || plan?.Selected is not { } choice) return false;
        _last = null;
        var started = Reserve(choice.TargetId,
            () => _runner.TryStart(plan.Decision, choice.Policy ?? DefaultPolicy, valid, _ => choice.TargetId, choice.Goal.Until));
        if (started) DiscardDialogue();
        return started;
    }

    public void AdvanceTo(long tick)
    {
        EnsureAlive();
        if (tick == Tick) return;
        var journal = Journal.AdvanceTo(tick);
        var emotions = Emotions.AdvanceTo(tick);
        AdvanceExecution(tick);
        Journal = journal;
        Emotions = emotions;
    }

    private void AdvanceExecution(long tick)
    {
        _runner.AdvanceTo(tick);
        ReleaseIfIdle();
        _last = null;
    }

    private void InvalidatePlan() { _last = null; _runner.Invalidate(); }
    public void Invalidate() { EnsureAlive(); DiscardDialogue(); InvalidatePlan(); }
    public bool TryComplete(Guid token, Func<Activity, bool> valid) => !_disposed && ReleaseIfIdle(_runner.TryComplete(token, valid));
    public bool TryCancel(Guid token, string reason = "cancelled") => !_disposed && ReleaseIfIdle(_runner.TryCancel(token, reason));
    public bool TryApprove(Guid token, Func<Activity, bool> valid) => !_disposed && ReleaseIfIdle(_runner.TryApprove(token, valid));
    public bool TryPause(Guid token) => !_disposed && ReleaseIfIdle(_runner.TryPause(token));
    public bool TryFail(Guid token, string reason) => !_disposed && ReleaseIfIdle(_runner.TryFail(token, reason));

    public bool TryResume(Guid token, Func<Activity, bool> valid) =>
        !_disposed && Execution.Current == null && Execution.Suspended is { } job && token == SuspendedToken &&
        Reserve(job.TargetId, () => _runner.TryResume(token, valid));

    public bool TryRetry(Guid token, Func<Activity, bool> valid) =>
        TryRetry(token, valid, cancelIfReserved: false);

    public bool TryRetry(Guid token, Func<Activity, bool> valid, bool cancelIfReserved)
    {
        if (_disposed || token != CurrentToken ||
            Execution.Current is not { Phase: ActionPhase.RetryWait, RetryIn: 0 } job) return false;
        if (cancelIfReserved && job.TargetId != null && _board?.OwnerOf(job.TargetId) != null)
        {
            TryCancel(token, "reserved");
            return false;
        }
        return Reserve(job.TargetId, () => _runner.TryRetry(token, valid));
    }

    // 두 NPC가 같은 대상을 고른 뒤 한쪽이 먼저 시작했을 수 있다.
    private bool Reserve(string? target, Func<bool> start)
    {
        if (_board == null || target == null) return start();
        var claim = _board.TryReserve(target, Id);
        if (claim == null) return false;
        try
        {
            if (!start()) return false;
            _claim = claim;
            return true;
        }
        finally
        {
            if (_claim != claim) claim.Dispose();
        }
    }

    private bool ReleaseIfIdle(bool result)
    {
        ReleaseIfIdle();
        return result;
    }

    private void ReleaseIfIdle()
    {
        if (Execution.Current == null || Execution.Current.Phase == ActionPhase.RetryWait)
        {
            _claim?.Dispose();
            _claim = null;
        }
    }

    /// <summary>대본 전환 등으로 이전 판단, 진행 중인 일, 중단했던 일을 모두 무효화한다.</summary>
    public void Stop(string reason = "stopped")
    {
        Invalidate();
        if (Execution.Current != null) TryCancel(CurrentToken, reason);
        if (Execution.Suspended != null) TryCancel(SuspendedToken, reason);
    }

    public void Dispose()
    {
        if (_disposed) return;
        // 해제는 실행 버전을 더 올릴 수 없는 상태에서도 성공해야 한다.
        _disposed = true;
        DiscardDialogue();
        _last = null;
        _claim?.Dispose();
        _claim = null;
    }
}
