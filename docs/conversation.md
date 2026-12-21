# NPC가 대사를 직접 만드는 대화

주인공이 자유롭게 말하면 NPC가 한국어로 답한다. NPC가 먼저 옆 동료에게 일을 부탁하고, 상대가 대답하는 흐름도 같은 API를 사용한다. 개발자는 인물의 성격·말투와 게임에서 실제로 일어난 일을 제공한다. 대사나 답변 후보를 일일이 쓸 필요가 없다.

## 로컬 실행

Windows x64, PowerShell 7과 .NET 11 SDK로 저장소 루트에서 실행한다. 첫 설치에는 네트워크가 필요하다. 모델 설치 후 대화 내용은 같은 PC의 127.0.0.1로 전송한다. 서버는 GPU 레이어 0개와 추론 슬롯 하나로 실행되며 데모를 닫으면 함께 종료된다.

```powershell
./tools/Install-LocalModel.ps1 -Conversation
./tools/Demo-Conversation.ps1 -Threads 2 -Genre Inn
```

“지난 장날에 내가 뭘 줬는지 기억나?”처럼 입력한다. 빈 줄로 끝낸다. `-Genre`에는 `Inn`, `Cafe`, `Life`, `Survival`, `Rpg`, `Strategy`, `Sports`, `Rhythm`을 쓸 수 있다. 다른 실행 방식은 아래와 같다.

```powershell
./tools/Demo-Conversation.ps1 -Threads 2 -Pair
./tools/Demo-Conversation.ps1 -Threads 2 -Compare
./tools/Demo-Conversation.ps1 -Threads 1 -Verify
```

- `-Pair`는 직원 누리와 다미가 주문을 나눠 처리하는 동안 네 번 말한다. 누리는 업무량과 신뢰를 비교해 도움을 청하고 다미는 실제로 요청을 수락한다. 업무 완료는 `Ask`, `TryStart`, `TryComplete`에서 판정한다. 모델이 응답하지 않아도 주문 수량은 달라지지 않는다.
- `-Compare`는 같은 질문에서 기억, 감정, 현재 상황, 성격을 하나씩 바꾼다. 이어서 산책 요청을 받아들이거나 거절한 결과를 각각 말한다.
- `-Verify`는 8가지 상황, 저장 후 후속 질문, 두 NPC의 대화, 조건별 비교와 결정 표현을 [실제 출력으로 확인](../samples/Conversation/ConversationChecks.cs)한다. [실측과 한계](verification-speech.md)를 함께 본다.

## 게임에 연결하기

[설치 안내](ports.md)에 따라 `CianJS.Npc.Autonomy`와 `CianJS.Npc.LocalLlm`을 연결한다. 직접 게임에 붙일 때는 별도 PowerShell에서 `./tools/Start-LocalModel.ps1 -Conversation -Threads 2`를 실행한다. 기본 포트는 18083이다. 아래 코드는 게임에서 필요한 상태와 한 턴의 예다. 게임 세션마다 하나의 클라이언트와 서비스를 공유한다.

```csharp
using System;
using System.Collections.Generic;
using Npc.Autonomy;
using Npc.LocalLlm;
using Npc.Memory;

using var model = new LlamaCppModel(18083);
var service = new DialogueService(model);
using var npc = new NpcAgent("gardener");
var chat = new Conversation(npc.Id, "player");
var profile = new SpeechProfile("아라", "수줍은 정원사", "친한 친구에게 반말");
var scene = new SpeechScene(profile, "player", "민호", "정원에서 봄꽃을 보고 있다");

// 실제 선물 사건이 발생할 때 한 번 기록한다. 게임의 사건별 공개 정보에 해당한다.
npc.Remember("spring-gift", new Experience(1, 0, "player", "gift", 35, TargetId: npc.Id),
    15, new EmotionChange("반가움", 95, 1));
var gifts = new Dictionary<long, string> { [1] = "들꽃" };
string? PublicFact(Experience e) => e.Kind == "gift" && gifts.TryGetValue(e.Id, out var item)
    ? $"지난봄 민호가 내게 {item}을 줬다" : null;

// 입력을 받았을 때 실행한다. 먼저 말을 거는 NPC라면 Hear를 생략한다.
chat.Hear("player", "내가 작년 봄에 준 꽃이 뭐였지?");
SpeechTurn? pending = npc.TryBeginSpeech(chat, scene, service, PublicFact);

// 대화창을 갱신할 때 현재 대화와 장면을 다시 전달한다.
void UpdateSpeech(Conversation current, SpeechScene now, Action<string> show)
{
    if (pending == null || !pending.Ready.IsCompleted) return;
    var turn = pending;
    pending = null;
    if (npc.TryPresentSpeech(turn, current, now, out var line))
        show(line!.Text);
}

// 콘솔에서 한 턴을 실행할 때 사용한다. 게임에서는 매 프레임 UpdateSpeech를 호출한다.
if (pending != null)
{
    await pending.Ready;
    UpdateSpeech(chat, scene, Console.WriteLine);
}
```

호스트는 위 객체를 게임이 끝날 때까지 보관하고 종료 시 해제한다. 렌더링 스레드를 `Wait()`나 `.Result`로 멈추지 않는다. 표시 가능할 때만 `TryPresentSpeech`를 호출하고 성공한 텍스트를 즉시 평문으로 보여 준다. 대화창을 닫거나 다른 장소로 이동하면 해당 턴의 취소 토큰을 취소하고 보관한 턴을 해제한다. `CanTalk`에는 거리, 연출, 동의 등 게임의 최신 조건을 반영한다.

### 인물과 기억

- 두 사람의 내부 ID는 참여자 비교에 쓰인다. 모델에는 화면에 보이는 이름, 성격, 말투, 상황, 의도, 상대에 대한 신뢰 단계와 가장 강한 감정, 공개할 기억, 최근 대화가 전달된다. 이름은 32자, 성격 80자, 말투 40자, 상황 160자, 의도 80자, 감정 이름 32자, 공개 기억 120자까지다. 줄 구분자와 역할 구분자 `<|`, `|>`는 거부한다. 길이는 UTF-16 코드 단위다.
- `DescribeForSpeech`는 현재 상대가 행위자이고 NPC가 직접 겪은 유효한 사건만 다룬다. 소문·목격·학습용 기록과 해결·만료된 사건은 제외한다. 공개 함수가 반환한 설명 중 최근 발화와 겹치는 두 글자 묶음, 중요도, 최신 순으로 하나를 고른다. 공개 함수를 생략하거나 null을 돌려주면 사건 본문을 모델에 보내지 않는다. 함수는 시작과 표시 때 모두 호출할 수 있으므로 상태를 읽기만 한다.
- 게임이 이미 처리한 요청에는 `SpeechScene.RequestOutcome`에 실제 `plan.Decision.Command`를 넘길 수 있다. 이때만 모델 문법이 수락 또는 거절에 맞는 한국어 말머리를 제한한다. 나머지 표현과 이유는 모델이 생성한다. `Intent`는 행동의 목적을 전달하는 선택 필드다.

### 대화 순서와 저장

- 플레이어 입력은 한 줄 192자까지다. `Hear`는 플레이어가 실제로 한 말에만 호출한다. NPC 두 명에게 같은 `Conversation`을 전달하고 화자·상대·상황을 바꿔 다음 턴을 요청하면 직전 발화의 주인이 바뀐다. NPC끼리는 한 번씩 번갈아 최대 4턴 말한다. 플레이어의 새 입력은 자동 턴 수를 초기화한다. 같은 NPC가 자기 말에 답할 수 없다.
- 시작할 때 진행·중단 중인 작업이나 대기 중인 명령이 없어야 한다. 응답이 오는 동안 새 발화, 대화 객체 교체, 사실·신뢰·감정 종류·장면 변경, 행동 시작, 취소가 발생하면 이전 응답을 버린다. 같은 감정의 강도만 변하면 표시할 수 있다. 감정이 완전히 사라지면 종류가 바뀐 것으로 본다. 승인 규칙을 추가하려면 `TryPresentSpeech`의 `approve`에 출력 검사 함수를 전달한다. 모델이 생성한 내용이나 승인 함수가 게임 명령을 대신하지 않는다.
- 대화 기록에는 실제 발화 최대 4개와 연속 자동 턴 수가 남는다. 두 참여자의 저장본과 `chat.Capture()`를 같은 슬롯에 함께 저장한다. 로드 시 `Conversation.Restore(npc.Id, "player", snapshot)`를 사용하고 이전 턴을 해제한다. `AgentSnapshot`에 대화 텍스트가 자동으로 들어가지는 않는다. 플레이어의 말도 저장되므로 삭제·보관 범위는 게임이 관리한다.
- 생성 대화는 표시 시 `LastSpokeAt`을 갱신한다. 모델이 참고한 기억을 실제로 말했다고 단정할 수 없으므로 검수형 주제의 `MentionedAt`은 자동으로 바꾸지 않는다. 검수형과 함께 쓸 때는 `cooldownTicks`로 연달아 말하는 것을 막고, 확실히 언급한 사건만 게임이 `TryMarkMentioned`로 지정한다.

## 성능과 한계

서버는 한 번에 하나씩 생성한다. 대기열과 생성 결과 캐시는 없다. 서버가 없거나 바쁘거나 기본 12초 이내에 유효한 문장이 오지 않으면 그 턴은 말없이 끝난다. 게임은 전경 대화를 우선하고, 각 프레임마다 같은 요청을 다시 만들지 않는다. 자동 발화는 한 문장, 사용자 응답은 보통 한두 문장이다. 로컬 어댑터는 최대 64토큰, 출력은 96자까지 허용한다. 입력 길이 상한과 서버의 2,048토큰 문맥 한도는 별개다. 긴 입력은 게임에서 요약한다.

한국어 평문·역할·반복 검사로 의미의 정확성까지 증명할 수 없다. 게임이 제공하지 않은 사실을 말하거나 역할을 혼동할 수 있다. 보상, 아이템 이동, 실제 요청 수락은 게임 상태로 결정한다. 반드시 정확해야 하는 장면에는 [검수한 표현](dialogue.md)을 사용할 수 있다. 다른 모델은 `IDialogueModel.GenerateAsync`에서 `DialoguePrompt.Messages`, `RequestAccepted`, `IsAutomatic`을 읽어 연결한다.

기본 생성 예제는 [Kakao Kanana 1.5 2.1B Instruct 2505](https://huggingface.co/kakaocorp/kanana-1.5-2.1b-instruct-2505)와 [horongbul의 Q4_K_M GGUF](https://huggingface.co/horongbul/kanana-1.5-2.1b-instruct-2505-GGUF), [llama.cpp b13368](https://github.com/ggml-org/llama.cpp/releases/tag/b13368)을 사용한다. 모델과 서버는 NuGet과 Unity 패키지에 포함하지 않는다. 설치 스크립트는 버전과 SHA-256을 고정하고 [모델 라이선스](https://huggingface.co/kakaocorp/kanana-1.5-2.1b-instruct-2505/blob/7df4bc35ccd610e451809d7106e1c3cf82bfd44c/LICENSE)도 로컬에 둔다. 게임에 함께 배포할 때는 서버·모델·변환본 각각의 배포 조건을 확인한다.
