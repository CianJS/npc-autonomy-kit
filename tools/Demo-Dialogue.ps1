# PowerShell 7, Windows x64. Uses the local NuGet packages or builds them from the kit sources.
param(
    [ValidateRange(1,64)][int]$Threads = 2,
    [switch]$Offline,
    [switch]$Free,
    [string]$Directory = "$env:LOCALAPPDATA/CianJS/NpcAutonomy/qwen3-0.6b-b13368"
)
$ErrorActionPreference = 'Stop'
$kit = Split-Path $PSScriptRoot -Parent
Push-Location -LiteralPath $kit
try {
    foreach ($package in 'Autonomy','LocalLlm') {
        if (!(Test-Path -LiteralPath "artifacts/packages/CianJS.Npc.$package.0.5.0.nupkg")) {
            dotnet pack "src/Npc.$package" -c Release -warnaserror -v:q
            if ($LASTEXITCODE) { throw "Cannot pack Npc.$package" }
        }
    }
    dotnet build samples/Dialogue -c Release -warnaserror -v:q --disable-build-servers -m:1
    if ($LASTEXITCODE) { throw 'Cannot build the dialogue sample' }
    $sample = "$kit/samples/Dialogue/bin/Release/net11.0/Dialogue.dll"
    $flags = @()
    if ($Free) {
        Write-Warning 'Experimental free text, never used for game state.'
        $flags += '--free'
    }
    if ($Offline) {
        dotnet $sample --offline @flags
        if ($LASTEXITCODE) { throw 'Offline sample failed' }
    } else {
        & "$PSScriptRoot/Start-LocalModel.ps1" -Directory $Directory -Port 0 -Threads $Threads -Run {
            param($apiPort)
            dotnet $sample $apiPort @flags
            if ($LASTEXITCODE) { throw 'Local sample failed' }
        }
    }
} finally {
    Pop-Location
}
