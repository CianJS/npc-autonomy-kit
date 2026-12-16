using Npc.Decision;
using Samples.Rpg;

if (args.Contains("--lifecycle"))
{
    RpgStory.RunLifecycle();
    return;
}

if (args.Contains("--story"))
{
    RpgStory.Run();
    return;
}

var npc = new Companion("동료");
var decider = new Decider();
var memory = new Memory("E1", "left", "player");

Run("따라가는 중", npc.Observe(true, 30, 20, null));
Run("기억이 없을 때", npc.Observe(true, 30, 20, "cross"));
Run("혼자 남았던 기억이 있을 때", npc.Observe(true, 30, 20, "cross", memory));
Run("다리가 닫혔을 때", npc.Observe(false, 30, 20, "cross", memory));

if (args.Contains("--scout"))
    Run("RPG 전용 확장으로 우회로 조사", npc.Observe(false, 30, 20, null), [.. RpgRules.All, RpgRules.Scout]);

void Run(string title, NpcInput input, IReadOnlyList<IActionRule>? rules = null)
{
    var result = decider.Decide(input, rules ?? RpgRules.All);
    Console.WriteLine($"[{title}] 명령={result.Command} 행동={result.SelectedId} 이유={result.Reason}");
    foreach (var (id, e) in result.Trace)
        Console.WriteLine($"  {id,-8} {e.Status,-8} {e.Score,3}  {e.Reason}  {e.EvidenceId}");

    if (!npc.TryStart(result))
        throw new InvalidOperationException("동료 행동 실행 실패");
    if (npc.AwaitingConsent)
        Console.WriteLine("  동료가 동행을 제안했어. 플레이어의 응답을 기다려.");
    npc.Finish(); // 예시 장면을 닫는다. 다음 관찰은 독립된 상황이다.
    npc.AdvanceTo(npc.Runner.State.Tick + 1);
}
