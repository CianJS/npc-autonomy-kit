using System.Diagnostics;
using Npc.Autonomy;

/// <summary>
/// 한 번의 측정. 시각은 모두 시계 하나로 잰다.
/// Lead는 준비를 부른 때부터 플레이어가 말을 마칠 때까지, Reply는 그때부터 TryPresentSpeech까지, Wall은 처음부터 끝까지다.
/// Busy는 준비 호출이 모델을 쓴 시간이고 Wait는 그중 말을 마친 뒤로 넘어온 시간이다. Wait는 Reply에 이미 들어 있으므로 Busy를 Reply에 더하지 않는다.
/// </summary>
internal sealed record Trial(string Arm, string? Text, DialogueSource? Source, double LeadMs, double ReplyMs, double WallMs,
    double BusyMs, double WaitMs, double CpuMs, string Prep, string Call,
    IReadOnlyList<SpeechMessage>? Known, IReadOnlyList<SpeechMessage>? Asked)
{
    public const int ShortGap = 400; // short에서 준비를 시작하고 플레이어가 말을 마칠 때까지의 시간.

    public static async Task<Trial> Run(Case item, string arm, IPreparableDialogueModel inner, Process? server = null,
        int gap = ShortGap, int prepTimeout = 12000, int replyTimeout = 12000)
    {
        using var npc = item.CreateSpeaker();
        var chat = Conversation.Restore(npc.Id, "player", new(npc.Id, "player", item.History, 0));
        var clock = new Stopwatch();
        var timed = new Timed(inner, clock);
        var service = new DialogueService(timed);
        double Cpu()
        {
            server?.Refresh();
            return server?.TotalProcessorTime.TotalMilliseconds ?? 0;
        }
        double cpu = Cpu();
        clock.Start();
        if (arm != "off")
        {
            if (!npc.TryPrepareSpeech(chat, item.Scene, service, item.Describe, prepTimeout)) throw new Exception("Preparation refused.");
            if (arm == "full") await timed.Prepared.Task;
            else await Task.Delay(gap);
        }
        // 여기서부터 플레이어가 말을 마친 뒤다. 준비 코드는 이 입력을 받은 적이 없다.
        double asked = arm == "off" ? 0 : clock.Elapsed.TotalMilliseconds;
        chat.Hear("player", item.Input);
        var turn = npc.TryBeginSpeech(chat, item.Scene, service, item.Describe, replyTimeout) ?? throw new Exception("Speech refused.");
        await turn.Ready;
        bool shown = npc.TryPresentSpeech(turn, chat, item.Scene, out var line);
        double end = clock.Elapsed.TotalMilliseconds;
        while (timed.Active > 0) await Task.Delay(10); // 제한 시간을 넘긴 요청도 끝난 뒤에 다음을 잰다.

        // 준비를 멈춘 쪽이 실제 요청인지 준비의 제한 시간인지는 취소된 시각으로 가른다.
        string prep = timed.Prep == "cancelled" ? timed.CancelledAt < asked ? "deadline" : "interrupted" : timed.Prep;
        return new(arm, shown ? line!.Text : null, turn.Source, asked, end - asked, end, timed.PrepEnd - timed.PrepStart,
            Math.Max(0, Math.Min(timed.PrepEnd, end) - Math.Max(timed.PrepStart, asked)), Cpu() - cpu, prep, timed.Call, timed.Known, timed.Asked);
    }

    /// <summary>same만 통과다. 나머지는 확인하지 못했거나 어긋난 이유다.</summary>
    public static string Judge(Case item, Trial off, Trial on)
    {
        if (on.Known == null) return "not_prepared";
        if (on.Known.Any(m => m.Content.Contains(item.Input, StringComparison.Ordinal))) return "input_leaked";
        if (on.Prep != "completed" && !(on.Arm == "short" && on.Prep == "interrupted")) return "prep_" + on.Prep;
        if (off.Text == null || on.Text == null) return "unpaired";
        if (!off.Asked!.SequenceEqual(on.Asked!) || !on.Known.SequenceEqual(on.Asked!.Take(on.Asked!.Count - 1))) return "prompt_differs";
        return off.Text == on.Text ? "same" : "text_differs";
    }

    /// <summary>누락이 있어도 모든 줄을 쓴다. 예정한 장면이 모두 짝을 이루고 문장까지 같을 때만 true다.</summary>
    public static bool Report(IReadOnlyList<(Case Item, Dictionary<string, Trial> Arms)> rows, int expected, Action<string> write)
    {
        foreach (var arm in new[] { "off", "full", "short" })
        {
            var all = rows.Select(r => r.Arms[arm]).ToArray();
            write($"ARM arm={arm} cases={all.Length}/{expected} shown={all.Count(t => t.Text != null)} " +
                $"timeout={all.Count(t => t.Source == DialogueSource.Timeout)} unavailable={all.Count(t => t.Source == DialogueSource.Unavailable)} " +
                $"other_miss={all.Count(t => t.Text == null && t.Source is not (DialogueSource.Timeout or DialogueSource.Unavailable))} " +
                $"wall_sum_ms={all.Sum(t => t.WallMs):0} cpu_sum_ms={all.Sum(t => t.CpuMs):0} " +
                $"prep={string.Join(",", all.GroupBy(t => t.Prep).Select(g => $"{g.Key}:{g.Count()}"))} " +
                $"call={string.Join(",", all.GroupBy(t => t.Call).Select(g => $"{g.Key}:{g.Count()}"))}");
        }
        bool passed = expected > 0 && rows.Count == expected;
        foreach (var arm in new[] { "full", "short" })
        {
            var judged = rows.Select(r => (Off: r.Arms["off"], On: r.Arms[arm], Verdict: Judge(r.Item, r.Arms["off"], r.Arms[arm]))).ToArray();
            var pairs = judged.Where(p => p.Verdict == "same").ToArray();
            passed &= pairs.Length == expected;
            write($"PAIRS arm={arm} same_text={pairs.Length}/{expected} " +
                $"unpaired_timeout={judged.Count(p => (p.Off.Text == null || p.On.Text == null) && (p.Off.Source == DialogueSource.Timeout || p.On.Source == DialogueSource.Timeout))} " +
                $"rejected={string.Join(",", judged.Where(p => p.Verdict != "same").GroupBy(p => p.Verdict).Select(g => $"{g.Key}:{g.Count()}"))}");
            if (pairs.Length == 0) continue;
            double Mid(Func<(Trial Off, Trial On, string Verdict), double> pick) => Median(pairs.Select(pick));
            write($"SUMMARY arm={arm} median_of={pairs.Length} reply_off_ms={Mid(p => p.Off.ReplyMs):0} reply_ms={Mid(p => p.On.ReplyMs):0} " +
                $"saved_ms={Mid(p => p.Off.ReplyMs - p.On.ReplyMs):0} slower={pairs.Count(p => p.On.ReplyMs > p.Off.ReplyMs)} " +
                $"lead_ms={Mid(p => p.On.LeadMs):0} prep_busy_ms={Mid(p => p.On.BusyMs):0} prep_wait_ms={Mid(p => p.On.WaitMs):0} " +
                $"wall_off_ms={Mid(p => p.Off.WallMs):0} wall_ms={Mid(p => p.On.WallMs):0} cpu_off_ms={Mid(p => p.Off.CpuMs):0} cpu_ms={Mid(p => p.On.CpuMs):0}");
        }
        return passed;
    }

    public void Print(string label, Case item, Action<string> write)
    {
        write($"{label} case={item.Name} arm={Arm} source={Source} shown={Text != null} prep={Prep} call={Call} lead_ms={LeadMs:0} " +
            $"reply_ms={ReplyMs:0} wall_ms={WallMs:0} prep_busy_ms={BusyMs:0} prep_wait_ms={WaitMs:0} cpu_ms={CpuMs:0}");
        write($"{label}_TEXT {Text ?? "(없음)"}");
    }

    /// <summary>하나를 요청해 정확히 하나를 뽑았고, 읽은 앞부분을 다음 요청이 실제로 다시 썼을 때만 true다.</summary>
    public static bool ProbeHolds(int limit, double? predicted, double? read, double? reused) =>
        limit == 1 && predicted == 1 && read is > 0 && reused >= read / 2;

    /// <summary>응답 코드, 연결 실패, 클라이언트 제한 시간, 취소를 구분한다.</summary>
    public static string Outcome(Exception error, bool cancelled) => error switch
    {
        HttpRequestException { StatusCode: { } code } => $"http_{(int)code}",
        HttpRequestException => "network",
        OperationCanceledException => cancelled ? "cancelled" : "client_timeout",
        _ => error.GetType().Name
    };

    private static double Median(IEnumerable<double> values)
    {
        var sorted = values.Order().ToArray();
        int middle = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2;
    }
}

// 실제 모델 호출을 그대로 넘기고 시각, 입력, 결과만 남긴다.
internal sealed class Timed(IPreparableDialogueModel inner, Stopwatch clock) : IPreparableDialogueModel
{
    private int _active;
    private double _cancelledAt = double.MaxValue;
    public int Active => Volatile.Read(ref _active);
    public double PrepStart { get; private set; }
    public double PrepEnd { get; private set; }
    public double CancelledAt => Volatile.Read(ref _cancelledAt);
    public string Prep { get; private set; } = "none";
    public string Call { get; private set; } = "none";
    public IReadOnlyList<SpeechMessage>? Known { get; private set; }
    public IReadOnlyList<SpeechMessage>? Asked { get; private set; }
    public TaskCompletionSource Prepared { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public async Task PrepareAsync(IReadOnlyList<SpeechMessage> messages, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _active);
        Known = messages;
        using var stopped = cancellationToken.Register(() => Volatile.Write(ref _cancelledAt, clock.Elapsed.TotalMilliseconds));
        PrepStart = clock.Elapsed.TotalMilliseconds;
        try
        {
            await inner.PrepareAsync(messages, cancellationToken);
            Prep = "completed";
        }
        catch (Exception ex)
        {
            Prep = Trial.Outcome(ex, cancellationToken.IsCancellationRequested);
            throw;
        }
        finally
        {
            PrepEnd = clock.Elapsed.TotalMilliseconds;
            Interlocked.Decrement(ref _active);
            Prepared.TrySetResult();
        }
    }

    public async Task<string?> GenerateAsync(DialoguePrompt prompt, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _active);
        Asked = prompt.Messages;
        try
        {
            var line = await inner.GenerateAsync(prompt, cancellationToken);
            Call = line == null ? "rejected" : "completed";
            return line;
        }
        catch (Exception ex)
        {
            Call = Trial.Outcome(ex, cancellationToken.IsCancellationRequested);
            throw;
        }
        finally { Interlocked.Decrement(ref _active); }
    }
}
