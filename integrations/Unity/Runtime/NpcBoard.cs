using Npc.Autonomy;
using UnityEngine;

namespace Npc.Unity
{
    [AddComponentMenu("NPC Autonomy/NPC Board"), DisallowMultipleComponent]
    public sealed class NpcBoard : MonoBehaviour
    {
        internal WorkBoard Reservations { get; } = new WorkBoard();
    }
}
