param(
    [Parameter(Mandatory)][ValidateRange(1,65535)][int]$Port,
    [ValidateSet('net10.0','net11.0')][string]$Framework = 'net11.0',
    [switch]$Conversation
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
    $sample = if ($Conversation) { 'Conversation' } else { 'Dialogue' }
    Copy-Item -Path "$kit/samples/$sample/*.cs" -Destination $dir
    Copy-Item -LiteralPath "$kit/global.json" -Destination $dir
    (Get-Content -LiteralPath "$PSScriptRoot/PortProject.csproj" -Raw).Replace('net10.0',$Framework) |
        Set-Content -LiteralPath "$dir/Dialogue.csproj" -Encoding utf8
    dotnet build "$dir/Dialogue.csproj" -c Release -warnaserror --disable-build-servers -m:1 -v:q
    if ($LASTEXITCODE) { throw 'Standalone dialogue build failed' }
    $out = "$dir/bin/Release/$Framework"
    dotnet "$out/Dialogue.dll" --offline --verify | Tee-Object -FilePath "$dir/offline.log"
    if ($LASTEXITCODE) { throw 'Offline dialogue test failed' }
    if ($Conversation) {
        if (!(Select-String -LiteralPath "$dir/offline.log" -Pattern '^CONVERSATION_OFFLINE_PASS served=4 lines=0' -Quiet)) {
            throw 'Offline handoff failed'
        }
        # New facts enter only through standard input. The second question never supplies the answer.
        if ($version -eq 'portable') {
            $scene = 'Life'
            $fact = if ($Framework -eq 'net10.0') { '살구나무' } else { '자두나무' }
            $questions = @("아라야, 내일 같이 심을 나무는 ${fact}야.", '우리가 내일 무슨 나무 심기로 했지?', '')
            $speaker = '^민호  아라  '
        } else {
            $scene = 'Cafe'
            $fact = if ($Framework -eq 'net10.0') { '보라색' } else { '초록색' }
            $questions = @("연우 씨, 새로 들어온 찻잔 색은 ${fact}이에요.", '방금 얘기한 찻잔이 무슨 색이었죠?', '')
            $speaker = '^주방장님  연우  '
        }
        $questions | dotnet "$out/Dialogue.dll" $Port $scene | Tee-Object -FilePath "$dir/lines.log"
        if ($LASTEXITCODE) { throw 'Interactive conversation failed' }
        $lines = @(Select-String -LiteralPath "$dir/lines.log" -Pattern $speaker)
        if ($lines.Count -ne 2 -or !$lines[1].Line.Contains($fact)) { throw "Lost player input: $dir/lines.log" }
    } else {
        dotnet "$out/Dialogue.dll" $Port --verify | Tee-Object -FilePath "$dir/lines.log"
        if ($LASTEXITCODE) { throw 'Live dialogue test failed' }
        foreach ($name in 'Rpg','Cafe','Survival','Strategy','Life','Sports','Rhythm') {
            if (!(Select-String -LiteralPath "$dir/lines.log" -Pattern "^$name [0-9]+ms Model " -Quiet) -or
                !(Select-String -LiteralPath "$dir/offline.log" -Pattern "^$name [0-9]+ms Disabled " -Quiet)) { throw "Missing genre $name" }
        }
    }
    foreach ($f in $lib) {
        if ($hashes[$f.Name] -ne (Get-FileHash -LiteralPath "$out/$($f.Name)").Hash -or
            $hashes[$f.Name] -ne (Get-FileHash -LiteralPath $f.FullName).Hash) { throw "Modified $($f.Name)" }
    }
    if (Compare-Object $before @(Get-KitSources)) { throw 'Kit sources changed' }
    $result = if ($Conversation) { "CONVERSATION_CONSUMER_PASS $version $Framework scene=$scene turns=2" }
              else { "DIALOGUE_PASS $version $Framework genres=7" }
    Write-Output "$result source_delta=0 core=$($hashes['Npc.Autonomy.dll']) client=$($hashes['Npc.LocalLlm.dll'])"
}
