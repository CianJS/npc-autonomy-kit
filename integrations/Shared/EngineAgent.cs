using Npc.Autonomy;
using Npc.Decision;
using Npc.Execution;
using Npc.Memory;

namespace Npc.Engine;

/// <summary>Call on the game thread. The host confirms real completion, including instantaneous actions.</summary>
public sealed class EngineAgent : IDisposable
{
    private const int Schema = 1;
    private readonly string _game;
    private readonly NpcAgent _npc;
    private readonly Opportunity[] _options;
    private readonly Dictionary<string, int> _index = new(StringComparer.Ordinal);
    private readonly ActionSave[] _slots;
    private static long _serial = BitConverter.ToInt64(Guid.NewGuid().ToByteArray(), 0) & 0x3fffffffffffffff;
    private bool _closed;

    public string Id => _npc.Id;
    public long Tick => _npc.Tick;
    public long LastEventId => _npc.Journal.LastId;
    public int NeedLevel => _npc.Needs.Count == 0 ? 0 : _npc.Needs[0].Level;
    public long Ticket { get; private set; }
    public int ActionIndex => Ticket == 0 ? -1 : _index[_npc.Execution.Current!.ActionId];
    public string ActionId => Ticket == 0 ? "" : _npc.Execution.Current!.ActionId;
    public ActorPhase Phase => Ticket == 0 ? ActorPhase.Idle :
        _npc.Execution.Current!.Phase == ActionPhase.AwaitingConsent ? ActorPhase.AwaitingConsent : ActorPhase.Running;

    public EngineAgent(ActorConfig config, WorkBoard? board = null, ActorSave? save = null)
    {
        if (config == null) throw new ArgumentNullException(nameof(config));
        _game = Required(config.Game);
        string id = Required(config.Id);
        string? need = Optional(config.Need);
        if (config.Actions == null || config.Actions.Length == 0 || config.Memories == null ||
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
            _options[i] = new Opportunity(key, slot.Target, new Goal(key, 0),
                _ => Open(slot) ? Evaluation.Allow(slot.Priority, "available") : Evaluation.Block("closed"), policy)
            {
                Partner = slot.Partner,
                Qualities = a.Affinity == 0 ? null : new Dictionary<string, int> { [key] = 100 }
            };
        }

        var persona = new Persona(id, "natural", new Trait(config.Personality, interests));
        if (save == null)
        {
            Need[] needs = need == null ? Array.Empty<Need>() : new[] { new Need(need, Level: config.InitialNeed, Rise: config.RisePerTick) };
            _npc = new NpcAgent(id, needs, board: board);
            foreach (var memory in config.Memories)
                if (memory == null || !Observe(LastEventId + 1, memory.Partner, memory.TrustDelta))
                    throw new ArgumentException("Invalid starting memory.");
        }
        else
        {
            ReadSave(save, config, need);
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
        Open(_slots[i]) && _slots[i].Target == job.TargetId;

    private void Refresh() => Ticket = _npc.CurrentToken == Guid.Empty ? 0 : Interlocked.Increment(ref _serial);
    private bool Matches(long ticket) => !_closed && ticket != 0 && Ticket == ticket;

    /// <summary>Advance absolute simulation time. Busy agents keep the same ticket until the game responds.</summary>
    public bool Step(long tick)
    {
        if (_closed || tick < Tick) return false;
        _npc.AdvanceTo(tick);
        if (Ticket != 0) return true;
        var plan = _npc.Decide(_options);
        if (_npc.TryStart(plan, Allows)) Refresh();
        return true;
    }

    public bool SetAvailable(string actionId, bool value)
    {
        if (_closed || !_index.TryGetValue(actionId, out int i)) return false;
        _slots[i].Available = value;
        if (!value && ActionIndex == i) Cancel(Ticket);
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
        return true;
    }

    /// <summary>Observation IDs increase per NPC. A repeated event cannot change the same relationship twice.</summary>
    public bool Observe(long eventId, string partner, int trustDelta)
    {
        if (_closed || eventId < 1 || string.IsNullOrWhiteSpace(partner) || partner.IndexOf('\0') >= 0 || !InRange(trustDelta)) return false;
        return _npc.Observe(new Experience(eventId, Tick, partner, "interaction", Math.Abs(trustDelta), TargetId: Id), trustDelta);
    }

    public bool Consent(long ticket, bool granted)
    {
        if (!Matches(ticket) || Phase != ActorPhase.AwaitingConsent) return false;
        int i = ActionIndex;
        bool accepted = granted ? _npc.TryApprove(_npc.CurrentToken, Allows) : _npc.TryCancel(_npc.CurrentToken, "declined");
        if (accepted && !granted) _slots[i].Declined = true;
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
        if (finished && rating != 0) _npc.LearnFrom(_npc.LastDeed!, rating);
        return finished;
    }

    public ActorSave Capture() => new()
    {
        Version = Schema, Agent = _npc.Capture(_game),
        Actions = _slots.Select(s => new ActionSave
        {
            Id = s.Id, Target = s.Target, Partner = s.Partner, NeedsConsent = s.NeedsConsent,
            Available = s.Available, Declined = s.Declined, Priority = s.Priority
        }).ToArray()
    };

    private void ReadSave(ActorSave save, ActorConfig config, string? need)
    {
        if (save.Version != Schema || save.Agent == null || save.Actions?.Length != _slots.Length)
            throw new InvalidDataException("Unknown component save or action set.");
        save.Agent.Validate(_game, config.Id);
        var needs = save.Agent.Needs;
        if (need == null ? needs is { Count: > 0 } : needs?.Count != 1 || needs[0].Id != need || needs[0].Rise != config.RisePerTick)
            throw new InvalidDataException("Need configuration changed.");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var saved in save.Actions)
        {
            if (saved?.Id == null || !_index.TryGetValue(saved.Id, out int i) || !seen.Add(saved.Id))
                throw new InvalidDataException("Unknown or duplicate saved action.");
            var slot = _slots[i];
            if (slot.Target != saved.Target || slot.Partner != saved.Partner || slot.NeedsConsent != saved.NeedsConsent ||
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
        _npc.Dispose();
        Ticket = 0;
    }
}
