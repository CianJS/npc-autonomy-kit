param(
    [Parameter(Mandatory)][string]$Unity,
    [Parameter(Mandatory)][ValidateRange(1,65535)][int]$Port,
    [switch]$Conversation
)
$ErrorActionPreference = 'Stop'
$kit = Split-Path $PSScriptRoot -Parent
$work = Join-Path ([IO.Path]::GetTempPath()) ('npc-player-' + [Guid]::NewGuid().ToString('N'))
$project = "$work/Project"
$build = "$work/Build"
$buildlog = "$work/build.log"
$log = "$work/player.log"
$version = Split-Path (Split-Path (Split-Path $Unity -Parent) -Parent) -Leaf
Write-Output "Unity $version, logs $work"
foreach ($folder in 'Project/Packages','Project/Assets/Editor','Project/ProjectSettings','Build') {
    $null = New-Item -ItemType Directory -Path "$work/$folder"
}
Set-Content -LiteralPath "$project/ProjectSettings/ProjectVersion.txt" -Encoding Ascii -Value "m_EditorVersion: $version"
Set-Content -LiteralPath "$project/Packages/manifest.json" -Encoding Ascii -Value '{"dependencies":{"com.unity.nuget.newtonsoft-json":"3.2.1"}}'
$packages = @{'Npc.Autonomy'='com.cianjs.npc-autonomy'; 'Npc.LocalLlm'='com.cianjs.npc-local-llm'}
foreach ($package in $packages.Values) {
    Copy-Item -LiteralPath "$kit/artifacts/$package" -Destination "$project/Packages" -Recurse
}
Copy-Item -LiteralPath "$PSScriptRoot/UnityPlayer/BuildProbe.cs" -Destination "$project/Assets/Editor"
Copy-Item -LiteralPath "$PSScriptRoot/EngineProbe.cs","$PSScriptRoot/PortSave.cs","$PSScriptRoot/PortScenarios.cs","$PSScriptRoot/PartnerScenarios.cs","$PSScriptRoot/StrategyScenarios.cs","$PSScriptRoot/UnityPlayer/PlayerProbe.cs",
    "$PSScriptRoot/EngineDialogueProbe.cs","$kit/samples/Dialogue/DialogueExamples.cs" -Destination "$project/Assets"
foreach ($genre in 'Rpg','Cafe','Strategy','Survival','Life','Sports','Rhythm') {
    Copy-Item -LiteralPath "$kit/samples/Ports/$genre/Program.cs" -Destination "$project/Assets/$($genre)Port.cs"
}
$process = Start-Process -FilePath $Unity -WindowStyle Hidden -PassThru -Wait -ArgumentList @(
    '-batchmode','-nographics','-quit','-projectPath',('"' + $project + '"'),
    '-buildTarget','Win64','-executeMethod','BuildProbe.Run','-logFile',('"' + $buildlog + '"'))
if ($process.ExitCode -ne 0 -or !(Select-String -LiteralPath $buildlog -SimpleMatch 'UNITY_BUILD Succeeded' -Quiet)) {
    Select-String -LiteralPath $buildlog -Pattern 'error CS[0-9]+|UnityException|BuildFailed|^Error:' | Select-Object -First 12
    throw "Player build failed. See $buildlog"
}
foreach ($dll in $packages.Keys) {
    $source = "$kit/artifacts/$($packages[$dll])/$dll.dll"
    $hash = (Get-FileHash -LiteralPath $source).Hash
    if ($hash -ne (Get-FileHash -LiteralPath "$build/NpcPortCheck_Data/Managed/$dll.dll").Hash) {
        throw "Player DLL changed: $dll"
    }
    Write-Output "$dll $hash"
}
$flags = @(
    '-batchmode','-nographics','-modelPort',$Port,'-logFile',('"' + $log + '"'))
if ($Conversation) { $flags += '-conversation' }
$player = Start-Process -FilePath "$build/NpcPortCheck.exe" -WorkingDirectory $build -WindowStyle Hidden -PassThru -ArgumentList $flags
if (!$player.WaitForExit(90000)) { $player.Kill(); throw 'Temporary player did not exit' }
$messages = @(Select-String -LiteralPath $log -Pattern '^UNITY_(PLAYER|SAVE)_|^DIALOGUE_ENGINE_PASS' | ForEach-Object { $_.Line })
$messages
if ($player.ExitCode -ne 0 -or !($messages -match '^UNITY_PLAYER_PASS ') -or
    !($messages -match '^UNITY_PLAYER_GENRES .* Rhythm ') -or
    ($Conversation -and !($messages -match '^DIALOGUE_ENGINE_PASS .*generated=1')) -or
    !($messages -match '^DIALOGUE_ENGINE_PASS ') -or @($messages -match '^UNITY_SAVE_PASS .* normal=2 rejected=16$').Count -ne 2) {
    throw "Player verification failed. See $log"
}
