# NPC Autonomy Kit

NPC가 과거 사건과 현재 상태를 바탕으로 다음 행동을 선택하는 C# 보일러플레이트다. 플레이어가 동료를 두고 떠나면 다음 날 그 동료가 먼저 다리를 건너기를 거절할 수 있다. 같은 신뢰도에서도 화해가 이뤄지면 선택이 달라진다.

개발에는 **.NET 11 SDK**를 사용한다. 공통 라이브러리 네 개는 모두 **net10.0**이며, 게임 엔진·LLM·DB·외부 NuGet 패키지에 의존하지 않는다. 샘플과 테스트는 런타임 10이 없으면 11로 실행할 수 있다.

## 시작하기

[.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0)와 Git을 설치한 뒤 저장소 접근 권한이 있는 계정으로 실행한다. 최초 복원에는 NuGet 접속이 필요할 수 있다.

```bash
git clone https://github.com/CianJS/npc-autonomy-kit.git
cd npc-autonomy-kit
dotnet --version
dotnet restore --locked-mode
dotnet build -c Release --no-restore -warnaserror
dotnet test -c Release --no-build
dotnet run --project samples/Rpg -c Release --no-build -- --story
dotnet run --project samples/Cafe -c Release --no-build -- --story
```

`--story`는 한 인물의 상태를 사건 순서대로 갱신한다. 중간에 JSON으로 저장한 뒤 새 객체로 복원한다. 기존의 독립 장면은 `dotnet run --project samples/Rpg -- --scout`과 `dotnet run --project samples/Cafe`로 실행한다.

| 연속 장면 | 관찰할 결과 |
| --- | --- |
| RPG에서 혼자 남은 직후 | 분노 90으로 대화를 거절하고 혼자 진정한다. |
| 다음 날 | 분노는 0이 되어 대화한다. 신뢰는 30이다. 먼저 다리를 건너라는 명령에는 사건 E1을 근거로 동행을 제안한다. |
| 같은 신뢰의 다른 동료 | E1을 경험하지 않아 명령을 수락한다. |
| 화해한 뒤 | 신뢰가 여전히 30이어도 E1은 해결됐으므로 건너기를 수락한다. |
| 카페에서 B가 A를 대신해 일한 뒤 | A는 B의 일을 돕는다. C에게는 같은 보답을 하지 않는다. |
| 6틱과 24틱 경과 | 고마움이 먼저 사라지고 이후 기억이 만료된다. B에 대한 신뢰 65는 남는다. |

## 필요한 부분만 사용하기

| 프로젝트 | 공개 형식 | 책임 |
| --- | --- | --- |
| [Npc.Decision](src/Npc.Decision) | `Decider` | 명령 수락·거부·불가 구분, 대안 선택, 후보별 점수와 사유 반환 |
| [Npc.Memory](src/Npc.Memory) | `MemoryJournal` | 사건 기록, 관련 기억 회상, 중요도와 시간에 따른 보존, 만료와 해결 |
| [Npc.Relationship](src/Npc.Relationship) | `TrustMap` | 상대별 단방향 신뢰, 마지막 반영 사건 관리 |
| [Npc.Emotion](src/Npc.Emotion) | `EmotionState` | 대상·감정별 강도 누적과 게임 시간에 따른 감소 |

각 프로젝트는 단독 빌드할 수 있다. 게임에서 필요한 프로젝트만 참조하거나 `src/<이름>/bin/Release/net10.0/` 안의 해당 DLL을 복사한다. 다른 DLL의 공개 형식을 직접 사용하는 프로젝트에도 해당 DLL 참조를 명시한다.

### 판단기 하나로 시작하기

`Npc.Decision`만 참조한 콘솔 프로젝트에서 실행할 수 있다.

```csharp
using System;
using System.Collections.Generic;
using Npc.Decision;

IActionRule[] rules = [
    new ActionRule("wait", _ => Evaluation.Allow(20, "ready")),
    new ActionRule("rest", state => Evaluation.Allow(state.Facts["fatigue"], "tired"))
];
var input = new NpcInput("npc-01", 1, null, new Dictionary<string, int> { ["fatigue"] = 75 }, []);
var decision = new Decider().Decide(input, rules);
Console.WriteLine(decision.SelectedId); // rest
```

명령이 허용되면 우선 수락한다. 자율 선택과 대안 선택에서는 허용된 후보 중 최고점을 택하고 동점이면 ID를 Ordinal 순으로 비교한다. `Command`와 `Reason`은 명령이 있을 때 그 명령의 결과를 설명한다. `SelectedId`가 실제로 선택된 행동이며 `null`이면 시작할 행동이 없다. `Trace`로 각 후보의 근거를 확인할 수 있다.

### 사건과 판단 연결하기

[Actor](samples/Shared/Actor.cs)는 세 상태 모듈을 조합하는 샘플이다. [RPG](samples/Rpg/RpgStory.cs)와 [카페](samples/Cafe/CafeStory.cs)가 자체 규칙으로 사건을 해석한다. 아래는 RPG 샘플에서 사용하는 호출 순서다.

```csharp
using Samples.Rpg;
using Samples.Shared;

var ally = new Actor("ally");
var left = new WorldEvent(1, 1, "left", "player", ["ally"]);
ally = RpgStory.Observe(ally, left);
ally = Actor.Load(ally.Save()).AdvanceTo(25);
var before = RpgStory.Choose(ally, 1, "cross"); // Refused, suggest
ally = RpgStory.Observe(ally, new(2, 26, "reconciled", "player", ["ally"], Resolves: 1));
var after = RpgStory.Choose(ally, 2, "cross");  // Accepted, cross
```

상태 변경 메서드는 새 값을 반환하므로 결과를 보관한다. 게임은 관찰자 판정, 시계, 사건 순번, 저장 파일, 실제 이동·대화·동의 처리를 담당한다. 제안은 승인을 의미하지 않는다. 실행 직전에 NPC와 상태 버전, 대상 유효성을 확인하는 방법은 [Companion](samples/Rpg/Companion.cs)과 [Godot 온실](verification/GodotGreenhouse/Greenhouse.cs)에 있다.

## 개발 문서

- [사건 처리 계약, 게임별 수치, 조사 자료와 설계 근거](docs/design.md)
- [테스트 결과와 DLL 이식·Godot 재현 절차](docs/verification.md)
- 0.1.0 배포 당시의 [설계서](docs/v0.1/NPC-자율행동-보일러플레이트-설계서.md)와 [검증 보고서](docs/v0.1/NPC-자율행동-검증보고서.md)

현재 범위는 행동 선택, 기억, 신뢰, 감정과 이를 연결하는 예제다. 장기 목표 생성, 여러 단계의 자동 계획, 영구 성격 변화는 후속 검토 대상이다.
