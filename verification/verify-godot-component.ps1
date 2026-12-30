#requires -Version 7.0
param(
    [Parameter(Mandatory)][string]$Godot,
    [Parameter(Mandatory)][string]$Package,
    [string]$Work = (Join-Path ([IO.Path]::GetTempPath()) ('nak-gd-' + [Guid]::NewGuid().ToString('N')))
)
$ErrorActionPreference = 'Stop'
$Godot = (Resolve-Path -LiteralPath $Godot).ProviderPath
if ($IsWindows -and !(Test-Path -LiteralPath (Join-Path (Split-Path $Godot) 'GodotSharp/Api/Debug/GodotSharpEditor.dll'))) {
    throw 'Provide the complete Godot .NET editor distribution, including GodotSharpEditor.dll.'
}
$work = (New-Item -ItemType Directory -Path $Work).FullName
$project = (New-Item -ItemType Directory -Path "$work/project").FullName
Write-Output "GDScript project $project"
foreach ($name in 'Component.csproj','project.godot','Main.tscn','main.gd','live_dialogue.gd') {
    Copy-Item -LiteralPath "$PSScriptRoot/GodotComponent/$name" -Destination $project
}
[IO.Compression.ZipFile]::ExtractToDirectory((Resolve-Path -LiteralPath $Package).ProviderPath,$project)
Copy-Item -LiteralPath "$PSScriptRoot/EngineAdapters/Games.txt" -Destination $project
$previous = $env:NUGET_PACKAGES
try {
    $env:NUGET_PACKAGES = "$work/packages"
    dotnet restore "$project/Component.csproj" --no-http-cache
    if ($LASTEXITCODE) { throw 'Godot clean restore failed.' }
    dotnet build "$project/Component.csproj" --no-restore -warnaserror
    if ($LASTEXITCODE) { throw 'Godot test project did not build.' }
} finally { $env:NUGET_PACKAGES = $previous }
foreach ($name in 'Npc.Autonomy.dll','Npc.Engine.dll','Npc.LocalLlm.dll') {
    $expected = Get-FileHash -LiteralPath "$project/addons/npc_autonomy/lib/$name"
    $actual = Get-FileHash -LiteralPath "$project/.godot/mono/temp/bin/Debug/$name"
    if ($expected.Hash -cne $actual.Hash) { throw "Unexpected $name" }
    Write-Output "$name $($actual.Hash)"
}
& $Godot --headless --path $project --import --quit-after 600 2>&1 | Set-Content -LiteralPath "$work/import.log"
if ($LASTEXITCODE -or (Select-String -LiteralPath "$work/import.log" -Quiet -Pattern 'SCRIPT ERROR:|ERROR:|Unhandled exception')) {
    throw "Editor import failed. See $work/import.log"
}
$classes = Get-Content -LiteralPath "$project/.godot/global_script_class_cache.cfg" -Raw
foreach ($name in 'AutonomousNpc','NpcAction','NpcMemory','NpcDialogue','NpcInfluence') {
    if (!$classes.Contains('"class": &"' + $name + '"')) { throw "Missing Godot class $name." }
    Write-Output "CLASS_PASS $name"
}
& $Godot --headless --path $project --max-fps 60 --quit-after 600 2>&1 | Tee-Object -FilePath "$work/godot.log"
if ($LASTEXITCODE -or !(Select-String -LiteralPath "$work/godot.log" -Quiet -Pattern '^GDSCRIPT_COMPONENT_PASS games=7 ') -or
    !(Select-String -LiteralPath "$work/godot.log" -Quiet -Pattern '^GODOT_BINDING_PASS ') -or
    @(Select-String -LiteralPath "$work/godot.log" -Pattern '^GDSCRIPT_GAME_PASS ').Count -ne 7 -or
    @(Select-String -LiteralPath "$work/godot.log" -Pattern '^GODOT_GOAL_PASS ').Count -ne 7 -or
    @(Select-String -LiteralPath "$work/godot.log" -Pattern '^TRANSITION_PASS ').Count -ne 7 -or
    (Select-String -LiteralPath "$work/godot.log" -Quiet -Pattern 'SCRIPT ERROR:|^ERROR:|Unhandled exception')) {
    throw "GDScript verification failed. See $work/godot.log"
}
