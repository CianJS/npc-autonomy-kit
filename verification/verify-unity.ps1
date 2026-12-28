param([Parameter(Mandatory)][string]$Unity)
$ErrorActionPreference = 'Stop'
$kit = Split-Path $PSScriptRoot -Parent
$pkg = Join-Path $kit 'artifacts/com.cianjs.npc-autonomy'
$test = Join-Path $kit ('artifacts/unity-' + [Guid]::NewGuid().ToString('N'))
$log = Join-Path $test 'unity.log'
$project = Join-Path $test 'Project'
$version = Split-Path (Split-Path (Split-Path $Unity -Parent) -Parent) -Leaf
foreach ($folder in 'Packages','Assets/Editor','ProjectSettings') {
    New-Item -ItemType Directory -Path (Join-Path $project $folder) | Out-Null
}
Set-Content -LiteralPath "$project/ProjectSettings/ProjectVersion.txt" -Encoding Ascii -Value "m_EditorVersion: $version"
Set-Content -LiteralPath "$project/Packages/manifest.json" -Encoding Ascii -Value '{"dependencies":{"com.unity.nuget.newtonsoft-json":"3.2.1"}}'
Copy-Item -LiteralPath $pkg -Destination "$project/Packages" -Recurse
Copy-Item -LiteralPath "$PSScriptRoot/EngineProbe.cs" -Destination "$project/Assets/Editor"
Copy-Item -LiteralPath "$PSScriptRoot/PortSave.cs","$PSScriptRoot/PortScenarios.cs","$PSScriptRoot/PartnerScenarios.cs","$PSScriptRoot/StrategyScenarios.cs" -Destination "$project/Assets/Editor"
foreach ($port in Get-ChildItem -LiteralPath "$kit/samples/Ports" -Directory) {
    Copy-Item -LiteralPath "$($port.FullName)/Program.cs" -Destination "$project/Assets/Editor/$($port.Name)Port.cs"
}
@'
public static class NpcPortCheck
{
    public static void Run()
    {
        var timings = EngineProbe.Run();
        UnityEngine.Debug.Log("UNITY_PORT_PASS " + timings + " " + typeof(Npc.Decision.Decider).Assembly.Location);
    }
}
'@ | Set-Content -LiteralPath "$project/Assets/Editor/NpcPortCheck.cs" -Encoding Ascii
$proc = Start-Process -FilePath $Unity -WindowStyle Hidden -Wait -PassThru -ArgumentList @(
    '-batchmode','-nographics','-quit','-projectPath', ('"' + $project + '"'),
    '-executeMethod','NpcPortCheck.Run','-logFile', ('"' + $log + '"'))
if ($proc.ExitCode -ne 0 -or !(Select-String -LiteralPath $log -Pattern '^UNITY_PORT_PASS .* Rhythm ' -Quiet)) {
    Get-Content -LiteralPath $log -Tail 35
    throw "Unity failed ($($proc.ExitCode)): $log"
}
$dll = 'Npc.Autonomy.dll'
if ((Get-FileHash "$pkg/$dll").Hash -ne (Get-FileHash "$project/Packages/com.cianjs.npc-autonomy/$dll").Hash) {
    throw 'Imported package was modified'
}
(Select-String -LiteralPath $log -Pattern '^UNITY_PORT_PASS ').Line
Write-Output "Editor $version, log $log"
