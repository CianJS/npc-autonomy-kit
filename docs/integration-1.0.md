# 1.0 통합 기록

[생성 대화](conversation.md) · [GPU 가속](gpu.md) · [이식과 저장](ports.md) · [렌더링 병행 측정](rendering.md)

공개판 `v1.0.0` 뒤에 더한 기능과 그 검증 범위, 아직 통과하지 못한 검사를 적는다. **배포 승인이나 통과 선언이 아니다.** 모델 없이 동작하는 핵심 행동을 우선하며, 생성 대화와 GPU 기능은 선택 사항이다.

아래의 “후보”는 PR을 만들기 전의 커밋 `69fbdf8`, “공개판”은 `2b31beb`다. 수치는 그 두 커밋에서 쟀고, 다른 시점의 수치는 따로 표시했다. 이후 커밋의 시험 결과는 PR과 CI에서 따로 보고한다.

## 더한 기능

| 영역 | 공개 API | 안내 |
| --- | --- | --- |
| 욕구에서 목표 세우기 | `Need`, `ActionPolicy.Serves`, `NpcAgent.CurrentGoal` | [욕구](ports.md#욕구에서-스스로-목표-세우기) |
| 본 일에 나서기 | `Opportunity.Incident` | [개입](ports.md#본-일에-스스로-나서기) |
| 여러 단계 계획 | `Goal.Aim`, `Opportunity.Step` | [계획](ports.md#여러-단계를-스스로-이어-가기) |
| 약속과 관계 | `NpcAgent.LastDeed`, `ObserveDeed`, `Opportunity.Partner` | [관계](ports.md#약속의-결과로-관계-쌓기) |
| 결과에서 배우기 | `ActionPolicy.Teaches`, `NpcAgent.LearnFrom` | [학습](ports.md#직접-겪은-결과에서-배우기) |
| 자기 동기로 말하기 | `SpeechScene.Motive`, `OnlyNewMotive` | [동기](conversation.md#자기-동기로-말하기) |
| 게임에 한 번에 연결 | `INpcWorld`, `NpcDriver` | [연결](ports.md#다섯-기능을-한-번에-연결하기) |
| 다른 사람을 먼저 찾은 이유 | `NpcAgent.WhyNot`, `PartnerQuestion`, `SpeechFacts.Partner` | [상대 고르기](social.md#부탁을-지나친-상대-대신-다른-사람을-찾게-할-때) |

이 밖에 선택형 로컬 대화의 실행 조율을 정비했다. [`AdaptiveLlamaCppModel`](gpu.md#부하에-맞춰-서버-고르기)은 부하에 따라 서버를 고르고, [`PacedLlamaCppModel`](gpu.md#프레임에-맞춰-생성-늦추기)은 프레임 시간에 맞춰 생성을 늦추며, [`SpeechScheduler`](conversation.md#여러-대사의-순서와-미리-생성)는 여러 대사의 순서와 미리 생성을 맡는다. 쓰지 않으면 핵심 행동에 GPU나 모델이 필요 없다.

## 측정한 범위

| 검사 | 결과 |
| --- | --- |
| 단위 시험 | 968건 통과. `Npc.Decision.Tests` 778, `Npc.LocalLlm.Tests` 190 |
| 장르 이식, Release | 28 / 28. 7개 장르 × 단일판·모듈판 × .NET 10·11 |
| 추가 소비자 실행 | 42건을 실행했고, 보조 검사 `supplier_teaches`의 고정 기록 불일치 6건이 **실패로 남았다.** |
| 고정 4K 렌더링 | 모델 없음 2 / 2, `Paced` 1 / 2, `Unpaced` 1 / 2. **미달** |

**모델 없는 부하.** Release, .NET 11.0.1에서 NPC 128명을 98,304틱 돌렸다. 두 빌드를 ABBA 순서로 두 번씩 쟀고 처리 건수는 모두 같았다.

| 두 번의 값 | 공개판 | 후보 |
| --- | ---: | ---: |
| 틱 p95 | 0.630 / 0.545ms | 0.471 / 0.455ms |
| 업데이트당 할당 | 5,305 / 5,309바이트 | 5,453 / 5,455바이트 |
| 저장·복원 합계, p95에서 제외 | 2,022.5 / 2,010.6ms | 2,116.7 / 2,060.6ms |

틱 p95는 낮았지만 할당과 저장·복원 시간은 공개판보다 많다. PC 한 대에서 두 번씩 잰 값이므로 **전반적으로 빨라졌다고 주장하지 않는다.** 할당을 줄이기 전 후보 `cffee33`은 업데이트당 5,500 / 5,498바이트였다.

**렌더링.** 3840x2160, 4x MSAA, 렌더링 9회, 한 프레임씩 처리하는 원래의 고정 검사를 준비 120프레임과 측정 1,200프레임으로 방식마다 두 번 실행했다. 대사 32개는 모두 표시됐다. `Paced`와 `Unpaced`는 둘째 묶음에서 각각 한 프레임이 20ms를 넘었다. 다른 측정 옵션의 통과 기록으로 이 실패를 대신하지 않는다.

**한국어 모델.** 후보 `69fbdf8`로 실제 모델을 한 번 실행한 같은 기록에서 두 가지를 확인했다. 동기의 뜻 검사는 6 / 6이었다. 고정 기준과 프롬프트를 비교한 검사는 11 / 12로 **미달이다.** 시스템 프롬프트는 6건 모두 같았고, 사용자 프롬프트는 6건 중 5건이 같았다. 다른 1건은 `rpg_held`의 사용자 프롬프트다.

이와 별도로 소스를 고정 기준과 비교하는 검사 3건도 일치하지 않았다. 대상은 로컬 LLM 구현과 작업자의 C# 소스 묶음(`PacedLlamaCppModel.cs`, `PacedModel.cs`, `Program.cs`), 프롬프트 소스 묶음, `MakeSpeechPrompt` 메서드다. 모델 GGUF의 SHA와 렌더러 파일 5개, 호스트 하네스 파일 3개는 모두 고정 기준과 같았다. 이는 소스가 기준과 다르다는 뜻이며, 위의 두 결과가 서로 다른 빌드에서 나왔다는 뜻이 아니다. 뜻 검사 6 / 6으로 이 불일치를 대신하지 않는다.

### 남은 실패

기준과 입력은 바꾸지 않았다. 앞선 후보를 보류했다는 사실이 지금 후보의 통과를 뜻하지도 않는다.

- 고정 4K 렌더링의 `Paced`, `Unpaced`.
- 프롬프트 동일성 1건(`rpg_held` 사용자 프롬프트)과 고정 소스 비교 3건(로컬 LLM 구현과 작업자의 C# 소스, 프롬프트 소스, `MakeSpeechPrompt`).
- 60틱 수면, 300문제 풀이, 카페 `supplier_teaches`. [이유](#고치지-않은-세-가지)를 아래에 적었다.
- 단일 DLL의 기본 JSON은 쓰지 않는 필드를 생략하지 않는다. [선택 설정](#단일-dll의-짧은-저장)으로만 뺄 수 있다.

### 확인하지 않은 것

- 실제 저사양 PC에서의 성능. 스레드나 GPU 레이어를 줄인 시험은 이를 대신하지 않는다.
- 공개판과 저장을 주고받을 때의 Unity 플레이어, IL2CPP, Godot. [시험 범위](#공개판-v100과-주고받을-때)는 아래에 있다. 배포된 `v1.0.0` 파일은 [1.0.1 로컬 후보](release-1.0.1.md#확인한-것)에서 .NET으로 확인했다.

## 직접 다시 확인하기

저장소 루트의 PowerShell 7에서 한 줄씩 실행한다. .NET 11 SDK와 .NET 10 런타임이 필요하고 `bash`는 Git Bash다. 패키지는 커밋한 깨끗한 체크아웃에서 만든다.

```powershell
dotnet restore --locked-mode
dotnet build -c Release --no-restore -warnaserror -p:ContinuousIntegrationBuild=true
dotnet test -c Release --no-build
dotnet run --project samples/Inn -c Release -- --verify
dotnet run --project verification/Soak -c Release -f net10.0 -- --social
dotnet build tools/PacedWorker/PacedWorker.csproj -c Release -warnaserror
./tools/Pack-Release.ps1
./verification/verify-package.ps1
bash verification/verify-genres.sh portable net10.0
bash verification/verify-genres.sh portable net11.0
bash verification/verify-genres.sh modular net10.0
bash verification/verify-genres.sh modular net11.0
bash verification/verify-port.sh net10.0
```

부하는 다음 명령으로 따로 살펴볼 수 있다.

```powershell
dotnet run --project verification/Soak -c Release -f net11.0 -- 128 98304
```

이 명령은 보조 확인용이며 **위 표의 ABBA 측정을 그대로 재현하지 않는다.** 표의 값은 공개판의 Soak 소비자 소스를 net11.0으로 빌드하고, 공개판과 후보의 단일 DLL을 각각 참조시켜 번갈아 실행한 결과다. 위 명령은 현재 체크아웃의 Soak 소스와 단일 DLL만 한 번 실행한다.

- [verify-package.ps1](../verification/verify-package.ps1)은 새 폴더와 전용 캐시에서 두 패키지를 설치한 소비자를 빌드하고 실행한다. 먼저 `Pack-Release.ps1`이 만든 `SHA256SUMS`를 대조하고, ZIP만으로 `PacedWorker`를 빌드하며, 실행 중인 소비자가 읽은 두 DLL의 해시를 확인한다.
- [verify-genres.sh](../verification/verify-genres.sh)는 저장소 밖에서 7개 장르를 확인한다. 위의 네 명령을 모두 실행해야 28건이다. `DRIVER_DIAGNOSTIC`에 `meets_frozen=false`가 나오면 스크립트가 끝까지 실행됐어도 고정 기록과는 다르다. 이 값은 실제 행동을 고정 기록과 비교해 구한다. 같은 줄의 `learning_off`는 같은 입력에서 학습만 끈 결과다. 저장 번호, 우선순위, 두 성격, 게임별 `NpcDriver` 장면, 상대 고르기의 표시가 한 게임에서라도 빠지면 실패한다.
- [verify-port.sh](../verification/verify-port.sh)는 개별 모듈 DLL로 RPG와 카페, 회귀 시험을 확인한다.
- 렌더링은 [verify-frame-budget.ps1](../verification/verify-frame-budget.ps1)을 `-Buffered`, `-ResolveOnce`, `-PreciseClock`, `-Pipeline` 없이 실행한다. 준비 방법은 [렌더링 문서](rendering.md#직접-측정하기)에 있다.

[Kit CI](../.github/workflows/ci.yml)는 잠금 복원, 경고를 오류로 처리하는 Release 빌드, 단위 시험, 여관 예제의 `--verify`, Soak의 `--social`, `PacedWorker` 빌드, 배포 파일 조립과 패키지 설치 확인, 단일판·모듈판 × .NET 10·11의 장르 이식, `src`가 바뀌지 않았는지 보는 검사를 실행한다. `verify-port.sh`, 128명 98,304틱의 긴 부하, 실제 모델 대화, 게임 엔진, GPU와 렌더링, 저장소 밖의 별도 검사는 CI에 없다. 저장소의 명령만으로 이 문서의 모든 수치를 재현할 수 있는 것은 아니다.

## 장면만 되풀이한 첫마디

`SpeechScene.Motive`로 동기만 말해 달라고 했는데 모델이 `Situation`을 거의 그대로 돌려주는 일이 있었다. 이제 `TryPresentSpeech`가 이런 말을 표시하지 않고 `false`를 돌려준다. 대신할 문장을 만들거나 다시 생성하지 않는다. 대화 기록, `LastSpokeAt`, `UsedMotives`는 그대로이므로 게임이 나중에 같은 동기로 다시 요청할 수 있다. 온도 0에서는 같은 장면에 같은 말이 나올 수 있으니 매 프레임 되풀이해 요청하지 않는다.

먼저 말을 거는 차례이고 `Intent`, `Focus`, `RequestOutcome`이 없을 때만 검사한다. 모든 낱말이 장면에서 왔고 동기와 이어지는 낱말이 하나도 없어야 버린다. 대답, 질문, 장면에 없는 낱말이 있는 말, 장면의 부정을 뺀 말은 전처럼 표시한다. 숨긴 동기나 공개하지 않은 기억은 검사에 쓰지 않는다.

뜻을 이해하는 검사가 아니다. 새 낱말을 섞은 딴소리, 동기와 낱말이 겹치는 장면 설명, ‘내린다’를 ‘내려’로 줄인 것처럼 글자가 바뀐 되풀이는 놓친다. 동기가 꼭 드러나야 하면 계속 `approve`에서 확인한다.

## 단일 DLL의 짧은 저장

System.Text.Json은 자기 어셈블리의 `JsonIgnore` 특성만 알아본다. 단일 DLL은 의존성이 없는 netstandard2.1이라 그 형식을 참조할 수 없다. 옵션 없이 부르면 `"Needs":null` 같은 여섯 필드가 남고, 기존 시험도 이 모양을 고정한다. 그래서 기본 모양은 바꾸지 않았다. 필요하면 게임의 직렬화 설정에서 null만 뺀다.

```csharp
// System.Text.Json
var compact = new JsonSerializerOptions { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
var json = JsonSerializer.Serialize(npc.Capture("my-game"), compact);
var data = JsonSerializer.Deserialize<AgentSnapshot>(json)!; // 읽을 때는 옵션이 필요 없다.

// Unity의 Newtonsoft.Json
var settings = new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore };
var text = JsonConvert.SerializeObject(npc.Capture("my-game"), settings);
```

- 여섯 필드만이 아니라 `LastSpokeAt`, `Execution.Current` 등 null인 값을 모두 뺀다. 개별 모듈의 기본 저장보다도 짧다.
- `WhenWritingDefault`나 `DefaultValueHandling.Ignore`는 쓰지 않는다. 0과 빈 목록이 빠져 필수 값을 잃는다.
- 빈 상태와 진행 중인 상태를 짧게 저장하고 기본 설정으로 읽어, 다시 저장한 내용과 이후 행동이 같은지 두 빌드에서 확인했다. Newtonsoft.Json은 13.0.2를 일반 .NET에서 단일 DLL과 확인했으며 Unity 플레이어, IL2CPP, Godot에서는 이 설정을 실행하지 않았다.
- 이미 null이 적힌 저장도 그대로 읽는다. 스키마 번호는 바뀌지 않는다.

### 공개판 `v1.0.0`과 주고받을 때

| 이 빌드의 저장 | 공개판, 기본 판독 설정 | 공개판, 모르는 필드를 거부하는 설정 |
| --- | --- | --- |
| 스키마 2, 기본 모양(`null` 포함) | 열린다 | **열리지 않는다.** `Could not find member 'Needs'` 같은 오류가 난다 |
| 스키마 2, 짧은 모양 | 열린다 | 새 필드에 값이 하나도 없으면 열린다 |
| 스키마 3, 두 모양 모두 | 복원할 때 거부한다 | 열리지 않는다 |

아래 두 항목은 후보 `69fbdf8`까지의 기록이다. 실제 배포 파일과 다시 확인한 결과와 되돌아가는 방법은 [1.0.1 로컬 후보](release-1.0.1.md)에 있다.

- **시험 범위.** 스키마 2의 공통 상태 네 가지인 빈 상태, 진행 중, 중단, 재시도 대기를 양방향으로 확인했다. 기본 판독 설정에서는 두 빌드가 서로의 스키마 2 저장을 읽었고 짧은 모양도 열렸다. 모르는 필드를 거부하는 설정의 결과는 위 표처럼 다르며, Newtonsoft.Json의 `MissingMemberHandling.Error`만 시험했다.
- **시험한 빌드.** [할당 변경](#계획이-없는-후보의-할당) 전 후보로 먼저 확인했고, 변경 뒤의 `69fbdf8`에서도 다시 확인했다. `69fbdf8`의 Unity 편집기와 .NET 교차 검사는 443 / 443이며, 거부되어야 하는 34건이 실제로 거부된 것을 포함한다. 공개판은 공개 커밋의 소스를 로컬에서 다시 빌드한 단일 DLL이다. .NET의 System.Text.Json과 Unity 6000.7.0f1 편집기의 Newtonsoft.Json 3.2.1로 읽었다. 배포된 `v1.0.0` 파일, Unity 플레이어, IL2CPP, Godot은 시험하지 않았다.
- **조용히 빠지던 값.** 1.0.1 전의 소스 빌드는 욕구가 없는 NPC의 진행 중이거나 중단한 일에 `Serves`만 있으면 스키마 2로 저장했다. 공개판은 이 값을 오류 없이 무시하고 다시 저장할 때 뺐다. 이제 스키마 3으로 저장해 공개판이 거부하게 한다. 이전 번호로 쓴 저장도 그대로 읽는다. `AgentSnapshot.FindV100Losses()`는 공개판이 잃을 값을 알려 준다.
- **스키마 3은 내리지 않는다.** 번호만 2로 고치면 공개판은 복원에 성공하고 새 값을 잃는다. 되돌리는 변환은 제공하지 않는다.
- **원본과 슬롯.** 업그레이드 전 저장을 고치지 않은 채 보관하고, 욕구, 개입, 이력, 배운 것, 말한 동기, `Serves`, `Teaches`를 쓰는 게임은 별도 슬롯에 저장한다. 공개판으로 돌아가면 보관한 원본부터 이어 간다.
- **빌드 구분.** `69fbdf8`과 합쳐진 `a2bf6e5`는 공개판과 번호가 같은 1.0.0이므로 번호로 구분할 수 없다. 지금 소스는 1.0.1이지만 로컬에서 만든 1.0.1끼리도 다를 수 있다. DLL의 SHA-256을 확인하고, 후보는 별도 NuGet 피드와 캐시(`NUGET_PACKAGES`)에서만 쓴다.

## 고치지 않은 세 가지

코드가 설계대로 움직이고 기대값과 입력이 맞지 않는 경우다. 검사를 통과시키려고 코드나 입력을 바꾸지 않았다.

**60틱 수면.** 4건 모두 미달이다. `rest`는 3틱마다 2씩 오르고 4틱의 화재로 9가 한 번 더해진다. 60틱에는 `60 / 3 × 2 + 9 = 49`라 기준 50에 1이 모자란다. 63틱에 51이 되어야 목표가 될 수 있고 잠은 그 뒤 2틱이 걸린다. 90틱까지 돌리는 시험에서는 잠을 끝낸다.

**300문제.** 시드 3에서 풀림과 안 풀림이 각각 50건 이상이어야 하는데 45 / 170이라 미달이다. 85건은 시작부터 목표가 이루어져 있고, 215건 중 45건만 네 단계 안에 풀린다. 모든 순서를 시도하는 별도 풀이와 불일치가 0건이므로 경로 찾기가 답을 놓친 것이 아니다. 이 생성기와 시드에서 풀리는 문제가 50건보다 적게 나왔다. 600문제 시험은 다른 표본이며 원래 기준을 대신하지 않는다.

**카페 `supplier_teaches`.** 납품업자에게 맡긴 결과 60을 배우면 경향이 `60 / 4 = 15` 오른다. 14틱에 두 번째 케이크가 필요할 때 납품업자는 `40 + 15 = 55`, 배운 것이 없는 오븐은 50이다. 그래서 1틱짜리 납품을 골라 15틱에 끝난다. 고정 기록의 `16:oven`은 납품업자에게서 배우지 않을 때의 결과다.

## 과거 기록: 이전 후보

**이 절의 수치는 개발 도중의 이전 후보에서 나왔다.** 위의 측정과 합치거나 최신 결과로 인용하지 않는다.

| 검사 | 당시 결과 |
| --- | --- |
| 실제 모델 동기 여섯 건 | 5 / 6, 미달. 장면만 되풀이한 말이 한 건 있었다. |
| 4K 렌더링, 작업자 켬 | 미달. 대기 포함 59.898fps, 20ms 초과 1개(20.0043ms) |

### 프레임 보고의 비용

답을 기다리는 동안 `PacedLlamaCppModel`은 프레임마다 단계 한 줄을 작업자에 보낸다. 그 줄을 미리 만들어 두고, 작업자는 줄을 나누지 않고 읽는다. 보내는 바이트, 쓰기와 알림 횟수, 단계 계산, 쉬는 시간은 같다.

| 20,000프레임, 같은 입력 | 전 | 후 |
| --- | ---: | ---: |
| 게임 쪽 쓰기 스레드 할당 | 88바이트/프레임 | 0 |
| 작업자의 줄 해석 할당, 줄을 읽는 비용 제외 | 88바이트/프레임 | 0 |
| 작업자의 줄 해석 시간 | 586.1ns | 663.7ns |
| 왕복 시간 | 8.44µs | 8.10µs |

할당은 60fps에서 각각 초당 약 5KB다. 가비지 수집을 부르는 양은 줄지만 **빨라졌다고 주장하지 않는다.** 시간 표본에서 줄 해석은 늘고 왕복은 줄어 방향이 엇갈렸다. 당시 미달한 프레임은 GPU를 13.4ms 기다렸으므로 이 변경으로 고쳐졌다고 볼 근거가 없다. `Npc.PacedWorker.exe`는 소스에서 다시 빌드해야 바뀐다. 이전 작업자와도 규약이 같다.

### 계획이 없는 후보의 할당

`Decide`는 후보를 평가할 때마다 경로 검사용 클로저 32바이트를 만들었다. `Step`이 없는 후보에도 만들었으므로 계획을 쓰지 않는 게임도 비용을 냈다. 이제 규칙을 만들 때 `Step`으로 나누어 단계가 있는 후보만 만든다. 평가 순서와 횟수, 점수, 저장은 같다.

| 후보 하나당, 단일 DLL, .NET 11.0.1 | 전 | 후 |
| --- | ---: | ---: |
| 단계 없는 후보의 경로 검사용 클로저 | 32바이트 | 0 |

후보 1, 2, 3, 6개와 막힌 후보, 허용된 후보에서 모두 같았다. NPC 128명, 16,384틱의 진단 작업에서는 `Decide`와 `Pursue`의 할당이 업데이트당 약 45바이트 줄었다. 전체의 약 0.8%다. 단계가 있는 후보의 비용은 그대로이며 **빨라졌다고 주장하지 않는다.** 공개판보다 많은 나머지 할당은 남아 있다.
