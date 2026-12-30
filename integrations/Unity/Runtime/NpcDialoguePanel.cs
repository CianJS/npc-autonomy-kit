using Npc.Autonomy;
using UnityEngine;
using UnityEngine.Events;

namespace Npc.Unity
{
    /// <summary>Bind a single set of UnityEvents on the game's conversation panel, then share it between characters.</summary>
    [AddComponentMenu("NPC Autonomy/NPC Dialogue Panel"), DisallowMultipleComponent]
    public sealed class NpcDialoguePanel : MonoBehaviour, INpcDialogueView
    {
        public UnityEvent<string> SpeakerChanged = new UnityEvent<string>();
        public UnityEvent<string> TextChanged = new UnityEvent<string>();
        public UnityEvent<string> StatusChanged = new UnityEvent<string>();
        public UnityEvent<Texture2D> PortraitChanged = new UnityEvent<Texture2D>();
        public UnityEvent<bool> VisibilityChanged = new UnityEvent<bool>();
        public NpcDialogue Current { get; private set; }

        public void Render(NpcDialogue source, string text, DialogueDisplayState display)
        {
            var previous = Current;
            Current = source;
            if (previous && previous != source) previous.Hide();
            if (Current != source) return;
            string status = display.Indicator == ModelIndicator.Generating ? "Local AI …" :
                display.Indicator == ModelIndicator.Generated ? "Local AI" : "";
            if (display.ResponseMilliseconds is long ms) status += (status == "" ? "" : "  ") + ms + " ms";
            bool show = text.Length > 0 || status.Length > 0;
            Publish(show, show ? source.Speaker : "", text, status, show ? source.Portrait : null);
        }

        public void Clear(NpcDialogue source)
        {
            if (Current != source) return;
            Current = null;
            Publish(false, "", "", "", null);
        }

        private void Publish(bool show, string speaker, string text, string status, Texture2D portrait)
        {
            SpeakerChanged.Invoke(speaker);
            TextChanged.Invoke(text);
            StatusChanged.Invoke(status);
            PortraitChanged.Invoke(portrait);
            VisibilityChanged.Invoke(show);
        }
    }
}
