# Windows x64. Only this opt-in setup step requires internet access.
param([string]$Directory, [switch]$Conversation)
$ErrorActionPreference = 'Stop'
$spec = & "$PSScriptRoot/LocalModel.ps1" -Conversation:$Conversation
if (!$Directory) { $Directory = "$env:LOCALAPPDATA/CianJS/NpcAutonomy/$($spec.Folder)" }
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
if ($Conversation) {
    $null = Get-CheckedAsset 'https://huggingface.co/kakaocorp/kanana-1.5-2.1b-instruct-2505/raw/7df4bc35ccd610e451809d7106e1c3cf82bfd44c/LICENSE' 'Kanana-1.5-LICENSE.txt' 'd1ee81266b96305cdec883e60fad804aa1d04b4698dccb5942ca51816b10df57'
}
$null = Get-CheckedAsset "$($spec.Url)/$($spec.File)" $spec.File $spec.Sha
Write-Output "Ready in $Directory"
