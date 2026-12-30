#nullable enable
using System;
using System.Runtime.CompilerServices;
using Godot;
using Npc.Adapters;
using Npc.Autonomy;
using Npc.Engine;

namespace Npc.GodotBridge;

public partial class NpcBridge : RefCounted
{
    private static readonly ConditionalWeakTable<Node, WorkBoard> Boards = new();
    private EngineAgent? actor;

    public bool Open(string profile, string save, Node? board)
    {
        if (actor != null) return false;
        try
        {
            actor = new EngineAgent(ProfileJson.ReadProfile(profile),
                board == null ? null : Boards.GetValue(board, _ => new WorkBoard()),
                save == "" ? null : ProfileJson.ReadSave(save));
            return true;
        }
        catch (Exception e) when (e is ArgumentException or System.IO.InvalidDataException or System.Text.Json.JsonException)
        {
            GD.PushError("Could not initialize NPC. Check profile, save and target ownership. " + e.GetType().Name);
            return false;
        }
    }

    public string Capture() => ProfileJson.Save(actor!);
    public long Ticket() => actor!.Ticket;
    public long SimTick() => actor!.Tick;
    public long LastEvent() => actor!.LastEventId;
    public string ActionId() => actor!.ActionId;
    public int Phase() => (int)actor!.Phase;
    public int LastPlanBlock() => (int)actor!.LastPlanBlock;
    public int NeedLevel() => actor!.NeedLevel;
    public bool Step(long tick) => actor!.Step(tick);
    public bool Consent(long ticket, bool granted) => actor!.Consent(ticket, granted);
    public bool Finish(long ticket, bool success, int rating) => actor!.Finish(ticket, success, rating);
    public bool Cancel(long ticket) => actor!.Cancel(ticket);
    public bool SetAvailable(string action, bool value) => actor!.SetAvailable(action, value);
    public bool SetFact(string id, bool present) => actor!.SetFact(id, present);
    public bool SetPriority(string action, int value) => actor!.SetPriority(action, value);
    public bool AllowRetry(string action) => actor!.AllowRetry(action);
    public bool Observe(long eventId, string partner, int trustDelta) => actor!.Observe(eventId, partner, trustDelta);
    public bool Interaction(long eventId, string partner, string kind, int trust, string emotion,
        int intensity, int decay, string key) =>
        actor!.ObserveInteraction(eventId, partner, kind, trust, emotion, intensity, decay, key);

    private readonly DialogueDisplaySettings display = new() { ShowResponseTime = true };
    private SpeechScene? scene;
    public string Speaker() => actor!.Speech.Profile.Name;
    public int Indicator() => (int)actor!.Speech.GetDisplay(display).Indicator;
    public long ResponseTime() => actor!.Speech.GetDisplay(display).ResponseMilliseconds ?? -1;
    public bool Pending() => actor!.Speech.Pending;
    public bool ReadyToSpeak() => actor!.Speech.Ready;
    public bool Request(Node model, string listener, string displayName, string situation, string input,
        bool whileWorking, int timeout, Callable describe)
    {
        if (model is not NpcLocalModel provider || provider.Service is not { } service) return false;
        var speech = actor!.Speech;
        var request = new SpeechScene(speech.Profile, listener, displayName, situation) { WhileWorking = whileWorking };
        try
        {
            if (!speech.Request(request, input, service, e => describe.Call(e.Kind).AsString(), timeout)) return false;
            scene = request;
            return true;
        }
        catch (ArgumentException) { return false; }
    }

    public string Present(string listener, string displayName, string situation, bool whileWorking)
    {
        if (scene == null || !ReadyToSpeak()) return "";
        var current = scene with { Listener = listener, ListenerName = displayName, Situation = situation, WhileWorking = whileWorking };
        scene = null;
        return actor!.Speech.TryPresent(current, out var line) ? line!.Text : "";
    }

    public void EndConversation()
    {
        scene = null;
        actor?.EndConversation();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) actor?.Dispose();
        base.Dispose(disposing);
    }
}
