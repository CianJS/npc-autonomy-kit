#requires -Version 7.0
param(
    [string]$OutputDirectory = 'artifacts/UnityPlay',
    [ValidateSet('all','cafe','life','rhythm','rpg','sports','strategy','survival')][string]$Game = 'all',
    [switch]$Dialogue,
    [ValidateSet('auto','0','16','all')][string]$GpuLayers = '16',
    [string]$Question,
    [switch]$ShowResponseTime,
    [switch]$HideResponseTime,
    [ValidateSet('plays','alternates','controls','settings')][string]$Replay,
    [switch]$Capture
)
$ErrorActionPreference = 'Stop'
$kit = [IO.Path]::GetFullPath("$PSScriptRoot/../..")
$dest = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
$exe = "$dest/Player/Lantern.exe"
if (!(Test-Path -LiteralPath $exe -PathType Leaf)) { throw 'Run Build.ps1 first.' }
if ($Capture -and !$Replay) { throw 'Select a bounded -Replay before recording raw frames.' }
if ($ShowResponseTime -and $HideResponseTime) { throw 'Select one time display setting.' }
if (!$Dialogue -and ($Question -or $ShowResponseTime -or $HideResponseTime -or $Replay -eq 'settings')) {
    throw 'Use -Dialogue to enable the local model.'
}
if ($Question -and ($Game -notin 'cafe','life','rpg','strategy' -or
    $Question -notmatch '\A[가-힣a-zA-Z0-9 .,!~?…]{1,40}\z' -or $Question.Trim() -ne $Question)) {
    throw 'Use a short plain-text question with -Game cafe, life, rpg or strategy.'
}
$Game = $Game.ToLowerInvariant()
$common = @('-force-d3d11','-screen-fullscreen','0','-screen-width','1152','-screen-height','648','-games',$Game)
if ($ShowResponseTime) { $common += @('-responseTime','on') }
if ($HideResponseTime) { $common += @('-responseTime','off') }
if ($Question) { $common += @('-ask', ('"' + $Question + '"')) }
if ($Replay) {
    $lines = @(Get-Content -LiteralPath "$PSScriptRoot/Inputs/$Replay.txt" -Encoding utf8 |
        Where-Object { $_ -match '^[a-z]+\s' -and ($Game -eq 'all' -or ($_ -split '\s+')[0] -eq $Game) })
    if (!$lines.Count) { throw 'No inputs for this game and replay.' }
    $record = Join-Path $dest ("Runs/" + $Replay + '-' + [guid]::NewGuid().ToString('N'))
    $null = New-Item -ItemType Directory -Path $record
    $lines | Set-Content -LiteralPath "$record/keys.txt" -Encoding utf8NoBOM
    $common += @('-batchmode','-logFile', ('"' + $record + '/game.log"'), '-replay', ('"' + $record + '/keys.txt"'))
    if ($Capture) { $common += @('-shots', ('"' + $record + '/frames"'), '-pixels','960') }
    Write-Host "Game log and inputs in $record"
}
function Start-GameSample([int]$Port) {
    $options = $common
    if ($Port) { $options += @('-speechPort',$Port) }
    if ($Replay) {
        $process = Start-Process -FilePath $exe -WorkingDirectory "$dest/Player" -ArgumentList $options -WindowStyle Hidden -PassThru
        if (!$process.WaitForExit(200000)) { $process.Kill(); throw 'The sample stopped responding.' }
    } else {
        if ($Game -eq 'all') { Write-Host '1–7 select game | Tab game list' }
        Write-Host 'A / D / Space play | R restart | Esc quit'
        if ($Game -in 'all', 'strategy') { Write-Host 'RTS: drag to select | right-click to move or attack | W / S deploy north / south | Space bombard' }
        if ($Dialogue) { Write-Host 'F1 settings | I model indicator | T response time' }
        $process = Start-Process -FilePath $exe -WorkingDirectory "$dest/Player" -ArgumentList $options -PassThru -Wait
    }
    if ($process.ExitCode -ne 0) { throw "Player exited with code $($process.ExitCode)" }
    if (!$Replay) { return }
    $events = Get-Content -LiteralPath "$record/game.log" -Encoding utf8
    if (!($events -contains "ROUNDS_END $($lines.Count)") -or $events -match 'Exception:|Assertion failed') {
        throw "Check $record/game.log"
    }
    $events | Where-Object { $_ -match '^(EFFECT |SHOT |USE |ROUNDS_END )' }
    $answers = @($events | Where-Object { $_ -like 'RESPONSE *' } |
        ForEach-Object { $_.Substring(9) | ConvertFrom-Json })
    if ($ShowResponseTime) { $answers | Select-Object game,source,shown,ms,reply }
    else { $answers | Select-Object game,source,shown,reply }
}
if (!$Dialogue) { Start-GameSample 0; return }
Push-Location -LiteralPath $kit
try {
    & "$kit/tools/Start-LocalModel.ps1" -Conversation -Threads 2 -GpuLayers $GpuLayers -Port 0 -Run {
        param([int]$Endpoint)
        Start-GameSample $Endpoint
    }
} finally {
    Pop-Location
}
