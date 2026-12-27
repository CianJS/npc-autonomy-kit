using System.Runtime.InteropServices;

namespace Npc.LocalLlm;

/// <summary>
/// 전체 CPU와 현재 게임 프로세스의 GPU 부하를 약 200ms마다 모델에 알린다. 로딩 때 만들고 세션이 끝나면 모델보다 먼저 해제한다.
/// 64비트 Windows가 아니거나 카운터를 읽을 수 없으면 아무 값도 알리지 않는다.
/// </summary>
public sealed class WindowsInferenceLoad : IDisposable
{
    private const int IntervalMs = 200;

    private readonly object _gate = new();
    private readonly Action<double, double> _report;
    private bool _disposed;

    public WindowsInferenceLoad(AdaptiveLlamaCppModel model)
    {
        if (model == null) throw new ArgumentNullException(nameof(model));
        _report = (cpu, gpu) => model.ReportLoad(cpu, gpu);
        StartSampling();
    }

    private WindowsInferenceLoad(Action<double, double> report)
    {
        _report = report ?? throw new ArgumentNullException(nameof(report));
        StartSampling();
    }

    /// <summary>
    /// 모델 대신 콜백에 CPU, GPU 순서로 0..1 값을 알린다. 측정 스레드에서 호출하므로 값만 저장하고 바로 반환한다.
    /// 콜백이 예외를 던지면 측정을 끝낸다.
    /// </summary>
    public static WindowsInferenceLoad Start(Action<double, double> report) => new WindowsInferenceLoad(report);

    private void StartSampling()
    {
        if (Environment.OSVersion.Platform != PlatformID.Win32NT || IntPtr.Size != 8) return;
        new Thread(Run) { IsBackground = true, Name = "NPC inference load" }.Start();
    }

    /// <summary>반환한 뒤에는 모델이나 콜백을 호출하지 않는다. PDH 자원은 측정 스레드가 진행 중인 호출을 마치고 닫는다.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            Monitor.PulseAll(_gate);
        }
    }

    private void Run()
    {
        IntPtr query = IntPtr.Zero, buffer = IntPtr.Zero;
        try
        {
            if (PdhOpenQueryW(IntPtr.Zero, IntPtr.Zero, out var opened) != 0) return;
            query = opened;
            if (PdhAddEnglishCounterW(query, @"\GPU Engine(*)\Utilization Percentage", IntPtr.Zero, out var counter) != 0)
                return;

            string ownPrefix = $"pid_{GetCurrentProcessId()}_";
            uint capacity = 0;
            long lastIdle = 0, lastTotal = 0;
            while (true)
            {
                // 둘 다 직전 표본과의 차이로 계산하므로 첫 회에는 값이 없다.
                double? cpu = SampleCpu(ref lastIdle, ref lastTotal);
                double? gpu = PdhCollectQueryData(query) == 0
                    ? ReadGpu(counter, ownPrefix, ref buffer, ref capacity) : null;
                lock (_gate)
                {
                    if (_disposed) return;
                    if (cpu.HasValue && gpu.HasValue) _report(cpu.Value, gpu.Value);
                    Monitor.Wait(_gate, IntervalMs);
                    if (_disposed) return;
                }
            }
        }
        catch (Exception)
        {
            // 선택 기능의 오류로 게임이 종료되면 안 된다. 보고가 끊기면 모델이 기본 동작으로 돌아간다.
        }
        finally
        {
            if (query != IntPtr.Zero) PdhCloseQuery(query);
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static double? SampleCpu(ref long lastIdle, ref long lastTotal)
    {
        if (!GetSystemTimes(out long idle, out long kernel, out long user))
        {
            lastTotal = 0;
            return null;
        }
        long total = kernel + user; // kernel에는 idle이 이미 들어 있다.
        long idleDelta = idle - lastIdle, totalDelta = total - lastTotal;
        bool primed = lastTotal > 0;
        lastIdle = idle;
        lastTotal = total;
        if (!primed || totalDelta <= 0 || idleDelta < 0) return null;
        return Math.Clamp(1 - (double)idleDelta / totalDelta, 0, 1);
    }

    // 이 프로세스의 3D·그래픽·연산 엔진 중 가장 바쁜 값. 엔진이 없거나 값이 하나라도 유효하지 않으면 유휴로 보지 않고 null이다.
    private static double? ReadGpu(IntPtr counter, string ownPrefix, ref IntPtr buffer, ref uint capacity)
    {
        uint size = capacity;
        uint status = PdhGetFormattedCounterArrayW(counter, FormatDouble, ref size, out uint count, buffer);
        if (status == MoreData)
        {
            // 부족한 버퍼로 호출했을 때의 크기는 믿을 수 없으므로 0으로 다시 묻는다.
            size = 0;
            status = PdhGetFormattedCounterArrayW(counter, FormatDouble, ref size, out count, IntPtr.Zero);
            if (status != MoreData || size == 0 || size > MaxBufferBytes) return null;
            Marshal.FreeHGlobal(buffer);
            buffer = IntPtr.Zero;
            capacity = 0;
            uint grown = size + size / 4;
            buffer = Marshal.AllocHGlobal((int)grown);
            capacity = size = grown;
            status = PdhGetFormattedCounterArrayW(counter, FormatDouble, ref size, out count, buffer);
        }
        if (status != 0 || (ulong)count * ItemBytes > capacity) return null;

        double? busiest = null;
        for (int i = 0; i < (int)count; i++)
        {
            IntPtr item = IntPtr.Add(buffer, i * ItemBytes);
            IntPtr namePointer = Marshal.ReadIntPtr(item);
            // 다른 프로세스는 값을 읽거나 문자열로 만들기 전에 건너뛴다.
            if (!StartsWith(namePointer, ownPrefix, buffer, capacity)) continue;
            if (!IsRenderOrCompute(Marshal.PtrToStringUni(namePointer)!)) continue;

            uint valueStatus = (uint)Marshal.ReadInt32(item, StatusOffset);
            double percent = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(item, ValueOffset));
            if (valueStatus is not (ValidData or NewData) || !(percent >= 0) || double.IsInfinity(percent)) return null;
            busiest = Math.Max(busiest ?? 0, Math.Min(percent / 100, 1));
        }
        return busiest;
    }

    private static bool StartsWith(IntPtr text, string prefix, IntPtr buffer, uint capacity)
    {
        long offset = text.ToInt64() - buffer.ToInt64();
        if (offset < 0 || offset + prefix.Length * 2L > capacity) return false;
        for (int i = 0; i < prefix.Length; i++)
            if ((char)Marshal.ReadInt16(text, i * 2) != prefix[i]) return false;
        return true;
    }

    // 예: pid_1234_luid_0x00000000_0x0000C85A_phys_0_eng_0_engtype_3D. LUID의 3D와 섞이지 않게 engtype 뒤만 본다.
    private static bool IsRenderOrCompute(string name)
    {
        int type = name.IndexOf("engtype_", StringComparison.OrdinalIgnoreCase);
        return type >= 0 && (name.IndexOf("3D", type, StringComparison.OrdinalIgnoreCase) >= 0
            || name.IndexOf("Graphics", type, StringComparison.OrdinalIgnoreCase) >= 0
            || name.IndexOf("Compute", type, StringComparison.OrdinalIgnoreCase) >= 0);
    }

    private const uint FormatDouble = 0x200, MoreData = 0x800007D2, ValidData = 0, NewData = 1;
    private const uint MaxBufferBytes = 16 * 1024 * 1024;

    // x64 PDH_FMT_COUNTERVALUE_ITEM_W: 이름 포인터 0, CStatus 8, 정렬 여백 12, double 16.
    private const int ItemBytes = 24, StatusOffset = 8, ValueOffset = 16;

    // FILETIME은 하위·상위 DWORD 순서라 리틀 엔디언의 long과 같다.
    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern uint GetCurrentProcessId();

    [DllImport("pdh.dll", ExactSpelling = true), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint PdhOpenQueryW(IntPtr dataSource, IntPtr userData, out IntPtr query);

    [DllImport("pdh.dll", ExactSpelling = true, CharSet = CharSet.Unicode), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint PdhAddEnglishCounterW(IntPtr query, string path, IntPtr userData, out IntPtr counter);

    [DllImport("pdh.dll", ExactSpelling = true), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint PdhCollectQueryData(IntPtr query);

    [DllImport("pdh.dll", ExactSpelling = true), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint PdhGetFormattedCounterArrayW(IntPtr counter, uint format, ref uint bufferSize,
        out uint itemCount, IntPtr items);

    [DllImport("pdh.dll", ExactSpelling = true), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint PdhCloseQuery(IntPtr query);
}
