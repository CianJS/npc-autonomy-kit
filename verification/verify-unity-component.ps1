#requires -Version 7.0
param(
    [Parameter(Mandatory)][string]$Unity,
    [Parameter(Mandatory)][string]$Package,
    [ValidateSet('Win64','Linux64','OSXUniversal','WebGL','Android','iOS')][string]$Target = 'Win64',
    [switch]$IL2CPP,
    [string]$EditorVersion,
    [string]$LocalModelPackage,
    [ValidateRange(0,65535)][int]$DialoguePort = 0,
    [string]$Work = (Join-Path ([IO.Path]::GetTempPath()) ('nak-component-' + [Guid]::NewGuid().ToString('N')))
)
$ErrorActionPreference = 'Stop'
$Unity = (Resolve-Path -LiteralPath $Unity).ProviderPath
$Package = (Resolve-Path -LiteralPath $Package).ProviderPath
if (!$EditorVersion) { $EditorVersion = [regex]::Match($Unity,'\d+\.\d+\.\d+[abfp]\d+').Value }
if (!$EditorVersion) { throw 'Supply the Unity -EditorVersion' }
if ($Target -in 'WebGL','Android','iOS') { $IL2CPP = $true }
$hidden = @{}
if ($IsWindows) { $hidden.WindowStyle = 'Hidden' }
$work = (New-Item -ItemType Directory -Path $Work).FullName
$project = "$work/Project"
Write-Output "Unity $EditorVersion target=$Target il2cpp=$IL2CPP logs=$work"
foreach ($path in 'Project/Assets/Editor','Project/Assets/Resources','Project/Packages','Project/ProjectSettings','Build') {
    $null = New-Item -Path "$work/$path" -ItemType Directory
}
Set-Content -LiteralPath "$project/ProjectSettings/ProjectVersion.txt" -Encoding ascii -Value "m_EditorVersion: $EditorVersion"
Copy-Item -LiteralPath $Package -Destination "$project/Packages/npc.tgz"
$dependencies = @{ 'com.cianjs.npc-autonomy' = 'file:npc.tgz' }
if ($LocalModelPackage) {
    Copy-Item -LiteralPath $LocalModelPackage -Destination "$project/Packages/local.tgz"
    $dependencies['com.cianjs.npc-local-llm'] = 'file:local.tgz'
} elseif ($DialoguePort) { throw 'Supply -LocalModelPackage for a live conversation.' }
if ($IL2CPP -and $Target -eq 'Linux64' -and $IsWindows -and $EditorVersion -like '6000.0.*') {
    $dependencies['com.unity.toolchain.win-x86_64-linux-x86_64'] = '2.0.11'
}
@{ dependencies = $dependencies } | ConvertTo-Json | Set-Content -LiteralPath "$project/Packages/manifest.json" -Encoding ascii
Copy-Item -LiteralPath "$PSScriptRoot/UnityComponent/BuildComponent.cs" -Destination "$project/Assets/Editor"
Copy-Item -LiteralPath "$PSScriptRoot/UnityComponent/ComponentProbe.cs" -Destination "$project/Assets"
Copy-Item -LiteralPath "$PSScriptRoot/EngineAdapters/GameplayProbe.cs" -Destination "$project/Assets"
Copy-Item -LiteralPath "$PSScriptRoot/EngineAdapters/Games.txt" -Destination "$project/Assets/Resources"
$flags = @('-batchmode','-nographics','-quit','-projectPath',('"' + $project + '"'),'-buildTarget',$Target,
    '-executeMethod','BuildComponent.Run','-logFile',('"' + $work + '/build.log"'))
if ($IL2CPP) { $flags += '-npcIl2cpp' }
$editor = Start-Process -FilePath $Unity -PassThru -ArgumentList $flags @hidden
if (!$editor.WaitForExit(1800000)) { $editor.Kill($true); throw "Editor timeout in $work" }
$expected = @{ Win64='StandaloneWindows64'; Linux64='StandaloneLinux64'; OSXUniversal='StandaloneOSX'; Android='Android'; iOS='iOS'; WebGL='WebGL' }[$Target]
$backend = if ($IL2CPP) { 'IL2CPP' } else { 'Mono2x' }
$built = Select-String -LiteralPath "$work/build.log" -SimpleMatch "NPC_BUILD_PASS target=$expected backend=$backend "
if ($editor.ExitCode -or !$built) {
    Select-String -LiteralPath "$work/build.log" -Pattern 'error CS\d+|UnityException|BuildFailed|^Error:|^Exception:' | Select-Object -First 12
    throw "Build failed. See $work/build.log"
}
$built.Line
if ($Target -eq 'WebGL' -and !(Get-ChildItem -LiteralPath "$work/Build/Web/Build" -Filter '*.wasm')) { throw 'No WebAssembly output' }
if ($Target -eq 'iOS') {
    foreach ($path in 'Unity-iPhone.xcodeproj/project.pbxproj','Il2CppOutputProject/Source/il2cppOutput/Npc.Engine.cpp',
        'Il2CppOutputProject/Source/il2cppOutput/Npc.Autonomy.Unity.cpp','Il2CppOutputProject/Source/il2cppOutput/Npc.Autonomy.cpp') {
        if (!(Test-Path -LiteralPath "$work/Build/iOS/$path" -PathType Leaf)) { throw "Missing $path" }
    }
    Write-Output 'NPC_IOS_PROJECT_PASS signed=false'
}
if ($Target -eq 'Android' -and !(Test-Path -LiteralPath "$work/Build/Component.apk" -PathType Leaf)) { throw 'Missing ARM64 APK' }
if ($Target -eq 'Linux64' -and !(Test-Path -LiteralPath "$work/Build/Component.x86_64" -PathType Leaf)) { throw 'Missing Linux player' }
if ($Target -eq 'OSXUniversal' -and !(Test-Path -LiteralPath "$work/Build/Component.app/Contents/MacOS/ComponentCheck" -PathType Leaf)) { throw 'Missing macOS player' }
$player = if ($Target -eq 'Win64' -and $IsWindows) { 'Component.exe' }
    elseif ($Target -eq 'Linux64' -and $IsLinux) { 'Component.x86_64' }
    elseif ($Target -eq 'OSXUniversal' -and $IsMacOS) { 'Component.app/Contents/MacOS/ComponentCheck' }
if (!$player -and $DialoguePort) { throw "No local player for $Target." }
if (!$player) { Write-Output 'NPC_BUILD_ONLY skipped_player=true'; return }
$playerArgs = @('-batchmode','-nographics','-logFile',('"' + $work + '/player.log"'))
if ($DialoguePort) { $playerArgs += @('-npcModelPort',"$DialoguePort") }
$run = Start-Process -FilePath "$work/Build/$player" -WorkingDirectory "$work/Build" -PassThru @hidden -ArgumentList $playerArgs
if (!$run.WaitForExit(90000)) { $run.Kill($true); throw 'Player timeout' }
$marker = Select-String -LiteralPath "$work/player.log" -SimpleMatch 'NPC_COMPONENT_PASS games=7 inspector=true save=true stale=0'
$games = @(Select-String -LiteralPath "$work/player.log" -Pattern '^TRANSITION_PASS ')
$goals = @(Select-String -LiteralPath "$work/player.log" -Pattern '^UNITY_GOAL_PASS ')
$bindings = Select-String -LiteralPath "$work/player.log" -Pattern '^UNITY_BINDING_PASS '
$exceptions = Select-String -LiteralPath "$work/player.log" -Pattern '^([\w.]+)?Exception:|^Unhandled [Ee]xception|^Assertion failed|^NPC_COMPONENT_FAIL'
if ($exceptions) { throw "Player reported $($exceptions.Count) errors. See $work/player.log" }
if ($run.ExitCode -or !$marker -or !$bindings -or $games.Count -ne 7 -or $goals.Count -ne 7) { throw "Player verification failed. See $work/player.log" }
if ($DialoguePort) {
    $live = Select-String -LiteralPath "$work/player.log" -Pattern '^UNITY_LIVE_PASS '
    if (!$live) { throw 'No live conversation reached the game UI.' }
    Write-Output $live.Line
}
Write-Output $bindings.Line
$goals.Line
$games.Line
$marker.Line
