# PowerShell 7, Windows x64. A script block lets tests use a temporary port and guarantees shutdown.
param(
    [string]$Directory = "$env:LOCALAPPDATA/CianJS/NpcAutonomy/qwen3-0.6b-b13368",
    [ValidateRange(0,65535)][int]$Port = 18083,
    [ValidateRange(1,64)][int]$Threads = 2,
    [scriptblock]$Run
)
$ErrorActionPreference = 'Stop'
$exe = Join-Path $Directory 'cpu/llama-server.exe'
$model = Join-Path $Directory 'Qwen3-0.6B-Q8_0.gguf'
if (!(Test-Path -LiteralPath $exe) -or !(Test-Path -LiteralPath $model)) { throw 'Run tools/Install-LocalModel.ps1 first.' }
if ((Get-FileHash -LiteralPath $exe).Hash -ne '489ac235aecb3e3778bc2d42dec27d9eb06079cffbd9471a3d20dc97dd68fae2' -or
    (Get-FileHash -LiteralPath $model).Hash -ne '9465e63a22add5354d9bb4b99e90117043c7124007664907259bd16d043bb031') {
    throw 'Unexpected model or llama-server binary.'
}
$listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,$Port)
try { $listener.Start(); $Port=$listener.LocalEndpoint.Port } finally { $listener.Stop() }
$url = "http://127.0.0.1:$Port"
$log = Join-Path ([IO.Path]::GetTempPath()) ("npc-llm-" + [Guid]::NewGuid().ToString('N') + '.log')
$launch = @('--offline','-m',('"' + $model + '"'),'-c',512,'-np',1,'-ngl',0,
    '-t',$Threads,'-tb',$Threads,'--threads-http',2,'--host','127.0.0.1','--port',$Port,
    '--cors-origins',$url,'--no-webui','--no-agent','--no-slots','--no-context-shift','--cache-ram',0)
$ready = $false
$server = Start-Process -FilePath $exe -WorkingDirectory (Split-Path -Parent $exe) -WindowStyle Hidden -PassThru -ArgumentList $launch -RedirectStandardError $log -RedirectStandardOutput "$log.out"
try {
    $timer=[Diagnostics.Stopwatch]::StartNew()
    while (!(Select-String -LiteralPath $log -SimpleMatch "listening on $url" -Quiet)) {
        if ($server.HasExited -or $timer.Elapsed.TotalSeconds -gt 90) { throw "Model startup failed. Check $log" }
        Start-Sleep -Milliseconds 100
    }
    $health=Invoke-RestMethod "$url/health" -NoProxy -TimeoutSec 5 -MaximumRedirection 0
    if ($health.status -ne 'ok' -or $server.HasExited) { throw 'Local model is not ready' }
    $ready = $true
    Write-Host "llama.cpp ready at $url, CPU threads=$Threads, startup=$($timer.ElapsedMilliseconds)ms"
    if ($Run) { & $Run $Port $server }
    else {
        Write-Host 'Press Ctrl+C to stop.'
        while (!$server.HasExited) { Start-Sleep -Milliseconds 500 }
    }
} finally {
    if (!$server.HasExited) { $server.Kill(); $server.WaitForExit() }
    $server.Dispose()
    if ($ready) { Remove-Item -LiteralPath $log,"$log.out" -Force }
}
