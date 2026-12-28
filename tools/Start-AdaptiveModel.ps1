# PowerShell 7, Windows x64. Run once per game session to keep both AdaptiveLlamaCppModel workers warm.
# Needs memory for two model copies. For one server with CPU fallback, use Start-LocalModel.ps1.
# -ReliefOnly starts just the relief worker, for LlamaCppModel in games that keep the GPU busy all session.
param(
    [string]$Directory,
    [ValidateRange(0,65535)][int]$GpuPort = 18083,
    [ValidateRange(0,65535)][int]$ReliefPort = 18084,
    [ValidateRange(1,64)][int]$GpuThreads = 2,
    # Kanana has 33 layers. Relief must leave some of them on the CPU. 0 is CPU only.
    [ValidatePattern('^(0|[1-9]|[12][0-9]|3[0-2])\z')][string]$ReliefLayers = '8',
    # Used for both prompt processing and generation.
    [ValidateRange(1,64)][int]$ReliefThreads = [Math]::Min(6, [Environment]::ProcessorCount),
    # Receives GPU port, relief port, GPU process, relief process. With -ReliefOnly: relief port, relief process.
    [scriptblock]$Run,
    [switch]$ReliefOnly
)
$ErrorActionPreference = 'Stop'
if ($ReliefOnly) {
    if ($PSBoundParameters.ContainsKey('GpuPort') -or $PSBoundParameters.ContainsKey('GpuThreads')) {
        throw '-GpuPort and -GpuThreads do not apply to -ReliefOnly.'
    }
}
elseif ($GpuPort -and $GpuPort -eq $ReliefPort) { throw 'GpuPort and ReliefPort must differ.' }

# Blocks below run inside Start-LocalModel, whose own $Run, $Port and $Directory hide ours.
$modelLauncher = "$PSScriptRoot/Start-LocalModel.ps1"
$modelDirectory = $Directory
$sessionRun = $Run
# An explicit layer or thread count keeps OS scheduling.
$placeRelief = !$PSBoundParameters.ContainsKey('ReliefLayers') -and !$PSBoundParameters.ContainsKey('ReliefThreads')

# Best effort: keep the relief worker inside the second last level cache (LLC) on symmetric two-LLC CPUs.
function Set-ReliefPlacement($Worker, [int]$WorkerThreads) {
    try {
        if ([Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture -ne 'X64') { throw 'requires x64.' }
        Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
public static class NpcReliefPlacement {
    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GetSystemCpuSetInformation([Out] byte[] info, uint length, out uint returned, IntPtr process, uint flags);

    public static byte[] Read() {
        uint length, returned;
        if (GetSystemCpuSetInformation(null, 0, out length, IntPtr.Zero, 0) || Marshal.GetLastWin32Error() != 122 ||
            length == 0 || length > 1024 * 1024) return null;
        var info = new byte[length];
        return GetSystemCpuSetInformation(info, length, out returned, IntPtr.Zero, 0) && returned == length ? info : null;
    }

    // Pure mapping. Returns 0 if unsure. A valid mask can be negative because it may use bit 63.
    public static long Map(byte[] info, long inherited, int threads) {
        if (info == null || threads < 1) return 0;
        ulong all = 0;
        var ids = new HashSet<uint>();
        var llcs = new Dictionary<byte, ulong>();
        var cores = new Dictionary<byte, ulong>();
        for (int at = 0, size; at < info.Length; at += size) {
            if (info.Length - at < 32) return 0;
            size = BitConverter.ToInt32(info, at);
            if (size < 32 || size > info.Length - at || BitConverter.ToInt32(info, at + 4) != 0) return 0;
            byte logical = info[at + 14], core = info[at + 15], llc = info[at + 16];
            // One group, NUMA node and efficiency class. Any flag means parked, allocated, realtime or unknown.
            if (BitConverter.ToUInt16(info, at + 12) != 0 || logical > 63 || info[at + 17] != info[17] ||
                info[at + 18] != info[18] || info[at + 19] != 0) return 0;
            ulong bit = 1UL << logical, mask;
            if ((all & bit) != 0 || !ids.Add(BitConverter.ToUInt32(info, at + 8))) return 0;
            all |= bit;
            llcs.TryGetValue(llc, out mask); llcs[llc] = mask | bit;
            cores.TryGetValue(core, out mask); cores[core] = mask | bit;
        }
        if (llcs.Count != 2 || all != unchecked((ulong)inherited)) return 0;
        // The second LLC is the one without the lowest logical processor.
        ulong lowest = all & (~all + 1), second = llcs.Values.Single(m => (m & lowest) == 0);
        int smt = BitOperations.PopCount(cores.Values.First());
        if (cores.Values.Any(m => BitOperations.PopCount(m) != smt || ((m & second) != 0 && (m & second) != m))) return 0;
        int secondCores = cores.Values.Count(m => (m & second) != 0);
        return secondCores * 2 == cores.Count && secondCores >= threads ? unchecked((long)second) : 0;
    }
}
'@
        $Worker.Refresh()
        $mask = [NpcReliefPlacement]::Map([NpcReliefPlacement]::Read(), $Worker.ProcessorAffinity.ToInt64(), $WorkerThreads)
        if ($mask -eq 0) { throw 'CPU layout or current state is not eligible.' }
        $Worker.ProcessorAffinity = [IntPtr]::new($mask)
        Write-Host ('Relief CPU placement=second LLC, mask=0x{0:X}' -f $mask)
    } catch { Write-Host "Relief CPU placement=OS scheduling. $($_.Exception.Message)" }
}

# Both modes share this launch. $gpuApi and $gpuWorker exist only inside the fast worker's callback.
$startRelief = {
    Write-Host "Starting relief worker: $(if ($ReliefLayers -eq '0') { 'CPU only' } else { "$ReliefLayers layers on GPU" })."
    & $modelLauncher -Conversation -Directory $modelDirectory -Port $ReliefPort -Threads $ReliefThreads -NoPoll -GpuLayers $ReliefLayers -PreferGame -NoOpOffload:($ReliefLayers -ne '0') -Run {
        param($reliefApi,$reliefWorker)
        # Start-LocalModel only warms up GPU backends.
        if ($ReliefLayers -eq '0') {
            $cpuTimer = [Diagnostics.Stopwatch]::StartNew()
            $cpuProbe = @{prompt='warmup'; n_predict=2; ignore_eos=$true; cache_prompt=$false; temperature=0} | ConvertTo-Json -Compress
            $cpuReply = Invoke-RestMethod "http://127.0.0.1:$reliefApi/completion" -Method Post -Body $cpuProbe -ContentType 'application/json' -NoProxy -TimeoutSec 60 -MaximumRedirection 0
            if ($cpuReply.tokens_predicted -ne 2) { throw 'CPU relief warm-up failed.' }
            Write-Host "CPU relief warmup_ms=$($cpuTimer.ElapsedMilliseconds)"
        }
        if ($placeRelief) { Set-ReliefPlacement $reliefWorker $ReliefThreads }
        # The fast worker may have died while the relief worker was loading.
        if (!$ReliefOnly -and $gpuWorker.HasExited) { throw 'Fast worker exited during startup.' }
        if ($reliefWorker.HasExited) { throw 'Relief worker exited during startup.' }
        if ($ReliefOnly) {
            Write-Host "Relief dialogue ready. relief=127.0.0.1:$reliefApi"
            if ($sessionRun) { & $sessionRun $reliefApi $reliefWorker; return }
            Write-Host 'Press Ctrl+C to stop the worker.'
            while (!$reliefWorker.HasExited) { Start-Sleep -Milliseconds 500 }
            throw 'Relief worker exited.'
        }
        Write-Host "Adaptive dialogue ready. fast=127.0.0.1:$gpuApi relief=127.0.0.1:$reliefApi"

        if ($sessionRun) { & $sessionRun $gpuApi $reliefApi $gpuWorker $reliefWorker }
        else {
            Write-Host 'Press Ctrl+C to stop both workers.'
            while (!$gpuWorker.HasExited -and !$reliefWorker.HasExited) { Start-Sleep -Milliseconds 500 }
            throw "$(if ($gpuWorker.HasExited) { 'Fast' } else { 'Relief' }) worker exited. Stopping both."
        }
    }
}

if ($ReliefOnly) { & $startRelief; return }
Write-Host 'Starting fast worker: all layers on GPU.'
& $modelLauncher -Conversation -Directory $modelDirectory -Port $GpuPort -Threads $GpuThreads -GpuLayers all -Run {
    param($gpuApi,$gpuWorker)
    & $startRelief
}
