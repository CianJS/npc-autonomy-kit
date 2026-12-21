# PowerShell 7, Windows x64. Run inside the kit checkout after the optional local model install.
param(
    [ValidateRange(1,64)][int]$Threads = 2,
    [ValidateSet('Inn','Cafe','Life','Rpg','Sports','Strategy','Rhythm','Survival')][string]$Genre = 'Inn',
    [switch]$Pair,
    [switch]$Compare,
    [switch]$Verify,
    [string]$Directory
)
$ErrorActionPreference = 'Stop'
$kit = Split-Path $PSScriptRoot -Parent
if ($Directory) { $Directory = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Directory) }
Push-Location -LiteralPath $kit
try {
    foreach ($project in 'src/Npc.LocalLlm','samples/Conversation') {
        dotnet build $project -c Release -warnaserror -v:q
        if ($LASTEXITCODE) { throw "Build failed for $project" }
    }
    $flags = @($Genre)
    if ($Verify) { $flags += '--verify' }
    elseif ($Compare) { $flags += '--compare' }
    elseif ($Pair) { $flags += '--pair' }
    & "$PSScriptRoot/Start-LocalModel.ps1" -Conversation -Directory $Directory -Port 0 -Threads $Threads -Run {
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
            Write-Host "VERIFY cpu_mask=$($worker.ProcessorAffinity) gpu_layers=0"
        }
        dotnet samples/Conversation/bin/Release/net11.0/Conversation.dll $apiPort @flags
        $status = $LASTEXITCODE
        if ($Verify) {
            $worker.Refresh()
            Write-Host "SERVER peak_MiB=$([math]::Round($worker.PeakWorkingSet64 / 1MB, 1))"
        }
        if ($status) { throw 'Conversation sample failed.' }
    }
} finally {
    Pop-Location
}
