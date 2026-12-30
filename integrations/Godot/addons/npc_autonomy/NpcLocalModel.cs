#nullable enable
using Godot;
using Npc.Autonomy;

namespace Npc.GodotBridge;

[GlobalClass]
public partial class NpcLocalModel : Node
{
    [Export(PropertyHint.Range, "1,65535")] public int Port { get; set; } = 18083;
#if NPC_LOCAL_LLM
    private Npc.LocalLlm.LlamaCppModel? client;
    private DialogueService? service;
    private int connectedPort;
    internal DialogueService? Service
    {
        get
        {
            if (!IsInsideTree() || Port is < 1 or > 65535) return null;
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

    public override void _ExitTree() => Disconnect();
    private void Disconnect()
    {
        service = null;
        client?.Dispose();
        client = null;
    }
#else
    internal DialogueService? Service => null;
#endif
}
