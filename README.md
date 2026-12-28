# NPC Autonomy Kit

**NPC가 경험을 기억하고, 스스로 할 일을 고르고, 동료와 협력하게 만드는 C# 라이브러리입니다.** 전투가 없는 게임에도 쓸 수 있고, 기본 행동에는 언어 모델이 필요 없습니다.

[1.0.0 다운로드](https://github.com/CianJS/npc-autonomy-kit/releases/tag/v1.0.0) · [English quick start](README.en.md) · [게임에 연결하기](docs/ports.md) · [생성 대화](docs/conversation.md) · [이슈 등록](https://github.com/CianJS/npc-autonomy-kit/issues/new/choose) · [기여하기](CONTRIBUTING.md) · [MIT](LICENSE.md)

> **[공개판은 v1.0.0](https://github.com/CianJS/npc-autonomy-kit/releases/tag/v1.0.0)입니다.** `main`의 1.0 개선판은 직접 빌드하는 패키지 버전 `1.0.1`입니다. 별도 NuGet 피드와 캐시를 사용하고 기존 저장을 백업하세요. 새 기능을 쓴 스키마 3 저장은 공개판에서 열리지 않습니다. [빌드와 저장 호환성](docs/release-1.0.1.md) · [남은 검증 항목](docs/integration-1.0.md)

여관 주인이 쟁반을 들고 나오면 직원 누리가 손님을 맞습니다. 주인이 먼저 손님을 맞으면 누리는 빈 그릇을 치웁니다. 혼자 몇 번 더 상을 나른 누리가 도와 달라고 했을 때 계속 거절하면, 이번엔 **“그럼 계산대에서 장부 보면서 셈만 받아 주실래요?”** 하고 제안합니다.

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

7개 장르의 14개 상황에서 양쪽 모두 목표를 달성했고 13개는 순서도 같았습니다. 별도 실험에서 바쁜 카페는 짧은 탐색이 한도에 걸렸고, 다섯 박 합주는 모델 요청 한도를 넘었습니다. 모든 행동을 미리 받은 일반 계획기는 두 문제 모두 해결했습니다. [비교 결과와 CPU·GPU 응답 시간](docs/llm-comparison.md) · [연동 방법](docs/ports.md#막힌-목표의-순서를-로컬-모델에-묻기) · [장면 직접 바꿔 보기](verification/StrategyTrial/README.md)

## 여관에서 첫 선택 해 보기

[.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0)와 Git이 필요합니다. 처음 빌드할 때 NuGet에 접속할 수 있습니다.

```sh
git clone https://github.com/CianJS/npc-autonomy-kit.git
cd npc-autonomy-kit
dotnet build src/Npc.Autonomy -c Release
dotnet run --project samples/Inn -c Release -- --play
```

첫 질문에 `1`을 입력하면 음식을 나르고, `2`를 입력하면 손님을 맞습니다. 두 경우에 누리가 어떤 일을 시작하는지 비교해 보세요. 뒤이어 도움을 청하면 장부를 계속 쓸지 함께 나를지 고를 수 있습니다. 이 예제의 대사는 미리 작성된 표현입니다.

선택 결과와 저장·복원을 자동으로 확인하려면 다음 명령을 실행하세요.

```sh
dotnet run --project samples/Inn -c Release -- --verify
```

`INN_PASS first=greet`와 `INN_PASS first=tidy`가 모두 나오면 두 가지 첫 행동을 확인한 것입니다. [여관 코드](samples/Inn/InnScenes.cs)에서 업무 후보를 바꿔 볼 수 있습니다.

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

RTX 3070 Ti에서 기존 23건의 대화 검사 결과 중앙값은 **134ms**, 가장 오래 걸린 답은 **2.85초**였습니다. 서버를 시작할 때 준비 추론을 한 번 수행하며 이 시간은 응답 시간과 별도입니다. `-GpuLayers all`로 전체 GPU 적재를 요구하거나 `-GpuLayers 0`으로 CPU만 사용할 수 있습니다. [설정과 측정 조건](docs/gpu.md)을 확인하세요.

첫 대화에서 프레임이 끊긴다면 로딩 중에 [`await NpcAgent.WarmUpSpeechAsync();`](docs/conversation.md#첫-대화-준비)를 한 번 호출해 보세요. 게임과 모델이 CPU를 나눠 쓴다면 실행 명령에 `-PreferGame`을 붙여 비교할 수 있습니다. 둘 다 이 소스 빌드의 선택 기능이며, 효과는 [렌더링 병행 측정](docs/rendering.md)에 정리했습니다.

화질과 답변 길이를 유지하면서 60fps를 목표로 한다면 `./tools/Start-AdaptiveModel.ps1`로 서버 두 개를 띄우고 요청마다 부하에 맞는 쪽을 고르게 할 수 있습니다. 이 소스 빌드에서 직접 켜는 기능이며 이미 공개된 1.0.0 다운로드 파일과 NuGet 패키지에는 없습니다. 모델 두 벌의 메모리가 필요하고 CPU와 VRAM을 더 쓰며 답이 늦어질 수 있습니다. 60fps를 보장하지는 않습니다. CPU 사용을 줄이려면 `-ReliefThreads 4`처럼 스레드 수를 제한하세요. 이렇게 직접 지정하면 일부 CPU에서 적용되는 자동 코어 배치는 꺼집니다. [C# 연결 코드와 선택 규칙](docs/gpu.md#부하에-맞춰-서버-고르기)을 확인하세요.

게임의 프레임 시간에 맞춰 대사 생성을 늦추는 작업자도 Windows x64용 소스 빌드에서 선택할 수 있습니다. 기존 HTTP 연결은 그대로 동작합니다. [빌드와 연결 방법](docs/gpu.md#프레임에-맞춰-생성-늦추기)을 확인하세요.

플레이어의 자유로운 말에 NPC가 한 문장으로만 답하게 하려면 `-SingleSentence`를 붙이세요. 이 소스 빌드의 선택 기능이며 기존 `v1.0.0` 다운로드 파일에는 없습니다.

```powershell
./tools/Demo-Conversation.ps1 -GpuLayers 24 -Threads 1 -SingleSentence -Verify
```

이유 같은 맥락이 답에서 빠질 수 있으니 중요한 이야기에는 한두 문장으로 답하는 기본값을 사용하세요. [적용 범위와 C# 설정](docs/conversation.md#한-문장으로-답하기)을 확인하세요.

생성 대사는 틀릴 수 있습니다. 모델이 응답하지 않으면 해당 발화를 건너뛰며, 확정된 행동은 계속됩니다. 퀘스트 조건처럼 정확한 표현이 중요하면 [검수한 문장 중에서 선택하는 방식](docs/dialogue.md)을 사용하세요. 두 방식 모두 게임만 보상과 세계 상태를 바꿉니다.

## 내 게임에 넣기

**Inspector·GDScript·Blueprint로 연결하려면** 아래 명령을 저장소 루트에서 실행하세요. .NET 11 SDK와 PowerShell 7이 필요합니다. 비어 있는 출력 폴더를 지정하면 Unity용 `.tgz`, Godot·Unreal용 `.zip`과 SHA-256 목록이 생성됩니다. 기본 DLL은 포함돼 있습니다. [설치 방법과 7개 장르 예시](docs/engine-adapters.md)

```powershell
pwsh -File tools/Pack-EngineAdapters.ps1 -OutputDirectory artifacts/engines
```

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
