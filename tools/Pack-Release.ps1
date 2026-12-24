# PowerShell 7. Run after a Release solution build in a Git checkout.
$ErrorActionPreference = 'Stop'
$kit = Split-Path $PSScriptRoot -Parent
$epoch = git -C $kit log -1 --format=%ct
if ($LASTEXITCODE -or !$epoch) { throw 'Missing commit timestamp' }
$timestamp = [DateTimeOffset]::FromUnixTimeSeconds([long]$epoch)
$core = 'com.cianjs.npc-autonomy'
$client = 'com.cianjs.npc-local-llm'
$version = (Get-Content -LiteralPath "$kit/artifacts/$core/package.json" -Raw | ConvertFrom-Json).version
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw 'Expected a stable package version' }
$out = Join-Path $kit "artifacts/release/$version"
$null = New-Item -ItemType Directory -Force -Path $out,"$kit/artifacts/packages"
# Incremental pack can reuse a .nupkg produced with different timestamp settings.
$stage = Join-Path $kit ('artifacts/pack-' + [Guid]::NewGuid().ToString('N'))
$bundle = "NPC-Autonomy-Kit-$version.zip"
$assets = @($bundle)

# List every shipping file explicitly. The build directory also contains logs and test saves.
$entries = [ordered]@{
    'README.md' = 'docs/install.md'
    'LICENSE.md' = 'LICENSE.md'
}
foreach ($script in 'Install-LocalModel','LocalModel','Start-LocalModel','Start-AdaptiveModel') {
    $entries["tools/$script.ps1"] = "tools/$script.ps1"
}
# Source only. Users build this optional worker themselves.
foreach ($file in 'PacedWorker.csproj','Program.cs','Native.cs','PacedModel.cs') {
    $entries["tools/PacedWorker/$file"] = "tools/PacedWorker/$file"
}
foreach ($module in 'Autonomy','Decision','Emotion','Execution','Memory','Relationship','Persistence') {
    $project = if ($module -eq 'Persistence') { 'Persistence' } else { 'Autonomy' }
    $entries["Modules/net10.0/Npc.$module.dll"] = "src/Npc.$project/bin/Release/net10.0/Npc.$module.dll"
}
foreach ($package in $core,$client) {
    $name = if ($package -eq $core) { 'Npc.Autonomy' } else { 'Npc.LocalLlm' }
    $manifest = Get-Content -LiteralPath "$kit/artifacts/$package/package.json" -Raw | ConvertFrom-Json
    if ($manifest.name -ne $package -or $manifest.version -ne $version -or $manifest.license -ne 'MIT' -or
        ($package -eq $client -and $manifest.dependencies.$core -ne $version)) {
        throw "Invalid package manifest for $name"
    }
    foreach ($file in "$name.dll",'package.json','LICENSE.md') {
        foreach ($path in $file,"$file.meta") {
            $entries["Packages/$package/$path"] = "artifacts/$package/$path"
        }
    }
    dotnet pack "$kit/src/$name" -c Release --no-build -warnaserror -p:DeterministicTimestamp=$epoch -o $stage
    if ($LASTEXITCODE) { throw "Cannot pack $name" }
    $nuget = "CianJS.$name.$version.nupkg"
    Copy-Item -LiteralPath "$stage/$nuget" -Destination $out
    Move-Item -LiteralPath "$stage/$nuget" -Destination "$kit/artifacts/packages/$nuget" -Force
    $assets += $nuget
}
Remove-Item -LiteralPath $stage

$zip = [IO.Compression.ZipArchive]::new([IO.File]::Create("$out/$bundle"), 'Create')
try {
    foreach ($item in $entries.GetEnumerator()) {
        $entry = $zip.CreateEntry($item.Key)
        $entry.LastWriteTime = $timestamp
        $stream = $entry.Open()
        try { $stream.Write([IO.File]::ReadAllBytes("$kit/$($item.Value)")) } finally { $stream.Dispose() }
    }
} finally { $zip.Dispose() }

$zip = [IO.Compression.ZipFile]::OpenRead("$out/$bundle")
try {
    foreach ($item in $entries.GetEnumerator()) {
        $stream = $zip.GetEntry($item.Key).Open()
        try { $hash = (Get-FileHash -InputStream $stream).Hash } finally { $stream.Dispose() }
        if ($hash -ne (Get-FileHash -LiteralPath "$kit/$($item.Value)").Hash) { throw "Bad ZIP entry $($item.Key)" }
    }
} finally { $zip.Dispose() }

$checksums = foreach ($file in $assets) {
    "$((Get-FileHash -LiteralPath "$out/$file").Hash.ToLowerInvariant())  $file"
}
[IO.File]::WriteAllText("$out/SHA256SUMS", ($checksums -join "`n") + "`n")
$checksums
Write-Output "RELEASE_PACK_PASS version=$version files=$($entries.Count)"
