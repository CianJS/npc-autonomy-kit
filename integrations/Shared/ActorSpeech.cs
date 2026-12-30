using Npc.Autonomy;
using Npc.Memory;

namespace Npc.Engine;

/// <summary>One game-thread speech channel on an EngineAgent. The game owns the service, UI and conversations.</summary>
public sealed class ActorSpeech
{
    private readonly NpcAgent _speaker;
    private CancellationTokenSource? _stop;
    private Conversation? _conversation;
    private SpeechScene? _scene;
    private Conversation? _chat;
    private bool _rememberReply;
    private SpeechTurn? _turn;
    private bool _closed;

    internal ActorSpeech(NpcAgent speaker) => _speaker = speaker;

    public SpeechProfile Profile => _speaker.Persona!.Profile;
    public bool Pending => _stop != null;
    public bool Ready => Pending && _turn!.Ready.IsCompleted;
    public SpeechTurn? Turn => _turn;
    public DialogueSource? Source => _turn?.Source;
    public DialogueDisplayState GetDisplay(DialogueDisplaySettings settings) => _turn?.GetDisplay(settings) ?? default;

    /// <summary>Only the caller's explicitly public descriptions can enter the model prompt.</summary>
    public SpeechContext Context(string listener, Func<Experience, string?>? describe = null) =>
        _speaker.DescribeForSpeech(listener, Profile, describe);

    /// <summary>Simple two-person chat for inspectors. A new opening or listener starts a separate exchange.</summary>
    public bool Request(SpeechScene scene, string? input, DialogueService service,
        Func<Experience, string?>? describe = null, int timeoutMilliseconds = 12000)
    {
        if (_closed || Pending || !scene.CanTalk || scene.Speaker != Profile) return false;
        bool opening = string.IsNullOrWhiteSpace(input);
        var chat = opening || _chat?.Second != scene.Listener
            ? new Conversation(_speaker.Id, scene.Listener)
            : Conversation.Restore(_speaker.Id, scene.Listener, _chat.Capture());
        if (!opening) chat.Hear(scene.Listener, input!);
        if (!TryBegin(chat, scene, service, describe, timeoutMilliseconds)) return false;
        _rememberReply = true;
        return true;
    }

    public void EndConversation()
    {
        CancelPending();
        _chat = null;
        _turn = null;
    }

    public bool TryBegin(Conversation conversation, SpeechScene scene, DialogueService service,
        Func<Experience, string?>? describe = null, int timeoutMilliseconds = 12000)
    {
        if (_closed || Pending || scene.Speaker != Profile) return false;
        var stop = new CancellationTokenSource();
        try
        {
            var turn = _speaker.TryBeginSpeech(conversation, scene, service, describe, timeoutMilliseconds, stop.Token);
            if (turn == null) return false;
            _turn = turn;
            _conversation = conversation;
            _scene = scene;
            _stop = stop;
            return true;
        }
        finally
        {
            if (_stop != stop) stop.Dispose();
        }
    }

    /// <summary>Recheck the listener, scene, public facts, live activity and consent before rendering plain text.</summary>
    public bool TryPresent(SpeechScene now, out DialogueResult? line, Func<string, bool>? approve = null)
    {
        line = null;
        if (!Ready) return false;
        try
        {
            if (!_speaker.TryPresentSpeech(_turn!, _conversation!, now, out line, approve)) return false;
            if (_rememberReply) _chat = _conversation;
            return true;
        }
        finally
        {
            _rememberReply = false;
            _stop?.Dispose();
            _stop = null;
            _conversation = null;
            _scene = null;
        }
    }

    public void CancelPending()
    {
        if (_stop == null) return;
        var stop = _stop;
        var turn = _turn!;
        var conversation = _conversation!;
        var scene = _scene!;
        _stop = null;
        _rememberReply = false;
        _turn = null;
        _conversation = null;
        _scene = null;
        using (stop) stop.Cancel();
        // Discard this now-invalid turn immediately so it no longer holds on to the game's callbacks.
        _speaker.TryPresentSpeech(turn, conversation, scene, out _);
    }

    internal void Close()
    {
        _closed = true;
        EndConversation();
    }
}
