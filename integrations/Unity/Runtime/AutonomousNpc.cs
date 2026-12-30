using System;
using System.IO;
using Newtonsoft.Json;
using Npc.Engine;
using UnityEngine;
using UnityEngine.Events;

namespace Npc.Unity
{
    [AddComponentMenu("NPC Autonomy/Autonomous NPC"), DisallowMultipleComponent]
    public sealed class AutonomousNpc : MonoBehaviour
    {
        [Serializable]
        public sealed class ActionEvent : UnityEvent<string, long> { }

        public ActorConfig Profile = new ActorConfig();
        [Tooltip("Assign the same board to NPCs competing for targets in this world.")]
        public NpcBoard Board;
        [Tooltip("Zero uses Step from the game's simulation clock.")]
        [Min(0)] public float SecondsPerTick = 1;
        public ActionEvent ConsentRequested = new ActionEvent();
        public ActionEvent ActionStarted = new ActionEvent();
        public ActionEvent ActionCancelled = new ActionEvent();

        private EngineAgent actor;
        private bool restoreFailed;
        private long notified;
        private float elapsed;

        public long Ticket => actor?.Ticket ?? 0;
        public long Tick => actor?.Tick ?? 0;
        public long LastEventId => Actor.LastEventId;
        public int NeedLevel => Actor.NeedLevel;
        public ActorPhase Phase => actor?.Phase ?? ActorPhase.Idle;
        public PlanBlock LastPlanBlock => actor?.LastPlanBlock ?? PlanBlock.None;
        public string ActionId => actor?.ActionId ?? "";
        private EngineAgent Actor => actor ??= restoreFailed
            ? throw new InvalidOperationException("Retry LoadJson before using this component.")
            : new EngineAgent(Profile, Board?.Reservations);

        // Restore before starting the clock. Recheck world availability before the first Step.
        public void LoadJson(string json)
        {
            if (actor != null) throw new InvalidOperationException("Restore into a new component before use.");
            // A rejected save must never turn into a fresh game on the next tick.
            restoreFailed = true;
            var save = JsonConvert.DeserializeObject<ActorSave>(json, new JsonSerializerSettings
            {
                TypeNameHandling = TypeNameHandling.None, CheckAdditionalContent = true, MaxDepth = 64
            });
            actor = new EngineAgent(Profile, Board?.Reservations, save ?? throw new InvalidDataException("Missing NPC data."));
            restoreFailed = false;
        }

        public string CaptureJson() => JsonConvert.SerializeObject(Actor.Capture());

        private void Update()
        {
            if (restoreFailed || SecondsPerTick <= 0) return;
            elapsed += Time.deltaTime;
            if (elapsed < SecondsPerTick) return;
            elapsed = 0; // One decision at most per frame, even after a stall.
            try { Step(Tick + 1); }
            catch { SecondsPerTick = 0; throw; }
        }

        public bool Step(long tick)
        {
            if (!isActiveAndEnabled || restoreFailed || !Actor.Step(tick)) return false;
            Notify();
            return true;
        }

        public bool Consent(long ticket, bool granted)
        {
            if (actor == null || !actor.Consent(ticket, granted)) return false;
            Notify();
            return true;
        }

        private void Notify()
        {
            if (Ticket == 0 || notified == Ticket) return;
            notified = Ticket;
            (Phase == ActorPhase.AwaitingConsent ? ConsentRequested : ActionStarted).Invoke(ActionId, Ticket);
        }

        public bool Finish(long ticket, bool success, int rating = 0) =>
            actor != null && actor.Finish(ticket, success, rating);

        public bool Cancel(long ticket)
        {
            string id = ActionId;
            if (actor == null || !actor.Cancel(ticket)) return false;
            ActionCancelled.Invoke(id, ticket);
            return true;
        }

        public bool SetAvailable(string id, bool value)
        {
            long previous = Ticket;
            if (!Actor.SetAvailable(id, value)) return false;
            if (previous != 0 && Ticket == 0) ActionCancelled.Invoke(id, previous);
            return true;
        }

        public bool SetPriority(string id, int priority) => Actor.SetPriority(id, priority);
        public bool SetFact(string id, bool present)
        {
            long previous = Ticket;
            string action = ActionId;
            if (!Actor.SetFact(id, present)) return false;
            if (previous != 0 && Ticket == 0) ActionCancelled.Invoke(action, previous);
            return true;
        }
        public bool AllowRetry(string id) => Actor.AllowRetry(id);
        public bool Observe(long eventId, string partner, int trustDelta) => Actor.Observe(eventId, partner, trustDelta);

        private void OnDisable()
        {
            elapsed = 0;
            if (Ticket != 0) Cancel(Ticket);
        }

        private void OnDestroy() => actor?.Dispose();
    }
}
