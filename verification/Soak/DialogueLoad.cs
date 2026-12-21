#if LOCAL_DIALOGUE
using Npc.Autonomy;
using Npc.LocalLlm;

// One visitor speaks while the simulation updates and saves the working NPCs.
sealed class DialogueLoad : IDisposable
{
    private readonly LlamaCppModel _model;
    private readonly DialogueService _service;
    private readonly DialogueExample[] _scenes = DialogueExamples.All().ToArray();
    private readonly CancellationTokenSource _stop = new();
    private NpcAgent? _speaker;
    private DialogueTurn? _turn;
    private int _waitingTicks, _shown, _modelLines;

    public DialogueLoad(int port)
    {
        _model = new LlamaCppModel(port);
        _service = new DialogueService(_model, cacheCapacity: 0);
    }

    public void Tick()
    {
        if (_turn == null)
        {
            var scene = _scenes[_shown % _scenes.Length];
            _speaker = scene.CreateSpeaker();
            _turn = _speaker.TryBeginDialogue(scene.Listener, true, scene.Topics, _service,
                cancellationToken: _stop.Token) ?? throw new Exception("Missing dialogue");
        }
        if (!_turn.Ready.IsCompleted) { _waitingTicks++; return; }
        if (!_speaker!.TryPresentDialogue(_turn, _turn.Listener, true, out var line))
            throw new Exception("Lost dialogue");
        if (line!.Source == DialogueSource.Model) _modelLines++;
        _shown++;
        _speaker.Dispose();
        _turn = null;
    }

    public void Verify()
    {
        Console.WriteLine($"SIM_DIALOGUE updates_while_pending={_waitingTicks} shown={_shown} model={_modelLines} fallback={_shown - _modelLines}");
        if (_waitingTicks == 0 || _modelLines == 0 || _shown < _scenes.Length)
            throw new Exception("Not enough overlap for a live test");
    }

    public void Dispose()
    {
        _stop.Cancel();
        _speaker?.Dispose();
        _model.Dispose();
        _stop.Dispose();
    }
}
#endif
