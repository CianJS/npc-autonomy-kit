# NPC Autonomy Kit를 새 게임에 연결하기

각 게임은 인물 ID, 관찰할 사실, 행동 후보, 성공 조건을 정의한다. 키트는 후보의 허용 여부와 점수를 비교하고 선택한 일의 실행 상태를 관리한다. 한 세계의 시간과 상태 변경은 게임 스레드 하나에서 처리한다.

함께할 일정은 `SharedAgenda`, 같은 사건을 본 인물들의 반응은 `ReactionScene`, 화면 밖의 다음 판단 시각은 `WakeSchedule`로 관리할 수 있다. [1.0 소스 빌드의 연동 예제](social.md)에서 저장 범위와 호출 순서를 설명한다.

## 1. 설치

[1.0.0 릴리스](https://github.com/CianJS/npc-autonomy-kit/releases/tag/v1.0.0)에는 빌드된 DLL과 패키지가 있다. 배포용 ZIP을 받았다면 [압축 해제 후 설치 방법](install.md)을 따른다. 아래의 파일 경로는 소스에서 빌드할 때 적용된다.

직접 빌드하려면 저장소 루트에서 .NET 11 SDK로 아래 두 명령을 실행한다.

```sh
dotnet restore --locked-mode
dotnet pack src/Npc.Autonomy -c Release --no-restore -warnaserror
```

| 대상 | 가져갈 것 | 확인할 것 |
| --- | --- | --- |
| Unity | `artifacts/com.cianjs.npc-autonomy/`를 게임의 `Packages/` 아래에 같은 이름으로 복사 | `overrideReferences`가 켜진 asmdef는 `precompiledReferences`에 `Npc.Autonomy.dll`을 추가한다. 공개 타입을 직접 쓰는 검사 어셈블리도 포함한다. |
| Godot .NET | 위 폴더의 DLL을 게임의 `lib/`에 복사 | 아래 참조를 게임의 C# 프로젝트에 넣는다. GDScript 전용 빌드는 검증 범위 밖이다. |
| .NET | `artifacts/packages/CianJS.Npc.Autonomy.1.0.0.nupkg`를 로컬 패키지 원본에 두거나 같은 단일 DLL을 참조 | [Sports.csproj](../samples/Ports/Sports/Sports.csproj)처럼 패키지 버전을 지정한다. |
| 기존 .NET 모듈 소비자 | 빌드 후 `src/Npc.Autonomy/bin/Release/net10.0/`의 DLL 6개를 함께 복사하거나 프로젝트를 참조 | `Npc.Persistence`가 필요한 기존 게임은 해당 모듈도 유지한다. |

```xml
<ItemGroup>
  <Reference Include="Npc.Autonomy" HintPath="lib/Npc.Autonomy.dll" Private="true" />
</ItemGroup>
```

로컬 NuGet을 쓰는 새 프로젝트의 예다. 아래 원본만 지정하면 해당 SDK의 빌드용 참조 파일도 설치돼 있어야 한다.

```sh
dotnet add package CianJS.Npc.Autonomy --version 1.0.0 --source "/path/to/npc-autonomy-kit/artifacts/packages"
```

단일 DLL에는 판단·기억·감정·관계·실행 모듈과 통합 API가 함께 들어 있다. 개별 모듈 DLL이나 같은 타입의 소스 복제본을 동시에 포함하면 이름이 겹친다. Unity 패키지와 NuGet 패키지에 담긴 DLL은 같다. 엔진의 직렬화 방식은 게임이 정한다.

장기 기억과 검수된 대화는 위 구성만으로도 동작한다. 한국어 문장을 새로 만들 때는 [생성 대화 연결 가이드](conversation.md), 검수된 표현을 고를 때는 [선택형 대화](dialogue.md)를 따른다.

## 2. 역할과 시간을 정하기

[첫 실행 예제](../src/Npc.Autonomy/README.md)는 한 건을 즉시 처리한다. 이동이나 애니메이션이 필요하면 다음 순서로 진행한다.

1. 한 세계에 `WorkBoard` 하나를 만든다. 인물별로 다른 `NpcAgent`를 만들고 같은 보드를 전달한다. 직업과 성격은 게임의 인물 데이터에서 가져온다. 생성 시의 `preferences`는 복사되며 NPC 사이에 공유되지 않는다.
2. `AdvanceTo(tick)`에 게임의 절대 시각을 준다. 한 틱의 길이는 게임이 정한다. 같은 틱은 그대로 유지하고 시간을 되돌릴 때는 게임과 NPC를 함께 복원한다.
3. 관찰한 사건만 `Observe`에 넣는다. `Experience.Id`는 해당 인물에게 전달하는 양의 증가 순번이다. `Learn`도 같은 순번 체계를 쓴다. 이미 반영한 순번은 기억이 사라진 뒤에도 무시한다.
4. `Opportunity`의 ID는 한 번의 판단에서 유일해야 한다. `TargetId`에는 특정 방문·주문·공의 소유권처럼 재생성 시 구별되는 키를 준다. 대상이 없는 행동에는 `null`을 준다. 평가 함수와 검증 함수는 읽기만 한다.
5. `Decide(choices, facts, request, requester)`로 행동을 고른다. 선택된 행동이 없을 수 있다. `TryStart(plan, valid)`가 실패하면 세계를 다시 읽고 판단한다. 그 사이 다른 인물이 맡았을 수 있다.
6. 게임이 이동시킨다. 승인 대기에는 `TryApprove`, 일시정지에는 `TryPause`와 `TryResume`, 경로 실패에는 `TryFail`과 `TryRetry`를 쓴다. 대상이 계속 점유되면 기본 재시도는 기다린다. 기한이 없는 일은 게임이 포기할 시점을 정한다. 재시도할 때 다른 주체가 맡았다면 바로 대안을 고르려는 게임은 `TryRetry(token, valid, cancelIfReserved: true)`를 쓴다. 이때 준비된 재시도만 취소되고 점유자의 예약은 유지된다.
7. 시작·승인·재개·재시도 직후 새 토큰을 캡처해 그 동작의 완료 콜백에 그대로 넘긴다. 늦게 온 콜백에서 현재 토큰을 다시 읽으면 다른 동작을 완료시킬 수 있다. `TryComplete(token, valid)`가 성공한 한 번만 게임이 세계를 바꾼다. `Remaining`이 0이어도 완료 호출이 없으면 효과가 없다. 대본이 주도권을 가져갈 때는 `Stop`, 인물을 제거할 때는 `Dispose`한다. 해제 후 늦은 `Try*` 호출은 실패하고 상태 변경과 저장은 예외로 거부한다.

게임의 이벤트 순번과 실제 보상 기록은 같은 저장 단위에 넣는다. 외부 결제나 서로 다른 서버 사이의 원자성은 이 라이브러리가 제공하지 않는다.

### 명령 없이 일하고 복귀하기

자율행동을 맡길 때는 위 5번 대신 `Pursue`를 쓴다. 결정에 영향을 주는 사건이 생기거나 작업이 끝난 뒤 게임이 호출한다. 한 번에 여러 후보를 넘기고 게임이 완료를 확인한다. 아래는 입구와 선반을 함께 관리하는 예다.

```csharp
using Npc.Autonomy;
using Npc.Decision;
using Npc.Execution;

using var npc = new NpcAgent("host", board: new WorkBoard());
bool visitor = false, dirty = true;
var jobs = new[] {
    new Opportunity("clean", "shelf:4", new Goal("tidy", 0),
        _ => dirty ? Evaluation.Allow(40, "dust") : Evaluation.Block("done"), new ActionPolicy(3)),
    new Opportunity("meet", "arrival:7", new Goal("welcome", 10),
        _ => visitor ? Evaluation.Allow(75, "waiting") : Evaluation.Block("away"), new ActionPolicy(1))
};
bool Exists(Activity a) => a.TargetId == "shelf:4" ? dirty : a.TargetId == "arrival:7" && visitor;
npc.Pursue(jobs, Exists);                 // 청소를 시작한다.
npc.AdvanceTo(1);
visitor = true;
var step = npc.Pursue(jobs, Exists);      // Interrupted, 청소 2틱이 남는다.
var greet = npc.CurrentToken;
npc.AdvanceTo(2);
if (npc.TryComplete(greet, Exists)) visitor = false;
npc.Pursue(jobs, Exists);                 // Resumed, 새 토큰으로 이어간다.
var clean = npc.CurrentToken;
npc.AdvanceTo(4);
if (npc.TryComplete(clean, Exists)) dirty = false;
```

| `Step` | 게임에서 할 일 |
| --- | --- |
| `Started`, `Interrupted`, `Resumed` | 새 토큰과 `Execution.Current`를 읽는다. 승인 대기면 게임이 실제 동의를 받아야 한다. |
| `Kept` | 진행 중인 움직임과 토큰을 그대로 둔다. |
| `Busy` | 플레이어 명령, 승인·재시도 또는 게임이 관리하는 작업을 먼저 처리한다. |
| `Idle` | 가능한 일이 없다. 다음 상황 변화 때 후보를 다시 준다. |

새 후보가 진행 중인 일보다 `margin`점 이상 높을 때만 일을 바꾼다. 기본은 20점이고 양수로 조정할 수 있다. 중단한 작업은 하나만 유지한다. 중단 중에는 예약을 양보하고 복귀 전에 후보의 허용 여부와 예약을 확인한다. `Plan`은 판단 근거다. 작은 점수 차이로 1등과 실제 수행 중인 일이 다를 수 있으므로 화면에는 `Execution.Current`를 쓰고 같은 계획을 다시 시작하지 않는다.

후보에서 항목을 빼는 것만으로는 게임이 직접 시작한 일과 사라진 일을 구별할 수 없다. 없어진 대상은 `valid`가 현재·중단 작업에도 `false`를 반환하게 한다. 유효한 외부 작업, 대기 중인 명령은 그대로 둔다. 대본이 모든 작업을 중단해야 할 때는 `Stop`을 호출한다. 저장 후 처리하지 않은 요청은 게임이 다시 `Decide`로 평가한다.

### 동료에게 일을 부탁하기

두 NPC는 같은 세계의 `WorkBoard`를 쓴다. 부탁도 하나의 후보로 넣는다. 아래 코드에서 `host`와 `peer`는 각각 부탁하는 NPC와 답하는 NPC다. 실제 주문과 동료의 ID를 혼동하지 않도록 대상마다 고유한 키를 준다.

```csharp
using Npc.Autonomy;
using Npc.Decision;
using Npc.Execution;

var board = new WorkBoard();
using var host = new NpcAgent("host", board: board);
using var peer = new NpcAgent("peer", board: board);
var tray = new Opportunity("deliver", "order:12", new Goal("service", 5),
    _ => Evaluation.Allow(40, "ready"), new ActionPolicy(Duration: 2));
var ask = new Opportunity("ask", peer.Id, new Goal("split", 10),
    _ => Evaluation.Allow(70, "queue"), new ActionPolicy(Duration: 1, Cooldown: 3));
var choices = new[] { tray, ask };
host.Pursue(choices, _ => true);
var token = host.CurrentToken;
host.AdvanceTo(1);
peer.AdvanceTo(1);
var answer = host.Ask(token, ask.Id, peer, new[] { tray }, tray.Id, tray.TargetId, _ => true);
host.Pursue(choices, _ => true); // 같은 주문을 둘이 맡지 않는다.
```

실제 게임에서는 `valid`가 요청 행동과 동료의 후보 각각에 대해 거리·대상·업무 가능 여부를 확인한다. 요청을 시작할 때의 주문 키를 게임 상태와 함께 보관하고, 전달할 때 바뀐 키로 대체하지 않는다. 대상 없는 업무는 명시적으로 `null`을 준다. 응답자의 후보 목록에 대안도 넣을 수 있다.

| 응답 | 다음 조치 |
| --- | --- |
| `Accepted` | 상대의 `Execution.Current`가 생겼다. 승인 대기라면 `TryApprove`를 거친다. 업무 효과는 상대가 `TryComplete`에 성공할 때만 한 번 적용한다. |
| `Busy`, `Refused`, `Unavailable` | 요청은 전달됐고 상대가 이 업무를 시작하지 않았다. 거절 여부는 응답으로 구별한다. 발신자는 다음 `Pursue`에서 대안을 찾는다. 상대에게도 원하는 시점에 `Pursue`를 호출한다. |
| `Gone`, `Moved` | 상대가 떠났거나 원래 대상이 사라져 부탁을 취소했다. 새로운 상황에서 다시 판단한다. |
| `Rejected` | 이전 토큰, 다른 상대, 잘못된 보드, 아직 준비되지 않은 요청 등이다. 전달된 것으로 기록하지 않는다. |

`Delivered`는 요청 행동 자체가 끝났다는 뜻이다. 부탁을 받은 사실과 실제로 일을 나눈 결과는 구별한다. [여관 예제](../samples/Inn/SharedShift.cs)는 서빙이 완료된 뒤에만 이 동료와의 분담 결과를 학습한다. 부탁과 정리는 보조 행동이므로 서로 한 번씩 처리하는 동안 다시 선택되지 않도록 재사용 간격을 둔다. 실제로 치운 그릇은 게임에서 `bowlsDirty: false`로 전달한다.

사건을 누구에게 알릴지는 게임이 정한다. 직접 겪은 NPC에게 `PerceptionType.Direct`, 현장에 있던 NPC에게 `Witness`, 전해 들은 NPC에게 `Hearsay`로 전달하고 나머지에게는 전달하지 않는다. 화해했다면 같은 주체·대상의 새 사건을 `Observe(..., resolves: 원인순번)`로 넣는다. 원인은 일지에 근거로 남아도 미해결 사건을 찾는 `Journal.Recall`에서 빠진다. 수신자의 기존 신뢰와 감정을 얼마나 회복할지도 게임이 정한다.

## 3. 왜 그 행동을 골랐는지 읽기

`Goal`의 유효 구간은 `StartsAt <= tick < Until`이다. 기한이 없으면 종료 시각을 생략한다. 한 번에 여러 틱이 지나도 승인 대기, 실행, 재시도, 일시정지 중인 일을 기한에 취소한다. 쿨다운도 그 시점부터 센다. 대상의 소멸이나 우선순위 변경은 게임이 `valid`, `Invalidate`, `TryCancel`로 알린다.

```text
총점 = 규칙 점수 + 목표 우선순위 + 개인 선호 + 경험 보정
```

- `Allow`인 후보만 점수 비교에 들어간다. `Block`은 물리적 불가, `Refuse`는 거절이다. 허용된 명령이 먼저이고 나머지는 최고점, 동점이면 ID의 Ordinal 순이다. 대안이 있을 때 `Decision.Reason`은 요청 결과이고 `Selected`는 실제 대안이다.
- 개인 선호는 `PreferenceKey` 또는 기본값인 목표 ID로 찾는다. 기본 점수는 0이다. 명령 수락 여부를 성향과 신뢰에 연결하는 기준은 [RPG 예제](../samples/Ports/Rpg/Program.cs)에서 정한다.
- 실제 결과 뒤 `Learn(eventId, key, adjustment, lifetime)`을 호출한다. 보정은 0을 제외한 −100~100이다. 같은 인물의 같은 `ExperienceKey`에만 적용한다. 사건별 절댓값을 남은 수명 비율로 줄이고 소수점을 버린 뒤 부호를 적용해 합산한다. 합계는 −100~100으로 제한한다.
- `npc.feedback.positive`와 `npc.feedback.negative`는 학습 전용 이름이다. `Observe`에서 쓰면 예외가 발생한다. 판단 시 일반 기억 여덟 건을 고르기 전에 학습 기록을 제외한다. 직접 겪은 일과 목격을 구분하는 조건은 `Journal.Recall`의 `perception`으로 확인한다.
- `Plan.Decision.Trace`에서 제외 사유와 총점을, `Plan.Scores[후보.Id]`에서 허용된 후보별 원점수와 보정, 근거 순번을 읽는다. `Pursuit.Plan`과 `Execution.Current`는 없을 수 있다. 실행할 동작은 `ActionId`로 식별한다. `TargetId`는 선택적인 대상 키이므로 동작 이름을 추출하는 데 쓰지 않는다. `Execution.Last`에는 가장 최근 종료 결과가 남는다. 전체 이력이 필요하면 게임이 종료마다 기록한다.
- 보드는 먼저 시작한 주체에게 대상을 맡긴다. 평가와 시작 사이의 경쟁은 시작 시 재확인한다. 일시정지·재시도 대기·종료 시 양보하고, 재개 시 다시 예약한다. 플레이어는 `board.TryReserve(target, owner)`가 반환한 예약을 작업이 끝나면 해제한다. 플레이어에게 즉시 넘기려면 기존 작업을 먼저 중단한다.

### 오래 기억할 사건

일지는 기본 64칸이며 판단 입력은 해결되지 않은 일반 사건 중 고정된 사건을 먼저, 그 안에서는 강도와 최근 순으로 최대 여덟 건을 고른다. 정확한 누적 횟수나 장기 회상이 필요하면 게임이 정한 키로 `Observe` 대신 `Remember`를 호출한다.

```csharp
using var npc = new Npc.Autonomy.NpcAgent("gardener");
var gift = new Npc.Memory.Experience(1, npc.Tick, "neighbor", "wildflower", 40, TargetId: npc.Id);
npc.Remember("neighbor:flowers", gift, trustDelta: 5);
var memory = npc.Recollections["neighbor:flowers"];
// 게임이 실제로 이야기를 보여 준 뒤에만 표시한다.
npc.TryMarkMentioned("neighbor:flowers", memory.Latest.Id);
```

키 하나에 횟수와 마지막 사례, 마지막 사례를 언급한 시각을 남긴다. 같은 순번은 다시 세지 않는다. 이야기할 거리가 새로 생기면 언급 시각도 초기화한다. 키마다 행위자, 사건 종류, 대상, 관찰 방식이 같아야 한다. 만료되는 사건은 `Observe`로만 기록한다. 영구 기록은 일지의 만료·해결과 독립적이며, `Forget(key)`는 해당 장기 기록만 지운다. 매 틱마다 새로운 키를 만들지 말고 등장인물과 사건 종류 등 게임에서 관리할 수 있는 범위로 한정한다. 실제 퀘스트 완료와 보상 원장은 게임에서 유지한다.

## 4. 저장·불러오기와 버전 변경

생성 대화는 대화 상대별로 `Conversation.Capture()`를 호출해 두 NPC 또는 NPC와 플레이어의 저장본과 함께 보관한다. 같은 게임·슬롯의 두 참여자 ID를 원래 순서로 확인해 `Conversation.Restore(first, second, snapshot)`로 읽는다. 선택형 대화의 언급 표시와 생성 대화의 발화 기록은 서로 다르다. [저장 절차](conversation.md)에 범위와 전환 시 주의사항이 있다.

장기 기억의 선택 필드 `Recollection.ResolvedBy`는 이미 해결된 원인을 오래된 일지에서 밀려난 뒤에도 다시 꺼내지 않도록 한다. 이 필드가 없는 기존 저장에서는 남아 있는 일지의 근거로 복원한다. 일지에서도 사라진 과거의 해결 여부는 추정하지 않는다.

`Capture(gameId)` 결과와 게임의 세계 상태를 같은 시점에 직렬화한다. 진행 시간, 개인 선호, 관찰 기록, 감정, 관계, 중단한 일, 재시도, 남은 쿨다운이 들어간다. 계획의 평가 함수와 실행 토큰, 보드의 예약 객체는 저장하지 않는다. [두 JSON 직렬화기 예제](../verification/PortSave.cs)를 참고한다.

복원할 때 새 보드에 모든 NPC를 `NpcAgent.Restore(gameId, npcId, snapshot, board)`로 먼저 복원한다. 실행 중인 예약이 충돌하거나 게임·인물·시각·스키마가 맞지 않으면 해당 복원을 중단한다. 전부 성공한 뒤 세계를 교체한다. 이전 콜백은 거부되므로 진행 중인 동작에는 새 토큰을 연결한다. 플레이어의 예약도 게임에서 복원한다. 영속화된 미처리 요청은 최신 세계에서 다시 판단한다.

저장 시 `Journal.History`, `Trust.Links`, `Emotions.Active`, `Execution.Cooldowns`는 비었더라도 배열 또는 사전으로 기록한다. `Journal.Capacity`와 `Trust.Initial`도 항상 쓴다. 기본 신뢰도가 0일 수 있으므로 기본값을 생략하는 JSON 설정은 쓰지 않는다. 필수 값이 빠지거나 `null`이면 역직렬화 또는 복원 중에 거부한다. System.Text.Json과 단일 DLL의 Newtonsoft.Json에서 거부 시점과 예외 형식은 다를 수 있다. 예외가 나면 기존 저장을 유지한다.

일지, 해결 근거, 장기 기억에 같은 순번이 있으면 같은 사건이어야 한다. 신뢰와 감정의 근거가 남아 있다면 주체도 일치해야 한다. 정상적으로 만료된 근거를 되살릴 필요는 없다. 수락한 고정 대상 명령은 실행 중에도 중단 중에도 그 대상을 유지한다. 거절 뒤 택한 대안은 다른 대상을 가질 수 있다. 낮은 수준의 `ActionRunner`로 자기 자신에게 하는 작업을 지시할 때는 지시 시점부터 본인을 지정한다. [카페의 이전 저장 변환](../samples/Cafe/Worker.cs)은 그 게임의 옛 주문 기록에만 적용된다.

1.0은 0.5.0과 같은 `AgentSnapshot` 스키마 2로 저장한다. 비어 있어도 `Preferences`와 `Recollections`는 빈 사전으로 기록한다. `LastSpokeAt`은 마지막 언급 시각이며 처음에는 null이다. 대사를 만들던 요청과 캐시는 저장하지 않는다. 0.4.0의 스키마 1은 기존 데이터를 유지하고 장기 기록은 빈 상태로 불러온다. 다시 저장하면 0.4.0에서 열 수 없으므로 원본을 보관한다. 기존 0.3의 `Checkpoint<T>` 저장에는 그 API를 유지한다. 게임이 가진 기존 도메인 데이터를 통합 스냅샷으로 자동 변환하지 않는다.

단일 DLL에서 `new MemoryJournal()`의 실제 용량은 64이고 `new TrustMap()`의 기본 신뢰도는 50이다. 1.0.0의 생성자 메타데이터에는 두 선택 인수의 생략 표식으로 `int.MinValue`가 보인다. 에디터 등에서 리플렉션으로 기본 설정을 채우는 경우 인스턴스의 `Capacity`와 `Initial`을 사용한다. 생략 표식을 저장하지 않는다. Unity에서 Newtonsoft.Json이 잘못된 용량을 가진 저장을 읽을 때 생성자 예외가 `TargetInvocationException`으로 감싸질 수 있다.

## 5. 이식 결과를 직접 확인하기

[검증 기록](verification-1.0.md)에 실행 명령과 수치가 있다. 각 예제의 `Main`은 게임을 실행한다. `Duties`는 [공통 이식 검사](../verification/PortScenarios.cs)를 위해 게임의 업무 둘을 제공한다. 실제 게임은 이 검사 함수를 구현하지 않아도 된다. 예제의 [PortSave](../verification/PortSave.cs)는 호스트의 직렬화 코드다.

| 시나리오 | 실제 상태와 판정 |
| --- | --- |
| [RPG](../samples/Ports/Rpg/Program.cs) | 부상자 우선 치료, 동료의 선점, 같은 명령에 수락과 동행 제안 |
| [카페 경영](../samples/Ports/Cafe/Program.cs) | 주문 피크, 직원 선호, 플레이어 선점, 동료 도움과 감정 감쇠 |
| [생존](../samples/Ports/Survival/Program.cs) | 오염된 물 거절, 펌프 양보, 지난 위험에 따른 우회 |
| [전략](../samples/Ports/Strategy/Program.cs) | 방어와 보급 분담, 복원 후 중복 완료 방지 |
| [생활](../samples/Ports/Life/Program.cs) | 빌린 사람과 목격자의 차이, 한 번만 보답 |
| [스포츠](../samples/Ports/Sports/Program.cs) | 공 추격과 공간 수비 분담, 중단 중 기한 만료, 재개 후 늦은 콜백 차단 |
| [리듬](../samples/Ports/Rhythm/Program.cs) | 같은 악보에서 실제 입력 오차에 따라 두 연주자가 다음 마디의 파트를 바꾼다. 마디 사이에서 저장하고 불러온다. |

리듬 예제는 `dotnet pack src/Npc.Autonomy -c Release`로 로컬 패키지를 만든 뒤 `dotnet run --project samples/Ports/Rhythm -c Release`로 실행한다. `melody`는 60ms, `pulse`는 120ms까지 허용한다. 첫 연주자가 90ms 늦는 경우와 20ms 늦는 경우를 비교한다. 키트는 판정 결과를 입력받아 `Learn`으로 점수를 바꾼다.
