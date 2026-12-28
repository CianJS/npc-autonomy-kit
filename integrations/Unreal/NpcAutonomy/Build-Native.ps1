#requires -Version 7.0
$ErrorActionPreference = 'Stop'
$architecture = [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture.ToString()
if ($IsWindows -and $architecture -eq 'X64') {
    $rid = 'win-x64'; $platform = 'Win64'; $name = 'NpcAutonomyNative.dll'
} elseif ($IsLinux -and $architecture -eq 'X64') {
    $rid = 'linux-x64'; $platform = 'Linux'; $name = 'libNpcAutonomyNative.so'
} elseif ($IsMacOS -and $architecture -eq 'Arm64') {
    $rid = 'osx-arm64'; $platform = 'Mac'; $name = 'libNpcAutonomyNative.dylib'
} else {
    throw 'Build the native library on Windows x64, Linux x64 or macOS arm64.'
}
$kit = "$PSScriptRoot/Tools"
if (!(Test-Path -LiteralPath "$kit/lib/Npc.Engine.dll")) {
    throw 'Run this script from the extracted Unreal adapter package.'
}
$work = Join-Path ([IO.Path]::GetTempPath()) ('nak-native-' + [Guid]::NewGuid().ToString('N'))
$output = (New-Item -ItemType Directory -Path $work).FullName
try {
    dotnet publish "$kit/Native/NpcAutonomyNative.csproj" -c Release -r $rid -warnaserror "-p:KitLib=$kit/lib" --artifacts-path "$output/artifacts" -o "$output/publish"
    if ($LASTEXITCODE) { throw "Native AOT build failed for $rid" }
    $suffix = [IO.Path]::GetExtension($name)
    $files = @(Get-ChildItem -LiteralPath "$output/publish" -File | Where-Object { $_.Name -in "NpcAutonomyNative$suffix","libNpcAutonomyNative$suffix" })
    if ($files.Count -ne 1) { throw "Expected a single native $suffix output." }
    $target = "$PSScriptRoot/Binaries/ThirdParty/$platform"
    $null = [IO.Directory]::CreateDirectory($target)
    Copy-Item -LiteralPath $files[0].FullName -Destination "$target/$name"
    Get-FileHash -LiteralPath "$target/$name" -Algorithm SHA256
} finally {
    if ((Resolve-Path -LiteralPath $output).ProviderPath -ceq $output -and
        [IO.Path]::GetFullPath($work) -ceq $output -and
        !(Get-Item -LiteralPath $output).LinkType -and
        !(Get-ChildItem -LiteralPath $output -Recurse -Force -Attributes ReparsePoint)) {
        # SDK intermediate files include dot-prefixed generated C# on Unix.
        Remove-Item -LiteralPath $output -Recurse -Force
    }
}
