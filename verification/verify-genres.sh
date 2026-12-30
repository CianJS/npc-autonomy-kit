#!/usr/bin/env bash
# Every host is built in its own empty directory. No checkout or shared project is referenced.
set -euo pipefail
cd "$(dirname "$0")/.."
flavor=${1:-portable}
tfm=${2:-net10.0}
case "$tfm" in net10.0|net11.0) ;; *) exit 2 ;; esac
case "$flavor" in
    portable) lib=artifacts/com.cianjs.npc-autonomy; core_tfm=netstandard2.1 ;;
    modular) lib=src/Npc.Autonomy/bin/Release/net10.0; core_tfm=net10.0 ;;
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
dotnet build src/Npc.Autonomy -f "$core_tfm" -c Release -warnaserror -p:RestoreLockedMode=true -v:q
(cd "$lib" && sha256sum Npc.*.dll) > "$work/hashes"
cat "$work/hashes"
if [[ "$flavor" == portable ]]; then
    test "$(wc -l < "$work/hashes")" -eq 1
    # Exercise the shipped netstandard2.1 code paths with the engine-independent tests.
    dest="$work/tests"
    mkdir -p "$dest/lib"
    cp "$lib/Npc.Autonomy.dll" "$dest/lib/"
    cp global.json tests/Npc.Decision.Tests/{Affordance,Agent,CompactSave,Conversation,Cooperation,Decider,Dialogue,DialogueDisplay,Experience,Integrity,Memory,PartnerReason,Persona,PromiseBook,ReactionScene,Recollection,ReleaseSave,Scheduling,SharedAgenda,SpeechContext,SpeechFact,SpeechPreparation,SpeechScheduler,SpeechTurn,State,Strategy,StrategyMemory,StrategyRun,Takeover,WakeSchedule}Tests.cs "$dest/"
    cp tests/Npc.Decision.Tests/agent-v1.json "$dest/"
    cp samples/Inn/SharedShift.cs samples/Conversation/{OwnPlan,Partner,Reason}Scene.cs "$dest/"
    sed -e "s|<TargetFramework>net10.0|<TargetFramework>$tfm|" \
        -e '/<ProjectReference /d' -e '/<None Update="NPC-\|<None Update="cases\./d' \
        -e '/<Compile Include=".*SharedShift.cs"/d' -e '/<Compile Include=".*\(OwnPlan\|Partner\|Reason\)Scene.cs"/d' \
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
# Batch the independent consumer projects in one MSBuild invocation. Keep their DLLs and outputs separate.
echo '<Solution>' > "$work/Ports.slnx"
for game in samples/Ports/*; do
    name=${game##*/}
    [[ "$name" =~ ^[A-Za-z_][A-Za-z0-9_]*$ ]] || { echo "Invalid port name: $name"; exit 1; }
    dest="$work/$name"
    mkdir -p "$dest/lib"
    cp "$lib"/Npc.*.dll "$dest/lib/"
    cp "$game/"*.cs samples/Inn/PromiseShift.cs verification/PortSave.cs verification/PortScenarios.cs verification/PartnerScenarios.cs verification/StrategyScenarios.cs global.json "$dest/"
    cat > "$dest/PortCheck.cs" <<EOF
public static class PortCheck {
    public static void Main() {
        if ("net" + System.Environment.Version.Major + ".0" != "$tfm")
            throw new System.Exception("Expected $tfm, got " + System.Environment.Version);
        ${name}Port.Main();
        PortScenarios.Verify("$name", ${name}Port.Duties);
        var actions = ${name}Port.Duties(100);
        foreach (bool outgoing in new[] { false, true })
        foreach (var end in new[] { Npc.Autonomy.DealEnd.Kept, Npc.Autonomy.DealEnd.Broken, Npc.Autonomy.DealEnd.Excused }) {
            Inn.PromiseShift.Result Play(bool load) => Inn.PromiseShift.Play("$name", actions[0].Id, actions[1].Id, actions[1].TargetId, outgoing, end, load);
            var result = Play(false);
            bool kept = end == Npc.Autonomy.DealEnd.Kept;
            bool broken = end == Npc.Autonomy.DealEnd.Broken;
            if (result != Play(true) || result.Before != actions[outgoing ? 1 : 0].Id ||
                result.After != actions[kept || outgoing && !broken ? 1 : 0].Id ||
                result.Trust != (kept ? 70 : broken ? 30 : 50) || result.Effects != (kept ? 1 : 0))
                throw new System.Exception("Promise and personality diverged: " + result);
        }
        System.Console.WriteLine("PROMISE_SHIFT_PASS $name paths=6 restored=6");
    }
}
EOF
    sed "s|<TargetFramework>net10.0|<TargetFramework>$tfm|" verification/PortProject.csproj > "$dest/$name.csproj"
    printf '  <Project Path="%s/%s.csproj" />\n' "$name" "$name" >> "$work/Ports.slnx"
done
# A separate noncombat game uses only shipped DLLs, without PortScenarios or shared game logic.
archive="$work/Archive"
mkdir -p "$archive/lib"
cp "$lib"/Npc.*.dll "$archive/lib/"
cp samples/Archive/*.cs global.json "$archive/"
sed "s|<TargetFramework>net10.0|<TargetFramework>$tfm|" verification/PortProject.csproj > "$archive/Archive.csproj"
cat > "$archive/PortCheck.cs" <<EOF
public static class PortCheck {
    public static void Main() {
        if ("net" + System.Environment.Version.Major + ".0" != "$tfm") throw new System.Exception("Wrong runtime");
        Program.Verify();
    }
}
EOF
echo '  <Project Path="Archive/Archive.csproj" />' >> "$work/Ports.slnx"
echo '</Solution>' >> "$work/Ports.slnx"
dotnet build "$work/Ports.slnx" -c Release -p:StartupObject=PortCheck -warnaserror -v:q
(
    cd "$archive/bin/Release/$tfm"
    sha256sum -c "$work/hashes"
    dotnet Archive.dll | tee "$archive/play.log"
    grep -q '^ARCHIVE_PASS days=90 saves=90 ' "$archive/play.log"
)
sources > "$work/archive-after"
cmp "$work/before" "$work/archive-after"
echo "ARCHIVE_PORT $tfm $flavor source_delta=0"
count=0
for game in samples/Ports/*; do
    name=${game##*/}
    dest="$work/$name"
    (
        cd "$dest"
        test ! -e src
        cd "bin/Release/$tfm"
        sha256sum -c "$work/hashes"
        dotnet "$name.dll" | tee "$dest/play.log"
    )
    grep -a -q "^RECORD_PASS $name stale=discarded restore=1 calls=0" "$dest/play.log"
    grep -a -q "^SCHEDULE_PORT_PASS $name order=player,nearby,background " "$dest/play.log"
    grep "^SPEECH_FACT_PASS $name " "$dest/play.log" >> "$work/spoken"
    grep "^PROMISE_PASS $name " "$dest/play.log" >> "$work/promised"
    # Two duties, four stopped states: 8 older saves read, 40 mismatched ones refused, 40 effects.
    grep -a -o "^SAVE_VERSION_PASS $name duties=[a-z-]*,[a-z-]* states=4 legacy_read=8 refused=40 effects=40" "$dest/play.log" >> "$work/versions"
    # Earlier lines may hold Korean in the console's code page, so keep only the ASCII name of this marker.
    grep -a -o "^PREPARE_PASS $name " "$dest/play.log" >> "$work/prepared"
    grep "^MONTH_PASS $name " "$dest/play.log" >> "$work/months"
    # Only Cafe and Rhythm play a month in their own world. The exact count is checked below.
    # These lines quote Korean speech in the console's code page, which grep may take for binary. Keep the ASCII name.
    grep -a -o "^MONTH_SCENE $name [a-z_]*" "$dest/play.log" >> "$work/scenes" || true
    grep -a -o "^PRIORITY_PASS $name " "$dest/play.log" >> "$work/priorities"
    # Two characters per game. The quality and its sign tell them apart.
    grep -a -o "^PERSONA_PASS $name [a-z]*=-\{0,1\}[0-9]* " "$dest/play.log" >> "$work/personas"
    # Every game drives its own world: a full run and its variations. Cafe's diagnostic line has another name and is not counted.
    grep -a -o "^DRIVER_PASS $name [a-z_]*" "$dest/play.log" >> "$work/driven"
    grep -a -o "^PARTNER_PASS $name favour=[a-z-]* chore=[a-z-]* coworker=[a-z]* [a-z_]*=[0-9]*->[0-9]* " "$dest/play.log" >> "$work/partners"
    # Blocked and out-of-budget goals are told apart from seven quiet cases, without the dialogue model.
    # Only the three blocked questions and the one blocked worker reach the strategy provider.
    grep -a -o "^STRATEGY_PASS $name route=[a-z-]*>[a-z-]* supply=[a-z]* no_route=1 budget=2 quiet=7 effects=3 model_calls=0 asked=4 proposed=4" "$dest/play.log" >> "$work/strategies"
    # Usual and substitute tool, each alone, then neither: every scene is asked in two input orders.
    grep -a -o "^AFFORD_PASS $name verbs=[a-z]*>[a-z]* usual=[a-z]* substitute=[a-z]* offered=8,5,5,2 scenes=8" "$dest/play.log" >> "$work/affordances"
    # A scripted answer, not a model's: one is followed to its observed effects, the others are refused or stopped without any.
    grep -a -o "^FOLLOW_PASS $name provider=scripted steps=3 effects=3 duplicates=0 refused=5 aborted=4" "$dest/play.log" >> "$work/followed"
    # One scripted answer is achieved once. Two repeats, a lost tool and a withdrawn permission are then settled from the saved memory alone.
    grep -a -o "^REUSE_PASS $name provider=scripted effects=9 reused=2 forgotten=2 provider_calls=1" "$dest/play.log" >> "$work/reused"
    grep -a -o "^PLAN_PASS $name effects=3 provider_calls=0" "$dest/play.log" >> "$work/planned"
    grep -a -o "^RETRY_PASS $name permutations=2 repeated=0 alternatives=2 provider_calls=0" "$dest/play.log" >> "$work/retries"
    grep -Fxq "PROMISE_SHIFT_PASS $name paths=6 restored=6" "$dest/play.log"
    grep -Fxq "SEARCH_PASS $name no_route=1 budget=1" "$dest/play.log"
    grep -Fxq "FOCUS_PASS $name independent=8 steps=3" "$dest/play.log"
    sources > "$work/after"
    diff -u "$work/before" "$work/after"
    (cd "$lib" && sha256sum -c "$work/hashes" --quiet)
    echo "PORT_PASS $name $tfm $flavor source_delta=0" | tee -a "$work/passed"
    count=$((count+1))
done
test "$count" -ge 7
test "$(sort -u "$work/spoken" | wc -l)" -eq "$count"
test "$(sort -u "$work/promised" | wc -l)" -eq "$count"
test "$(sort -u "$work/prepared" | wc -l)" -eq "$count"
test "$(sort -u "$work/months" | wc -l)" -eq "$count"
for required in Cafe Rpg Survival Strategy Life Sports Rhythm; do
    # Counted per game, so one game cannot stand in for another.
    test "$(grep -c "^SAVE_VERSION_PASS $required " "$work/versions")" -eq 1 || { echo "Missing save versions: $required"; exit 1; }
    test "$(grep -c "^PRIORITY_PASS $required " "$work/priorities")" -eq 1 || { echo "Missing priorities: $required"; exit 1; }
    test "$(sort -u "$work/personas" | grep -c "^PERSONA_PASS $required ")" -eq 2 || { echo "Missing characters: $required"; exit 1; }
    test "$(sort -u "$work/driven" | grep -c "^DRIVER_PASS $required ")" -ge 6 || { echo "Missing driver runs: $required"; exit 1; }
    test "$(grep -c "^PARTNER_PASS $required " "$work/partners")" -eq 1 || { echo "Missing partner choice: $required"; exit 1; }
    test "$(grep -c "^STRATEGY_PASS $required " "$work/strategies")" -eq 1 || { echo "Missing strategy: $required"; exit 1; }
    test "$(grep -c "^AFFORD_PASS $required " "$work/affordances")" -eq 1 || { echo "Missing affordances: $required"; exit 1; }
    test "$(grep -c "^FOLLOW_PASS $required " "$work/followed")" -eq 1 || { echo "Missing strategy run: $required"; exit 1; }
    test "$(grep -c "^REUSE_PASS $required " "$work/reused")" -eq 1 || { echo "Missing strategy memory: $required"; exit 1; }
    test "$(grep -c "^PLAN_PASS $required " "$work/planned")" -eq 1 || { echo "Missing deferred search: $required"; exit 1; }
    test "$(grep -c "^RETRY_PASS $required " "$work/retries")" -eq 1 || { echo "Missing refusal and alternative: $required"; exit 1; }
done
# Nor may they share the interactions, the usual tool or its substitute.
for field in 3 4 5; do test "$(cut -d' ' -f$field "$work/affordances" | sort -u | wc -l)" -eq "$count"; done
# The games must not share one pasted favour, chore or stock.
for field in 3 4 6; do test "$(cut -d' ' -f$field "$work/partners" | sort -u | wc -l)" -eq "$count"; done
test "$(sort -u "$work/scenes" | grep -c "^MONTH_SCENE Cafe ")" -eq 4
test "$(sort -u "$work/scenes" | grep -c "^MONTH_SCENE Rhythm ")" -eq 4
grep -Fxq "PORT_PASS Rhythm $tfm $flavor source_delta=0" "$work/passed"
echo "GENRES_PASS count=$count source_manifest=$(sha256sum "$work/before" | cut -d' ' -f1)"
