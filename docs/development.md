# 개발과 모듈별 예제

[처음 시작하기](../README.md) · [기여하기](../CONTRIBUTING.md) · [게임 연결과 저장](ports.md) · [엔진 패키지와 플레이어 검사](engine-adapters.md#직접-검증하기)

## 저장소에서 빌드하고 예제 실행하기

[.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0)와 Git을 설치한 뒤 저장소 루트에서 실행한다. 최초 복원에는 NuGet 접속이 필요할 수 있다. 아래 `net10.0` 이식 검사와 RPG·카페 실행에는 .NET 10 런타임을 설치한다. Windows에서 `bash` 명령은 Git Bash로 실행한다.

```bash
dotnet --version
dotnet restore --locked-mode
dotnet build -c Release --no-restore -warnaserror
dotnet test -c Release --no-build
dotnet pack src/Npc.Autonomy -c Release --no-build
dotnet pack src/Npc.LocalLlm -c Release --no-build
dotnet run --project samples/Inn -c Release -- --verify
dotnet run --project samples/Inn -c Release -- --promise
dotnet run --project samples/Archive -c Release -- --verify
dotnet run --project samples/Conversation -c Release -- --social --offline --change --verify
dotnet run --project samples/Conversation -c Release -- --own-plan --offline --verify
dotnet run --project samples/Conversation -c Release -- --reasons --offline --verify
dotnet run --project samples/Conversation -c Release -- --promises --offline --verify
dotnet run --project samples/Conversation -c Release -- --partner --offline --verify
dotnet run --project verification/Soak -c Release -f net10.0 -- --social
dotnet run --project samples/Ports/Rhythm -c Release
bash verification/verify-genres.sh portable net10.0
dotnet run --project samples/Rpg -c Release --no-build -- --story
dotnet run --project samples/Cafe -c Release --no-build -- --story
dotnet run --project samples/Rpg -c Release --no-build -- --lifecycle
dotnet run --project samples/Cafe -c Release --no-build -- --lifecycle
```

[전략 검사](../verification/StrategyTrial/README.md)의 `focus`는 장르별로 무관한 업무를 늘리면서 이전에 성공한 경로가 그대로 남는지 확인한다. `queue`는 대화 중에도 다른 NPC가 CPU에서 해결책을 찾는지 검사한다. [약속 예제](social.md#동료가-약속을-지키면-다음-선택도-달라질까)는 장르 이식 검사에서도 같은 코드를 사용한다.

[파도 기록관](../samples/Archive/README.md)은 일곱 장르의 공통 시험 코드에 의존하지 않는다. 장르 검사 한 번에 같이 빌드한다. `ARCHIVE_PASS`에서 90일 동안의 복원과 교대 결과를, `ARCHIVE_PORT`에서 같은 DLL을 수정 없이 썼는지 확인한다. 외부 개발자의 이식 시간과 첫 플레이어가 개입 이유를 알아차리는지는 별도로 측정한다.

배포 파일은 해당 커밋의 깨끗한 Git 체크아웃에서 아래 명령으로 만든다. Windows와 PowerShell 7을 사용한다. 빌드 경로를 표준화하고 ZIP과 NuGet 파일의 시각은 커밋 시각으로 통일한다.

```powershell
dotnet restore --locked-mode
dotnet build -c Release --no-restore -warnaserror -p:ContinuousIntegrationBuild=true
./tools/Pack-Release.ps1
./verification/verify-package.ps1
```

`artifacts/release/1.0.1`에 [설치 안내](install.md)를 포함한 ZIP, NuGet 패키지 두 개, 소스 목록 `SOURCE.sha256`, 빌드 정보 `BUILD.json`과 `SHA256SUMS`가 생성된다. 1.0.1은 [발행하지 않은 로컬 후보](release-1.0.1.md)다. 같은 도구 버전으로 빌드한 뒤 [Kit CI](../.github/workflows/ci.yml)의 Windows 패키지 단계에 출력된 SHA-256과 비교할 수 있다. CI에서는 패키지 설치까지 검사하고 GitHub 릴리스는 별도로 발행한다.

`--lifecycle`로 실행과 복원까지 확인한다. RPG에서는 같은 사건을 겪은 동료, 목격한 동료, 전해 들은 동료의 선택을 비교한다. 동행 제안을 저장한 뒤 복원하고 승인·중단·재개를 거쳐 한 번만 완료한다. 카페에서는 동료를 돕다 실패한 직원이 저장 후 재시도해 일을 마친다. 직후 10회 판단에서 같은 보답이 반복되는지 검사한다.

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
| [Npc.Autonomy](../src/Npc.Autonomy) | `NpcAgent`, `Goal`, `Opportunity`, `WorkBoard`, `AgentSnapshot`, `DialogueService` | 행동 후보 평가, 성향과 경험 반영, 예약, 실행, 장기 기억, 대화, 저장·복원 |
| [Npc.Autonomy의 공동 활동](social.md) | `SharedAgenda`, `PromiseBook`, `ReactionScene`, `WakeSchedule` | 자기 일정과 한 번의 이의, [부탁의 협상과 약속 이행](social.md#부탁을-약속으로-만들고-실제로-지키게-할-때), [욕구와 관계로 일정과 부탁을 견주기](social.md#일정과-부탁을-스스로-견주게-할-때), [행동과 대사가 함께 읽는 성격](social.md#한-번-적은-성격으로-행동하고-말하게-할-때), 동행 동의와 합류 요청, 목격자별 반응과 발언 순서, 화면 밖 일정 처리 |
| [Npc.LocalLlm](../src/Npc.LocalLlm) | `LlamaCppModel` | 로컬 모델에 대화 기록과 공개 사실을 전달해 문장을 생성하거나, 검수한 표현 중 하나를 선택 |
| [Npc.Decision](../src/Npc.Decision) | `Decider` | 명령 수락·거부·불가 구분, 대안 선택, 후보별 점수와 사유 반환 |
| [Npc.Memory](../src/Npc.Memory) | `MemoryJournal` | 사건 기록, 관련 기억 회상, 중요도와 시간에 따른 보존, 만료와 해결 |
| [Npc.Relationship](../src/Npc.Relationship) | `TrustMap` | 상대별 단방향 신뢰, 마지막 반영 사건 관리 |
| [Npc.Emotion](../src/Npc.Emotion) | `EmotionState` | 대상·감정별 강도 누적과 게임 시간에 따른 감소, 발생 근거 |
| [Npc.Execution](../src/Npc.Execution) | `ActionRunner` | 승인, 시간 진행, 중단·재개, 재시도, 취소·완료, 행동과 대상별 쿨다운 |
| [Npc.Persistence](../src/Npc.Persistence) | `Checkpoint<T>` | NPC와 실행 상태를 한 JSON으로 저장하고 버전·게임·소유자·시점 검사 |

`Npc.Execution`은 `Npc.Decision`을 사용하고 `Npc.Persistence`는 두 모듈을 함께 사용한다. 나머지 네 모듈은 독립적이다. 의존하는 프로젝트를 함께 참조하거나 `src/<이름>/bin/Release/net10.0/` 안의 해당 DLL을 복사한다. 다른 DLL의 공개 형식을 직접 사용하는 프로젝트에도 해당 DLL 참조를 명시한다.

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

### 진행 중인 행동을 저장하고 복원하기

아래 코드는 [RPG 예제](../samples/Rpg/Companion.cs)의 호출 순서다. `TryApprove`는 플레이어가 실제로 동의했을 때 호출한다. 행동 결과는 `TryComplete`가 `true`인 한 번만 세계에 반영한다.

```csharp
using System;
using Samples.Rpg;
using Samples.Shared;

var ally = new Companion("ally");
ally.Receive(new WorldEvent(1, 1, "left", "player", ["witness"],
    TargetId: "ally", Listeners: ["listener"], LocationId: "bridge"));
var plan = ally.Plan("cross", open: true);  // Refused, suggest, E1
if (!ally.TryStart(plan)) return;

var json = ally.Save();                    // 승인 대기까지 포함
var loaded = Companion.Load(json);
loaded.SetBridge(true);                    // 복구한 게임 세계에서 다시 확인
if (!loaded.TryApprove(loaded.Runner.CurrentToken)) return;
var token = loaded.Runner.CurrentToken;    // 승인 전과 다른 실행 토큰
loaded.AdvanceTo(3);
if (loaded.TryComplete(token)) Console.WriteLine("동행 완료");
```

게임은 시계, 사건 순번, 대상의 존재 여부, 이동·대화와 파일 입출력을 관리한다. `Companion.Save()`와 `Worker.Save()`의 JSON을 게임 세계와 같은 시점에 저장한다. `Actor.Save()`는 기억·관계·감정만 저장하는 기존 API다.

[카페 예제](../samples/Cafe/Worker.cs)에서 `worker.Plan(true, 20, "serve", "order-17")`처럼 주문마다 다른 ID를 사용한다. 손님이 바뀌면 `worker.SetCustomer(true, "order-18")`로 알려 준다. 대체 행동은 처음 요청한 대상과 실제 수행 대상을 구분한다.

직접 게임에 연결할 때는 [공통 샘플](../samples/Shared/NpcHost.cs)과 [Godot 온실](../verification/GodotGreenhouse/Greenhouse.cs)을 참고한다. 행동 규칙·세계 정보·실행 조건은 게임에 둔다. 실행 중인 NPC에는 `Plan` 또는 `PlanHelp`를 사용해야 쿨다운과 중단 상태가 후보 비교에 반영된다. `Decider.Decide`만 반복 호출하면 같은 입력에서 같은 판단이 나온다.

## 개발 문서

- [사건 처리 계약, 게임별 수치, 조사 자료와 설계 근거](design.md)
- [1.0.1 로컬 후보: 빌드 구분, 공개판과의 저장 호환, 남은 검사](release-1.0.1.md)
- [1.0 개발 계획](roadmap-1.0.ko.md)과 [1.0.0 검증 기록](verification-1.0.md)
- [0.5.0 검증 기록](verification-0.5.md)과 [0.4.0 검증 기록](verification.md)
- 0.1.0 배포 당시의 [설계서](v0.1/NPC-자율행동-보일러플레이트-설계서.md)와 [검증 보고서](v0.1/NPC-자율행동-검증보고서.md)

목표와 행동의 의미는 게임이 정한다. 키트는 주어진 후보 안에서 판단한다. [욕구를 설정한 NPC](ports.md#욕구에서-스스로-목표-세우기)는 그 욕구 중 하나를 목표로 세우고 유지한다. 행동의 조건과 예상 결과를 적은 목표에는 [여러 단계의 경로](ports.md#여러-단계를-스스로-이어-가기)를 찾는다. 게임에 없는 목표나 행동 생성, 영구 성격 변화와 무제한 다회차 채팅은 제공하지 않는다. 이전 [명령 분류 실험](verification.md#로컬-언어-모델-실험)은 게임과 분리돼 있다.
