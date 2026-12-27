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
    # Use the same filename marker in Git Bash and Linux for a comparable manifest.
    find src -type d \( -name bin -o -name obj \) -prune -o -type f -print0 |
        LC_ALL=C sort -z | xargs -0 sha256sum --binary
}
sha256sum -c verification/core-before.sha256
for required in Cafe Rpg Survival Strategy Life Sports Rhythm; do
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
    cp global.json tests/Npc.Decision.Tests/{Agent,Conversation,Cooperation,Decider,Dialogue,Experience,Integrity,Memory,ReactionScene,Recollection,SharedAgenda,SpeechContext,SpeechScheduler,SpeechTurn,State,Takeover,WakeSchedule}Tests.cs "$dest/"
    cp tests/Npc.Decision.Tests/agent-v1.json "$dest/"
    cp samples/Inn/SharedShift.cs samples/Conversation/OwnPlanScene.cs "$dest/"
    sed -e "s|<TargetFramework>net10.0|<TargetFramework>$tfm|" \
        -e '/<ProjectReference /d' -e '/<None Update="NPC-\|<None Update="cases\./d' \
        -e '/<Compile Include=".*SharedShift.cs"/d' -e '/<Compile Include=".*OwnPlanScene.cs"/d' \
        -e 's|</Project>|  <ItemGroup><Reference Include="lib/Npc.Autonomy.dll" /></ItemGroup></Project>|' \
        tests/Npc.Decision.Tests/Npc.Decision.Tests.csproj > "$dest/Portable.Tests.csproj"
    (
        cd "$dest"
        dotnet test Portable.Tests.csproj -c Release -p:TreatWarningsAsErrors=true
        cd "bin/Release/$tfm"
        sha256sum -c "$work/hashes"
    )
else
    test "$(wc -l < "$work/hashes")" -eq 6
fi
count=0
for game in samples/Ports/*; do
    name=${game##*/}
    dest="$work/$name"
    mkdir -p "$dest/lib"
    cp "$lib"/Npc.*.dll "$dest/lib/"
    cp "$game/"*.cs verification/PortSave.cs verification/PortScenarios.cs global.json "$dest/"
    cat > "$dest/PortCheck.cs" <<EOF
public static class PortCheck {
    public static void Main() {
        if ("net" + System.Environment.Version.Major + ".0" != "$tfm")
            throw new System.Exception("Expected $tfm, got " + System.Environment.Version);
        ${name}Port.Main();
        PortScenarios.Verify("$name", ${name}Port.Duties);
    }
}
EOF
    sed "s|<TargetFramework>net10.0|<TargetFramework>$tfm|" verification/PortProject.csproj > "$dest/Play.csproj"
    (
        cd "$dest"
        test ! -e src
        dotnet build Play.csproj -c Release -p:StartupObject=PortCheck -warnaserror -v:q
        cd "bin/Release/$tfm"
        sha256sum -c "$work/hashes"
        dotnet Play.dll
    )
    sources > "$work/after"
    diff -u "$work/before" "$work/after"
    (cd "$lib" && sha256sum -c "$work/hashes" --quiet)
    echo "PORT_PASS $name $tfm $flavor source_delta=0" | tee -a "$work/passed"
    count=$((count+1))
done
test "$count" -ge 7
grep -Fxq "PORT_PASS Rhythm $tfm $flavor source_delta=0" "$work/passed"
echo "GENRES_PASS count=$count source_manifest=$(sha256sum "$work/before" | cut -d' ' -f1)"
