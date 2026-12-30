using Npc.Autonomy;
using UnityEngine;

namespace Npc.Unity
{
    /// <summary>Dependency-free world bubble. Assign a scene component or save a styled one as a prefab.</summary>
    [AddComponentMenu("NPC Autonomy/NPC Bubble")]
    public sealed class NpcBubble : MonoBehaviour, INpcDialogueView
    {
        public Camera WorldCamera;
        public Font Typeface;
        public Color Background = new Color32(23, 30, 44, 242);
        public Color Accent = new Color32(119, 232, 198, 255);
        public Color Foreground = new Color32(250, 251, 255, 255);
        [Range(12, 36)] public int TextSize = 17;
        [Range(160, 640)] public int MaxWidth = 350;
        public Vector2 Offset = new Vector2(0, 20);
        private NpcDialogue owner;
        private string speaker, message, status;
        private bool generating;
        private GUIStyle body, title, badge;

        public void Render(NpcDialogue source, string text, DialogueDisplayState display)
        {
            var previous = owner;
            owner = source;
            if (previous && previous != source) previous.Hide();
            if (owner != source) return;
            speaker = source.Speaker;
            message = text;
            generating = display.Indicator == ModelIndicator.Generating;
            status = display.Indicator == ModelIndicator.Generated ? "Local AI" : "";
            if (display.ResponseMilliseconds is long ms) status += (status == "" ? "" : "  ") + ms + " ms";
            enabled = generating || text.Length != 0;
        }

        public void Clear(NpcDialogue source)
        {
            if (owner != source) return;
            owner = null;
            speaker = message = status = null;
            enabled = false;
        }

        private static void Fill(Rect rect, Color tint)
        {
            GUI.color = tint;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
        }

        private void OnGUI()
        {
            if (!owner || Event.current.type != EventType.Repaint) return;
            var cam = WorldCamera ? WorldCamera : Camera.main;
            if (!cam) return;
            var at = cam.WorldToScreenPoint(owner.Origin.position);
            if (at.z <= 0 || at.x < 0 || at.x > Screen.width || at.y < 0 || at.y > Screen.height) return;
            if (body == null)
            {
                body = new GUIStyle(GUI.skin.label) { richText = false, wordWrap = true, padding = new RectOffset() };
                if (Typeface) body.font = Typeface;
                title = new GUIStyle(body) { fontStyle = FontStyle.Bold, wordWrap = false, clipping = TextClipping.Clip };
                badge = new GUIStyle(title) { fontStyle = FontStyle.Normal, alignment = TextAnchor.MiddleRight };
            }
            int px = Mathf.Max(12, TextSize);
            body.fontSize = px;
            title.fontSize = Mathf.Max(12, px - 2);
            badge.fontSize = Mathf.Max(11, px - 4);
            title.normal.textColor = badge.normal.textColor = Accent;
            body.normal.textColor = Foreground;
            var chip = generating ? "Local AI" + new string('.', 1 + (int)(Time.unscaledTime * 3) % 3) : status;
            float chipWidth = chip == "" ? 0 : badge.CalcSize(new GUIContent(chip)).x + 10;
            float portrait = owner.Portrait ? px * 2.5f : 0;
            float inset = portrait > 0 ? portrait + 26 : 16;
            float width = Mathf.Min(MaxWidth, Screen.width - 16);
            float textWidth = width - inset - 16;
            if (textWidth < 24) return;
            float header = title.lineHeight + 5;
            var line = new GUIContent(message);
            float textHeight = message.Length == 0 ? 0 : body.CalcHeight(line, textWidth);
            float height = 22 + Mathf.Max(header + textHeight, portrait);
            float x = Mathf.Clamp(at.x + Offset.x - width / 2, 8, Screen.width - width - 8);
            float y = Mathf.Clamp(Screen.height - at.y - Offset.y - height, 8, Mathf.Max(8, Screen.height - height - 8));
            Color saved = GUI.color;
            Fill(new Rect(x + 2, y + 4, width, height), new Color(0, 0, 0, .25f));
            Fill(new Rect(x, y, width, height), Background);
            Fill(new Rect(x, y + 9, 3, height - 18), Accent);
            GUI.color = Color.white;
            if (owner.Portrait) GUI.DrawTexture(new Rect(x + 14, y + 11, portrait, portrait), owner.Portrait, ScaleMode.ScaleToFit);
            GUI.Label(new Rect(x + inset, y + 11, Mathf.Max(0, textWidth - chipWidth), header), speaker, title);
            GUI.Label(new Rect(x + inset, y + 9, textWidth, header), chip, badge);
            if (textHeight > 0) GUI.Label(new Rect(x + inset, y + 11 + header, textWidth, textHeight), line, body);
            GUI.color = saved;
        }
    }
}
