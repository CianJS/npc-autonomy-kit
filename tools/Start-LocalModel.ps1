# PowerShell 7, Windows x64. Run once per game session and share the server.
param(
    [string]$Directory,
    [ValidateRange(0,65535)][int]$Port = 18083,
    [ValidateRange(1,64)][int]$Threads = 2,
    [scriptblock]$Run,
    [switch]$Conversation,
    [ValidatePattern('^(auto|all|0|[1-9][0-9]{0,2})$')][string]$GpuLayers = 'auto',
    [switch]$PreferGame,
    [switch]$NoOpOffload,
    [switch]$NoPoll,
    [ValidateRange(0,64)][int]$SharedCpuThreads = 0
)
$ErrorActionPreference = 'Stop'

# A healthy endpoint can still stall on the first prefill or decode.
function Initialize-ModelPrompt([string]$Url, [bool]$Gpu, [bool]$Conversation, $Worker) {
    if (!$Gpu -and !$Conversation) { return 0 }
    $repeats = if ($Gpu) { 48 } else { 4 }
    $body = @{prompt=('warmup ' * $repeats); n_predict=2; ignore_eos=$true; cache_prompt=$false; temperature=0} | ConvertTo-Json -Compress
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $reply = Invoke-RestMethod "$Url/completion" -Method Post -Body $body -ContentType 'application/json' -NoProxy -TimeoutSec 60 -MaximumRedirection 0
    if ($reply.tokens_predicted -ne 2 -or $Worker.HasExited) {
        throw "$(if ($Gpu) { 'GPU' } else { 'CPU' }) warm-up failed."
    }
    return $watch.ElapsedMilliseconds
}
if ($NoOpOffload -and (!$Conversation -or $GpuLayers -notmatch '^([1-9]|[12][0-9]|3[0-2])\z')) {
    throw '-NoOpOffload requires -Conversation and -GpuLayers from 1 to 32.'
}
$spec = & "$PSScriptRoot/LocalModel.ps1" -Conversation:$Conversation -Directory $Directory
$model = Join-Path $spec.Directory $spec.File
$install = "Run tools/Install-LocalModel.ps1 $(if ($Conversation) { '-Conversation ' })first."
if (!(Test-Path -LiteralPath $model)) { throw $install }
if ((Get-FileHash -LiteralPath $model).Hash -ne $spec.Sha) { throw 'Unexpected model binary.' }
if ($Conversation) { Write-Host "Powered by Kanana ($($spec.File))" }

$listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,$Port)
try { $listener.Start(); $Port=$listener.LocalEndpoint.Port } finally { $listener.Stop() }
$url = "http://127.0.0.1:$Port"
$GpuLayers = $GpuLayers.ToLowerInvariant()
$backends = switch ($GpuLayers) {
    '0'    { 'CPU' }
    'auto' { 'Vulkan'; 'CPU' }
    default { 'Vulkan' }
}
$timer = [Diagnostics.Stopwatch]::StartNew()
foreach ($backend in $backends) {
    $gpu = $backend -eq 'Vulkan'
    $runtime = if ($gpu) { $spec.Vulkan } else { Join-Path $spec.Directory 'cpu' }
    if (!(Test-Path -LiteralPath $runtime)) {
        if ($gpu -and $GpuLayers -eq 'auto') { continue }
        throw "Missing $backend runtime. $install"
    }
    # Never treat an integrity error as a reason to silently switch devices.
    $files = $spec.RuntimeFiles.Clone()
    if ($gpu) { $files['ggml-vulkan.dll'] = $spec.VulkanSha }
    foreach ($file in $files.Keys) {
        if ((Get-FileHash -LiteralPath (Join-Path $runtime $file)).Hash -ne $files[$file]) {
            throw "Unexpected $backend binary: $file"
        }
    }
    $log = Join-Path ([IO.Path]::GetTempPath()) ("npc-llm-" + [Guid]::NewGuid().ToString('N') + '.log')
    # The budget includes the game. Keep one thread for its simulation when possible.
    $shared = !$gpu -and $SharedCpuThreads -gt 0
    $workers = if ($shared) { [Math]::Min($Threads, [Math]::Max(1, $SharedCpuThreads - 1)) } else { $Threads }
    $launch = @('--offline','-m',('"' + $model + '"'),'-c',$spec.Context,'-np',1,
        '-t',$workers,'-tb',$workers,'--threads-http',2,'--host','127.0.0.1','--port',$Port,
        '--cors-origins',$url,'--no-webui','--no-agent','--no-slots','--no-context-shift','--cache-ram',0)
    if ($Conversation) { $launch += @('--load-mode','none','-ub',128) }
    if ($NoPoll -or $shared) { $launch += @('--poll',0,'--poll-batch',0) }
    if ($gpu) {
        $launch += @('--device','Vulkan0','-ngl',$GpuLayers,'-lv',4)
        if ($GpuLayers -eq 'auto') { $launch += @('--fit','on','--fit-target',1536) }
        if ($NoOpOffload) { $launch += '--no-op-offload' }
    } else {
        $launch += @('--device','none','-ngl',0)
    }
    $server = $null
    $ready = $false
    try {
        $server = Start-Process -FilePath "$runtime/llama-server.exe" -WorkingDirectory $runtime -WindowStyle Hidden -PassThru -ArgumentList $launch -RedirectStandardError $log -RedirectStandardOutput "$log.out"
        $started = $timer.ElapsedMilliseconds
        while (!(Select-String -LiteralPath $log -SimpleMatch "listening on $url" -Quiet)) {
            if ($server.HasExited -or $timer.ElapsedMilliseconds - $started -gt 90000) { throw 'Server startup failed.' }
            Start-Sleep -Milliseconds 100
        }
        $health = Invoke-RestMethod "$url/health" -NoProxy -TimeoutSec 5 -MaximumRedirection 0
        if ($health.status -ne 'ok' -or $server.HasExited) { throw 'Local model is not ready.' }
        $layers = '0'
        if ($gpu) {
            $startup = Get-Content -LiteralPath $log -Raw
            if ($startup -notmatch 'using device Vulkan0 \(([^\r\n]+?)\) \(') { throw 'No active Vulkan device.' }
            $device = $Matches[1]
            if ($startup -notmatch 'offloaded ([0-9]+)/([0-9]+) layers to GPU') { throw 'Missing GPU offload count.' }
            $loaded = [int]$Matches[1]
            $total = [int]$Matches[2]
            $layers = "$loaded/$total"
            if (!$loaded -or ($GpuLayers -eq 'all' -and $loaded -ne $total) -or
                ($GpuLayers -match '^[0-9]+$' -and $loaded -ne [Math]::Min([int]$GpuLayers,$total))) {
                throw "Requested $GpuLayers GPU layers, loaded $layers."
            }
            Write-Host "GPU device=$device"
            if ($NoOpOffload) { Write-Host 'GPU op offload=off (--no-op-offload)' }
        }
        $warmup = Initialize-ModelPrompt $url $gpu $Conversation.IsPresent $server
        $ready = $true
        # Runs after $ready so a priority failure stops here instead of falling back to the CPU runtime.
        if ($PreferGame) {
            $server.Refresh()
            $priority = [Diagnostics.ProcessPriorityClass]::BelowNormal
            if ($server.PriorityClass -eq [Diagnostics.ProcessPriorityClass]::Idle) { $priority = $server.PriorityClass }
            else { $server.PriorityClass = $priority }
            $server.Refresh()
            if ($server.PriorityClass -ne $priority) { throw "Server CPU priority is $($server.PriorityClass), expected $priority." }
            Write-Host "CPU priority=$priority"
        }
        if ($shared) { Write-Host "CPU shared_budget=$SharedCpuThreads requested=$Threads workers=$workers" }
        if ($NoPoll -or $shared) { Write-Host 'CPU polling=off (--poll 0 --poll-batch 0)' }
        Write-Host "llama.cpp ready at $url, backend=$backend gpu_layers=$layers threads=$workers startup_ms=$($timer.ElapsedMilliseconds) warmup_ms=$warmup"
        if ($Run) { & $Run $Port $server }
        else {
            Write-Host 'Press Ctrl+C to stop.'
            while (!$server.HasExited) { Start-Sleep -Milliseconds 500 }
        }
        break
    } catch {
        # A game or test failure must never cause a second run on the CPU.
        if ($ready) { throw }
        if (!$gpu -or $GpuLayers -ne 'auto') { throw "$backend failed. $($_.Exception.Message) Check $log" }
        Write-Warning "Vulkan unavailable. $($_.Exception.Message) Starting CPU runtime. Check $log"
    } finally {
        if ($server) {
            if (!$server.HasExited) { $server.Kill(); $server.WaitForExit() }
            $server.Dispose()
        }
        if ($ready) { Remove-Item -LiteralPath $log,"$log.out" -Force }
    }
}
