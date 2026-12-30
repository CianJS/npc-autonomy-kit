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

        [Tooltip("Optional shared defaults. Id and a nonempty Display Name remain local to this character.")]
        public NpcProfile Template;
        public ActorConfig Profile = new ActorConfig();
        [Tooltip("Assign the same board to NPCs competing for targets in this world.")]
        public NpcBoard Board;
        [Tooltip("Zero uses Step from the game's simulation clock.")]
        [Min(0)] public float SecondsPerTick = 1;
        [Tooltip("Optional game component implementing INpcActionExecutor, or an NPC Action Relay.")]
        public MonoBehaviour ActionExecutor;
        public ActionEvent ConsentRequested = new ActionEvent();
        public ActionEvent ActionStarted = new ActionEvent();
        public ActionEvent ActionCancelled = new ActionEvent();

        private EngineAgent actor;
        private bool restoreFailed;
        private long notified;
        private float elapsed;
        private MonoBehaviour runningExecutor;
        private ActorConfig Settings => Template ? Template.Settings.ForCharacter(Profile.Id, Profile.DisplayName) : Profile;

        public string CharacterId => Actor.Id;
        public ActorSpeech Speech => Actor.Speech;
        public long Ticket => actor?.Ticket ?? 0;
        public long Tick => actor?.Tick ?? 0;
        public long LastEventId => Actor.LastEventId;
        public int NeedLevel => Actor.NeedLevel;
        public ActorPhase Phase => actor?.Phase ?? ActorPhase.Idle;
        public PlanBlock LastPlanBlock => actor?.LastPlanBlock ?? PlanBlock.None;
        public string ActionId => actor?.ActionId ?? "";
        private EngineAgent Actor => actor ??= restoreFailed
            ? throw new InvalidOperationException("Retry LoadJson before using this component.")
            : new EngineAgent(Settings, Board?.Reservations);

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
            actor = new EngineAgent(Settings, Board?.Reservations, save ?? throw new InvalidDataException("Missing NPC data."));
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
            string id = ActionId;
            long token = Ticket;
            if (Phase == ActorPhase.AwaitingConsent) { ConsentRequested.Invoke(id, token); return; }
            ActionStarted.Invoke(id, token);
            // A listener can finish or replace the job synchronously.
            if (Ticket != token || !ActionExecutor) return;
            if (ActionExecutor is not INpcActionExecutor executor || !ActionExecutor.isActiveAndEnabled)
            {
                Debug.LogError("Assign an enabled INpcActionExecutor or clear Action Executor.", this);
                Cancel(token);
                return;
            }
            runningExecutor = ActionExecutor;
            executor.StartAction(this, id, token);
        }

        public bool Finish(long ticket, bool success, int rating = 0)
        {
            if (actor == null || !actor.Finish(ticket, success, rating)) return false;
            runningExecutor = null;
            return true;
        }

        private void Cancelled(string id, long ticket)
        {
            var owner = runningExecutor;
            runningExecutor = null;
            if (owner) ((INpcActionExecutor)owner).CancelAction(this, id, ticket);
            ActionCancelled.Invoke(id, ticket);
        }

        public bool Cancel(long ticket)
        {
            string id = ActionId;
            if (actor == null || !actor.Cancel(ticket)) return false;
            Cancelled(id, ticket);
            return true;
        }

        public bool SetAvailable(string id, bool value)
        {
            long previous = Ticket;
            if (!Actor.SetAvailable(id, value)) return false;
            if (previous != 0 && Ticket == 0) Cancelled(id, previous);
            return true;
        }

        public bool SetPriority(string id, int priority) => Actor.SetPriority(id, priority);
        public bool SetFact(string id, bool present)
        {
            long previous = Ticket;
            string action = ActionId;
            if (!Actor.SetFact(id, present)) return false;
            if (previous != 0 && Ticket == 0) Cancelled(action, previous);
            return true;
        }
        public bool AllowRetry(string id) => Actor.AllowRetry(id);
        public bool Observe(long eventId, string partner, int trustDelta) => Actor.Observe(eventId, partner, trustDelta);
        public bool ObserveInteraction(long eventId, string partner, string kind, int trustDelta, string emotion = null,
            int intensity = 0, int decayPerTick = 1, string memoryKey = null) =>
            Actor.ObserveInteraction(eventId, partner, kind, trustDelta, emotion, intensity, decayPerTick, memoryKey);

        private void OnDisable()
        {
            elapsed = 0;
            actor?.CancelSpeech();
            if (Ticket != 0) Cancel(Ticket);
        }

        private void OnDestroy() => actor?.Dispose();
    }
}
