using Npc.Autonomy;

namespace Npc.Engine;

/// <summary>Fields shared by the Unity inspector, Godot resources and the native client.</summary>
[Serializable]
public sealed class ActorConfig
{
    public string Game = "game";
    public string Id = "npc";
    public string Personality = "steady";
    public string Need = "";
    public int InitialNeed;
    public int RisePerTick;
    public bool FocusSearch = true;
    public int MaxSteps = 16;
    public int MaxStates = 64;
    public MemoryConfig[] Memories = Array.Empty<MemoryConfig>();
    public ActionConfig[] Actions = Array.Empty<ActionConfig>();
}

[Serializable]
public sealed class MemoryConfig
{
    public string Partner = "";
    public int TrustDelta;
}

[Serializable]
public sealed class ActionConfig
{
    public string Id = "";
    public string Target = "";
    public string Partner = "";
    public int Priority = 10;
    public int Affinity;
    public int Relief;
    public int Cooldown = 1;
    public bool NeedsConsent;
    public bool Available = true;
    // A nonempty goal names a fact to make true. Leave these fields empty for an ordinary action.
    public string Goal = "";
    public string[] Requires = Array.Empty<string>();
    public string[] Provides = Array.Empty<string>();
    public string[] Consumes = Array.Empty<string>();
    public int Cost = 1;
}

/// <summary>Game-owned save slot. Runtime reservations and callback tickets are never serialized.</summary>
public sealed class ActorSave
{
    public int Version { get; set; }
    public AgentSnapshot Agent { get; set; } = null!;
    public ActionSave[] Actions { get; set; } = null!;
    public Dictionary<string, int>? Facts { get; set; }
}

public sealed class ActionSave
{
    public string Id { get; set; } = null!;
    public string? Target { get; set; }
    public string? Partner { get; set; }
    public bool NeedsConsent { get; set; }
    public bool Available { get; set; }
    public bool Declined { get; set; }
    public int Priority { get; set; }
    public StepSave? Step { get; set; }
}

public sealed class StepSave
{
    public string Goal { get; set; } = null!;
    public int Cost { get; set; }
    public string[] Requires { get; set; } = null!;
    public string[] Provides { get; set; } = null!;
    public string[] Consumes { get; set; } = null!;
}

public enum ActorPhase { Idle, AwaitingConsent, Running }

/// <summary>Reason the last idle decision could not find a plan. None also covers waiting on a reservation.</summary>
public enum PlanBlock { None, NoRoute, BudgetExhausted }
