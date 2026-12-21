# Windows x64. Only this opt-in setup step requires internet access.
param([string]$Directory = "$env:LOCALAPPDATA/CianJS/NpcAutonomy/qwen3-0.6b-b13368")
$ErrorActionPreference = 'Stop'
$null = New-Item -ItemType Directory -Force -Path $Directory
function Get-CheckedAsset([string]$Url, [string]$Name, [string]$Sha256) {
    $path = Join-Path $Directory $Name
    if (!(Test-Path -LiteralPath $path)) {
        $temp = "$path.$([Guid]::NewGuid().ToString('N')).partial"
        try {
            & curl.exe --fail --silent --show-error --location --proto '=https' --retry 2 --connect-timeout 15 --max-time 1200 --output $temp $Url
            if ($LASTEXITCODE -ne 0) { throw "Download failed for $Name" }
            if ((Get-FileHash -LiteralPath $temp).Hash -ne $Sha256) { throw "Unexpected SHA-256 for $Name" }
            Move-Item -LiteralPath $temp -Destination $path
        } finally {
            if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp }
        }
    }
    if ((Get-FileHash -LiteralPath $path).Hash -ne $Sha256) { throw "Unexpected SHA-256 for $Name" }
    Write-Host "Verified $Name"
    return $path
}

$zip = Get-CheckedAsset 'https://github.com/ggml-org/llama.cpp/releases/download/b13368/llama-b13368-bin-win-cpu-x64.zip' 'llama-b13368-bin-win-cpu-x64.zip' '6ddc1b22f4d41c191097cb1474e6ccc64d76f006c2b178cb04c61e64cddc103f'
$cpu = Join-Path $Directory 'cpu'
if (!(Test-Path -LiteralPath $cpu)) { Expand-Archive -LiteralPath $zip -DestinationPath $cpu }
if (!(Test-Path -LiteralPath "$cpu/llama-server.exe")) { throw 'Incomplete llama.cpp installation. Choose an empty directory.' }
$null = Get-CheckedAsset 'https://huggingface.co/Qwen/Qwen3-0.6B-GGUF/resolve/23749fefcc72300e3a2ad315e1317431b06b590a/Qwen3-0.6B-Q8_0.gguf' 'Qwen3-0.6B-Q8_0.gguf' '9465e63a22add5354d9bb4b99e90117043c7124007664907259bd16d043bb031'
Write-Output "Ready in $Directory"
