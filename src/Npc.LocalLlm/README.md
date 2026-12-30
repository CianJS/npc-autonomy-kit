# NPC Autonomy Kit Local LLM

> 1.0.1은 발행하지 않은 로컬 후보다. 함께 빌드한 `CianJS.Npc.Autonomy` 1.0.1과 같은 폴더에 두고 그 폴더를 패키지 원본으로 지정한다. 내려받을 수 있는 공개판은 `v1.0.0`이다. 아래의 스크립트, 예제, `docs`는 이 후보의 소스에 있다.

게임이 직접 시작한 로컬 llama.cpp 서버의 `/completion`에 짧은 한국어 대사를 요청하는 선택형 패키지다. 서버와 모델 가중치는 패키지에 포함하지 않는다. 서버는 같은 PC의 127.0.0.1에서만 실행한다. 기본 포트는 18083이다.

`Npc.LocalLlm.LlamaCppModel` 한 개와 `Npc.Autonomy.DialogueService` 한 개를 게임 세션에서 공유하고 세션 종료 시 모델 클라이언트를 해제한다. 중요한 사실은 게임에서 직접 표시하고 장면 설명에는 대화에 필요한 정보만 전달한다. 저장 파일을 전송할 필요가 없다.

대화 생성을 쓰려면 Windows x64의 저장소 루트에서 PowerShell 7로 `./tools/Install-LocalModel.ps1 -Conversation`을 한 번 실행한다. 이후 `./tools/Start-LocalModel.ps1 -Conversation -Threads 2`로 Kanana 1.5 2.1B Instruct 2505의 Q4_K_M 모델을 시작한다. 이 경로는 Llama 3 채팅 형식을 사용한다. `NpcAgent.TryBeginSpeech`가 대화 문맥을 보내고 `TryPresentSpeech`가 표시 가능한 한두 문장을 돌려준다. 기본 제한은 12초이며 비활성·혼잡·지연·오류 시 대사와 대체 문장을 남기지 않는다. 선택지를 작성할 필요가 없다. 자세한 예제는 `docs/conversation.md`와 `samples/Conversation`에 있다.

플레이어의 자유로운 말에 한 문장으로 답하게 하려면 다음 생성자를 사용한다. 1.0.1 후보의 선택 기능이며 기존 `v1.0.0` 배포 파일에는 없다.

```csharp
using var model = new LlamaCppModel(18083, singleSentence: true);
```

모델이 문법에 따라 완결된 한 문장을 생성하며 문장을 자르지 않는다. 자동 발화, `Focus`, `RequestOutcome`, 선택지 방식은 기존 형식을 유지한다. 데모에서는 `./tools/Demo-Conversation.ps1 -GpuLayers 24 -Threads 1 -SingleSentence -Verify`로 확인할 수 있다.

일반 대화에서는 최근 서버 처리 시간과 남은 기한으로 한 문장 전환을 자동 결정한다. `BudgetedReplies`는 자동 전환 횟수다. `Intent`, `Motive`, `Facts`를 지정한 장면에서는 자동으로 줄이지 않는다. 중요한 이야기에 항상 한두 문장을 허용하려면 `new LlamaCppModel(18083, singleSentence: false, adaptToBudget: false)`를 쓴다.

무거운 장면에서 화질과 답변 길이를 유지하며 60fps를 목표로 한다면 서버 두 개를 미리 띄우고 요청마다 부하에 맞는 쪽을 고를 수 있다. 1.0.1 후보에서 직접 켜는 선택 기능이며 이미 공개된 1.0.0 압축 파일과 NuGet 패키지에는 없다. 시작 스크립트는 NuGet 패키지에 들어 있지 않으므로 소스 저장소 루트에서 실행한다.

```powershell
./tools/Install-LocalModel.ps1 -Conversation  # 처음 한 번
./tools/Start-AdaptiveModel.ps1               # GPU 18083, Relief 18084
```

```csharp
using Npc.Autonomy;
using Npc.LocalLlm;

// 게임 로딩 중 한 번. RunGameAsync는 게임의 세션 실행 함수다.
using var model = new AdaptiveLlamaCppModel(18083, 18084);
using var load = new WindowsInferenceLoad(model); // model보다 먼저 해제된다.
var dialogue = new DialogueService(model);        // 모든 NPC의 TryBeginSpeech에 전달한다.
await NpcAgent.WarmUpSpeechAsync();
await RunGameAsync(dialogue);
```

`WindowsInferenceLoad`는 64비트 Windows에서 PC 전체의 CPU와 게임 프로세스의 GPU 사용률을 알린다. 직접 측정한다면 이 객체 대신 `model.ReportLoad(cpu, gpu)`에 0..1 값을 약 0.2초마다 전달하고, 둘을 함께 쓰지 않는다. 60fps로 제한된 프레임 시간은 부하 값으로 쓰지 않는다.

CPU가 90% 이상이면 GPU 부하와 관계없이, 60% 이상이면 GPU가 78% 미만일 때 바로 GPU 서버를 고른다. CPU가 50% 미만이면 GPU 80% 이상이 0.40초 이어지거나 90%에 이를 때 GPU를 덜 쓰는 Relief 서버로 옮긴다. Relief에서는 GPU 78% 미만이거나 CPU 60% 이상인 상태가 0.75초 이어지면 GPU 서버로 돌아간다. 두 조건이 번갈아 맞아도 이어진 것으로 본다. CPU가 잠깐 바빠졌다고 붐비는 GPU로 바로 옮기지 않으려는 규칙이다. 나머지 표본은 지금 서버를 유지하고 기다리던 시간을 초기화한다. 유효한 표본이 없거나 1초 넘게 끊기면 Relief를 쓰고, 표본이 돌아오면 Relief에서 처음부터 다시 잰다. 요청에 실패한 서버는 다른 서버가 최근에 실패하지 않았다면 5초 동안 피한다.

Relief는 기본적으로 33개 레이어 중 8개를 GPU에, 나머지 25개를 CPU에 둔다. 입력 처리와 생성에 CPU 스레드를 논리 프로세서 수 안에서 최대 6개 쓰며, `-ReliefThreads 4`는 이를 4개로 제한한다. 시작할 때 `-ReliefLayers 4`나 `0`(CPU 전용)을 지정하면 GPU를 덜 쓰는 대신 CPU를 더 쓰고 답이 늦어질 수 있다. 마지막 단계 캐시(LLC)가 두 개인 일부 대칭형 CPU에서는 시작할 때 Relief를 두 번째 LLC의 코어에 묶는다. 두 옵션 중 하나라도 직접 지정하면 이 배치를 시도하지 않는다.

두 서버의 모델 가중치, 프롬프트, 문법, 생성 설정은 같다. 최근 선택은 `model.LastDecision`으로 확인한다. 생성 중인 요청을 옮기거나 실패한 요청을 다시 보내지 않는다. 모델 두 벌의 메모리가 필요하고 CPU와 VRAM을 더 쓴다. Relief의 답은 늦을 수 있으며 60fps를 보장하지 않는다. 메모리가 부족하거나 Vulkan이 없으면 기존 서버 하나와 `LlamaCppModel`을 사용한다. 자세한 규칙은 소스 저장소의 `docs/gpu.md`에 있다.

프레임 시간에 맞춰 생성 속도를 늦추려면 `PacedLlamaCppModel`을 사용할 수 있다. Windows x64의 1.0.1 후보에서 직접 켜는 선택 기능이며, 작업자 실행 파일은 소스 저장소의 `tools/PacedWorker`에서 따로 빌드한다. 기존 HTTP 연결 코드는 그대로 쓸 수 있다. 준비와 연결 방법은 소스 저장소의 `docs/gpu.md`에 있다.

`LlamaCppStrategyModel`은 길을 찾지 못한 목표에 대해 기본 행동의 순서를 제안하는 별도 선택 기능이다. `StrategyAdvisor`에 넣어 쓰며 대사 요청은 바꾸지 않는다. `-Conversation`으로 띄운 같은 형식의 서버를 사용한다.

```csharp
await StrategyAdvisor.PrepareAsync(); // 선택 사항. 로딩 중 한 번, 게임이나 서버의 동작 없이 준비한다.
using var model = new LlamaCppStrategyModel(18083);
using var advisor = new StrategyAdvisor(model); // TryRequest의 사용법은 docs/ports.md에 있다.
```

규칙과 모델이 나누어 맡는다. 못 채운 목표에서 거꾸로 짚어 지금 할 수 있고 조건에 가까워지는 다음 행동만 모은다. 모르는 값에 더하거나 수의 범위를 넘는 결과가 하나라도 있는 행동은 뺀다. 하나뿐이면 모델을 부르지 않고 정하고, 둘 이상이면 그 이름들을 모두 보여 모델이 하나를 고르거나 알맞은 것이 없다고 답하게 한다. 고른 결과를 가정해 다시 모으며, 가정한 상태에서 목표에 이르렀을 때만 순서를 돌려준다.

- 제안 하나에 모델 호출 4번, 12단계, 모두 합쳐 60초까지다. `StrategyAdvisor`의 제한 시간(기본 20초)도 호출을 모두 합친 시간이다. 취소하면 보낸 요청의 응답만 받고 더 묻지 않는다.
- 잘린 답이나 보기와 글자까지 같지 않은 답은 고치지 않고 제안 전체를 버린다. 한 자리에 이름이 같은 행동이 둘이거나 프롬프트가 3,000자를 넘으면 묻지 않고 실패한다.
- 선택지가 경쟁하면 각 행동 후 남은 단계에서 사실 값이 어디까지 달라질 수 있는지 확인한다. 예를 들어 마지막 전지를 보존해야 하는데 다시 충전할 수 없다면 그것을 쓰는 후보를 뺀다. 서로 양립할 수 없는 조건까지 모두 판별하지는 못한다. 도중에 막히면 제안 없이 끝난다.
- 행동 ID와 등록 순서를 바꿔도 같은 NPC와 목표에서는 같은 이름의 보기를 같은 순서로 제시한다. 서로 다른 NPC에서 첫 보기를 분산한다. 작은 모델 자체의 위치 선호가 사라진다는 보장은 없다.
- 지금 상태와 행동을 실행한 뒤의 값을 보낸다. 이미 확인한 조건을 보기마다 반복하지 않고, 쓰임이 같으면 한 번만 적는다. 이때 성격도 함께 보내고 바뀔 수 있는 사실이 여섯 개 이하면 각 행동에서 그대로 남는 값도 같은 순서로 비교할 수 있다. 이 비교에 모델을 추가로 부르지 않는다.
- `model.LastTrace`로 규칙이 정한 단계와 모델이 고른 단계, 그때의 보기와 고른 위치, 호출 수를 확인한다. 이름과 사실의 값은 담지 않는다. 제안이 없을 때 모델이 사양했으면 `Declined`, 고를 행동이 떨어졌으면 `Stalled`, 한도에 걸렸으면 `Limited`이고 셋 다 `StrategyOutcome.NoIdea`가 된다. 답이 어긋났으면 `Rejected`다. `Calls`가 0이면 모델은 관여하지 않은 것이다.
- `TryRequest`에 같은 NPC의 `StrategyMemory`를 넘기면 거절·금지된 단계는 보기와 문법, 준비 단계 탐색에서 제외한다. 그 밖의 실패 원인과 80자 이내의 성격은 프롬프트에 여유가 있으면 함께 보낸다. 상대가 다시 시도를 허락한 경우 `memory.AllowRetry(goalId, actionId, targetId, partner)`로 해당 기록만 지울 수 있다. 실제 행동의 동의·허가·결과 확인은 그대로 필요하다.
- 순서는 적어 준 조건과 결과로만 따진 제안이다. 이 패키지는 아무것도 실행하지 않는다.

모델은 여러 행동 가운데 무엇이 알맞은지만 고른다. 조건과 결과가 실제로 맞는지는 모델이 아니라 `Npc.Autonomy`가 게임에 확인한다. 제안을 받으면 `NpcDriver.Follow(request)`에 넘긴다. 세계가 `IStrategyWorld`를 구현해야 하며, `Follow`는 지금의 사실, 물건, 권한에 순서 전체를 대 보고 이후의 `Step`이 한 단계씩 평소 규칙대로 한다. 단계마다 적은 결과가 세계에서 보여야 다음으로 가고, 끝까지 보였을 때만 `Confirmed`다.

`StrategyMemory`는 `Confirmed`로 끝난 순서만 기억한다. 같은 장면에서는 `TryRequest`가 이 클라이언트를 부르지 않고 그 순서를 돌려주며, 이때도 `Follow`의 확인은 같다. 사용법은 소스 저장소의 `docs/ports.md`에 있다.

검수한 표현을 쓰는 `DialogueService.ReplyAsync`는 기본 700ms에 표현을 선택하지 못하면 기본 대사를 사용한다. 두 방식 모두 서버 슬롯은 하나다. `IDialogueModel`을 통해 보낸 이전 응답이 정리되기 전까지 다른 요청은 캐시·기본 표현을 사용하거나 표시를 건너뛴다. `LlamaCppModel` 구체 형식으로 직접 호출하면 취소가 HTTP 요청을 즉시 중단하므로 서버의 이전 작업이 끝났다는 보장은 없다.

`DialoguePrompt`를 직접 만들 때 선택지를 지정하면 한 글자만 고르게 한 뒤 그에 해당하는 원문을 돌려준다. 이 생성자에서 선택지를 생략하면 기존 Qwen3 단문 실험 형식을 사용한다. `docs/dialogue.md`와 `samples/Dialogue`에서 연결 방법을 확인할 수 있다. 생성문은 틀릴 수 있으므로 게임 명령이나 실제 보상의 근거로 사용하지 않는다.
