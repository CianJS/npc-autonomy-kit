using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Npc.PacedWorker;

/// <summary>게임이 자식 프로세스로 띄우는 작업자. 명령은 stdin, 응답은 stdout으로 한 줄씩 주고받는다.</summary>
internal static class Program
{
    private const int StaleMs = 250;
    private const long Loading = -1, Idle = 0;
    // F 단계마다 계산 한 번 앞에서 쉬는 시간. 3단계도 한 프레임쯤 쉬고 반드시 한 번은 진행한다.
    private static readonly double[] PauseMs = [0, 3, 8, 17];
    // 모든 계층이 GPU에 있을 때만 쓴다. 계산을 시작한 시각끼리 최소한 이만큼 벌려 여러 프레임에 나눈다.
    // 목표 60Hz의 한 프레임은 약 16.7ms이므로 단계별로 약 3.4, 4.3, 5.2프레임이다.
    // 1단계는 직전 계산이 이미 간격을 넘겼으면 불필요하게 더 기다리지 않는다.
    private static readonly double[] SpacingMs = [0, 56, 72, 86];
    // 2, 3단계에서 F를 받은 직후에는 게임이 먼저 그리기 명령을 내도록 비켜 준다. 추가로 기다리는 시간의 상한이기도 하다.
    private const double FrameHoldMs = 5;

    /// <summary>모든 계층을 GPU에서 돌리는지 여부.</summary>
    public static bool FullGpu { get; private set; }

    private static readonly object Gate = new();
    private static string? _request;
    private static long _active = Loading;
    private static bool _cancel, _closed;
    private static int _level;
    private static long _levelAt, _startedAt;

    private static int Main(string[] args)
    {
        if (args.Length != 2 || !Number(args[0], out long layers) || layers > 33 ||
            !Number(args[1], out long threads) || threads is < 1 or > 64)
        {
            Console.Error.WriteLine("usage: Npc.PacedWorker <gpuLayers 0-33> <threads 1-64>");
            return 2;
        }
        FullGpu = layers == 33;
        try
        {
            using (var self = Process.GetCurrentProcess())
                if (self.PriorityClass != ProcessPriorityClass.Idle) self.PriorityClass = ProcessPriorityClass.BelowNormal;
            new Thread(Listen) { IsBackground = true }.Start();
            using var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false))
            {
                AutoFlush = true,
                NewLine = "\n"
            };
            using var model = new PacedModel((int)layers, (int)threads);
            // CPU는 셰이더 준비가 없어 짧은 prefill과 decode 한 번이면 된다.
            var warmup = new Request(string.Concat(Enumerable.Repeat("warmup ", layers > 0 ? 96 : 8)), "root ::= [가-힣] [가-힣] [가-힣]",
                2, 0, 1.06, ["\n"]);
            if (model.Generate(JsonSerializer.Serialize(warmup)).stop_type is "error" or "cancelled")
                throw new WorkerException("warm-up failed");
            lock (Gate) _active = Idle;
            output.WriteLine("READY");

            while (true)
            {
                long id;
                string json;
                lock (Gate)
                {
                    while (_request == null && !_closed) Monitor.Wait(Gate);
                    if (_closed) return 0;
                    (id, json, _request) = (_active, _request!, null);
                }
                Reply reply;
                // 기본 타이머 간격은 약 16ms라 짧게 쉴 수 없다. 생성하는 동안만 1ms로 올린다.
                Native.timeBeginPeriod(1);
                try { reply = model.Generate(json); }
                finally { Native.timeEndPeriod(1); }
                reply.wait_ms = Math.Round(reply.wait_ms, 3);
                // 응답을 받은 게임이 바로 다음 G를 보낼 수 있으므로 쓰기 전에 비운다.
                lock (Gate) _active = Idle;
                output.WriteLine($"R {id} {JsonSerializer.Serialize(reply)}");
            }
        }
        catch (Exception error)
        {
            Report("worker", error);
            return 1;
        }
    }

    /// <summary>계산 한 번을 시작하기 전에 부른다. 필요한 만큼 쉬고 현재 단계를 돌려주며, 취소됐으면 예외를 던진다.</summary>
    public static int Pace(Reply reply)
    {
        lock (Gate)
        {
            long start = Stopwatch.GetTimestamp();
            bool waited = false;
            while (!_cancel)
            {
                double left = Left(Level(), start, reply.steps == 0);
                if (left <= 0) break;
                waited = true;
                Monitor.Wait(Gate, (int)Math.Ceiling(left)); // F와 C가 오면 바로 깨어난다.
            }
            if (waited)
            {
                reply.waits++;
                reply.wait_ms += Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            }
            if (_cancel) throw new OperationCanceledException();
            _startedAt = Stopwatch.GetTimestamp();
            return Level();
        }
    }

    // 계산을 시작하기까지 남은 시간. 0 이하면 바로 시작한다.
    private static double Left(int level, long start, bool first)
    {
        double left = PauseMs[level] - Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        if (!FullGpu || level == 0) return left;
        if (level == 1 && !first) left = 0; // 1단계의 짧은 쉼은 생성의 첫 계산에만 둔다.
        // 예정 시각이 아니라 실제 시작 시각에서 재므로, 늦어져도 밀린 계산을 몰아서 하지 않는다.
        left = Math.Max(left, SpacingMs[level] - Stopwatch.GetElapsedTime(_startedAt).TotalMilliseconds);
        if (level == 1 && left <= 0) return left;
        double signalAge = Stopwatch.GetElapsedTime(_levelAt).TotalMilliseconds;
        return left > 0
            ? Math.Min(left, StaleMs - signalAge) // 신호가 끊기면 간격을 다 채우지 않고 깨어난다.
            : Math.Min(FrameHoldMs - signalAge, FrameHoldMs + left);
    }

    /// <summary>직접 만든 고정 문구가 아니면 형식 이름만 남긴다. 예외 문구에는 경로나 문장이 섞일 수 있다.</summary>
    public static void Report(string stage, Exception error) =>
        Console.Error.WriteLine($"{stage}: {(error is WorkerException ? error.Message : error.GetType().Name)}");

    // 오래된 신호는 게임이 멈췄거나 신호를 그만 보낸 것이므로 생성을 늦추지 않는다.
    private static int Level() => Stopwatch.GetElapsedTime(_levelAt).TotalMilliseconds <= StaleMs ? _level : 0;

    private static void Listen()
    {
        try
        {
            using var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false), false);
            while (input.ReadLine() is { } line && Accept(line)) { }
        }
        catch (IOException) { }
        lock (Gate)
        {
            _closed = _cancel = true;
            Monitor.PulseAll(Gate);
        }
    }

    private static bool Accept(string line)
    {
        // 프레임마다 오는 줄이라 나누어 새 문자열을 만들지 않는다. 다른 표기는 아래에서 전과 같이 검사한다.
        if (line is ['F', ' ', >= '0' and <= '3'])
        {
            lock (Gate)
            {
                _level = line[2] - '0';
                _levelAt = Stopwatch.GetTimestamp();
                Monitor.PulseAll(Gate);
                return true;
            }
        }
        var part = line.Split(' ', 3);
        lock (Gate)
        {
            switch (part[0])
            {
                case "F" when part.Length == 2 && Number(part[1], out long level) && level <= 3:
                    _level = (int)level;
                    _levelAt = Stopwatch.GetTimestamp();
                    break;
                case "C" when part.Length == 2 && Number(part[1], out long cancelled):
                    if (cancelled == _active && cancelled != Idle) _cancel = true;
                    break;
                case "G" when part.Length == 3 && Number(part[1], out long id) && id > 0 && _active == Idle:
                    (_active, _request, _cancel) = (id, part[2], false);
                    break;
                default:
                    Console.Error.WriteLine("protocol error");
                    return false;
            }
            Monitor.PulseAll(Gate);
            return true;
        }
    }

    private static bool Number(string text, out long value) =>
        long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
}
