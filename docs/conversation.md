# NPC가 대사를 직접 만드는 대화

주인공이 자유롭게 말하면 NPC가 한국어로 답한다. NPC가 먼저 옆 동료에게 일을 부탁하고, 상대가 대답하는 흐름도 같은 API를 사용한다. 개발자는 인물의 성격·말투와 게임에서 실제로 일어난 일을 제공한다. 대사나 답변 후보를 일일이 쓸 필요가 없다.

이미 Unity나 Godot .NET 캐릭터가 있다면 [기존 대화창과 연결하기](engine-adapters.md#캐릭터와-대화창-연결)부터 확인한다. 행동을 처리한 인물의 기억·감정으로 말하게 하려면 같은 캐릭터를 사용한다. C# 게임에서는 `EngineAgent.Speech`로 요청하고, 별도 화자를 만들지 않는다. 아래의 `NpcAgent` 예제는 코어를 직접 사용하는 게임용이다.

## 장부나 약속을 확인할 때

현재 공개할 수 있는 항목을 등록하면 질문마다 답을 골라 줄 필요가 없다. 아래 예시에서는 “정비 약속 아직 유효하지?”라고 물으면 취소 사실을 전한다. “누가 공구함 주인이야?”에는 소유자를 말한다.

```csharp
var counter = new SpeechScene(new("다인", "신중함", "존댓말"), "guest", "하랑", "정비소");
var status = ActivityState.Cancelled;
var publicScene = counter with {
    ReadRecords = () => new[] {
        SpeechRecord.Activity("정비 약속", status).WithTopics("정비 예약"),
        SpeechRecord.Owner("공구함", "다인")
    },
    RecallRecord = e => e.Kind == "received" ? SpeechRecord.Transfer("하랑", "다인", "장갑", 1, "켤레") : null
};
var talk = new Conversation(npc.Id, publicScene.Listener);
talk.Hear(publicScene.Listener, "정비 약속 아직 유효하지?");
var pending = npc.TryBeginSpeech(talk, publicScene, service);
if (pending != null && pending.Ready.IsCompleted &&
    npc.TryPresentSpeech(pending, talk, publicScene, out var answer))
    Console.WriteLine(answer!.Text);
```

- `ReadRecords`는 NPC가 이 상대에게 공개할 수 있는 현재 장부 항목들을 돌려준다. 한 번에 64건까지만 준다. 초과하면 일부만 보고 답하지 않도록 모른다고 한다. `RecallRecord`는 해당 상대와 직접 겪은 미해결·미만료 기억만 받는다. 예시는 특정 사건 종류 하나에 대응하는 물건을 보여 준다. 실제 게임에서는 사건 ID로 확인한 값을 쓰고 숨길 사건에 `null`을 돌려준다.
- 한국어 사실 질문으로 판단하면 이름과 `WithTopics`의 검색어를 조사와 함께 비교한다. 질문에 주체나 시점이 빠져 서로 다른 답이 동점이면 모른다고 한다. 같은 점수면 현재 장부를 과거 기억보다 우선한다. 숫자나 시점만으로는 고르지 않는다. 검색어는 대사와 모델에 전달되지 않는다. 게임이 정해 둔 요청 결과·동기·`Focus`가 우선한다.
- 일반 대화에서는 `DialoguePrompt.RecallQuestion`으로 확인 질문과 근거를 구별한다. 한국어 유도 질문과 수량·담당 등 일부 사실 질문에는 생성 결과도 확인한다. 근거 문장과 어미까지 대조할 수 있으면 `Model`로 표시하고, 근거를 벗어나면 공개한 상태·기억을 다시 말하거나 모른다고 답한다(`DialogueSource.Memory`). 실제 표시한 문장만 대화에 들어간다. 일부 자연스러운 바꿔 말하기도 보수적으로 대체한다. 모든 한국어 질문을 인식하거나 상충하는 자유 서술의 진위를 판정하지는 못한다.

게임이 이미 대상 항목을 확정한 전용 화면에서는 해당 턴에만 `ReadRecord`를 지정할 수 있다. 자동 검색과 동시에 지정하지 않는다. 플레이어가 말한 수치나 사람 이름을 그대로 사실로 넘기지 않는다.

```csharp
var scene = new SpeechScene(new("다인", "신중함", "존댓말"), "guest", "하랑", "정비 일정 확인");
var state = ActivityState.Scheduled;
var checkedScene = scene with { ReadRecord = () => SpeechRecord.Activity("정비 약속", state) };
var chat = new Conversation(npc.Id, scene.Listener);
chat.Hear(scene.Listener, "정비 약속 아직 유효하지?");
var turn = npc.TryBeginSpeech(chat, checkedScene, service);
// 취소되면 앞서 만든 답은 표시되지 않는다. 다음 요청은 취소 사실을 전한다.
state = ActivityState.Cancelled;
if (turn != null) npc.TryPresentSpeech(turn, chat, checkedScene, out _);
```

- `SpeechRecord.Transfer`는 전달자·수령자·물건·수량, `Owner`와 `Quantity`는 주인과 금액 등을 읽는다. `Activity`는 예정·취소·미착수·진행·완료를 구별한다. `Details`에는 장소·역할 같은 이름과 값을 최대 세 쌍 준다. 짧은 명사를 쓰고 대화 길이 제한을 지킨다.
- 게임은 해당 NPC가 지금 알고 상대에게 공개해도 되는 값만 반환한다. 모르면 `SpeechRecord.Unknown`, 비밀이면 `null`을 반환한다. 읽기 함수는 게임 스레드에서 여러 번 호출될 수 있다. 표시 직전 상태가 바뀌면 폐기한다.
- 플레이어가 같은 사실을 다시 묻는다면 장부를 다시 읽고 같은 답을 줄 수 있다. 모델이 같은 문장을 되풀이하거나 NPC끼리 같은 답을 주고받는 경우에는 기존 반복 방지가 적용된다.
- 장부 답변은 직접 요청과 `SpeechScheduler.Request` 모두 모델 없이 바로 준비된다. 출처는 `DialogueSource.Record`이며 생성 아이콘은 켜지지 않는다. 게임에 행동을 명령할 권한은 없다.

## 로컬 실행

Linux x64의 CPU·CUDA 실행과 macOS ARM64 준비 방법은 [엔진 연결 안내의 로컬 대화](engine-adapters.md#로컬-대화)를 참고한다.

Windows x64, PowerShell 7과 .NET 11 SDK로 저장소 루트에서 실행한다. 첫 설치에는 네트워크가 필요하다. 모델 설치 후 대화 내용은 같은 PC의 127.0.0.1로 전송한다. 서버는 추론 슬롯 하나를 사용하며 데모를 닫으면 함께 종료된다.

```powershell
./tools/Install-LocalModel.ps1 -Conversation
./tools/Demo-Conversation.ps1 -Threads 2 -Genre Inn
```

기본값은 [GPU 우선 자동 실행](gpu.md)이다. `-Threads`는 GPU 사용 중에도 CPU 쪽 작업 스레드 수를 지정한다. GPU가 반드시 필요하면 `-GpuLayers all`, 일부만 올리려면 `-GpuLayers 8`, CPU만 쓰려면 `-GpuLayers 0`을 붙인다. GPU를 켜도 행동 결정·저장·표시 검사는 기존 경로를 유지한다.

게임과 추론을 합쳐 논리 CPU 두 개를 쓴다면 `./tools/Start-LocalModel.ps1 -Conversation -GpuLayers 0 -Threads 2 -SharedCpuThreads 2`로 시작할 수 있다. CPU 전용 실행에서는 게임을 위해 가급적 한 자리를 남기고, 추론 스레드를 1개 이상, 요청한 수 이하로 제한하며 대기 중 폴링을 끈다. 이 설정은 CPU 선호도를 고정하지 않는다. 생략하면 요청한 스레드 수를 그대로 쓴다. GPU 사용 중에는 적용하지 않고 자동 실행이 CPU로 전환될 때는 적용한다. CPU 대화 서버도 로딩 중 짧은 시험 입력을 한 번 처리하고 그 결과를 버린다. 스레드 수가 적으면 단독 생성은 더 느릴 수 있다.

“지난 장날에 내가 뭘 줬는지 기억나?”처럼 입력한다. 빈 줄로 끝낸다. `-Genre`에는 `Inn`, `Cafe`, `Life`, `Survival`, `Rpg`, `Strategy`, `Sports`, `Rhythm`을 쓸 수 있다. 다른 실행 방식은 아래와 같다.

```powershell
./tools/Demo-Conversation.ps1 -Threads 2 -Pair
./tools/Demo-Conversation.ps1 -Threads 2 -Social -Change
./tools/Demo-Conversation.ps1 -Threads 2 -OwnPlan
./tools/Demo-Conversation.ps1 -Threads 2 -Compare
./tools/Demo-Conversation.ps1 -Threads 1 -Verify
```

- `-Pair`는 직원 누리와 다미가 주문을 나눠 처리하는 동안 네 번 말한다. 누리는 업무량과 신뢰를 비교해 도움을 청하고 다미는 실제로 요청을 수락한다. 업무 완료는 `Ask`, `TryStart`, `TryComplete`에서 판정한다. 모델이 응답하지 않아도 주문 수량은 달라지지 않는다.
- `-Social`은 [연주를 들은 손님들과 동행 약속](social.md)을 보여 준다. `-Change`를 붙이면 약속을 취소한다. `-Social -Verify`는 이 장면의 세 발화를 검사한다.
- `-OwnPlan`은 [자기 일정을 지키는 누리](social.md#자기-일정을-지키게-할-때)를 보여 준다. 처음 한 번 거절하는 말만 모델이 만든다. 화가 난 날의 거절과 횟수를 말하는 대사는 게임에 미리 써 둔 문장이다.
- `-Compare`는 같은 질문에서 기억, 감정, 현재 상황, 성격을 하나씩 바꾼다. 이어서 산책 요청을 받아들이거나 거절한 결과를 각각 말한다.
- `-Verify`는 8가지 상황, 저장 후 후속 질문, 두 NPC의 대화, 조건별 비교와 결정 표현을 [실제 출력으로 확인](../samples/Conversation/ConversationChecks.cs)한다. [실측과 한계](verification-speech.md)를 함께 본다. `-Reasons`, `-Promises`, `-Partner`를 덧붙이면 같은 서버에서 [실제 판단](#이름만-주고-실제-판단을-말하게-할-때)과 약속, [다른 사람을 먼저 찾은 이유](social.md#부탁을-지나친-상대-대신-다른-사람을-찾게-할-때)를 말하는 장면도 이어서 검사한다. 정해진 틀에서 고르는 말이 섞여 있어 앞선 응답 시간 통계에는 넣지 않는다.

### 한 문장으로 답하기

로컬 HTTP 대화는 서버가 돌려주는 최근 입력 처리 시간과 토큰당 생성 시간으로 남은 기한을 확인한다. 두 문장까지 허용한 일반 답변이 기한을 넘길 위험이 있으면 다음 답을 완결된 한 문장으로 요청한다. 64토큰 상한과 시간 제한은 그대로다. 처리 시간이 늘어나면 즉시 반영하고, 줄어들면 최근 값과 평균을 낸다. 장면이 바뀌면 입력을 다시 처리할 수 있으므로 최근 예측 오차의 가중 평균만큼 여유를 둔다. 유효한 표본이 없거나 30초 이상 지났으면 기본 형식을 쓴다. 첫 요청, 긴 한 문장, 갑작스러운 부하 증가에서는 여전히 시간 초과가 가능하다.

일반 대화에만 자동으로 적용한다. `Intent`, `Motive`, `Facts`, `Focus`, 처리한 명령이나 NPC의 자동 발화에는 적용하지 않는다. `BudgetedReplies`로 자동 전환 횟수를 읽는다. 긴 설명이 중요하면 `new LlamaCppModel(18083, singleSentence: false, adaptToBudget: false)`로 끌 수 있다. 직접 `singleSentence: true`를 지정한 경우의 규칙은 아래와 같다.

짧은 대답이 어울리는 장면에서는 `-SingleSentence`를 붙인다. 이 소스 빌드의 선택 기능이며 기존 `v1.0.0` 배포 파일에는 없다.

```powershell
./tools/Demo-Conversation.ps1 -GpuLayers 24 -Threads 1 -SingleSentence -Verify
```

게임에서는 모델을 만들 때 켠다.

```csharp
using var model = new LlamaCppModel(18083, singleSentence: true);
```

플레이어의 말에 자유롭게 답하는 일반 한국어 대답에만 적용된다. 모델이 문법에 따라 처음부터 완결된 한 문장을 생성하며, 문장을 잘라 맞추지 않는다. 형식에 맞지 않는 응답은 표시하지 않는다. NPC의 자동 발화, `Focus`, `RequestOutcome`, 선택지 방식은 기존 형식을 유지한다. GPU 레이어 수와 스레드 수도 자동으로 바꾸지 않는다.

여기서 한 문장은 문법이 허용하는 한 줄을 뜻한다. 반말에서는 “와~ 죽을 먹었어!”처럼 줄 중간에 `~`나 `…`가 들어갈 수 있어 감탄과 본문이 이어진 말도 한 문장으로 취급한다.

답이 짧아지면 필요한 맥락이 빠질 수 있다. 실제 모델로 데모를 검사했을 때 기본 답변과 한 문장 답변 모두 23개 중 23개가 핵심어 검사를 통과했다. 그래도 한 문장을 켠 RPG 장면의 답은 “아니, 이번엔 같이 가자.”였고 왜 함께 가려는지는 말하지 않았다. 핵심어 검사는 이런 누락을 잡지 못하며 대사 품질을 보장하지 않는다. 이유나 사연이 중요한 장면에서는 두 옵션을 모두 끄고 실제 대화도 확인한다.

데모에서 `-Threads 1 -Verify`를 쓰면 모델 서버를 논리 CPU 하나에 고정한다. 제공하는 `measure-render.ps1`은 서버의 CPU를 고정하지 않는다. [CPU 경쟁을 더한 시험](rendering.md#cpu-경쟁을-더한-시험)에서만 실험용 도구로 스레드 1개인 서버도 논리 CPU 두 개에 고정했으므로 데모 결과와 같은 조건으로 비교할 수 없다.

### 미리 생성과 우선순위 예제

`SpeechScheduler`의 동작은 `--schedule` 예제로 확인한다. `Demo-Conversation.ps1`에는 이 옵션이 없으므로 서버를 띄운 채 별도 PowerShell에서 샘플을 직접 실행한다.

```powershell
# 첫 번째 창
./tools/Start-LocalModel.ps1 -Conversation -Threads 2

# 두 번째 창
dotnet run --project samples/Conversation -c Release -- 18083 --schedule --verify
```

[예제](../samples/Conversation/ScheduledScene.cs)는 미리 만든 인사의 재사용, 상황이 바뀐 예측의 폐기, 플레이어·주변·배경 순서의 생성을 차례로 보여 준다. 세 가지가 모두 맞으면 `SCHEDULE_PASS`가 나온다. 이 검사는 호출 순서와 재사용만 확인하며 대사의 내용이나 프레임 시간은 평가하지 않는다. `--verify`를 붙이면 대사별 결과와 대기 시간도 출력한다. `--offline`, `--social`, `--own-plan`, `--change`, `--pair`, `--compare`와는 함께 쓸 수 없다.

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

### 모델 작동 표시와 응답 시간

게임 스레드에서 `SpeechTurn`이나 `DialogueTurn`의 `GetDisplay`를 호출해 이름표와 말풍선을 그린다. [표시 설정](../src/Npc.Autonomy/DialogueDisplay.cs)은 플레이어별로 보관할 수 있다. 두 옵션 모두 표시만 바꾸며 모델 호출, 대사 승인, 대화 기록에 영향을 주지 않는다.

```csharp
// 플레이어 설정을 만들 때 한 번만 생성한다. 아래 두 값이 기본값이다.
var settings = new DialogueDisplaySettings
{
    ShowModelIndicator = true,
    ShowResponseTime = false
};

// 턴이 진행 중이거나 승인한 대사를 보여 주는 동안 매 프레임 읽는다.
DialogueDisplayState display = turn.GetDisplay(settings);
bool showSpinner = display.Indicator == ModelIndicator.Generating;
bool showCheck = display.Indicator == ModelIndicator.Generated;
long? milliseconds = display.ResponseMilliseconds;
```

- 모델이 실제로 답을 생성하는 동안 `Generating`을 반환한다. 대기열에서 차례를 기다리거나 답이 준비돼 표시 승인을 기다리는 동안은 `Hidden`이다.
- `TryPresentSpeech` 또는 `TryPresentDialogue`가 모델 답을 승인하면 `Generated`가 된다. 취소·거절된 응답이나 캐시에서 읽은 문장, 대체 대사에는 완료 표시와 시간이 붙지 않는다.
- `ShowModelIndicator = false`로 바꾸면 즉시 `Hidden`이 된다. 같은 턴에서 `ShowResponseTime = true`로 설정하면 작동 표시를 숨겨도 승인한 답의 시간은 읽을 수 있다. 표시할 시간이 없으면 `null`이다.
- 시간은 현재 턴 요청부터 표시 승인까지의 경과 시간이다. 대기열, 모델 통신, 검증과 게임 스레드가 승인하기까지의 대기를 포함한다. 미리 생성한 대사의 경우 요청 전에 쓴 시간은 제외한다.

키트는 표시 상태를 돌려준다. 아이콘, 단축키와 설정 저장은 게임이 담당한다. [Unity 연결 예시](gameplay/README.md#대화-표시-설정)에서 두 옵션을 각각 바꾸는 방법을 볼 수 있다.

### 첫 대화 준비

Unity Mono처럼 첫 실행 때 코드를 컴파일하는 환경에서는 첫 대화에 초기화 비용이 몰릴 수 있다. 필요하면 게임플레이 전 로딩 단계의 비동기 메서드에서 한 번 준비한다. 이 소스 빌드의 선택 기능이며 기존 `v1.0.0` 배포 파일에는 없다.

```csharp
// 로딩 중 한 번만 호출한다. Update나 NPC마다 호출하지 않는다.
await NpcAgent.WarmUpSpeechAsync();
```

별도 스레드에서 임시 NPC와 짧은 고정 응답으로 요청부터 표시까지 거친 뒤 결과를 버린다. 같은 런타임의 여러 호출은 준비 작업 하나를 공유한다. 플레이어 데이터, 네트워크, 실제 모델은 사용하지 않으며 이후의 대답도 바꾸지 않는다. HTTP와 JSON 처리, 모델 서버는 이 함수에서 준비하지 않는다. 준비를 끝내지 못하면 `InvalidOperationException`이 발생한다. UnityPlay는 대화가 켜져 있으면 장면 로딩과 함께 시작하고 플레이 전에 완료를 확인한다.

### 플레이어가 말하기 전에 준비하기

CPU만 쓰는 PC에서는 모델이 인물과 상황을 읽는 시간도 답을 늦춘다. 플레이어가 다가오거나 입력창을 열 때 `TryPrepareSpeech`를 부르면 이미 정해진 앞부분을 서버가 먼저 읽는다. 이 소스 빌드의 선택 기능이며 부르지 않으면 이전과 똑같이 동작한다.

대화형 콘솔 예제에서는 직접 타이핑하는 동안 이 준비를 시작한다. 입력을 파일에서 읽거나 `--verify`로 검사할 때는 미리 읽지 않는다. 사용자가 말을 마친 뒤의 대기를 줄일 수 있지만 전체 연산량이 줄어든다는 보장은 없다. 준비가 끝날 때까지 입력을 막지 않는다.

```csharp
// 다가오거나 입력을 시작할 때, 장면이 바뀌었을 때 부른다. 여유가 없는 프레임에는 부르지 않는다.
void OnTypingStarted(CancellationToken left) =>
    npc.TryPrepareSpeech(chat, scene, service, PublicFact, cancellationToken: left);
```

- 플레이어의 말은 추측하지 않고 대사도 만들지 않는다. 서버에는 조각마다 `n_predict: 1`을 보낸다. 이때 나온 토큰 하나는 읽지 않고 버리며 표시, 기록, 답변에 쓰지 않는다. NPC, 대화 기록, 저장 내용은 그대로다. 실제 요청의 프롬프트와 설정, 표시 직전 검사도 바뀌지 않는다.
- 게임 스레드에서는 프롬프트만 만들고 기다리지 않는다. 같은 맥락으로 다시 불러도 한 번만 보내지만 부를 때마다 프롬프트를 만드므로 매 프레임 부르지 않는다. 장면이 바뀌면 이전 준비가 멈춘 뒤 새로 시작한다. 그사이 여러 번 바뀌었으면 가장 최근 장면만 준비한다.
- 앞부분은 짧은 조각으로 나누어 보낸다. 준비 중에 실제 요청이 오면 `Busy`로 끝내지 않고, 보내던 조각 하나만 기다린 뒤 나머지를 건너뛴다. 그 시간도 요청의 제한 시간에 들어간다. 기본 700ms인 `ReplyAsync`와 서비스를 함께 쓰면 준비 중에 기본 대사가 나올 가능성이 커진다.
- 실패하거나 제한 시간을 넘긴 준비는 맥락이 바뀌거나 대사를 요청할 때까지 되풀이하지 않는다. `false`여도 평소처럼 요청하면 된다.
- 서버 캐시는 하나다. 준비한 뒤 다른 NPC가 말하면 효과가 사라진다. 플레이어의 말에 따라 고르는 기억이나 동기가 달라지거나 `RequestOutcome` 등으로 장면이 달라지면 그 앞까지만 재사용한다. `SpeechScheduler`의 예측은 준비가 끝날 때까지 기다린다.
- 모델이 읽는 일을 앞당길 뿐 없애지는 않는다. 플레이어가 말을 걸지 않으면 그만큼 CPU를 더 쓴다.
- 현재 `LlamaCppModel`만 지원한다. `AdaptiveLlamaCppModel`과 `PacedLlamaCppModel`에서는 `false`다. 다른 모델은 `IPreparableDialogueModel`을 구현한다.

[장르 검사](../verification/PortScenarios.cs)의 `PreparedSpeech`는 일곱 게임의 업무로 이 규칙을 확인한다. 준비한 앞부분에 플레이어의 다음 말이 없는지, 모델이 느려도 업무가 계속되는지, 실제 입력이 준비를 멈추는지, 하던 일이 바뀌면 이전 답을 버리는지 본다. 모의 모델이므로 속도와 대사 품질은 확인하지 않는다.

#### 측정 결과

Ryzen 9 5900X와 RTX 3070 Ti가 있는 PC 한 대에서 CPU와 서버를 고정하고, 만든 장면으로 1회씩 잰 값이다. 표본이 작아 다른 PC나 게임, 렌더링과 함께 돌릴 때의 속도는 이 값으로 짐작할 수 없다.

먼저 준비 기능 없이 여덟 장면의 자유 생성 대답 23개를 쟀다.

| 실행 | 중앙값 | p95 | 최대 |
| --- | ---: | ---: | ---: |
| Vulkan GPU 33/33 레이어, 스레드 2개 | 136ms | 306ms | 363ms |
| CPU만, 스레드 2개 | 3,098ms | 4,895ms | 5,677ms |
| CPU만, 스레드 1개 | 6,244ms | 8,668ms | 10,100ms |

정해진 문장 틀에서 고르는 대답은 위 표에 넣지 않고 따로 확인했다. 세 실행 모두 사실 대답 5/5, 약속 대사 4/4(지킨 약속 2/2 포함)를 통과했다.

준비 기능은 서로 다른 입력 다섯 개로 비교했다. 스레드 1개와 2개 모두 15/15가 시간 초과 없이 답했지만, **문장이 달라져 두 실행 다 엄격한 검사에서 `PRIME_FAIL`로 끝났다.** 준비를 마친 경우 준비하지 않은 대답과 글자까지 같은 것은 3/5였다. 도서관 대사는 짧아졌고 항구 대사는 비슷한 말로 바뀌었다. 400ms만 준비한 경우는 4/5가 같았고 항구 대사가 달랐다. 준비해도 같은 문장이 나온다고 보장하지 않는다.

아래 중앙값은 준비를 마쳤고 문장도 같았던 세 입력만의 값이다. 문장이 달라진 두 입력은 빠져 있다.

| CPU 스레드 | 말을 마친 뒤 표시까지, 준비 없음 → 준비 완료 | 준비 시작부터 표시까지, 준비 완료 |
| --- | ---: | ---: |
| 1개 | 7,112 → 2,368ms | 7,247ms |
| 2개 | 4,069 → 1,537ms | 3,782ms |

문장이 달라진 것까지 다섯 입력의 전체 시간을 더하면 준비했을 때와 하지 않았을 때가 스레드 1개에서 36,683ms와 36,386ms, 2개에서 20,408ms와 20,370ms다. 플레이어가 말한 뒤의 기다림은 줄었지만 전체 처리 시간은 줄지 않았다. 읽는 비용을 앞으로 옮겼을 뿐이며, 플레이어가 준비보다 먼저 말을 마치면 이득도 작아진다.

앞부분을 128토큰 단위로 나누는 방식도 따로 시험했다. 시작 토큰(BOS) 1개에 127개를 읽어 다음 요청이 128개를 재사용했지만(`start=1 read=127 next_cached=128`), 준비 오류가 두 번 났고 항구 대사가 달라지거나 시간을 넘겨 쓰지 않기로 했다.

#### 직접 비교하기

설치한 모델을 CPU로만 띄우는 [측정 스크립트](../verification/measure-priming.ps1)는 준비 없음, 준비 완료, 400ms만 준비한 경우를 같은 입력으로 비교한다. 매번 캐시를 비우고, 준비를 부른 때부터 말을 마칠 때까지(`lead_ms`), 그때부터 표시까지(`reply_ms`), 처음부터 끝까지(`wall_ms`)를 시계 하나로 잰다. 준비가 모델을 쓴 시간은 `prep_busy_ms`다. 그중 말을 마친 뒤로 넘어온 `prep_wait_ms`는 이미 `reply_ms`에 들어 있으므로 둘을 더하지 않는다. `n_predict: 1`이 정확히 토큰 하나만 만들고 다음 요청이 캐시를 다시 쓰는지도 확인한다. 답이 하나라도 빠지거나 문장이 다르면 기록을 남기고 실패한다. `-Cold`는 막 켠 서버의 첫 대답을 비교한다.

처음에는 토큰을 만들지 않으려고 `n_predict: 0`을 보냈다. CPU 스레드 2개로 띄운 b13368에서 이 확인이 실패해 비교를 시작하지 못했다(장면 0/5). 0을 보내도 토큰 하나를 만들었기 때문이다. 아래는 그때의 실패 기록이며 효과를 보여 주는 결과가 아니다.

```text
PROBE n_predict=0 holds=False predicted=1 read=128 next_read=4 next_cached=129
```

```powershell
./verification/measure-priming.ps1 -Threads 1
./verification/measure-priming.ps1 -Threads 2
./verification/measure-priming.ps1 -Threads 1 -Cold
./verification/measure-priming.ps1 -Threads 2 -Cold
```

### 여러 대사의 순서와 미리 생성

여러 NPC의 요청이 겹치거나 곧 필요할 대사를 미리 만들고 싶다면 `SpeechScheduler`를 쓴다. 이 소스 빌드의 선택 기능이며 기존 `v1.0.0` 배포 파일에는 없다. 대화가 한 번에 하나뿐이라면 위의 `TryBeginSpeech`로 충분하다. 모델 연결 방식과는 별개이므로 HTTP 서버를 그대로 쓸 수 있고, 모델 실행 방식의 선택은 [GPU 안내](gpu.md)에서 다룬다.

세계마다 하나를 만들고 모든 메서드를 게임 스레드에서 호출한다. 아래 코드는 위 예제의 `service`, `npc`, `scene`, `PublicFact`를 이어서 쓰며 `CancellationToken` 때문에 `using System.Threading;`도 필요하다.

```csharp
using var scheduler = new SpeechScheduler(service);
var talk = new Conversation(npc.Id, "player");
var hello = scene with { Intent = "민호에게 먼저 인사한다" };
SpeechTurn? waiting = null;

// 플레이어가 다가올 때 미리 만든다. 화면에 나오거나 대화에 기록되지 않는다.
void OnApproach() => scheduler.Prefetch(npc, talk, hello, describe: PublicFact);

// NPC가 실제로 인사할 때 요청한다. closed는 대화창을 닫을 때 취소하는 토큰이다.
void OnGreet(CancellationToken closed) =>
    waiting ??= scheduler.Request(npc, talk, hello, SpeechPriority.Player, PublicFact, closed);

// 플레이어가 말하면 이전 턴은 무효가 되므로 새 턴으로 바꾼다.
void OnPlayerSays(string text, SpeechScene now, CancellationToken closed)
{
    talk.Hear("player", text);
    waiting = scheduler.Request(npc, talk, now, SpeechPriority.Player, PublicFact, closed);
}

// 매 프레임 한 번 호출한다. now는 현재 장면이며 인사를 기다릴 때는 Intent까지 hello와 같아야 한다.
// spareTime은 게임이 판단한 여유다.
void UpdateScheduled(SpeechScene now, bool spareTime, Action<string> show)
{
    scheduler.Pump(spareTime);
    if (waiting == null || !waiting.Ready.IsCompleted) return;
    var turn = waiting;
    waiting = null;
    if (npc.TryPresentSpeech(turn, talk, now, out var line))
        show(line!.Text);
}
```

`Prefetch`와 `Request`는 등록만 하고, 생성은 `Pump`가 한 번에 최대 한 건 시작한다. `Pump`를 부르지 않으면 대기 중인 대사는 시작되지 않고 기한과 취소도 처리되지 않는다.

#### 미리 만든 대사의 재사용

- `Prefetch`는 NPC와 대화마다 예측을 하나만 둔다. 같은 맥락으로 다시 부르면 새로 만들지 않고 기한만 늘리며, 맥락이 달라졌으면 교체한다. NPC가 이미 다른 답을 기다리거나 지금 말할 수 없으면 `false`를 돌려준다.
- `Request`는 대화 객체, 마지막 발화, 장면, 행동, 신뢰, 공개 기억, 모델에 전달한 감정 표현이 모두 같을 때만 예측을 한 번 이어받는다. 아직 생성 중이어도 이어받는다. 하나라도 다르면 예측을 버리고 새로 생성한다.
- 플레이어의 자유 입력에 대한 답은 미리 만들 수 없다. `Hear`를 부르는 순간 마지막 발화가 바뀌어 이전 예측을 버린다. 먼저 거는 인사나 NPC끼리의 다음 말에 쓴다.
- `SpeechScene`은 값 전체를 비교한다. `Situation`에 초 단위 시각이나 좌표처럼 계속 변하는 값을 넣으면 예측을 재사용할 수 없고 표시할 때도 거절된다.
- 예측이 실패하면 같은 맥락의 `Prefetch`는 기한이 지날 때까지 `false`다. 실제 `Request`가 오면 한 번 새로 생성한다.

#### 우선순위와 프레임 여유

실제 요청은 항상 예측보다 앞서고, 각각 `Player`, `Nearby`, `Background` 순으로 시작한다. 같은 순위에서는 먼저 들어온 것이 앞선다. `Request`의 기본값은 `Player`, `Prefetch`의 기본값은 `Nearby`다.

실제 요청이 기다리면 우선순위가 같거나 낮은 생성 중인 예측을 취소한다. 다른 NPC의 요청이 이미 생성 중이면 멈추지 않는다. 취소한 뒤에도 모델이 실제로 끝날 때까지는 다음 생성을 시작하지 않으므로 플레이어의 답이 곧바로 시작된다고 보장할 수 없다.

`Pump(spareTime: false)`는 `Player` 우선순위의 실제 요청만 새로 시작한다. 예측은 `Player`로 등록했어도 기다린다. 완료된 답의 전달과 기한 처리는 계속한다. 스케줄러는 프레임 시간을 재지 않으므로 여유는 게임이 판단한다. 이미 시작한 생성의 속도를 늦추거나 멈추지도 않는다.

그 중간에는 `scheduler.Pump(SpeechPriority.Nearby, allowPredictions: false)`를 쓴다. 플레이어와 가까운 NPC의 실제 발화만 새로 시작한다. 먼 대화와 예측은 여유가 생겨 `Pump()`가 호출될 때까지 기다리며 그 사이 기한이 끝나면 폐기된다. 실제 요청을 생성할 때는 접수 뒤 남은 시간과 생성 제한 중 짧은 쪽을 적용한다.

한 NPC는 답을 하나만 기다린다. 더 높은 우선순위로 `Request`를 부르면 이전 요청을 취소하고 대신한다. 유효한 이전 요청의 우선순위가 같거나 높으면 `null`을 돌려주므로 처음 받은 턴을 계속 사용한다. 답이 준비됐지만 아직 표시하지 않은 턴도 여기에 포함된다.

#### 대기 상한과 기한

| 생성자 인자 | 기본값 | 의미 |
| --- | ---: | --- |
| `capacity` | 16 | 표시 전인 요청과 보관 중인 예측을 합친 상한 |
| `lifetimeMilliseconds` | 30000 | 예측은 마지막 `Prefetch`부터, 요청은 접수부터 답이 준비될 때까지, 준비된 답은 그때부터 표시까지의 기한 |
| `timeoutMilliseconds` | 12000 | 생성 한 건의 제한 시간 |

상한에 이르면 새 항목보다 순위가 낮은 것 중 가장 낮은 하나를 취소하고 자리를 만든다. 그런 항목이 없으면 `Prefetch`는 `false`, `Request`는 `null`이다. `null`이면 그 대사를 건너뛰고 매 프레임 다시 요청하지 않는다.

기한은 게임 시간이 아닌 실제 시간이므로 일시 정지 중에도 흐른다. 답을 기다리다 기한이 지난 턴은 `Source`가 `Timeout`이 된다. 준비된 답의 기한이 지나면 `Source`가 `Model`이어도 표시할 수 없다. 이 기한은 `TryPresentSpeech`가 직접 확인하므로 그사이 `Pump`를 부르지 않았거나 `approve`가 오래 걸려도 지켜진다.

#### 표시, 취소와 불러오기

- 답이 준비돼도 표시 여부는 `TryPresentSpeech`가 결정한다. 요청할 때의 장면을 저장해 넘기지 말고 게임의 현재 장면을 전달한다. 기다리는 동안 바뀐 신뢰, 감정, 공개 기억은 생성을 시작할 때 반영하지만 바뀐 장면은 반영하지 않는다. 장면이 달라졌으면 토큰을 취소하고 새로 요청한다. `WhileWorking`으로 요청한 뒤 그 일이 끝나거나 취소되거나 멈췄다 이어지면, 생성을 시작하기 전이라도 다음 `Pump`, `Prefetch`, `Request`에서 이전 요청을 취소한다.
- 토큰을 취소하면 다음 `Pump`에서 요청을 정리한다. 취소되거나 밀려난 턴의 `Ready`는 취소 상태로 끝나므로 `await`하면 예외가 발생한다. 게임 루프에서는 위 예제처럼 `IsCompleted`를 확인하고 `TryPresentSpeech`에 맡긴다.
- 저장본을 불러오거나 세계를 닫기 전에 스케줄러를 해제하고 보관한 턴을 비운다. 예측과 대기 중인 요청은 저장되지 않는다. 해제한 스케줄러는 다시 쓸 수 없으므로 복원한 NPC와 `Conversation`에는 새로 만든다. 게임을 끝낼 때는 스케줄러, NPC, 모델 순으로 해제한다.
- 공개 함수는 `Prefetch`, `Request`, 생성 시작, 표시 때 호출될 수 있으므로 상태를 읽기만 한다. 함수 안에서 스케줄러를 다시 불러도 처리하지 않는다. 생성 시작 때 예외를 던지면 `Pump` 밖으로 전달되고 그 항목은 제거된다.

#### 직접 호출과 함께 쓸 때

`TryBeginSpeech`, `ReactionScene.TryBeginSpeech`, `ReplyAsync`의 동작은 그대로이며 스케줄러의 순서에 들어가지 않는다. 같은 `DialogueService`를 공유하면 생성은 겹치지 않지만, 스케줄러가 예측을 생성하는 동안에도 직접 호출은 기다리지 않고 `Busy`로 끝날 수 있다. 직접 호출이 먼저 시작했으면 스케줄러가 기다린다. 순서를 지켜야 하는 대사는 모두 `Request`로 보낸다. 같은 모델에 서비스를 여러 개 만들면 생성이 겹칠 수 있으므로 하나만 공유한다.

### 인물과 기억

- `NpcAgent.Persona`를 넣으면 행동을 정한 성격이 프롬프트에도 그대로 들어간다. 상대에 대한 감정이나 기억에 따른 태도는 120자까지 덧붙는다. [작성법](social.md#한-번-적은-성격으로-행동하고-말하게-할-때)을 참고한다.
- 두 사람의 내부 ID는 참여자 비교에 쓰인다. 모델에는 화면에 보이는 이름, 성격, 말투, 상황, 의도, 상대에 대한 신뢰 단계와 가장 강한 감정, 공개할 기억, 최근 대화가 전달된다. 이름은 32자, 성격 80자, 말투 40자, 상황 160자, 의도 80자, 감정 이름 32자, 공개 기억 120자까지다. 줄 구분자와 역할 구분자 `<|`, `|>`는 거부한다. 길이는 UTF-16 코드 단위다.
- `DescribeForSpeech`는 현재 상대가 행위자이고 NPC가 직접 겪은 유효한 사건만 다룬다. 소문·목격·학습용 기록과 해결·만료된 사건은 제외한다. 공개 함수가 반환한 설명 중 최근 발화와 겹치는 두 글자 묶음, 중요도, 최신 순으로 하나를 고른다. 공개 함수를 생략하거나 null을 돌려주면 사건 본문을 모델에 보내지 않는다. 함수는 시작과 표시 때 모두 호출할 수 있으므로 상태를 읽기만 한다.
- 게임이 이미 처리한 요청에는 `SpeechScene.RequestOutcome`에 실제 `plan.Decision.Command`를 넘길 수 있다. 이때만 모델 문법이 수락 또는 거절에 맞는 한국어 말머리를 제한한다. 나머지 표현과 이유는 모델이 생성한다. `Intent`는 행동의 목적을 전달하는 선택 필드다.

### 자기 동기로 말하기

욕구, 다른 NPC와의 약속, 진행 중인 일을 키트로 관리한다면 `SpeechScene.Motive`로 그 이유를 대화에 연결할 수 있다. 이 소스 빌드의 선택 기능이며 기존 `v1.0.0` 배포 파일에는 없다. 설정하지 않으면 프롬프트와 저장 버전은 그대로다. 단일 DLL의 JSON에는 쓰지 않는 `UsedMotives`도 `null`로 적힌다.

```csharp
var breakTime = scene with
{
    // 새 동기가 없으면 먼저 말을 걸지 않는다. 대답에는 영향이 없다.
    OnlyNewMotive = true,
    // 공개할 문장으로 바꾼다. null이면 숨긴다.
    Motive = cue => cue switch
    {
        { Kind: SpeechCueKind.Conflict, Id: "fetch-milk" } => "준이 우유를 가져온다고 해 놓고 그냥 가 버려서 서운하다",
        { Kind: SpeechCueKind.Goal, Id: "food" } => "점심을 아직 못 먹어서 배가 고프다",
        { Kind: SpeechCueKind.Work, Id: "wash", RequesterId: "owner" } => "사장님 부탁으로 컵을 씻고 있다",
        _ => null
    }
};
```

| 단서 | 언제 나오나 | `Id` |
| --- | --- | --- |
| `Conflict` | 듣는 상대가 맡고도 끝내지 않은 일을 이 NPC가 `ObserveDeed`로 알게 됐고 아직 회복되지 않았다 | 어긴 행동 |
| `Goal` | `CurrentGoal`이 있다 | 욕구 |
| `Work` | `WhileWorking`이고 일을 하고 있다. 부탁받아 하는 일이면 `RequesterId`도 있다 | 하는 행동 |

- 한 번에 동기 하나만 모델에 보낸다. 상대의 마지막 말과 겹치는 것, 아직 이 상대에게 말하지 않은 것, 위 표의 순서로 고른다.
- 표시한 말의 동기는 상대별로 `UsedMotives`에 남아 NPC와 함께 저장된다. 불러온 뒤에도 같은 동기를 먼저 꺼내지 않으며, 상대의 말에 관련 낱말이 있으면 다시 쓴다. “왜 그래?”처럼 겹치는 낱말이 없는 질문은 알아보지 못한다. [`Facts`](#이름만-주고-실제-판단을-말하게-할-때)를 쓰면 방금 말한 동기를 이어 간다. 약속이 다시 깨지거나 욕구가 새로 급해지면 새 동기다. 같은 틱 안에 허기가 가셨다가 다시 목표가 되어도 새 동기이고, 이전 허기로 만들던 말은 버린다.
- `Intent`, `Focus`, `RequestOutcome` 없이 먼저 말을 걸 때는 공개한 문장을 상대에게 직접 하는 말 한 문장으로 바꾸도록 모델에 요청한다. 누가 무엇을 했는지와 감정이 분명한 문장을 돌려준다.
- 동기를 모델에 전달했다고 해서 문장에 실제로 드러났다는 뜻은 아니다. 꼭 드러나야 하는 장면은 `TryPresentSpeech`의 `approve`에서 확인한다. 거절된 말의 동기는 쓴 것으로 남지 않는다.
- 생성하는 동안 약속이 회복되거나 목표나 일이 끝나면 그 말을 버린다. 그사이 새 동기가 생긴 것만으로는 버리지 않는다.
- 다른 사람과의 다툼은 단서로 나오지 않는다. 목표와 일은 누구에게 말할지 게임이 정하고, 내부 ID를 문장에 넣지 않는다. 문장은 120자까지다.
- 플레이어의 말은 욕구, 목표, 약속을 바꾸지 않는다. `UsedMotives`가 있는 저장본은 버전 3이며 `v1.0.0`에서는 열 수 없다.

공개해도 되는지가 바뀔 수 있다면 게임이 다음을 맡는다. 키트는 넘겨받은 장면으로만 판단한다.

- `TryPresentSpeech`에는 요청할 때의 장면이 아닌 지금의 장면을 넘긴다. 그 장면의 `Motive`가 없거나, 그 동기에 null이나 다른 문장을 돌려주면 말을 버리고 동기도 쓴 것으로 남기지 않는다. 같은 문장을 돌려주는 새 함수는 괜찮다.
- 예측을 등록했다면 공개 범위가 바뀐 프레임에, `Pump`를 부르기 전에 같은 NPC와 대화로 `Prefetch`를 다시 부른다. 말할 수 없는 장면이면 `false`이고 이전 예측을 거둔다. 대화마다 따로 불러야 하며, `Prefetch`를 그만 부르는 것만으로는 등록한 예측이 취소되지 않는다.
- 아직 생성을 시작하지 않은 `Request`는 요청할 때 넘긴 함수를 `Pump`가 다시 부른다. 함수가 그 순간의 게임 상태를 읽게 하거나, 공개를 거둘 때 토큰을 취소하고 `Pump`를 부른다.
- 이미 모델에 보낸 문장은 되돌릴 수 없다. 거두면 결과를 쓰지 않을 뿐이다. 모델에도 보이면 안 되는 내용은 처음부터 null로 숨긴다.

[Cafe](../samples/Ports/Cafe/Program.cs)의 `BackDoorTalk`, [Life](../samples/Ports/Life/Program.cs)의 `FenceTalk`, [RPG](../samples/Ports/Rpg/Program.cs)의 `UnderTheShields`가 전체 예제다. 공개를 거두는 경우는 Cafe의 `SecondThoughts`, [Rhythm](../samples/Ports/Rhythm/Program.cs)의 `StageWhisper`, RPG의 `EnemyEars`에 있다. 받은 동기를 그대로 되돌려 주는 모의 모델로 검사하므로 실제 모델의 문장 품질을 보여 주지는 않는다.

### 이름만 주고 실제 판단을 말하게 할 때

[부탁을 견준 결과](social.md#일정과-부탁을-스스로-견주게-할-때)를 말로 전할 때는 `SpeechScene.Facts`를 쓴다. 게임은 상황별 속마음이나 거절 문장 대신 이름표와 공개 범위만 준다. 이 소스 빌드의 선택 기능이며 설정하지 않으면 프롬프트, 표시 검사, 저장 형식이 그대로다.

```csharp
// nuri, agenda, storage, known, chat, profile은 게임에 있는 것이다.
SpeechLabel? Names(SpeechSubject s) => s switch
{
    { Kind: SpeechSubjectKind.Action, Id: "storage" } => new("창고", SpeechLabelForm.Place),  // “창고에 가다”
    { Kind: SpeechSubjectKind.Action, Id: "spa" } => new("온천", SpeechLabelForm.Place),
    { Kind: SpeechSubjectKind.Action, Id: "sweep" } => new("비질"),                           // “비질을 하다”
    { Kind: SpeechSubjectKind.Need, Id: "rest" } => new("휴식", because: "밤샘"),
    { Kind: SpeechSubjectKind.Emotion, Id: "anger" } => new("서운함"),
    { Kind: SpeechSubjectKind.Circumstance, Id: "flooded" } => new("침수"),                   // 평가 함수가 돌려준 이유
    _ => null                                                                                // 숨긴다
};

var request = new AgendaRequest(storage, "player");
nuri.TryAnswer(agenda, request, known, _ => true, out var decision);
var reply = new SpeechScene(profile, "player", "민호", "여관 마당에서 일하는 중이다")
{
    WhileWorking = true,
    Facts = new SpeechFacts(Names) { Answer = new SpeechAnswer(decision, agenda, request, known) }
};
var turn = nuri.TryBeginSpeech(chat, reply, service);   // 표시는 똑같이 TryPresentSpeech로 한다.
```

온천 일정 때문에 창고 일을 거절했다면 “온천 때문에 창고에는 못 가요.”는 표시할 수 있다. “창고 때문에 온천에는 못 가요.”, “온천 때문에 창고에 갈게요.”, 두 주장을 섞은 말은 버린다.

| 게임이 주는 것 | 키트가 정하는 것 |
| --- | --- |
| 행동·장소의 이름과 `Task`/`Place`, 욕구·감정·사정의 이름 | 무엇을 부탁받았고 어떤 답을 했으며 어느 일이 답을 갈랐는지 |
| 이 상대에게 공개할지. `RequesterId`가 있으면 다른 사람이 부탁했거나 주최한 일이다 | 조사, 수락·거절·미룸의 서술어, 이유와 부탁의 자리 |
| 지금의 장면과 `SpeechAnswer`. `Tuning`과 `Facts`를 썼다면 같은 값 | 표시할 때 다시 견주기, 달라졌거나 숨긴 사실의 폐기 |

- **`Answer`가 있는 말은 자유 생성이 아니다.** 키트가 실제 답으로 만들 수 있는 문장을 모두 만들고, 모델은 성격과 기분에 맞는 하나를 골라 생성한다. 목록은 `DialoguePrompt.Lines`에 있다. 다른 `IDialogueModel`을 연결했다면 이 목록만 생성하게 한다. 목록에 없는 말은 `Invalid`이며 대신할 대사를 넣지 않는다. 화면에 구분해 표시하려면 `SpeechTurn.Answer`가 null인지 본다.
- `Accept`는 부탁받은 일을 실제로 하고 있을 때만 말한다. `TryAnswer`가 true일 때 돌려준 `decision`이 그 일에 묶이므로, `WeighRequest`의 결과나 취소하고 다시 시작하기 전의 `decision`으로는 수락을 말하지 않는다. 이름이 같아도 대상, 일정, 하던 일이 다른 판단으로 바뀌면 만들던 말을 버린다. `Defer`는 “못 가니까 나중에 다시 말해 주세요”처럼 한 문장이며 그때 하겠다는 약속은 아니다. [PromiseBook](social.md#부탁을-약속으로-만들고-실제로-지키게-할-때)이 돌려준 `Speech`는 제안한 시각과 약속까지 말하고, 그 제안이나 약속이 남아 있을 때만 표시한다. `valid`가 거부한 `invalid`처럼 다시 견주어 확인할 수 없는 답은 턴이 생기지 않는다.
- 부탁한 일의 이름을 숨기면 턴이 생기지 않는다. 이유의 이름을 숨기면 이유 없이 답하고, 까닭을 물으면 말하기 어렵다고만 한다. `Situation`과 공개 기억은 게임이 쓴 그대로 모델에 가므로 숨긴 이유를 적지 않는다.
- 답을 전한 뒤 상대가 “왜?”라고 하면 `Answer`를 빼도 같은 대화에서 그 답의 이유를 이어 말한다. 그사이 답이 달라졌거나 말한 이유를 숨겼으면 턴을 만들지 않으므로 새 `decision`을 넘긴다. 이름표로 말한 동기도 같다. 끝났거나, 숨겼거나, 같은 틱에 새로 생긴 욕구로 바뀌었으면 “왜?”에 답하지 않는다. 질문에 다른 일의 이름이 있어도 방금 말한 동기를 지킨다. 알아보는 낱말은 “왜”, “왜요”, “왜죠”뿐이다. “무슨 일인데?”나 선택지 버튼에는 `AskedWhy = true`를 켠다. 다른 `Conversation`이나 상대에게는 이어지지 않고, `Conversation`의 저장본에도 남지 않는다. 불러온 뒤에는 다시 견준 `Answer`를 넘긴다. 이미 시작한 수락은 다시 견줄 수 없으므로 불러오기 전에 받은 `decision`이 없으면 말하지 않는다.
- 부탁이 아직 화제라면 `Answer`를 계속 넘긴다. `Answer`도 없고 “왜”도 아닌 말에는 자유롭게 답하므로 수락이나 거절을 잘못 말하는 것을 막지 못한다. `Answer`는 `Intent`, `Focus`, `RequestOutcome`과 함께 쓸 수 없다.
- `Answer`가 없으면 `Goal`, `Work`, `Conflict` 단서를 이름표로 “나는 밤샘 때문에 휴식이 필요하다” 같은 사실로 바꿔 [동기](#자기-동기로-말하기)로 쓴다. `Because`는 욕구와 하는 일에만 붙는다. 이 말은 자유 생성이므로 뜻까지 확인하지 않는다. 방금 말한 동기는 화제가 바뀌지 않는 한 이어 간다. `Motive`를 함께 주면 동기의 문장은 `Motive`를 따른다.
- 부탁받은 일이 아니라 “왜 나 말고 그 사람이야?”에 답하려면 `Answer` 대신 [`Partner`](social.md#부탁을-지나친-상대-대신-다른-사람을-찾게-할-때)를 준다. 방금 전한 답이나 동기가 있으면 그 이유가 먼저다. 확인되는 이유가 없으면 턴을 만들지 않으며, “왜”가 아닌 말에는 영향이 없다.
- 이름은 한글, 숫자, 공백으로 20자까지다. 고정된 틀에 끼우므로 “창고”, “컵 설거지”처럼 “~에 가다”나 “~을 하다”에 어울리는 명사를 쓴다. 이름 자체가 사실인지는 확인하지 않는다.

[ReasonScene](../samples/Conversation/ReasonScene.cs)은 플레이어와 다미의 부탁을 같은 코드로 처리하고 다미에게는 온천을 숨긴다. `dotnet run --project samples/Conversation -c Release -- 18083 --reasons --verify`로 실행한다. `--offline`을 붙이면 판단만 확인한다. 일곱 게임의 검사는 모의 모델을 쓰므로 실제 모델이 고른 말투의 품질은 보여 주지 않는다.

### 대화 순서와 저장

- 플레이어 입력은 한 줄 192자까지다. `Hear`는 플레이어가 실제로 한 말에만 호출한다. NPC 두 명에게 같은 `Conversation`을 전달하고 화자·상대·상황을 바꿔 다음 턴을 요청하면 직전 발화의 주인이 바뀐다. NPC끼리는 한 번씩 번갈아 최대 4턴 말한다. 플레이어의 새 입력은 자동 턴 수를 초기화한다. 같은 NPC가 자기 말에 답할 수 없다.
- 기본적으로 작업이 없는 상태에서 대화를 시작한다. 대화와 병행 가능한 일을 게임이 확인했다면 `SpeechScene.WhileWorking = true`로 설정한다. 실행 중인 그 작업만 허용하며 중단된 일이나 대기 중인 명령이 있으면 말하지 않는다. 응답이 오는 동안 새 발화, 대화 객체 교체, 공개 기억·신뢰·감정 종류·장면 변경, 행동 교체, 취소가 발생하면 이전 응답을 버린다. 같은 감정의 강도만 변하면 표시할 수 있다.
- 특정한 표현이 필요하면 `Focus = new SpeechFocus("곡", SpeechForm.Question)`처럼 지정한다. 질문, 부탁, 핵심어 언급에 한해 로컬 생성 상한을 40토큰으로 낮춘다. `RequestOutcome`을 지정한 턴에는 함께 쓸 수 없다. 세부 의미는 `TryPresentSpeech`의 `approve`에서 확인한다. 모델이 생성한 내용이나 승인 함수가 게임 명령을 대신하지 않는다.
- 대화 기록에는 실제 발화 최대 4개와 연속 자동 턴 수가 남는다. 두 참여자의 저장본과 `chat.Capture()`를 같은 슬롯에 함께 저장한다. 로드 시 `Conversation.Restore(npc.Id, "player", snapshot)`를 사용하고 이전 턴을 해제한다. `AgentSnapshot`에 대화 텍스트가 자동으로 들어가지는 않는다. 플레이어의 말도 저장되므로 삭제·보관 범위는 게임이 관리한다.
- 생성 대화는 표시 시 `LastSpokeAt`을 갱신한다. 모델이 참고한 기억을 실제로 말했다고 단정할 수 없으므로 검수형 주제의 `MentionedAt`은 자동으로 바꾸지 않는다. 검수형과 함께 쓸 때는 `cooldownTicks`로 연달아 말하는 것을 막고, 확실히 언급한 사건만 게임이 `TryMarkMentioned`로 지정한다.

## 성능과 한계

서버는 한 번에 하나씩 생성한다. `TryBeginSpeech`를 직접 호출하는 경로에는 대기열과 생성 결과 캐시가 없다. 대기 순서와 미리 생성이 필요하면 [`SpeechScheduler`](#여러-대사의-순서와-미리-생성)를 사용한다. 직접 호출에서 서버가 없거나 바쁘거나 기본 12초 이내에 유효한 문장이 오지 않으면 그 턴은 말없이 끝난다. 게임은 전경 대화를 우선하고, 각 프레임마다 같은 요청을 다시 만들지 않는다. 자동 발화는 한 문장, 사용자 응답은 보통 한두 문장이다. 로컬 어댑터는 최대 64토큰, 출력은 96자까지 허용한다. 입력 길이 상한과 서버의 2,048토큰 문맥 한도는 별개다. 긴 입력은 게임에서 요약한다.

한국어 평문·역할·반복 검사로 의미의 정확성까지 증명할 수 없다. 게임이 제공하지 않은 사실을 말하거나 역할을 혼동할 수 있다. 보상, 아이템 이동, 실제 요청 수락은 게임 상태로 결정한다. 반드시 정확해야 하는 장면에는 [검수한 표현](dialogue.md)을 사용할 수 있다. 다른 모델은 `IDialogueModel.GenerateAsync`에서 `DialoguePrompt.Messages`, `Lines`, `RequestAccepted`, `IsAutomatic`을 읽어 연결한다.

기본 생성 예제는 [Kakao Kanana 1.5 2.1B Instruct 2505](https://huggingface.co/kakaocorp/kanana-1.5-2.1b-instruct-2505)와 [horongbul의 Q4_K_M GGUF](https://huggingface.co/horongbul/kanana-1.5-2.1b-instruct-2505-GGUF), [llama.cpp b13368](https://github.com/ggml-org/llama.cpp/releases/tag/b13368)을 사용한다. 모델과 서버는 NuGet과 Unity 패키지에 포함하지 않는다. 설치 스크립트는 버전과 SHA-256을 고정하고 [모델 라이선스](https://huggingface.co/kakaocorp/kanana-1.5-2.1b-instruct-2505/blob/7df4bc35ccd610e451809d7106e1c3cf82bfd44c/LICENSE)도 로컬에 둔다. 게임에 함께 배포할 때는 서버·모델·변환본 각각의 배포 조건을 확인한다.
