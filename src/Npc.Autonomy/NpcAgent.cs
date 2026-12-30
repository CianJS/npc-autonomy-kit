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
    private ActionRunner _runner;
    private readonly WorkBoard? _board;
    private IDisposable? _claim;
    // 제안의 단계가 대상 말고 함께 쓰는 물건의 예약. _claim과 함께 얻고 함께 반환한다.
    private Dictionary<string, IDisposable>? _tools;
    private bool _disposed;
    private Plan? _last;
    // 막힌 목표가 있는 가장 최근 판단. 시작할 수 없는 비교용 판단도 남기고, 그 일을 시작한 뒤에도 유지한다.
    private Plan? _stuck;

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
        if (data.Needs != null) Needs = CopyNeeds(data.Needs, data.Execution.Tick);
        CurrentGoal = data.CurrentGoal;
        if (data.HandledEvents != null) _handled = Remembered(data.HandledEvents);
        if (data.Bonds != null) Bonds = CopyBonds(data.Bonds);
        if (data.Lessons != null) Lessons = CopyLessons(data.Lessons);
        if (data.UsedMotives != null) UsedMotives = CopyUsed(data.UsedMotives);
        if (_board != null && Execution.Current is { TargetId: { } target, Phase: not ActionPhase.RetryWait })
            _claim = _board.TryReserve(target, Id) ?? throw new InvalidDataException("Conflicting target on load.");
    }

    public AgentSnapshot Capture(string game)
    {
        EnsureAlive();
        var handled = Remembered(_handled);
        var data = new AgentSnapshot(AgentSnapshot.Schema, game, Execution, Journal, Trust, Emotions, Preferences)
            { Recollections = Recollections, LastSpokeAt = LastSpokeAt, Needs = Needs.Count != 0 ? Needs : null, CurrentGoal = CurrentGoal,
              HandledEvents = handled.Count != 0 ? handled : null, Bonds = Bonds.Count != 0 ? Bonds : null,
              Lessons = Lessons.Count != 0 ? Lessons : null, UsedMotives = UsedMotives.Count != 0 ? UsedMotives : null };
        if (data.HasAutonomy) data = data with { Version = AgentSnapshot.AutonomySchema };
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
    internal bool IsDisposed => _disposed;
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
        if (resolves is long claimed && IsConflict(claimed))
            throw new ArgumentException("Only an observed deed settles a broken promise. Use ObserveDeed.", nameof(resolves));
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
        if (!IsFeedback(fact)) UpdateNeeds(fact.Tick, fact.Kind);
        if (resolves is long source) ResolveMemory(source, fact.Id);
        EndUncaused();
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

    private sealed class ScoringRule(Opportunity option, Func<Opportunity, NpcInput, Evaluation> score) : IActionRule
    {
        public string Id => option.Id;
        public Evaluation Evaluate(NpcInput input) => score(option, input);
    }

    // held가 있으면 그 일도 다른 후보와 같은 기준으로 점수를 매긴다. 시작은 기존 실행기 검사가 막는다.
    // valid를 주면 게임이 거부할 단계를 경로에서 미리 뺀다. choices가 일부뿐이면 library에 경로를 찾을 전체 후보를 준다.
    // replacing이면 하던 일을 거둘 셈으로 보고, 다른 일을 하는 중이라는 이유로는 막지 않는다.
    private Plan Decide(IReadOnlyList<Opportunity> choices, IReadOnlyDictionary<string, int>? facts,
        string? request, string? requester, Activity? held, long? margin = DefaultMargin,
        Func<Activity, bool>? valid = null, IEnumerable<Opportunity>? library = null, bool replacing = false)
    {
        EnsureAlive();
        ArgumentNullException.ThrowIfNull(choices);
        var index = new Dictionary<string, Opportunity>(choices.Count, StringComparer.Ordinal);
        var scores = new Dictionary<string, Score>(choices.Count, StringComparer.Ordinal);
        var rules = new IActionRule[choices.Count];
        var drive = FindNeed(CurrentGoal?.Need);
        Planning? planning = null;
        // 후보 전체가 한 번의 판단에 속한 점수표와 최종 욕구를 공유한다.
        Func<Opportunity, NpcInput, Evaluation> score = (option, input) => Evaluate(option, input, scores, drive, null);
        Func<Opportunity, NpcInput, Evaluation>? route = null;
        Evaluation Routed(Opportunity option, NpcInput input) => Signed(option, input, planning!,
            Evaluate(option, input, scores, drive, () => OffRoute(option, input, planning!, library ?? index.Values, held, valid)));
        for (int i = 0; i < choices.Count; i++)
        {
            var option = choices[i];
            Check(option, nameof(choices));
            if (option.Step != null || option.Goal.Aim != null) (planning ??= new()).Add(option);
            if (held != null && option.Id == held.ActionId && option.TargetId == held.TargetId)
            {
                if (option.Step != null) planning!.Offered = option;
                option = AsStarted(option, held);
            }
            index.Add(option.Id, option);
            rules[i] = new ScoringRule(option, option.Step == null ? score : route ??= Routed);
        }

        string? Target(string key) => index.TryGetValue(key, out var choice) ? choice.TargetId : null;
        _stuck = null;
        // 비교 전용 판단은 실행기와 _last를 바꾸지 않는다. revision 0은 시작할 수 없다.
        var revision = held != null ? 0 : _runner.Observe(request, request == null ? null : Target(request), requester);
        var input = Read(revision, request, facts);
        var open = held == null && !replacing ? _runner.FilterByTarget(rules, Target) : Hold(rules, Target, held);
        // 요청이 없을 때만 목표를 새로 세운다. 비교 전용 판단도 목표를 세우며, 평가가 실패하면 이전 목표를 유지한다.
        if (request == null && margin is { } lead && Needs.Count != 0) drive = ChooseNeed(choices, open, input, lead);
        var result = Decider.Decide(input, open);
        if (drive?.Id != CurrentGoal?.Need) ChangeGoal(drive == null ? null : new NeedGoal(drive.Id, Tick));
        // 명령을 다루는 판단은 스스로 좇는 목표가 막혔다는 근거로 쓰지 않는다.
        var impasses = request == null ? Stuck(planning) : NoImpasses;
        var plan = new Plan(result, result.SelectedId == null ? null : index[result.SelectedId], scores, Found(planning), impasses)
            { Stuck = impasses.Count == 0 ? null : new(input.Facts, planning!.Aims, index) };
        if (held == null) _last = plan;
        KeepStuck(plan);
        return plan;
    }

    private void KeepStuck(Plan plan) => _stuck = plan.Stuck == null ? null : plan;

    /// <summary>이 NPC 자신이 내렸고 그 뒤로 다시 판단하거나 상태가 바뀌지 않은 막힌 판단. ID와 시각이 같은 다른 NPC의 것은 아니다.</summary>
    internal bool IsStuckOn(Plan plan) => ReferenceEquals(_stuck, plan);

    private void DropPlans() => _last = _stuck = null;

    private static void Check(Opportunity option, string argument)
    {
        ArgumentNullException.ThrowIfNull(option);
        ArgumentNullException.ThrowIfNull(option.Evaluate);
        ArgumentNullException.ThrowIfNull(option.Goal);
        ArgumentException.ThrowIfNullOrWhiteSpace(option.Goal.Id);
        ArgumentException.ThrowIfNullOrWhiteSpace(option.Id);
        if (option.TargetId != null) ArgumentException.ThrowIfNullOrWhiteSpace(option.TargetId);
        if (option.ExperienceKey != null) ArgumentException.ThrowIfNullOrWhiteSpace(option.ExperienceKey);
        if (option.PreferenceKey != null) ArgumentException.ThrowIfNullOrWhiteSpace(option.PreferenceKey);
        if (option.Partner != null) ArgumentException.ThrowIfNullOrWhiteSpace(option.Partner);
        if (option.Qualities != null)
            foreach (var pair in option.Qualities)
                if (string.IsNullOrWhiteSpace(pair.Key) || pair.Value is < 0 or > 100) throw new ArgumentException("Invalid quality.", argument);
        if (option.Goal.StartsAt < 0 || option.Goal.Until <= option.Goal.StartsAt)
            throw new ArgumentException("Invalid goal interval.", argument);
        if (option.Incident is { } incident && (incident.EventId < 1 || incident.Within < 1))
            throw new ArgumentException("Invalid incident.", argument);
    }

    internal NpcInput Read(long revision, string? request, IReadOnlyDictionary<string, int>? facts)
    {
        var memories = Journal.History.Count == 0 ? Array.Empty<Decision.Memory>() :
            Journal.RecallWhere(e => !IsFeedback(e), prioritizePinned: true)
                .Select(e => new Decision.Memory(e.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
                e.Kind, e.SubjectId)).ToArray();
        return new(Id, revision, request, facts ?? EmptyFacts, memories);
    }

    private bool Reserved(Opportunity option) => option.TargetId != null && Taken(option.TargetId) ||
        ToolsOf(option.Id, option.TargetId) is { } tools && tools.Any(Taken);

    // 진행 중인 자기 일의 예약은 선점으로 보지 않는다.
    private bool Taken(string target) => _board?.OwnerOf(target) != null
        && (_claim == null || Execution.Current?.TargetId != target) && _tools?.ContainsKey(target) != true;

    /// <summary>NpcDriver가 따르는 제안의 다음 단계. 저장하지 않는다.</summary>
    internal StrategyPrimitive? Following { get; set; }

    // 첫 물건은 대상이므로 _claim이 맡는다. 제안을 따르지 않으면 null이다.
    private IEnumerable<string>? ToolsOf(string actionId, string? targetId) => Following is { Objects.Count: > 1 } step &&
        step.TargetId == targetId && (step.Id == actionId || step.ActionId == actionId) ? step.Objects.Skip(1) : null;

    // 경로와 점수를 따지기 전에 지금 이 후보가 열려 있는지 본다. 아직 받지 않은 부탁을 견줄 때는 requester를 직접 준다.
    private Evaluation Gate(Opportunity option, NpcInput input, string? requester = null)
    {
        var goal = option.Goal;
        if (Tick < goal.StartsAt) return Evaluation.Block("goal_pending");
        if (Tick >= goal.Until) return Evaluation.Block("goal_expired");
        if (Reserved(option)) return Evaluation.Block("reserved");
        if (option.Incident is { } incident && Unready(option, Noticed(incident.EventId), Underway(option)) is { } unready)
            return Evaluation.Block(unready);
        var evaluation = option.Evaluate(input) ?? throw new InvalidOperationException("Missing evaluation.");
        // 급한 욕구는 지금의 목표가 아니어도 나설 이유가 된다. 이미 나선 일은 다시 묻지 않는다.
        // 나설 이유가 없는 일도 여기서 막아야 경로가 그 단계를 믿고 다른 길을 버리지 않는다.
        bool ordered = input.RequestedId == option.Id;
        var partner = PartnerOf(option, ordered, requester);
        var conflict = ConflictWith(partner);
        bool intervening = option.Incident != null && !Underway(option);
        if (evaluation.Status == Eligibility.Allowed && (intervening || conflict != null))
        {
            var (score, total) = Rate(option, evaluation, null, partner);
            // 직접 겪은 경향은 스스로 고를 때만 쓴다. 명령을 거부하거나 받아들이는 이유가 되지 않는다.
            if (ordered) total -= score.Lesson;
            // Serves와 Aim.Need가 함께 있어도 점수처럼 욕구 하나만 센다. 더하지 않고 급한 것 중 높은 쪽을 쓴다.
            string? serves = option.Policy?.Serves?.Need, aimed = goal.Aim?.Need;
            int Want(string? id) => id != null && FindNeed(id) is { Pressing: true } need ? need.Level : 0;
            if (total + Math.Max(Want(serves), aimed == serves ? 0 : Want(aimed)) > 0) return evaluation;
            if (conflict == null) return Evaluation.Block("no_motive");
            return ordered ? Evaluation.Refuse("conflict", conflict.EventId.ToString(System.Globalization.CultureInfo.InvariantCulture))
                : Evaluation.Block("conflict");
        }
        return evaluation;
    }

    private Evaluation Evaluate(Opportunity option, NpcInput input, Dictionary<string, Score> scores, Need? drive, Func<string?>? offRoute)
    {
        var evaluation = Gate(option, input);
        if (evaluation.Status != Eligibility.Allowed) return evaluation;
        if (offRoute?.Invoke() is { } off) return Evaluation.Block(off);

        var (score, total) = Rate(option, evaluation, drive, PartnerOf(option, input.RequestedId == option.Id));
        // 목표를 고르면서 같은 후보를 먼저 평가했을 수 있다.
        scores[option.Id] = score;
        return total == evaluation.Score ? evaluation : evaluation with { Score = checked((int)total) };
    }

    private (Score Score, long Total) Rate(Opportunity option, Evaluation evaluation, Need? drive, string? partner)
    {
        var goal = option.Goal;
        var cause = option.Incident == null ? null : Noticed(option.Incident.EventId);
        var score = new Score(goal.Id, evaluation.Score, goal.Priority,
            Preference: PreferenceFor(option.PreferenceKey ?? goal.Id))
            { Need = drive != null && Helps(option, drive.Id) ? drive.Level : 0, Urgency = cause?.Importance ?? 0,
              Bond = partner == null ? 0 : Trust.Get(partner) - Trust.Initial, Lesson = LessonFor(option.Policy?.Teaches) };
        if (option.ExperienceKey != null) score = ApplyExperience(score, option.ExperienceKey);
        if (_persona != null && Lean(_persona, option, partner) is { } reasons)
            score = score with { Persona = reasons.Sum(r => r.Points), PersonaReasons = reasons };
        return (score, (long)evaluation.Score + goal.Priority + score.Preference + score.Learned + score.Need + score.Urgency + score.Bond + score.Lesson + score.Persona);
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
        var started = Reserve(choice.Id, choice.TargetId,
            () => _runner.TryStart(plan.Decision, choice.Policy ?? DefaultPolicy, valid, _ => choice.TargetId, Deadline(choice), choice.Incident?.EventId));
        if (started) Began(choice);
        return started;
    }

    private void Began(Opportunity choice)
    {
        _spent = LastDeed;
        DiscardDialogue();
        // 결과와 무관하게 사건 하나에는 한 번만 나선다. 시작 전에 거부된 사건은 남겨 둔다.
        if (choice.Incident is { } incident) _handled = Remembered(_handled.Append(incident.EventId));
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
        UpdateNeeds(tick);
        ReleaseIfIdle();
        DropPlans();
    }

    private void InvalidatePlan() { DropPlans(); _runner.Invalidate(); }
    public void Invalidate() { EnsureAlive(); DiscardDialogue(); InvalidatePlan(); }
    public bool TryComplete(Guid token, Func<Activity, bool> valid)
    {
        if (_disposed) return false;
        var relief = Execution.Current?.Policy.Serves;
        if (!ReleaseIfIdle(_runner.TryComplete(token, valid))) return false;
        // 토큰은 한 번만 성공하므로 욕구도 확인된 완료마다 한 번만 줄어든다.
        if (relief != null) UpdateNeeds(Tick, relief: relief);
        return true;
    }
    public bool TryCancel(Guid token, string reason = "cancelled") => !_disposed && ReleaseIfIdle(_runner.TryCancel(token, reason));
    public bool TryApprove(Guid token, Func<Activity, bool> valid) => !_disposed && ReleaseIfIdle(_runner.TryApprove(token, valid));
    public bool TryPause(Guid token) => !_disposed && ReleaseIfIdle(_runner.TryPause(token));
    public bool TryFail(Guid token, string reason)
    {
        if (_disposed || !ReleaseIfIdle(_runner.TryFail(token, reason))) return false;
        // 재시도가 남았으면 아직 끝난 일이 아니다.
        if (Execution.Current == null) _failed = LastDeed;
        return true;
    }

    public bool TryResume(Guid token, Func<Activity, bool> valid)
    {
        if (_disposed || Execution.Current != null || Execution.Suspended is not { } job || token != SuspendedToken ||
            !Reserve(job.ActionId, job.TargetId, () => _runner.TryResume(token, valid))) return false;
        _stuck = null;
        _spent = LastDeed;
        return true;
    }

    public bool TryRetry(Guid token, Func<Activity, bool> valid) =>
        TryRetry(token, valid, cancelIfReserved: false);

    public bool TryRetry(Guid token, Func<Activity, bool> valid, bool cancelIfReserved)
    {
        if (_disposed || token != CurrentToken ||
            Execution.Current is not { Phase: ActionPhase.RetryWait, RetryIn: 0 } job) return false;
        if (cancelIfReserved && (job.TargetId != null && Taken(job.TargetId) || ToolsOf(job.ActionId, job.TargetId)?.Any(Taken) == true))
        {
            TryCancel(token, "reserved");
            return false;
        }
        if (!Reserve(job.ActionId, job.TargetId, () => _runner.TryRetry(token, valid))) return false;
        _stuck = null;
        return true;
    }

    // 두 NPC가 같은 대상을 고른 뒤 한쪽이 먼저 시작했을 수 있다. 함께 쓰는 물건까지 모두 얻어야 시작한다.
    private bool Reserve(string action, string? target, Func<bool> start)
    {
        if (_board == null || target == null) return start();
        var claim = _board.TryReserve(target, Id);
        if (claim == null) return false;
        Dictionary<string, IDisposable>? tools = null;
        try
        {
            foreach (var tool in ToolsOf(action, target) ?? Array.Empty<string>())
            {
                if (_board.TryReserve(tool, Id) is not { } held) return false;
                (tools ??= new(StringComparer.Ordinal)).Add(tool, held);
            }
            if (!start()) return false;
            (_claim, _tools) = (claim, tools);
            return true;
        }
        finally
        {
            if (_claim != claim)
            {
                claim.Dispose();
                Release(tools);
            }
        }
    }

    private static void Release(Dictionary<string, IDisposable>? tools)
    {
        if (tools == null) return;
        foreach (var held in tools.Values) held.Dispose();
    }

    private void ReleaseClaims()
    {
        _claim?.Dispose();
        Release(_tools);
        (_claim, _tools) = (null, null);
    }

    private bool ReleaseIfIdle(bool result)
    {
        // 완료, 취소, 승인, 중단, 실패로 하던 일이 달라지면 그 전에 막혔다는 판단도 지난 것이다.
        if (result) _stuck = null;
        ReleaseIfIdle();
        return result;
    }

    private void ReleaseIfIdle()
    {
        if (Execution.Current == null || Execution.Current.Phase == ActionPhase.RetryWait) ReleaseClaims();
    }

    /// <summary>대본 전환 등으로 이전 판단, 진행 중인 일, 중단했던 일을 모두 무효화한다.</summary>
    public void Stop(string reason = "stopped")
    {
        Invalidate();
        if (Execution.Current != null && TryCancel(CurrentToken, reason)) Halted = LastDeed;
        if (Execution.Suspended != null) TryCancel(SuspendedToken, reason);
    }

    /// <summary>Stop이 거둔 마지막 일. 동의를 기다리던 중이었어도 상대가 거절한 것은 아니다.</summary>
    internal Deed? Halted { get; private set; }

    public void Dispose()
    {
        if (_disposed) return;
        // 해제는 실행 버전을 더 올릴 수 없는 상태에서도 성공해야 한다.
        _disposed = true;
        DiscardDialogue();
        DropPlans();
        Following = null;
        ReleaseClaims();
    }
}
