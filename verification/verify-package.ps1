$ErrorActionPreference = 'Stop'
$kit = Split-Path $PSScriptRoot -Parent
$source = Join-Path $kit 'artifacts/packages'
$package = Join-Path $kit 'artifacts/com.cianjs.npc-autonomy'
$dir = Join-Path $kit ('artifacts/consumer-' + [Guid]::NewGuid().ToString('N'))
$version = (Get-Content -LiteralPath "$package/package.json" -Raw | ConvertFrom-Json).version
New-Item -ItemType Directory -Path $dir | Out-Null
foreach ($file in 'Sports.csproj','Program.cs') {
    Copy-Item -LiteralPath "$kit/samples/Ports/Sports/$file" -Destination $dir
}
if (!(Test-Path -LiteralPath "$source/CianJS.Npc.Autonomy.$version.nupkg")) { throw 'Package version mismatch' }
$timer = [Diagnostics.Stopwatch]::StartNew()
dotnet restore "$dir/Sports.csproj" --source $source --packages "$dir/cache" -warnaserror -v:q
if ($LASTEXITCODE) { throw 'Local restore failed' }
dotnet build "$dir/Sports.csproj" --no-restore -c Release -warnaserror -v:q
if ($LASTEXITCODE) { throw 'Consumer did not build' }
$out = "$dir/bin/Release/net11.0"
$hash = (Get-FileHash -LiteralPath "$package/Npc.Autonomy.dll").Hash
if ($hash -ne (Get-FileHash -LiteralPath "$out/Npc.Autonomy.dll").Hash) { throw 'Wrong DLL' }
$files = @("$out/Npc.Autonomy.dll") + @(Get-ChildItem -Path "$kit/src/Npc.Autonomy/bin/Release/net10.0/Npc.*.dll" -Name |
    ForEach-Object { "$kit/src/Npc.Autonomy/bin/Release/net10.0/$_" })
$client = "$kit/artifacts/com.cianjs.npc-local-llm/Npc.LocalLlm.dll"
if (Test-Path -LiteralPath $client) { $files += $client }
foreach ($file in $files) {
    $pe = [System.Reflection.PortableExecutable.PEReader]::new([IO.File]::OpenRead($file))
    try {
        $entry = $pe.ReadDebugDirectory() | Where-Object Type -eq CodeView
        if (!$pe.ReadCodeViewDebugDirectoryData($entry).Path.StartsWith('/_/')) { throw 'Unmapped debug path' }
    } finally { $pe.Dispose() }
}
Write-Output "DEBUG_PATH_PASS count=$($files.Count)"
dotnet "$out/Sports.dll"
if ($LASTEXITCODE) { throw 'Sports scenario failed' }
Write-Output "PACKAGE_PASS version=$version sha256=$hash install_build_run_ms=$($timer.ElapsedMilliseconds)"
