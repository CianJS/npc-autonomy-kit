#!/usr/bin/env bash
# Every host is built in its own empty directory. No checkout or shared project is referenced.
set -euo pipefail
cd "$(dirname "$0")/.."
flavor=${1:-portable}
tfm=${2:-net10.0}
case "$tfm" in net10.0|net11.0) ;; *) exit 2 ;; esac
case "$flavor" in
    portable) lib=artifacts/com.cianjs.npc-autonomy ;;
    modular) lib=src/Npc.Autonomy/bin/Release/net10.0 ;;
    *) exit 2 ;;
esac
work=$(mktemp -d)
trap 'rm -rf -- "$work"' EXIT
sources() {
    find src -type d \( -name bin -o -name obj \) -prune -o -type f -print0 |
        LC_ALL=C sort -z | xargs -0 sha256sum
}
sha256sum -c verification/core-before.sha256
for required in Cafe Rpg Survival Strategy Life Sports; do
    test -s "samples/Ports/$required/Program.cs" || { echo "Missing port: $required"; exit 1; }
done
sources > "$work/before"
dotnet build src/Npc.Autonomy -c Release -warnaserror -p:RestoreLockedMode=true -v:q
(cd "$lib" && sha256sum Npc.*.dll) > "$work/hashes"
cat "$work/hashes"
if [[ "$flavor" == portable ]]; then
    test "$(wc -l < "$work/hashes")" -eq 1
    # Exercise the shipped netstandard2.1 code paths with the engine-independent tests.
    dest="$work/tests"
    mkdir -p "$dest/lib"
    cp "$lib/Npc.Autonomy.dll" "$dest/lib/"
    cp global.json tests/Npc.Decision.Tests/{Agent,Conversation,Decider,Dialogue,Experience,Integrity,Memory,Recollection,State}Tests.cs "$dest/"
    cp tests/Npc.Decision.Tests/agent-v1.json "$dest/"
    sed -e "s|<TargetFramework>net10.0|<TargetFramework>$tfm|" \
        -e '/<ProjectReference /d' -e '/<None Update="NPC-\|<None Update="cases\./d' \
        -e 's|</Project>|  <ItemGroup><Reference Include="lib/Npc.Autonomy.dll" /></ItemGroup></Project>|' \
        tests/Npc.Decision.Tests/Npc.Decision.Tests.csproj > "$dest/Portable.Tests.csproj"
    (
        cd "$dest"
        dotnet test Portable.Tests.csproj -c Release -p:TreatWarningsAsErrors=true
        cd "bin/Release/$tfm"
        sha256sum -c "$work/hashes"
    )
fi
count=0
for game in samples/Ports/*; do
    name=${game##*/}
    dest="$work/$name"
    mkdir -p "$dest/lib"
    cp "$lib"/Npc.*.dll "$dest/lib/"
    cp "$game/"*.cs verification/PortSave.cs global.json "$dest/"
    sed "s|<TargetFramework>net10.0|<TargetFramework>$tfm|" verification/PortProject.csproj > "$dest/Play.csproj"
    (
        cd "$dest"
        test ! -e src
        dotnet build Play.csproj -c Release -warnaserror -v:q
        cd "bin/Release/$tfm"
        sha256sum -c "$work/hashes"
        dotnet Play.dll
    )
    sources > "$work/after"
    diff -u "$work/before" "$work/after"
    (cd "$lib" && sha256sum -c "$work/hashes" --quiet)
    echo "PORT_PASS $name $tfm $flavor source_delta=0"
    count=$((count+1))
done
test "$count" -ge 6
echo "GENRES_PASS count=$count source_manifest=$(sha256sum "$work/before" | cut -d' ' -f1)"
