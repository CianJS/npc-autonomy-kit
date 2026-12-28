#requires -Version 7.4
# The caller supplies the pinned llama.cpp tarballs and model. No network downloads or persistent installs.
param(
    [Parameter(Mandatory)][string]$ArchiveDirectory,
    [string]$Directory,
    [ValidateRange(0,65535)][int]$Port = 18083,
    [ValidateRange(1,64)][int]$Threads = 2,
    [ValidateSet('CPU','CUDA','Metal')][string]$Backend = 'CPU',
    [ValidatePattern('^(all|[1-9][0-9]?)$')][string]$GpuLayers = 'all',
    [switch]$Conversation,
    [scriptblock]$Run
)
$ErrorActionPreference = 'Stop'
function Get-ArchiveDigest([string]$Path) {
    # Small reads are expensive on a host directory mounted into a container.
    $fullPath = (Resolve-Path -LiteralPath $Path).ProviderPath
    $stream = [IO.BufferedStream]::new([IO.File]::OpenRead($fullPath), 1MB)
    try { (Get-FileHash -InputStream $stream -Algorithm SHA256).Hash }
    finally { $stream.Dispose() }
}
$cpu = [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture.ToString()
$files = @{}
if ($IsLinux -and $cpu -eq 'X64' -and $Backend -eq 'CPU') {
    $files['llama-b13368-bin-ubuntu-x64.tar.gz'] = '20bc773e5520fd593df1cd7f51d9845f4b7e565296fbda940db739727358ba83'
} elseif ($IsLinux -and $cpu -eq 'X64' -and $Backend -eq 'CUDA') {
    $files['llama-b13368-bin-ubuntu-cuda-12.8-x64.tar.gz'] = 'ded84158a9ea5af84349398dee449a17ab266584a2aa77ddfd1cf8dd7729cf82'
    $files['cudart-llama-b13368-bin-ubuntu-cuda-12.8-x64.tar.gz'] = 'c9bd3c9415eecbd5295e160845264d153e6715977be83b3469130d2900f5bc22'
} elseif ($IsMacOS -and $cpu -eq 'Arm64' -and $Backend -in 'CPU','Metal') {
    $files['llama-b13368-bin-macos-arm64.tar.gz'] = '615d610946ca893197d29d6fe4fced29db4a65aafc06c6883617902cdf8b066c'
} else { throw 'Choose Linux x64 with CPU/CUDA or macOS arm64 with CPU/Metal.' }
if ($Backend -eq 'CPU' -and $PSBoundParameters.ContainsKey('GpuLayers')) { throw 'CPU mode has no GPU layers.' }
$spec = & "$PSScriptRoot/LocalModel.ps1" -Conversation:$Conversation -Directory $Directory
$model = Join-Path $spec.Directory $spec.File
$timer = [Diagnostics.Stopwatch]::StartNew()
if ((Get-ArchiveDigest $model) -ne $spec.Sha) { throw 'Unexpected model binary.' }
$checked = $timer.ElapsedMilliseconds
if ($Conversation) { Write-Host "Powered by Kanana ($($spec.File))" }
$listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,$Port)
try { $listener.Start(); $Port = $listener.LocalEndpoint.Port } finally { $listener.Stop() }
$url = "http://127.0.0.1:$Port"
$server = $null
$work = [IO.Directory]::CreateTempSubdirectory('nak-llama-').FullName
$log = Join-Path $work 'server.log'
try {
    foreach ($name in $files.Keys) {
        $archive = Join-Path $ArchiveDirectory $name
        if ((Get-ArchiveDigest $archive) -ne $files[$name]) { throw "Unexpected archive $name" }
        tar -xzf $archive -C $work --strip-components=1
        if ($LASTEXITCODE) { throw "Could not extract $name" }
    }
    $launch = @('--offline','-m',('"' + $model + '"'),'-c',$spec.Context,'-np',1,
        '-t',$Threads,'-tb',$Threads,'--threads-http',2,'--host','127.0.0.1','--port',$Port,
        '--cors-origins',$url,'--no-webui','--no-agent','--no-slots','--no-context-shift',
        '--cache-ram',0,'--poll',0,'--poll-batch',0)
    if ($Conversation) { $launch += @('--load-mode','none','-ub',128) }
    if ($Backend -eq 'CPU') { $launch += @('--device','none','-ngl',0) }
    else {
        if ($Backend -eq 'CUDA') { $launch += @('--device','CUDA0') }
        # The default server log omits model loader details, including the actual offload count.
        $launch += @('-ngl',$GpuLayers,'-lv',4)
    }
    $arguments = @{
        FilePath = "$work/llama-server"; WorkingDirectory = $work; PassThru = $true
        ArgumentList = $launch; RedirectStandardError = $log; RedirectStandardOutput = "$work/out.log"
    }
    if ($IsLinux) {
        $search = if ($env:LD_LIBRARY_PATH) { "$work" + [IO.Path]::PathSeparator + $env:LD_LIBRARY_PATH } else { $work }
        $arguments.Environment = @{ LD_LIBRARY_PATH = $search }
    }
    $server = Start-Process @arguments
    $start = $timer.ElapsedMilliseconds
    while (!(Select-String -LiteralPath $log -SimpleMatch "listening on $url" -Quiet)) {
        if ($server.HasExited -or $timer.ElapsedMilliseconds - $start -gt 90000) {
            throw "Server startup failed. Verify $Backend, shared libraries and memory."
        }
        Start-Sleep -Milliseconds 100
    }
    $health = Invoke-RestMethod "$url/health" -NoProxy -TimeoutSec 5 -MaximumRedirection 0
    if ($health.status -ne 'ok' -or $server.HasExited) { throw 'Model is not ready.' }
    $layers = '0'
    if ($Backend -ne 'CPU') {
        $startup = Get-Content -LiteralPath $log -Raw
        if ($Backend -eq 'CUDA' -and $startup -notmatch 'using device CUDA0 ') { throw 'CUDA0 is not active.' }
        if ($Backend -eq 'Metal' -and $startup -notmatch 'using device Metal') { throw 'Metal is not active.' }
        if ($startup -notmatch 'offloaded ([0-9]+)/([0-9]+) layers to GPU') { throw 'No GPU offload count.' }
        $loaded = [int]$Matches[1]
        $total = [int]$Matches[2]
        $expected = if ($GpuLayers -eq 'all') { $total } else { [Math]::Min([int]$GpuLayers,$total) }
        if (!$loaded -or $loaded -ne $expected) { throw "Expected $expected GPU layers, got $loaded." }
        $layers = "$loaded/$total"
        $probe = @{ prompt=('warmup ' * 48); n_predict=2; ignore_eos=$true; cache_prompt=$false; temperature=0 } | ConvertTo-Json -Compress
        $reply = Invoke-RestMethod "$url/completion" -Method Post -Body $probe -ContentType 'application/json' -NoProxy -TimeoutSec 60 -MaximumRedirection 0
        if ($reply.tokens_predicted -ne 2 -or $server.HasExited) { throw 'GPU warm-up failed.' }
    }
    Write-Host "llama.cpp b13368 ready at $url backend=$Backend gpu_layers=$layers threads=$Threads model_sha_ms=$checked unpack_and_check_ms=$($start - $checked) startup_ms=$($timer.ElapsedMilliseconds)"
    if ($Run) { & $Run $Port $server }
    else { Write-Host 'Press Ctrl+C to stop.'; while (!$server.HasExited) { Start-Sleep -Milliseconds 500 } }
} finally {
    if ($server -and !$server.HasExited) { $server.Kill(); $server.WaitForExit() }
    $parent = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetTempPath())
    if ([IO.Path]::GetDirectoryName($work) -ceq $parent -and [IO.Path]::GetFileName($work).StartsWith('nak-llama-') -and
        (Resolve-Path -LiteralPath $work).ProviderPath -ceq $work -and !(Get-Item -LiteralPath $work).LinkType) {
        Remove-Item -LiteralPath $work -Recurse -Force
    }
}
