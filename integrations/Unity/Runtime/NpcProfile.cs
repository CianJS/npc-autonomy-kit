using Npc.Engine;
using UnityEngine;

namespace Npc.Unity
{
    [CreateAssetMenu(menuName = "NPC Autonomy/Character Profile")]
    public sealed class NpcProfile : ScriptableObject
    {
        [Tooltip("Shared defaults. Each Autonomous NPC supplies its own fixed Id.")]
        public ActorConfig Settings = new ActorConfig();
    }
}
