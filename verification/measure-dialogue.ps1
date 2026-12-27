param(
    [ValidateSet(1,2)][int]$Threads = 2,
    [ValidateSet('portable','modular')][string]$Flavor = 'portable',
    [ValidateSet('full','gate','chain')][string]$Mode = 'full',
    [switch]$PinServer,
    [string]$Directory = "$env:LOCALAPPDATA/CianJS/NpcAutonomy/qwen3-0.6b-b13368",
    [string]$GpuLayers = '0'
)
$ErrorActionPreference = 'Stop'
$kit = Split-Path $PSScriptRoot -Parent
$folder = "$PSScriptRoot/DialogueBench"
dotnet build "$folder/DialogueBench.csproj" -c Release -p:Flavor=$Flavor -warnaserror -v:q --disable-build-servers -m:1
if ($LASTEXITCODE) { throw 'Failed to build benchmark' }
$bin = "$folder/bin/Release/$Flavor/net11.0"
foreach ($dll in 'Npc.Autonomy','Npc.LocalLlm') {
    $package = if ($dll -eq 'Npc.Autonomy') { 'npc-autonomy' } else { 'npc-local-llm' }
    $origin = if ($Flavor -eq 'portable' -or $dll -eq 'Npc.LocalLlm') { "$kit/artifacts/com.cianjs.$package" } else { "$kit/src/$dll/bin/Release/net10.0" }
    $hash = (Get-FileHash -LiteralPath "$origin/$dll.dll").Hash
    if ((Get-FileHash -LiteralPath "$bin/$dll.dll").Hash -ne $hash) { throw "Stale $dll" }
    Write-Output "$dll $hash"
}
$results = "$kit/artifacts/measure-$Mode-$Flavor-$Threads-$([Guid]::NewGuid().ToString('N')).jsonl"
$extra = @(if ($Mode -ne 'full') { "--$Mode" })
& "$kit/tools/Start-LocalModel.ps1" -Directory $Directory -Port 0 -Threads $Threads -GpuLayers $GpuLayers -Run {
    param($apiPort,$modelProcess)
    # Limit only this test server. Masks 1 and 5 match the 0.5 measurements on the 5900X.
    if ($PinServer) {
        $mask = if ($Threads -eq 1) { 1 } else { 5 }
        $modelProcess.ProcessorAffinity = [IntPtr]$mask
        $modelProcess.Refresh()
        if ($modelProcess.ProcessorAffinity.ToInt64() -ne $mask) { throw 'Server affinity was not applied' }
        Write-Output "CPU server_affinity=$mask threads=$Threads"
    }
    dotnet "$bin/DialogueBench.dll" $apiPort $results @extra
    if ($LASTEXITCODE) { throw 'Benchmark failed' }
    $modelProcess.Refresh()
    if ($PinServer -and $modelProcess.ProcessorAffinity.ToInt64() -ne $mask) { throw 'Server affinity changed' }
    Write-Output "CPU threads=$Threads peak_MiB=$([math]::Round($modelProcess.PeakWorkingSet64/1MB,1)) file=$results"
}
