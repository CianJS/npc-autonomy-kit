# NPC Autonomy Kit 1.0.0

[한국어 문서](https://github.com/CianJS/npc-autonomy-kit/tree/v1.0.0) · [English quick start](https://github.com/CianJS/npc-autonomy-kit/blob/v1.0.0/README.en.md) · [Issues](https://github.com/CianJS/npc-autonomy-kit/issues/new/choose)

## 압축을 푼 뒤

기본 행동과 기억 기능에는 모델이 필요 없습니다. 아래에서 게임에 맞는 **한 가지 방식**을 선택하세요. 같은 프로젝트에 단일 DLL과 개별 모듈을 섞으면 형식이 중복됩니다.

| 환경 | 설치 |
| --- | --- |
| Unity 6 | Unity를 닫고 `Packages/com.cianjs.npc-autonomy` 폴더를 게임의 `Packages` 아래에 복사합니다. 로컬 대화가 필요하면 `com.cianjs.npc-local-llm` 폴더도 복사합니다. |
| Godot .NET 및 C# | `Packages/com.cianjs.npc-autonomy/Npc.Autonomy.dll`을 게임에 복사하고 참조합니다. 로컬 대화에는 `Packages/com.cianjs.npc-local-llm/Npc.LocalLlm.dll`도 참조합니다. 두 DLL의 대상은 .NET Standard 2.1입니다. |
| 모듈을 사용하는 기존 .NET 게임 | `Modules/net10.0` 안의 DLL을 사용합니다. `Npc.Persistence`도 이 폴더에 있습니다. |

NuGet 사용자는 [릴리스](https://github.com/CianJS/npc-autonomy-kit/releases/tag/v1.0.0)에서 `.nupkg` 파일을 받아 같은 폴더에 놓고 로컬 패키지 원본으로 지정하세요. 기본 패키지는 `CianJS.Npc.Autonomy`입니다. 선택형 `CianJS.Npc.LocalLlm`을 설치하려면 둘 다 받아야 합니다.

[첫 C# 예제](https://github.com/CianJS/npc-autonomy-kit/blob/v1.0.0/src/Npc.Autonomy/README.md) · [엔진 연결과 저장](https://github.com/CianJS/npc-autonomy-kit/blob/v1.0.0/docs/ports.md) · [생성 대화](https://github.com/CianJS/npc-autonomy-kit/blob/v1.0.0/docs/conversation.md)

## 선택 사항 · 로컬 한국어 대화

Windows x64에서 압축을 푼 폴더를 PowerShell 7로 엽니다. 첫 명령은 llama.cpp와 약 1.52 GB의 Kanana 모델을 내려받습니다. 한 번 설치한 후에는 두 번째 명령만 실행합니다.

```powershell
./tools/Install-LocalModel.ps1 -Conversation
./tools/Start-LocalModel.ps1 -Conversation -Threads 2
```

서버가 실행되는 동안 게임에서 `127.0.0.1:18083`에 연결하세요. 생성 문장은 사실과 다를 수 있습니다. 아이템 지급이나 작업 완료 여부는 게임에서 판단하세요.

## English

For Unity 6, copy the `com.cianjs.npc-autonomy` folder into your game's `Packages` directory. For Godot .NET or another .NET Standard 2.1 host, reference only `Npc.Autonomy.dll` from that folder. For local dialogue, add the corresponding `com.cianjs.npc-local-llm` folder or its DLL. Existing modular .NET 10 games can use the assemblies in `Modules/net10.0` instead of the portable DLL.

NuGet users can download the two separate packages from the release page and add their directory as a local source. For core behavior alone, only `CianJS.Npc.Autonomy` is needed.

The optional PowerShell commands above install and start a local CPU server for Korean dialogue on Windows x64. The model is a separate download. The kit uses the MIT license. Keep the included `LICENSE.md` with redistributions. External tools and model weights have their own licenses.
