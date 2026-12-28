param([switch]$CoreOnly)
$ErrorActionPreference = 'Stop'
$kit = Split-Path $PSScriptRoot -Parent
$source = Join-Path $kit 'artifacts/packages'
$package = Join-Path $kit 'artifacts/com.cianjs.npc-autonomy'
$dir = Join-Path $kit ('artifacts/consumer-' + [Guid]::NewGuid().ToString('N'))
$version = (Get-Content -LiteralPath "$package/package.json" -Raw | ConvertFrom-Json).version
New-Item -ItemType Directory -Path $dir | Out-Null
foreach ($file in 'Sports.csproj','Program.cs') {
    Copy-Item -LiteralPath "$kit/samples/Ports/Sports/$file" -Destination $dir
}
if (!(Test-Path -LiteralPath "$source/CianJS.Npc.Autonomy.$version.nupkg")) { throw 'Package version mismatch' }
$timer = [Diagnostics.Stopwatch]::StartNew()
dotnet restore "$dir/Sports.csproj" --source $source --packages "$dir/cache" -warnaserror -v:q
if ($LASTEXITCODE) { throw 'Local restore failed' }
dotnet build "$dir/Sports.csproj" --no-restore -c Release -warnaserror -v:q
if ($LASTEXITCODE) { throw 'Consumer did not build' }
$out = "$dir/bin/Release/net11.0"
$hash = (Get-FileHash -LiteralPath "$package/Npc.Autonomy.dll").Hash
if ($hash -ne (Get-FileHash -LiteralPath "$out/Npc.Autonomy.dll").Hash) { throw 'Wrong DLL' }
$files = @("$out/Npc.Autonomy.dll")
foreach ($module in 'Autonomy','Decision','Emotion','Execution','Memory','Relationship') {
    $files += "$kit/src/Npc.Autonomy/bin/Release/net10.0/Npc.$module.dll"
}
$client = "$kit/artifacts/com.cianjs.npc-local-llm/Npc.LocalLlm.dll"
if (!$CoreOnly) {
    if (!(Test-Path -LiteralPath "$source/CianJS.Npc.LocalLlm.$version.nupkg")) { throw 'Missing local dialogue package' }
    $files += $client
}
foreach ($file in $files) {
    $pe = [System.Reflection.PortableExecutable.PEReader]::new([IO.File]::OpenRead($file))
    try {
        $entry = $pe.ReadDebugDirectory() | Where-Object Type -eq CodeView
        if (!$pe.ReadCodeViewDebugDirectoryData($entry).Path.StartsWith('/_/')) { throw 'Unmapped debug path' }
    } finally { $pe.Dispose() }
}
Write-Output "DEBUG_PATH_PASS count=$($files.Count)"
dotnet "$out/Sports.dll"
if ($LASTEXITCODE) { throw 'Sports scenario failed' }
if (!$CoreOnly) {
    # The files to hand over come from tools/Pack-Release.ps1. Check them as a user would get them.
    $release = Join-Path $kit "artifacts/release/$version"
    $listed = @(Get-Content -LiteralPath "$release/SHA256SUMS")
    foreach ($line in $listed) {
        $sum,$file = $line -split '  ',2
        if ((Get-FileHash -LiteralPath "$release/$file").Hash -ne $sum) { throw "Checksum mismatch: $file" }
    }
    foreach ($file in "NPC-Autonomy-Kit-$version.zip","CianJS.Npc.Autonomy.$version.nupkg","CianJS.Npc.LocalLlm.$version.nupkg",'SOURCE.sha256','BUILD.json') {
        if (!($listed | Where-Object { $_.EndsWith("  $file") })) { throw "Not in SHA256SUMS: $file" }
    }
    foreach ($name in 'Autonomy','LocalLlm') {
        $file = "CianJS.Npc.$name.$version.nupkg"
        if ((Get-FileHash -LiteralPath "$release/$file").Hash -ne (Get-FileHash -LiteralPath "$source/$file").Hash) { throw "Installed another package: $file" }
    }
    $unpacked = "$dir/release"
    [IO.Compression.ZipFile]::ExtractToDirectory("$release/NPC-Autonomy-Kit-$version.zip", $unpacked)
    if ((Get-FileHash -LiteralPath "$unpacked/Packages/com.cianjs.npc-autonomy/Npc.Autonomy.dll").Hash -ne $hash -or
        (Get-FileHash -LiteralPath "$unpacked/Packages/com.cianjs.npc-local-llm/Npc.LocalLlm.dll").Hash -ne (Get-FileHash -LiteralPath $client).Hash) {
        throw 'ZIP and packages hold different DLLs'
    }
    dotnet build "$unpacked/tools/PacedWorker/PacedWorker.csproj" -c Release -warnaserror -v:q
    if ($LASTEXITCODE) { throw 'The worker does not build from the ZIP alone' }
    Write-Output "RELEASE_FILES_PASS version=$version listed=$($listed.Count) worker=built_from_zip"
    $dialogue = New-Item -ItemType Directory -Path "$dir/dialogue"
    foreach ($file in 'Dialogue.csproj','Program.cs','DialogueExamples.cs') {
        Copy-Item -LiteralPath "$kit/samples/Dialogue/$file" -Destination $dialogue
    }
    # This consumer only references LocalLlm. Its dependency must resolve from the pack output.
    dotnet restore "$dialogue/Dialogue.csproj" --source $source --packages "$dialogue/cache" -warnaserror -v:q
    if ($LASTEXITCODE) { throw 'Dialogue package restore failed' }
    dotnet build "$dialogue/Dialogue.csproj" --no-restore -c Release -warnaserror -v:q
    if ($LASTEXITCODE) { throw 'Dialogue consumer did not build' }
    $dialogueOut = "$dialogue/bin/Release/net11.0"
    if ($hash -ne (Get-FileHash -LiteralPath "$dialogueOut/Npc.Autonomy.dll").Hash -or
        (Get-FileHash -LiteralPath $client).Hash -ne (Get-FileHash -LiteralPath "$dialogueOut/Npc.LocalLlm.dll").Hash) {
        throw 'Dialogue consumer DLL mismatch'
    }
    dotnet "$dialogueOut/Dialogue.dll" --offline --verify
    if ($LASTEXITCODE) { throw 'Offline dialogue consumer failed' }
    Write-Output "DIALOGUE_PACKAGE_PASS version=$version sha256=$((Get-FileHash -LiteralPath $client).Hash)"
    # Ask the running process which files it loaded, not only what lies in the output folder.
    $loaded = New-Item -ItemType Directory -Path "$dir/loaded"
    Copy-Item -LiteralPath "$dialogue/Dialogue.csproj" -Destination "$loaded/Loaded.csproj"
    @'
foreach (var assembly in new[] { typeof(Npc.Autonomy.NpcAgent).Assembly, typeof(Npc.LocalLlm.LlamaCppModel).Assembly })
    Console.WriteLine($"LOADED {assembly.GetName().Name} {assembly.GetName().Version} " +
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(assembly.Location))));
'@ | Set-Content -LiteralPath "$loaded/Program.cs" -Encoding utf8
    dotnet restore "$loaded/Loaded.csproj" --source $source --packages "$loaded/cache" -warnaserror -v:q
    if ($LASTEXITCODE) { throw 'Loaded-file consumer restore failed' }
    dotnet build "$loaded/Loaded.csproj" --no-restore -c Release -warnaserror -v:q
    if ($LASTEXITCODE) { throw 'Loaded-file consumer did not build' }
    $lines = @(dotnet "$loaded/bin/Release/net11.0/Loaded.dll")
    if ($LASTEXITCODE) { throw 'Loaded-file consumer failed' }
    $lines
    foreach ($line in "LOADED Npc.Autonomy $version.0 $hash","LOADED Npc.LocalLlm $version.0 $((Get-FileHash -LiteralPath $client).Hash)") {
        if ($lines -notcontains $line) { throw "Another DLL was loaded. Expected $line" }
    }
    $chat = New-Item -ItemType Directory -Path "$dir/conversation"
    Copy-Item -LiteralPath "$dialogue/Dialogue.csproj" -Destination "$chat/Conversation.csproj"
    Copy-Item -Path "$kit/samples/Conversation/*.cs" -Destination $chat
    dotnet restore "$chat/Conversation.csproj" --source $source --packages "$chat/cache" -warnaserror -v:q
    if ($LASTEXITCODE) { throw 'Conversation consumer restore failed' }
    dotnet build "$chat/Conversation.csproj" --no-restore -c Release -warnaserror -v:q
    if ($LASTEXITCODE) { throw 'Conversation consumer did not build' }
    $chatOut = "$chat/bin/Release/net11.0"
    if ($hash -ne (Get-FileHash -LiteralPath "$chatOut/Npc.Autonomy.dll").Hash -or
        (Get-FileHash -LiteralPath $client).Hash -ne (Get-FileHash -LiteralPath "$chatOut/Npc.LocalLlm.dll").Hash) {
        throw 'Conversation consumer DLL mismatch'
    }
    dotnet "$chatOut/Conversation.dll" --offline
    if ($LASTEXITCODE) { throw 'Offline conversation consumer failed' }
    dotnet "$chatOut/Conversation.dll" --offline --social --verify --change
    if ($LASTEXITCODE) { throw 'Offline social scene failed' }
    dotnet "$chatOut/Conversation.dll" --offline --own-plan --verify
    if ($LASTEXITCODE) { throw 'Offline own-plan scene failed' }
    dotnet "$chatOut/Conversation.dll" --offline --partner --verify
    if ($LASTEXITCODE) { throw 'Offline partner scene failed' }
}
Write-Output "PACKAGE_PASS version=$version sha256=$hash install_build_run_ms=$($timer.ElapsedMilliseconds)"
