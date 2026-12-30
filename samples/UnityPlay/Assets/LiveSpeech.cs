using System;
using System.Threading;
using System.Threading.Tasks;
using Npc.Autonomy;
using Npc.LocalLlm;
using Npc.Engine;
using Newtonsoft.Json;
using UnityEngine;
using Stopwatch = System.Diagnostics.Stopwatch;
using T = UnityEngine.Transform;

public partial class Demo
{
    // This observer calls the real client exactly once. It never provides text of its own.
    sealed class ObservedClient : IDialogueModel
    {
        readonly IDialogueModel client;
        public string returned;
        public int calls, choices;
        public long elapsedMs;
        public ObservedClient(IDialogueModel value) { client = value; }
        public async Task<string> GenerateAsync(DialoguePrompt prompt, CancellationToken ct)
        {
            var timer = Stopwatch.StartNew();
            calls++;
            choices = prompt.Choices.Count + (prompt.Lines?.Count ?? 0);
            try
            {
                returned = await client.GenerateAsync(prompt, ct).ConfigureAwait(false);
                return returned;
            }
            finally { elapsedMs = timer.ElapsedMilliseconds; }
        }
    }
    // Input data shared with the text-only reproducer. No line templates or alternatives.
    sealed class Talk
    {
        [JsonProperty] public string game, actor, action, cause, other, input, situation, intent, topic, form, mood;
        [JsonProperty] public bool replyToPlayer, firstPerson;
        [JsonProperty] public int trustDelta;
        [JsonProperty] public SpeechProfile profile;
        public string name => profile.Name;
    }
    Talk dialogueFor(string key)
    {
        var data = JsonConvert.DeserializeObject<Talk[]>(Resources.Load<TextAsset>("Dialogue").text);
        var item = Array.Find(data, t => t.game == key);
        if (item == null || item.actor != npc.Profile.Id) throw new ArgumentException("Unknown speaker " + key);
        return item;
    }
    LlamaCppModel client;
    ObservedClient observed;
    DialogueService service;
    ActorSpeech voice;
    Conversation chat;
    SpeechTurn pending, presented;
    readonly DialogueDisplaySettings measureTime = new() { ShowResponseTime = true };
    Talk story;
    readonly Stopwatch turnTimer = new Stopwatch();
    long ticketForSpeech, presentMs;
    int firstReply, waitingFrames, firstWait;
    string reply, source, spokenAction;
    T actorFace, otherFace;
    bool withVoice => client != null;
    void configureVoice()
    {
        if (!int.TryParse(arg("-speechPort"), out var port) || port == 0) return;
        client = new LlamaCppModel(port, singleSentence: true);
        Debug.Log($"LOCAL_CLIENT address=loopback singleSentence=true {typeof(LlamaCppModel).Assembly.FullName} {typeof(NpcAgent).Assembly.FullName}");
    }
    void closeConversation()
    {
        voice?.EndConversation();
        ticketForSpeech = 0;
        actorFace = otherFace = null;
        voice = null; pending = presented = null; chat = null;
        reply = source = spokenAction = null;
        waitingFrames = 0; firstWait = firstReply = -1; presentMs = 0;
        turnTimer.Reset();
    }
    void openConversation()
    {
        observed = new ObservedClient(client);
        service = new DialogueService(observed, cacheCapacity: 0);
        string custom = arg("-ask");
        if (custom.Length > 0 && games.Length == 1 && story.replyToPlayer && custom.Length <= 40) story.input = custom;
        voice = npc.Speech;
        chat = new Conversation(npc.CharacterId, "player");
        buildSpeechHud();
    }
    // Both the game ticket and the shared character's live action must still match.
    SpeechScene speechScene()
    {
        bool valid = !done && changed && act == spokenAction && ticketForSpeech == active && npc.Ticket == active;
        return new SpeechScene(voice.Profile, "player", story.other, story.situation, valid, story.intent)
        {
            WhileWorking = true,
            Focus = new SpeechFocus(story.topic, Enum.Parse<SpeechForm>(story.form), story.firstPerson)
        };
    }
    float replyTime;
    int beforeCall;
    void requestSpeech()
    {
        if (ticketForSpeech != 0) return;
        if (game == "strategy" && act == "cover_north")
        {
            story.action = act;
            story.situation = story.situation.Replace(story.topic, "북쪽");
            story.intent = story.intent.Replace(story.topic, "북쪽");
            story.topic = "북쪽";
        }
        if (story.action != act) return;
        ticketForSpeech = active; spokenAction = act;
        if (story.replyToPlayer) chat.Hear("player", story.input);
        beforeCall = observed.calls;
        turnTimer.Restart();
        if (!voice.TryBegin(chat, speechScene(), service, timeoutMilliseconds: 10000)) return;
        pending = voice.Turn;
        if (autoplay) Debug.Log("REQUEST " + JsonConvert.SerializeObject(new { game, frame = step, actor = npc.CharacterId, action = act, story.input, story.other, profile = voice.Profile, story.situation, story.intent, story.topic, story.form, story.firstPerson, story.mood, story.replyToPlayer, story.trustDelta }));
    }
    void drawConversation()
    {
        if (pending != null && pending.Ready.IsCompleted)
        {
            var turn = pending; pending = null;
            bool shown = voice.TryPresent(speechScene(), out var line);
            presentMs = turn.GetDisplay(measureTime).ResponseMilliseconds ?? turnTimer.ElapsedMilliseconds;
            source = turn.Source?.ToString() ?? "None";
            if (shown)
            {
                require(line.Source == DialogueSource.Model && line.Text == observed.returned && observed.choices == 0, "verbatim free response");
                presented = turn;
                reply = line.Text; firstReply = step; replyTime = now;
            }
            if (autoplay) Debug.Log("RESPONSE " + JsonConvert.SerializeObject(new
            {
                game,
                frame = step,
                shown,
                source,
                ms = presentMs,
                clientMs = observed.elapsedMs,
                calls = observed.calls - beforeCall,
                choices = observed.choices,
                raw = observed.returned,
                reply,
                current = !done,
                valid = ticketForSpeech == active && npc.Ticket == active
            }));
        }
        bool waiting = pending != null && !done && ticketForSpeech == active;
        if (waiting) { if (firstWait < 0) firstWait = step; waitingFrames++; }
        if (reply != null && (act != spokenAction || now - replyTime > Mathf.Max(3.15f, reply.Length * .155f))) reply = null;
        var visible = reply != null ? presented : waiting ? pending : null;
        updateSpeechHud(visible?.GetDisplay(timing.Display) ?? default);
    }
    void logConversation()
    {
        Debug.Log("SPEECH_SUMMARY " + JsonConvert.SerializeObject(new { game, firstWait, waitingFrames, firstReply, frames = step, elapsed = turnTimer.ElapsedMilliseconds, source, shown = firstReply >= 0 }));
    }
}
