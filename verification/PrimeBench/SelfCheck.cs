using System.Net;
using Npc.Autonomy;

/// <summary>모델 없이 시간 계산과 통과 조건을 확인한다. 여기서 나온 시간과 문장은 측정 결과가 아니다.</summary>
internal static class SelfCheck
{
    // 실제 어댑터처럼 조각 사이에서만 취소를 본다.
    private sealed class Fake : IPreparableDialogueModel
    {
        public int Pieces { get; init; } = 1;
        public int PieceMs { get; init; } = 5;
        public int ReplyMs { get; init; } = 5;
        public string? Line { get; init; } = "그건 조금 더 생각해 볼게요.";
        public Exception? PrepError { get; init; }
        public Exception? CallError { get; init; }

        public async Task PrepareAsync(IReadOnlyList<SpeechMessage> messages, CancellationToken cancellationToken)
        {
            if (PrepError != null) throw PrepError;
            for (int i = 0; i < Pieces; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await Task.Delay(PieceMs, CancellationToken.None);
            }
        }

        public async Task<string?> GenerateAsync(DialoguePrompt prompt, CancellationToken cancellationToken)
        {
            if (CallError != null) throw CallError;
            await Task.Delay(ReplyMs, CancellationToken.None);
            return Line;
        }
    }

    public static async Task Run()
    {
        var item = Case.All[0];
        foreach (var each in Case.All)
            Check((await Rows(each)).Passed, $"case {each.Name}");

        // 준비가 말을 마친 뒤로 넘어오면 겹친 시간은 한 번만 센다.
        var late = await Trial.Run(item, "short", new Fake { Pieces = 20, PieceMs = 200 }, gap: 50);
        Check(late.Prep == "interrupted" && late.WaitMs > 0 && late.BusyMs < 2000, "a request stops a longer preparation");
        Check(Math.Abs(late.WallMs - late.LeadMs - late.ReplyMs) < 1, "wall is lead plus reply");
        Check(late.ReplyMs >= late.WaitMs, "reply already contains the wait");
        Check(late.BusyMs + late.ReplyMs - late.WallMs > late.WaitMs / 2, "adding busy time would count the wait twice");

        // 준비가 일찍 끝나면 남는 시간도 전체 시간에 들어간다.
        var early = await Trial.Run(item, "short", new Fake(), gap: 300);
        Check(early.Prep == "completed" && early.WaitMs == 0 && early.LeadMs >= 280 && early.BusyMs < early.LeadMs, "an early preparation has no wait");
        Check(early.WallMs > early.BusyMs + early.ReplyMs, "wall includes the idle lead");
        var full = await Trial.Run(item, "full", new Fake { Pieces = 3, PieceMs = 40 });
        Check(full.Prep == "completed" && full.LeadMs >= full.BusyMs && full.WaitMs == 0, "full waits for the preparation");
        var off = await Trial.Run(item, "off", new Fake());
        Check(off is { Prep: "none", LeadMs: 0, BusyMs: 0, WaitMs: 0 } && off.WallMs == off.ReplyMs, "off has no preparation");

        // 놓치거나 확인하지 못한 짝은 하나라도 있으면 실패하고, 이유는 남는다.
        await Fails(new Fake { Line = null }, "unpaired", "call=rejected");
        await Fails(new Fake { Line = "다른 대답이에요." }, "text_differs", "call=completed");
        await Fails(new Fake { ReplyMs = 400 }, "unpaired_timeout=1", "timeout=1", replyTimeout: 100);
        await Fails(new Fake { CallError = Status(500) }, "unpaired", "call=http_500");
        await Fails(new Fake { CallError = new TaskCanceledException() }, "unpaired", "call=client_timeout");
        await Fails(new Fake { CallError = new HttpRequestException() }, "unpaired", "call=network");
        await Fails(new Fake { PrepError = Status(503) }, "prep_http_503", "prep=http_503");
        await Fails(new Fake { PrepError = new TaskCanceledException() }, "prep_client_timeout", "prep=client_timeout");
        await Fails(new Fake { Pieces = 20, PieceMs = 60 }, "prep_deadline", "prep=deadline", prepTimeout: 100);
        Check(!(await Rows(item, expected: 2)).Passed, "a missing row fails");
        Check(!Trial.Report([], 0, _ => { }), "no rows fail");
        var lost = await Trial.Run(item, "off", new Fake { Line = null });
        Check(Trial.Judge(item, lost, full) == "unpaired", "a lost baseline is not the same text");

        Check(Trial.ProbeHolds(1, 1, 100, 98), "a clean probe holds");
        foreach (double? predicted in new double?[] { null, 0, 2 })
            Check(!Trial.ProbeHolds(1, predicted, 100, 98), "a missing or unexpected token count fails the probe");
        Check(!Trial.ProbeHolds(1, 1, 100, 10) && !Trial.ProbeHolds(1, 1, 100, null) && !Trial.ProbeHolds(1, 1, null, 98), "an unused cache fails the probe");
        // b13368, CPU 스레드 2개에서 실제로 실패한 기록이다. 0을 요청했는데 1개를 뽑았으므로 계속 실패로 둔다.
        Check(!Trial.ProbeHolds(0, 1, 128, 129), "the observed zero-limit mismatch stays a failure");

        async Task Fails(Fake broken, string verdict, string diagnostic, int prepTimeout = 12000, int replyTimeout = 12000)
        {
            var (passed, log) = await Rows(item, broken, prepTimeout, replyTimeout);
            Check(!passed && log.Contains(verdict) && log.Contains(diagnostic), $"{verdict} {diagnostic}\n{log}");
        }
    }

    // full만 주어진 모델을 쓴다.
    private static async Task<(bool Passed, string Log)> Rows(Case item, Fake? full = null, int prepTimeout = 12000,
        int replyTimeout = 12000, int expected = 1)
    {
        var row = new Dictionary<string, Trial>
        {
            ["off"] = await Trial.Run(item, "off", new Fake()),
            ["full"] = await Trial.Run(item, "full", full ?? new Fake(), prepTimeout: prepTimeout, replyTimeout: replyTimeout),
            ["short"] = await Trial.Run(item, "short", new Fake(), gap: 30)
        };
        var log = new List<string>();
        return (Trial.Report([(item, row)], expected, log.Add), string.Join("\n", log));
    }

    private static HttpRequestException Status(int code) => new("status", null, (HttpStatusCode)code);

    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception("PRIME_CHECK_FAIL " + name);
    }
}
