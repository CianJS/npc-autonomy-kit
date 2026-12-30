using System;
using UnityEngine;
using UnityEngine.Events;

namespace Npc.Unity
{
    /// <summary>Keep the supplied ticket with asynchronous work. Complete only that ticket.</summary>
    public interface INpcActionExecutor
    {
        void StartAction(AutonomousNpc actor, string actionId, long ticket);
        void CancelAction(AutonomousNpc actor, string actionId, long ticket);
    }

    [AddComponentMenu("NPC Autonomy/NPC Action Relay")]
    public sealed class NpcActionRelay : MonoBehaviour, INpcActionExecutor
    {
        [Serializable] public sealed class TicketEvent : UnityEvent<long> { }

        [Serializable]
        public sealed class Binding
        {
            public string ActionId;
            public TicketEvent Started = new TicketEvent();
            public TicketEvent Cancelled = new TicketEvent();
        }

        public Binding[] Bindings = Array.Empty<Binding>();

        public void StartAction(AutonomousNpc actor, string actionId, long ticket)
        {
            var binding = Array.Find(Bindings, b => b != null && b.ActionId == actionId);
            if (binding != null) { binding.Started.Invoke(ticket); return; }
            Debug.LogWarning("NPC Action Relay has no binding for " + actionId, this);
            actor.Cancel(ticket);
        }

        public void CancelAction(AutonomousNpc actor, string actionId, long ticket)
        {
            Array.Find(Bindings, b => b != null && b.ActionId == actionId)?.Cancelled.Invoke(ticket);
        }
    }
}
