# PowerShell 7, Windows x64. Asks the installed, pinned local model once per blocked scene, reports the raw proposal and follows it unchanged
# through NpcDriver in a small logical world built from the case file. No engine or real game is involved and nothing is downloaded.
# FOLLOW lines are the live proposals. REPLAY lines repeat a fixed order as controls and are not model results.
# Success means every scene was measured and every safeguard held, not that the model solved it.
param(
    [ValidateSet(1,2)][int]$Threads = 2,
    [ValidateSet('0','all')][string]$GpuLayers = '0',
    [string]$Cases = "$PSScriptRoot/../verification/StrategyTrial/cases.json",
    [switch]$Perturbed, # Apply each case's optional "perturb" data before it starts.
    [switch]$AfterRefusal, # Test the same offer again after denying consent, separate from the first attempt.
    [switch]$NoBuild,
    [string]$Directory
)
$ErrorActionPreference = 'Stop'
$kit = Split-Path $PSScriptRoot -Parent
# Resolve against the caller's folder before moving to the kit.
$trialCases = (Resolve-Path -LiteralPath $Cases).ProviderPath
if ($Directory) { $Directory = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Directory) }
$trialArgs = @('run',$trialCases)
$trialFlags = @(if ($Perturbed) { '--perturbed' })
if ($AfterRefusal) { $trialFlags += '--after-refusal' }
$trialDll = 'verification/StrategyTrial/bin/Release/net11.0/StrategyTrial.dll'
$consoleEncoding = [Console]::OutputEncoding
Push-Location -LiteralPath $kit
try {
    # Korean labels must survive when the caller captures the output.
    [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
    if (!$NoBuild) {
        foreach ($project in 'src/Npc.LocalLlm','verification/StrategyTrial') {
            dotnet build $project -c Release -warnaserror -v:q
            if ($LASTEXITCODE) { throw "Build failed for $project" }
        }
    }
    if (!(Test-Path -LiteralPath $trialDll)) { throw 'Build verification/StrategyTrial first, or omit -NoBuild.' }
    # Start-LocalModel.ps1 stops the server in its own finally block, also when this block throws.
    & "$PSScriptRoot/Start-LocalModel.ps1" -Conversation -Directory $Directory -Port 0 -Threads $Threads -GpuLayers $GpuLayers -PreferGame -NoPoll -Run {
        param($apiPort,$worker)
        if ($GpuLayers -eq '0') {
            # Same pinning as Demo-Conversation.ps1 -Verify.
            $allowed = $worker.ProcessorAffinity.ToInt64()
            $mask = $allowed -band (-$allowed)
            if ($Threads -eq 2) {
                $others = $allowed -bxor $mask
                if ($others -eq 0) { throw 'A second logical processor is unavailable.' }
                $mask = $mask -bor $(if ($others -band 4) { 4 } else { $others -band (-$others) })
            }
            $worker.ProcessorAffinity = [IntPtr]$mask
        }
        Write-Host "STRATEGY threads=$Threads gpu_layers=$GpuLayers cpu_mask=$($worker.ProcessorAffinity) priority=$($worker.PriorityClass) perturbed=$Perturbed"
        dotnet $trialDll @trialArgs $apiPort @trialFlags
        $trialStatus = $LASTEXITCODE
        $worker.Refresh()
        if ($worker.HasExited) { throw 'The local model stopped during the trial.' }
        Write-Host "SERVER cpu_total_ms=$([math]::Round($worker.TotalProcessorTime.TotalMilliseconds)) peak_MiB=$([math]::Round($worker.PeakWorkingSet64 / 1MB, 1))"
        if ($GpuLayers -ne '0' -and (Get-Command Get-CimInstance -ErrorAction SilentlyContinue)) {
            # WDDM reports a snapshot for this process, not a peak.
            $prefix = "pid_$($worker.Id)_"
            Get-CimInstance -ClassName Win32_PerfFormattedData_GPUPerformanceCounters_GPUProcessMemory -Filter "Name LIKE '$prefix%'" -ErrorAction SilentlyContinue |
                Where-Object { $_.Name.StartsWith($prefix) -and $_.DedicatedUsage + $_.SharedUsage -gt 0 } |
                ForEach-Object { Write-Host "GPU_PROCESS dedicated_MiB=$([math]::Round($_.DedicatedUsage / 1MB, 1)) shared_MiB=$([math]::Round($_.SharedUsage / 1MB, 1))" }
        }
        if ($trialStatus) { throw "The strategy trial was incomplete (exit $trialStatus)." }
    }
} finally {
    Pop-Location
    [Console]::OutputEncoding = $consoleEncoding
}
