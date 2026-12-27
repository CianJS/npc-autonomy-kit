# NPC가 대사를 직접 만드는 대화

주인공이 자유롭게 말하면 NPC가 한국어로 답한다. NPC가 먼저 옆 동료에게 일을 부탁하고, 상대가 대답하는 흐름도 같은 API를 사용한다. 개발자는 인물의 성격·말투와 게임에서 실제로 일어난 일을 제공한다. 대사나 답변 후보를 일일이 쓸 필요가 없다.

## 로컬 실행

Windows x64, PowerShell 7과 .NET 11 SDK로 저장소 루트에서 실행한다. 첫 설치에는 네트워크가 필요하다. 모델 설치 후 대화 내용은 같은 PC의 127.0.0.1로 전송한다. 서버는 추론 슬롯 하나를 사용하며 데모를 닫으면 함께 종료된다.

```powershell
./tools/Install-LocalModel.ps1 -Conversation
./tools/Demo-Conversation.ps1 -Threads 2 -Genre Inn
```

기본값은 [GPU 우선 자동 실행](gpu.md)이다. `-Threads`는 GPU 사용 중에도 CPU 쪽 작업 스레드 수를 지정한다. GPU가 반드시 필요하면 `-GpuLayers all`, 일부만 올리려면 `-GpuLayers 8`, CPU만 쓰려면 `-GpuLayers 0`을 붙인다. GPU를 켜도 행동 결정·저장·표시 검사는 기존 경로를 유지한다.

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
- `-Verify`는 8가지 상황, 저장 후 후속 질문, 두 NPC의 대화, 조건별 비교와 결정 표현을 [실제 출력으로 확인](../samples/Conversation/ConversationChecks.cs)한다. [실측과 한계](verification-speech.md)를 함께 본다.

### 한 문장으로 답하기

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

답이 짧아지면 필요한 맥락이 빠질 수 있다. 실제 모델로 데모를 검사했을 때 기본 답변과 한 문장 답변 모두 23개 중 23개가 핵심어 검사를 통과했다. 그래도 한 문장을 켠 RPG 장면의 답은 “아니, 이번엔 같이 가자.”였고 왜 함께 가려는지는 말하지 않았다. 핵심어 검사는 이런 누락을 잡지 못하며 대사 품질을 보장하지 않는다. 이유나 사연이 중요한 장면에는 한두 문장으로 답하는 기본 생성자 `new LlamaCppModel(18083)`을 사용한다.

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

### 첫 대화 준비

Unity Mono처럼 첫 실행 때 코드를 컴파일하는 환경에서는 첫 대화에 초기화 비용이 몰릴 수 있다. 필요하면 게임플레이 전 로딩 단계의 비동기 메서드에서 한 번 준비한다. 이 소스 빌드의 선택 기능이며 기존 `v1.0.0` 배포 파일에는 없다.

```csharp
// 로딩 중 한 번만 호출한다. Update나 NPC마다 호출하지 않는다.
await NpcAgent.WarmUpSpeechAsync();
```

임시 NPC와 짧은 고정 응답으로 요청부터 표시까지 거친 뒤 결과를 버린다. 플레이어 데이터, 네트워크, 실제 모델은 사용하지 않으며 이후의 대답도 바꾸지 않는다. HTTP와 JSON 처리, 모델 서버는 미리 준비하지 않는다. `await`에 도달하기 전의 초기화는 호출한 스레드에서 동기로 실행되므로 로딩 화면에서 비용을 치른다. 준비를 끝내지 못하면 `InvalidOperationException`이 발생한다.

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
- 표시한 말의 동기는 상대별로 `UsedMotives`에 남아 NPC와 함께 저장된다. 불러온 뒤에도 같은 동기를 먼저 꺼내지 않으며, 상대의 말에 관련 낱말이 있으면 다시 쓴다. “왜 그래?”처럼 겹치는 낱말이 없는 질문은 알아보지 못한다. 약속이 다시 깨지거나 욕구가 새로 급해지면 새 동기다. 같은 틱 안에 허기가 가셨다가 다시 목표가 되어도 새 동기이고, 이전 허기로 만들던 말은 버린다.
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

### 대화 순서와 저장

- 플레이어 입력은 한 줄 192자까지다. `Hear`는 플레이어가 실제로 한 말에만 호출한다. NPC 두 명에게 같은 `Conversation`을 전달하고 화자·상대·상황을 바꿔 다음 턴을 요청하면 직전 발화의 주인이 바뀐다. NPC끼리는 한 번씩 번갈아 최대 4턴 말한다. 플레이어의 새 입력은 자동 턴 수를 초기화한다. 같은 NPC가 자기 말에 답할 수 없다.
- 기본적으로 작업이 없는 상태에서 대화를 시작한다. 대화와 병행 가능한 일을 게임이 확인했다면 `SpeechScene.WhileWorking = true`로 설정한다. 실행 중인 그 작업만 허용하며 중단된 일이나 대기 중인 명령이 있으면 말하지 않는다. 응답이 오는 동안 새 발화, 대화 객체 교체, 공개 기억·신뢰·감정 종류·장면 변경, 행동 교체, 취소가 발생하면 이전 응답을 버린다. 같은 감정의 강도만 변하면 표시할 수 있다.
- 특정한 표현이 필요하면 `Focus = new SpeechFocus("곡", SpeechForm.Question)`처럼 지정한다. 질문, 부탁, 핵심어 언급에 한해 로컬 생성 상한을 40토큰으로 낮춘다. `RequestOutcome`을 지정한 턴에는 함께 쓸 수 없다. 세부 의미는 `TryPresentSpeech`의 `approve`에서 확인한다. 모델이 생성한 내용이나 승인 함수가 게임 명령을 대신하지 않는다.
- 대화 기록에는 실제 발화 최대 4개와 연속 자동 턴 수가 남는다. 두 참여자의 저장본과 `chat.Capture()`를 같은 슬롯에 함께 저장한다. 로드 시 `Conversation.Restore(npc.Id, "player", snapshot)`를 사용하고 이전 턴을 해제한다. `AgentSnapshot`에 대화 텍스트가 자동으로 들어가지는 않는다. 플레이어의 말도 저장되므로 삭제·보관 범위는 게임이 관리한다.
- 생성 대화는 표시 시 `LastSpokeAt`을 갱신한다. 모델이 참고한 기억을 실제로 말했다고 단정할 수 없으므로 검수형 주제의 `MentionedAt`은 자동으로 바꾸지 않는다. 검수형과 함께 쓸 때는 `cooldownTicks`로 연달아 말하는 것을 막고, 확실히 언급한 사건만 게임이 `TryMarkMentioned`로 지정한다.

## 성능과 한계

서버는 한 번에 하나씩 생성한다. `TryBeginSpeech`를 직접 호출하는 경로에는 대기열과 생성 결과 캐시가 없다. 대기 순서와 미리 생성이 필요하면 [`SpeechScheduler`](#여러-대사의-순서와-미리-생성)를 사용한다. 직접 호출에서 서버가 없거나 바쁘거나 기본 12초 이내에 유효한 문장이 오지 않으면 그 턴은 말없이 끝난다. 게임은 전경 대화를 우선하고, 각 프레임마다 같은 요청을 다시 만들지 않는다. 자동 발화는 한 문장, 사용자 응답은 보통 한두 문장이다. 로컬 어댑터는 최대 64토큰, 출력은 96자까지 허용한다. 입력 길이 상한과 서버의 2,048토큰 문맥 한도는 별개다. 긴 입력은 게임에서 요약한다.

한국어 평문·역할·반복 검사로 의미의 정확성까지 증명할 수 없다. 게임이 제공하지 않은 사실을 말하거나 역할을 혼동할 수 있다. 보상, 아이템 이동, 실제 요청 수락은 게임 상태로 결정한다. 반드시 정확해야 하는 장면에는 [검수한 표현](dialogue.md)을 사용할 수 있다. 다른 모델은 `IDialogueModel.GenerateAsync`에서 `DialoguePrompt.Messages`, `RequestAccepted`, `IsAutomatic`을 읽어 연결한다.

기본 생성 예제는 [Kakao Kanana 1.5 2.1B Instruct 2505](https://huggingface.co/kakaocorp/kanana-1.5-2.1b-instruct-2505)와 [horongbul의 Q4_K_M GGUF](https://huggingface.co/horongbul/kanana-1.5-2.1b-instruct-2505-GGUF), [llama.cpp b13368](https://github.com/ggml-org/llama.cpp/releases/tag/b13368)을 사용한다. 모델과 서버는 NuGet과 Unity 패키지에 포함하지 않는다. 설치 스크립트는 버전과 SHA-256을 고정하고 [모델 라이선스](https://huggingface.co/kakaocorp/kanana-1.5-2.1b-instruct-2505/blob/7df4bc35ccd610e451809d7106e1c3cf82bfd44c/LICENSE)도 로컬에 둔다. 게임에 함께 배포할 때는 서버·모델·변환본 각각의 배포 조건을 확인한다.
