# PowerShell 7, Windows x64. CPU-only A/B timing of NpcAgent.TryPrepareSpeech with the installed, pinned model.
param(
    [ValidateSet(1,2)][int]$Threads = 1,
    [ValidateRange(1,10)][int]$Rounds = 1,
    [switch]$Cold, # Two fresh servers, one first reply each: without and with preparation.
    [string]$Directory
)
$ErrorActionPreference = 'Stop'
$kit = Split-Path $PSScriptRoot -Parent
if ($Directory) { $Directory = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Directory) }
Push-Location -LiteralPath $kit
try {
    foreach ($project in 'src/Npc.LocalLlm','verification/PrimeBench') {
        dotnet build $project -c Release -warnaserror -v:q
        if ($LASTEXITCODE) { throw "Build failed for $project" }
    }
    $firstReplies = [Collections.Generic.List[string]]::new()
    $failures = [Collections.Generic.List[string]]::new()
    foreach ($benchArm in $(if ($Cold) { 'off','full' } else { 'pairs' })) {
        & "$kit/tools/Start-LocalModel.ps1" -Conversation -Directory $Directory -Port 0 -Threads $Threads -GpuLayers 0 -Run {
            param($apiPort,$worker)
            # Same pinning as Demo-Conversation.ps1 -Verify.
            $allowed = $worker.ProcessorAffinity.ToInt64()
            $mask = $allowed -band (-$allowed)
            if ($Threads -eq 2) {
                $others = $allowed -bxor $mask
                if ($others -eq 0) { throw 'A second logical processor is unavailable.' }
                $mask = $mask -bor $(if ($others -band 4) { 4 } else { $others -band (-$others) })
            }
            $worker.ProcessorAffinity = [IntPtr]$mask
            Write-Host "PRIMING threads=$Threads cpu_mask=$($worker.ProcessorAffinity) gpu_layers=0"
            $benchArgs = if ($Cold) { 'cold',$apiPort,$worker.Id,$benchArm } else { 'pairs',$apiPort,$worker.Id,$Rounds }
            dotnet verification/PrimeBench/bin/Release/net11.0/PrimeBench.dll @benchArgs | ForEach-Object {
                Write-Host $_
                if ($_.StartsWith('COLD_TEXT ')) { $firstReplies.Add($_) }
            }
            # Keep going so a miss still leaves the other server's result and the totals below.
            if ($LASTEXITCODE) { $failures.Add($benchArm) }
            $worker.Refresh()
            Write-Host "SERVER cpu_total_ms=$([math]::Round($worker.TotalProcessorTime.TotalMilliseconds)) peak_MiB=$([math]::Round($worker.PeakWorkingSet64 / 1MB, 1))"
        }
    }
    if ($Cold) {
        $same = !$failures.Count -and $firstReplies.Count -eq 2 -and $firstReplies[0] -ceq $firstReplies[1]
        Write-Host "COLD_PAIR replies=$($firstReplies.Count)/2 same_text=$([int]$same)/1"
        if (!$same) { $failures.Add('cold pair') }
    }
    if ($failures.Count) { throw "Priming measurement failed: $($failures -join ', ')." }
} finally {
    Pop-Location
}
