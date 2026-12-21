param(
    [ValidateSet(1,2)][int]$Threads = 2,
    [string]$Directory = "$env:LOCALAPPDATA/CianJS/NpcAutonomy/qwen3-0.6b-b13368"
)
$ErrorActionPreference = 'Stop'
$kit = Split-Path $PSScriptRoot -Parent
$folder = "$PSScriptRoot/DialogueBench"
dotnet build "$folder/DialogueBench.csproj" -c Release -warnaserror -v:q --disable-build-servers -m:1
if ($LASTEXITCODE) { throw 'Failed to build benchmark' }
$bin = "$folder/bin/Release/net11.0"
foreach ($dll in 'Npc.Autonomy','Npc.LocalLlm') {
    $package = if ($dll -eq 'Npc.Autonomy') { 'npc-autonomy' } else { 'npc-local-llm' }
    $hash = (Get-FileHash -LiteralPath "$kit/artifacts/com.cianjs.$package/$dll.dll").Hash
    if ((Get-FileHash -LiteralPath "$bin/$dll.dll").Hash -ne $hash) { throw "Stale $dll" }
    Write-Output "$dll $hash"
}
$results = "$kit/artifacts/measure-$Threads-$([Guid]::NewGuid().ToString('N')).jsonl"
& "$kit/tools/Start-LocalModel.ps1" -Directory $Directory -Port 0 -Threads $Threads -Run {
    param($apiPort,$modelProcess)
    dotnet "$bin/DialogueBench.dll" $apiPort $results
    if ($LASTEXITCODE) { throw 'Benchmark failed' }
    $modelProcess.Refresh()
    Write-Output "CPU threads=$Threads peak_MiB=$([math]::Round($modelProcess.PeakWorkingSet64/1MB,1)) file=$results"
}
