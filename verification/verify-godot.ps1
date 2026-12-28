param([Parameter(Mandatory)][string]$Godot, [ValidateRange(0,65535)][int]$Port = 0, [switch]$Conversation)
$ErrorActionPreference = 'Stop'
if ($Conversation -and !$Port) { throw 'Pass a running conversation model port.' }
$kit = Split-Path $PSScriptRoot -Parent
$dll = Join-Path $kit 'artifacts/com.cianjs.npc-autonomy/Npc.Autonomy.dll'
$project = Join-Path $kit ('artifacts/godot-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $project | Out-Null
foreach ($file in 'Greenhouse.cs','Main.tscn','project.godot','Greenhouse.csproj') {
    Copy-Item -LiteralPath "$PSScriptRoot/GodotGreenhouse/$file" -Destination $project
}
Copy-Item -LiteralPath $dll -Destination $project
if ($Port) {
    $client = Join-Path $kit 'artifacts/com.cianjs.npc-local-llm/Npc.LocalLlm.dll'
    Copy-Item -LiteralPath $client,"$PSScriptRoot/EngineDialogueProbe.cs","$kit/samples/Dialogue/DialogueExamples.cs" -Destination $project
}
Copy-Item -LiteralPath "$PSScriptRoot/EngineProbe.cs" -Destination $project
Copy-Item -LiteralPath "$PSScriptRoot/PortSave.cs","$PSScriptRoot/PortScenarios.cs","$PSScriptRoot/PartnerScenarios.cs","$PSScriptRoot/StrategyScenarios.cs" -Destination $project
foreach ($genre in Get-ChildItem -LiteralPath "$kit/samples/Ports" -Directory) {
    Copy-Item -LiteralPath "$($genre.FullName)/Program.cs" -Destination "$project/$($genre.Name)Port.cs"
}
dotnet build "$project/Greenhouse.csproj" -c Debug -warnaserror -v:q
if ($LASTEXITCODE -ne 0) { throw 'Godot project did not build' }
$copy = "$project/.godot/mono/temp/bin/Debug/Npc.Autonomy.dll"
if ((Get-FileHash $copy).Hash -ne (Get-FileHash $dll).Hash) { throw 'DLL mismatch' }
if ($Port -and (Get-FileHash "$project/.godot/mono/temp/bin/Debug/Npc.LocalLlm.dll").Hash -ne (Get-FileHash $client).Hash) {
    throw 'Dialogue DLL mismatch'
}
$flags = @()
if ($Conversation) { $flags += 'conversation' }
& $Godot --headless --path $project --max-fps 60 --quit-after 5400 -- $Port @flags | Tee-Object -FilePath "$project/test.log"
if ($LASTEXITCODE -ne 0 -or !(Select-String -LiteralPath "$project/test.log" -Pattern '^GODOT_PORT_PASS' -Quiet) -or
    ($Port -and !(Select-String -LiteralPath "$project/test.log" -Pattern '^DIALOGUE_ENGINE_PASS' -Quiet)) -or
    ($Conversation -and !(Select-String -LiteralPath "$project/test.log" -Pattern '^DIALOGUE_ENGINE_PASS .*generated=1' -Quiet)) -or
    !(Select-String -LiteralPath "$project/test.log" -Pattern '^PORTABLE_ENGINE_PASS .* Rhythm ' -Quiet)) {
    throw "Godot failed: $project/test.log"
}
