#requires -Version 7.0
param(
    [switch]$Native,
    [string]$Work = (Join-Path ([IO.Path]::GetTempPath()) ('nak-adapters-' + [Guid]::NewGuid().ToString('N')))
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$work = (New-Item -ItemType Directory -Path $Work).FullName
$dir = "$work/packages"
$unpacked = "$work/install"
$consumer = "$work/game"
$version = (Get-Content "$root/src/Npc.Autonomy/Unity/package.json" -Raw | ConvertFrom-Json).version
Write-Output "Checking adapter packages in $work"
& "$root/tools/Pack-EngineAdapters.ps1" -OutputDirectory $dir -IncludeUnityModel
$clientPackage = "com.cianjs.npc-local-llm-$version.tgz"
$names = @("com.cianjs.npc-autonomy-$version.tgz",$clientPackage,"NpcAutonomy-Godot-$version.zip","NpcAutonomy-Unreal-$version.zip")
if (Compare-Object ($names + 'SHA256SUMS') @(Get-ChildItem -LiteralPath $dir -Name)) { throw 'Unexpected package set.' }
$hashes = Get-Content -LiteralPath "$dir/SHA256SUMS"
$stamp = if (Test-Path -LiteralPath "$root/.git") {
    [DateTimeOffset]::FromUnixTimeSeconds([long](git -C $root log -1 --format=%ct)).UtcDateTime
} else { [datetime]::new(1980,1,1) }
# ZIP stores wall time in two-second intervals.
$zipTime = $stamp.AddSeconds(-($stamp.Second % 2))
$null = [IO.Directory]::CreateDirectory($unpacked)
foreach ($name in $names) {
    $hash = (Get-FileHash -LiteralPath "$dir/$name").Hash.ToLowerInvariant()
    if ($hashes -cnotcontains "$hash  $name") { throw "Wrong digest for $name" }
    if ($name.EndsWith('.tgz')) {
        [byte[]]$header = Get-Content -LiteralPath "$dir/$name" -AsByteStream -TotalCount 8
        if ([BitConverter]::ToUInt32($header,4) -ne 0) { throw 'UPM gzip header contains the build time.' }
        $folder = if ($name -eq $clientPackage) { [IO.Directory]::CreateDirectory("$unpacked/local").FullName } else { $unpacked }
        tar -xzf "$dir/$name" -C $folder
        if ($LASTEXITCODE) { throw 'Failed to unpack UPM package.' }
        if (Get-ChildItem -LiteralPath "$folder/package" -Recurse -File | Where-Object LastWriteTimeUtc -ne $stamp) {
            throw 'Unexpected UPM entry timestamp.'
        }
    } else {
        $zip = [IO.Compression.ZipFile]::OpenRead("$dir/$name")
        try {
            if ($zip.Entries | Where-Object { $_.LastWriteTime.DateTime -ne $zipTime }) {
                throw "Unexpected ZIP entry timestamp in $name."
            }
        } finally { $zip.Dispose() }
        [IO.Compression.ZipFile]::ExtractToDirectory("$dir/$name",$unpacked)
    }
}
$upm = "$unpacked/package"
$addon = "$unpacked/addons/npc_autonomy"
$plugin = "$unpacked/NpcAutonomy"
$manifest = Get-Content -LiteralPath "$upm/package.json" -Raw | ConvertFrom-Json
$descriptor = Get-Content -LiteralPath "$plugin/NpcAutonomy.uplugin" -Raw | ConvertFrom-Json
if ($manifest.version -cne $version -or $manifest.name -cne 'com.cianjs.npc-autonomy' -or
    $manifest.dependencies.'com.unity.nuget.newtonsoft-json' -cne '3.2.1' -or
    $manifest.dependencies.'com.unity.modules.imgui' -cne '1.0.0' -or $descriptor.VersionName -cne $version) {
    throw 'Adapter versions or UPM dependency mismatch.'
}
$guids = @{}
foreach ($entry in Get-ChildItem -LiteralPath $upm -Recurse | Where-Object Extension -ne '.meta') {
    $meta = Get-Content -LiteralPath ($entry.FullName + '.meta') -Raw
    if ($meta -notmatch '(?m)^guid: ([a-f0-9]{32})\r?$' -or $guids.ContainsKey($Matches[1])) {
        throw "Invalid or duplicate metadata for $entry"
    }
    $guids.Add($Matches[1], $entry.Name)
}
foreach ($entry in "$upm/Runtime/AutonomousNpc.cs","$upm/Editor/NpcLinker.cs","$addon/autonomous_npc.gd",
    "$upm/Runtime/NpcDialogue.cs","$upm/Runtime/NpcProfile.cs","$upm/Runtime/NpcActionRelay.cs",
    "$upm/Runtime/NpcBubble.cs","$upm/Runtime/NpcDialoguePanel.cs","$upm/Runtime/NpcLocalModel.cs",
    "$upm/Editor/NpcInspectors.cs","$addon/npc_dialogue.gd","$addon/npc_influence.gd","$addon/NpcLocalModel.cs",
    "$addon/NpcBridge.cs","$addon/NpcAutonomy.props","$plugin/Source/NpcAutonomy/Public/NpcAutonomyComponent.h",
    "$plugin/Source/NpcAutonomy/Private/NpcAutonomyComponent.cpp","$plugin/Tools/Native/Exports.cs") {
    if (!(Test-Path -LiteralPath $entry -PathType Leaf)) { throw "Missing $entry" }
}
$client = "$addon/lib/Npc.LocalLlm.dll"
$local = "$unpacked/local/package"
$modelInfo = Get-Content -Raw -LiteralPath "$local/package.json" | ConvertFrom-Json
if ($modelInfo.name -cne 'com.cianjs.npc-local-llm' -or $modelInfo.version -cne $version -or
    $modelInfo.dependencies.'com.cianjs.npc-autonomy' -cne $version -or
    (Get-FileHash "$local/Npc.LocalLlm.dll").Hash -cne (Get-FileHash $client).Hash) {
    throw 'Optional UPM client does not match this kit.'
}
if (([Reflection.AssemblyName]::GetAssemblyName($client)).Version.ToString(3) -cne $version -or
    (Get-FileHash $client).Hash -cne (Get-FileHash "$root/src/Npc.LocalLlm/bin/Release/netstandard2.1/Npc.LocalLlm.dll").Hash) {
    throw 'Mismatched Godot conversation client.'
}
foreach ($package in $upm,$local,$addon,$plugin) {
    if ((Get-FileHash -LiteralPath "$package/LICENSE.md").Hash -ne (Get-FileHash -LiteralPath "$root/LICENSE.md").Hash) {
        throw 'License mismatch.'
    }
}
foreach ($dll in 'Npc.Autonomy.dll','Npc.Engine.dll') {
    $reference = (Get-FileHash -LiteralPath "$root/integrations/Shared/bin/Release/netstandard2.1/$dll").Hash
    foreach ($folder in $upm,"$addon/lib","$plugin/Tools/lib") {
        if ((Get-FileHash -LiteralPath "$folder/$dll").Hash -cne $reference) { throw "$dll differs in $folder" }
    }
    Write-Output "SAME_BINARY packages=3 dll=$dll sha256=$reference"
}
if (Get-ChildItem -LiteralPath $unpacked -File -Recurse | Where-Object { $_.Extension -in '.gguf','.pdb','.log','.user','.exe' }) {
    throw 'Unexpected development or model file.'
}
$null = [IO.Directory]::CreateDirectory($consumer)
foreach ($name in 'EngineAdapters.csproj','Program.cs','GameplayProbe.cs','CrowdProbe.cs','DialogueProbe.cs','Games.txt') {
    Copy-Item -LiteralPath "$PSScriptRoot/EngineAdapters/$name" -Destination $consumer
}
$previous = $env:NUGET_PACKAGES
try {
    $env:NUGET_PACKAGES = "$work/nuget"
    dotnet run --project "$consumer/EngineAdapters.csproj" -c Release "-p:KitLib=$upm" -p:TreatWarningsAsErrors=true
    if ($LASTEXITCODE) { throw 'Consumer behavior failed.' }
    if ($Native) {
        & "$plugin/Build-Native.ps1"
        $include = "$plugin/Source/NpcAutonomy/Private"
        $source = "$PSScriptRoot/NativeComponent/main.cpp"
        $app = "$consumer/native-test"
        if ($IsWindows) {
            $lib = "$plugin/Binaries/ThirdParty/Win64/NpcAutonomyNative.dll"
            $app += '.exe'
            cl.exe /std:c++17 /EHsc /utf-8 "/I$include" $source "/Fo$consumer/test.obj" "/Fe$app"
        } elseif ($IsLinux) {
            $lib = "$plugin/Binaries/ThirdParty/Linux/libNpcAutonomyNative.so"
            clang++ -std=c++17 -Wall -Wextra -Werror "-I$include" $source -ldl -o $app
        } else {
            $lib = "$plugin/Binaries/ThirdParty/Mac/libNpcAutonomyNative.dylib"
            clang++ -std=c++17 -Wall -Wextra -Werror "-I$include" $source -o $app
        }
        if ($LASTEXITCODE) { throw 'C++ consumer build failed.' }
        & $app $lib "$consumer/Games.txt"
        if ($LASTEXITCODE) { throw 'Native ABI check failed.' }
    }
} finally { $env:NUGET_PACKAGES = $previous }
Write-Output "ENGINE_PACKAGES_PASS version=$version native=$Native"
