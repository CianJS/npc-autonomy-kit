#requires -Version 7.0
param(
    [string]$OutputDirectory = 'artifacts/UnityPlay',
    [string]$Editor = "$env:ProgramFiles/Unity/Hub/Editor/6000.7.0f1/Editor/Unity.exe"
)
$ErrorActionPreference = 'Stop'
$kit = [IO.Path]::GetFullPath("$PSScriptRoot/../..")
$dest = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
if (!$IsWindows -or !(Test-Path -LiteralPath $Editor -PathType Leaf)) {
    throw 'Use a Windows Unity 6 editor with the Win64 build target. Set -Editor to Unity.exe.'
}
if ((Test-Path -LiteralPath $dest) -and (Get-ChildItem -LiteralPath $dest -Force)) {
    throw 'Choose a new or empty -OutputDirectory.'
}
$project = "$dest/Game"
$assets = "$project/Assets"
$packages = "$project/Packages"
$null = New-Item -ItemType Directory -Path "$project/ProjectSettings", $packages
Push-Location -LiteralPath $kit
try {
    & "$kit/tools/Pack-EngineAdapters.ps1" -Engine Unity -OutputDirectory "$dest/Engine"
    $bundle = @(Get-ChildItem -LiteralPath "$dest/Engine" -File -Filter '*.tgz')
    if ($bundle.Count -ne 1) { throw 'One Unity kit package is required.' }
    Copy-Item -LiteralPath $bundle[0].FullName -Destination "$packages/kit.tgz"
    dotnet build src/Npc.LocalLlm -c Release -warnaserror
    if ($LASTEXITCODE) { throw 'Could not build the optional dialogue client.' }
    Copy-Item -LiteralPath "$kit/artifacts/com.cianjs.npc-local-llm" -Destination $packages -Recurse
    Copy-Item -LiteralPath "$PSScriptRoot/ProjectVersion.txt" -Destination "$project/ProjectSettings"
    Copy-Item -LiteralPath "$PSScriptRoot/manifest.json" -Destination $packages
    Copy-Item -LiteralPath "$PSScriptRoot/Assets" -Destination $project -Recurse
    Copy-Item -LiteralPath "$kit/docs/gameplay/DialogueTiming.cs" -Destination $assets
    Copy-Item -LiteralPath "$kit/docs/gameplay/inputs.json" -Destination "$assets/Resources/Dialogue.json"
    # The RTS uses its own pilot. The engine adapter's logistics scenario stays separate.
    $profiles = @(Get-Content -LiteralPath "$kit/verification/EngineAdapters/Games.txt" -Encoding utf8 |
        Where-Object { $_.Trim() } | ForEach-Object {
            $profile = ($_ -split "\t", 5)[4] | ConvertFrom-Json
            if ($profile.Game -eq 'Strategy') {
                Get-Content -LiteralPath "$PSScriptRoot/Inputs/commander.json" -Raw -Encoding utf8 | ConvertFrom-Json
            } else { $profile }
        })
    ConvertTo-Json -InputObject $profiles -Depth 15 | Set-Content -LiteralPath "$assets/Resources/Profiles.json" -Encoding utf8NoBOM
    $log = "$dest/build.log"
    $process = Start-Process -FilePath $Editor -WindowStyle Hidden -PassThru -Wait -ArgumentList @(
        '-batchmode', '-nographics', '-quit', '-projectPath', ('"' + $project + '"'),
        '-buildTarget', 'Win64', '-executeMethod', 'Make.Run', '-logFile', ('"' + $log + '"')
    )
    if ($process.ExitCode -ne 0 -or !(Test-Path -LiteralPath "$dest/Player/Lantern.exe") -or
        !(Select-String -LiteralPath $log -Pattern '^BUILD_OK ' -Quiet)) {
        throw "Check the Unity build log at $log"
    }
    Write-Host "Player ready in $dest/Player"
} finally {
    Pop-Location
}
