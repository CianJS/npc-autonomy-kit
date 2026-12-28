# PowerShell 7, Windows x64. Run inside the kit checkout after the optional local model install.
param(
    [ValidateRange(1,64)][int]$Threads = 2,
    [ValidateSet('Inn','Cafe','Life','Rpg','Sports','Strategy','Rhythm','Survival')][string]$Genre = 'Inn',
    [switch]$Pair,
    [switch]$Social,
    [switch]$Change,
    [switch]$OwnPlan,
    [switch]$Compare,
    [switch]$Verify,
    [string]$Directory,
    [string]$GpuLayers = 'auto',
    [switch]$PreferGame,
    [switch]$SingleSentence,
    [switch]$Reasons, # With -Verify only: also run the reason scene on the same server after the default checks.
    [switch]$Promises, # With -Verify only: likewise for the promise scene.
    [switch]$Partner # With -Verify only: likewise for the "why not me?" scene.
)
$ErrorActionPreference = 'Stop'
if (($Reasons -or $Promises -or $Partner) -and (!$Verify -or $Social -or $OwnPlan)) { throw 'Use -Reasons, -Promises and -Partner with the default -Verify checks.' }
if ($Change -and !$Social) { throw 'Use -Change with -Social.' }
if ($Social -and ($Pair -or $Compare -or $Genre -ne 'Inn')) { throw '-Social runs the inn scene on its own.' }
if ($OwnPlan -and ($Social -or $Pair -or $Compare -or $Genre -ne 'Inn')) { throw '-OwnPlan runs the inn scene on its own.' }
$kit = Split-Path $PSScriptRoot -Parent
if ($Directory) { $Directory = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Directory) }
Push-Location -LiteralPath $kit
try {
    foreach ($project in 'src/Npc.LocalLlm','samples/Conversation') {
        dotnet build $project -c Release -warnaserror -v:q
        if ($LASTEXITCODE) { throw "Build failed for $project" }
    }
    $flags = @($Genre)
    if ($Social) { $flags += '--social' }
    if ($Change) { $flags += '--change' }
    if ($OwnPlan) { $flags += '--own-plan' }
    if ($SingleSentence) { $flags += '--single-sentence' }
    if ($Verify) { $flags += '--verify' }
    elseif ($Compare) { $flags += '--compare' }
    elseif ($Pair) { $flags += '--pair' }
    & "$PSScriptRoot/Start-LocalModel.ps1" -Conversation -Directory $Directory -Port 0 -Threads $Threads -GpuLayers $GpuLayers -PreferGame:$PreferGame -Run {
        param($apiPort,$worker)
        if ($Verify -and $Threads -le 2) {
            $allowed = $worker.ProcessorAffinity.ToInt64()
            $mask = $allowed -band (-$allowed)
            if ($Threads -eq 2) {
                $others = $allowed -bxor $mask
                if ($others -eq 0) { throw 'A second logical processor is unavailable.' }
                $mask = $mask -bor $(if ($others -band 4) { 4 } else { $others -band (-$others) })
            }
            $worker.ProcessorAffinity = [IntPtr]$mask
            Write-Host "VERIFY cpu_mask=$($worker.ProcessorAffinity)"
        }
        dotnet samples/Conversation/bin/Release/net11.0/Conversation.dll $apiPort @flags
        $status = $LASTEXITCODE
        if ($Verify) {
            $worker.Refresh()
            Write-Host "SERVER peak_MiB=$([math]::Round($worker.PeakWorkingSet64 / 1MB, 1))"
            # WDDM reports a snapshot for this process, independently of the host working set.
            if (Get-Command Get-CimInstance -ErrorAction SilentlyContinue) {
                $prefix = "pid_$($worker.Id)_"
                Get-CimInstance -ClassName Win32_PerfFormattedData_GPUPerformanceCounters_GPUProcessMemory -Filter "Name LIKE '$prefix%'" -ErrorAction SilentlyContinue |
                    Where-Object { $_.Name.StartsWith($prefix) -and $_.DedicatedUsage + $_.SharedUsage -gt 0 } |
                    ForEach-Object { Write-Host "GPU_PROCESS dedicated_MiB=$([math]::Round($_.DedicatedUsage / 1MB, 1)) shared_MiB=$([math]::Round($_.SharedUsage / 1MB, 1))" }
            }
        }
        # The replies here follow decisions the game already made, so they stay out of the free-reply timings above.
        $extraScenes = @()
        if ($Reasons) { $extraScenes += '--reasons' }
        if ($Promises) { $extraScenes += '--promises' }
        if ($Partner) { $extraScenes += '--partner' }
        $failedScenes = @()
        foreach ($extra in $extraScenes) {
            Write-Host "GROUNDED_SCENE $extra"
            dotnet samples/Conversation/bin/Release/net11.0/Conversation.dll $apiPort $extra --verify
            $extraStatus = $LASTEXITCODE
            Write-Host "GROUNDED_SCENE $extra exit=$extraStatus"
            if ($extraStatus) { $failedScenes += $extra }
        }
        if ($status) { throw 'Conversation sample failed.' }
        if ($failedScenes) { throw "Grounded scenes failed: $($failedScenes -join ', ')" }
    }
} finally {
    Pop-Location
}
