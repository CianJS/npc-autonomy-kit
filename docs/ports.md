# NPC Autonomy Kit를 새 게임에 연결하기

각 게임은 인물 ID, 관찰할 사실, 행동 후보, 성공 조건을 정의한다. 키트는 후보의 허용 여부와 점수를 비교하고 선택한 일의 실행 상태를 관리한다. 한 세계의 시간과 상태 변경은 게임 스레드 하나에서 처리한다.

## 1. 설치

저장소 루트에서 .NET 11 SDK로 아래 두 명령을 실행한다.

```sh
dotnet restore --locked-mode
dotnet pack src/Npc.Autonomy -c Release --no-restore -warnaserror
```

| 대상 | 가져갈 것 | 확인할 것 |
| --- | --- | --- |
| Unity | `artifacts/com.cianjs.npc-autonomy/`를 게임의 `Packages/` 아래에 같은 이름으로 복사 | `overrideReferences`가 켜진 asmdef는 `precompiledReferences`에 `Npc.Autonomy.dll`을 추가한다. 공개 타입을 직접 쓰는 검사 어셈블리도 포함한다. |
| Godot .NET | 위 폴더의 DLL을 게임의 `lib/`에 복사 | 아래 참조를 게임의 C# 프로젝트에 넣는다. GDScript 전용 빌드는 검증 범위 밖이다. |
| .NET | `artifacts/packages/CianJS.Npc.Autonomy.0.5.0.nupkg`를 로컬 패키지 원본에 두거나 같은 단일 DLL을 참조 | [Sports.csproj](../samples/Ports/Sports/Sports.csproj)처럼 패키지 버전을 지정한다. |
| 기존 .NET 모듈 소비자 | ZIP의 `artifacts/modules/net10.0/` 또는 빌드 후 `src/Npc.Autonomy/bin/Release/net10.0/`의 DLL 6개를 함께 복사하거나 프로젝트를 참조 | `Npc.Persistence`가 필요한 기존 게임은 해당 모듈도 유지한다. |

```xml
<ItemGroup>
  <Reference Include="Npc.Autonomy" HintPath="lib/Npc.Autonomy.dll" Private="true" />
</ItemGroup>
```

로컬 NuGet을 쓰는 새 프로젝트의 예다. 아래 원본만 지정하면 해당 SDK의 빌드용 참조 파일도 설치돼 있어야 한다.

```sh
dotnet add package CianJS.Npc.Autonomy --version 0.5.0 --source "/path/to/npc-autonomy-kit/artifacts/packages"
```

단일 DLL에는 판단·기억·감정·관계·실행 모듈과 통합 API가 함께 들어 있다. 개별 모듈 DLL이나 같은 타입의 소스 복제본을 동시에 포함하면 이름이 겹친다. Unity 패키지와 NuGet 패키지에 담긴 DLL은 같다. 엔진의 직렬화 방식은 게임이 정한다.

장기 기억과 자발적 대화는 위 구성만으로도 동작한다. [로컬 대화 연결 가이드](dialogue.md)에 모델을 선택적으로 설치하는 방법과 게임 루프 예제가 있다.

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

## 3. 왜 그 행동을 골랐는지 읽기

`Goal`의 유효 구간은 `StartsAt <= tick < Until`이다. 기한이 없으면 종료 시각을 생략한다. 한 번에 여러 틱이 지나도 승인 대기, 실행, 재시도, 일시정지 중인 일을 기한에 취소한다. 쿨다운도 그 시점부터 센다. 대상의 소멸이나 우선순위 변경은 게임이 `valid`, `Invalidate`, `TryCancel`로 알린다.

```text
총점 = 규칙 점수 + 목표 우선순위 + 개인 선호 + 경험 보정
```

- `Allow`인 후보만 점수 비교에 들어간다. `Block`은 물리적 불가, `Refuse`는 거절이다. 허용된 명령이 먼저이고 나머지는 최고점, 동점이면 ID의 Ordinal 순이다. 대안이 있을 때 `Decision.Reason`은 요청 결과이고 `Selected`는 실제 대안이다.
- 개인 선호는 `PreferenceKey` 또는 기본값인 목표 ID로 찾는다. 기본 점수는 0이다. 명령 수락 여부를 성향과 신뢰에 연결하는 기준은 [RPG 예제](../samples/Ports/Rpg/Program.cs)에서 정한다.
- 실제 결과 뒤 `Learn(eventId, key, adjustment, lifetime)`을 호출한다. 보정은 0을 제외한 −100~100이다. 같은 인물의 같은 `ExperienceKey`에만 적용한다. 사건별 절댓값을 남은 수명 비율로 줄이고 소수점을 버린 뒤 부호를 적용해 합산한다. 합계는 −100~100으로 제한한다.
- `npc.feedback.positive`와 `npc.feedback.negative`는 학습 전용 이름이다. `Observe`에서 쓰면 예외가 발생한다. 판단 시 일반 기억 여덟 건을 고르기 전에 학습 기록을 제외한다. 직접 겪은 일과 목격을 구분하는 조건은 `Journal.Recall`의 `perception`으로 확인한다.
- `Plan.Decision.Trace`에서 제외 사유와 총점을, `Plan.Scores`에서 허용된 후보별 원점수와 보정, 근거 순번을 읽는다. `Execution.Last`에는 가장 최근 종료 결과가 남는다. 전체 이력이 필요하면 게임이 종료마다 기록한다.
- 보드는 먼저 시작한 주체에게 대상을 맡긴다. 평가와 시작 사이의 경쟁은 시작 시 재확인한다. 일시정지·재시도 대기·종료 시 양보하고, 재개 시 다시 예약한다. 플레이어는 `board.TryReserve(target, owner)`가 반환한 예약을 작업이 끝나면 해제한다. 플레이어에게 즉시 넘기려면 기존 작업을 먼저 중단한다.

### 오래 기억할 사건

일지는 기본 64칸이며 판단 입력은 해결되지 않은 일반 사건 중 고정된 사건을 먼저, 그 안에서는 강도와 최근 순으로 최대 여덟 건을 고른다. 정확한 누적 횟수나 장기 회상이 필요하면 게임이 정한 키로 `Observe` 대신 `Remember`를 호출한다.

```csharp
var gift = new Npc.Memory.Experience(1, 0, "neighbor", "wildflower", 40, TargetId: npc.Id);
npc.Remember("neighbor:flowers", gift, trustDelta: 5);
var memory = npc.Recollections["neighbor:flowers"];
// 게임이 실제로 이야기를 보여 준 뒤에만 표시한다.
npc.TryMarkMentioned("neighbor:flowers", memory.Latest.Id);
```

키 하나에 횟수와 마지막 사례, 마지막 사례를 언급한 시각을 남긴다. 같은 순번은 다시 세지 않는다. 이야기할 거리가 새로 생기면 언급 시각도 초기화한다. 키마다 행위자, 사건 종류, 대상, 관찰 방식이 같아야 한다. 만료되는 사건은 `Observe`로만 기록한다. 영구 기록은 일지의 만료·해결과 독립적이며, `Forget(key)`는 해당 장기 기록만 지운다. 매 틱마다 새로운 키를 만들지 말고 등장인물과 사건 종류 등 게임에서 관리할 수 있는 범위로 한정한다. 실제 퀘스트 완료와 보상 원장은 게임에서 유지한다.

## 4. 저장·불러오기와 버전 변경

`Capture(gameId)` 결과와 게임의 세계 상태를 같은 시점에 직렬화한다. 진행 시간, 개인 선호, 관찰 기록, 감정, 관계, 중단한 일, 재시도, 남은 쿨다운이 들어간다. 계획의 평가 함수와 실행 토큰, 보드의 예약 객체는 저장하지 않는다. [두 JSON 직렬화기 예제](../verification/PortSave.cs)를 참고한다.

복원할 때 새 보드에 모든 NPC를 `NpcAgent.Restore(gameId, npcId, snapshot, board)`로 먼저 복원한다. 실행 중인 예약이 충돌하거나 게임·인물·시각·스키마가 맞지 않으면 해당 복원을 중단한다. 전부 성공한 뒤 세계를 교체한다. 이전 콜백은 거부되므로 진행 중인 동작에는 새 토큰을 연결한다. 플레이어의 예약도 게임에서 복원한다. 영속화된 미처리 요청은 최신 세계에서 다시 판단한다.

저장 시 `Journal.History`, `Trust.Links`, `Emotions.Active`, `Execution.Cooldowns`는 비었더라도 배열 또는 사전으로 기록한다. 필드가 누락되거나 `null`이면 역직렬화 또는 복원 중에 거부한다. 명령을 수락한 실행과 중단 슬롯의 대상은 명령 대상과 일치해야 한다. 거절 뒤 택한 대안은 서로 다른 대상을 가질 수 있다.

0.5.0은 `AgentSnapshot` 스키마 2로 저장한다. 비어 있어도 `Preferences`와 `Recollections`는 빈 사전으로 기록한다. `LastSpokeAt`은 마지막 언급 시각이며 처음에는 null이다. 대사를 만들던 요청과 캐시는 저장하지 않는다. 0.4.0의 스키마 1은 기존 데이터를 유지하고 장기 기록은 빈 상태로 불러온다. 다시 저장하면 0.4.0에서 열 수 없으므로 원본을 보관한다. 기존 0.3의 `Checkpoint<T>` 저장에는 그 API를 유지한다. 게임이 가진 기존 도메인 데이터를 통합 스냅샷으로 자동 변환하지 않는다.

## 5. 이식 결과를 직접 확인하기

[검증 기록](verification-0.5.md)에 실행 명령과 수치가 있다. 예제별로 바뀐 부분은 모두 게임 폴더 안에 있다.

| 시나리오 | 실제 상태와 판정 |
| --- | --- |
| [RPG](../samples/Ports/Rpg/Program.cs) | 부상자 우선 치료, 동료의 선점, 같은 명령에 수락과 동행 제안 |
| [카페 경영](../samples/Ports/Cafe/Program.cs) | 주문 피크, 직원 선호, 플레이어 선점, 동료 도움과 감정 감쇠 |
| [생존](../samples/Ports/Survival/Program.cs) | 오염된 물 거절, 펌프 양보, 지난 위험에 따른 우회 |
| [전략](../samples/Ports/Strategy/Program.cs) | 방어와 보급 분담, 복원 후 중복 완료 방지 |
| [생활](../samples/Ports/Life/Program.cs) | 빌린 사람과 목격자의 차이, 한 번만 보답 |
| [스포츠](../samples/Ports/Sports/Program.cs) | 공 추격과 공간 수비 분담, 중단 중 기한 만료, 재개 후 늦은 콜백 차단 |
