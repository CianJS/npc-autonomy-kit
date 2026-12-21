param(
    [Parameter(Mandatory)][ValidateRange(1,65535)][int]$Port,
    [ValidateSet('net10.0','net11.0')][string]$Framework = 'net11.0'
)
$ErrorActionPreference = 'Stop'
$kit = Split-Path $PSScriptRoot -Parent
function Get-KitSources {
    Get-ChildItem -LiteralPath "$kit/src" -Recurse -File |
        Where-Object { $_.FullName -notmatch '[/\\](bin|obj)[/\\]' } |
        ForEach-Object { $_.FullName + '=' + (Get-FileHash -LiteralPath $_.FullName).Hash }
}
$before = @(Get-KitSources)
$work = Join-Path $kit ('artifacts/dialogue-' + [Guid]::NewGuid().ToString('N'))
$client = "$kit/artifacts/com.cianjs.npc-local-llm/Npc.LocalLlm.dll"
foreach ($version in 'portable','modular') {
    $source = if ($version -eq 'portable') { "$kit/artifacts/com.cianjs.npc-autonomy" }
              else { "$kit/src/Npc.Autonomy/bin/Release/net10.0" }
    $lib = @(Get-ChildItem -Path "$source/Npc.*.dll" -File) + @(Get-Item -LiteralPath $client)
    $expected = if ($version -eq 'portable') { 2 } else { 7 }
    if ($lib.Count -ne $expected) { throw 'Missing or ambiguous library set' }
    $dir = Join-Path $work $version
    $null = New-Item -ItemType Directory -Path "$dir/lib"
    $hashes = @{}
    foreach ($f in $lib) {
        $hashes[$f.Name] = (Get-FileHash -LiteralPath $f.FullName).Hash
        Copy-Item -LiteralPath $f.FullName -Destination "$dir/lib"
    }
    Copy-Item -Path "$kit/samples/Dialogue/*.cs" -Destination $dir
    Copy-Item -LiteralPath "$kit/global.json" -Destination $dir
    (Get-Content -LiteralPath "$PSScriptRoot/PortProject.csproj" -Raw).Replace('net10.0',$Framework) |
        Set-Content -LiteralPath "$dir/Dialogue.csproj" -Encoding utf8
    dotnet build "$dir/Dialogue.csproj" -c Release -warnaserror --disable-build-servers -m:1 -v:q
    if ($LASTEXITCODE) { throw 'Standalone dialogue build failed' }
    $out = "$dir/bin/Release/$Framework"
    dotnet "$out/Dialogue.dll" --offline --verify | Tee-Object -FilePath "$dir/offline.log"
    if ($LASTEXITCODE) { throw 'Offline dialogue test failed' }
    dotnet "$out/Dialogue.dll" $Port --verify | Tee-Object -FilePath "$dir/lines.log"
    if ($LASTEXITCODE) { throw 'Live dialogue test failed' }
    foreach ($name in 'Rpg','Cafe','Survival','Strategy','Life','Sports') {
        if (!(Select-String -LiteralPath "$dir/lines.log" -Pattern "^$name [0-9]+ms Model " -Quiet) -or
            !(Select-String -LiteralPath "$dir/offline.log" -Pattern "^$name [0-9]+ms Disabled " -Quiet)) { throw "Missing genre $name" }
    }
    foreach ($f in $lib) {
        if ($hashes[$f.Name] -ne (Get-FileHash -LiteralPath "$out/$($f.Name)").Hash -or
            $hashes[$f.Name] -ne (Get-FileHash -LiteralPath $f.FullName).Hash) { throw "Modified $($f.Name)" }
    }
    if (Compare-Object $before @(Get-KitSources)) { throw 'Kit sources changed' }
    Write-Output "DIALOGUE_PASS $version $Framework genres=6 source_delta=0 core=$($hashes['Npc.Autonomy.dll']) client=$($hashes['Npc.LocalLlm.dll'])"
}
