#!/usr/bin/env bash
# Git Bash / Linux. Release 빌드의 같은 여섯 DLL을 다른 소스 트리에서 참조한다.
set -euo pipefail
cd "$(dirname "$0")/.."
tfm="${1:-net10.0}"
case "$tfm" in
    net10.0|net11.0) ;;
    *) echo 'Usage: bash verification/verify-port.sh [net10.0|net11.0]' >&2; exit 2 ;;
esac
echo "SDK $(dotnet --version) / consumer $tfm"
temp=$(mktemp -d)
trap 'rm -rf -- "$temp"' EXIT
modules=(Npc.Decision Npc.Memory Npc.Relationship Npc.Emotion Npc.Execution Npc.Persistence)
source_hashes() {
    find src -type d \( -name bin -o -name obj \) -prune -o -type f -print0 |
        LC_ALL=C sort -z | xargs -0 sha256sum
}
sha256sum -c verification/core-before.sha256
source_hashes > "$temp/before"
dotnet restore --locked-mode
dotnet build -c Release --no-restore -warnaserror
for module in "${modules[@]}"; do
    dll="src/$module/bin/Release/net10.0/$module.dll"
    (cd "$(dirname "$dll")" && sha256sum "$module.dll") >> "$temp/dlls"
done

# 임시 폴더에 게임과 연결 코드만 복사한다. 공통 프로젝트 참조는 모두 DLL 참조로 교체한다.
copy_project() {
    local project="$1" dest="$2" file
    file="$project/${project##*/}.csproj"
    mkdir -p "$dest/$project"
    cp "$project/"*.cs "$dest/$project/"
    sed -E -e 's@<ProjectReference Include="../../src/(Npc\.[A-Za-z]+)/[^"]+.csproj" />@<Reference Include="\1"><HintPath>../../lib/\1.dll</HintPath><Private>true</Private></Reference>@g' \
           -e "s@<TargetFramework>net10.0</TargetFramework>@<TargetFramework>$tfm</TargetFramework>@" \
        "$file" > "$dest/$file"
    grep -q "<TargetFramework>$tfm</TargetFramework>" "$dest/$file"
    if grep -q '/src/' "$dest/$file"; then echo "Source reference in $file" >&2; exit 1; fi
}

prepare() {
    local dst="$1" module
    mkdir -p "$dst/lib"
    cp global.json "$dst/"
    for module in "${modules[@]}"; do
        cp "src/$module/bin/Release/net10.0/$module.dll" "$dst/lib/"
    done
    copy_project samples/Shared "$dst"
}

for game in Rpg Cafe; do
    work="$temp/$game"
    prepare "$work"
    copy_project "samples/$game" "$work"
    (
        cd "$work"
        test ! -e src
        dotnet build "samples/$game" -c Release -warnaserror
        out="samples/$game/bin/Release/$tfm"
        (cd "$out" && sha256sum -c "$temp/dlls")
        dotnet "$out/$game.dll" --scout
        dotnet "$out/$game.dll" --story
        dotnet "$out/$game.dll" --lifecycle
    )
done

# DLL로 참조 방식을 바꿔 임시 테스트 프로젝트의 패키지 의존성을 다시 계산한다.
work="$temp/regression"
prepare "$work"
cp src/Npc.Autonomy/bin/Release/net10.0/Npc.Autonomy.dll "$work/lib/"
(cd src/Npc.Autonomy/bin/Release/net10.0 && sha256sum Npc.Autonomy.dll) >> "$temp/dlls"
for project in samples/Rpg samples/Cafe tests/Npc.Decision.Tests; do
    copy_project "$project" "$work"
done
mkdir -p "$work/samples/Inn" "$work/samples/Conversation"
cp samples/Inn/SharedShift.cs "$work/samples/Inn/"
cp samples/Conversation/{OwnPlan,Partner,Reason}Scene.cs "$work/samples/Conversation/"
cp tests/Npc.Decision.Tests/{NPC-판단-검증사례,cases.v01,agent-v1}.json "$work/tests/Npc.Decision.Tests/"
(
    cd "$work"
    test ! -e src
    dotnet test tests/Npc.Decision.Tests -c Release
    cd "tests/Npc.Decision.Tests/bin/Release/$tfm"
    sha256sum -c "$temp/dlls"
)
source_hashes > "$temp/after"
diff -u "$temp/before" "$temp/after"
echo "PORT_CHECK_PASS $tfm"
