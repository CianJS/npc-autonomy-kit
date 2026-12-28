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
$worker = 'PacedWorker.csproj','Program.cs','Native.cs','PacedModel.cs'
foreach ($file in $worker) {
    $entries["tools/PacedWorker/$file"] = "tools/PacedWorker/$file"
}
# A file added to the worker later must not be left out of the ZIP unnoticed.
$present = @(git -C $kit ls-files --cached --others --exclude-standard -- tools/PacedWorker | Sort-Object -Unique)
if ($LASTEXITCODE -or (Compare-Object $present @($worker | ForEach-Object { "tools/PacedWorker/$_" }))) {
    throw "Worker files differ from the list above: $($present -join ', ')"
}
foreach ($module in 'Autonomy','Decision','Emotion','Execution','Memory','Relationship','Persistence') {
    $project = if ($module -eq 'Persistence') { 'Persistence' } else { 'Autonomy' }
    $entries["Modules/net10.0/Npc.$module.dll"] = "src/Npc.$project/bin/Release/net10.0/Npc.$module.dll"
}
$dlls = [ordered]@{}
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
    # Unity, NuGet and the ZIP must carry one and the same DLL.
    $dlls[$name] = (Get-FileHash -LiteralPath "$kit/artifacts/$package/$name.dll").Hash.ToLowerInvariant()
    $zip = [IO.Compression.ZipFile]::OpenRead("$stage/$nuget")
    try {
        $stream = $zip.GetEntry("lib/netstandard2.1/$name.dll").Open()
        try { $hash = (Get-FileHash -InputStream $stream).Hash } finally { $stream.Dispose() }
        $reader = [IO.StreamReader]::new($zip.GetEntry("CianJS.$name.nuspec").Open())
        try { $spec = [xml]$reader.ReadToEnd() } finally { $reader.Dispose() }
    } finally { $zip.Dispose() }
    $needs = $spec.SelectSingleNode("//*[local-name()='dependency' and @id='CianJS.Npc.Autonomy']")
    if ($hash -ne $dlls[$name] -or $spec.package.metadata.version -ne $version -or
        ($package -eq $client -and $needs.version -ne $version)) { throw "Wrong DLL, version or dependency in $nuget" }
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

# What these files were built from. A commit alone is not enough when the checkout has local changes.
$scope = 'src','tools','docs/install.md','LICENSE.md','global.json'
[string[]]$sources = git -C $kit -c core.quotepath=off ls-files --cached --others --exclude-standard -- $scope |
    Sort-Object -Unique | Where-Object { Test-Path -LiteralPath "$kit/$_" }
if ($LASTEXITCODE -or !$sources) { throw 'Cannot list the source files' }
[Array]::Sort($sources, [StringComparer]::Ordinal)
$manifest = foreach ($file in $sources) { "$((Get-FileHash -LiteralPath "$kit/$file").Hash.ToLowerInvariant())  $file" }
[IO.File]::WriteAllText("$out/SOURCE.sha256", ($manifest -join "`n") + "`n")
$commit = git -C $kit rev-parse HEAD
if ($LASTEXITCODE) { throw 'Missing commit' }
$changes = @(git -C $kit status --porcelain -- $scope)
if ($LASTEXITCODE) { throw 'Cannot read the checkout status' }
$receipt = [ordered]@{
    version = $version
    baseCommit = $commit
    localChanges = $changes.Count -ne 0
    sourceFiles = $sources.Count
    sourceManifestSha256 = (Get-FileHash -LiteralPath "$out/SOURCE.sha256").Hash.ToLowerInvariant()
    dllSha256 = $dlls
}
[IO.File]::WriteAllText("$out/BUILD.json", ($receipt | ConvertTo-Json).Replace("`r`n", "`n") + "`n")
$assets += 'SOURCE.sha256','BUILD.json'

$checksums = foreach ($file in $assets) {
    "$((Get-FileHash -LiteralPath "$out/$file").Hash.ToLowerInvariant())  $file"
}
[IO.File]::WriteAllText("$out/SHA256SUMS", ($checksums -join "`n") + "`n")
$checksums
Write-Output "RELEASE_PACK_PASS version=$version files=$($entries.Count) commit=$commit local_changes=$($receipt.localChanges) source=$($receipt.sourceManifestSha256)"
