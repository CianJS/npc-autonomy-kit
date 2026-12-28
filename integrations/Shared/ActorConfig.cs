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
}

/// <summary>Game-owned save slot. Runtime reservations and callback tickets are never serialized.</summary>
public sealed class ActorSave
{
    public int Version { get; set; }
    public AgentSnapshot Agent { get; set; } = null!;
    public ActionSave[] Actions { get; set; } = null!;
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
}

public enum ActorPhase { Idle, AwaitingConsent, Running }
