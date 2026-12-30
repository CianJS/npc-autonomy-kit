using Npc.Autonomy;
using Npc.Decision;
using Npc.Execution;
using Npc.Memory;

namespace Npc.Engine;

/// <summary>Call on the game thread. The host confirms real completion, including instantaneous actions.</summary>
public sealed class EngineAgent : IDisposable
{
    private int Schema => _facts == null ? 1 : 2;
    private readonly string _game;
    private readonly NpcAgent _npc;
    private readonly bool _actionsEnabled, _recordInteractions, _recordEmotions, _learn;
    private ActorSpeech? _speech;

    /// <summary>The same character owns both behavior and speech. No model or conversation is created by Step.</summary>
    public ActorSpeech Speech => !_closed ? _speech ??= new ActorSpeech(_npc)
        : throw new ObjectDisposedException(nameof(EngineAgent));

    public void CancelSpeech() => _speech?.CancelPending();
    public void EndConversation() => _speech?.EndConversation();
    private readonly Func<Activity, bool> _allows;
    private readonly Opportunity[] _options;
    private Opportunity[]? _open;
    private readonly Dictionary<string, int> _index = new(StringComparer.Ordinal);
    private readonly ActionSave[] _slots;
    private Dictionary<string, int>? _facts;
    private static long _serial = BitConverter.ToInt64(Guid.NewGuid().ToByteArray(), 0) & 0x3fffffffffffffff;
    private bool _closed;

    public string Id => _npc.Id;
    public long Tick => _npc.Tick;
    public long LastEventId => _npc.Journal.LastId;
    public int NeedLevel => _npc.Needs.Count == 0 ? 0 : _npc.Needs[0].Level;
    public long Ticket { get; private set; }
    public PlanBlock LastPlanBlock { get; private set; }
    public int ActionIndex => Ticket == 0 ? -1 : _index[_npc.Execution.Current!.ActionId];
    public string ActionId => Ticket == 0 ? "" : _npc.Execution.Current!.ActionId;
    public ActorPhase Phase => Ticket == 0 ? ActorPhase.Idle :
        _npc.Execution.Current!.Phase == ActionPhase.AwaitingConsent ? ActorPhase.AwaitingConsent : ActorPhase.Running;

    public EngineAgent(ActorConfig config, WorkBoard? board = null, ActorSave? save = null)
    {
        if (config == null) throw new ArgumentNullException(nameof(config));
        _game = Required(config.Game);
        _actionsEnabled = config.EnableActions;
        _recordInteractions = config.RecordInteractions;
        _recordEmotions = config.RecordEmotions;
        _learn = config.LearnFromResults;
        _allows = Allows;
        string id = Required(config.Id);
        string? need = Optional(config.Need);
        if (config.Actions == null || _actionsEnabled && config.Actions.Length == 0 || config.Memories == null ||
            config.Influences == null ||
            config.InitialNeed is < 0 or > 100 || config.RisePerTick is < -100 or > 100 ||
            need == null && (config.InitialNeed != 0 || config.RisePerTick != 0))
            throw new ArgumentException("Provide actions and a valid need configuration.");

        _options = new Opportunity[config.Actions.Length];
        _slots = new ActionSave[_options.Length];
        var interests = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < _options.Length; i++)
        {
            var a = config.Actions[i] ?? throw new ArgumentException("Missing action.");
            string key = Required(a.Id);
            if (!_index.TryAdd(key, i)) throw new ArgumentException("Duplicate action ID: " + key);
            if (!InRange(a.Priority) || !InRange(a.Affinity) || a.Relief is < 0 or > 100 ||
                a.Relief > 0 && need == null || a.Cooldown < 0) throw new ArgumentException("Invalid action: " + key);
            var slot = _slots[i] = new ActionSave
            {
                Id = key, Target = Optional(a.Target), Partner = Optional(a.Partner),
                NeedsConsent = a.NeedsConsent, Available = a.Available, Priority = a.Priority
            };
            var policy = new ActionPolicy(Cooldown: a.Cooldown, NeedsConsent: a.NeedsConsent)
            {
                Teaches = key, Serves = a.Relief == 0 ? null : new Relief(need!, a.Relief)
            };
            if (a.Affinity != 0) interests.Add(key, a.Affinity);
            var goal = new Goal(key, 0);
            PlanStep? step = null;
            if (a.Requires == null || a.Provides == null || a.Consumes == null)
                throw new ArgumentException("Missing step fields: " + key);
            if (!string.IsNullOrEmpty(a.Goal))
            {
                string target = Required(a.Goal);
                if (a.Cost < 1 || a.Provides.Length == 0 || config.MaxStates is < 1 or > 512 || config.MaxSteps is < 1 or > 512 ||
                    a.Provides.Intersect(a.Consumes, StringComparer.Ordinal).Any())
                    throw new ArgumentException("Invalid plan: " + key);
                goal = new Goal(target, 0) { Aim = new([new(target)], MaxSteps: config.MaxSteps, MaxStates: config.MaxStates)
                    { FocusSearch = config.FocusSearch } };
                step = new PlanStep(a.Requires.Concat(a.Consumes).Select(Required).Distinct(StringComparer.Ordinal)
                    .Select(f => new FactRange(f)).ToArray(),
                    a.Provides.Select(f => new FactChange(Required(f), 1, true))
                        .Concat(a.Consumes.Select(f => new FactChange(Required(f), 0, true))).ToArray(), a.Cost);
                _facts ??= new(StringComparer.Ordinal);
                _facts.TryAdd(target, 0);
                foreach (var condition in step.Requires) _facts.TryAdd(condition.Fact, 0);
                foreach (var effect in step.Effects) _facts.TryAdd(effect.Fact, 0);
            }
            else if (a.Requires.Length != 0 || a.Provides.Length != 0 || a.Consumes.Length != 0)
                throw new ArgumentException("A step needs a goal: " + key);
            var rating = Evaluation.Allow(slot.Priority, "available");
            _options[i] = new Opportunity(key, slot.Target, goal,
                _ => !Open(slot) ? Evaluation.Block("closed") : rating.Score == slot.Priority
                    ? rating : rating = Evaluation.Allow(slot.Priority, "available"), policy)
            {
                Step = step,
                Partner = slot.Partner,
                Qualities = a.Affinity == 0 ? null : new Dictionary<string, int> { [key] = 100 }
            };
        }

        Dictionary<string, int>? feelings = null, memories = null;
        foreach (var rule in config.Influences)
        {
            if (rule == null || rule.Points == 0 || !InRange(rule.Points))
                throw new ArgumentException("Expected a nonzero partner influence from -100 to 100.");
            var weights = rule.IsEmotion ? feelings ??= new(StringComparer.Ordinal) : memories ??= new(StringComparer.Ordinal);
            if (!weights.TryAdd(Required(rule.Kind), rule.Points))
                throw new ArgumentException("Duplicate partner influence: " + rule.Kind);
        }
        var persona = new Persona(Optional(config.DisplayName) ?? id, Optional(config.Voice) ?? "natural",
            new Trait(config.Personality, interests, feelings, memories));
        if (save == null)
        {
            Need[] needs = need == null ? Array.Empty<Need>() : new[] { new Need(need, Level: config.InitialNeed, Rise: config.RisePerTick) };
            _npc = new NpcAgent(id, needs, board: board);
            foreach (var memory in config.Memories)
                if (memory == null || !Record(LastEventId + 1, memory.Partner, "interaction", memory.TrustDelta,
                    memory.Emotion, memory.Intensity, 1, null))
                    throw new ArgumentException("Invalid starting memory.");
        }
        else
        {
            ReadSave(save, config, need);
            if (!_actionsEnabled && save.Agent.Execution.Current != null)
                throw new InvalidDataException("Finish or cancel the active action before disabling actions.");
            _npc = NpcAgent.Restore(_game, id, save.Agent, board);
        }
        _npc.Persona = persona;
        Refresh();
    }

    private static bool InRange(int n) => n is >= -100 and <= 100;
    private static string Required(string id) => !string.IsNullOrWhiteSpace(id) && id.IndexOf('\0') < 0
        ? id : throw new ArgumentException("Expected a nonempty ID without NUL.");
    private static string? Optional(string id) => string.IsNullOrEmpty(id) ? null : Required(id);
    private static bool Open(ActionSave slot) => slot.Available && !slot.Declined;
    private bool Allows(Activity job) => _index.TryGetValue(job.ActionId, out int i) &&
        Open(_slots[i]) && _slots[i].Target == job.TargetId && Ready(_options[i]);

    private bool Ready(Opportunity action) => action.Step == null ||
        _facts![action.Goal.Id] == 0 && action.Step.Requires.All(c => _facts[c.Fact] == 1);

    private void Refresh()
    {
        _speech?.CancelPending();
        Ticket = _npc.CurrentToken == Guid.Empty ? 0 : Interlocked.Increment(ref _serial);
    }
    private bool Matches(long ticket) => !_closed && ticket != 0 && Ticket == ticket;

    // Cache membership only. Time, facts, needs, learned scores and target reservations are evaluated every tick.
    private Opportunity[] OpenChoices()
    {
        if (_open != null) return _open;
        int count = 0;
        foreach (var slot in _slots) if (Open(slot)) count++;
        if (count == _slots.Length) return _open = _options;
        if (count == 0) return _open = Array.Empty<Opportunity>();
        var choices = new Opportunity[count];
        int next = 0;
        for (int i = 0; i < _slots.Length; i++)
            if (Open(_slots[i])) choices[next++] = _options[i];
        return _open = choices;
    }

    /// <summary>Advance absolute simulation time. Busy agents keep the same ticket until the game responds.</summary>
    public bool Step(long tick)
    {
        if (_closed || tick < Tick) return false;
        _npc.AdvanceTo(tick);
        LastPlanBlock = PlanBlock.None;
        if (!_actionsEnabled || Ticket != 0) return true;
        var plan = _npc.Decide(OpenChoices(), _facts);
        if (_npc.TryStart(plan, _allows)) Refresh();
        else if (plan.Selected == null && plan.Impasses.Count != 0)
            LastPlanBlock = plan.Impasses.Values.Contains(PlanImpasse.BudgetExhausted)
                ? PlanBlock.BudgetExhausted : PlanBlock.NoRoute;
        return true;
    }

    public bool SetAvailable(string actionId, bool value)
    {
        if (_closed || !_index.TryGetValue(actionId, out int i)) return false;
        if (_slots[i].Available != value) _open = null;
        _slots[i].Available = value;
        if (!value && ActionIndex == i) Cancel(Ticket);
        return true;
    }

    /// <summary>Report a game observation. Predicted effects are never applied to the game or to future observations.</summary>
    public bool SetFact(string id, bool present)
    {
        if (_closed || _facts == null || string.IsNullOrEmpty(id) || !_facts.ContainsKey(id)) return false;
        _facts[id] = present ? 1 : 0;
        if (Ticket != 0 && !Ready(_options[ActionIndex])) Cancel(Ticket);
        return true;
    }

    public bool SetPriority(string actionId, int value)
    {
        if (_closed || !InRange(value) || !_index.TryGetValue(actionId, out int i)) return false;
        _slots[i].Priority = value;
        return true;
    }

    public bool AllowRetry(string actionId)
    {
        if (_closed || !_index.TryGetValue(actionId, out int i) || !_slots[i].Declined) return false;
        _slots[i].Declined = false;
        _open = null;
        return true;
    }

    /// <summary>Observation IDs increase per NPC. A repeated event cannot change the same relationship twice.</summary>
    public bool Observe(long eventId, string partner, int trustDelta) =>
        ObserveInteraction(eventId, partner, "interaction", trustDelta);

    public bool ObserveInteraction(long eventId, string partner, string kind, int trustDelta, string? emotion = null,
        int intensity = 0, int decayPerTick = 1, string? memoryKey = null) =>
        _recordInteractions && Record(eventId, partner, kind, trustDelta, emotion, intensity, decayPerTick, memoryKey);

    private bool Record(long eventId, string partner, string kind, int trustDelta, string? emotion,
        int intensity, int decayPerTick, string? memoryKey)
    {
        if (_closed || eventId < 1 || string.IsNullOrWhiteSpace(partner) || partner.IndexOf('\0') >= 0 ||
            string.IsNullOrWhiteSpace(kind) || kind.IndexOf('\0') >= 0 || !InRange(trustDelta) || intensity is < 0 or > 100 ||
            intensity > 0 && (string.IsNullOrWhiteSpace(emotion) || emotion!.Length > 32 || emotion != emotion.Trim() ||
                emotion.Any(char.IsControl) || emotion.Contains("<|") || emotion.Contains("|>") ||
                emotion.IndexOf('\u2028') >= 0 || emotion.IndexOf('\u2029') >= 0 || decayPerTick is < 1 or > 100)) return false;
        var fact = new Experience(eventId, Tick, partner, kind, Math.Max(Math.Abs(trustDelta), intensity), TargetId: Id);
        var feeling = _recordEmotions && intensity > 0 ? new EmotionChange(emotion!, intensity, decayPerTick) : null;
        try
        {
            return string.IsNullOrEmpty(memoryKey) ? _npc.Observe(fact, trustDelta, feeling)
                : _npc.Remember(memoryKey!, fact, trustDelta, feeling);
        }
        catch (ArgumentException) { return false; } // Reserved events and conflicting memory keys.
    }

    public bool Consent(long ticket, bool granted)
    {
        if (!Matches(ticket) || Phase != ActorPhase.AwaitingConsent) return false;
        int i = ActionIndex;
        bool accepted = granted ? _npc.TryApprove(_npc.CurrentToken, Allows) : _npc.TryCancel(_npc.CurrentToken, "declined");
        if (accepted && !granted)
        {
            _slots[i].Declined = true;
            _open = null;
        }
        Refresh();
        return accepted;
    }

    public bool Cancel(long ticket)
    {
        if (!Matches(ticket) || !_npc.TryCancel(_npc.CurrentToken)) return false;
        Refresh();
        return true;
    }

    /// <summary>Apply the game effect only on true. Failure can teach a negative result, cancellation never teaches.</summary>
    public bool Finish(long ticket, bool success, int rating = 0)
    {
        if (!Matches(ticket) || Phase != ActorPhase.Running || !InRange(rating) || !success && rating > 0) return false;
        bool finished = success ? _npc.TryComplete(_npc.CurrentToken, Allows) : _npc.TryFail(_npc.CurrentToken, "failed");
        Refresh();
        if (_learn && finished && rating != 0) _npc.LearnFrom(_npc.LastDeed!, rating);
        return finished;
    }

    private static StepSave? Binding(Opportunity job) => job.Step is not { } step ? null : new StepSave
    {
        Goal = job.Goal.Id, Cost = step.Cost,
        Requires = step.Requires.Select(r => r.Fact).OrderBy(f => f, StringComparer.Ordinal).ToArray(),
        Provides = step.Effects.Where(e => e.Value == 1).Select(e => e.Fact).OrderBy(f => f, StringComparer.Ordinal).ToArray(),
        Consumes = step.Effects.Where(e => e.Value == 0).Select(e => e.Fact).OrderBy(f => f, StringComparer.Ordinal).ToArray()
    };

    private static bool Same(StepSave? saved, StepSave? current) => saved == null ? current == null :
        current != null && saved.Goal == current.Goal && saved.Cost == current.Cost &&
        saved.Requires?.SequenceEqual(current.Requires) == true && saved.Provides?.SequenceEqual(current.Provides) == true &&
        saved.Consumes?.SequenceEqual(current.Consumes) == true;

    public ActorSave Capture() => new()
    {
        Version = Schema, Agent = _npc.Capture(_game),
        Facts = _facts == null ? null : new(_facts, StringComparer.Ordinal),
        Actions = _slots.Select((s, i) => new ActionSave
        {
            Step = Binding(_options[i]),
            Id = s.Id, Target = s.Target, Partner = s.Partner, NeedsConsent = s.NeedsConsent,
            Available = s.Available, Declined = s.Declined, Priority = s.Priority
        }).ToArray()
    };

    private void ReadSave(ActorSave save, ActorConfig config, string? need)
    {
        if (save.Version != Schema || save.Agent == null || save.Actions?.Length != _slots.Length)
            throw new InvalidDataException("Unknown component save or action set.");
        save.Agent.Validate(_game, config.Id);
        if (save.Facts?.Count != _facts?.Count) throw new InvalidDataException("Changed plan facts.");
        if (_facts != null)
            foreach (var fact in save.Facts!)
            {
                if (!_facts.ContainsKey(fact.Key) || fact.Value is not (0 or 1)) throw new InvalidDataException("Invalid plan fact.");
                _facts[fact.Key] = fact.Value;
            }
        var needs = save.Agent.Needs;
        if (need == null ? needs is { Count: > 0 } : needs?.Count != 1 || needs[0].Id != need || needs[0].Rise != config.RisePerTick)
            throw new InvalidDataException("Need configuration changed.");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var saved in save.Actions)
        {
            if (saved?.Id == null || !_index.TryGetValue(saved.Id, out int i) || !seen.Add(saved.Id))
                throw new InvalidDataException("Unknown or duplicate saved action.");
            var slot = _slots[i];
            if (!Same(saved.Step, Binding(_options[i])) || slot.Target != saved.Target || slot.Partner != saved.Partner || slot.NeedsConsent != saved.NeedsConsent ||
                saved.Declined && !slot.NeedsConsent || !InRange(saved.Priority))
                throw new InvalidDataException("Changed action binding.");
            slot.Available = saved.Available;
            slot.Declined = saved.Declined;
            slot.Priority = saved.Priority;
        }
        var execution = save.Agent.Execution;
        if (execution.Suspended != null || execution.Pending?.RequestedId != null ||
            execution.Current is { } job && (!Allows(job) || job.Policy != _options[_index[job.ActionId]].Policy ||
            job.Command != CommandResult.None || job.Phase == ActionPhase.RetryWait))
            throw new InvalidDataException("The saved job does not match a component action.");
    }

    public void Dispose()
    {
        if (_closed) return;
        _closed = true;
        _speech?.Close();
        _npc.Dispose();
        Ticket = 0;
    }
}
