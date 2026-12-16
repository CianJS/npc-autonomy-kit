using Npc.Decision;

namespace Samples.Cafe;

/// <summary>게임 스레드에서 손님 유무, 직원 상태, 새 요청을 갱신한다.</summary>
public sealed class Worker(string id, int duty)
{
    private long _revision;
    public string? TaskInProgress { get; private set; }
    public bool RequestedHelp => TaskInProgress == "handoff";

    public NpcInput Observe(bool customer, int fatigue, string? request) =>
        new(id, ++_revision, request, new Dictionary<string, int>
        {
            ["customer"] = customer ? 1 : 0, ["duty"] = duty, ["fatigue"] = fatigue
        }.AsReadOnly(), Array.Empty<Memory>());

    public bool TryStart(Decision decision)
    {
        if (TaskInProgress is not null || decision.NpcId != id || decision.Revision != _revision
            || decision.SelectedId is null)
            return false;

        // 교대 요청과 실제 교대 완료는 서로 다른 사건이다.
        TaskInProgress = decision.SelectedId;
        ++_revision;
        return true;
    }

    public void Finish()
    {
        TaskInProgress = null;
        ++_revision;
    }
}
