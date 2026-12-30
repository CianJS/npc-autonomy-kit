#requires -Version 7.0
param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [ValidateSet('Unity','Godot','Unreal')][string[]]$Engine = @('Unity','Godot','Unreal'),
    [switch]$IncludeUnityModel
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$lib = "$root/integrations/Shared/bin/Release/netstandard2.1"
$manifest = Get-Content -LiteralPath "$root/src/Npc.Autonomy/Unity/package.json" -Raw | ConvertFrom-Json -AsHashtable
$version = $manifest.version
# ZIP's earliest date also works in source downloads without Git metadata.
$timestamp = [DateTimeOffset]::FromUnixTimeSeconds(315532800)
if (Test-Path -LiteralPath "$root/.git") {
    $epoch = git -C $root log -1 --format=%ct
    if ($LASTEXITCODE -or !$epoch) { throw 'Missing commit timestamp.' }
    $timestamp = [DateTimeOffset]::FromUnixTimeSeconds([long]$epoch)
}
$destination = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
if ((Test-Path -LiteralPath $destination) -and (Get-ChildItem -LiteralPath $destination -Force)) {
    throw 'Choose an empty output directory.'
}
$null = [IO.Directory]::CreateDirectory($destination)
dotnet build "$root/integrations/Shared/Npc.Engine.csproj" -c Release -warnaserror -p:ContinuousIntegrationBuild=true
if ($LASTEXITCODE) { throw 'Portable component build failed.' }
foreach ($dll in 'Npc.Autonomy','Npc.Engine') {
    $actual = [Reflection.AssemblyName]::GetAssemblyName("$lib/$dll.dll")
    if ($actual.Name -cne $dll -or $actual.Version.ToString(3) -cne $version) { throw "Mismatched $dll" }
}

function Copy-EngineLibraries([string]$Directory) {
    $null = [IO.Directory]::CreateDirectory($Directory)
    Copy-Item -LiteralPath "$lib/Npc.Autonomy.dll","$lib/Npc.Engine.dll" -Destination $Directory
}

function Write-AdapterZip([string]$Source, [string]$Path) {
    [string[]]$files = [IO.Directory]::GetFiles($Source, '*', 'AllDirectories')
    [Array]::Sort($files, [StringComparer]::Ordinal)
    $zip = [IO.Compression.ZipFile]::Open($Path, 'Create')
    try {
        foreach ($file in $files) {
            $entry = $zip.CreateEntry([IO.Path]::GetRelativePath($Source,$file).Replace('\','/'))
            $entry.LastWriteTime = $timestamp
            $stream = $entry.Open()
            try { $stream.Write([IO.File]::ReadAllBytes($file)) } finally { $stream.Dispose() }
        }
    } finally { $zip.Dispose() }
}

function Add-PackageMetadata([string]$Package) {
    $source = "$root/src/Npc.Autonomy/Unity"
    foreach ($name in 'package.json','LICENSE.md','Npc.Autonomy.dll') {
        Copy-Item -LiteralPath "$source/$name.meta" -Destination $Package
    }
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        foreach ($entry in @(Get-ChildItem -LiteralPath $Package -Recurse | Where-Object { $_.Extension -ne '.meta' })) {
            if (Test-Path -LiteralPath ($entry.FullName + '.meta')) { continue }
            $relative = [IO.Path]::GetRelativePath($Package,$entry.FullName).Replace('\','/')
            $bytes = [Text.Encoding]::UTF8.GetBytes($manifest.name + '/' + $relative)
            $guid = [BitConverter]::ToString($sha.ComputeHash($bytes),0,16).Replace('-','').ToLowerInvariant()
            $lines = @('fileFormatVersion: 2',"guid: $guid")
            if ($entry.Extension -eq '.dll') {
                $lines += Get-Content -LiteralPath "$source/Npc.Autonomy.dll.meta" | Select-Object -Skip 2
            } elseif ($entry.PSIsContainer) {
                $lines += 'folderAsset: yes'
            }
            Set-Content -LiteralPath ($entry.FullName + '.meta') -Value $lines -Encoding utf8NoBOM
        }
    } finally { $sha.Dispose() }
}

function Write-UnityArchive([string]$Folder, [string]$Name) {
    $package = "$Folder/package"
    foreach ($item in @((Get-Item -LiteralPath $package)) + @(Get-ChildItem -LiteralPath $package -Recurse)) {
        $item.LastWriteTimeUtc = $timestamp.UtcDateTime
    }
    # Do not embed the build account or the wall clock in the UPM archive.
    $tarOptions = if ((tar --version) -match 'bsdtar') {
        '--uid','0','--gid','0','--numeric-owner','--options','gzip:!timestamp'
    } else {
        '--owner=0','--group=0','--numeric-owner','--sort=name'
    }
    tar --format=ustar @tarOptions -czf "$destination/$Name-$version.tgz" -C $Folder package
    if ($LASTEXITCODE) { throw 'Unity archive creation failed.' }
}

$work = Join-Path ([IO.Path]::GetTempPath()) ('nak-pack-' + [Guid]::NewGuid().ToString('N'))
$stage = (New-Item -ItemType Directory -Path $work).FullName
try {
    if ($Engine -contains 'Godot' -or ($IncludeUnityModel -and $Engine -contains 'Unity')) {
        dotnet build "$root/src/Npc.LocalLlm" -c Release -warnaserror -p:ContinuousIntegrationBuild=true
        if ($LASTEXITCODE) { throw 'Optional dialogue adapter build failed.' }
    }
    if ($Engine -contains 'Unity') {
        $upm = "$stage/package"
        Copy-EngineLibraries $upm
        Copy-Item -LiteralPath "$root/integrations/Unity/Runtime","$root/integrations/Unity/Editor" -Recurse -Destination $upm
        Copy-Item -LiteralPath "$root/LICENSE.md","$root/integrations/Unity/README.md" -Destination $upm
        $manifest.dependencies = [ordered]@{ 'com.unity.nuget.newtonsoft-json' = '3.2.1'; 'com.unity.modules.imgui' = '1.0.0' }
        $manifest | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath "$upm/package.json" -Encoding utf8NoBOM
        Add-PackageMetadata $upm
        Write-UnityArchive $stage $manifest.name
        if ($IncludeUnityModel) {
            $client = 'com.cianjs.npc-local-llm'
            $local = (New-Item -ItemType Directory -Path "$stage/local/package").FullName
            foreach ($name in 'LICENSE.md','package.json','Npc.LocalLlm.dll') {
                $file = "$root/artifacts/$client/$name"
                Copy-Item -LiteralPath $file,"$file.meta" -Destination $local
            }
            Write-UnityArchive "$stage/local" $client
        }
    }
    if ($Engine -contains 'Godot') {
        $addon = "$stage/godot/addons/npc_autonomy"
        Copy-EngineLibraries "$addon/lib"
        Copy-Item -LiteralPath "$root/src/Npc.LocalLlm/bin/Release/netstandard2.1/Npc.LocalLlm.dll" -Destination "$addon/lib"
        foreach ($name in 'NpcAutonomy.props','NpcBridge.cs','NpcLocalModel.cs','npc_action.gd','npc_memory.gd',
            'npc_influence.gd','npc_dialogue.gd','autonomous_npc.gd','README.md') {
            Copy-Item -LiteralPath "$root/integrations/Godot/addons/npc_autonomy/$name" -Destination $addon
        }
        Copy-Item -LiteralPath "$root/integrations/Serialization/ProfileJson.cs","$root/LICENSE.md" -Destination $addon
        foreach ($script in Get-ChildItem -LiteralPath $addon -File | Where-Object Extension -in '.gd','.cs') {
            Copy-Item -LiteralPath "$root/integrations/Godot/addons/npc_autonomy/$($script.Name).uid" -Destination $addon
        }
        Write-AdapterZip "$stage/godot" "$destination/NpcAutonomy-Godot-$version.zip"
    }
    if ($Engine -contains 'Unreal') {
        $plugin = "$stage/unreal/NpcAutonomy"
        Copy-EngineLibraries "$plugin/Tools/lib"
        $files = @(
            'NpcAutonomy.uplugin','README.md','Build-Native.ps1',
            'Source/NpcAutonomy/NpcAutonomy.Build.cs','Source/NpcAutonomy/Public/NpcAutonomyComponent.h',
            'Source/NpcAutonomy/Private/NpcAutonomyComponent.cpp','Source/NpcAutonomy/Private/NakApi.h'
        )
        foreach ($relative in $files) {
            $null = [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName("$plugin/$relative"))
            Copy-Item -LiteralPath "$root/integrations/Unreal/NpcAutonomy/$relative" -Destination "$plugin/$relative"
        }
        foreach ($relative in 'Native/NpcAutonomyNative.csproj','Native/Exports.cs','Serialization/ProfileJson.cs') {
            $null = [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName("$plugin/Tools/$relative"))
            Copy-Item -LiteralPath "$root/integrations/$relative" -Destination "$plugin/Tools/$relative"
        }
        Copy-Item -LiteralPath "$root/LICENSE.md" -Destination $plugin
        Write-AdapterZip "$stage/unreal" "$destination/NpcAutonomy-Unreal-$version.zip"
    }
    Get-ChildItem -LiteralPath $destination -File | Sort-Object Name | ForEach-Object {
        (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant() + '  ' + $_.Name
    } | Set-Content -LiteralPath "$destination/SHA256SUMS" -Encoding ascii
    Get-Content -LiteralPath "$destination/SHA256SUMS"
} finally {
    if ((Resolve-Path -LiteralPath $stage).ProviderPath -ceq $stage -and
        [IO.Path]::GetFullPath($work) -ceq $stage -and
        !(Get-Item -LiteralPath $stage).LinkType -and
        !(Get-ChildItem -LiteralPath $stage -Recurse -Force -Attributes ReparsePoint)) {
        Remove-Item -LiteralPath $stage -Recurse
    }
}
