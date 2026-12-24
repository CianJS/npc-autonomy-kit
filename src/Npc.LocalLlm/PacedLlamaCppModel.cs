using System.Diagnostics;
using System.Globalization;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using Npc.Autonomy;

namespace Npc.LocalLlm;

/// <summary>
/// 게임 프레임에 맞춰 생성 속도를 늦추는 로컬 작업자 프로세스에 생성 대화를 요청한다. Windows x64 전용이며 선택형 대사는 받지 않는다.
/// 로딩 때 하나를 만들어 DialogueService 하나에서 공유한다. 프롬프트·문법·생성 설정과 응답 검사는 LlamaCppModel과 같다.
/// 작업자가 끝나거나 규약을 어기면 다시 띄우지 않으며, 이후 요청은 모두 실패한다.
/// </summary>
public sealed class PacedLlamaCppModel : IDialogueModel, IDisposable
{
    private const string WorkerName = "Npc.PacedWorker.exe";
    private const int MaxLineBytes = 32768, ExitGraceMs = 2000;
    private static readonly TimeSpan StartupLimit = TimeSpan.FromSeconds(120);
    private static readonly UTF8Encoding Utf8 = new(false, true);
    // 단계만 알리는 줄은 프레임마다 나가므로 다시 만들지 않는다.
    private static readonly byte[][] FrameLines =
        { Utf8.GetBytes("F 0\n"), Utf8.GetBytes("F 1\n"), Utf8.GetBytes("F 2\n"), Utf8.GetBytes("F 3\n") };

    // 테스트가 기다리지 않도록 할 때만 바꾼다. 취소나 요청 제한 뒤에는 실제 종료 응답을 DrainLimit까지 기다린다.
    internal TimeSpan RequestLimit = TimeSpan.FromSeconds(30), DrainLimit = TimeSpan.FromSeconds(5);

    // 게임 스레드도 잡으므로 이 잠금 안에서는 입출력이나 직렬화를 하지 않는다.
    private readonly object _gate = new();
    private readonly FrameBudget _budget;
    private readonly Func<double> _clock;
    private readonly Action _stopWorker;
    private readonly TaskCompletionSource<bool> _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private TaskCompletionSource<PacedResponse>? _pending;
    private Exception? _stopped;
    private long _id;
    // 쓰기 스레드가 보낼 것. 밀린 프레임 보고는 쌓지 않고 보내는 순간의 단계 하나로 합친다.
    private string? _generate;
    private bool _frame, _cancel;
    private long _completed, _tokens, _steps, _waits;
    private double _waitMs;

    internal PacedLlamaCppModel(Stream toWorker, Stream fromWorker, int gpuLayers, Action stopWorker, Func<double> clock)
    {
        GpuLayers = gpuLayers;
        _budget = new FrameBudget(gpuLayers);
        _stopWorker = stopWorker;
        _clock = clock;
        try
        {
            StartThread("NPC worker input", () => Write(toWorker));
            StartThread("NPC worker output", () => Read(fromWorker));
        }
        catch (Exception ex)
        {
            // 시작하지 못한 스레드는 자기 스트림을 닫지 못한다. 아직 요청이 없어 진행 중인 쓰기도 없다.
            Stop(ex);
            toWorker.Dispose();
            fromWorker.Dispose();
            throw;
        }
    }

    /// <summary>작업자가 모델을 올리고 준비 추론을 마칠 때까지 기다린다. 실패하면 CPU로 바꾸지 않고 오류로 끝난다.</summary>
    /// <param name="workerPath">게임과 함께 배포한 Npc.PacedWorker.exe의 로컬 드라이브 절대 경로. 플레이어 입력을 넘기지 않는다.</param>
    /// <param name="gpuLayers">Vulkan에 올릴 레이어 수(0..33). 0이면 CPU만 쓴다.</param>
    /// <param name="threads">CPU 스레드 수(1..64).</param>
    /// <param name="cancellationToken">시작을 기다리는 동안 취소하면 작업자도 정리한다.</param>
    public static async Task<PacedLlamaCppModel> StartAsync(string workerPath, int gpuLayers = FrameBudget.AllLayers,
        int threads = 2, CancellationToken cancellationToken = default)
    {
        if (workerPath == null) throw new ArgumentNullException(nameof(workerPath));
        if (gpuLayers is < 0 or > FrameBudget.AllLayers) throw new ArgumentOutOfRangeException(nameof(gpuLayers));
        if (threads is < 1 or > 64) throw new ArgumentOutOfRangeException(nameof(threads));
        if (Environment.OSVersion.Platform != PlatformID.Win32NT || IntPtr.Size != 8)
            throw new PlatformNotSupportedException("Expected 64-bit Windows.");
        // 드라이브 문자를 요구해 네트워크 경로와 장치 경로를 막는다.
        if (!Path.IsPathFullyQualified(workerPath) || workerPath[1] != ':' ||
            !string.Equals(Path.GetFileName(workerPath), WorkerName, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"Expected an absolute local path to {WorkerName}.", nameof(workerPath));
        if (!File.Exists(workerPath)) throw new FileNotFoundException($"{WorkerName} was not found.");
        cancellationToken.ThrowIfCancellationRequested();

        var process = new Process
        {
            StartInfo = new ProcessStartInfo(workerPath, $"{gpuLayers} {threads}")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetDirectoryName(workerPath)!,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                // 바이트를 직접 쓰지만, 지정하지 않으면 일부 런타임이 스트림을 열 때 콘솔 인코딩의 BOM을 먼저 보낸다.
                StandardInputEncoding = Utf8
            }
        };
        PacedLlamaCppModel? model = null;
        try
        {
            await Task.Run(() => process.Start(), cancellationToken).ConfigureAwait(false);
            // 읽지 않으면 진단 출력이 찬 작업자가 멈춘다. 내용은 보관하지 않는다.
            var diagnostics = process.StandardError.BaseStream;
            StartThread("NPC worker diagnostics", () =>
            {
                try
                {
                    using (diagnostics) diagnostics.CopyTo(Stream.Null);
                }
                catch (Exception) { }
            });
            model = new PacedLlamaCppModel(process.StandardInput.BaseStream, process.StandardOutput.BaseStream, gpuLayers,
                () =>
                {
                    try
                    {
                        StartThread("NPC worker exit", () => Reap(process));
                    }
                    catch (Exception)
                    {
                        Kill(process); // 기다릴 스레드가 없으면 유예 없이 끝낸다.
                    }
                },
                () => (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency);
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                await Task.WhenAny(model.Ready, Task.Delay(StartupLimit, limit.Token)).ConfigureAwait(false);
                limit.Cancel(); // 준비된 뒤에 타이머와 취소 등록을 남기지 않는다.
            }
            cancellationToken.ThrowIfCancellationRequested();
            if (!model.Ready.IsCompleted) throw new TimeoutException("The paced worker did not become ready.");
            await model.Ready.ConfigureAwait(false);
            return model;
        }
        catch
        {
            if (model != null) model.Dispose();
            else Kill(process);
            throw;
        }
    }

    internal Task Ready => _ready.Task;

    internal int GpuLayers { get; }

    // 한 번 참이 되면 되돌아오지 않는다. 요청을 취소하거나 제한 시간을 넘겨도 작업자가 응답했으면 거짓이다.
    internal bool HasStopped
    {
        get { lock (_gate) return _stopped != null; }
    }

    /// <summary>마지막 프레임 보고로 정한 단계. 0은 제한 없음, 3은 잠깐 멈춤이다. 보고가 0.25초 넘게 끊기면 0이다.</summary>
    public int LastLevel
    {
        get { lock (_gate) return _budget.LevelAt(_clock()); }
    }

    /// <summary>작업자가 종료 응답을 보낸 요청 수. 취소·길이 제한·오류로 끝난 요청도 들어가므로 성공한 대사 수가 아니다.</summary>
    public long CompletedRequests
    {
        get { lock (_gate) return _completed; }
    }

    /// <summary>위 요청에서 생성한 토큰의 합계. 버린 응답의 토큰도 들어간다.</summary>
    public long TotalTokens
    {
        get { lock (_gate) return _tokens; }
    }

    /// <summary>작업자가 보고한 모델 연산 호출 횟수의 합계.</summary>
    public long TotalSteps
    {
        get { lock (_gate) return _steps; }
    }

    /// <summary>작업자가 프레임을 위해 실제로 쉰 횟수의 합계.</summary>
    public long TotalWaits
    {
        get { lock (_gate) return _waits; }
    }

    /// <summary>작업자가 프레임을 위해 실제로 쉰 시간의 합계.</summary>
    public double TotalWaitMilliseconds
    {
        get { lock (_gate) return _waitMs; }
    }

    /// <summary>
    /// 게임 스레드에서 프레임마다 한 번 알린다. 입출력을 하지 않으며 해제한 뒤에 불러도 된다. 60fps가 기준이다.
    /// 25ms 이상이면 약 0.04초 동안 멈춤을 요청하고, 20ms를 넘거나 느린 프레임이 이어지면 속도를 늦춘다.
    /// 프레임이 제때 나와도 작업자가 쓰는 장치의 사용률이 0.90 이상이면 한 단계 늦춘다. 33개 레이어를 모두 GPU에 올렸으면 0.75부터다.
    /// GPU를 쓰는 작업자는 게임이 GPU를 기다리며 0.5ms 이상 막혔으면 속도를 늦추고, 3.5ms 이상이면 25ms 프레임처럼 잠깐 멈춘다.
    /// 회복하면 0.25초마다 한 단계씩 되돌린다. 0 이하·NaN·무한대인 프레임 시간은 무시하며, 그 보고의 다른 값도 쓰지 않는다.
    /// </summary>
    /// <param name="frameMilliseconds">직전 프레임 전체 시간. 수직 동기화나 프레임 제한을 기다린 시간도 넣는다.</param>
    /// <param name="cpu">PC 전체의 CPU 사용률 0..1, 모르면 -1. 33개 레이어를 모두 GPU에 올렸으면 쓰지 않는다.</param>
    /// <param name="gpu">
    /// 게임 프로세스의 렌더링 GPU 사용률 0..1, 모르면 -1. CPU만 쓰는 작업자에서는 쓰지 않는다.
    /// 장치 전체 값에는 작업자의 추론도 들어가 필요 없이 느려질 수 있다.
    /// </param>
    /// <param name="gpuQueueWaitMilliseconds">
    /// 직전 프레임에서 게임이 GPU의 프레임 자리가 비기를 기다리며 실제로 막혀 있던 시간. 재지 않으면 0이다.
    /// 수직 동기화나 프레임 제한처럼 일부러 기다린 시간은 넣지 않는다. 이 값은 프레임 시간에 더하지 않는다.
    /// 음수·NaN·무한대는 무시하고, CPU만 쓰는 작업자에서는 쓰지 않는다.
    /// </param>
    public void ReportFrame(double frameMilliseconds, double cpu = -1, double gpu = -1, double gpuQueueWaitMilliseconds = 0)
    {
        lock (_gate)
        {
            _budget.Report(frameMilliseconds, cpu, gpu, _clock(), gpuQueueWaitMilliseconds);
            if (_pending == null) return;
            _frame = true;
            Monitor.PulseAll(_gate);
        }
    }

    /// <summary>
    /// 생성 대화를 한 번 요청한다. 취소하면 작업자가 실제로 멈췄다고 응답한 뒤 취소로 끝난다. 한 번에 한 요청만 받는다.
    /// 30초 안에 끝나지 않으면 취소하고 null을 돌려준다. 취소에도 5초 동안 응답이 없으면 작업자를 종료한다.
    /// </summary>
    public async Task<string?> GenerateAsync(DialoguePrompt prompt, CancellationToken cancellationToken)
    {
        if (prompt == null) throw new ArgumentNullException(nameof(prompt));
        if (prompt.Messages == null) throw new ArgumentException("Expected a generated conversation.", nameof(prompt));
        cancellationToken.ThrowIfCancellationRequested();
        var request = LlamaCppModel.ConversationRequest(prompt, false);
        var json = Utf8.GetString(LlamaCppModel.Serialize(request));
        var pending = new TaskCompletionSource<PacedResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            if (_stopped is ObjectDisposedException) throw new ObjectDisposedException(nameof(PacedLlamaCppModel));
            if (_stopped != null) throw new InvalidOperationException("The paced worker has stopped.", _stopped);
            if (_pending != null) throw new InvalidOperationException("Only one request can run at a time.");
            _pending = pending;
            _generate = json;
            _id++;
            Monitor.PulseAll(_gate);
        }
        bool expired; // 요청 제한이나 취소가 응답보다 먼저였다. 그 뒤에 온 응답은 성공이어도 쓰지 않는다.
        using (var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        {
            expired = await Task.WhenAny(pending.Task, Task.Delay(RequestLimit, limit.Token)).ConfigureAwait(false) != pending.Task;
            limit.Cancel();
        }
        if (expired)
        {
            lock (_gate)
            {
                if (_pending == pending)
                {
                    _cancel = true;
                    Monitor.PulseAll(_gate);
                }
            }
            await Task.WhenAny(pending.Task, Task.Delay(DrainLimit)).ConfigureAwait(false);
            if (!pending.Task.IsCompleted) Stop(new TimeoutException("The paced worker did not finish the request."));
        }
        var response = await pending.Task.ConfigureAwait(false);
        // 취소된 호출은 끝까지 받은 응답도 쓰지 않는다.
        cancellationToken.ThrowIfCancellationRequested();
        return expired ? null : LlamaCppModel.Accept(prompt, request, response);
    }

    /// <summary>
    /// 기다리지 않는다. 진행 중인 요청은 실패로 끝나고, 작업자는 입력이 닫히면 스스로 종료한다. 2초 안에 끝나지 않으면 강제로 종료한다.
    /// </summary>
    public void Dispose() => Stop(new ObjectDisposedException(nameof(PacedLlamaCppModel)));

    private void Stop(Exception reason)
    {
        TaskCompletionSource<PacedResponse>? pending;
        lock (_gate)
        {
            if (_stopped != null) return;
            _stopped = reason;
            pending = _pending;
            _pending = null;
            Monitor.PulseAll(_gate); // 쓰기 스레드가 깨어나 작업자의 입력을 닫는다.
        }
        _ready.TrySetException(reason);
        _ = _ready.Task.Exception; // 시작을 취소한 뒤에는 기다리는 곳이 없으므로 확인한 것으로 표시한다.
        pending?.TrySetException(reason);
        _stopWorker();
    }

    private void Write(Stream toWorker)
    {
        try
        {
            using (toWorker)
                while (NextLines(out int level, out var rest))
                {
                    var bytes = rest == null ? FrameLines[level] : Utf8.GetBytes(level < 0 ? rest : $"F {level}\n{rest}");
                    toWorker.Write(bytes, 0, bytes.Length);
                    toWorker.Flush();
                }
        }
        catch (Exception ex)
        {
            Stop(ex);
        }
    }

    // 보낼 단계가 없으면 level은 -1, 단계뿐이면 rest는 null이다. 끝났으면 거짓이다.
    private bool NextLines(out int level, out string? rest)
    {
        level = -1;
        rest = null;
        lock (_gate)
        {
            while (_stopped == null && _generate == null && !_frame && !_cancel) Monitor.Wait(_gate);
            if (_stopped != null) return false;
            if (_frame || _generate != null) level = _budget.LevelAt(_clock());
            if (_generate != null) rest = $"G {_id} {_generate}\n";
            if (_cancel) rest += $"C {_id}\n";
            _generate = null;
            _frame = _cancel = false;
            return true;
        }
    }

    private void Read(Stream fromWorker)
    {
        Exception reason;
        try
        {
            using var input = new BufferedStream(fromWorker);
            var first = ReadLine(input);
            if (first == null) throw new EndOfStreamException("The paced worker exited before it was ready.");
            if (first != "READY") throw new InvalidDataException("The paced worker did not report ready.");
            _ready.TrySetResult(true);
            while (ReadLine(input) is { } line) Complete(line);
            reason = new EndOfStreamException("The paced worker exited.");
        }
        catch (Exception ex)
        {
            reason = ex;
        }
        Stop(reason);
    }

    // 줄바꿈 없이 끝난 줄은 완전한 응답이 아니므로 버린다.
    private static string? ReadLine(Stream input)
    {
        using var line = new MemoryStream();
        for (int next; (next = input.ReadByte()) != '\n';)
        {
            if (next < 0) return null;
            if (line.Length == MaxLineBytes) throw new InvalidDataException("The paced worker response is too long.");
            line.WriteByte((byte)next);
        }
        return Utf8.GetString(line.GetBuffer(), 0, (int)line.Length).TrimEnd('\r');
    }

    private void Complete(string line)
    {
        var parts = line.Split(' ', 3);
        if (parts.Length != 3 || parts[0] != "R" ||
            !long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out long id))
            throw new InvalidDataException("Unexpected paced worker output.");
        using var json = new MemoryStream(Utf8.GetBytes(parts[2]));
        var response = (PacedResponse?)new DataContractJsonSerializer(typeof(PacedResponse)).ReadObject(json);
        TaskCompletionSource<PacedResponse> pending;
        lock (_gate)
        {
            if (response == null || _pending == null || id != _id)
                throw new InvalidDataException("Unexpected paced worker response.");
            _completed++;
            _tokens += response.Tokens;
            _steps += response.Steps;
            _waits += response.Waits;
            _waitMs += response.WaitMs;
            pending = _pending;
            _pending = null;
            _frame = _cancel = false;
        }
        pending.TrySetResult(response);
    }

    private static void Reap(Process process)
    {
        try
        {
            using (process)
                if (!process.WaitForExit(ExitGraceMs)) process.Kill();
        }
        catch (Exception) { } // 확인과 종료 사이에 스스로 끝난 경우다.
    }

    // 기다리지 않는다. 시작하지 못했거나 이미 끝나 정리된 프로세스에 불러도 된다.
    private static void Kill(Process process)
    {
        try
        {
            using (process) process.Kill();
        }
        catch (Exception) { }
    }

    private static void StartThread(string name, ThreadStart run) =>
        new Thread(run) { IsBackground = true, Name = name }.Start();

    [DataContract]
    private sealed class PacedResponse : LlamaCppModel.Response
    {
        [DataMember(Name = "tokens")] public long Tokens { get; set; }
        [DataMember(Name = "steps")] public long Steps { get; set; }
        [DataMember(Name = "waits")] public long Waits { get; set; }
        [DataMember(Name = "wait_ms")] public double WaitMs { get; set; }
    }
}
