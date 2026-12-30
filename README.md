# NPC Autonomy Kit

**NPC가 경험을 기억하고, 상황에 맞춰 할 일을 바꾸고, 동료와 협력하도록 돕는 C# 라이브러리입니다.** 전투가 없는 게임에도 쓸 수 있습니다. 기본 판단은 모델 없이 동작하고, 대화 생성에는 로컬 LLM을 연결할 수 있습니다.

[플레이 화면](#장르별-플레이-화면) · [빠른 시작](#빠른-시작) · [현재 성능](#현재-성능) · [엔진별 설치](#내-게임에-넣기) · [English](README.en.md) · [이슈 등록](https://github.com/CianJS/npc-autonomy-kit/issues/new/choose) · [기여하기](CONTRIBUTING.md) · [MIT](LICENSE.md)

## 장르별 플레이 화면

[직접 플레이하기](samples/UnityPlay/README.md) · [RPG](#rpg) · [생활 시뮬레이션](#생활-시뮬레이션) · [카페 경영](#카페-경영) · [스포츠](#스포츠) · [리듬](#리듬) · [전쟁 RTS](#전쟁-rts) · [생존](#생존)

**Unity 6 샘플 게임 7개**에 NPC Autonomy Kit 1.0.1을 연결하고 키보드와 마우스 입력을 재생하며 게임 카메라로 녹화했습니다. 키트가 NPC의 행동을 고릅니다. 대사가 필요하면 로컬 모델을 연결할 수 있습니다. 이름 옆 `Local AI` 아이콘은 답을 기다리는 동안 돌다가 대사가 뜨면 체크 표시로 바뀝니다. 게임에서는 [작동 표시와 응답 시간](docs/gameplay/README.md#대화-표시-설정)을 각각 켜고 끌 수 있습니다.

### RPG

치료를 거절하자 동료 리엔이 물약을 가져다 놓습니다. 체력은 17로 유지되고, 플레이어가 직접 물약을 마신 순간에만 35로 오릅니다.

<a href="docs/gameplay/rpg.gif"><img src="docs/gameplay/rpg.gif" alt="리엔은 치료를 강행하지 않고 물약을 전달합니다. 물약을 쓸 시점은 플레이어가 정합니다." width="600"></a>

<details>
<summary>같은 장면에서 치료를 수락하면 어떻게 될까요?</summary>

리엔이 바로 치료해 체력이 17에서 40으로 회복됩니다. 물약은 소모하지 않습니다.

<a href="docs/gameplay/rpg-accept.gif"><img src="docs/gameplay/rpg-accept.gif" alt="치료 수락 후 체력이 40까지 회복되는 게임 화면" width="600"></a>

</details>

### 생활 시뮬레이션

빌린 삽을 돌려주지 않고 씨앗을 부탁하면 아라는 자기 꽃부터 돌봅니다. 삽을 돌려주고 다시 부탁하자, 이번에는 씨앗을 건넵니다.

<a href="docs/gameplay/life.gif"><img src="docs/gameplay/life.gif" alt="같은 라운드에서 신뢰가 회복되자 아라가 같은 부탁에 다르게 반응합니다." width="600"></a>

### 카페 경영

주전자가 과열되면 누리가 커피 추출을 멈추고 컵 세 개를 씻습니다. 그동안 플레이어가 주전자를 고치면 누리가 추출대로 돌아와 주문 두 잔을 마칩니다.

<a href="docs/gameplay/cafe.gif"><img src="docs/gameplay/cafe.gif" alt="누리가 주전자 고장을 보고 컵을 씻은 뒤 다시 커피를 내립니다." width="600"></a>

### 스포츠

플레이어가 9번 선수를 빈 공간으로 움직이자 수비에 막힌 7번 준이 패스합니다. 공을 받은 플레이어가 슛을 성공시켜 12대 10에서 14대 10이 됩니다.

<a href="docs/gameplay/sports.gif"><img src="docs/gameplay/sports.gif" alt="준이 수비수 너머 빈 곳으로 패스하고, 9번이 공을 받아 득점합니다." width="600"></a>

### 리듬

플레이어가 두 박자로 신호를 보내면 드러머 비트가 합류합니다. 비트가 박자를 잡아 주는 동안 플레이어가 여덟 번의 입력을 모두 맞혀 콤보를 완성합니다.

<a href="docs/gameplay/rhythm.gif"><img src="docs/gameplay/rhythm.gif" alt="기타로 시작한 연주에 드럼이 합류하고, 플레이어가 박자를 맞출 때마다 콤보가 오릅니다." width="600"></a>

### 전쟁 RTS

플레이어가 전차 3대를 북쪽으로 보내 적 자주포를 집중 공격합니다. 공격 헬기 조종사 서린은 전차가 떠난 남쪽 길로 날아가 적 기갑 차량 3대를 격파합니다. 전차를 남쪽으로 보내면 서린은 북쪽을 엄호합니다.

<a href="docs/gameplay/strategy.gif"><img src="docs/gameplay/strategy.gif" alt="플레이어가 북쪽 자주포를 지정하는 동안 서린의 헬기가 남쪽 적 부대를 막아 본부를 지킵니다." width="600"></a>

### 생존

함께 쉼터를 짓던 해솔이 갈증이 심해지자 잠시 망치를 내려놓습니다. 플레이어가 불씨를 지키는 사이 물을 정수해 마시고, 돌아와 남은 공사를 마칩니다.

<a href="docs/gameplay/survival.gif"><img src="docs/gameplay/survival.gif" alt="해솔이 목을 축이고 돌아와 플레이어와 함께 쉼터를 완성합니다." width="600"></a>

[다른 선택으로 다시 해 보기](samples/UnityPlay/README.md#조작하기) · [대화 표시 설정](docs/gameplay/README.md#대화-표시-설정) · [대사와 실측값](docs/gameplay/README.md#녹화에서-실제로-표시된-문장)

<details>
<summary><strong>내 게임에서 무엇을 구현해야 하나요?</strong></summary>

- **게임**이 이동, 충돌, 점수, 아이템 사용과 같은 규칙을 구현합니다. 어떤 행동이 가능한지 알려 주고 실제로 끝난 작업의 결과를 키트에 전달합니다.
- **키트**가 신뢰, 욕구, 동의 여부와 작업 결과를 바탕으로 다음 행동을 고릅니다. 위 샘플은 모델을 꺼도 같은 입력에서 같은 행동과 결과를 보였습니다.
- **선택 사항인 로컬 LLM**은 선택한 행동과 인물 정보를 받아 대사를 만듭니다. 녹화에는 Kanana 1.5 2.1B를 사용했습니다. 게임은 유효한 응답만 표시합니다.

[게임 규칙](samples/UnityPlay/Assets/Play.cs) · [RTS 전선 판단](samples/UnityPlay/Assets/Battle.cs) · [대화 연결](samples/UnityPlay/Assets/LiveSpeech.cs) · [녹화에 사용한 입력](samples/UnityPlay/Inputs/plays.txt)

</details>

[장르 목록으로 돌아가기](#장르별-플레이-화면)

## 빠른 시작

> [공개판 v1.0.0 다운로드](https://github.com/CianJS/npc-autonomy-kit/releases/tag/v1.0.0) · 이 문서의 게임 화면과 성능 수치는 **1.0.1 소스 빌드** 기준입니다. 업그레이드할 때는 별도 NuGet 피드와 캐시를 사용하고 저장을 백업하세요. 새 기능을 쓴 스키마 3 저장은 공개판에서 열리지 않습니다. [빌드와 저장 호환성](docs/release-1.0.1.md) · [남은 검증 항목](docs/integration-1.0.md)

[.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0)와 Git을 설치한 뒤 다음 명령을 실행하세요. 처음 빌드할 때 NuGet에 접속할 수 있습니다. 게임 엔진이나 모델을 설치하지 않아도 됩니다.

```sh
git clone https://github.com/CianJS/npc-autonomy-kit.git
cd npc-autonomy-kit
dotnet build integrations/Shared -c Release
dotnet run --project verification/EngineAdapters -c Release
```

`TRANSITION_PASS`가 7줄 나오면 일곱 장르의 기본 행동 전환을 확인한 것입니다. 예를 들어 `brew → wash_cups`는 커피를 내릴 수 없을 때 누리가 설거지로 전환했다는 뜻입니다. [그래픽 샘플 실행](samples/UnityPlay/README.md#시작하기)과 [대사 생성](docs/gameplay/README.md#질문을-바꿔-실행하기)은 따로 해볼 수 있습니다.

- **직접 선택해 보기** · [여관 예제](#여관에서-첫-선택-해-보기)에서 손님을 맞거나 음식을 나르고 직원의 반응을 확인하세요.
- **엔진에 연결하기** · [설치 파일 만들기](#내-게임에-넣기) → [Unity](docs/engine-adapters.md#unity-6) · [Godot](docs/engine-adapters.md#godot-48-net) · [Unreal 실험판](docs/engine-adapters.md#unreal-engine-5)
- **대화 생성하기** · [로컬 모델 설정](#npc가-직접-만든-대화)에서 NPC의 성격과 기억을 반영한 문장을 생성해 보세요.

<details>
<summary><strong>C#으로 카페 장면 연결하기</strong></summary>

위 빌드로 생긴 `integrations/Shared/bin/Release/netstandard2.1/`의 `Npc.Engine.dll`과 `Npc.Autonomy.dll`을 [같은 프로젝트에서 함께 참조](verification/EngineAdapters/EngineAdapters.csproj)하세요. 이때 개별 모듈용 DLL과 섞지 마세요. 다음은 .NET 11 콘솔 프로젝트의 `Program.cs` 예시입니다.

```csharp
using System;
using Npc.Engine;

using var npc = new EngineAgent(new ActorConfig
{
    Game = "Cafe", Id = "barista",
    Actions = [
        new() { Id = "brew", Target = "kettle", Priority = 35 },
        new() { Id = "wash_cups", Priority = 12 }
    ]
});

if (!npc.Step(0)) return;
Console.WriteLine(npc.ActionId);               // brew
long brewing = npc.Ticket;

npc.SetAvailable("brew", false);               // 주전자가 고장 났다
if (!npc.Step(2)) return;
Console.WriteLine(npc.ActionId);               // wash_cups
long washing = npc.Ticket;
Console.WriteLine(npc.Finish(brewing, true)); // False

// 이 예제에서는 컵을 즉시 씻는다. 게임에서는 실제 완료 시점에 호출한다.
if (npc.ActionId == "wash_cups" && npc.Finish(washing, true))
    Console.WriteLine("세척 완료");
```

`Step`에는 게임의 시뮬레이션 틱을 전달합니다. 행동을 시작할 때 받은 `Ticket`을 해당 작업과 함께 보관하세요. 주전자가 고장 나면 추출 티켓은 무효가 됩니다. 세척 중에 추출 완료 신호가 늦게 와도 세척 작업이 끝나지 않습니다. 게임은 `Finish`가 성공할 때만 보상이나 세계 상태를 한 번 반영합니다.

Unity에서는 [`AutonomousNpc`](integrations/Unity/Runtime/AutonomousNpc.cs)의 `ActionStarted`로 행동 ID와 티켓을 받습니다. 동의가 필요한 행동은 `ConsentRequested`에서 플레이어의 답을 기다린 뒤 `Consent`로 전달하세요.

</details>

## 현재 성능

**기본 판단은 CPU만으로 실행됩니다.** 로컬 모델을 쓰는 경우에도 대사가 생성되는 동안 NPC의 이동과 작업을 계속 진행할 수 있습니다. [대화 연결 방법](docs/conversation.md)

**12월 30일 로컬 소스 검증** · Ryzen 9 5900X와 RTX 3070 Ti로 확인한 단일 PC 결과입니다.

- NPC 128명이 각자 행동 8개를 비교할 때 1틱 p95는 3회 측정에서 1.37~1.42ms, 할당량은 틱당 844,458B였습니다.
- NPC 128명의 판단과 로컬 모델이 논리 코어 하나를 공유할 때 양쪽 모두 한국어 대화 23건을 완료했습니다. 응답 중앙값은 6.65→6.67초, p95는 9.26→8.28초, 최장은 10.33→8.72초였습니다. 느린 응답을 줄이는 대신 일반 대화에서 두 번째 문장을 생략할 수 있습니다.
- 4K에서 한 프레임을 9회 그리는 [Unity 고부하 검사](docs/rendering.md)에서 속도 조절 GPU 작업자는 8건을 완료하고 평균 59.919fps를 기록했습니다. CPU와 GPU를 자동 선택할 때 기본 렌더링은 57.82fps였습니다. `-Buffered -PreciseClock -ResolveOnce`로 프레임 3개를 겹쳐 처리한 별도 설정에서는 2분간 59.997fps, 대화 48건 완료, 20ms 초과 0회였습니다. 세 프레임을 함께 처리하면 표시 지연이 늘 수 있습니다.

### 이전 측정과 비교하기

아래는 2026년 12월 29일, Windows x64에서 Ryzen 9 5900X와 RTX 3070 Ti 8 GB로 `1.0.1` 소스 빌드를 측정한 기록입니다. 각 행은 별도 실험입니다. CPU 스레드를 제한했지만 저사양 실기기 성능은 확인하지 않았습니다.

| 항목 | 측정 결과 |
| --- | --- |
| 판단 | NPC 128명이 각자 가진 행동 8개 중 한두 개를 실행할 수 있을 때 전체 1틱의 p95는 **0.47–0.49ms**였습니다. 8개 모두 가능하면 **1.26–1.28ms**였습니다. |
| 탐색 | 목표와 무관한 일 8개가 섞였을 때 [`Aim.FocusSearch`](docs/ports.md#여러-단계를-스스로-이어-가기)를 켜면 64개 상태 안에 해결한 경우가 **6/14 → 14/14**로 늘었습니다. |
| 대화 | 렌더링 없이 한국어 대화 23건씩을 생성했습니다. 응답 중앙값은 CPU 1스레드 **5.96초**, 2스레드 **3.26초**, GPU 전체 적재 **145ms**였습니다. |
| 4K | 렌더링 중 기본 GPU 서버로 대화를 생성하면 평균 **58.162fps**, 프레임 시간 p99 **28.384ms**였습니다. 생성 속도와 렌더링 설정을 함께 조절하면 평균 **59.997fps**, p99 **16.675ms**였습니다. |

**4K 기본 설정에서는 60fps 목표에 미달했습니다.** 프레임을 안정화한 설정에서는 대화 응답 중앙값이 281ms에서 1,034ms로 늘었습니다.

<details>
<summary><strong>측정 조건과 한계</strong></summary>

p95와 p99는 각각 측정값의 95%, 99%가 그 시간 이내였다는 뜻입니다.

- **판단과 메모리** · 틱은 게임에서 정한 판단 주기입니다. 렌더링과 대화는 제외했습니다. 논리 프로세서 2개로 제한하고 계층형 컴파일을 끈 상태에서 각 실행마다 64틱을 준비한 뒤 512틱을 측정했습니다. 가능한 행동 목록을 재사용한 뒤, 한두 개만 가능할 때 틱당 관리 힙 할당량은 969,795B에서 668,861B로 줄었습니다. 8개 모두 가능할 때는 차이가 거의 없었습니다. [군중 검사](verification/EngineAdapters/CrowdProbe.cs)
- **계획** · 7개 장르에서 기본 상황과 변경 상황을 하나씩 실행했습니다. 목표 달성은 최종 게임 상태로 확인했습니다. 일반 판단 시간은 논리 프로세서 1개에서 조건별 1,120회 따로 측정했습니다. 무관한 일이 8개일 때 선별 탐색을 켜면 일반 판단 p95가 290.0μs에서 30.5μs로 줄었습니다. 무관한 일이 없으면 20.8μs에서 23.7μs로 늘었습니다. 후보가 적다면 `FocusSearch = false`로도 비교해 보세요. [계획 검사](verification/StrategyTrial/FocusCheck.cs)
- **대화** · Kanana 1.5 2.1B Q4_K_M으로 조건별 23건 모두 표시·내용 검사를 통과했습니다. 서버 시작 시간을 뺀 p95는 CPU 1스레드 8.12초, 2스레드 4.44초, Vulkan 33개 레이어 적재 시 326ms였습니다. [대화 검사](tools/Demo-Conversation.ps1) · [GPU 설정](docs/gpu.md)
- **렌더링** · GIF와 별도의 Unity 6 카페 부하 장면을 창 없이 D3D11, 3840×2160, 4× MSAA로 프레임당 9회 그렸습니다. 준비 120프레임 뒤 1,200프레임 중 20ms를 넘은 횟수는 모델을 끄면 0회, 기본 GPU 서버는 61회, 생성 속도만 조절하면 16회, 속도 조절에 `-Buffered -PreciseClock -ResolveOnce`를 더하면 0회였습니다.
- **장시간 확인** · 마지막 설정에서 7,200프레임 평균 59.998fps, p99 16.677ms, 20ms 초과 0회였습니다. 대화 48건 모두 단서와 기한 조건을 통과했습니다. 세 프레임을 동시에 처리하면 표시 지연이 늘 수 있습니다. 중간 렌더링 결과를 읽는 게임에는 `-ResolveOnce`가 맞지 않습니다. 다른 게임이나 GPU에서 60fps를 보장하지 않습니다. [렌더링 검사](verification/measure-render.ps1) · [선택 설정과 제약](docs/rendering.md)

</details>

## 내 개발 환경에서 쓸 수 있나요?

**C#에서 .NET Standard 2.1 DLL을 참조할 수 있으면 기본 판단 기능을 연결할 수 있습니다.** 공개판 DLL을 쓰면 키트를 다시 빌드할 필요가 없습니다. 이 저장소의 소스와 샘플을 빌드할 때는 .NET 11 SDK를 설치하세요.

| 개발 환경 | 연결 방법 | 실제 확인한 범위 |
| --- | --- | --- |
| Unity 6 | [UPM 설치와 Inspector 설정](docs/engine-adapters.md#unity-6) | Windows x64 Mono와 Linux x64 IL2CPP 플레이어에서 7개 장르의 행동과 저장 검사 |
| Godot 4.8 .NET | [GDScript 애드온](docs/engine-adapters.md#godot-48-net) 또는 C# DLL 참조 | Windows·Linux x64에서 에디터 클래스 등록과 GDScript 게임 실행 |
| Unreal Engine 5 | [C++ 소스 플러그인과 Blueprint 컴포넌트](docs/engine-adapters.md#unreal-engine-5) | 실험 단계. Linux x64에서 C++과 네이티브 라이브러리 연결 검사. 에디터와 Blueprint 빌드는 미검증 |
| 그 밖의 C# 게임 | 단일 DLL 또는 .NET 10용 개별 모듈 중 하나 선택 | Windows에서 빌드·패키지 검사, Ubuntu에서 .NET 10·11로 두 방식 모두 7개 장르 검사 |
| 로컬 LLM 선택 기능 | 기본 패키지에 `Npc.LocalLlm` 추가 | Windows CPU·Vulkan과 Linux CPU·CUDA에서 실행. [Linux 내용 검사 결과](docs/engine-adapters.md#로컬-대화) |

엔진 컴포넌트는 **소스 빌드 전용**입니다. Unity에서 macOS ARM64 앱 빌드와 iOS Xcode 프로젝트 생성까지 확인했습니다. Mac·모바일 실기기, Android 빌드, 콘솔, 최저 사양은 미검증입니다. [플랫폼별 확인 범위](docs/engine-adapters.md) · [기존 엔진 검사](docs/release-1.0.1.md#엔진과-실제-모델) · [자동 검사](https://github.com/CianJS/npc-autonomy-kit/actions/workflows/ci.yml)

## 내 게임에 LLM이 필요한가요?

게임은 NPC가 볼 수 있는 정보와 가능한 행동, 성공 조건을 정합니다. 키트는 그 안에서 다음 행동을 고르고 게임이 실제 결과를 반영합니다.

| 만들고 싶은 장면 | 시작하는 방법 |
| --- | --- |
| 손님이 몰리자 손이 빈 직원이 먼저 나선다 | 모델 없이 [사건에 반응하기](docs/ports.md#본-일에-스스로-나서기)를 사용합니다. |
| 재료가 떨어지면 다른 경로로 주문을 완성한다 | [계획기](docs/ports.md#여러-단계를-스스로-이어-가기)에 각 행동의 조건과 효과를 알려 줍니다. 가능한 순서를 모두 쓸 필요는 없습니다. |
| NPC가 어제 받은 선물을 기억하고 자기 말투로 답한다 | [로컬 LLM 대화](docs/conversation.md)를 연결합니다. 게임이 기억과 상황을 전달하면 모델이 새 문장을 만듭니다. |

핵심 판단은 게임 엔진, GPU, 네트워크 없이 실행됩니다. 대사를 미리 작성해도 됩니다. 사건 대응, 여러 단계 계획과 아래 전략 기능을 쓰려면 소스에서 빌드하세요.

### 여러 해결책 중 하나를 고를 때

**먼저 모델 없이 시작하세요.** 평소 임무로 길을 찾지 못하면 게임이 주변 물건과 추가 행동을 알려 줍니다. `new StrategyAdvisor(planWhenDeferred: true)`를 쓰면 키트가 비용을 따져 새로운 순서를 찾습니다. 로컬 LLM을 연결하면 키트가 후보를 좁힌 뒤 여러 선택지가 남을 때만 모델이 하나를 고르거나 거절합니다. 실제 실행과 동의 확인은 게임이 맡습니다.

| 이 소스에서 확인한 장면 | 모델 없이 짧게 탐색 | 로컬 LLM 연결 |
| --- | --- | --- |
| 수로가 막힌 마을에 식량 보내기 | 노새로 세 번 운반한 뒤 배급 | 같은 순서로 완료, 추론 0회 |
| 편지 배달을 서두르던 4명의 성격을 절약형으로 바꾸기 | 4명 모두 기존 이동 수단 유지 | 3명이 유료 자전거에서 무료 도보로 변경 |
| 온천 약속이 있는 누리에게 창고 정리 부탁하기 | 한 번 거절하고 마당을 계속 씀 | 똑같이 행동하며 거절 이유를 새 대사로 표현 |

12월 28일 실험에서는 7개 장르의 14개 상황에서 양쪽 모두 목표를 달성했고 13개는 순서도 같았습니다. 당시 한도에 걸렸던 바쁜 카페는 현재 기본 탐색으로 해결했습니다. 다섯 박 합주와 9단계 온실은 `completeWithRules: true`로 모델이 네 번 선택한 뒤 남은 순서를 CPU가 찾아 마쳤습니다. [이전 비교 결과](docs/llm-comparison.md) · [연동 방법](docs/ports.md#막힌-목표의-순서를-로컬-모델에-묻기) · [장면 직접 바꿔 보기](verification/StrategyTrial/README.md)

소스 빌드에서 새 목표는 [`Aim.FocusSearch`](docs/ports.md#여러-단계를-스스로-이어-가기)로 관련된 행동을 자동 선별합니다. 플레이어가 대화하는 동안 다른 NPC가 막힌 일을 풀게 하려면 [`CpuStrategyQueue`](docs/ports.md#대화-중에도-별도-cpu-예산으로-요청-분산하기)를 사용하세요. 약속이나 금액 등은 [게임 기록](docs/conversation.md#장부나-약속을-확인할-때)으로 바로 답할 수도 있습니다.

## 여관에서 첫 선택 해 보기

여관 주인이 쟁반을 들고 나오면 직원 누리가 손님을 맞습니다. 주인이 먼저 손님을 맞으면 누리는 빈 그릇을 치웁니다. 혼자 몇 번 더 상을 나른 누리가 도와 달라고 했을 때 계속 거절하면, 이번엔 **“그럼 계산대에서 장부 보면서 셈만 받아 주실래요?”** 하고 제안합니다.

[빠른 시작](#빠른-시작)에서 받은 저장소의 루트에서 실행하세요.

```sh
dotnet build src/Npc.Autonomy -c Release
dotnet run --project samples/Inn -c Release -- --play
```

첫 질문에 `1`을 입력하면 음식을 나르고, `2`를 입력하면 손님을 맞습니다. 두 경우에 누리가 어떤 일을 시작하는지 비교해 보세요. 뒤이어 도움을 청하면 장부를 계속 쓸지 함께 나를지 고를 수 있습니다. 이 예제의 대사는 미리 작성된 표현입니다.

선택 결과와 저장·복원을 자동으로 확인하려면 다음 명령을 실행하세요.

```sh
dotnet run --project samples/Inn -c Release -- --verify
```

`INN_PASS first=greet`와 `INN_PASS first=tidy`가 모두 나오면 두 가지 첫 행동을 확인한 것입니다. [여관 코드](samples/Inn/InnScenes.cs)에서 업무 후보를 바꿔 볼 수 있습니다.

`dotnet run --project samples/Inn -c Release -- --promise`로 [누리가 약속을 지키거나 철회한 뒤 다미가 다음 일을 누구와 할지](docs/social.md#동료가-약속을-지키면-다음-선택도-달라질까) 비교할 수 있습니다.

다른 비전투 게임도 해 보려면 `dotnet run --project samples/Archive -c Release`로 [파도 기록관](samples/Archive/README.md)을 여세요. 첫날 서가를 선점하면 사서가 책을 옮길 다른 곳을 찾습니다. `-- --verify`를 붙이면 동료가 부탁을 거절하거나 제본에 실패한 뒤의 선택과 신뢰를 90일간 저장·복원하며 검사합니다.

## 같은 연주를 들은 손님들은 어떻게 반응할까요?

연우는 박수를 치고, 내일 일찍 떠날 소담은 눈을 비비며 연주자를 돌아봅니다. 직원은 서빙을 계속하고, 자리에 없던 사람은 반응하지 않습니다. 이어서 야시장에 함께 가기로 한 약속을 저장하고 불러옵니다. 다른 일을 하려는 플레이어에게 동료가 한 번만 의사를 다시 묻고, 마지막 선택은 플레이어가 합니다.

[이 장면과 새 API](docs/social.md)는 **이 소스 빌드**에서 사용할 수 있습니다. 기존 `v1.0.0` 다운로드 파일에는 포함되지 않습니다. 모델 없이 실행하려면 다음 명령을 사용하세요. `--change`를 빼면 약속을 지킵니다.

```sh
dotnet build src/Npc.LocalLlm -c Release
dotnet run --project samples/Conversation -c Release -- --social --offline --change --verify
```

## 누리에게 먼저 세운 일정이 있다면?

누리는 저녁에 온천에 가려고 합니다. 플레이어가 창고 일을 부탁하면 한 번은 거절하고, 다시 부탁하면 온천을 포기하고 따라옵니다. 화가 난 날에는 몇 번을 불러도 거절하고, 따라붙어도 혼자 다녀옵니다. 저장하고 불러와도 몇 번 거절했는지 잊지 않습니다. 무엇을 거절할지는 게임의 규칙으로 정합니다. 이 기능도 **이 소스 빌드**에서 사용할 수 있으며, [호출 순서](docs/social.md#자기-일정을-지키게-할-때)에 연결 방법이 있습니다.

```sh
dotnet build src/Npc.LocalLlm -c Release
dotnet run --project samples/Conversation -c Release -- --own-plan --offline --verify
```

## NPC가 직접 만든 대화

다음은 [여관 대화 검사](samples/Conversation/Program.cs)에서 기록한 한국어 대화입니다. 게임은 누리의 성격과 말투, 지난 장날 받은 선물, 현재 상황을 알려 줬습니다. 답변 후보는 제공하지 않았습니다.

> **사장님**　지난 장날에 내가 뭘 줬는지 기억나?
>
> **누리**　네, 사장님께서 귤 향 주머니를 선물해주셨던 걸 기억합니다. 감사합니다.
>
> *NPC와 대화를 저장한 뒤 다시 불러왔습니다.*
>
> **사장님**　그 선물은 어디에 달아 두고 싶어?
>
> **누리**　저는 그 귤 향 주머니를 앞치마에 달아두고 싶어요. 항상 제 작업 공간에서 상쾌한 기분을 느끼고 싶어서요.

Windows x64와 PowerShell 7에서 저장소 루트의 첫 명령을 한 번 실행합니다. llama.cpp와 Kanana 1.5 2.1B 모델을 내려받습니다. 모델 파일은 약 1.52 GB입니다.

```powershell
./tools/Install-LocalModel.ps1 -Conversation
./tools/Demo-Conversation.ps1 -Threads 2 -Genre Inn
```

위 질문을 직접 입력해 보세요. 빈 줄을 보내면 끝납니다. 생성 문장은 실행에 따라 달라질 수 있습니다.

**이 소스 빌드는 대화 생성에 GPU를 우선 사용합니다.** 이전에 CPU용으로 설치했다면 위 설치 명령을 한 번 더 실행하세요. 검증된 기존 모델을 재사용합니다. 실행 시 `backend=Vulkan gpu_layers=33/33`처럼 실제로 GPU에 올린 레이어 수가 표시됩니다. 자동 모드에서는 GPU를 쓸 수 없으면 CPU로 시작합니다.

| 확인할 장면 | 실행할 명령 |
| --- | --- |
| 두 NPC가 주문을 나누고 일을 마치는 대화 | `./tools/Demo-Conversation.ps1 -Threads 2 -Pair` |
| 연주를 들은 두 손님의 반응과 동료의 약속 확인 | `./tools/Demo-Conversation.ps1 -Threads 2 -Social` |
| 자기 일정이 있는 누리가 부탁을 한 번 거절하는 대사 | `./tools/Demo-Conversation.ps1 -Threads 2 -OwnPlan` |
| GPU 메모리를 적게 쓰도록 8개 레이어만 올려 보기 | `./tools/Demo-Conversation.ps1 -Social -GpuLayers 8 -Verify` |
| 기억·감정·상황·성격을 하나씩 바꿨을 때의 대답 | `./tools/Demo-Conversation.ps1 -Threads 2 -Compare` |
| 위의 저장·복원 장면을 포함한 8개 장르 대화 검사 | `./tools/Demo-Conversation.ps1 -Threads 2 -Verify` |

[현재 성능](#현재-성능)에서 CPU와 GPU의 대화 응답 시간을 비교할 수 있습니다. 서버를 시작할 때 준비 추론을 한 번 수행하며 이 시간은 응답 시간과 별도입니다. `-GpuLayers all`로 전체 GPU 적재를 요구하거나 `-GpuLayers 0`으로 CPU만 사용할 수 있습니다. [설정과 측정 조건](docs/gpu.md)을 확인하세요.

첫 대화에서 프레임이 끊긴다면 로딩 중에 [`await NpcAgent.WarmUpSpeechAsync();`](docs/conversation.md#첫-대화-준비)를 한 번 호출해 보세요. 게임과 모델이 CPU를 나눠 쓴다면 실행 명령에 `-PreferGame`을 붙여 비교할 수 있습니다. 둘 다 이 소스 빌드의 선택 기능이며, 효과는 [렌더링 병행 측정](docs/rendering.md)에 정리했습니다.

화질과 답변 길이를 유지하면서 60fps를 목표로 한다면 `./tools/Start-AdaptiveModel.ps1`로 서버 두 개를 띄우고 요청마다 부하에 맞는 쪽을 고르게 할 수 있습니다. 이 소스 빌드에서 직접 켜는 기능이며 이미 공개된 1.0.0 다운로드 파일과 NuGet 패키지에는 없습니다. 모델 두 벌의 메모리가 필요하고 CPU와 VRAM을 더 쓰며 답이 늦어질 수 있습니다. 60fps를 보장하지는 않습니다. CPU 사용을 줄이려면 `-ReliefThreads 4`처럼 스레드 수를 제한하세요. 이렇게 직접 지정하면 일부 CPU에서 적용되는 자동 코어 배치는 꺼집니다. [C# 연결 코드와 선택 규칙](docs/gpu.md#부하에-맞춰-서버-고르기)을 확인하세요.

게임의 프레임 시간에 맞춰 대사 생성을 늦추는 작업자도 Windows x64용 소스 빌드에서 선택할 수 있습니다. 기존 HTTP 연결은 그대로 동작합니다. [빌드와 연결 방법](docs/gpu.md#프레임에-맞춰-생성-늦추기)을 확인하세요.

플레이어의 자유로운 말에 NPC가 한 문장으로만 답하게 하려면 `-SingleSentence`를 붙이세요. 이 소스 빌드의 선택 기능이며 기존 `v1.0.0` 다운로드 파일에는 없습니다.

```powershell
./tools/Demo-Conversation.ps1 -GpuLayers 24 -Threads 1 -SingleSentence -Verify
```

기본 HTTP 모델은 최근 생성 속도와 남은 시간을 보고 자유 대화에서만 두 번째 문장을 생략할 수 있습니다. 대사의 이유까지 중요하면 `Intent`나 `Motive`를 지정하거나 `new LlamaCppModel(18083, singleSentence: false, adaptToBudget: false)`로 자동 전환을 끄세요. [적용 범위와 C# 설정](docs/conversation.md#한-문장으로-답하기)

“창고 정리 끝냈어?”처럼 게임 상태를 묻는 질문에는 [공개 기록 조회](docs/conversation.md)를 연결하세요. `SpeechScene.ReadRecords`에 공개 가능한 현재 상태를, `RecallRecord`에 기억을 읽는 함수를 지정하면 질문과 맞는 기록을 찾아 답합니다. 근거가 모호하면 모른다고 답합니다. 일반 생성 대사는 틀릴 수 있으니 정확한 문구가 필요하면 [검수한 문장](docs/dialogue.md)을 쓰세요. 보상과 세계 상태는 게임에서만 바꿉니다.

## 내 게임에 넣기

이 소스에서 [엔진 연결부](docs/engine-adapters.md)는 기본 16단계까지 계획합니다. 긴 목표는 `MaxSteps`와 `MaxStates`를 함께 설정하고 `LastPlanBlock`으로 탐색 한도와 경로 부재를 구분하세요. [전략 기억](docs/ports.md)을 사용하는 게임은 캐릭터와 함께 저장해야 거절이 유지됩니다. `AllowRetry`는 같은 제안을 다시 허용하며 실행 동의는 별도로 받습니다.

**Inspector·GDScript·Blueprint로 연결하려면** 아래 명령을 저장소 루트에서 실행하세요. .NET 11 SDK와 PowerShell 7이 필요합니다. 비어 있는 출력 폴더를 지정하면 Unity용 `.tgz`, Godot·Unreal용 `.zip`과 SHA-256 목록이 생성됩니다. 기본 DLL은 포함돼 있습니다. [설치 방법과 7개 장르 예시](docs/engine-adapters.md)

```powershell
pwsh -File tools/Pack-EngineAdapters.ps1 -OutputDirectory artifacts/engines
```

**원하는 캐릭터와 대화창을 지정할 수 있습니다.** Unity에서는 캐릭터에 `Autonomous NPC`를 붙이고 `NPC Dialogue`의 View에 게임의 대화창을 연결하세요. Godot .NET에서는 캐릭터 아래에 `AutonomousNpc`와 `NpcDialogue`를 추가하고 기존 Label을 지정하세요. 기본 말풍선을 쓰거나, 대화 기능을 빼고 행동만 맡길 수도 있습니다. 로컬 모델을 쓸 Unity 프로젝트라면 위 명령에 `-IncludeUnityModel`을 붙이고 생성된 두 패키지를 설치하세요. [캐릭터·UI 설정과 대화 예제](docs/engine-adapters.md#캐릭터와-대화창-연결)

**빌드 없이 설치하려면** [NPC-Autonomy-Kit-1.0.0.zip](https://github.com/CianJS/npc-autonomy-kit/releases/download/v1.0.0/NPC-Autonomy-Kit-1.0.0.zip)을 풀고 [공개판 설치 안내](https://github.com/CianJS/npc-autonomy-kit/blob/v1.0.0/docs/install.md)에 따라 `Packages`나 `Modules`에서 필요한 파일을 가져가세요. NuGet 패키지와 SHA-256 목록은 [릴리스 페이지](https://github.com/CianJS/npc-autonomy-kit/releases/tag/v1.0.0)에 있습니다.

소스에서 직접 빌드하면 아래 경로에 파일이 만들어집니다. 두 번째 명령은 로컬 모델을 연결할 때만 필요합니다.

```sh
dotnet pack src/Npc.Autonomy -c Release
dotnet pack src/Npc.LocalLlm -c Release
```

| 대상 | 연결 방법 |
| --- | --- |
| Unity | `artifacts/com.cianjs.npc-autonomy` 폴더를 프로젝트의 `Packages`로 복사 |
| Godot .NET, C# 게임 | 위 폴더의 `Npc.Autonomy.dll`을 참조 · .NET Standard 2.1 |
| 로컬 NuGet | `artifacts/packages`를 패키지 원본으로 지정하고 직접 빌드한 `CianJS.Npc.Autonomy` 1.0.1 설치 |
| 개별 모듈을 쓰는 .NET 프로젝트 | [모듈별 안내](docs/development.md)에 따라 `net10.0` 프로젝트 참조 또는 DLL 사용 |

[첫 행동을 만드는 C# 코드](src/Npc.Autonomy/README.md) · [업무 전환과 협력, 저장과 복원](docs/ports.md) · [판단 근거와 설계](docs/design.md)

같은 키트를 [카페](samples/Ports/Cafe), [생활](samples/Ports/Life), [리듬](samples/Ports/Rhythm), [스포츠](samples/Ports/Sports), [전략](samples/Ports/Strategy), [RPG](samples/Ports/Rpg), [생존](samples/Ports/Survival)에 연결한 예제가 있습니다. 예를 들어 리듬 게임에서는 연주가 늦었는지에 따라 두 NPC가 다음 마디의 파트를 바꿉니다. 박자와 판정 규칙은 게임에 둡니다. 소스 빌드에서는 NPC마다 [욕구](docs/ports.md#욕구에서-스스로-목표-세우기)를 주어 시간과 겪은 일에 따라 스스로 목표를 세우게 할 수 있습니다. 행동의 조건과 예상 결과를 적어 두면 목표까지 [여러 단계](docs/ports.md#여러-단계를-스스로-이어-가기)를 스스로 이어 가고, 실패하거나 상황이 바뀌면 다시 계획합니다. NPC끼리 부탁한 일이 실제로 어떻게 끝났는지 알려 주면 [약속을 지킨 동료를 다시 찾고](docs/ports.md#약속의-결과로-관계-쌓기), 어긴 동료는 그 일을 정말로 해낼 때까지 피하거나 부탁을 거절합니다. 직접 한 일의 결과를 알려 주면 [사건을 잊은 뒤에도](docs/ports.md#직접-겪은-결과에서-배우기) 같은 상황에서 잘됐던 일을 찾고 잘못됐던 일을 피합니다. 새 게임에서는 후보, 아는 사실, 허락, 효과를 담은 [어댑터 하나](docs/ports.md#다섯-기능을-한-번에-연결하기)로 이 기능을 모두 연결할 수 있습니다. 게임에 없는 욕구나 행동을 만들어 내지는 않습니다.

## 문제를 발견했거나 아이디어가 있다면

작은 장면 하나로도 충분합니다. **어떤 선택을 했고, NPC에게 무엇을 기대했고, 실제로 무슨 일이 일어났는지** 알려 주세요. 한국어나 영어로 작성할 수 있습니다.

- [버그 신고](https://github.com/CianJS/npc-autonomy-kit/issues/new?template=bug_report.yml)에서 저장 후 달라진 행동, 이상한 대사, 설치 오류를 재현하는 방법을 알려 주세요.
- [개선 제안](https://github.com/CianJS/npc-autonomy-kit/issues/new?template=feature_request.yml)에 지금 구현하기 어려운 게임 장면과 원하는 결과를 적어 주세요.
- 직접 고쳤다면 [기여 안내](CONTRIBUTING.md)를 따라 PR을 보내 주세요. 문서 수정이나 새 장르 예제도 환영합니다.

공개 이슈나 PR에는 개인 대화, 인증 정보, 원본 세이브, 미공개 게임 자료를 올리지 마세요.

[GitHub Actions 검사 결과](https://github.com/CianJS/npc-autonomy-kit/actions/workflows/ci.yml)에서 PR별 7개 장르의 이식 결과와 Godot .NET의 GDScript 실행 결과를 확인할 수 있습니다. [Apple Silicon 검사](.github/workflows/apple-silicon.yml)는 출시 전에 별도로 실행합니다.

## 라이선스

키트 코드와 예제는 [MIT 라이선스](LICENSE.md)를 따릅니다. 배포할 때 저작권과 라이선스 고지를 포함하세요. 선택 설치하는 [llama.cpp](https://github.com/ggml-org/llama.cpp), [Kanana](https://huggingface.co/kakaocorp/kanana-1.5-2.1b-instruct-2505), [Qwen3](https://huggingface.co/Qwen/Qwen3-0.6B-GGUF)는 각각의 라이선스를 따릅니다.
