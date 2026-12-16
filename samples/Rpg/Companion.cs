using Npc.Decision;

namespace Samples.Rpg;

/// <summary>게임 스레드에서 사용하는 동료 실행 예제. 관찰한 변화가 있을 때만 Observe를 호출한다.</summary>
public sealed class Companion(string npcId)
{
    private long _revision;
    public string? ActiveAction { get; private set; }
    public bool AwaitingConsent => ActiveAction == "suggest";

    public NpcInput Observe(bool open, int trust, int fatigue, string? request, params Memory[] memories) =>
        new(npcId, ++_revision, request,
            new Dictionary<string, int>
            {
                ["open"] = open ? 1 : 0, ["trust"] = trust, ["fatigue"] = fatigue
            }.AsReadOnly(), Array.AsReadOnly(memories.ToArray()));

    public bool TryStart(Decision decision)
    {
        if (decision.NpcId != npcId || decision.Revision != _revision || ActiveAction is not null
            || decision.SelectedId is null)
            return false;

        ActiveAction = decision.SelectedId;
        // 같은 관찰에 대한 두 번째 실행을 막는다. 제안은 승인 전까지 이동시키지 않는다.
        ++_revision;
        return true;
    }

    public void Finish()
    {
        ActiveAction = null;
        ++_revision;
    }
}
