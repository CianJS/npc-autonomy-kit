# 1.0 공동 일정과 현장 반응

[여관 예제](../samples/Conversation/SocialScene.cs) · [자기 일정 예제](../samples/Conversation/OwnPlanScene.cs) · [게임 연결](ports.md) · [생성 대화](conversation.md) · [장르별 검증](../verification/PortScenarios.cs)

[Ransuz Studio 영상의 동행 제안](https://www.youtube.com/watch?v=_ppkGKKm0Uo&t=0s)과 [한 연주에 시차를 두고 반응하는 장면](https://www.youtube.com/watch?v=_ppkGKKm0Uo&t=45s)에서 출발했다. 영상 속 두 사람은 모두 호의적이다. 여관 예제에서는 같은 소리를 듣고도 한 사람은 곡명을 묻고 다른 사람은 잠들고 싶어 하는 상황으로 응용했다. 아래 동의 절차, 발화 예산과 시간 처리 방식은 이 키트의 설계다.

## 실행하기

기존 `v1.0.0` 다운로드 파일에는 이 기능이 없다. 이 소스를 빌드한다. 같은 버전의 기존 NuGet 패키지가 캐시돼 있다면 별도 패키지 경로에서 확인하거나 새로 빌드한 DLL을 직접 참조한다.

```sh
dotnet build src/Npc.LocalLlm -c Release
dotnet run --project samples/Conversation -c Release -- --offline --social --verify
dotnet run --project samples/Conversation -c Release -- --offline --social --change --verify
dotnet run --project samples/Conversation -c Release -- --offline --own-plan --verify
```

`--offline`에서는 생성 요청이 0건이다. `--social`에서는 연우의 박수, 소담의 몸짓, 직원의 서빙과 동행 여부를, `--own-plan`에서는 [자기 일정을 지키는 누리](#자기-일정을-지키게-할-때)를 확인할 수 있다. 콘솔은 게임 상태를 설명한다. 대화 모델까지 사용하려면 [최초 설치](conversation.md)를 마친 뒤 Windows PowerShell 7에서 실행한다.

```powershell
./tools/Demo-Conversation.ps1 -Social -Threads 1 -Verify
./tools/Demo-Conversation.ps1 -Social -Change -Threads 2 -Verify
./tools/Demo-Conversation.ps1 -OwnPlan -Threads 1 -Verify
```

`-Change`는 플레이어가 다른 일을 택한 경우다. 게임에서는 이 값을 플레이어 입력으로 결정한다. 콘솔 검사는 각 답을 기다리지만 실제 게임은 [프레임마다 준비 여부만 확인](conversation.md#게임에-연결하기)한다.

## 일정과 약속 세우기

한 세계에서 [SharedAgenda](../src/Npc.Autonomy/SharedAgenda.cs) 하나를 공유한다. 활동 ID와 시간 단위는 게임이 정한다. 예를 들어 카페의 휴식 교대, 경기 뒤 합동 연습, 여관 마감 후 장보기에 같은 API를 쓸 수 있다.

혼자서라도 할 일은 `TryPlan`, 상대가 있어야 하는 일은 `TryInvite`로 만든다. 만든 사람이 주인이다. 손님이 모두 빠지면 둘의 차이가 드러난다.

```csharp
var agenda = new SharedAgenda();
agenda.TryPlan(1, "spa", "nuri", startsAt: 6, until: 16);                  // 누리는 다미가 빠져도 간다.
agenda.TryInviteGuest(1, "nuri", "dami");
agenda.TryRespond(1, "dami", accept: true);
agenda.TryInvite(2, "market", "doyun", startsAt: 6, until: 16, "player");  // 도윤은 플레이어가 빠지면 가지 않는다.
agenda.TryRespond(2, "player", accept: true);

agenda.TryWithdraw(1, "dami");
agenda.TryWithdraw(2, "player");
agenda.AdvanceTo(6);
bool spa = agenda.TryComplete(1, _ => true);     // true. 게임에서는 실제로 다녀왔는지 확인한다.
bool market = agenda.TryComplete(2, _ => true);  // false
```

순번은 두 함수가 함께 쓰며 양수로 계속 커져야 한다. 예약은 시작 시각을 포함하고 종료 시각을 제외한다. 주인의 다른 예약과 겹치면 두 함수 모두 false다.

`TryInviteGuest`는 다른 사람의 답을 그대로 두고 한 명을 더 부른다. 거절했거나 빠진 사람도 다시 부를 수 있다. `Guests`에는 거절한 사람과 답을 기다리는 사람도 남으므로 함께 가는지는 `Includes`로 확인한다. 약속은 수락한 손님이 한 명만 남아도 마칠 수 있다. 꼭 있어야 할 상대가 있다면 완료할 때 `Includes`로 확인한다.

## 함께하기로 한 일을 바꿀 때

1. 주인이 할 일을 고르면 `TryInvite(id, actionId, organizer, startsAt, until, guests)`로 본인의 시간을 먼저 확보한다.
2. 초대받은 사람별로 `TryRespond(id, guest, accept)`를 호출한다. 수락해야 그 사람의 시간도 예약된다. 이미 겹치는 약속이 있으면 수락할 수 없다.
3. 새 일정을 넣기 전에 `FindConflict(guest, start, end)`로 겹치는 약속을 확인한다. 여러 건이면 순번이 가장 작은 것을 돌려준다. `TryRequestChange`가 성공했을 때만 한 번 더 의견을 묻는다. 응답 전에는 자리를 유지하고 공동 완료를 보류한다.
4. `TryReconfirm(id, guest, keep)`로 기존 약속을 유지하거나 빠진다. 다시 묻지 않고 떠나려면 `TryWithdraw`를 쓴다. 마지막 손님이 빠져도 주인 자신의 일정은 남는다. 전체 취소는 `TryCancel`이다.
5. 게임 시각에 맞춰 `AdvanceTo`를 호출한다. 해당 시간대에 수락한 동행자가 있고 게임이 실제 참여와 성공을 확인한 경우에만 `TryComplete`가 한 번 성공한다. `TryPlan`으로 세운 일정은 동행자가 없거나 아직 답을 기다리는 중이어도 마칠 수 있다. 검증 함수는 읽기만 하고 그 뒤에 보상과 기억을 반영한다. 마친 일정은 바로, 마치지 않은 일정은 `until` 시각에 사라진다. 그래서 `TryComplete`는 함께한 사람의 행동이 모두 끝난 뒤, `until`이 되기 전에 부른다.

예약만으로 NPC나 플레이어가 움직이지는 않는다. 시작 시각이 되면 게임이 그 활동을 `Pursue` 후보로 주고([예제](../samples/Conversation/OwnPlanScene.cs)의 `Live`), 먼저 마친 사람에게는 일정이 남아 있어도 다시 주지 않는다. `TryInvite`로 만든 약속(`GuestsOptional`이 false)은 함께 갈 손님이 있을 때만 주고, 깨졌으면 `TryCancel`로 지운다. 이동, 경로, 공유 자원, 취소에 대한 감정도 게임이 정한다. 약속을 기억해야 한다면 당사자에게만 사건을 전달하고 이행 또는 취소 시 원래 사건을 해결한다.

## 자기 일정을 지키게 할 때

저녁에 온천에 가려는 누리에게 플레이어 민호가 창고 일을 부탁한다. 누리는 한 번 거절하고, 다시 부탁하면 온천을 포기하고 따라간다. 화가 났거나 민호를 믿지 못하면 몇 번을 불러도 거절한다. 함께 가기로 한 다미만 데려가면 누리는 말리지 않고 혼자라도 간다. 영상에서 [일정의 주인이 한 번 이의를 낸 뒤 따르는 장면](https://www.youtube.com/watch?v=_ppkGKKm0Uo&t=21s)과 [화가 나 부탁을 거절하고 혼자 가는 장면](https://www.youtube.com/watch?v=o2kBd_mWFJk&t=86s)을 여관에 맞게 바꿨다.

이렇게 주인이 자기 일정을 들어 한 번 거절하는 것이 이의다. 키트는 이의를 냈다는 사실만 `Insisted`로 일정에 남긴다. 무엇에 이의를 내고 누구를 끝까지 거절할지는 게임의 규칙이 정한다. 아래는 [예제](../samples/Conversation/OwnPlanScene.cs)의 `Order`다. 거절할지 먼저 정하고 따라나설 때만 하던 일을 멈추므로, 쉬는 중에도 일하는 중에도 온천에 가는 중에도 이대로 쓴다.

```csharp
// 민호가 창고 일을 부탁한다. 따라나서면 null, 아니면 따라나서지 않은 이유다.
string? Order(NpcAgent npc, SharedAgenda agenda)
{
    if (npc.Execution.Current?.ActionId == "storage") return "busy";   // 이미 하는 일을 또 부탁하면 이의도 횟수도 쓰지 않는다.
    long until = npc.Tick + Errand;
    var own = agenda.Capture().Activities.FirstOrDefault(a => a.Organizer == npc.Id && !a.Insisted
        && a.StartsAt < until && npc.Tick < a.Until);
    string? refusal = Grudge(npc) ?? (own != null ? "own_plan" : null);
    if (refusal != null)
    {
        // 거절할 때는 하던 일을 건드리지 않는다.
        if (refusal == "own_plan") agenda.TryMarkInsisted(own!.Id, npc.Id);
        CountRefusal(npc);
        return refusal;
    }

    // 일하는 중에는 새 일을 맡을 수 없으므로 하던 일을 멈춘다. 멈춰 둘 자리는 하나라서 전에 멈춘 일은 거둔다.
    if (npc.Execution.Current is { Phase: ActionPhase.Running }) npc.TryCancel(npc.SuspendedToken, "ordered");
    bool paused = npc.TryPause(npc.CurrentToken);
    var storage = new Opportunity("storage", null, new("order", 0), _ => Evaluation.Allow(50, "agreed"), new ActionPolicy(Errand));
    var plan = npc.Decide(new[] { storage }, request: "storage", requester: Player);
    if (!npc.TryStart(plan, _ => true))
    {
        npc.Invalidate();   // 시작하지 못한 부탁을 비워야 다음 일을 고를 수 있다.
        if (paused) npc.TryResume(npc.SuspendedToken, _ => true);
        if (plan.Decision.Command == CommandResult.Refused) CountRefusal(npc);   // 다투는 사이라 키트가 conflict로 거절했다.
        return plan.Decision.Command == CommandResult.Accepted ? "invalid" : plan.Decision.Reason;
    }

    // 따라나선 뒤에 멈춘 일과 겹친 일정을 비운다. 손님이면 자기만 빠지고 주인이면 일정을 없앤다.
    npc.TryCancel(npc.SuspendedToken, "ordered");
    while (agenda.FindConflict(npc.Id, npc.Tick, until) is { } missed)
        if (!agenda.TryWithdraw(missed.Id, npc.Id)) agenda.TryCancel(missed.Id);
    return null;
}
```

`Errand`는 창고 일에 걸리는 시간이다. `Grudge`는 끝까지 거절할 이유를 돌려주고(없으면 null) `CountRefusal`은 거절 횟수를 센다. 두 함수도 예제에 있다. 게임에서는 `_ => true` 자리에 검증 함수를 넣는다. 검증에 걸리면 하던 일로 돌아가고 `invalid`를 돌려준다.

- 거절하면 하던 일과 멈춰 둔 일이 그대로 이어지고, 따라나서면 둘 다 취소된다. 잃으면 안 되는 일이 있을 때는 `Order`의 `refusal`에서 `own_plan`보다 먼저 거절할 이유를 넣는다. `Grudge`에 넣으면 합류까지 거절한다.
- 승인이나 재시도를 기다리는 일은 멈출 수 없다. 거절할 이유가 없는데 그런 일을 하는 중이거나, 이미 창고 일을 하는 중이면 `busy`가 돌아온다. 거절이 아니므로 횟수로 세지 않고 나중에 다시 묻는다.
- 창고가 잠겨 있는 것처럼 할 수 없는 부탁은 `Order`를 부르기 전에 거른다. 거르지 않으면 한 번뿐인 이의를 헛되이 쓴다.
- 자기 몫을 먼저 마치고 일행을 기다리는 사람에게는 그 일정이 사라진 뒤에 `Order`를 부른다. 바로 부르면 주인은 이미 다녀온 일정을 들어 거절한다. 따라나서면 주인의 일정은 지워지고 손님은 동행에서 빠져, 함께 다녀온 일로 남지 않는다.
- 이의는 주인만 낼 수 있다. 규칙에서 `Organizer`를 확인하지 않으면 손님은 적을 곳이 없어 끝없이 거절한다. 떠나려는 손님에게 한 번 되묻는 일은 `TryRequestChange`가 맡는다.
- 이의는 일정마다 한 번이며 누가 부탁했는지는 구분하지 않는다. 다른 사람이 먼저 부탁했다면 민호의 첫 부탁에 바로 따라간다.
- 따라나서지 못하고 하던 일로 돌아가면 전에 멈춰 둔 일은 취소되고 `CurrentToken`이 바뀐다. 부탁한 사람과 다투는 중이라 키트가 `conflict`로 거절할 때도 그렇다. 도착이나 애니메이션 콜백으로 끝내는 일에는 새 토큰을 넘긴다.
- `NpcDriver`를 쓰면 창고 일을 `Options`에도 늘 넣는다. 목록에 없으면 끝나는 순간 취소된다. 부탁받지 않았을 때 스스로 고르지 않도록, 평가 함수는 `input.RequestedId`가 `"storage"`가 아니면 `Evaluation.Block("not_asked")`를 돌려준다.
- 다른 NPC가 부탁할 때는 `Order`, `Grudge`, `CountRefusal`의 `Player`를 모두 부탁한 NPC의 ID로 바꾼다. 횟수를 세는 키도 `refused:doyun`처럼 사람마다 나눈다. 한 키에 두 사람을 적으면 `Remember`가 예외를 낸다.
- `Ask`로도 부탁할 수 있지만 상대가 쉬고 있을 때만 평가 함수가 불리고, 하던 일이나 멈춰 둔 일이 있으면 `Busy`가 돌아온다. 거절은 평가 함수가 정하며, 부탁한 NPC의 ID는 그 안에서 `npc.Execution.Pending?.RequesterId`로 읽는다. 답의 `Plan?.Decision.Reason`이 `own_plan`이면 이의를 적고, `Status`가 `Accepted`이면 `Order`처럼 겹친 일정을 비운다. 적지 않으면 같은 부탁을 계속 거절하고, 비우지 않으면 부탁받은 일을 마친 뒤 온천에도 간다. 평가 함수는 한 번 판단하는 동안 여러 번 불릴 수 있으므로 그 안에서 이의를 적지 않는다.
- 거절하는 말을 모델에 맡기려면 `WhileWorking`을 켠 장면으로 `TryBeginSpeech`를 부른다. 비질을 멈추고 온천에 가는 중처럼 멈춰 둔 일이 있거나, 승인·재시도를 기다리거나, 다른 말을 만드는 중이면 null이 돌아온다. 그때는 예제의 화가 난 날처럼 미리 써 둔 문장을 보여 준다. 부탁을 `Hear`로 넣고 장면의 `RequestOutcome`에 `Refused`를, `Intent`에 거절하는 일과 이유를 함께 적는다. 부탁도 “지금 출발하자.”보다 “창고 정리하러 같이 가요.”처럼 무엇을 하자는지 드러나야 한다. 모호하면 작은 모델이 가려던 곳에 못 간다고 뒤집어 말하기도 하고, 핵심어 검사로는 이를 걸러 내지 못한다. 횟수처럼 틀리면 안 되는 말은 게임이 직접 쓴다.

## 초대받지 않은 사람이 따라올 때

합류는 주인이 정한다. `TryRequestJoin(id, guest)`로 청하면 `JoinRequested`로 남고 `TryAnswerJoin(id, organizer, guest, accept)`로 주인만 답한다. 답하기 전에는 동행이 아니고 시간도 묶이지 않는다. 거절당한 뒤에도 다시 청할 수 있다. 예제는 거절할 때마다 같은 키로 `Remember`를 호출한다. 그래서 저장하고 불러온 뒤에도 횟수가 이어진다.

- 주인이 플레이어라면 답은 나중에 와도 된다. 요청은 일정과 함께 저장된다. `Capture().Activities`에서 플레이어가 주인인 일정의 `JoinRequested`를 찾아 보여 준다.
- 겹침은 자리를 확정할 때만 본다. 청한 사람에게 다른 약속이 생겼다면 `accept: true`인 `TryAnswerJoin`은 false이고 요청은 남는다. 청한 사람이 마음을 바꾸면 `TryWithdraw`로 거둔다.
- 합류를 이미 청한 사람에게는 `TryInviteGuest`가 false다. 초대와 수락을 버튼 하나로 처리하려면 `agenda.TryInviteGuest(id, organizer, guest) || agenda.TryAnswerJoin(id, organizer, guest, accept: true)`로 쓴다.
- `Declined`는 본인의 거절, 주인의 거절, 이탈을 구분하지 않는다. 구분이 필요하면 게임이 기억으로 남긴다.

## 같은 사건을 본 인물마다 다른 반응 주기

[ReactionScene](../src/Npc.Autonomy/ReactionScene.cs)은 하나의 사건이 끝날 때까지 유지한다. 같은 사건에는 세계 전체에서 같은 양의 순번을 사용한다. 인지한 사람에게만 `Observe` 또는 `Remember`로 전달하고, 각 인물에 대해 `Consider`를 한 번 호출한다. 현재 일지에 남아 있는 직접 경험과 목격만 인정한다. 소문, 학습 피드백, 만료되거나 해결된 사건은 제외한다.

- 게임이 허용한 각 `Reaction`의 점수에 같은 ID의 개인 선호를 더한다. 피로, 관계, 주변 상황은 게임이 기본 점수에 넣을 수 있다. 최고점이 0 이하면 무반응이다. 점수가 같으면 ID의 서수 순으로 고른다.
- 선택된 표정이나 몸짓은 즉시 적용한다. 발화 가능한 반응에만 `MaySpeak`를 켠다. 바쁜 인물에게 몸짓만 허용하려면 이 값을 끈다. `maxSpeakers`는 기본 1명이며 0이면 몸짓만 처리한다.
- 관찰자를 모두 등록한 뒤 `NextSpeaker(position)`을 호출한다. 세계 시계가 멈춰도 연주나 연출의 경과 시간을 쓸 수 있다. 진행값은 감소할 수 없다. `spacing`은 발화를 시작한 두 시점 사이의 최소 간격이다. 앞선 턴이 처리될 때까지 다음 사람을 기다린다.
- 현재 발언자와 상대의 `Conversation`을 사용해 장면의 `TryBeginSpeech`를 호출한다. 혼잡하거나 대화할 수 없으면 그 차례를 건너뛴다. 같은 인물을 매 프레임 재시도하지 않는다. 일하며 말해도 된다면 `WhileWorking`을 켠다.
- 게임이 목격자에게 공개한 사실만 `SpeechScene.Situation`에 넣는다. `DescribeForSpeech`가 목격담을 직접 겪은 기억으로 바꾸지 않는다. `Ready.IsCompleted`가 참이면 해당 NPC의 `TryPresentSpeech`로 현재 상황과 활동을 다시 확인한다. 장면 종료·건너뛰기·불러오기 때 `Dispose`하면 이전 답이 대화 기록에 남지 않는다.

`SpeechFocus`는 한국어 핵심어(한글 음절·숫자·공백, 최대 16자), 문장 형식(`Mention`, `Question`, `Request`), 선택적인 1인칭 조건을 검사한다. 로컬 어댑터는 이때 한 문장, 최대 40토큰으로 제한한다. 게임은 대사의 목적을 지정하고 모델이 표현을 만든다. 예제는 질문에 곡명과 관련된 말이 있는지, 부탁에 소리를 낮추는 표현이 있는지도 검사한다. 형식과 핵심어만으로 의미나 자연스러움이 보장되지는 않는다. 실패한 답은 표시하지 않으며 행동 결정은 계속된다.

## 화면 밖 시간 진행

[WakeSchedule](../src/Npc.Autonomy/WakeSchedule.cs)에 각 NPC의 다음 변화 시각 하나를 등록한다. 새로 등록하면 이전 알람을 교체한다. 시각은 현재 처리 시각보다 뒤여야 한다. 같은 시각이면 인물 ID의 서수 순으로 처리한다.

```csharp
var wakes = new WakeSchedule();
wakes.Schedule("helper", 3);
wakes.Schedule("visitor", 3);

// 한 프레임에 한 건씩 처리하는 예다.
var arrivals = new List<WakeUp>();
wakes.AdvanceTo(30, 1, arrivals.Add);  // helper, 현재 처리 시각 3
wakes = WakeSchedule.Restore(wakes.Capture());
wakes.AdvanceTo(30, 1, arrivals.Add);  // visitor, 현재 처리 시각 30
```

실제 콜백은 알람의 시각까지 NPC와 관련 일정을 진행하고 도착·완료를 확인한 뒤 다음 알람을 등록한다. 콜백 전에 알람을 소비하므로 예외가 나도 자동 재실행하지 않는다. `NextTick`이 목표 시각 이하라면 다음 프레임에 같은 목표로 이어 간다. 처리되지 않은 알람보다 먼저 세계를 목표 시각까지 진행하면 도중에 끝나는 활동이나 약속을 놓칠 수 있다.

한 저장 슬롯에 세계 상태, 각 NPC, 진행 중인 대화 기록, `SharedAgenda.Capture()`와 `WakeSchedule.Capture()`를 함께 저장한다. 동일한 시점의 저장본으로 복원하고 현재 장면은 게임 상태에서 다시 만든다. 기존 `AgentSnapshot` 형식에는 필드를 추가하지 않았다.

## 저사양 설정과 측정

가장 가벼운 설정은 모델을 띄우지 않고 몸짓과 행동만 처리하는 것이다. 대화가 필요하면 같은 세계에서 `DialogueService` 한 개를 공유하고 전경 인물에게만 발화 기회를 준다. 예제는 두 반응을 비교하기 위해 연주당 두 명을 허용한다. 기본값은 한 명이다.

현재 도구는 [GPU 우선 실행과 부분 적재](gpu.md)를 지원한다. 아래 CPU 결과를 재현하려면 위 실행 명령에 `-GpuLayers 0`을 추가한다.

2026년 12월 22일 Windows x64, Ryzen 9 5900X에서 [기존 측정과 같은 모델과 서버](verification-speech.md)를 사용했다. GPU 레이어 0개, 추론 슬롯 한 개, CPU 마스크 1과 5를 사용했다. 표는 로컬에서 만든 NuGet 패키지 두 개를 별도 프로젝트에 설치한 뒤 발화를 시작해 표시할 때까지의 시간이다. 서버 시작은 제외했다. 각 설정에서 세 요청을 재시도 없이 표시했다.

| CPU 추론 | 곡명 질문 | 소리 조절 부탁 | 저장 후 약속 확인 | 서버 최대 작업 집합 |
| --- | ---: | ---: | ---: | ---: |
| 1스레드 | 4.816초 | 5.985초 | 7.159초 | 1,840.4 MiB |
| 2스레드 | 2.448초 | 3.120초 | 3.859초 | 1,840.7 MiB |

두 설정에서 연우는 “이 곡의 이름이 뭐예요?”, 소담은 “제가 잠을 편히 잘 수 있도록 여관 홀의 기타 소리를 조금만 낮춰 주실 수 있을까요?”, 도윤은 “민호야, 오늘 저녁에 야시장 가기로 했지?”라고 말했다. 도윤에게는 저장 후 복원된 약속을 공개했다. 야시장이라는 단어는 해당 기억에서만 제공했다.

소스에서 직접 실행한 같은 장면의 세 발화는 각각 5.78~9.05초와 2.52~3.80초였다. 실행마다 시간이 다르며 세 건은 속도 보장치로 쓸 수 없다. 12월 26일과 27일에 같은 설정으로 여러 번 잰 자기 일정 장면의 거절 한 건은 각각 7.50~8.86초와 3.85~4.90초였다. 별도 검사에서 8개 상황의 기존 생성 대화 23건도 두 설정 모두 통과했다. 중앙값은 1스레드 5.41초, 2스레드 2.87초였다. 실제 저사양 기기나 게임 전체의 메모리·프레임 속도는 측정하지 않았다.

카페, 생활, 리듬, RPG, 스포츠, 전략, 생존의 7개 독립 프로젝트가 .NET 10·11에서 단일 DLL과 모듈형 DLL로 총 28건을 통과했다. 장르마다 공통 소스와 DLL이 유지되는지 검사한다. Unity 6000.7.0f1 Windows 플레이어와 Godot 4.8 .NET에서도 이들 시나리오를 실행했다. 12월 26일에 자기 일정 시나리오를 더한 뒤 28건을 다시 실행해 모두 통과했다. Unity 플레이어에서도 통과했고 Godot에서는 아직 실행하지 않았다. [실제 모델을 연결한 두 엔진](../verification/EngineDialogueProbe.cs) 모두 손님의 말을 생성하는 동안 직원이 서빙을 끝냈고, 게임 스레드에서 응답을 표시할 수 있었다. 창을 열지 않아 화면과 애니메이션은 확인하지 않았다.

```sh
dotnet run --project verification/Soak -c Release -f net10.0 -- --social
```

[부하 검사](../verification/Soak/SocialLoad.cs)는 128명이 한 사건을 볼 때 기본 예산에서 모의 모델을 한 번만 호출하는지 확인한다. 별도로 128명에게 하루 3회씩 알람을 등록해 86,400틱을 순차 진행한 결과와 건너뛴 결과를 대조한다. 첫 8건 처리 후 JSON으로 저장·복원해도 48회에 걸쳐 384건이 순서까지 일치했다. 출력하는 `idle_bytes`와 `idle_ms`는 알람 도착 전 21,599틱 동안 호출 스레드에서 측정한 값이며 런타임의 코드 최적화 시점에 따라 달라진다.
