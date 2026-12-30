# PowerShell 7, Windows x64. One fixed 4K stress run per call, judged against 60 FPS. Never retries.
# Build once with measure-render.ps1 -Unity and pass the printed folder. Relative paths start at the kit root.
#   ./verification/verify-frame-budget.ps1 -Built <folder> -Mode Off -Out off-1
#   ./verification/verify-frame-budget.ps1 -Built <folder> -Mode Gpu -Out gpu-1
#   ./verification/verify-frame-budget.ps1 -Built <folder> -Mode Adaptive -Out adaptive-1 -Pipeline
#   ./verification/verify-frame-budget.ps1 -Built <folder> -Mode Relief -Out relief-1
#   ./verification/verify-frame-budget.ps1 -Built <folder> -Mode Paced -Out paced-1 -PacedWorker <Npc.PacedWorker.exe>
#   ./verification/verify-frame-budget.ps1 -Built <folder> -Mode Dual -Out dual-1 -PacedWorker <Npc.PacedWorker.exe> -PacedCpuThreads <N>
# Add -Endurance to any of them for 7200 frames and 48 replies (Off: none) under the same limits.
# Evidence and result.json go to artifacts/frame-check/<Out>, which must be new. Without a render nothing is written there.
# Exit codes: 0 pass, 1 setup failed, 2 frame budget missed, 3 measurement failed, 4 cleanup failed.
# 4 wins over every other failure: stop the batch, because leftover processes would disturb the next run.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Built,
    [Parameter(Mandatory)][ValidateSet('Off','Gpu','Adaptive','Relief','Paced','Unpaced','Dual')][string]$Mode,
    # One new folder name. Windows device names are refused.
    [Parameter(Mandatory)][ValidatePattern('^(?!(con|prn|aux|nul|com[0-9]|lpt[0-9])\z)[a-z0-9][a-z0-9-]{0,63}\z')][string]$Out,
    [switch]$Pipeline, # Two frames in flight instead of one. Never pool it with default runs.
    [switch]$Buffered, # Three frames in flight. Also judges when each finished frame could be shown. Never pool it with other runs.
    [switch]$ResolveOnce, # One explicit MSAA resolve per frame, for hosts that read nothing between passes. Never pool it with other runs.
    [switch]$PreciseClock, # A Windows high resolution timer starts the frames at 60 Hz instead of Unity's cap. Never pool it with other runs.
    [switch]$Endurance, # Six cycles through the 8 clues: 7200 frames and 48 replies. Never pool it with 1200-frame runs.
    [string]$PacedWorker, # Trusted Npc.PacedWorker.exe, only for Paced, Unpaced and Dual.
    [ValidateRange(0,33)][int]$PacedGpuLayers = 33,
    [ValidateRange(1,64)][int]$PacedThreads = 2,
    [ValidateRange(0,64)][int]$PacedCpuThreads = 0, # Threads of the second, CPU-only worker. Dual needs it, the others refuse it.
    [ValidateSet(8,9)][int]$Passes = 9
)
$ErrorActionPreference = 'Stop'
$kit = Split-Path $PSScriptRoot -Parent
$frameCount = $Endurance ? 7200 : 1200
$speechEvery = 150
$clues = '보리차','호두','장미','다리','산골','송어','피리','이불' # Same order as RenderProbe.Scenes
$requestedTurns = $Endurance ? 48 : 8
$turnCount = $Mode -eq 'Off' ? 0 : $requestedTurns
$isPaced = $Mode -in 'Paced','Unpaced','Dual'
if ($Pipeline -and $Buffered) { throw 'Use either -Pipeline or -Buffered.' }
if ($isPaced -and !$PacedWorker) { throw "$Mode needs -PacedWorker." }
if (!$isPaced -and ($PSBoundParameters.Keys -like 'Paced*')) { throw "The -Paced options do not apply to $Mode." }
if (($Mode -eq 'Dual') -ne ($PacedCpuThreads -gt 0)) { throw 'Use -PacedCpuThreads 1 or more with -Mode Dual, and only there.' }
if ($Mode -eq 'Dual' -and !$PacedGpuLayers) { throw 'Dual needs -PacedGpuLayers 1 or more.' }
$builtPath = [IO.Path]::GetFullPath($Built, $kit)
if (!(Test-Path -LiteralPath "$builtPath/build.sha256")) { throw 'No build.sha256 in -Built. Pass the folder printed by measure-render.ps1 -Unity.' }
$target = "$kit/artifacts/frame-check/$Out"
if (Test-Path -LiteralPath $target) { throw "artifacts/frame-check/$Out already exists. Use a new -Out." }

# The launchers call back inside their own scopes, whose variables hide ours, so the callback uses only $gate* names.
$gate = @{
    Measure = "$PSScriptRoot/measure-render.ps1"
    Render = @{ Built=$builtPath; Width=3840; Passes=$Passes; Frames=$frameCount; Warmup=120; Turns=$requestedTurns; SpeechEvery=$speechEvery
        WarmUpSpeech=($turnCount -gt 0); Pipeline=$Pipeline.IsPresent; Buffered=$Buffered.IsPresent; ResolveOnce=$ResolveOnce.IsPresent
        PreciseClock=$PreciseClock.IsPresent }
    Adaptive = $Mode -eq 'Adaptive'
    Started = $false
    Results = $null
    RenderError = $null
}
if ($isPaced) {
    $gate.Render.PacedWorker = [IO.Path]::GetFullPath($PacedWorker, $kit)
    $gate.Render.PacedGpuLayers = $PacedGpuLayers
    $gate.Render.PacedThreads = $PacedThreads
    $gate.Render.PacedCpuThreads = $PacedCpuThreads
    $gate.Render.NoPacing = $Mode -eq 'Unpaced'
}
# Start-LocalModel and Start-AdaptiveModel -ReliefOnly pass port, process. Start-AdaptiveModel passes GPU port, relief port, processes.
# A render error is kept instead of thrown, so anything the launcher throws afterwards is a cleanup error.
$gate.Run = {
    if ($args) { $gate.Render.Port = $args[0] }
    if ($gate.Adaptive) { $gate.Render.ReliefPort = $args[1] }
    $gate.Started = $true
    $gateRender = $gate.Render
    try {
        & $gate.Measure @gateRender | ForEach-Object {
            if ($_ -is [string] -and $_ -match '^Results (.+)$') { $gate.Results = $Matches[1] }
        }
    } catch { $gate.RenderError = "$_" }
}

$names = 'llama-server','NpcRenderCheck','Npc.PacedWorker'
$before = @(Get-Process -Name $names -ErrorAction Ignore | ForEach-Object Id)
if ($before) { Write-Warning "$($before.Count) model or player processes already run and may disturb the timing. They are left alone." }
$launchError = $null
try {
    switch ($Mode) {
        'Gpu' { & "$kit/tools/Start-LocalModel.ps1" -Conversation -Port 0 -Threads 2 -GpuLayers all -Run $gate.Run }
        'Adaptive' { & "$kit/tools/Start-AdaptiveModel.ps1" -GpuPort 0 -ReliefPort 0 -Run $gate.Run }
        'Relief' { & "$kit/tools/Start-AdaptiveModel.ps1" -ReliefOnly -ReliefPort 0 -Run $gate.Run }
        default { & $gate.Run }
    }
} catch { $launchError = "$_" }

$cleanup = @(if ($gate.Started -and $launchError) { $launchError })
$grace = [Diagnostics.Stopwatch]::StartNew()
while (($left = @(Get-Process -Name $names -ErrorAction Ignore | Where-Object { $_.Id -notin $before })) -and $grace.ElapsedMilliseconds -lt 5000) {
    Start-Sleep -Milliseconds 250
}
if ($left) { $cleanup += "New processes still running, not terminated: $($left.ForEach({ "$($_.Name) $($_.Id)" }) -join ', ')" }

# Nearest rank for p99. Values stay unrounded, so nothing is rounded into a pass.
function Get-Stats([double[]]$ms) {
    if (!$ms.Count) { return $null }
    $sorted = @($ms | Sort-Object)
    [ordered]@{
        frames = $ms.Count; fps = 1000 * $ms.Count / ($ms | Measure-Object -Sum).Sum
        p99Ms = $sorted[[int][Math]::Ceiling(99 * $ms.Count / 100) - 1]; over20 = @($ms -gt 20).Count; maxMs = $sorted[-1]
    }
}

$report = [ordered]@{
    label=$Out; mode=$Mode; endurance=$Endurance.IsPresent; expectedFrames=$frameCount; pipeline=$Pipeline.IsPresent; resolveOnce=$ResolveOnce.IsPresent; preciseClock=$PreciseClock.IsPresent; verdict=$null; frameGate='NOT_JUDGED'
    limits='wall and with-drain fps>=59.90, p99<=17.50, over20=0'
    buildId=(Get-FileHash -LiteralPath "$builtPath/build.sha256").Hash; passes=$Passes; preexistingProcesses=$before.Count
}
if ($Buffered) {
    $report.buffered = $true
    $report.limits += '; readiness fps>=59.90, p99<=17.50, over20=0'
}
$problems = [Collections.Generic.List[string]]::new()
$setup = $null
$folder = $null
if (!$gate.Results) { $setup = $gate.RenderError ?? $launchError ?? 'The render never started.' }
else {
    try {
        $log = @(if (Test-Path -LiteralPath "$($gate.Results)/player.log") { Get-Content -LiteralPath "$($gate.Results)/player.log" })
        $renderError = $gate.RenderError ? $gate.RenderError.Replace($gate.Results, $Out) : $null
        # The player logs RENDER_START once the device, model and speech warm-up are ready.
        if ($renderError -and !($log -match '^RENDER_START ')) { $setup = $renderError }
        elseif ($renderError) { $problems.Add($renderError) }

        $folder = (New-Item -ItemType Directory -Path $target).FullName # Fails when it exists.
        foreach ($name in 'player.log','frames.csv','frames.failed.csv','summary.json','pipeline.json','buffered.json','loads.csv','proof-early.png','proof-final.png') {
            if (Test-Path -LiteralPath "$($gate.Results)/$name") { Copy-Item -LiteralPath "$($gate.Results)/$name" -Destination $folder }
        }
        $report.playerErrors = @($log -match '^RENDER_(ERROR|FAIL)')

        # A failed run still shows the frames it finished, but they are never judged.
        $csv = 'frames.csv','frames.failed.csv' | Where-Object { Test-Path -LiteralPath "$folder/$_" } | Select-Object -First 1
        $rows = @(if ($csv) { Import-Csv -LiteralPath "$folder/$csv" })
        $wall = [double[]]$rows.wall_ms
        $report.rawFrames = $rows.Count
        $report.wall = Get-Stats $wall
        $report.whilePending = Get-Stats ([double[]]@($rows | Where-Object model_pending -eq '1').wall_ms)
        if ($Pipeline -or $Buffered) {
            $seen = [double[]]@($rows.gpu_seen_ms | Where-Object { $null -ne $_ -and [double]$_ -ge 0 })
            $report.observedCompletionIntervals = Get-Stats @(for ($i = 1; $i -lt $seen.Count; $i++) { $seen[$i] - $seen[$i - 1] })
            $report.observedCompletionNote = 'Proxy: when the main thread saw each completion, not GPU timestamps. Reported, not judged.'
        }
        if ($Buffered) {
            $buffer = if (Test-Path -LiteralPath "$folder/buffered.json") { Get-Content -LiteralPath "$folder/buffered.json" -Raw | ConvertFrom-Json }
            # One slot per Update, then the closing Update's slot, so a complete run has as many intervals as frames.
            $ready = [double[]]@($rows | ForEach-Object { $_.ready_ms }; if ($buffer) { $buffer.closingReadyMs })
            $report.readiness = Get-Stats @(for ($i = 1; $i -lt $ready.Count; $i++) { $ready[$i] - $ready[$i - 1] })
            $report.readinessNote = 'When each finished frame could be shown, one per Update and three Updates after its submit. Not a physical display time.'
            $report.buffer = $buffer | Select-Object * -ExcludeProperty readyIntervals
        }
        $report.proofSha256 = [ordered]@{}
        foreach ($name in 'proof-early.png','proof-final.png') {
            if (Test-Path -LiteralPath "$folder/$name") { $report.proofSha256[$name] = (Get-FileHash -LiteralPath "$folder/$name").Hash }
        }

        if (Test-Path -LiteralPath "$folder/summary.json") {
            $summary = Get-Content -LiteralPath "$folder/summary.json" -Raw | ConvertFrom-Json
            $report.unity = $summary.unity
            $report.device = $summary.device
            $report.cpu = $summary.cpu
            $report.targetFps = $summary.targetFps
            $report.unityTargetFps = $summary.unityTargetFps
            $report.drainMs = $summary.drainMs
            $report.fpsIncludingDrain = 1000 * $rows.Count / (($wall | Measure-Object -Sum).Sum + $summary.drainMs)
            $report.explicitResolves = $summary.explicitResolves
            $report.retainedOutputs = $summary.retainedOutputs
            $report.agentTrace = $summary.agentTrace
            $report.agentActions = $summary.agentActionsCompleted
            if ($isPaced) { $report.pacing = $summary.pacing }
            if ($Mode -eq 'Dual') {
                $gpuWorker, $cpuWorker = $summary.pacing, $summary.reliefPacing
                $report.reliefPacing = $cpuWorker
                $report.dual = [ordered]@{
                    playedOrder = @($summary.turns.route)
                    gpuReplies = @($summary.turns | Where-Object route -eq 'Gpu').Count
                    reliefReplies = @($summary.turns | Where-Object route -eq 'Relief').Count
                    totalRequests = $gpuWorker.completedRequests + $cpuWorker.completedRequests
                    totalTokens = $gpuWorker.totalTokens + $cpuWorker.totalTokens
                    totalSteps = $gpuWorker.totalSteps + $cpuWorker.totalSteps
                    totalWaits = $gpuWorker.totalWaits + $cpuWorker.totalWaits
                    totalWaitMs = $gpuWorker.totalWaitMs + $cpuWorker.totalWaitMs
                    decisions = @($summary.turns | Select-Object index,decisionNumber,route,timingReason,startDelayMs,cpuLoad,gpuLoad,sampleAgeMs,avoidedFailure,gpuCompleted,reliefCompleted)
                }
            }

            # measure-render.ps1 already checked the totals, queue order and per-mode evidence. The trace and actions depend only on the frame count, not on the mode.
            $expected = [ordered]@{
                width=3840; height=2160; msaa=4; passes=$Passes; warmup=120; frames=$frameCount; targetFps=60
                preciseClock=$PreciseClock.IsPresent; unityTargetFps=($PreciseClock ? -1 : 60)
                framesInFlight=($Buffered ? 3 : $Pipeline ? 2 : 1); turnsGenerated=$turnCount; overlaps=0
                resolveOnce=$ResolveOnce.IsPresent; explicitResolves=($ResolveOnce ? 120 + $frameCount : 0)
                retainedOutputs=($Buffered -and $ResolveOnce ? 3 : 0)
                agentTrace=($Endurance ? '50FFF5C2D602C004' : '1F73E952A3EE78EA'); agentActionsCompleted=($Endurance ? 202 : 33)
            }
            foreach ($name in $expected.Keys) {
                if ($summary.$name -ne $expected[$name]) { $problems.Add("$name is '$($summary.$name)', expected '$($expected[$name])'") }
            }
            $badRows = 0
            for ($i = 0; $i -lt $rows.Count; $i++) { if ([int]$rows[$i].frame -ne $i -or !($wall[$i] -gt 0)) { $badRows++ } }
            if ($rows.Count -ne $frameCount -or $badRows) { $problems.Add("$csv has $($rows.Count) rows, $badRows invalid") }
            if ($Buffered -and $report.readiness.frames -ne $frameCount) { $problems.Add("$($report.readiness.frames) readiness intervals, expected $frameCount") }

            $turns = @($summary.turns)
            if ($turns.Count -ne $turnCount) { $problems.Add("$($turns.Count) replies, expected $turnCount") }
            $report.replies = @(for ($i = 0; $i -lt [Math]::Min($turns.Count, $turnCount); $i++) {
                $turn = $turns[$i]
                $begin = 10 + $i * $speechEvery
                # On time means shown before the next speech starts, or before the last measured frame ends.
                if ($turn.index -ne $i -or $turn.beginFrame -ne $begin -or $turn.pendingFrames -lt 1 -or !($turn.durationMs -gt 0) -or
                    $turn.presentFrame -ne $begin + $turn.pendingFrames -or
                    $turn.presentFrame -gt [Math]::Min($begin + $speechEvery, $frameCount - 1)) { $problems.Add("reply $i has invalid timing") }
                $clue = $clues[$i % $clues.Count]
                $hasClue = "$($turn.text)".Contains($clue)
                if (!$hasClue) { $problems.Add("reply $i lacks the clue $clue") }
                # Curly quotes are escaped because PowerShell would read them as string delimiters.
                if ("$($turn.text)" -notmatch '(?s)[가-힣].*[.!?~\u2026\u3002\uFF01\uFF1F\uFF5E]["\u0027\u201D\u2019)]*\s*\z') { $problems.Add("reply $i is empty or unfinished") }
                [ordered]@{ index=$i; latencyMs=[Math]::Round($turn.durationMs, 1); clue=$clue; hasClue=$hasClue; route=$turn.route; text=$turn.text }
            })
            if (!$renderError -and $report.wall) {
                $report.frameGate = $report.wall.fps -ge 59.90 -and $report.fpsIncludingDrain -ge 59.90 -and
                    $report.wall.p99Ms -le 17.50 -and $report.wall.over20 -eq 0 ? 'PASS' : 'FAIL'
                if ($Buffered) {
                    # An extra condition. It can only turn a pass into a miss.
                    $report.readinessGate = $report.readiness.fps -ge 59.90 -and $report.readiness.p99Ms -le 17.50 -and
                        $report.readiness.over20 -eq 0 ? 'PASS' : 'FAIL'
                    if ($report.readinessGate -ne 'PASS') { $report.frameGate = 'FAIL' }
                }
            }
        }
        elseif (!$renderError) { $problems.Add('summary.json is missing') }
    } catch { $problems.Add("Evidence could not be saved or read: $_") }
}

# A failed cleanup comes first, then the most basic failure names the verdict. The other fields still show every failure.
$report.verdict, $code = if ($cleanup) { 'CLEANUP_FAILED', 4 }
    elseif ($setup) { 'SETUP_FAILED', 1 }
    elseif ($problems.Count) { 'MEASUREMENT_FAILED', 3 }
    elseif ($report.frameGate -ne 'PASS') { 'FRAME_BUDGET_MISSED', 2 }
    else { 'PASS', 0 }
$report.setupError = $setup
$report.measurementProblems = @($problems)
$report.cleanupProblems = $cleanup
$json = $report | ConvertTo-Json -Depth 5
if ($folder) {
    try { Set-Content -LiteralPath "$folder/result.json" -Value $json }
    catch {
        # Unsaved evidence is never a pass, and must not hide a failed cleanup either.
        if ($code -ne 4) { $report.verdict, $code = 'MEASUREMENT_FAILED', 3 }
        $report.measurementProblems += "result.json could not be saved: $_"
        $json = $report | ConvertTo-Json -Depth 5
    }
}
$json
exit $code
