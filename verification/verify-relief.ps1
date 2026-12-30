# PowerShell 7, Windows x64. Offline check of tools/Start-AdaptiveModel.ps1 with and without -ReliefOnly.
# Copies the launcher next to fake scripts in a new artifacts folder and removes that folder at the end.
# No model, server, network request or affinity change. It cannot show Ctrl+C, real placement or frame times.
$ErrorActionPreference = 'Stop'
$kit = Split-Path $PSScriptRoot -Parent
$sandbox = "$kit/artifacts/relief-check-$([Guid]::NewGuid().ToString('N'))"
$fakeLauncher = "$sandbox/tools/Start-AdaptiveModel.ps1"
$fakeGate = "$sandbox/verification/verify-frame-budget.ps1"
$threads = [Math]::Min(6, [Environment]::ProcessorCount)

# The fake server script keeps the real parameters, so a wrong name or value still fails to bind.
$tokens = $errors = $null
$realServer = (Resolve-Path -LiteralPath "$kit/tools/Start-LocalModel.ps1").ProviderPath
$ast = [Management.Automation.Language.Parser]::ParseFile($realServer, [ref]$tokens, [ref]$errors)
if ($errors.Count) { throw "Start-LocalModel.ps1 has parse errors: $($errors[0].Message)" }
# Run the real warm-up against the stub endpoint. CPU preparation now belongs to the common launcher.
$initializer = $ast.Find({ param($node) $node -is [Management.Automation.Language.FunctionDefinitionAst] -and
    $node.Name -eq 'Initialize-ModelPrompt' }, $false)
if (!$initializer) { throw 'Missing server warm-up.' }
$fakeServer = $ast.ParamBlock.Extent.Text + "`n" + $initializer.Extent.Text + @'

$ErrorActionPreference = 'Stop'
$bound = $PSBoundParameters
$fake.Launches.Add((@($bound.Keys | Where-Object { $_ -ne 'Run' } | Sort-Object | ForEach-Object { "$_=$($bound[$_])" }) -join ' '))
$number = $fake.Launches.Count
$server = [pscustomobject]@{ Number=$number; HasExited=$false; ProcessorAffinity=[IntPtr]::Zero }
$server | Add-Member -MemberType ScriptMethod -Name Refresh -Value { }
$fake.Workers.Add($server)
$fake.Steps.Add("start$number")
try {
    if ($fake.FailStart -eq $number) { throw 'fake startup failure' }
    $null = Initialize-ModelPrompt "http://127.0.0.1:$(9000 + $number)" ($GpuLayers -ne '0') $Conversation.IsPresent $server
    if ($fake.ExitWhenReady -and $number -eq $fake.ExitAfter) { $fake.Workers[$fake.ExitWhenReady - 1].HasExited = $true }
    & $Run (9000 + $number) $server
} finally {
    $server.HasExited = $true
    $fake.Steps.Add("stop$number")
}
'@
$fakeRender = @'
param($Port, $ReliefPort)
$fake.Steps.Add("render port=$Port relief=$ReliefPort")
throw 'fake render stop'
'@

# These functions hide the cmdlets from the launcher while a case runs.
function Invoke-RestMethod {
    $fake.Probes.Add("$($args[0])")
    [pscustomobject]@{ tokens_predicted = $fake.Tokens }
}
function Start-Sleep {
    if (!$fake.ExitWhileWaiting -or $fake.Workers[$fake.ExitWhileWaiting - 1].HasExited) { throw 'fake wait never ended' }
    $fake.Workers[$fake.ExitWhileWaiting - 1].HasExited = $true
}
# Decoys. -ReliefOnly must never read a caller's variables as its fast worker.
$gpuApi = 1
$gpuWorker = [pscustomobject]@{ HasExited = $true }

$session = {
    $fake.Steps.Add('run')
    $fake.Callback = @($args | ForEach-Object { $_ -is [int] ? $_ : "worker$($_.Number)" }) -join ' '
    if ($fake.FailRun) { throw 'fake session failure' }
    'session output'
}
$script:cases = 0
$failures = [Collections.Generic.List[string]]::new()
function Check([string]$Name, $Expected, $Actual) {
    $script:cases++
    if ("$Actual" -cne "$Expected") { $failures.Add("${Name}: expected '$Expected', got '$Actual'") }
}
# Runs a script once and returns everything the fakes saw.
function Invoke-Case([string]$File, [hashtable]$Options, [hashtable]$Setup = @{}) {
    $fake = @{
        Launches=[Collections.Generic.List[string]]::new(); Workers=[Collections.Generic.List[object]]::new()
        Steps=[Collections.Generic.List[string]]::new(); Probes=[Collections.Generic.List[string]]::new()
        Output=[Collections.Generic.List[string]]::new(); Callback=''; Error=''; Tokens=2
        FailStart=0; FailRun=$false; ExitWhenReady=0; ExitAfter=0; ExitWhileWaiting=0
    }
    foreach ($key in $Setup.Keys) { $fake[$key] = $Setup[$key] }
    try { & $File @Options 6>&1 | ForEach-Object { $fake.Output.Add("$_") } } catch { $fake.Error = "$_" }
    $fake
}
function Get-Placements($Case) { @($Case.Output -like 'Relief CPU placement=*').Count }

$fast = "Conversation=True Directory= GpuLayers=all Port=18083 Threads=2"
$relief = "Conversation=True Directory= GpuLayers=8 NoOpOffload=True NoPoll=True Port=18084 PreferGame=True Threads=$threads"
try {
    foreach ($folder in 'tools','verification','built') { $null = New-Item -ItemType Directory -Path "$sandbox/$folder" }
    Copy-Item -LiteralPath "$kit/tools/Start-AdaptiveModel.ps1" -Destination $fakeLauncher
    Copy-Item -LiteralPath "$PSScriptRoot/verify-frame-budget.ps1" -Destination $fakeGate
    Set-Content -LiteralPath "$sandbox/tools/Start-LocalModel.ps1" -Value $fakeServer
    Set-Content -LiteralPath "$sandbox/verification/measure-render.ps1" -Value $fakeRender
    Set-Content -LiteralPath "$sandbox/built/build.sha256" -Value 'fake'

    # One worker or two, with the same relief launch. The fake affinity mask of 0 always ends in OS scheduling.
    $one = Invoke-Case $fakeLauncher @{ ReliefOnly=$true; Run=$session }
    Check 'one: error' '' $one.Error
    Check 'one: launches' $relief ($one.Launches -join ' | ')
    Check 'one: callback' '9001 worker1' $one.Callback
    Check 'one: GPU warm-up' 'http://127.0.0.1:9001/completion' $one.Probes
    Check 'one: steps' 'start1 run stop1' $one.Steps
    Check 'one: placement attempts' 1 (Get-Placements $one)
    Check 'one: mask' 0 $one.Workers[0].ProcessorAffinity
    Check 'one: ready line' $true ($one.Output -contains 'Relief dialogue ready. relief=127.0.0.1:9001')
    Check 'one: callback output' $true ($one.Output -contains 'session output')
    Check 'one: no fast or adaptive line' 0 @($one.Output -match 'fast|adaptive').Count
    foreach ($options in @{ Run=$session }, @{ Run=$session; ReliefOnly=$false; GpuPort=18083; GpuThreads=2 }) {
        $two = Invoke-Case $fakeLauncher $options
        Check 'two: error' '' $two.Error
        Check 'two: launches' "$fast | $relief" ($two.Launches -join ' | ')
        Check 'two: callback' '9001 9002 worker1 worker2' $two.Callback
        Check 'two: steps' 'start1 start2 run stop2 stop1' $two.Steps
        Check 'two: one warm-up per server' 'http://127.0.0.1:9001/completion http://127.0.0.1:9002/completion' ($two.Probes -join ' ')
        Check 'two: placement attempts' 1 (Get-Placements $two)
        Check 'two: ready line' $true ($two.Output -contains 'Adaptive dialogue ready. fast=127.0.0.1:9001 relief=127.0.0.1:9002')
    }

    # Arguments. An explicit layer or thread count turns placement off, even when it equals the default.
    $case = Invoke-Case $fakeLauncher @{ ReliefOnly=$true; ReliefPort=18083; Directory='models'; Run=$session }
    Check 'fast default port is free' $relief.Replace('Port=18084', 'Port=18083').Replace('Directory=', 'Directory=models') ($case.Launches -join ' | ')
    $case = Invoke-Case $fakeLauncher @{ ReliefOnly=$true; ReliefLayers='8'; Run=$session }
    Check 'explicit layers' "$relief 0" "$($case.Launches -join ' | ') $(Get-Placements $case)"
    $case = Invoke-Case $fakeLauncher @{ ReliefOnly=$true; ReliefThreads=4; Run=$session }
    Check 'explicit threads' "$($relief -replace 'Threads=\d+', 'Threads=4') 0" "$($case.Launches -join ' | ') $(Get-Placements $case)"
    $cpu = @{ ReliefOnly=$true; ReliefLayers='0'; Run=$session }
    $case = Invoke-Case $fakeLauncher $cpu
    Check 'CPU only: launches' $relief.Replace('GpuLayers=8 NoOpOffload=True', 'GpuLayers=0 NoOpOffload=False') ($case.Launches -join ' | ')
    Check 'CPU only: warm-up' 'http://127.0.0.1:9001/completion' $case.Probes
    Check 'CPU only: steps' 'start1 run stop1' $case.Steps
    foreach ($unused in @{ GpuPort=0 }, @{ GpuPort=18083 }, @{ GpuThreads=2 }) {
        $case = Invoke-Case $fakeLauncher (@{ ReliefOnly=$true; Run=$session } + $unused)
        Check "refuses $($unused.Keys)" '-GpuPort and -GpuThreads do not apply to -ReliefOnly. 0' "$($case.Error) $($case.Launches.Count)"
    }
    $case = Invoke-Case $fakeLauncher @{ GpuPort=5; ReliefPort=5; Run=$session }
    Check 'two: equal ports' 'GpuPort and ReliefPort must differ. 0' "$($case.Error) $($case.Launches.Count)"

    # Every failure keeps its message, stops what was started and never starts a replacement.
    $alone = @{ ReliefOnly=$true; Run=$session }
    $both = @{ Run=$session }
    $faults = @(
        @('one: startup', $alone, @{ FailStart=1 }, 'fake startup failure', 'start1 stop1'),
        @('one: early exit', $alone, @{ ExitWhenReady=1; ExitAfter=1 }, 'Relief worker exited during startup.', 'start1 stop1'),
        @('one: CPU warm-up', $cpu, @{ Tokens=1 }, 'CPU warm-up failed.', 'start1 stop1'),
        @('one: GPU warm-up', $alone, @{ Tokens=1 }, 'GPU warm-up failed.', 'start1 stop1'),
        @('one: session', $alone, @{ FailRun=$true }, 'fake session failure', 'start1 run stop1'),
        @('one: exit while waiting', @{ ReliefOnly=$true }, @{ ExitWhileWaiting=1 }, 'Relief worker exited.', 'start1 stop1'),
        @('two: fast startup', $both, @{ FailStart=1 }, 'fake startup failure', 'start1 stop1'),
        @('two: relief startup', $both, @{ FailStart=2 }, 'fake startup failure', 'start1 start2 stop2 stop1'),
        @('two: fast early exit', $both, @{ ExitWhenReady=1; ExitAfter=2 }, 'Fast worker exited during startup.', 'start1 start2 stop2 stop1'),
        @('two: relief early exit', $both, @{ ExitWhenReady=2; ExitAfter=2 }, 'Relief worker exited during startup.', 'start1 start2 stop2 stop1'),
        @('two: session', $both, @{ FailRun=$true }, 'fake session failure', 'start1 start2 run stop2 stop1'),
        @('two: fast exit while waiting', @{}, @{ ExitWhileWaiting=1 }, 'Fast worker exited. Stopping both.', 'start1 start2 stop2 stop1'),
        @('two: relief exit while waiting', @{}, @{ ExitWhileWaiting=2 }, 'Relief worker exited. Stopping both.', 'start1 start2 stop2 stop1')
    )
    foreach ($fault in $faults) {
        $case = Invoke-Case $fakeLauncher $fault[1] $fault[2]
        Check "$($fault[0]): error" $fault[3] $case.Error
        Check "$($fault[0]): steps" $fault[4] $case.Steps
    }

    # The frame gate must reach the fake render with the right ports. The fake stops there, so nothing is measured.
    $free = { param($Launch) $Launch -replace 'Port=\d+', 'Port=0' }
    $gates = @(
        @('Gpu', (& $free $fast.Replace('Directory= ', '')),'start1 render port=9001 relief= stop1'),
        @('Relief', (& $free $relief), 'start1 render port=9001 relief= stop1'),
        @('Adaptive', (& $free "$fast | $relief"), 'start1 start2 render port=9001 relief=9002 stop2 stop1')
    )
    foreach ($row in $gates) {
        $case = Invoke-Case $fakeGate @{ Built="$sandbox/built"; Mode=$row[0]; Out='six-offline' }
        $json = $case.Output -join "`n"
        Check "gate $($row[0]): launches" $row[1] ($case.Launches -join ' | ')
        Check "gate $($row[0]): steps" $row[2] $case.Steps
        Check "gate $($row[0]): report" $true ($json.Contains("`"mode`": `"$($row[0])`"") -and $json.Contains('"setupError": "fake render stop"'))
    }
} finally {
    if (Test-Path -LiteralPath $sandbox) { Remove-Item -LiteralPath $sandbox -Recurse -Force }
}

if ($failures.Count) { throw "RELIEF_FAIL $($failures.Count)/$cases`n$($failures -join "`n")" }
Write-Output "RELIEF_PASS cases=$cases"
