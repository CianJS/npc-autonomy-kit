using Npc.Decision;
using Samples.Cafe;

if (args.Contains("--lifecycle"))
{
    CafeStory.RunLifecycle();
    return;
}

if (args.Contains("--story"))
{
    CafeStory.Run();
    return;
}

var decider = new Decider();
Run("직원 A", duty: 20, fatigue: 70, request: null);
Run("직원 B", duty: 80, fatigue: 70, request: null);
Run("직원 C", duty: 50, fatigue: 70, request: null);
Run("직원 D", duty: 80, fatigue: 90, request: "serve");

void Run(string name, int duty, int fatigue, string? request)
{
    var worker = new Worker(name, duty);
    var result = decider.Decide(worker.Observe(true, fatigue, request), CafeRules.All);
    Console.WriteLine($"[{name} 책임감={duty} 피로={fatigue}] 명령={result.Command} 행동={result.SelectedId} 이유={result.Reason}");
    foreach (var (id, e) in result.Trace)
        Console.WriteLine($"  {id,-8} {e.Status,-8} {e.Score,3}  {e.Reason}");

    if (!worker.TryStart(result))
        throw new InvalidOperationException("직원 행동 실행 실패");
    if (worker.RequestedHelp)
        Console.WriteLine("  교대를 요청했어. 다른 직원의 승인이 필요해.");
    worker.Finish();
}
