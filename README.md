# NPC Autonomy Kit

**게임 속 인물이 경험을 기억하고, 할 일을 고르고, 동료에게 도움을 청하게 만드는 C# 라이브러리입니다.**

[1.0.0 다운로드](https://github.com/CianJS/npc-autonomy-kit/releases/tag/v1.0.0) · [English quick start](README.en.md) · [게임에 연결하기](docs/ports.md) · [생성 대화](docs/conversation.md) · [이슈 등록](https://github.com/CianJS/npc-autonomy-kit/issues/new/choose) · [기여하기](CONTRIBUTING.md) · [MIT](LICENSE.md)

여관 주인이 쟁반을 들고 나오면 직원 누리가 손님을 맞습니다. 주인이 먼저 손님을 맞으면 누리는 빈 그릇을 치웁니다. 혼자 몇 번 더 상을 나른 누리가 도와 달라고 했을 때 계속 거절하면, 이번엔 **“그럼 계산대에서 장부 보면서 셈만 받아 주실래요?”** 하고 제안합니다.

게임은 할 수 있는 일과 성공 조건을 정합니다. 키트는 그 안에서 기억, 감정, 신뢰와 경험을 반영해 다음 행동을 고릅니다. **기본 동작에는 게임 엔진, GPU, 언어 모델, 네트워크가 필요 없습니다.** 대사를 직접 생성하려면 선택형 로컬 모델을 연결합니다.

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

| 확인할 장면 | 실행할 명령 |
| --- | --- |
| 두 NPC가 주문을 나누고 일을 마치는 대화 | `./tools/Demo-Conversation.ps1 -Threads 2 -Pair` |
| 기억·감정·상황·성격을 하나씩 바꿨을 때의 대답 | `./tools/Demo-Conversation.ps1 -Threads 2 -Compare` |
| 위의 저장·복원 장면을 포함한 8개 장르 대화 검사 | `./tools/Demo-Conversation.ps1 -Threads 2 -Verify` |

Ryzen 9 5900X에서 GPU를 끄고 추론 스레드를 제한했을 때 대사 23건의 응답 시간 중앙값은 1스레드 **6.17초**, 2스레드 **2.95초**였습니다. 실제 저사양 PC에서는 달라질 수 있습니다. [측정 조건과 한계](docs/verification-speech.md)를 확인하세요.

생성 대사는 틀릴 수 있습니다. 모델이 응답하지 않으면 해당 발화를 건너뛰며, 확정된 행동은 계속됩니다. 퀘스트 조건처럼 정확한 표현이 중요하면 [검수한 문장 중에서 선택하는 방식](docs/dialogue.md)을 사용하세요. 두 방식 모두 게임만 보상과 세계 상태를 바꿉니다.

## 내 게임에 넣기

**빌드 없이 설치하려면** [NPC-Autonomy-Kit-1.0.0.zip](https://github.com/CianJS/npc-autonomy-kit/releases/download/v1.0.0/NPC-Autonomy-Kit-1.0.0.zip)을 풀고 [설치 안내](docs/install.md)에 따라 `Packages`나 `Modules`에서 필요한 파일을 가져가세요. NuGet 패키지와 SHA-256 목록은 [릴리스 페이지](https://github.com/CianJS/npc-autonomy-kit/releases/tag/v1.0.0)에 있습니다.

소스에서 직접 빌드하면 아래 경로에 파일이 만들어집니다. 두 번째 명령은 로컬 모델을 연결할 때만 필요합니다.

```sh
dotnet pack src/Npc.Autonomy -c Release
dotnet pack src/Npc.LocalLlm -c Release
```

| 대상 | 연결 방법 |
| --- | --- |
| Unity | `artifacts/com.cianjs.npc-autonomy` 폴더를 프로젝트의 `Packages`로 복사 |
| Godot .NET, C# 게임 | 위 폴더의 `Npc.Autonomy.dll`을 참조 · .NET Standard 2.1 |
| 로컬 NuGet | `artifacts/packages`를 패키지 원본으로 지정하고 `CianJS.Npc.Autonomy` 1.0.0 설치 |
| 개별 모듈을 쓰는 .NET 프로젝트 | [모듈별 안내](docs/development.md)에 따라 `net10.0` 프로젝트 참조 또는 DLL 사용 |

[첫 행동을 만드는 C# 코드](src/Npc.Autonomy/README.md) · [업무 전환과 협력, 저장과 복원](docs/ports.md) · [판단 근거와 설계](docs/design.md)

같은 키트를 [카페](samples/Ports/Cafe), [생활](samples/Ports/Life), [리듬](samples/Ports/Rhythm), [스포츠](samples/Ports/Sports), [전략](samples/Ports/Strategy), [RPG](samples/Ports/Rpg), [생존](samples/Ports/Survival)에 연결한 예제가 있습니다. 예를 들어 리듬 게임에서는 연주가 늦었는지에 따라 두 NPC가 다음 마디의 파트를 바꿉니다. 박자와 판정 규칙은 게임에 둡니다. 키트가 장기 목표나 게임에 없는 행동을 만들어 내지는 않습니다.

## 문제를 발견했거나 아이디어가 있다면

작은 장면 하나로도 충분합니다. **어떤 선택을 했고, NPC에게 무엇을 기대했고, 실제로 무슨 일이 일어났는지** 알려 주세요. 한국어나 영어로 작성할 수 있습니다.

- [버그 신고](https://github.com/CianJS/npc-autonomy-kit/issues/new?template=bug_report.yml)에서 저장 후 달라진 행동, 이상한 대사, 설치 오류를 재현하는 방법을 알려 주세요.
- [개선 제안](https://github.com/CianJS/npc-autonomy-kit/issues/new?template=feature_request.yml)에 지금 구현하기 어려운 게임 장면과 원하는 결과를 적어 주세요.
- 직접 고쳤다면 [기여 안내](CONTRIBUTING.md)를 따라 PR을 보내 주세요. 문서 수정이나 새 장르 예제도 환영합니다.

공개 이슈나 PR에는 개인 대화, 인증 정보, 원본 세이브, 미공개 게임 자료를 올리지 마세요.

[GitHub Actions 검사 결과](https://github.com/CianJS/npc-autonomy-kit/actions/workflows/ci.yml)에서 PR별 테스트와 7개 장르의 이식 결과를 확인할 수 있습니다.

## 라이선스

키트 코드와 예제는 [MIT 라이선스](LICENSE.md)를 따릅니다. 배포할 때 저작권과 라이선스 고지를 포함하세요. 선택 설치하는 [llama.cpp](https://github.com/ggml-org/llama.cpp), [Kanana](https://huggingface.co/kakaocorp/kanana-1.5-2.1b-instruct-2505), [Qwen3](https://huggingface.co/Qwen/Qwen3-0.6B-GGUF)는 각각의 라이선스를 따릅니다.
