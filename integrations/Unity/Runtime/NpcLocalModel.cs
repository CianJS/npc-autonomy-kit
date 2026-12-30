using Npc.Autonomy;
using UnityEngine;

namespace Npc.Unity
{
    /// <summary>Drag one scene model onto multiple speakers. The game owns the loopback server.</summary>
    [AddComponentMenu("NPC Autonomy/NPC Local Model"), DisallowMultipleComponent]
    public sealed class NpcLocalModel : MonoBehaviour
    {
        [Range(1, 65535)] public int Port = 18083;
#if NPC_LOCAL_LLM
        private Npc.LocalLlm.LlamaCppModel client;
        private DialogueService service;
        private int connectedPort;
        public bool Installed => true;
        internal DialogueService Service
        {
            get
            {
                if (!isActiveAndEnabled || Port < 1 || Port > 65535) return null;
                if (service != null && Port != connectedPort) Disconnect();
                if (service == null)
                {
                    client = new Npc.LocalLlm.LlamaCppModel(Port);
                    connectedPort = Port;
                    service = new DialogueService(client);
                }
                return service;
            }
        }
        private void OnDisable() => Disconnect();
        private void Disconnect()
        {
            service = null;
            client?.Dispose();
            client = null;
        }
#else
        public bool Installed => false;
        internal DialogueService Service => null;
#endif
    }
}
