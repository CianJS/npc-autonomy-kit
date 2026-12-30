# NPC Autonomy Kit를 새 게임에 연결하기

각 게임은 인물 ID, 관찰할 사실, 행동 후보, 성공 조건을 정의한다. 키트는 후보의 허용 여부와 점수를 비교하고 선택한 일의 실행 상태를 관리한다. 한 세계의 시간과 상태 변경은 게임 스레드 하나에서 처리한다.

혼자 지킬 일정과 함께할 약속은 `SharedAgenda`, 같은 사건을 본 인물들의 반응은 `ReactionScene`, 화면 밖의 다음 판단 시각은 `WakeSchedule`로 관리할 수 있다. [이 소스 빌드의 연동 예제](social.md)에서 저장 범위와 호출 순서를 설명한다. NPC가 욕구와 관계에 따라 [일정을 고르고 부탁과 견주게](social.md#일정과-부탁을-스스로-견주게-할-때) 할 수도 있다.

## 1. 설치

[1.0.0 릴리스](https://github.com/CianJS/npc-autonomy-kit/releases/tag/v1.0.0)에는 빌드된 DLL과 패키지가 있다. 배포용 ZIP을 받았다면 [압축 해제 후 설치 방법](install.md)을 따른다. 아래의 파일 경로와 1.0.1은 소스에서 직접 빌드할 때 적용된다. 1.0.1은 [발행하지 않은 로컬 후보](release-1.0.1.md)라 nuget.org나 릴리스 페이지에 없다.

Inspector, GDScript 또는 Blueprint에서 NPC를 설정하려면 [엔진별 컴포넌트 설치](engine-adapters.md)를 따른다. 각 엔진 패키지에 코어가 포함된다. 아래는 C#에서 코어를 직접 호출하는 방법이다. 저장소 루트에서 .NET 11 SDK로 두 명령을 실행한다.

```sh
dotnet restore --locked-mode
dotnet pack src/Npc.Autonomy -c Release --no-restore -warnaserror
```

| 대상 | 가져갈 것 | 확인할 것 |
| --- | --- | --- |
| Unity | `artifacts/com.cianjs.npc-autonomy/`를 게임의 `Packages/` 아래에 같은 이름으로 복사 | `overrideReferences`가 켜진 asmdef는 `precompiledReferences`에 `Npc.Autonomy.dll`을 추가한다. 공개 타입을 직접 쓰는 검사 어셈블리도 포함한다. |
| Godot .NET | 위 폴더의 DLL을 게임의 `lib/`에 복사 | 아래 참조를 게임의 C# 프로젝트에 넣는다. [GDScript 애드온](engine-adapters.md#godot-48-net)도 .NET 에디터를 사용한다. |
| .NET | `artifacts/packages/CianJS.Npc.Autonomy.1.0.1.nupkg`를 로컬 패키지 원본에 두거나 같은 단일 DLL을 참조 | [Sports.csproj](../samples/Ports/Sports/Sports.csproj)처럼 패키지 버전을 지정한다. |
| 기존 .NET 모듈 소비자 | 빌드 후 `src/Npc.Autonomy/bin/Release/net10.0/`의 DLL 6개를 함께 복사하거나 프로젝트를 참조 | `Npc.Persistence`가 필요한 기존 게임은 해당 모듈도 유지한다. |

```xml
<ItemGroup>
  <Reference Include="Npc.Autonomy" HintPath="lib/Npc.Autonomy.dll" Private="true" />
</ItemGroup>
```

로컬 NuGet을 쓰는 새 프로젝트의 예다. 아래 원본만 지정하면 해당 SDK의 빌드용 참조 파일도 설치돼 있어야 한다.

```sh
dotnet add package CianJS.Npc.Autonomy --version 1.0.1 --source "/path/to/npc-autonomy-kit/artifacts/packages"
```

단일 DLL에는 판단·기억·감정·관계·실행 모듈과 통합 API가 함께 들어 있다. 개별 모듈 DLL이나 같은 타입의 소스 복제본을 동시에 포함하면 이름이 겹친다. Unity 패키지와 NuGet 패키지에 담긴 DLL은 같다. 엔진의 직렬화 방식은 게임이 정한다.

장기 기억과 검수된 대화는 위 구성만으로도 동작한다. 한국어 문장을 새로 만들 때는 [생성 대화 연결 가이드](conversation.md), 검수된 표현을 고를 때는 [선택형 대화](dialogue.md)를 따른다.

## 2. 역할과 시간을 정하기

새 게임이라면 [`INpcWorld`와 `NpcDriver`](#다섯-기능을-한-번에-연결하기)로 시작하는 편이 짧다. 아래는 그 안에서 일어나는 일과 직접 제어하는 방법이다.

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

### 욕구에서 스스로 목표 세우기

NPC마다 다른 욕구를 주면 게임이 매번 정답을 고르지 않아도 시간과 관찰한 사건에 따라 목표를 세운다. 욕구를 주지 않은 NPC의 판단과 저장 버전은 그대로다. 단일 DLL은 쓰지 않는 새 필드도 [`null`로 적는다](#4-저장불러오기와-버전-변경). 이 기능은 소스 빌드에 있으며 공개된 `v1.0.0` 파일에는 없다.

```csharp
using Npc.Autonomy;
using Npc.Decision;
using Npc.Execution;

using var npc = new NpcAgent("barista", new[] {
    new Need("food", Threshold: 50, Rise: 5),                 // 매 틱 5씩 오른다.
    new Need("safety", Rise: -2,                              // 매 틱 2씩 가라앉는다.
        Triggers: new Dictionary<string, int> { ["hit"] = 25 }) // "hit"를 관찰할 때마다 25 오른다.
}, board: new WorkBoard());
var jobs = new[] {
    new Opportunity("brew", "machine", new Goal("shift", 0), _ => Evaluation.Allow(55, "order"), new ActionPolicy(2, Cooldown: 0)),
    new Opportunity("lunch", "staff-table", new Goal("shift", 0), _ => Evaluation.Allow(25, "free"),
        new ActionPolicy(2) { Serves = new Relief("food", 80) }) // 완료하면 80을 덜어 낸다.
};
npc.Pursue(jobs, _ => true);   // brew
npc.AdvanceTo(10);             // food가 50이 된다.
npc.TryComplete(npc.CurrentToken, _ => true);
npc.Pursue(jobs, _ => true);   // CurrentGoal은 food, 점수는 25 + 50이라 brew의 55보다 높은 lunch
```

- `Level`은 0~100이다. `Every`틱마다 `Rise`만큼 변하고 `Triggers`는 `Observe`와 `Remember`로 전달한 사건의 `Kind`를 본다. 같은 틱이나 같은 순번을 다시 전달해도 변하지 않는다. 한 번에 건너뛴 시간은 나눠 진행한 시간과 결과가 같다.
- 요청 없이 판단할 때 `Threshold` 이상인 욕구 하나가 `CurrentGoal`이 된다. 지금 허용된 일이 있는 욕구를 먼저 고르고, 그 안에서 가장 높은 것을 고른다. 동점이면 ID의 Ordinal 순이다.
- 목표는 욕구가 `Threshold` 아래로 내려가면 끝난다. 다른 욕구가 `margin`(`Decide`에서는 20) 이상 앞서거나, 지금 목표로 할 수 있는 일은 없고 다른 급한 욕구에는 있을 때 옮긴다. 할 수 있는 일이 없으면 목표를 간직한 채 다른 일을 한다.
- 목표를 돕는 후보에만 욕구의 `Level`을 더하고 `Plan.Scores[id].Need`에 남긴다. 후보, 허용 여부, 실제 효과는 계속 게임이 정한다. 규칙 점수가 충분히 높은 일은 목표보다 먼저 할 수 있다.
- 욕구는 `TryComplete`가 성공한 한 번만 줄어든다. 실패, 취소, 중단, 기한 만료로는 줄지 않는다. `Ask`로 전달한 요청 행동은 상대가 거절해도 완료되므로, 상대의 수락이 필요한 욕구는 요청 행동의 `Serves`에 넣지 않는다.
- 목표를 고를 때 후보의 평가 함수를 한 판단에서 두 번 부를 수 있다. 기존 계약대로 읽기만 해야 한다.

[카페](../samples/Ports/Cafe/Program.cs)의 배고픈 직원과 지친 직원, [생활](../samples/Ports/Life/Program.cs)의 같은 소식을 들은 두 주민, [RPG](../samples/Ports/Rpg/Program.cs)의 같은 늑대와 싸우는 두 전사가 실행 예제다.

### 본 일에 스스로 나서기

플레이어가 부탁하지 않아도 NPC가 본 사건에 나설 수 있다. 후보에 `Incident`를 붙이고 모든 NPC에게 같은 목록을 준다. 누가 나설지는 각자의 관찰 기록과 성향, 욕구, 하던 일에 따라 달라진다. 이 기능도 소스 빌드에만 있다.

```csharp
using Npc.Autonomy;
using Npc.Decision;
using Npc.Execution;
using Npc.Memory;

using var npc = new NpcAgent("colleague", board: new WorkBoard(),
    preferences: new Dictionary<string, int> { ["lend-a-hand"] = 20 });
bool helpAllowed = true;
int queue = 1;
var jobs = new[] {
    new Opportunity("wash", "sink", new Goal("shift", 0), _ => Evaluation.Allow(40, "dirty"), new ActionPolicy(4)),
    new Opportunity("serve-next", "queue", new Goal("lend-a-hand", 0),
        _ => helpAllowed && queue > 0 ? Evaluation.Allow(10, "could help") : Evaluation.Block("not_now"), new ActionPolicy(2))
        { Incident = new Incident(EventId: 1, Within: 8) }
};
bool Valid(Activity a) => a.ActionId != "serve-next" || helpAllowed && queue > 0;
npc.Pursue(jobs, Valid);       // wash
npc.Observe(new Experience(1, 0, "player", "counter-rush", 45, Perception: PerceptionType.Witness));
npc.Pursue(jobs, Valid);       // Interrupted. 10 + 선호 20 + 중요도 45가 wash보다 20점 이상 높다.
npc.AdvanceTo(2);
if (npc.TryComplete(npc.CurrentToken, Valid)) queue--; // 효과 직전에 권한을 다시 묻는다.
npc.Pursue(jobs, Valid);       // Resumed. 남은 설거지를 이어간다.
```

- 사건을 `Direct`나 `Witness`로 받은 NPC만 나선다. 전달받지 않았거나 전해 들었거나 이미 해결됐거나 잊은 사건이면 `event_unnoticed`로 제외한다. 순번은 `ReactionScene`과 같이 모든 관찰자에게 같은 값을 쓴다.
- 사건 시각부터 `Within`틱 직전까지만 유효하다. 지나면 `event_stale`이고, 그때까지 끝내지 못한 개입은 `goal_expired`로 취소된다. 걸리는 시간보다 넉넉하게 준다.
- 나선 일에는 원인 사건의 순번이 `Activity.CauseEventId`로 남아 승인 대기, 실행, 중단, 재시도 대기와 저장을 거쳐도 바뀌지 않는다. NPC가 그 사건이 해결됐다고 관찰하거나 일지에서 잃으면 `Pursue`를 부르지 않아도 그 자리에서 `event_unnoticed`로 취소되고 예약도 풀린다. 이전 토큰으로는 승인, 재개, 재시도, 완료를 할 수 없다. 사건의 `Lifetime`이 `Within`보다 먼저 끝나면 그때가 기한이다.
- 같은 행동과 대상에 다른 사건을 붙여 넘겨도 하던 일은 처음 사건으로 평가하고 이어 간다. 새 사건에는 그 일이 끝난 뒤 따로 나서며 동의와 시간도 새로 받는다.
- 사건의 `Importance`가 점수에 더해지고 `Plan.Scores[id].Urgency`에 남는다. 합계가 0 이하이면 한가해도 `no_motive`로 나서지 않는다. 성가신 참견일수록 규칙 점수를 음수로 둔다.
- 시작에 성공하면 완료, 실패, 취소, 거절, 권한 회수와 무관하게 그 사건에는 다시 나서지 않는다(`event_handled`). 같은 시도를 되풀이하는 것은 `MaxRetries`뿐이다. 시작 전에 막힌 사건은 유효 시간 안에 허용되면 나설 수 있다. 비슷한 사건이 잇따르면 후보 ID를 그대로 두고 `Cooldown`으로 간격을 둔다.
- 권한은 `valid`가 정한다. 시작, `Pursue`, 승인, 재개, 재시도와 완료 때마다 묻는다. 미리 아는 금지는 평가 함수에서도 `Block`으로 막아야 하던 일을 잠깐 멈췄다 잇는 일이 없다. 플레이어의 동의가 필요하면 `NeedsConsent`를 쓰고, 거절하면 `TryCancel`을 호출한다.
- 플레이어 명령으로 하는 일은 중단하지 않는다. 다른 NPC도 같은 사건을 봤다면 앞사람이 끝낸 뒤 나설 수 있으므로, 이미 해결된 상황은 평가 함수에서 막거나 해결 사건으로 알린다.

[카페](../samples/Ports/Cafe/Program.cs)의 붐비는 계산대, [생활](../samples/Ports/Life/Program.cs)의 떨어진 장바구니, [RPG](../samples/Ports/Rpg/Program.cs)의 늑대에게 물린 플레이어가 나서지 않는 경우까지 포함한 실행 예제다.

### 여러 단계를 스스로 이어 가기

행동마다 필요한 조건과 예상 결과를 적어 주면 키트가 지금 관찰한 사실에서 목표까지의 경로를 찾고 첫 단계만 내놓는다. 순서는 게임이 정하지 않는다. 언어 모델은 쓰지 않는다. 이 기능도 소스 빌드에만 있다.

```csharp
using Npc.Autonomy;
using Npc.Decision;
using Npc.Execution;

using var npc = new NpcAgent("barista", board: new WorkBoard());
int fridge = 0, coins = 5, milk = 0, served = 0;
var latte = new Goal("latte", 30) { Aim = new Aim(new[] { new FactRange("served") }) }; // served가 1 이상이면 이룬 목표
Opportunity Step(string id, int ticks, int cost, FactRange needs, params FactChange[] changes) =>
    new(id, id, latte, _ => Evaluation.Allow(10, "guest"), new ActionPolicy(ticks, Cooldown: 0))
        { Step = new PlanStep(new[] { needs }, changes, cost) };
var jobs = new[] {
    Step("serve", 1, 1, new FactRange("milk"), new FactChange("served", 1), new FactChange("milk", -1)),
    Step("take-milk", 1, 1, new FactRange("fridge"), new FactChange("milk", 1), new FactChange("fridge", -1)),
    Step("buy-milk", 3, 3, new FactRange("coins", 3), new FactChange("milk", 1), new FactChange("coins", -3))
};
bool Valid(Activity a) => a.ActionId switch { "serve" => milk > 0, "take-milk" => fridge > 0, _ => coins >= 3 };
Dictionary<string, int> Facts() => new() { ["fridge"] = fridge, ["coins"] = coins, ["milk"] = milk, ["served"] = served };

var step = npc.Pursue(jobs, Valid, Facts()); // 냉장고가 비어 buy-milk. step.Plan.Routes["latte"]는 buy-milk, serve
npc.AdvanceTo(3);
if (npc.TryComplete(npc.CurrentToken, Valid)) { coins -= 3; milk++; } // 실제 결과는 게임이 적용한다.
npc.Pursue(jobs, Valid, Facts());            // 바뀐 사실에서 다시 찾아 serve
```

- `Goal.Aim`과 후보의 `Step`은 함께 준다. 같은 목표 ID의 후보는 `Aim`이 같아야 한다. `FactRange`는 `Min`~`Max` 범위이고 기본은 1 이상이다. `FactChange`는 더하며 `Set: true`이면 그 값으로 바꾼다.
- 사실은 `Pursue`나 `Decide`에 넘긴 `facts`만 쓴다. NPC가 아는 것만 넣는다. 없는 사실은 모르는 것으로 보아 어떤 조건도 만족하지 않는다. 예상 결과는 경로를 찾을 때만 쓰므로 시작했거나 시간이 지났다고 다음 단계로 넘어가지 않는다. 완료 뒤에도 사실이 그대로면 같은 단계를 다시 고른다.
- `Cost`의 합이 가장 작은 경로를 고른다. 비용이 같으면 하던 단계, 적은 단계 수, ID의 Ordinal 순이다. 하던 단계의 비용은 남은 시간만큼만 센다. 조건을 잃거나 결과가 더는 필요 없거나 더 싼 길이 생기면 하던 단계를 취소하고 바꾼다. 동의나 재시도를 기다리는 단계도 `Pursue`에서 같은 기준으로 거둔다.
- `Incident`가 붙은 단계는 한 경로에서 사건마다 한 번만 쓴다. 다른 단계라도 같은 사건을 함께 쓰지 못하므로, 싼 단계가 그 사건을 먼저 써서 길이 막히면 더 비싼 길을 고른다. 하던 단계는 이미 쓴 사건으로 끝까지 이어 가고, 되풀이하려면 아직 쓰지 않은 사건이 필요하다.
- 앞 단계로 채울 수 있는 조건은 `Requires`에, 권한이나 능력처럼 단계로 바꿀 수 없는 조건은 평가 함수에 둔다. 평가 함수가 막은 행동, 예약되거나 쿨다운 중인 행동, `no_motive`처럼 지금 나설 수 없는 개입은 뒤 단계로도 쓰지 않는다. 한 경로에서 되풀이할 행동은 `Cooldown: 0`으로 둔다. 실패한 행동에 쿨다운을 두면 그동안 다른 길을 찾는다.
- `Pursue`는 `Requires`를 갖춘 단계를 `valid`에도 미리 묻고, 거부되면 그 단계가 없는 경로를 바로 찾는다. 아직 조건을 갖추지 못한 단계의 금지는 알 수 없어 도착해서야 드러난다. 미리 아는 금지는 평가 함수에서 막아야 헛걸음이 없다. `Decide`를 직접 쓰면 `valid`는 `TryStart`에서만 확인한다.
- 목표마다 `MaxSteps`단계, 한 판단에서 `MaxStates`개 상태까지만 찾는다. C# 기본값은 16과 512다. 이전에 컴파일된 호출부는 기존 기본 인자를 계속 넘기므로 새 기본값을 쓰려면 다시 빌드한다. `FocusSearch`를 켜고 각 조건을 참으로 만들 방법이 하나씩이며 소모가 없으면 필수 준비 작업부터 역추적해 순서 조합을 줄인다. 선택지가 여러 개거나 자원을 소비하면 비용을 비교한다. 행동 결과로 상황이 바뀔 때마다 `Pursue`로 다시 계획한다.
- 제외 사유는 `Trace`에 남는다. `goal_met`은 이미 이룬 목표, `no_route`는 길이 없음, `plan_budget`은 한도 안에서 찾지 못함, `not_next`는 다음 단계가 아님, `need_quiet`은 욕구가 급하지 않음이다. 길이 없으면 다른 일을 한다.
- 막힌 목표를 코드로 다룰 때는 `Trace` 문자열 대신 `Plan.Impasses`를 목표 ID로 읽는다. `NoRoute`는 지금 쓸 수 있는 단계를 모두 따져도 길이 없음, `BudgetExhausted`는 한도 때문에 끝까지 찾지 못함이다. 이룬 목표, 급하지 않은 욕구, 허용된 단계가 하나도 없는 목표, 명령을 다룬 판단은 들어가지 않는다. 중단·쿨다운·예약·시작 시각 때문에 잠시 빠진 단계가 있으면 `no_route`여도 넣지 않는다. 읽기만 하는 결과이며 모델을 부르지 않는다.
- `Aim.Need`를 주면 그 욕구가 급할 때만 목표를 좇고, 모든 단계에 욕구 점수를 더한다. 욕구는 여전히 `Serves`가 있는 행동을 완료할 때만 줄어들므로 마지막 단계에 붙인다. 중간 단계에서 욕구가 가라앉으면 남은 단계를 멈춘다.
- `no_motive`나 `conflict`로 막을지 정하는 합계에는 `Serves`와 `Aim.Need`가 가리키는 급한 욕구 중 `Level`이 가장 높은 하나만 넣는다. 점수에도 욕구는 하나만 들어가므로 둘이 다른 욕구여도 더하지 않고, 같은 욕구면 한 번만 센다. 지금 목표가 아닌 욕구도 나설 이유로는 세지만 `Score.Need`에는 더하지 않는다.
- 플레이어가 단계 하나를 직접 명령하면 경로와 무관하게 그 단계의 `Requires`만 확인한다. 갖추지 못했으면 `precondition`이다.
- 경로는 `Goal.Until`까지 끝낼 수 있는지 따지지 않는다. 기한이 되면 하던 단계를 취소한다.

[카페](../samples/Ports/Cafe/Program.cs)의 우유 없는 라테, [생활](../samples/Ports/Life/Program.cs)의 비 새는 지붕, [RPG](../samples/Ports/Rpg/Program.cs)의 갑옷 입은 오거가 중간에 실패하거나 자원을 잃는 경우까지 포함한 실행 예제다.

#### 독립된 업무가 많을 때

새 목표는 기본적으로 준비 행동까지 역추적한다. `new Aim([new("served")]) { FocusSearch = false }`로 기존 전체 탐색을 선택할 수 있다. 일반 계획에서 진행 중인 일을 이어 갈 때는 기존 동점 규칙을 쓴다. 모델에 제공할 행동 목록, 입력 개수 제한, 직접 명령, 권한·예약 검사는 그대로다.

추가 행동의 짧은 탐색에서 마지막 행동이 하나이고 각각의 준비가 독립적이면, 순서를 바꿔도 결과가 같은 필수 단계의 조합을 줄인다. 자원을 함께 쓰거나 한 준비가 다른 준비의 조건을 바꾸는 경우에는 적용하지 않는다. 예산이 부족했다면 `StrategyRequest.SearchFailure`가 `BudgetExhausted`다. 같은 입력에서 경로가 존재하지 않는 경우는 `NoRoute`로 구분한다.

현재 후보로 바꿀 수 없는 조건이 맞지 않으면 그 행동을 탐색에서 제외한다. 나머지 행동 중 목표와 선행 조건을 만드는 모든 대안을 남긴다. 수량을 가감하는 행동은 원래 값을 준비하는 행동까지 남긴다. 예를 들어 음료를 제공하면서 장부 건수를 1 늘리는데 건수가 미관측이거나 최댓값이면 먼저 집계를 준비해야 한다. CPU 추가 탐색은 찾은 순서의 검증이 실패한 경우에만 남은 상태 한도 안에서 가감할 값까지 따져 본다. 일반 행동에 필요한 조건은 `Requires`에도 명시한다. 다음 판단에서는 바뀐 사실과 후보로 다시 선별한다.

#### 막힌 목표의 순서를 로컬 모델에 묻기

`new LlamaCppStrategyModel(port, completeWithRules: true)`를 선택하면 네 번째 추론 이후 추가 선택이 필요할 때 현재 상태부터 CPU가 나머지 순서를 찾는다. 전체 12단계, 추가 탐색은 최대 64개 상태와 목표의 상태 한도 중 작은 값을 지킨다. 완성하지 못하면 일부만 실행하지 않는다. 제안을 거절했거나 응답이 잘렸거나 요청을 취소하면 이어서 탐색하지 않는다. `LastTrace.Steps`의 `Asked`는 모델 호출, `Planned`는 CPU가 여러 후보 중 선택한 단계다. 기존 생성자는 추론 한도에서 멈춘다.

[모델 사용 전후의 실제 선택과 지연](llm-comparison.md)을 기준으로 결정한다. 대화 생성은 아래의 행동 제안과 별도로 연결한다.

| 게임이 원하는 동작 | 설정 |
| --- | --- |
| 평소 업무만으로 계획하고 다시 판단 | `npc.Pursue`로 시작한다. 경로가 있으면 별도 요청이 필요 없다. |
| 모델을 쓰지 않고 주변 사물로 새 경로 탐색 | `new StrategyAdvisor(planWhenDeferred: true)`를 사용한다. 아래 코드에서는 `model` 생성과 전달을 생략한다. |
| 여유가 있을 때만 여러 후보 중 하나를 모델에 질문 | `new StrategyAdvisor(model, dialogue: dialogue, planWhenDeferred: true)`를 만들고 `spareTime`에 게임의 여유 여부를 넘긴다. |
| 기억해 둔 순서만 재사용 | `new StrategyAdvisor()`를 만들고 `TryRequest`에 이전에 확인한 `StrategyMemory`를 전달한다. |

`spareTime`은 게임이 결정한다. 짧은 탐색은 모델을 생략한 경우와 게임이 추론을 보류한 경우에만 동작한다. 거절이나 시간 초과 뒤에 두 경로를 연달아 실행하지 않는다.

선택 사항이다. `Plan.Impasses`에 오른 목표에 대해서만 기본 행동의 순서를 비동기로 묻는다. **`TryRequest`는 제안만 받는다.** 틀린 순서일 수 있으므로 게임이 그대로 실행하면 안 된다. 따르게 하려면 [`NpcDriver.Follow`](#확인한-제안을-따르게-하기)를 쓴다. 아래에서 `npc`, `jobs`, `Valid`, `Facts`는 위 예제의 것이고 `offered`, `NameOf`, `frameHasRoom`은 게임이 준다.

```csharp
// 세계마다 하나. dialogue를 주면 대사를 준비하거나 생성하는 동안에는 묻지 않는다.
await StrategyAdvisor.PrepareAsync(); // 선택 사항. 조작을 받기 전 로딩 단계에서 한 번 호출한다.
using var model = new Npc.LocalLlm.LlamaCppStrategyModel(18083);
using var advisor = new StrategyAdvisor(model, dialogue: dialogue);

var plan = npc.Pursue(jobs, Valid, Facts()).Plan!;
// offered: 지금 이 NPC에게 허용된 기본 행동. 예) new StrategyPrimitive("borrow", "shop:2", "옆 가게에서 우유 빌리기", step)
var idea = advisor.TryRequest(npc, plan, "latte", offered, fact => NameOf(fact), spareTime: frameHasRoom);
// 보냈을 때만 idea를 보관하고 이후 프레임에서 idea.Outcome을 읽는다. Proposed이면 idea.Steps가 순서다.
```

- `StrategyAdvisor`를 쓰지 않으면 평소 판단만 한다. 모델이 없어도 이미 [기억한 순서](#해낸-순서를-기억하게-하기)는 꺼낼 수 있다. 길을 찾았거나, 이룬 목표이거나, 명령을 다룬 판단이면 `TryRequest`는 `null`이다. 판단한 직후 그 NPC 객체와 함께 넘긴다. 다시 판단했거나 시각, 하던 일, 기억이 바뀐 뒤의 옛 판단은 받지 않고, 세이브를 불러왔으면 새 NPC가 다시 판단해야 한다.
- 한 번에 하나만 보내고 줄을 세우지 않는다. 기본값은 제한 시간 20초, 같은 NPC의 같은 장면은 끝난 뒤 30초, 어떤 장면이든 끝난 뒤 5초를 쉰다. 시간을 넘기거나 `Cancel`해도 모델이 실제로 멈출 때까지 다음 요청을 보내지 않는다(`IsBusy`). 저사양에서는 `spareTime`을 false로 주어 건너뛰고 쉬는 시간을 늘린다. 게임 스레드는 기다리지 않는다.
- 계속 바쁜 게임에서는 `new StrategyAdvisor(model, planWhenDeferred: true)`를 선택할 수 있다. 기억한 순서가 없고 모델이 없거나 `spareTime: false`이면 별도 스레드에서 현재 사물과 행동을 짧게 탐색한다. `Aim`의 한도 안에서 최대 64개 상태를 펼치며 12단계까지 찾는다. 기억에 남은 동일한 거절·금지 행동은 이 탐색에서 뺀다. 비용 중심의 탐색이어서 성격에 맞는 선택을 보장하지 않는다. `request.FromPlanner`로 구별하고 똑같이 `Follow`로 동의와 효과를 확인한다. 모델에 보낸 요청을 이 경로로 다시 시도하지 않는다. 두 경로는 같은 작업 한도와 휴식 시간을 공유한다.
- `request.Problem.Impasse`는 평소 행동으로 막힌 이유다. 추가 행동까지 쓴 CPU 탐색이 `NoIdea`라면 `request.SearchFailure`도 본다. `NoRoute`는 현재 후보로 길이 없어 도구나 허가가 바뀔 때까지 기다릴 수 있다. `BudgetExhausted`는 상태나 단계 한도에 닿았다는 뜻이다. `InvalidPath`는 찾은 순서의 효과나 단계 필요성을 확인할 수 없으므로 조건과 관측값을 확인한다. 대기·취소·시간 초과·성공이나 모델 응답에는 이 값이 없다.
- NPC, 목표, 조건, 행동, 이름, 관련 사실의 값, 성격, 실어 보낼 지난번의 까닭 중 하나라도 달라지면 다른 장면으로 본다. NPC가 사라지거나 세이브를 불러오면 `Cancel`을, 세계를 닫으면 `Dispose`를 부른다. 요청과 제안은 저장하지 않는다.
- 모델에는 이름, 관련 사실의 값, 조건과 결과를 보낸다. NPC에 `Persona`를 넣었으면 `Description`을 이은 80자 이내의 성격도, [기억](#해낸-순서를-기억하게-하기)을 넘겼으면 지난번에 통하지 않은 까닭도 정해 둔 짧은 말로 보낸다. 인물의 이름, 말투, 일지, 게임이 적은 사유는 보내지 않는다. ID, 대상, 비용과 관계없는 사실은 보내지 않는다. 값을 모르는 사실은 모른다고 적으므로, 이름조차 알리면 안 되는 사실이 나오는 행동은 `offered`에서 뺀다.
- 한 요청에 행동 16개, 사실 24개, 행동마다 조건과 결과 각각 6개, 이름 32자까지 받고 넘으면 예외를 던진다. 같은 ID와 대상을 두 번 주거나 두 사실의 이름이 같아도 예외다. 제안은 12단계까지이며 `Aim.MaxSteps`와는 별개다.
- `LlamaCppStrategyModel`은 한 단계씩 정한다. 선택지가 경쟁하면 각 행동을 한 뒤 남은 단계에서 목표의 조건을 만족할 수 있는 범위를 계산한다. 마지막 전지를 써 버리면 충전 방법이 없어 보존 목표에 실패하는 식의 경우를 제외한다. 되돌릴 수 있는 변화와 아직 가능성이 남은 선택은 유지한다. 이 검사는 여러 조건이 함께 가능한지까지 보장하지 않는다.
- 쓸모 있는 보기가 하나뿐이면 서버 없이 정하고, 둘 이상이면 모델이 하나를 고르거나 사양한다. 한 제안에 모델을 4번까지 부른다. `StrategyProblem.Primitives`는 ID순이며 `Candidates`는 그중 사용할 수 있는 번호 목록이다. 이 목록은 같은 NPC와 목표에서 표시 이름이 같으면 행동 ID와 등록 순서를 바꾸어도 같은 순서로 보여 준다. 다른 NPC에는 다른 보기가 먼저 올 수 있다. 직접 만든 `IStrategyModel`도 `Candidates`에 있는 번호만 돌려줘야 한다. 하나라도 벗어나면 전체가 `Invalid`다.
- 잘렸거나 보기와 글자까지 같지 않은 답이 하나라도 있으면 제안 전체를 버린다(`Invalid`). 모델이 사양했거나, 고를 행동이 떨어졌거나, 한도에 걸리면 `NoIdea`다. 프롬프트가 3,000자를 넘으면 성격과 지난번의 까닭을 빼고, 그래도 넘으면 보내지 않는다(`Unavailable`). 과정은 `model.LastTrace`에 남는다.
- 대화와 서버 하나를 함께 쓰면 이미 보낸 요청이 끝날 때까지 대사가 늦어질 수 있고, 서버가 보관하던 대화 앞부분도 다시 읽어야 한다. 대사가 급한 게임은 서버를 따로 띄운다.

#### 대화 중에도 별도 CPU 예산으로 요청 분산하기

한 세계에 `CpuStrategyQueue` 하나를 두고 같은 NPC는 한 경로에만 등록한다. 대화와 기존 `StrategyAdvisor`의 기본 휴식 시간은 바뀌지 않는다. 이 큐는 모델을 호출하지 않고 프레임마다 한 명까지, 한 번에 한 탐색만 허용한다. 32명까지 기다리며 같은 NPC를 다시 넣으면 순서를 유지한 채 읽기 함수만 바꾼다. 자리가 없으면 `TryEnqueue`가 false다.

```csharp
// 초기화. 평소에는 64상태, 여유가 있는 세계에서는 예를 들어 128을 선택한다.
var searches = new CpuStrategyQueue(maxStates: 64);
// 일이 막혔을 때. 차례가 오면 게임 스레드에서 그 시점의 세계를 읽는다.
searches.TryEnqueue(npc, () => StillNeeded(npc)
    ? new StrategyInput(npc.Decide(Jobs(), Facts()), goalId, AllowedNow(), Label, memory)
    : null);
// 프레임마다 세계에서 한 번 호출한다. 여유가 없으면 기다리며 순서를 잃지 않는다.
var started = searches.Step(frameNumber, spareCpu);
if (started != null) pending[started.Problem.NpcId] = started;
```

`Jobs`, `Facts`, `AllowedNow`, `StillNeeded`는 게임의 최신 상태를 읽는 함수다. 이미 요청이 남아 있는 NPC를 중복 등록하지 않는다. 게임 스레드에서 기다리지 말고 이후 프레임에 `Ready.IsCompleted`인 요청만 꺼낸다. 목표와 NPC가 아직 유효하고 `Proposed`이면 `Follow`로 확인한다. 무효·취소·같은 장면의 재계산 제한 중에는 요청을 보내지 않고 그 차례를 마친다. 대기열이 알아서 재시도하지 않는다.

기본 30초의 같은 장면 제한은 유지한다. 상태 수는 1~512 중 지정한 값과 `Aim.MaxStates` 중 작은 쪽을 쓰며 최대 12단계다. 프레임 번호는 세계마다 단조 증가시킨다. 대상이 퇴장하면 `searches.Cancel(npc)`와 함께 게임이 보관한 결과도 버린다. 저장 복원이나 세계 종료 시 큐를 `Dispose`한다. 요청과 콜백은 저장하지 않는다.

#### 지금 있는 물건으로 행동 만들기

선택 사항이다. 물건마다 `StrategyPrimitive`를 적는 대신 행동 틀을 한 번 적으면, `Affordances`가 쓰임새와 성질이 맞는 물건을 묶는다. 새 물건은 자료만 추가하면 된다. 아래의 `npc`, `advisor`는 앞 예제의 것이고 `goal`, `jobs`, `Valid`, `NameOf`는 게임이 준다.

```csharp
// 게임에서 한 번. 자리의 조건과 결과에는 그 자리에 온 물건의 성질 이름을 적는다.
var verbs = new Affordances(new[] {
    new Affordance("soak", "{tool} 적시기", new ObjectSlot("tool", "scrubs") { Effects = new[] { new FactChange("wet", 1, Set: true) } }),
    new Affordance("scrub", "{tool} 들고 {target} 닦기",
        new ObjectSlot("target", "washable") { Effects = new[] { new FactChange("clean", 1, Set: true) } },
        new ObjectSlot("tool", "scrubs") { Fits = new[] { new FactRange("stiffness", 3) }, Requires = new[] { new FactRange("wet") } })
});
// 지금 이 NPC가 아는 물건. 솔이 없어도 뻣뻣한 수세미가 대신 묶인다.
var things = new[] {
    new WorldObject("machine:1", "커피 머신", new[] { "washable" }, new Dictionary<string, int> { ["clean"] = 0 }),
    new WorldObject("loofah:1", "수세미", new[] { "scrubs" }, new Dictionary<string, int> { ["stiffness"] = 4, ["wet"] = 0 })
};
var facts = Facts();
Affordances.AddFacts(facts, things);        // 판단하기 전에 물건의 성질을 사실로 넣는다. 물건이 너무 많으면 넣지 않고 false
var plan = npc.Pursue(jobs, Valid, facts).Plan!;
if (plan.Impasses.ContainsKey(goal.Id))     // 막혔을 때만 묶는다.
{
    var bound = verbs.Bind(npc.Id, things, (verb, objects) => true); // 거리, 권한 등 게임의 검사
    var idea = advisor.TryRequest(npc, plan, goal.Id, bound.Primitives, f => bound.LabelOf(f, NameOf));
}
```

- 목표나 게임이 직접 적는 `PlanStep`에서 물건 하나를 가리킬 때는 `WorldObject.Fact("machine:1", "clean")`을 쓴다. 사실이 물건마다 따로 있으므로 한 물건에 생긴 결과가 다른 물건의 조건을 채우지 않는다. 직접 적은 기본 행동은 `bound.Primitives` 뒤에 붙인다.
- `Fits`는 길이처럼 다른 행동으로 바꿀 수 없는 성질, `Requires`는 앞 행동으로 채울 수 있는 성질이다. `Fits`는 묶을 때 확인하고 실행 조건에도 남긴다. 조건과 더하기에 나오는 성질을 모르는 물건은 묶지 않는다. 0인 것을 알면 0을 적는다.
- 숨은 물건은 넘기지 않거나 `Available`을 false로 둔다. `Owner`가 다른 물건은 묶지 않으므로, 이 NPC가 써도 되는 물건은 `Owner`를 비워 넘긴다. 열쇠와 자물쇠처럼 물건 사이의 짝은 `allows`에서 확인한다. 행동 틀의 ID와 복사한 읽기 전용 물건만 받는다.
- 만든 행동의 ID는 `scrub(machine:1,loofah:1)`, `TargetId`는 첫 자리의 물건이다. `Verb`와 `Objects`로 어느 물건을 쓰는지 읽는다. 이 넷이 서로 맞지 않게 고친 행동은 `TryRequest`가 예외로 거부한다. `new Opportunity(p.Id, p.TargetId, goal, ...) { Step = p.Step }`으로 바꾸면 모델 없이 기본 계획에도 쓸 수 있다.
- 틀 32개, 자리 3개, 물건 256개, 살펴볼 조합 1,024개까지다. 행동 16개나 사실 24개를 넘어도 일부만 고르지 않고 `Overflow`로 비운다. 가까운 물건만 넘겨 다시 묶는다. 물건 하나에는 쓰임새와 성질을 각각 16개까지만 적으며 넘으면 예외다. 겹치는 물건 ID, 잘못된 틀, 묶은 행동과 이름이 같은 다른 행동도 예외다. 똑같은 의자가 여럿이면 "의자 1"처럼 이름을 나눈다.
- 묶었다고 실행이 허락된 것은 아니다. 그 뒤에 물건이 사라지거나 주인이 바뀔 수 있으므로 시작과 완료 때 `valid`로 다시 확인한다.

#### 확인한 제안을 따르게 하기

선택 사항이다. [`NpcDriver`](#다섯-기능을-한-번에-연결하기)에 넘기는 세계가 `INpcWorld` 대신 `IStrategyWorld`를 구현하면, `Follow`가 제안 전체를 지금의 세계에 대 보고 이후의 `Step`이 한 단계씩 진행한다. 아래의 `verbs`, `advisor`는 앞 예제의 것이고 `Things`, `Rule`, `NameOf`는 게임이 준다. `duties`는 `Options`에 있는 이 목표의 평소 단계를 같은 ID, 대상, `Step`으로 적은 것이다. 빠뜨리면 그 단계를 거쳐야 하는 목표에 이르지 못한다.

```csharp
// IStrategyWorld에 더 적을 두 함수
public IReadOnlyList<StrategyPrimitive> Primitives(NpcAgent npc, string goalId) =>
    verbs.Bind(npc.Id, Things(npc)).Primitives.Concat(duties).ToArray();
public Opportunity? Action(NpcAgent npc, StrategyPrimitive p) =>       // Options에 없는 행동만 묻는다. 허락하지 않으면 null
    new Opportunity(p.Id, p.TargetId, goal, _ => Rule(npc, p), new ActionPolicy(2, Cooldown: 0));

// 매 틱
var plan = driver.Step(tick).Plan;
if (idea == null && plan != null && plan.Impasses.ContainsKey(goal.Id))
    idea = advisor.TryRequest(npc, plan, goal.Id, world.Primitives(npc, goal.Id), NameOf);
if (idea != null && idea.Outcome != StrategyOutcome.Pending)
{
    var run = driver.Follow(idea);  // 받지 않았으면 run.State가 까닭이고 아무것도 바뀌지 않는다.
    idea = null;                    // 이후의 Step이 진행한다. driver.Strategy에서 State와 Completed를 읽는다.
}
```

- `Follow`는 요청을 보낸 바로 그 NPC 객체, 같은 목표와 `Aim`인지 확인한다. 이어 지금의 사실에서 순서대로 조건과 결과를 계산해 마지막 단계에서 처음 목표에 이르는지, 모든 행동이 지금의 `Primitives`에 같은 물건·조건·결과·비용으로 하나씩 있는지, 평가 함수가 허용하는지 본다. 틀린 순서를 고치거나 다른 길을 찾지 않는다. 시간이 지났거나 관계없는 사실이 달라진 것만으로는 거부하지 않는다.
- 빼도 목표에 이르는 단계가 하나라도 섞인 제안은 첫 행동 전에 통째로 거부한다. 서로 기대는 군더더기도 찾는다. 여러 번 필요한 같은 행동은 받는다. 따르는 동안 누가 도와 남은 단계 일부가 필요 없어지면 되풀이하지 않고 `Superseded`로 끝난다. 이 확인은 관련된 사실이 바뀔 때만 다시 한다.
- 모르는 사실에 더하는 단계, 아무것도 바꾸지 않는 단계, 정수 범위를 넘는 단계는 결과를 확인할 수 없어 받지 않는다. 모르는 사실이라도 `Set`은 된다.
- 다음 단계만 후보로 내놓는다. 점수, 욕구, 예약, 쿨다운, 동의, 재시도, `Allows`와 `Apply`는 평소와 같다. 점수가 더 높은 일이 있으면 기다린다. 시작·승인·재시도·완료 직전에는 제안 전체를 다시 확인하고, 일을 유지하는 동안에는 `Primitives`를 부르지 않는다. 모델은 부르지 않는다.
- 제안에서만 나온 행동은 `Allows`와 `Apply`에 `StrategyPrimitive.ActionId`(`npc.strategy:` + `Id`)로 온다. `Activity`와 `Deed`의 ID를 이 값과 비교해 어떤 행동인지 찾는다. 대사에 하는 일을 쓰는 게임은 이 ID의 이름도 준비한다.
- 물을 때 이미 `Options`에 있던 행동은 원래 ID, 규칙, 정책으로만 한다. 게임이 그 후보를 거두면 `Action`으로 대신하지 않고 끝낸다. 같은 ID의 평소 후보가 새로 생기거나, 그 후보의 목표, `Aim`, `Step`이 사라지거나 달라져도 끝낸다. 처음부터 `Step`이 없던 평소 일은 계속 그런 동안만 받는다. 다른 목표의 단계인 평소 후보는 받지 않는다.
- 같은 도구를 여러 사람과 쓸 때는 `Action`이 돌려주는 `Opportunity.Partner`에 현재 상대를 적는다. `Follow`가 단계별 상대를 확인한다. 이후 상대가 바뀌면 `StrategyMemory`를 쓰지 않아도 이전 동의나 늦게 도착한 실패 알림을 새 상대에게 적용하지 않고 `Unavailable`로 끝낸다.
- 자리에 묶인 물건은 대상뿐 아니라 모두 `WorkBoard`에서 함께 예약하고 함께 반환한다. 플레이어도 물건 ID로 예약해야 서로 막힌다.
- `Apply`가 돌아온 뒤 `Facts`를 다시 읽어 단계에 적은 결과가 정확히 보일 때만 `Completed`가 오른다. 효과는 `Apply` 안에서 끝내고 적은 값과 다르게 바꾸지 않는다. 마지막에 목표까지 보여야 `Confirmed`이며 이것만 성공이다. 단계 자체의 긍정적 평점도 그 효과가 확인된 뒤에만 배운다. 확인 전 `Apply` 안에서 `LearnFrom`을 직접 부르는 대신 평점을 반환한다.
- 중간에 평소 계획이 다른 길을 찾으면 `Superseded`로 끝나고 그 길을 간다. 더 급한 일이 하던 단계를 중단하면 `Interrupted`로 끝나고 이어 하지 않는다. 그 밖의 상황도 하던 단계를 효과 없이 거두고 까닭을 `State`에 남긴 뒤 평소 판단으로 돌아간다. 스스로 다시 묻거나 되풀이하지 않는다.
- 요청 하나는 한 번만 확인한다. 거부된 요청을 다시 넘기면 `Used`다. 다른 제안을 따르는 중(`Busy`)이거나 아직 답이 없으면(`NotProposed`) 쓴 것으로 치지 않는다. 따르는 동안 `TryRequest`는 `null`이다. 그만두게 하려면 `StrategyRun.Cancel()`을 부른다.
- 제안은 저장하지 않으며 저장 형식도 그대로다. 단계 도중에 저장하고 불러오면 `IStrategyWorld`에 연결한 새 `NpcDriver`의 첫 `Step`이 제안에서만 나온 행동과, 평소 계획에 길이 없는데 제안만 믿고 시작한 평소 행동을 `strategy_lost`로 거둔다. 뒤의 것은 `Activity.Reason`이 `npc.strategy:`로 시작한다. 평소 계획이 스스로 고른 단계와 계획과 무관한 평소 일은 보통 저장처럼 이어진다.
- `npc.strategy:`로 시작하는 행동 ID와 사유는 `IStrategyWorld`를 구현한 게임에서만 예약된 이름이다. `INpcWorld`만 구현한 게임에서는 그 게임의 평소 이름이다. 제안을 쓰던 게임이 `IStrategyWorld`를 빼면 저장된 단계도 평소 규칙을 따른다. `Options`에 없는 행동은 `not_offered`로 끝난다. 남아 있는 평소 행동은 이어질 수 있으므로 `Allows`에서 확인한다.
- `NpcAgent` 하나는 한 세계에만 속한다. 세계를 바꾸거나 불러오면 NPC를 새로 만들고, 이전 세계에서 보낸 요청은 `Cancel`하고 버린다. 키트는 같은 객체를 다른 세계에 연결했는지 알 수 없다.
- `NpcDriver` 없이 `NpcAgent`를 직접 쓰는 게임은 `valid`에서 모르는 `npc.strategy:` 행동을 거부해야 한다.

#### 해낸 순서를 기억하게 하기

선택 사항이다. NPC마다 `StrategyMemory`를 하나 만들어 `TryRequest`에 넘기면, 실제로 해낸 순서를 다음부터 모델 없이 다시 쓴다. 나머지 코드는 앞 예제와 같다.

```csharp
var memory = new StrategyMemory("my-game", npc.Id);              // 기본 16개까지
idea = advisor.TryRequest(npc, plan, goal.Id, world.Primitives(npc, goal.Id), NameOf, spareTime, memory);
// 이후 프레임에서 확인한다. 모델이 답할 때까지 기다리며 게임을 멈추지 않는다.
if (idea is { Outcome: StrategyOutcome.Proposed })
{
    var run = driver.Follow(idea);   // FromMemory여도 새 제안과 똑같이 확인한다.
    idea = null;
}

save.Strategies = memory.Capture();                              // NPC의 Capture와 같은 시점에 따로 저장한다.
memory = StrategyMemory.Restore("my-game", npc.Id, save.Strategies);
```

- `Confirmed`로 끝난 순서만 배운다. 제안만 받았거나, 거부됐거나, 중간에 끝났거나, 남이 도와 끝난 순서는 배우지 않는다. 게임이 직접 가르치는 함수는 없다.
- 같은 장면이면 `TryRequest`가 `Proposed`인 요청을 곧바로 돌려준다. 모델이 없거나, 다른 NPC의 요청이나 대사로 바쁘거나, `spareTime`이 false여도 된다. 기억은 행동을 시작하지 않는다. 단계는 저장한 값이 아니라 지금 넘긴 `offered`에서 고르고, `Follow`와 이후의 `Step`이 조건, 권한, 예약, 동의, 결과를 모두 다시 확인한다.
- 같은 장면은 게임, NPC, 목표와 막힌 까닭, `Persona`의 내용, `Preferences`, 단계마다의 신원·물건·조건·결과·비용이 같고, 목표와 단계의 조건이 저마다 맞는지, 안 맞는지, 모르는지도 같은 것이다. 물이 5에서 4로 줄어도 "1 이상"이면 같다. 해낼 때마다 재료의 수가 달라지기 때문이다. 수가 모자라거나 단계가 남아돌게 되면 꺼내지 않는다. 순서에 나오지 않는 사실과 이름표는 보지 않는다.
- 같은 도구로 여러 손님을 상대할 때는 `StrategyPrimitive.Partner`에 상대의 ID를 준다. 평소 행동은 `Opportunity.Partner`로도 구별한다. 상대가 알려져 있으면 그 상대의 경험만 꺼내며, 아직 모르면 특정 상대의 거절을 모델에 전하지 않는다. 상대 ID는 프롬프트에 넣지 않는다. 실행할 때 상대가 달라졌거나 기억을 쓰는 NPC의 성격이 답을 기다리던 중 바뀌었으면 `Follow`가 `Unavailable`로 거둔다.
- 순서의 탓으로 끝나면(`Vetoed`, `Unavailable`, `Infeasible`, `Failed`, `Unconfirmed`) 그 순서를 바로 잊고, 문제가 된 행동과 까닭(`StrategyCause`)을 남긴다. 같은 목표에서 그 행동이 다시 나오면 다음 요청에 까닭을 싣는다. 동의를 기다리던 일을 `TryCancel`로 거두면 상대의 거절로 본다. 장면 전환은 `Stop`으로 거둔다.
- 같은 `StrategyMemory`를 매번 넘겨야 한다. 동의 거절(`Refused`)과 게임의 금지(`Forbidden`)가 남아 있는 행동은 모델의 보기·문법, 짧은 탐색, 성공 기억 재사용에서 제외한다. 이미 받은 제안도 실행할 때 상대와 거절 기록을 확인한다. 상대를 실행 때에야 알면 제안 시점에는 구별할 수 없으므로 미리 `Partner`를 지정하는 편이 좋다. 다른 방법이 없으면 새 제안 없이 멈출 수 있다.
- 동의 거절은 목표·행동·대상·상대별로 따로 보존한다. 다른 실패가 쌓이거나 `Forget(goalId)`로 해결 순서를 지워도 유지된다. 상대가 마음을 바꿨을 때만 게임이 `memory.AllowRetry(goalId, actionId, targetId, partner)`를 호출한다. `actionId`는 `StrategyPrimitive.Id`이고, 상대가 없으면 마지막 인자는 생략한다. 그 기록만 지우며 대기 시간과 실제 동의 절차는 그대로다. 금지와 일시적 실패만 NPC당 최근 8건, 해당 행동이 있는 요청 3번까지 기억한다. 장기 거절의 저장 크기는 미해제 건수에 비례한다. 매번 새 ID를 만들면 같은 상대를 구분할 수 없으므로 지속되는 ID를 쓴다. 실행 때 알려 주는 상대의 ID도 공백을 제외한 1~128자여야 한다. 계속 유효해야 하는 권한은 게임에서도 반드시 확인한다.
- 중단, 취소, 예약처럼 순서의 탓이 아닌 일로 끝나면 잊지 않는다. 대신 꺼낸 때부터 `cooldownMilliseconds` 동안은 다시 꺼내지도, 그 장면을 모델에 묻지도 않는다. 해냈으면 쉬지 않는다.
- 저장본에는 목표, 행동, 대상, 상대의 ID와 장면의 해시, 까닭만 있다. 이름, 사실의 값, 성격, 프롬프트는 없다. 이전 `StrategyMemorySnapshot` 버전 1의 거절을 읽어 별도로 옮긴다. 미해제 거절이 있는 동안 버전 2의 `Refusals`에 저장하므로 이전 키트로 열 수 없다. 그 밖에는 버전 1을 쓴다. 이미 밀려난 기록은 복구할 수 없다. 다른 게임이나 NPC의 것, 모르는 번호나 까닭, 중복되거나 손상된 기록은 `InvalidDataException`이다. 복원 오류를 재시도 허가로 해석하지 않는다. 이 번호는 `AgentSnapshot`과 별개다.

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

### 약속의 결과로 관계 쌓기

수락한 부탁이 실제로 어떻게 끝났는지 알려 주면, 부탁한 NPC가 그 상대를 다시 찾을지 피할지 스스로 정한다. 누구와 사이가 나빠질지, 언제 화해할지는 게임이 정하지 않는다. 이 기능도 소스 빌드에만 있다. 위 코드에서 `host`가 `peer`에게 맡긴 배달이 끝난 시점부터 이어진다.

```csharp
ask = ask with { Partner = peer.Id };       // 이 일은 peer에게 기댄다. 신뢰가 점수에 더해진다.
peer.AdvanceTo(3);
host.AdvanceTo(3);
peer.TryFail(peer.CurrentToken, "dropped"); // 맡고도 끝내지 못했다.
host.ObserveDeed(1, peer.LastDeed!, 80);    // Broken. 신뢰가 80 내려가려다 0에서 멈추고, deliver/order:12의 다툼이 열린다.
```

- `LastDeed`는 그 NPC가 가장 최근에 끝낸 일이다. 키트만 만들 수 있으므로 "했다"는 말과 구별된다. 결과를 알게 된 NPC에게만, 그 NPC의 새 사건 순번으로 넘긴다. 넘기지 않으면 모르는 일이다. `importance`는 그 NPC에게 중요한 정도이고 1~100이다.
- 내가 부탁한 일을 상대가 끝냈으면 `Kept`로 신뢰가 `importance`만큼 오른다. 맡고도 끝내지 않았으면 `Broken`으로 그만큼 내려가고 다툼이 열린다. 다툼이 있는 상대가 **같은 행동을 같은 대상에** 스스로, 또는 내 부탁으로 끝내면 `Repaired`다. 가장 오래된 다툼 하나가 닫히고 그때 잃은 신뢰만 돌아온다.
- 나머지는 `None`이고 아무것도 바뀌지 않는다. 다른 NPC, 다른 행동이나 대상, 제삼자의 부탁으로 한 일, 이미 본 결과, 그 상대에게서 마지막으로 본 것보다 오래된 결과다. 사과는 `Observe`로 기억할 수 있지만 다툼을 닫지 못하고, 다툼의 순번을 `resolves`로 넘기면 예외가 난다.
- 후보의 `Partner`에 함께할 NPC를 적으면 그 상대에 대한 신뢰에서 기본값을 뺀 값이 `Score.Bond`로 더해진다. 다툼이 열려 있고 합계가 0 이하이면 `conflict`로 제외한다. 다툼이 있는 상대가 `Ask`로 부탁해도 같은 기준으로 거절한다. 그래서 지난 신뢰가 두텁거나 일이 정말 급하면 다투는 중에도 돕는다.
- 다른 NPC나 플레이어의 명령은 다툼의 영향을 받지 않는다. 게임의 `Block`, `Refuse`, `valid`는 언제나 먼저다. 관계는 한 방향이라 상대의 신뢰는 그대로다.
- 상대의 책임이 아닌 취소, 이를테면 컷신의 `Stop`이나 남이 먼저 끝내 없어진 일은 넘기지 않는다. 키트는 완료되지 않은 이유를 구분하지 않는다.
- 같은 상대의 결과는 끝난 순서대로 넘긴다. `LastDeed`는 저장하지 않으므로 저장하기 전에 넘기고, 불러온 뒤에는 이전 세계의 `Deed`를 버린다. 한 번의 `AdvanceTo`에서 진행 중인 일과 중단한 일이 함께 기한을 넘기면 늦게 끝난 하나만 남는다.
- 어긴 쪽이 스스로 만회하게 하려면 그 NPC에게도 자신의 실패를 `Observe`로 알리고, 같은 행동과 대상의 후보에 그 사건을 `Incident`로 붙인다. 성향에 따라 나서지 않을 수 있다. `WorkBoard`를 공유하면 만회하는 동안 다른 NPC가 같은 일을 맡지 않는다.

[카페](../samples/Ports/Cafe/Program.cs)의 우유 상자, [생활](../samples/Ports/Life/Program.cs)의 화분 나르기, [RPG](../samples/Ports/Rpg/Program.cs)의 열린 측면이 실행 예제다.

### 직접 겪은 결과에서 배우기

일이 실제로 끝난 뒤 얼마나 잘됐는지만 알려 주면, NPC가 다음에 같은 상황에서 그 일을 더 찾거나 피한다. 사건이 일지에서 사라진 뒤에도 남는다. 이 기능도 소스 빌드에만 있다.

```csharp
using var mage = new NpcAgent("mage");
var fire = new Opportunity("fire", "drake:1", new Goal("win", 0), _ => Evaluation.Allow(55, "in range"),
    new ActionPolicy(Duration: 1) { Teaches = "fire:drake" });
mage.Pursue(new[] { fire }, _ => true);
mage.AdvanceTo(1);
if (mage.TryComplete(mage.CurrentToken, _ => true))
    mage.LearnFrom(mage.LastDeed!, -60); // 맞았지만 드레이크가 회복했다. fire:drake의 경향이 -15가 된다.
```

- `ActionPolicy.Teaches`에는 경험을 쌓을 상황의 이름을 적는다. `fire:drake`와 `fire:wolf`처럼 나누면 서로 섞이지 않는다. 이름은 진행 중인 일과 함께 저장되므로 결과는 언제나 그 일을 시작한 상황에 남는다.
- `LearnFrom(deed, result)`의 `result`는 0을 제외한 −100~100이다. 점수를 얼마나 바꿀지가 아니라 결과가 어땠는지를 적는다. 경향은 결과까지 남은 거리의 1/4만큼(올림) 움직인다. 같은 결과가 되풀이되면 굳어지고, 반대 결과가 나오면 빠르게 돌아선다. 총점에는 `Score.Lesson`으로 더해진다.
- 일이 끝난 직후, 다른 일을 시작하거나 재개하거나 저장하기 전에 넘긴다. 그 뒤에 시작하거나 재개한 일이 있으면 다시 멈춰 두었더라도 늦은 결과로 보고 받지 않는다. 그 전부터 멈춰 있던 일은 상관없다. 취소와 기한 만료, `valid`가 거부해 끝난 일, 재시도 중인 일, 이미 배운 일, 다른 NPC의 일, 불러오기 전의 `Deed`는 `false`이고 아무것도 바뀌지 않는다. 최종 실패에는 음수만 받으며, 덜 나쁜 실패였더라도 경향이 올라가지는 않는다. `TryFail`에 적는 사유는 배우는 데 영향을 주지 않는다.
- 게임의 `Block`, `Refuse`, `valid`, 예약이 먼저다. 경험은 플레이어나 다른 NPC의 명령을 따를지에 영향을 주지 않는다. 다툼 중인 상대의 부탁을 `conflict`로 거절할지 정할 때도 경향을 빼고 계산한다. 요청 없이 스스로 고르거나 `Incident`에 나설 때는 경향도 총점에 들어간다.
- 경향은 시간만으로 약해지지 않는다. 피하게 된 일은 대안이 막히거나 더 나빠지거나 명령을 받아 다시 해 볼 때 바뀐다. 시간이 지나면 잊어야 하는 보정에는 기존 `Learn`을 쓴다. [여러 단계 계획](#여러-단계를-스스로-이어-가기)의 경로는 `Cost`로 고르므로 경향이 경로를 바꾸지는 않는다.
- NPC마다 상황 64개까지 기억하고, 넘으면 가장 오래전에 배운 것부터 버린다. `Lessons`로 읽을 수 있다.

[카페](../samples/Ports/Cafe/Program.cs)의 낡은 그라인더, [생활](../samples/Ports/Life/Program.cs)의 강 낚시, [RPG](../samples/Ports/Rpg/Program.cs)의 두 번째 드레이크가 실행 예제다.

### 다섯 기능을 한 번에 연결하기

위 기능을 함께 쓰는 새 게임은 `INpcWorld` 하나만 구현하고 NPC마다 `NpcDriver`를 만든다. 토큰, 완료와 효과의 순서, 한 번만 배우기, 재시도, 부탁 전달을 대신 처리한다. 내부에서는 지금까지 설명한 `NpcAgent` 호출을 그대로 쓰므로 직접 부르는 기존 코드는 바꾸지 않아도 된다. 이 기능도 소스 빌드에만 있다.

```csharp
using Npc.Autonomy;
using Npc.Decision;
using Npc.Execution;

var kitchen = new Kitchen();
using var cook = new NpcAgent("cook", new[] { new Need("food", Rise: 5) }, board: new WorkBoard());
var driver = new NpcDriver(cook, kitchen);
for (int tick = 0; tick <= 12; tick++) driver.Step(tick);

sealed class Kitchen : INpcWorld
{
    public int Soups, Meals;
    // 할 수 있는 일. 욕구, 계획, 사건, 상대, 학습은 필요한 후보에만 적는다.
    public IReadOnlyList<Opportunity> Options(NpcAgent npc) => new[] {
        new Opportunity("cook", "stove", new Goal("work", 0), _ => Evaluation.Allow(40, "order"),
            new ActionPolicy(2, Cooldown: 0) { Teaches = "cook:stove" }),
        new Opportunity("eat", "table", new Goal("work", 0), _ => Evaluation.Allow(10, "free"),
            new ActionPolicy(1, Cooldown: 0) { Serves = new Relief("food", 80) })
    };
    public IReadOnlyDictionary<string, int>? Facts(NpcAgent npc) => null;            // 계획에 쓸, 이 NPC가 아는 사실
    public bool Allows(NpcAgent npc, Activity job) => job.ActionId != "eat" || Soups > 0; // 마지막 허락
    public int Apply(NpcAgent npc, Deed deed)                                        // 확인된 효과. 한 번만 불린다.
    {
        if (deed.ActionId == "eat") { Soups--; Meals++; return 0; }
        Soups++;
        return 60; // 잘됐다. 0이면 배우지 않는다.
    }
}
```

| 게임이 하는 일 | 맡기는 일 |
| --- | --- |
| 매 틱 또는 상황이 바뀔 때 `Step(tick)`. NPC가 여럿이면 먼저 모두 `AdvanceTo(tick)` | 끝난 일의 완료와 효과, 재시도, 유지·전환·복귀 |
| 본 일을 `driver.Agent.Observe`로 전달 | 사건 하나에 한 번만 나서기 |
| 애니메이션이나 도착 콜백으로 끝내려면 `finishOnTime: false`로 만들고, 시작할 때 읽어 둔 토큰으로 `TryFinish(token)` | 늦거나 중복된 콜백 거부 |
| 중간에 실패하면 `TryFail(token, reason)` | 재시도가 남았으면 `Step`에서 다시 시작, 없으면 `Failed`로 `Apply` |
| 동의를 받으면 `TryApprove(token)`, 거절하면 `driver.Agent.TryCancel(token)` | 동의 전에는 실행하지 않기 |
| 부탁하는 후보에 `Asks = new Errand(상대, 행동, 대상)`. 후보의 `TargetId`는 상대의 ID | 때가 되면 `Ask`로 전달하고 답을 `LastAnswer`에 남기기 |
| `Apply`에서 `deed.RequesterId`가 부탁한 NPC이고 그가 결과를 알 수 있으면 그 NPC의 `ObserveDeed` 호출 | 신뢰와 다툼 |

- `Apply`만 세계를 바꾼다. 나머지 셋은 아직 시작하지 않은 일에도 여러 번 불린다. 콜백 안에서 같은 창구를 다시 부르면 예외가 난다.
- `Apply`는 확인된 완료와 최종 실패에만 불린다. 취소, 기한 만료, `Allows`의 거부에는 불리지 않으며 그 결과는 `Agent.LastDeed`에서 읽는다. `Apply`가 예외를 내도 그 일은 이미 끝났으므로 효과를 되풀이하지 않는다. 세계를 바꾸기 전에 예외가 날 만한 검사를 마친다.
- 하던 일은 끝날 때까지 `Options`에 남긴다. 때가 됐거나 실패를 알렸거나 재시도할 차례인데 목록에 없으면 `not_offered`로 취소한다. `Allows`가 막는 일의 실패를 `TryFail`로 알리면 `invalid`로 취소된다. 두 경우 모두 실패로 치지 않으므로 효과, 학습, 재시도가 없다. 실제 실패라면 세계를 바꾸기 전에 `TryFail`을 먼저 부르고 결과는 `Apply`에서 적용한다. 한 NPC의 일은 창구 하나로만 끝낸다.
- `Asks`의 행동과 대상은 부탁이 전달될 때 `Options`에서 다시 읽는다. 말하러 가는 사이에 대상이 바뀔 수 있는 게임은 `ask:order:12`처럼 후보 ID에 대상을 넣는다. 상대의 후보와 허락도 같은 `INpcWorld`가 답한다.
- `Step` 한 번에 일 하나를 끝낸다. 시간을 크게 건너뛰면 그 사이의 일은 하나만 처리된다.
- 플레이어의 명령은 기존 `Decide`와 `TryStart`로 시작하고 `Step`이 끝낸다. 시작하지 못했으면 `Agent.Invalidate()`로 명령을 비워야 스스로 하는 일을 다시 고른다.
- 창구에는 저장할 상태가 없다. `Step` 사이에 `Agent.Capture`로 저장하고, 복원한 `NpcAgent`로 창구를 새로 만든다.

[카페](../samples/Ports/Cafe/Program.cs)의 `WholeShift`, [생활](../samples/Ports/Life/Program.cs)의 `HarvestDay`, 애니메이션 콜백을 쓰는 [RPG](../samples/Ports/Rpg/Program.cs)의 `LastGate`, [리듬](../samples/Ports/Rhythm/Program.cs)의 `Encore`가 다섯 기능을 한 세계에서 함께 쓰는 실행 예제다. 나머지 세 게임은 부탁과 학습 없이 욕구, 여러 단계 계획, 나서기, 재시도를 함께 쓴다.

| 장면 | 계획과 복구 | 욕구 | 나설 일과 거부권 |
| --- | --- | --- | --- |
| [생존](../samples/Ports/Survival/Program.cs) `StormNight` | 폭풍 전에 지붕 고치기. 천을 잃으면 갈대를 엮고, 돌풍에 찢기면 다시 한다. | 추위 | 바깥의 낯선 사람. 플레이어가 막을 수 있다. |
| [전략](../samples/Ports/Strategy/Program.cs) `SupplyLine` | 한 턴씩 보급 두 번. 다리가 무너지면 정찰하고 여울로 건넌다. | 사기 | 물에 잠긴 마을. 장군의 명령이 있어야 한다. |
| [스포츠](../samples/Ports/Sports/Program.cs) `FinalQuarter` | 공격 두 번. 길이 막히면 스크린을 서고, 빗나가면 다시 쏜다. 애니메이션 콜백으로 끝낸다. | 호흡 | 다친 동료의 자리. 감독이 허락해야 한다. |

세 장면 모두 거절당한 경우, 일을 보지 못한 경우, 덜 급해서 하던 계획부터 마치는 경우를 비교한다. 매 틱 저장하고 불러와도 결과와 효과의 횟수가 같고, 끝난 토큰과 불러오기 전의 승인은 거부된다.

## 3. 왜 그 행동을 골랐는지 읽기

`Goal`의 유효 구간은 `StartsAt <= tick < Until`이다. 기한이 없으면 종료 시각을 생략한다. 한 번에 여러 틱이 지나도 승인 대기, 실행, 재시도, 일시정지 중인 일을 기한에 취소한다. 쿨다운도 그 시점부터 센다. 대상의 소멸이나 우선순위 변경은 게임이 `valid`, `Invalidate`, `TryCancel`로 알린다.

```text
총점 = 규칙 점수 + 목표 우선순위 + 개인 선호 + 경험 보정 + 스스로 세운 목표의 욕구 + 나설 사건의 중요도 + 함께할 상대에 대한 신뢰 + 직접 겪은 결과의 경향 + 성격
```

성격은 [Persona](social.md#한-번-적은-성격으로-행동하고-말하게-할-때)를 넣은 NPC에게만 더한다. 저장본에 들어가지 않으므로 복원한 뒤 다시 넣는다.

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

1.0은 0.5.0과 같은 `AgentSnapshot` 스키마 2로 저장한다. 비어 있어도 `Preferences`와 `Recollections`는 빈 사전으로 기록한다. `LastSpokeAt`은 마지막 언급 시각이며 처음에는 null이다. 대사를 만들던 요청과 캐시는 저장하지 않는다. 0.4.0의 스키마 1은 기존 데이터를 유지하고 장기 기록은 빈 상태로 불러온다. 다시 저장하면 0.4.0에서 열 수 없으므로 원본을 보관한다. 욕구가 있거나, 이미 나선 사건을 기억하거나, `ObserveDeed`로 상대와의 이력이 생겼거나, `LearnFrom`으로 배운 것이 있거나, 자기 동기로 한 말을 기억하거나, 진행 중이거나 중단한 일에 `Serves`나 `Teaches`가 있는 NPC만 스키마 3으로 저장하며 `Needs`와 `CurrentGoal`, `HandledEvents`, `Bonds`, `Lessons`, `UsedMotives`가 값을 가진다. 욕구 설정과 현재 값이 함께 들어 있어 복원할 때 다시 넘기지 않는다. `HandledEvents`에는 일지에 남아 있는 사건만 있다. 나서는 중인 일에는 `CauseEventId`가 함께 저장되고, 원인이 일지에 열려 있지 않으면 복원을 거부한다. `Goal.Aim`으로 찾은 경로는 저장하지 않고 불러온 뒤 관찰한 사실에서 다시 찾는다. 1.0.0은 스키마 3을 거부한다. 모두 없으면 계속 스키마 2이고 이전 저장도 그대로 읽는다. 다만 JSON의 모양은 빌드마다 다르다. System.Text.Json의 기본 설정에서 개별 모듈은 이 여섯 필드를 생략하지만, 단일 DLL은 `"Needs":null`부터 `"UsedMotives":null`까지 모두 `null`로 적는다. 두 모양 모두 읽을 수 있다. 저장 파일을 글자 단위로 비교하거나 필드가 없는지 검사하지 않는다. 기존 0.3의 `Checkpoint<T>` 저장에는 그 API를 유지한다. 게임이 가진 기존 도메인 데이터를 통합 스냅샷으로 자동 변환하지 않는다.

이 빌드로 처음 저장하기 전에 `v1.0.0`의 원본을 따로 보관하고, 스키마 3을 만드는 기능은 별도 슬롯에서 쓴다. 스키마 번호를 낮추지 않는다. 공개판에서도 열 수 있는 저장인지는 `FindV100Losses()`로 확인한다. [되돌아가는 방법과 실제 공개 DLL로 확인한 결과](release-1.0.1.md#공개판으로-돌아갈-수-있게-해-두기)를 참고한다. 번호와 내용이 맞지 않는 저장은 거부한다. 1.0.1 전의 소스 빌드가 스키마 2에 `Serves`만 적은 저장은 예외로 읽고, 일이 남아 있을 때 다시 저장하면 3이 된다.

### 한 슬롯에 함께 저장할 것

`AgentSnapshot`은 NPC 한 명의 상태일 뿐이다. 쓰는 기능에 따라 아래 항목을 **같은 시점에 한 파일이나 한 묶음으로** 저장한다. 일부만 바꿔 끼우지 않는다. 슬롯마다 게임 ID나 슬롯 ID도 확인한다.

| 저장할 것 | 불러온 뒤 게임이 할 일 |
| --- | --- |
| 세계 상태, 시각, 마지막 사건 순번, 이미 준 보상 | 먼저 복원한다. 사건 순번이 되돌아가면 새 사건을 이미 본 것으로 무시한다. |
| 모든 NPC의 `Capture` | 새 `WorkBoard`에 모두 복원한다. 하나라도 거부되면 전체를 버리고 실행 중인 세계를 유지한다. |
| `SharedAgenda.Capture()`의 일정, 초대, 합류 요청 | 답하지 않은 초대와 요청을 화면에 다시 띄운다. 답이 없으면 동의한 것이 아니다. |
| `PromiseBook.Capture()`의 제안과 약속 | 일정과 NPC를 복원한 뒤 `Restore(saved, agenda, workers)`로 잇는다. 제안(`Countered`)은 아직 약속이 아니므로 다시 보여 준다. 예약이나 하는 일이 다르면 `InvalidDataException`이다. |
| 상대별 `Conversation.Capture()`, `WakeSchedule.Capture()` | 같은 참여자와 시각으로 복원한다. |
| 쓰고 있다면 NPC별 `StrategyMemory.Capture()` | 같은 게임과 NPC의 ID로 복원한다. 복원 실패 시 거절 기록을 확인할 때까지 해당 재제안을 보류한다. |
| 게임이 낸 부탁 표처럼 답을 기다리는 화면 상태 | 표를 새로 만들어 이전 화면의 답을 거절한다. |

저장되지 않아 게임이 다시 준비할 것도 있다.

- **토큰.** 진행, 중단, 재시도, 동의 대기는 이어지지만 토큰은 새로 나온다. 애니메이션과 버튼을 `CurrentToken`, `SuspendedToken`에 다시 연결한다. 동의 대기 중이던 일은 다시 묻고, 받은 뒤에만 `TryApprove`를 부른다.
- **결과의 증거.** `LastDeed`는 저장되지 않는다. 끝난 일을 `PromiseBook.Settle`, `ObserveDeed`, `LearnFrom`으로 모두 정산한 뒤 저장한다.
- **성격과 규칙.** `Persona`, 후보와 평가 함수, 이름표는 게임 자료에서 다시 넣는다. `Persona`는 첫 판단 전에 넣는다.
- **만들던 대사.** 요청, 예측, 캐시는 사라진다. 이전 `SpeechTurn`은 복원한 NPC가 표시하지 않는다.

단일 DLL에서 `new MemoryJournal()`의 실제 용량은 64이고 `new TrustMap()`의 기본 신뢰도는 50이다. 1.0.0의 생성자 메타데이터에는 두 선택 인수의 생략 표식으로 `int.MinValue`가 보인다. 에디터 등에서 리플렉션으로 기본 설정을 채우는 경우 인스턴스의 `Capacity`와 `Initial`을 사용한다. 생략 표식을 저장하지 않는다. Unity에서 Newtonsoft.Json이 잘못된 용량을 가진 저장을 읽을 때 생성자 예외가 `TargetInvocationException`으로 감싸질 수 있다.

## 5. 이식 결과를 직접 확인하기

[검증 기록](verification-1.0.md)에 실행 명령과 수치가 있다. 각 예제의 `Main`은 게임을 실행한다. `Duties`는 [공통 이식 검사](../verification/PortScenarios.cs)를 위해 게임의 업무 둘을 제공한다. 실제 게임은 이 검사 함수를 구현하지 않아도 된다. 예제의 [PortSave](../verification/PortSave.cs)는 호스트의 직렬화 코드다. [PartnerScenarios](../verification/PartnerScenarios.cs)는 같은 두 업무로 [부탁을 지나친 다음 날](social.md#부탁을-지나친-상대-대신-다른-사람을-찾게-할-때)을 검사한다. `SaveVersions`는 두 업무를 진행, 중단, 재시도, 동의 대기에서 저장하고 이전 번호의 저장, 맞지 않는 번호, 다른 주인을 검사한다. 장르 검사는 게임마다 `SAVE_VERSION_PASS` 1건, `PRIORITY_PASS` 1건, 성격이 다른 `PERSONA_PASS` 2건, `DRIVER_PASS` 6건 이상, `PARTNER_PASS` 1건, `STRATEGY_PASS` 1건, `AFFORD_PASS` 1건, `FOLLOW_PASS` 1건, `REUSE_PASS` 1건, `PLAN_PASS` 1건, `RETRY_PASS` 1건이 없으면 실패한다. `RETRY_PASS`는 두 도구의 ID와 등록 순서를 바꾸고도 같은 선택을 하는지, 거절을 저장·복원한 뒤에는 다른 도구로 새 동의를 받아 끝내는지 확인한다. `PLAN_PASS`는 모델 호출 없이 세 단계를 새로 찾아 실행했는지 확인한다. `FOLLOW_PASS`와 `REUSE_PASS`는 정해 둔 답으로 실행 경로와 기억을 확인한 것이며 모델의 성공이 아니다.

| 시나리오 | 실제 상태와 판정 |
| --- | --- |
| [RPG](../samples/Ports/Rpg/Program.cs) | 부상자 우선 치료, 동료의 선점, 같은 명령에 수락과 동행 제안 |
| [카페 경영](../samples/Ports/Cafe/Program.cs) | 주문 피크, 직원 선호, 플레이어 선점, 동료 도움과 감정 감쇠, [우유를 맡긴 한 달](social.md#같은-경험이-한-달-뒤의-행동을-바꾸게-할-때) |
| [생존](../samples/Ports/Survival/Program.cs) | 오염된 물 거절, 펌프 양보, 지난 위험에 따른 우회 |
| [전략](../samples/Ports/Strategy/Program.cs) | 방어와 보급 분담, 복원 후 중복 완료 방지 |
| [생활](../samples/Ports/Life/Program.cs) | 빌린 사람과 목격자의 차이, 한 번만 보답 |
| [스포츠](../samples/Ports/Sports/Program.cs) | 공 추격과 공간 수비 분담, 중단 중 기한 만료, 재개 후 늦은 콜백 차단 |
| [리듬](../samples/Ports/Rhythm/Program.cs) | 같은 악보에서 실제 입력 오차에 따라 두 연주자가 다음 마디의 파트를 바꾼다. 마디 사이에서 저장하고 불러온다. [후렴을 맡긴 한 달](social.md#같은-경험이-한-달-뒤의-행동을-바꾸게-할-때)도 있다. |

리듬 예제는 `dotnet pack src/Npc.Autonomy -c Release`로 로컬 패키지를 만든 뒤 `dotnet run --project samples/Ports/Rhythm -c Release`로 실행한다. `melody`는 60ms, `pulse`는 120ms까지 허용한다. 첫 연주자가 90ms 늦는 경우와 20ms 늦는 경우를 비교한다. 키트는 판정 결과를 입력받아 `Learn`으로 점수를 바꾼다.
