# PowerShell 7, Windows x64. Build once with -Unity, then pass the printed folder to -Built for each run.
# -Port 0 renders without a model. Otherwise start tools/Start-LocalModel.ps1 -Conversation first and pass its port.
# -PacedWorker needs no port: the player starts that worker itself and stops it at the end.
[CmdletBinding()]
param(
    [Parameter(Mandatory, ParameterSetName='Build')][string]$Unity,
    [Parameter(Mandatory, ParameterSetName='Run')][string]$Built,
    [Parameter(ParameterSetName='Run')][ValidateRange(0,65535)][int]$Port = 0,
    [Parameter(ParameterSetName='Run')][ValidateScript({ $_ % 16 -eq 0 })][ValidateRange(640,7680)][int]$Width = 1920,
    [Parameter(ParameterSetName='Run')][ValidateRange(1,256)][int]$Passes = 1,
    [Parameter(ParameterSetName='Run')][ValidateRange(60,100000)][int]$Frames = 900,
    [Parameter(ParameterSetName='Run')][ValidateRange(60,10000)][int]$Warmup = 120,
    # 48 is the endurance run: six cycles through the 8 scenes, only with -Frames 7200 -Warmup 120 -SpeechEvery 150.
    [Parameter(ParameterSetName='Run')][ValidateScript({ $_ -in 1..8 -or $_ -eq 48 }, ErrorMessage='Use -Turns 1 to 8, or 48.')][int]$Turns = 8,
    [Parameter(ParameterSetName='Run')][ValidateRange(10,10000)][int]$SpeechEvery = 90,
    [Parameter(ParameterSetName='Run')][switch]$WarmUpSpeech, # Awaits NpcAgent.WarmUpSpeechAsync() once before the warm-up frames.
    [Parameter(ParameterSetName='Run')][switch]$SingleSentence, # Limits each reply to one complete sentence. Needs a model.
    [Parameter(ParameterSetName='Run')][ValidateRange(0,65535)][int]$ReliefPort = 0, # Second server. Routes each speech by measured load; -Port is the GPU server.
    [Parameter(ParameterSetName='Run')][switch]$LoadStep, # 1 pass in warm-up, -Passes from 20% to 70% of -Frames, then 1 pass again.
    [Parameter(ParameterSetName='Run')][switch]$Pipeline, # Separate benchmark: two frames in flight instead of one. Never pool it with default runs.
    [Parameter(ParameterSetName='Run')][switch]$Buffered, # Separate benchmark: three frames in flight, plus when each finished frame could be shown. Adds latency.
    # Separate benchmark: one explicit MSAA resolve after the last pass of each frame. Never pool it with default runs.
    # Only valid for hosts where nothing reads the picture between passes.
    [Parameter(ParameterSetName='Run')][switch]$ResolveOnce,
    # Separate benchmark: a Windows high resolution timer starts the frames at 60 Hz instead of Unity's cap. Never pool it with default runs.
    # Needs Windows 10 version 1803 or later and fails without it.
    [Parameter(ParameterSetName='Run')][switch]$PreciseClock,
    # Absolute path of a trusted x64 Npc.PacedWorker.exe. Replaces the server ports.
    [Parameter(ParameterSetName='Run')]
    [ValidateScript({ [IO.Path]::IsPathFullyQualified($_) -and [IO.Path]::GetFileName($_) -eq 'Npc.PacedWorker.exe' -and
        (Test-Path -LiteralPath $_ -PathType Leaf) }, ErrorMessage='Use the absolute path of an existing Npc.PacedWorker.exe.')]
    [string]$PacedWorker,
    [Parameter(ParameterSetName='Run')][ValidateRange(0,33)][int]$PacedGpuLayers = 33,
    [Parameter(ParameterSetName='Run')][ValidateRange(1,64)][int]$PacedThreads = 2,
    [Parameter(ParameterSetName='Run')][ValidateRange(0,64)][int]$PacedCpuThreads = 0, # Above 0: also starts a CPU-only worker with that many threads and routes each speech by load.
    [Parameter(ParameterSetName='Run')][switch]$NoPacing, # Same worker, but frame times and load are never reported to it.
    # Its own server, already running. Asks once for a blocked goal at -StrategyFrame. Without it no strategy code runs in the player.
    [Parameter(ParameterSetName='Run')][ValidateRange(0,65535)][int]$StrategyPort = 0,
    [Parameter(ParameterSetName='Run')][ValidateSet('always','guarded','adaptive')][string]$StrategyMode = 'guarded', # guarded waits until StrategyBudget sees headroom.
    [Parameter(ParameterSetName='Run')][ValidateRange(0,100000)][int]$StrategyFrame = 450,
    [Parameter(ParameterSetName='Run')][switch]$WarmUpStrategy,
    [Parameter(ParameterSetName='Run')][ValidateRange(10,3600)][int]$TimeoutSeconds = 300
)
$ErrorActionPreference = 'Stop'
$kit = Split-Path $PSScriptRoot -Parent
$packages = @{'Npc.Autonomy'='com.cianjs.npc-autonomy'; 'Npc.LocalLlm'='com.cianjs.npc-local-llm'}
$sources = 'BuildRender.cs','Cafe.cs','RenderProbe.cs','StrategyProbe.cs'

# Every built file plus the probe sources and package DLLs it came from.
function Get-Stamp([string]$build) {
    foreach ($file in Get-ChildItem -LiteralPath $build -Recurse -File | Sort-Object FullName) {
        "$((Get-FileHash -LiteralPath $file.FullName).Hash) build/$([IO.Path]::GetRelativePath($build, $file.FullName))"
    }
    foreach ($name in $sources) { "$((Get-FileHash -LiteralPath "$PSScriptRoot/UnityRender/$name").Hash) source/$name" }
    foreach ($dll in $packages.Keys | Sort-Object) {
        "$((Get-FileHash -LiteralPath "$kit/artifacts/$($packages[$dll])/$dll.dll").Hash) package/$dll.dll"
    }
}

# Runs one hidden process and never leaves it behind.
function Invoke-Hidden([string]$file, [string]$folder, [string[]]$flags, [int]$seconds) {
    $process = Start-Process -FilePath $file -WorkingDirectory $folder -WindowStyle Hidden -PassThru -ArgumentList $flags
    try {
        $null = $process.Handle # Keeps ExitCode readable after exit.
        if (!$process.WaitForExit($seconds * 1000)) { throw "$file did not exit within $seconds seconds" }
        $process.ExitCode
    } finally {
        if (!$process.HasExited) { $process.Kill($true); $process.WaitForExit() }
        $process.Dispose()
    }
}

if ($PSCmdlet.ParameterSetName -eq 'Build') {
    $Unity = (Resolve-Path -LiteralPath $Unity).ProviderPath
    $work = Join-Path ([IO.Path]::GetTempPath()) ('npc-render-build-' + [Guid]::NewGuid().ToString('N'))
    $project = "$work/Project"
    $build = "$work/Build"
    $buildlog = "$work/build.log"
    $version = Split-Path (Split-Path (Split-Path $Unity -Parent) -Parent) -Leaf
    Write-Output "Unity $version, logs $work"
    foreach ($folder in 'Project/Packages','Project/Assets/Editor','Project/ProjectSettings','Build') {
        $null = New-Item -ItemType Directory -Path "$work/$folder"
    }
    Set-Content -LiteralPath "$project/ProjectSettings/ProjectVersion.txt" -Encoding Ascii -Value "m_EditorVersion: $version"
    Set-Content -LiteralPath "$project/Packages/manifest.json" -Encoding Ascii -Value (@{dependencies=@{
        'com.unity.modules.physics'='1.0.0'; 'com.unity.modules.imageconversion'='1.0.0'; 'com.unity.modules.jsonserialize'='1.0.0'
    }} | ConvertTo-Json)
    foreach ($package in $packages.Values) {
        Copy-Item -LiteralPath "$kit/artifacts/$package" -Destination "$project/Packages" -Recurse
    }
    Copy-Item -LiteralPath "$PSScriptRoot/UnityRender/BuildRender.cs" -Destination "$project/Assets/Editor"
    Copy-Item -LiteralPath "$PSScriptRoot/UnityRender/Cafe.cs","$PSScriptRoot/UnityRender/RenderProbe.cs","$PSScriptRoot/UnityRender/StrategyProbe.cs" -Destination "$project/Assets"

    $code = Invoke-Hidden $Unity $work @('-batchmode','-nographics','-quit','-projectPath',('"' + $project + '"'),
        '-buildTarget','Win64','-executeMethod','BuildRender.Run','-logFile',('"' + $buildlog + '"')) 1800
    if ($code -ne 0 -or !(Select-String -LiteralPath $buildlog -SimpleMatch 'RENDER_BUILD Succeeded' -Quiet)) {
        Select-String -LiteralPath $buildlog -Pattern 'error CS[0-9]+|Shader error|UnityException|BuildFailed|^Error:' | Select-Object -First 12
        throw "Render player build failed. See $buildlog"
    }
    foreach ($dll in $packages.Keys) {
        $hash = (Get-FileHash -LiteralPath "$kit/artifacts/$($packages[$dll])/$dll.dll").Hash
        if ($hash -ne (Get-FileHash -LiteralPath "$build/NpcRenderCheck_Data/Managed/$dll.dll").Hash) { throw "Player DLL changed: $dll" }
        Write-Output "$dll $hash"
    }
    Set-Content -LiteralPath "$work/build.sha256" -Value (Get-Stamp $build)
    Write-Output "Built. Next: ./verification/measure-render.ps1 -Built '$work'"
    return
}

if ($SingleSentence -and !$Port) { throw 'Use -SingleSentence with a model -Port.' }
if ($PSBoundParameters.ContainsKey('ReliefPort') -and (!$ReliefPort -or !$Port -or $ReliefPort -eq $Port)) {
    throw 'Use -ReliefPort with a model -Port. Both must be nonzero and different.'
}
if ($ReliefPort -and $SingleSentence) { throw 'Use either -ReliefPort or -SingleSentence.' }
if ($LoadStep -and $Passes -lt 2) { throw 'Use -LoadStep with -Passes 2 or more.' }
if ($Pipeline -and $Buffered) { throw 'Use either -Pipeline or -Buffered.' }
$inFlight = $Buffered ? 3 : $Pipeline ? 2 : 1
if ($PacedWorker -and $Port) { throw 'Use either -PacedWorker or a model -Port.' }
if (!$PacedWorker -and ($NoPacing -or $PSBoundParameters.ContainsKey('PacedGpuLayers') -or $PSBoundParameters.ContainsKey('PacedThreads'))) {
    throw 'Use -PacedGpuLayers, -PacedThreads and -NoPacing with -PacedWorker.'
}
if ($PacedCpuThreads -and (!$PacedWorker -or !$PacedGpuLayers -or $NoPacing -or $SingleSentence -or $ReliefPort)) {
    throw 'Use -PacedCpuThreads with -PacedWorker and -PacedGpuLayers 1 or more, without -NoPacing, -SingleSentence or any port.'
}
if ($Turns -eq 48 -and ($Frames -ne 7200 -or $Warmup -ne 120 -or $SpeechEvery -ne 150)) {
    throw 'Use -Turns 48 with -Frames 7200 -Warmup 120 -SpeechEvery 150.'
}
if (($Port -or $PacedWorker) -and 10 +($Turns - 1) * $SpeechEvery -ge $Frames) { throw 'The last speech turn starts after the measured frames. Raise -Frames.' }
if ($StrategyPort -and $StrategyPort -in $Port,$ReliefPort) { throw 'Use a -StrategyPort of its own.' }
if ($StrategyPort -and $StrategyFrame -ge $Frames) { throw 'Use a -StrategyFrame below -Frames.' }
if (!$StrategyPort -and ($WarmUpStrategy -or $PSBoundParameters.ContainsKey('StrategyMode') -or $PSBoundParameters.ContainsKey('StrategyFrame'))) {
    throw 'Use -StrategyMode, -StrategyFrame and -WarmUpStrategy with a -StrategyPort.'
}
$Built = (Resolve-Path -LiteralPath $Built).ProviderPath
$build = Join-Path $Built 'Build'
if ((Get-Stamp $build) -join "`n" -cne ((Get-Content -LiteralPath "$Built/build.sha256") -join "`n")) {
    throw 'The build, probe sources or package DLLs changed. Build again with -Unity.'
}
$results = Join-Path ([IO.Path]::GetTempPath()) ('npc-render-run-' + [Guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $results
$log = "$results/player.log"
Write-Output "Results $results"
$pacedFlags = @(if ($PacedWorker) {
    '-pacedWorker',('"' + [IO.Path]::GetFullPath($PacedWorker) + '"'),'-pacedGpuLayers',$PacedGpuLayers,
    '-pacedThreads',$PacedThreads,'-pacedCpuThreads',$PacedCpuThreads,'-noPacing',([int]$NoPacing.IsPresent)
})
$strategyFlags = @(if ($StrategyPort) { '-strategyPort',$StrategyPort,'-strategyMode',$StrategyMode,'-strategyFrame',$StrategyFrame })
if ($WarmUpStrategy) { $strategyFlags += '-warmUpStrategy' }
# No -nographics here: batch mode shows no window but still creates the D3D11 device.
$code = Invoke-Hidden "$build/NpcRenderCheck.exe" $build (@('-batchmode','-force-d3d11','-logFile',('"' + $log + '"'),
    '-renderResults',('"' + $results + '"'),'-renderWidth',$Width,'-renderPasses',$Passes,'-renderFrames',$Frames,
    '-renderWarmup',$Warmup,'-modelPort',$Port,'-speechTurns',$Turns,'-speechEvery',$SpeechEvery,
    '-warmUpSpeech',([int]$WarmUpSpeech.IsPresent),'-singleSentence',([int]$SingleSentence.IsPresent),
    '-reliefPort',$ReliefPort,'-loadStep',([int]$LoadStep.IsPresent),'-renderPipeline',([int]$Pipeline.IsPresent),
    '-renderBuffered',([int]$Buffered.IsPresent),'-renderResolveOnce',([int]$ResolveOnce.IsPresent),
    '-preciseClock',([int]$PreciseClock.IsPresent)) + $pacedFlags + $strategyFlags) $TimeoutSeconds
$messages = @(Select-String -LiteralPath $log -Pattern '^RENDER_' | ForEach-Object { $_.Line })
$messages
if ($code -ne 0 -or @($messages -match '^RENDER_PASS ').Count -ne 1 -or $messages -match '^RENDER_ERROR') {
    throw "Render run failed with exit code $code. See $log"
}

$summary = Get-Content -LiteralPath "$results/summary.json" -Raw | ConvertFrom-Json
$rows = @(Import-Csv -LiteralPath "$results/frames.csv")
$expected = ($Port -or $PacedWorker) ? $Turns : 0
$dual = $PacedCpuThreads -gt 0
$pacedMode = !$PacedWorker ? 'off' : $NoPacing ? 'no-pacing' : $dual ? 'dual' : 'paced'
$wallMs = ([double[]]$rows.wall_ms | Measure-Object -Sum).Sum
$pending = @($rows | Where-Object model_pending -eq '1').Count
$stepUp = $LoadStep ? [int][Math]::Floor($Frames * 20 / 100) : -1
$stepDown = $LoadStep ? [int][Math]::Floor($Frames * 70 / 100) : -1
$wrongPasses = @($rows | Where-Object {
    $high = !$LoadStep -or ([int]$_.frame -ge $stepUp -and [int]$_.frame -lt $stepDown)
    [int]$_.passes -ne ($high ? $Passes : 1)
}).Count
# The clock starts no frame earlier than 1/60 s after the previous actual start, not even after a slow one.
$shortFrames = $PreciseClock ? @($rows | Where-Object { [double]$_.wall_ms -lt 16.666 }).Count : 0
# Each adaptive speech needs its own decision from a valid load sample under one second old.
$wrongDecisions = @($summary.turns | Where-Object {
    ($ReliefPort -or $dual) -and ($_.decisionNumber -ne $_.index + 1 -or $_.route -notin 'Gpu','Relief' -or
        $_.cpuLoad -lt 0 -or $_.cpuLoad -gt 1 -or $_.gpuLoad -lt 0 -or $_.gpuLoad -gt 1 -or
        $_.sampleAgeMs -lt 0 -or $_.sampleAgeMs -ge 1000)
}).Count
if ($summary.reliefPort -ne $ReliefPort -or $summary.adaptiveProblem -or $wrongDecisions -or
    $summary.loadStep -ne $LoadStep.IsPresent -or $summary.stepUpFrame -ne $stepUp -or $summary.stepDownFrame -ne $stepDown -or
    $wrongPasses -or $summary.framesInFlight -ne $inFlight -or
    $summary.preciseClock -ne $PreciseClock.IsPresent -or $summary.targetFps -ne 60 -or
    $summary.unityTargetFps -ne ($PreciseClock ? -1 : 60) -or $shortFrames -or
    $summary.resolveOnce -ne $ResolveOnce.IsPresent -or $summary.explicitResolves -ne ($ResolveOnce ? $Warmup + $Frames : 0) -or
    $summary.retainedOutputs -ne ($Buffered -and $ResolveOnce ? 3 : 0) -or
    $summary.width -ne $Width -or $summary.passes -ne $Passes -or $summary.port -ne $Port -or
    $summary.warmUpSpeech -ne $WarmUpSpeech.IsPresent -or ($summary.warmUpSpeechMs -gt 0) -ne $WarmUpSpeech.IsPresent -or
    $summary.singleSentence -ne $SingleSentence.IsPresent -or
    $summary.msaa -ne 4 -or $summary.height -ne $Width * 9 / 16 -or $summary.pacing.mode -cne $pacedMode -or
    $summary.reliefPacing.mode -cne ($dual ? 'dual' : 'off') -or
    # The rows are rounded to 0.0001 ms.
    $summary.drainMs -lt 0 -or [Math]::Abs($wallMs + $summary.drainMs - $summary.totalMs) -gt 0.001 + 0.0001 * $Frames -or
    $summary.all.frames -ne $Frames -or $rows.Count -ne $Frames -or
    $summary.turnsGenerated -ne $expected -or @($summary.turns).Count -ne $expected -or
    $summary.whileModelPending.frames -ne $pending -or ($expected -gt 0) -ne ($pending -gt 0)) {
    throw "Inconsistent results in $results"
}
if ($PacedWorker) {
    $reported = $NoPacing ? 0 : $Frames
    # A single worker takes every speech. Of two, one may take none, so its own share is expected instead.
    $gpuTurns = $dual ? @($summary.turns | Where-Object route -eq 'Gpu').Count : $expected
    $workers = @(
        @{ Pacing=$summary.pacing; Layers=$PacedGpuLayers; Threads=$PacedThreads; Turns=$gpuTurns }
        if ($dual) { @{ Pacing=$summary.reliefPacing; Layers=0; Threads=$PacedCpuThreads; Turns=$expected - $gpuTurns } }
    )
    foreach ($worker in $workers) {
        $pacing = $worker.Pacing
        # Waits are not required: a run that stays fast has nothing to wait for. Without pacing there must be none.
        if ($pacing.gpuLayers -ne $worker.Layers -or $pacing.threads -ne $worker.Threads -or $pacing.startMs -le 0 -or
            $pacing.reportedFrames -ne $reported -or $pacing.loadFrames -gt $reported -or $pacing.loadSamples -gt $pacing.loadFrames -or
            @($pacing.levelFrames).Count -ne 4 -or ($pacing.levelFrames | Measure-Object -Sum).Sum -ne $Frames -or
            $pacing.completedRequests -lt $worker.Turns -or $pacing.totalTokens -lt $worker.Turns -or
            $pacing.totalSteps -lt [Math]::Min(1, $worker.Turns) -or
            $pacing.totalWaits -lt 0 -or $pacing.totalWaitMs -lt 0 -or
            ($NoPacing -and ($pacing.levelFrames[0] -ne $Frames -or $pacing.totalWaits -ne 0 -or $pacing.totalWaitMs -ne 0)) -or
            # Two workers: exactly one generation per speech on the chosen one, and a fresh load sample in every measured frame.
            ($dual -and ($pacing.completedRequests -ne $worker.Turns -or $pacing.loadFrames -ne $Frames)) -or
            @($summary.turns | Where-Object { [string]::IsNullOrWhiteSpace($_.text) }).Count) {
            throw "Inconsistent paced worker results in $results"
        }
    }
    if ($dual) {
        $loads = @(Import-Csv -LiteralPath "$results/loads.csv")
        $wrongLoads = @($loads | Where-Object {
            !([double]$_.cpu -ge 0 -and [double]$_.cpu -le 1 -and [double]$_.gpu -ge 0 -and [double]$_.gpu -le 1)
        }).Count
        if (!$loads.Count -or $wrongLoads -or $loads.Count -ne $summary.pacing.loadSamples) { throw "Inconsistent load samples in $results" }
    }
}
if ($Pipeline -or $Buffered) {
    $queue = Get-Content -LiteralPath "$results/pipeline.json" -Raw | ConvertFrom-Json
    # Rechecks the queue from the rows: completions in order, and frame i submitted only after frame i-2 (-Buffered: i-3) was seen complete.
    $wrongQueue = 0
    $wall = 0.0
    $submitted = [double[]]$rows.submit_ms
    $seen = [double[]]$rows.gpu_seen_ms
    for ($i = 0; $i -lt $rows.Count; $i++) {
        $wall += [double]$rows[$i].wall_ms
        if ($seen[$i] -lt $submitted[$i] -or ($i -ge 1 -and $seen[$i] -lt $seen[$i - 1]) -or
            ($i -ge $inFlight -and $submitted[$i] -lt $seen[$i - $inFlight])) { $wrongQueue++ }
    }
    # The rows are rounded to 0.0001 ms.
    if ($wrongQueue -or $queue.framesInFlight -ne $inFlight -or $queue.completedFrames -ne $Frames -or
        $queue.markerErrors -or $queue.lastMarkerError -or $queue.drainMs -lt 0 -or $seen[-1] -gt $queue.totalMs + 0.001 -or
        [Math]::Abs($wall + $queue.drainMs - $queue.totalMs) -gt 0.001 + 0.0001 * $Frames) {
        throw "Inconsistent pipeline results in $results"
    }
}
if ($Buffered) {
    $buffer = Get-Content -LiteralPath "$results/buffered.json" -Raw | ConvertFrom-Json
    # Rechecks every slot from the rows, then the closing slot: inside its own Update, before that Update's submit,
    # and only after the frame submitted three Updates earlier was seen complete. A late slot counts from the end of its wait.
    $ready = [double[]]@($rows.ready_ms; $buffer.closingReadyMs)
    $tolerance = 0.001 + 0.0001 * $Frames # The rows are rounded to 0.0001 ms.
    $lateSlots = @($rows | Where-Object ready_late -eq '1').Count + [int]$buffer.closingLate
    $wrongReady = 0
    $longest = 0.0
    $updateStart = 0.0
    for ($i = 0; $i -le $Frames; $i++) {
        $limit = $i -lt $Frames ? $submitted[$i] : $queue.totalMs + 0.001
        if ($ready[$i] -lt $updateStart - $tolerance -or $ready[$i] -gt $limit -or ($i -ge 1 -and $ready[$i] -le $ready[$i - 1]) -or
            ($i -ge 3 -and $ready[$i] -lt $seen[$i - 3] - 0.001) -or
            ($i -lt $Frames -and $rows[$i].ready_late -eq '1' -and $ready[$i] -ne $submitted[$i])) { $wrongReady++ }
        if ($i -ge 1) { $longest = [Math]::Max($longest, $ready[$i] - $ready[$i - 1]) }
        if ($i -lt $Frames) { $updateStart += [double]$rows[$i].wall_ms }
    }
    if ($wrongReady -or $ready.Count -ne $Frames + 1 -or $buffer.readySlots -ne $Frames + 1 -or $buffer.lateSlots -ne $lateSlots -or
        $buffer.capacity -ne 3 -or $buffer.maxQueuedFrames -ne 3 -or $buffer.peakInFlight -lt 1 -or $buffer.peakInFlight -gt 3 -or
        $queue.warmupFramesInFlightAtStart -gt 3 -or $queue.framesInFlightAtEnd -gt 3 -or
        $buffer.submittedTotal -ne $Warmup + $Frames -or $buffer.completedTotal -ne $Warmup + $Frames -or
        [string]::IsNullOrWhiteSpace($buffer.renderingThreadingMode) -or
        $buffer.readyIntervals.frames -ne $Frames -or [Math]::Abs($buffer.readyIntervals.maxMs - $longest) -gt 0.001) {
        throw "Inconsistent buffered results in $results"
    }
}
if ($StrategyPort) {
    $strategy = Get-Content -LiteralPath "$results/strategy.json" -Raw | ConvertFrom-Json
    $gate = @(Import-Csv -LiteralPath "$results/strategy.csv")
    $asked = $strategy.sentFrame -ge 0
    # Checks only that the evidence is complete and the gate was obeyed. A deferred, failed or slow answer is a result, not an error.
    if (@($messages -match '^RENDER_STRATEGY ').Count -ne 1 -or $strategy.mode -cne $StrategyMode -or $strategy.port -ne $StrategyPort -or
        $strategy.eventFrame -ne $StrategyFrame -or $gate.Count -ne $Frames -or $strategy.loadSamples -lt 1 -or
        $strategy.warmUpStrategy -ne $WarmUpStrategy.IsPresent -or $strategy.decisionMs -lt 0 -or
        ($asked -and $strategy.enqueueMs -lt 0) -or ($strategy.preparedAtEvent -and $strategy.preparationMs -lt 0) -or
        $strategy.deferredFrames -ne @($gate | Where-Object state -eq 'deferred').Count -or
        $strategy.pendingFrames -ne @($gate | Where-Object state -eq 'pending').Count -or
        $strategy.modelCalls -gt [int]$asked -or $asked -eq ($strategy.outcome -ceq 'NotAsked') -or
        ($StrategyMode -in 'always','adaptive' -and $strategy.sentFrame -ne $StrategyFrame) -or
        ($strategy.fromPlanner -and ($StrategyMode -ne 'adaptive' -or $strategy.modelCalls -ne 0)) -or
        ($StrategyMode -eq 'adaptive' -and $strategy.fromPlanner -ne ($gate[$StrategyFrame].spare -eq '0')) -or
        ($StrategyMode -eq 'guarded' -and $asked -and $gate[$strategy.sentFrame].spare -ne '1')) {
        throw "Inconsistent strategy results in $results"
    }
}
foreach ($proof in 'proof-early.png','proof-final.png') {
    if (!(Test-Path -LiteralPath "$results/$proof")) { throw "Missing $proof" }
}
$summary | Select-Object * -ExcludeProperty all,whileModelPending,turns,lowBeforeStep,highLoad,lowAfterStep,pacing,reliefPacing | Format-List
@($summary.all; if ($expected) { $summary.whileModelPending }) | Format-Table
if ($PacedWorker) { @($summary.pacing; if ($dual) { $summary.reliefPacing }) | Format-List }
if ($dual) { Write-Output "Dual run. GPU worker first, then CPU worker. Speeches total=$expected gpu=$gpuTurns relief=$($expected - $gpuTurns), in order: $($summary.turns.route -join ' ')" }
if ($Pipeline -or $Buffered) {
    Write-Output 'Pipeline run. The table above is the Update cadence. Below: totals with the final drain, then GPU completions as the main thread saw them.'
    $queue | Select-Object * -ExcludeProperty seenIntervals | Format-List
    $queue.seenIntervals | Format-Table
}
if ($Buffered) {
    Write-Output 'Buffered run. Below: bounds and the added latency (SubmitToReady), then when finished frames could be shown. Not a physical display time.'
    $buffer | Select-Object * -ExcludeProperty readyIntervals | Format-List
    $buffer.readyIntervals | Format-Table
}
if ($LoadStep) {
    @(foreach ($phase in 'lowBeforeStep','highLoad','lowAfterStep') {
        $summary.$phase | Select-Object @{Name='phase';Expression={$phase}},frames,p50Ms,p95Ms,p99Ms,maxMs,over20Ms,over33Ms
    }) | Format-Table
}
if ($expected) { $summary.turns | Format-Table index,beginFrame,pendingFrames,durationMs,text }
if ($ReliefPort -or $dual) { $summary.turns | Format-Table index,beginPasses,decisionNumber,route,cpuLoad,gpuLoad,sampleAgeMs,avoidedFailure }
if ($StrategyPort) {
    Write-Output 'Strategy run. Below: the request, then wall times from frames.csv. heavy is every frame drawn with -Passes.'
    $strategy | Format-List
    @(foreach ($part in 'all','heavy','deferred','pending') {
        $ms = @(for ($i = 0; $i -lt $Frames; $i++) {
            if ($part -eq 'all' -or ($part -eq 'heavy' -and [int]$rows[$i].passes -eq $Passes) -or $gate[$i].state -eq $part) { [double]$rows[$i].wall_ms }
        }) | Sort-Object
        $ms = @($ms)
        $rank = { param($p) $ms.Count ? $ms[[int][Math]::Ceiling($p * $ms.Count) - 1] : 0 }
        [pscustomobject]@{ part=$part; frames=$ms.Count; p50Ms=(& $rank 0.5); p95Ms=(& $rank 0.95); p99Ms=(& $rank 0.99); maxMs=(& $rank 1)
            over20Ms=@($ms | Where-Object { $_ -gt 20 }).Count; over33Ms=@($ms | Where-Object { $_ -gt 33.333 }).Count }
    }) | Format-Table
}
Write-Output "Reproduce: ./verification/measure-render.ps1 -Built '$Built' -Port $Port -Width $Width -Passes $Passes -Frames $Frames -Warmup $Warmup -Turns $Turns -SpeechEvery $SpeechEvery$(if ($WarmUpSpeech) { ' -WarmUpSpeech' })$(if ($SingleSentence) { ' -SingleSentence' })$(if ($ReliefPort) { " -ReliefPort $ReliefPort" })$(if ($LoadStep) { ' -LoadStep' })$(if ($Pipeline) { ' -Pipeline' })$(if ($Buffered) { ' -Buffered' })$(if ($ResolveOnce) { ' -ResolveOnce' })$(if ($PreciseClock) { ' -PreciseClock' })$(if ($PacedWorker) { " -PacedWorker '$($PacedWorker.Replace("'", "''"))' -PacedGpuLayers $PacedGpuLayers -PacedThreads $PacedThreads" })$(if ($dual) { " -PacedCpuThreads $PacedCpuThreads" })$(if ($NoPacing) { ' -NoPacing' })$(if ($StrategyPort) { " -StrategyPort $StrategyPort -StrategyMode $StrategyMode -StrategyFrame $StrategyFrame" })$(if ($WarmUpStrategy) { ' -WarmUpStrategy' })"
