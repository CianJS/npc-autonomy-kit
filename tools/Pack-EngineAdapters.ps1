#requires -Version 7.0
param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [ValidateSet('Unity','Godot','Unreal')][string[]]$Engine = @('Unity','Godot','Unreal')
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$lib = "$root/integrations/Shared/bin/Release/netstandard2.1"
$manifest = Get-Content -LiteralPath "$root/src/Npc.Autonomy/Unity/package.json" -Raw | ConvertFrom-Json -AsHashtable
$version = $manifest.version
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

$work = Join-Path ([IO.Path]::GetTempPath()) ('nak-pack-' + [Guid]::NewGuid().ToString('N'))
$stage = (New-Item -ItemType Directory -Path $work).FullName
try {
    if ($Engine -contains 'Unity') {
        $upm = "$stage/package"
        Copy-EngineLibraries $upm
        Copy-Item -LiteralPath "$root/integrations/Unity/Runtime","$root/integrations/Unity/Editor" -Recurse -Destination $upm
        Copy-Item -LiteralPath "$root/LICENSE.md","$root/integrations/Unity/README.md" -Destination $upm
        $manifest.dependencies = @{ 'com.unity.nuget.newtonsoft-json' = '3.2.1' }
        $manifest | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath "$upm/package.json" -Encoding utf8NoBOM
        Add-PackageMetadata $upm
        tar -czf "$destination/$($manifest.name)-$version.tgz" -C $stage package
        if ($LASTEXITCODE) { throw 'Unity archive creation failed.' }
    }
    if ($Engine -contains 'Godot') {
        $addon = "$stage/godot/addons/npc_autonomy"
        Copy-EngineLibraries "$addon/lib"
        foreach ($name in 'NpcAutonomy.props','NpcBridge.cs','npc_action.gd','npc_memory.gd','autonomous_npc.gd','README.md') {
            Copy-Item -LiteralPath "$root/integrations/Godot/addons/npc_autonomy/$name" -Destination $addon
        }
        Copy-Item -LiteralPath "$root/integrations/Serialization/ProfileJson.cs","$root/LICENSE.md" -Destination $addon
        foreach ($script in Get-ChildItem -LiteralPath $addon -File | Where-Object Extension -in '.gd','.cs') {
            Copy-Item -LiteralPath "$root/integrations/Godot/addons/npc_autonomy/$($script.Name).uid" -Destination $addon
        }
        [IO.Compression.ZipFile]::CreateFromDirectory("$stage/godot","$destination/NpcAutonomy-Godot-$version.zip")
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
        [IO.Compression.ZipFile]::CreateFromDirectory("$stage/unreal","$destination/NpcAutonomy-Unreal-$version.zip")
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
