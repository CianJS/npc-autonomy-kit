# 게임에 자발적 대화 넣기

NPC가 먼저 말을 걸어도 되는 상황, 누구와 무슨 일을 겪었는지, 어떤 표현을 허용할지는 게임에서 정한다. 키트는 상대와 기억을 대조하고 표시할 때까지 유효한 대화만 한 번 처리한다. 모델은 선택 사항이다. 같은 게임 코드로 모델을 끄거나 바꿀 수 있다.

## 여섯 장면 실행하기

Windows x64, PowerShell 7, .NET 11 SDK에서 키트 루트를 연다. 아래 첫 명령은 모델과 서버가 필요 없다. 나머지 두 명령은 처음 설치하는 PC에서 쓴다.

```powershell
pwsh -File ./tools/Demo-Dialogue.ps1 -Offline
pwsh -File ./tools/Install-LocalModel.ps1
pwsh -File ./tools/Demo-Dialogue.ps1 -Threads 2
```

설치를 마쳤으면 마지막 줄만 실행한다. `-Threads 1`로 추론 스레드를 줄일 수 있다. 데모는 사용 가능한 포트에 서버 한 개를 띄우고 종료 시 그 프로세스만 닫는다. `-Free`는 자유 생성 결과를 확인하는 실험이다. 소형 모델은 한국어 화자를 바꾸거나 입력을 반복할 수 있다.

[설치 스크립트](../tools/Install-LocalModel.ps1)는 [llama.cpp b13368 Windows CPU 배포본](https://github.com/ggml-org/llama.cpp/releases/tag/b13368)과 [Qwen3 0.6B Q8_0](https://huggingface.co/Qwen/Qwen3-0.6B-GGUF/blob/23749fefcc72300e3a2ad315e1317431b06b590a/Qwen3-0.6B-Q8_0.gguf)을 받아 SHA-256을 확인한다. 모델 파일 크기는 639,446,688바이트다. 기본 위치는 `%LOCALAPPDATA%\CianJS\NpcAutonomy\qwen3-0.6b-b13368`이다. 설치와 실행에 다른 위치를 쓰려면 두 스크립트에서 같은 `-Directory`를 지정한다. 런타임과 모델은 키트 ZIP에 포함하지 않는다.

## 게임 프로젝트에서 연결하기

먼저 [기본 키트](ports.md)를 설치한다. 모델을 쓸 때만 아래 연결 모듈을 추가한다.

| 환경 | 추가할 항목 |
| --- | --- |
| Unity | `artifacts/com.cianjs.npc-local-llm` 폴더 전체를 기본 패키지 옆 `Packages`에 복사한다. 참조를 직접 지정하는 asmdef에는 `Npc.LocalLlm.dll`도 추가한다. |
| Godot .NET, C# 호스트 | 같은 폴더의 `Npc.LocalLlm.dll`을 참조한다. |
| NuGet | 두 nupkg가 있는 `artifacts/packages`에서 `CianJS.Npc.LocalLlm` 0.5.0을 설치하면 기본 패키지도 복원된다. |
| .NET 모듈판 | 기본 모듈 6개와 `Npc.LocalLlm.dll`을 참조한다. 단일판의 `Npc.Autonomy.dll`을 중복 복사하지 않는다. |

게임용 서버를 별도로 실행하는 명령이다. 기본 포트는 18083이고 종료는 Ctrl+C다. 데모 명령은 자체 서버를 사용한다.

```powershell
pwsh -File ./tools/Start-LocalModel.ps1 -Threads 2
```

세션이 시작할 때 한 번만 생성한다. 다음 두 줄을 쓰려면 연결 모듈이 필요하다. 세션이 끝나면 클라이언트를 해제한다. 직접 서버를 시작한 호스트가 서버의 종료도 맡는다.

```csharp
using var client = new Npc.LocalLlm.LlamaCppModel(18083);
var dialogue = new Npc.Autonomy.DialogueService(client);
```

기본 DLL만 쓸 때는 `var dialogue = new Npc.Autonomy.DialogueService();`를 쓴다. 다른 모델을 붙일 때는 `IDialogueModel.GenerateAsync`를 구현해 주입한다. [연결 코드](../src/Npc.LocalLlm/LlamaCppModel.cs)는 [llama.cpp의 /completion](https://github.com/ggml-org/llama.cpp/blob/b13368/tools/server/README.md)에 연결한다. 임의의 외부 URL, HTTP 프록시와 리디렉션을 사용하지 않는다. 모델로 전달할 장면, 말투, 후보에 사용자 개인정보나 전체 저장 파일을 넣지 않는다.

## 게임 루프에서 사용하기

생활 게임의 선물 예다. NPC를 생성하고, 실제 선물을 받은 시점에 사건을 한 번 기록한다. 같은 사건의 재전송에는 같은 번호를 쓴다. 다음 코드는 모델 없이도 동작한다.

```csharp
using System.Collections.Generic;
using Npc.Autonomy;
using Npc.Memory;

var dialogue = new DialogueService();
using var npc = new NpcAgent("gardener",
    preferences: new Dictionary<string, int> { ["outgoing"] = 8 });
var gift = new Experience(1, 0, "neighbor", "wildflower", 40, TargetId: npc.Id);
npc.Remember("spring", gift, trustDelta: 12, feeling: new EmotionChange("joy", 30, 1));

var topics = new[] {
    new DialogueTopic("spring", "joy", "outgoing", state =>
    {
        if (state.Trust < 35 || state.Memory.Latest.Kind != "wildflower") return null;
        bool happy = state.Preference > 0 && state.Emotion >= 10;
        var expression = happy
            ? new DialoguePrompt("들꽃 선물을 떠올린다.", "수줍은 반말", "고마웠어.", "참 기뻤어.")
            : new DialoguePrompt("들꽃 선물을 떠올린다.", "차분한 반말", "고마워.", "기억하고 있어.");
        return new DialogueLine("봄에 네가 들꽃을 줬잖아.", expression);
    })
};

DialogueTurn? pending = null;
void UpdateConversation(long now, string listener, bool canTalk)
{
    npc.AdvanceTo(now);
    pending ??= npc.TryBeginDialogue(listener, canTalk, topics, dialogue, cooldownTicks: 5);
    if (pending == null) return;
    if (canTalk && listener == pending.Listener && !pending.Ready.IsCompleted) return;
    if (npc.TryPresentDialogue(pending, listener, canTalk, out var line))
        System.Console.WriteLine(line!.Text);
    pending = null;
}

UpdateConversation(0, "neighbor", true);
```

게임에서는 `pending`을 화면 갱신 사이에 유지하고, 위 함수를 반복 호출한다. 게임 스레드에서 `Wait()`나 `.Result`로 기다리지 않는다. 화면에 표시할 수 있을 때만 `TryPresentDialogue`를 호출해 성공 직후 실제 대화창에 출력한다. 상대가 떠났다면 `canTalk=false`로 전달해 기존 대사를 버린다. 장면 전환 시에는 전달한 `CancellationToken`을 취소하고, 필요하면 `npc.Invalidate()`와 함께 게임이 가진 대기 참조를 비운다. 로드 시에는 새 NPC에 새 대사만 연결한다.

- `canTalk`에는 거리, 시야, 상대의 동의, 연출 상태 등 해당 게임의 조건을 넣는다. 자동 대화는 다른 일을 진행하거나 잠시 멈춰 둔 NPC에게서 시작하지 않는다. 먼저 행동을 시작하면 이전 대사는 폐기된다.
- 주제 목록에서 직접 경험했고 사건의 행위자가 지금 상대인 첫 번째 유효한 기억을 고른다. `Compose`가 null을 반환하면 다음 주제로 넘어간다. 신뢰 기준 35와 성향 키는 이 예제에서 정한 값이다. 게임이 제공한 함수는 상태를 읽기만 해야 한다. 표시 직전에 다시 호출해 사실·말투·후보가 달라진 대사를 취소한다.
- `DialogueLine.Fact`에는 인물, 수량, 보상, 명령 수락 여부 등 게임에서 확인한 문장을 둔다. `Expression`은 검수한 후보 1~16개를 받는다. 첫 표현이 기본값이다. 작은 CPU에서는 짧은 표현 두 개부터 권한다. 성공한 표시만 해당 사건을 언급한 것으로 기록한다. `cooldownTicks`는 마지막 언급 이후의 게임 시간이며 기본 0이다.
- `DialogueService`에 모델 한 개를 공유한다. 동시 추론은 한 건이며 대기열은 없다. 장면·말투·순서까지 포함한 후보가 같으면 최대 64건의 캐시에서 먼저 찾는다. 가장 먼저 들어온 것부터 비운다. `cacheCapacity: 0`이면 저장하지 않는다. 시간 제한은 기본 700ms로, 스레드 스케줄링 탓에 실제 반환은 조금 늦을 수 있다. 모델의 취소가 끝나기 전에는 새 추론을 겹쳐 시작하지 않는다.
- `Model`은 실제 응답, `Cache`는 재사용이다. `Disabled`, `Busy`, `Timeout`, `Invalid`, `Unavailable`은 각각 비활성, 사용 중, 시간 초과, 응답 불일치, 연결·처리 실패로 기본 표현을 쓴 경우다. 호출자가 요청을 취소하면 `ReplyAsync`는 취소로 끝나며 자동 대화는 표시되지 않는다.
- 자유 생성은 후보를 생략한 `DialoguePrompt`와 `DialogueService.ReplyAsync`로 직접 요청한다. 길이와 형식 검사는 의미의 정확성을 보장하지 않는다. 결과는 평문으로 검토하고 명령, 보상 판정, 중요 사실 또는 리치 텍스트로 해석하지 않는다. 장면 240자, 말투 80자, 후보·응답 96자는 UTF-16 코드 단위 상한이다. 서버 문맥은 512토큰이므로 긴 입력은 더 짧게 구성한다.

[장르별 사건과 말투](../samples/Dialogue/DialogueExamples.cs) · [버전별 저장과 이식](ports.md) · [실제 속도와 검증 명령](verification-0.5.md)
