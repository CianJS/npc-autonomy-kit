using System;
using Npc.Autonomy;
using Npc.Engine;
using Npc.Memory;
using UnityEngine;
using UnityEngine.Events;

namespace Npc.Unity
{
    /// <summary>Use source as the owner key when several characters share a panel. Treat text as plain text.</summary>
    public interface INpcDialogueView
    {
        void Render(NpcDialogue source, string text, DialogueDisplayState display);
        void Clear(NpcDialogue source);
    }

    [AddComponentMenu("NPC Autonomy/NPC Dialogue"), RequireComponent(typeof(AutonomousNpc)), DisallowMultipleComponent]
    public sealed class NpcDialogue : MonoBehaviour
    {
        [Serializable]
        public sealed class PublicMemory
        {
            public string Kind;
            public string Description;
        }

        [Header("Presentation")]
        [Tooltip("A scene component or prefab implementing INpcDialogueView. An empty slot can use the built-in bubble.")]
        public MonoBehaviour View;
        public bool DefaultBubble = true;
        public Transform Anchor;
        public Texture2D Portrait;
        [Min(0)] public float VisibleSeconds = 5;
        public bool ShowModelIndicator = true;
        public bool ShowResponseTime;
        [Tooltip("For an existing text label. Disable rich text on the target. An empty string clears it.")]
        public UnityEvent<string> TextChanged = new UnityEvent<string>();
        public UnityEvent<string> SpeakerChanged = new UnityEvent<string>();

        [Header("Optional generation")]
        public bool EnableModel;
        public NpcLocalModel LocalModel;
        public bool WhileWorking;
        public string ListenerId = "player";
        public string ListenerName = "Player";
        public string Situation = "";
        [Tooltip("Only these descriptions of direct memories involving this listener may be used. Leave empty for none.")]
        public PublicMemory[] PublicMemories = Array.Empty<PublicMemory>();
        [Min(1)] public int TimeoutMilliseconds = 12000;

        public AutonomousNpc Character => character ? character : character = GetComponent<AutonomousNpc>();
        public Transform Origin => Anchor ? Anchor : transform;
        public string Speaker => Character.Speech.Profile.Name;
        public string Text { get; private set; } = "";
        public DialogueDisplayState Display { get; private set; }
        public bool Pending => waiting;
        public Func<Experience, string> DescribeMemory { get; set; }

        private readonly DialogueDisplaySettings settings = new DialogueDisplaySettings();
        private AutonomousNpc character;
        private MonoBehaviour target, template;
        private bool owned, waiting, visible, usingDefault;
        private float until;
        private ActorSpeech speech;
        private SpeechTurn turn, lastRequest;
        private DialogueService customService, activeService;
        private SpeechScene requested;

        // The caller retains ownership. Assign the same service to share a model across characters.
        public void SetService(DialogueService value)
        {
            if (customService == value) return;
            EndConversation();
            customService = value;
        }

        public void ShowLine(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) { Hide(); return; }
            if (!isActiveAndEnabled || !Character.isActiveAndEnabled) return;
            Hide();
            Show(text);
        }

        // Inspector hooks for buttons, input fields and action events.
        public void Ask(string input) => TryRequest(input);
        public void Speak(string situation)
        {
            Situation = situation;
            TryRequest();
        }

        private DialogueService Service => customService ?? (LocalModel ? LocalModel.Service : null);
        private string Describe(Experience memory)
        {
            if (DescribeMemory != null) return DescribeMemory(memory);
            foreach (var entry in PublicMemories)
                if (entry != null && entry.Kind == memory.Kind) return entry.Description;
            return null;
        }
        private SpeechScene Scene() => new SpeechScene(Character.Speech.Profile, ListenerId, ListenerName, Situation)
            { WhileWorking = WhileWorking };

        public bool TryRequest(string input = "")
        {
            if (!isActiveAndEnabled || !Character.isActiveAndEnabled || waiting || !EnableModel ||
                string.IsNullOrWhiteSpace(Situation) || string.IsNullOrWhiteSpace(ListenerId) ||
                ListenerId == Character.CharacterId || string.IsNullOrWhiteSpace(ListenerName)) return false;
            var service = Service;
            if (service == null) return false;
            var channel = Character.Speech;
            var scene = Scene();
            try
            {
                if (!channel.Request(scene, input, service, Describe, TimeoutMilliseconds)) return false;
            }
            catch (ArgumentException) { return false; }
            Hide();
            speech = channel;
            requested = scene;
            activeService = service;
            lastRequest = turn = channel.Turn;
            waiting = true;
            Render(true);
            return true;
        }

        private void Update()
        {
            if (!waiting && !visible) return;
            if (!Character.isActiveAndEnabled || turn != null && (!EnableModel || activeService != Service ||
                speech.Turn != turn || ListenerId != requested.Listener || ListenerName != requested.ListenerName ||
                Situation != requested.Situation || WhileWorking != requested.WhileWorking))
            {
                Hide();
                return;
            }
            if (waiting && speech.Ready)
            {
                waiting = false;
                if (!speech.TryPresent(requested, out var line)) { Hide(); return; }
                Show(line.Text);
                return;
            }
            if (visible && Time.unscaledTime >= until) { Hide(); return; }
            Render(false);
        }

        private void Show(string text)
        {
            Text = text;
            visible = true;
            until = VisibleSeconds > 0 ? Time.unscaledTime + VisibleSeconds : float.PositiveInfinity;
            Render(true);
            SpeakerChanged.Invoke(Speaker);
            TextChanged.Invoke(text);
        }

        private void Render(bool changed)
        {
            settings.ShowModelIndicator = ShowModelIndicator;
            settings.ShowResponseTime = ShowResponseTime;
            var next = turn?.GetDisplay(settings) ?? default;
            bool replace = template != View || usingDefault != (!View && DefaultBubble) ||
                !target && (View || DefaultBubble);
            if (!changed && !replace && next.Equals(Display)) return;
            Display = next;
            if (replace)
            {
                ReleaseView();
                template = View;
                if (View && View is INpcDialogueView)
                {
                    owned = !View.gameObject.scene.IsValid();
                    target = owned ? Instantiate(View, transform) : View;
                }
                else if (!View && DefaultBubble)
                {
                    target = gameObject.AddComponent<NpcBubble>();
                    owned = usingDefault = true;
                }
            }
            if (target) ((INpcDialogueView)target).Render(this, Text, next);
        }

        public void Hide()
        {
            if (!waiting && !visible && turn == null) return;
            if (waiting && speech.Turn == turn) speech.CancelPending();
            waiting = false;
            requested = null;
            turn = null;
            activeService = null;
            Display = default;
            Text = "";
            bool clearText = visible;
            visible = false;
            if (target) ((INpcDialogueView)target).Clear(this);
            if (!clearText) return;
            TextChanged.Invoke("");
            SpeakerChanged.Invoke("");
        }

        public void EndConversation()
        {
            Hide();
            if (speech != null && (speech.Turn == null || speech.Turn == lastRequest)) speech.EndConversation();
            lastRequest = null;
            speech = null;
        }

        private void ReleaseView()
        {
            if (target)
            {
                ((INpcDialogueView)target).Clear(this);
                if (owned)
                {
                    if (target.gameObject == gameObject) Destroy(target);
                    else Destroy(target.gameObject);
                }
            }
            target = template = null;
            owned = usingDefault = false;
        }

        private void OnDisable() => EndConversation();
        private void OnDestroy() => ReleaseView();
    }
}
