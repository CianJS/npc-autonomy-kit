# 1.0 공동 일정과 현장 반응

[여관 예제](../samples/Conversation/SocialScene.cs) · [자기 일정 예제](../samples/Conversation/OwnPlanScene.cs) · [게임 연결](ports.md) · [생성 대화](conversation.md) · [장르별 검증](../verification/PortScenarios.cs)

[Ransuz Studio 영상의 동행 제안](https://www.youtube.com/watch?v=_ppkGKKm0Uo&t=0s)과 [한 연주에 시차를 두고 반응하는 장면](https://www.youtube.com/watch?v=_ppkGKKm0Uo&t=45s)에서 출발했다. 영상 속 두 사람은 모두 호의적이다. 여관 예제에서는 같은 소리를 듣고도 한 사람은 곡명을 묻고 다른 사람은 잠들고 싶어 하는 상황으로 응용했다. 아래 동의 절차, 발화 예산과 시간 처리 방식은 이 키트의 설계다.

## 실행하기

기존 `v1.0.0` 다운로드 파일에는 이 기능이 없다. 이 소스를 빌드한다. 직접 만든 1.0.1 패키지는 다시 만들어도 번호가 같으므로, 이전 것이 캐시돼 있다면 별도 패키지 경로에서 확인하거나 새로 빌드한 DLL을 직접 참조한다.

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

이렇게 주인이 자기 일정을 들어 한 번 거절하는 것이 이의다. 키트는 이의를 냈다는 사실만 `Insisted`로 일정에 남긴다. 무엇에 이의를 내고 누구를 끝까지 거절할지는 게임의 규칙이 정한다. 아래는 [예제](../samples/Conversation/OwnPlanScene.cs)의 `Order`다. [TryTakeOver](../src/Npc.Autonomy/Takeover.cs)는 창고 일을 실제로 시작할 때만 하던 일을 거두므로, 쉬는 중에도 일하는 중에도 온천에 가는 중에도 이대로 쓴다.

```csharp
// 민호가 창고 일을 부탁한다. 따라나서면 null, 아니면 따라나서지 않은 이유다.
string? Order(NpcAgent npc, SharedAgenda agenda, Func<Activity, bool>? valid = null)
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

    // 하던 일과 멈춰 둔 일은 창고 일을 실제로 시작할 때만 함께 취소된다.
    var storage = new Opportunity("storage", null, new("order", 0), _ => Evaluation.Allow(50, "agreed"), new ActionPolicy(Errand));
    if (!npc.TryTakeOver(storage, Player, valid ?? (_ => true), out var plan))
    {
        if (plan.Decision.Command == CommandResult.Refused) CountRefusal(npc);   // 다투는 사이라 키트가 conflict로 거절했다.
        return plan.Decision.Command == CommandResult.Accepted ? "invalid" : plan.Decision.Reason;
    }

    // 따라나선 뒤에 겹친 일정을 비운다. 손님이면 자기만 빠지고 주인이면 일정을 없앤다.
    while (agenda.FindConflict(npc.Id, npc.Tick, until) is { } missed)
        if (!agenda.TryWithdraw(missed.Id, npc.Id)) agenda.TryCancel(missed.Id);
    return null;
}
```

`Errand`는 창고 일에 걸리는 시간이다. `Grudge`는 끝까지 거절할 이유를 돌려주고(없으면 null) `CountRefusal`은 거절 횟수를 센다. 두 함수도 예제에 있다. 게임에서는 `valid`에 검증 함수를 넘긴다. 이 함수는 하던 일을 거두기 전에 불리며, 검증에 걸리면 `invalid`를 돌려준다.

- 거절하면 하던 일과 멈춰 둔 일이 그대로 이어지고, 따라나서면 둘 다 취소된다. 잃으면 안 되는 일이 있을 때는 `Order`의 `refusal`에서 `own_plan`보다 먼저 거절할 이유를 넣는다. `Grudge`에 넣으면 합류까지 거절한다.
- 승인이나 재시도를 기다리는 일은 거두지 않는다. 거절할 이유가 없는데 그런 일을 하는 중이거나, 이미 창고 일을 하는 중이면 `busy`가 돌아온다. 거절이 아니므로 횟수로 세지 않고 나중에 다시 묻는다.
- 창고가 잠겨 있는 것처럼 할 수 없는 부탁은 `Order`를 부르기 전에 거른다. 거르지 않으면 한 번뿐인 이의를 헛되이 쓴다.
- 자기 몫을 먼저 마치고 일행을 기다리는 사람에게는 그 일정이 사라진 뒤에 `Order`를 부른다. 바로 부르면 주인은 이미 다녀온 일정을 들어 거절한다. 따라나서면 주인의 일정은 지워지고 손님은 동행에서 빠져, 함께 다녀온 일로 남지 않는다.
- 이의는 주인만 낼 수 있다. 규칙에서 `Organizer`를 확인하지 않으면 손님은 적을 곳이 없어 끝없이 거절한다. 떠나려는 손님에게 한 번 되묻는 일은 `TryRequestChange`가 맡는다.
- 이의는 일정마다 한 번이며 누가 부탁했는지는 구분하지 않는다. 다른 사람이 먼저 부탁했다면 민호의 첫 부탁에 바로 따라간다.
- 부탁한 사람과 다투는 중이라 키트가 `conflict`로 거절하거나 검증에 걸려도 하던 일과 멈춰 둔 일, 두 토큰과 대상 예약이 그대로다. 도착이나 애니메이션 콜백에 넘겨 둔 토큰을 계속 쓴다. 따라나서면 두 토큰은 무효가 되므로 `CurrentToken`을 새로 읽는다.
- `NpcDriver`를 쓰면 창고 일을 `Options`에도 늘 넣는다. 목록에 없으면 끝나는 순간 취소된다. 부탁받지 않았을 때 스스로 고르지 않도록, 평가 함수는 `input.RequestedId`가 `"storage"`가 아니면 `Evaluation.Block("not_asked")`를 돌려준다.
- 다른 NPC가 부탁할 때는 `Order`, `Grudge`, `CountRefusal`의 `Player`를 모두 부탁한 NPC의 ID로 바꾼다. 횟수를 세는 키도 `refused:doyun`처럼 사람마다 나눈다. 한 키에 두 사람을 적으면 `Remember`가 예외를 낸다.
- `Ask`로도 부탁할 수 있지만 상대가 쉬고 있을 때만 평가 함수가 불리고, 하던 일이나 멈춰 둔 일이 있으면 `Busy`가 돌아온다. 거절은 평가 함수가 정하며, 부탁한 NPC의 ID는 그 안에서 `npc.Execution.Pending?.RequesterId`로 읽는다. 답의 `Plan?.Decision.Reason`이 `own_plan`이면 이의를 적고, `Status`가 `Accepted`이면 `Order`처럼 겹친 일정을 비운다. 적지 않으면 같은 부탁을 계속 거절하고, 비우지 않으면 부탁받은 일을 마친 뒤 온천에도 간다. 평가 함수는 한 번 판단하는 동안 여러 번 불릴 수 있으므로 그 안에서 이의를 적지 않는다.
- 거절하는 말을 모델에 맡기려면 `WhileWorking`을 켠 장면으로 `TryBeginSpeech`를 부른다. 비질을 멈추고 온천에 가는 중처럼 멈춰 둔 일이 있거나, 승인·재시도를 기다리거나, 다른 말을 만드는 중이면 null이 돌아온다. 그때는 예제의 화가 난 날처럼 미리 써 둔 문장을 보여 준다. 부탁을 `Hear`로 넣고 장면의 `RequestOutcome`에 `Refused`를, `Intent`에 거절하는 일과 이유를 함께 적는다. 부탁도 “지금 출발하자.”보다 “창고 정리하러 같이 가요.”처럼 무엇을 하자는지 드러나야 한다. 모호하면 작은 모델이 가려던 곳에 못 간다고 뒤집어 말하기도 하고, 핵심어 검사로는 이를 걸러 내지 못한다. 횟수처럼 틀리면 안 되는 말은 게임이 직접 쓴다.

## 일정과 부탁을 스스로 견주게 할 때

위의 `Order`는 “한 번 거절하고 다음에는 따른다”는 규칙을 게임이 정한다. 그 대신 NPC가 지금의 욕구, 선호, 신뢰와 부탁의 급한 정도를 견주어 정하게 할 수 있다. 필요한 게임만 [Scheduling](../src/Npc.Autonomy/Scheduling.cs)의 세 함수를 부르며, 부르지 않으면 기존 동작과 저장은 그대로다. 저장 형식도 바뀌지 않는다.

```csharp
using Npc.Autonomy;
using Npc.Decision;
using Npc.Execution;

var agenda = new SharedAgenda();
using var nuri = new NpcAgent("nuri", new[] { new Need("tired", Level: 80) });
var spa = new Opportunity("spa", null, new Goal("rest", 0), _ => Evaluation.Allow(20, "open"),
    new ActionPolicy(3) { Serves = new Relief("tired", 80) });
var market = new Opportunity("market", null, new Goal("errand", 0), _ => Evaluation.Allow(30, "open"), new ActionPolicy(3));

// 무엇을 언제 할지 NPC가 고르고, 예약은 게임이 한다.
var plan = nuri.ChoosePlan(agenda, new[] { new PlanSlot(spa, 6, 12), new PlanSlot(market, 6, 12), new PlanSlot(spa, 14, 20) }).Selected;
if (plan != null) agenda.TryPlan(agenda.LastId + 1, plan.Slot.Activity.Id, nuri.Id, plan.Slot.StartsAt, plan.Slot.Until); // spa, 6

// 창고 일은 8틱이 걸려 온천과 겹친다. 50점과 급한 정도 10점으로는 온천의 20 + 욕구 80에 못 미친다.
var storage = new Opportunity("storage", null, new Goal("order", 0), _ => Evaluation.Allow(50, "could help"), new ActionPolicy(8));
var known = new[] { spa, market };
nuri.TryAnswer(agenda, new AgendaRequest(storage, "player", Urgency: 10), known, _ => true, out var answer); // Defer, own_plan, RetryAt 12
nuri.TryAnswer(agenda, new AgendaRequest(storage, "player", Urgency: 60), known, _ => true, out answer);     // Accept, outweighs. 온천 일정은 취소된다.
```

| `Answer` | 뜻과 다음 조치 |
| --- | --- |
| `Accept` | `TryAnswer`가 true면 부탁받은 일을 시작했다. `Held`에서 `ActivityId`가 있는 것이 접은 일정이므로 기다리던 사람에게 알린다. |
| `Defer` | 지금은 하던 일이나 일정을 지킨다. `RetryAt`에 다시 물으면 겹치지 않는다. [WakeSchedule](#화면-밖-시간-진행)에 등록하거나 그 시간을 부탁받은 일의 ID로 예약해 둔다. 서로 동의한 약속으로 만들려면 [PromiseBook](#부탁을-약속으로-만들고-실제로-지키게-할-때)을 쓴다. |
| `Decline` | 거절이다. 게임의 `Refuse`, 다툼(`conflict`), 내키지 않음(`unwilling`), 미루면 기한을 넘김이 있다. |
| `Unavailable` | 거절이 아니라 지금 할 수 없다. 게임의 `Block`, 예약, 쿨다운, 승인·재시도 대기, `too_late`, `consent_first`, `invalid`다. |

- 점수는 [총점](ports.md#3-왜-그-행동을-골랐는지-읽기)과 같은 항목을 쓴다. 부탁에는 부탁한 사람에 대한 신뢰(`Bond`)와 `Urgency`를 더한다. 위험은 평가 함수가 음수 점수로 적는다. `Total`, `Score`, `Held`를 읽으면 무엇 때문에 정했는지 알 수 있다.
- 부탁은 가장 값진 일보다 `Margin`(기본 10)점 이상 앞서야 받아들인다. 남과 함께하는 일정에는 `Promise`(기본 20)점을 더하고, 손님으로 가는 일정에는 주인에 대한 신뢰도 더한다. 두 값은 `RequestTuning`으로 바꾼다.
- **되풀이해 부탁해도 답은 바뀌지 않는다.** 횟수를 세지 않으며 욕구, 신뢰, 일정, 급한 정도가 달라져야 답도 달라진다. `Insisted`도 읽거나 쓰지 않는다.
- 부탁을 받아 하는 일과 `known`에 없는 일은 `committed`로 지킨다. `EmergencyAt`을 준 게임에서만 `Urgency`가 그 이상인 부탁이 점수와 약속을 넘어선다. 이때도 게임의 `Block`·`Refuse`·`valid`, 예약, 동의 대기는 넘지 못한다.
- `ChoosePlan`과 `WeighRequest`는 읽기만 한다. `TryAnswer`는 부를 때마다 다시 견주고, 시작이 확정된 뒤에만 일정을 비운다. 그 전에 `valid`가 거부하거나 예외를 내면 하던 일과 멈춰 둔 일, 토큰, 예약, 일정이 그대로다. 겹치지 않는 일정과 다른 손님의 자리는 건드리지 않는다.
- 동의가 필요한 부탁은 접을 일이 있으면 `consent_first`다. 동의를 먼저 받고 `NeedsConsent`를 뺀 후보로 다시 묻는다.
- `known`의 평가 함수는 그 일이 아직 유효한지 답한다. “아직 시작할 때가 아니다”를 `Block`으로 답하면 지킬 값이 없는 일정으로 본다. 부탁의 평가 함수에서는 `Pending`이 아직 비어 있을 수 있으므로, 부탁한 사람은 `Requester`에 넘긴 값을 쓴다.
- 아직 급하지 않은 욕구는 `Rise`로 그 시각의 수준을 예상한다. 그때 비로소 급해지면 `Threshold`만큼만 세므로 미룬다고 점수가 오르지 않는다. 먼저 잡은 다른 일정이 덜어 줄 욕구는 예상하지 않는다.
- 같은 `ActionId`의 일정이 있으면 `planned`로 다시 고르지 않는다. 하루에 두 번 할 일은 ID를 나눈다. 시간은 활동의 `Duration`보다 길어야 한다. 일정은 끝나는 시각에 사라지기 때문이다. `Incident`나 `Step`이 있는 후보는 미리 예약할 수 없다.
- 두 시계가 같아야 하므로 `agenda.AdvanceTo`와 `npc.AdvanceTo`를 먼저 부른다. 다르면 예외가 난다.
- 답을 NPC의 말로 전하려면 결과를 [`SpeechAnswer`](conversation.md#이름만-주고-실제-판단을-말하게-할-때)에 넣는다. 게임은 이름만 주고 거절 문장은 쓰지 않는다.

[생활](../samples/Ports/Life/Program.cs)의 `FreeAfternoon`에서 외로움, 날씨, 신뢰, 급한 정도 가운데 하나만 바꾼 결과를 볼 수 있다. [장르 검사](../verification/PortScenarios.cs)의 `Priorities`는 일곱 게임이 각자 내놓은 업무 둘로 같은 비교를 한다.

## 부탁을 약속으로 만들고 실제로 지키게 할 때

`TryAnswer`의 `Defer`는 “나중에 다시 물어보라”는 답일 뿐이다. 그 시각을 제안하고, 상대가 동의하면 시간을 비우고, 때가 되면 실제로 시작하게 하려면 [PromiseBook](../src/Npc.Autonomy/PromiseBook.cs)을 쓴다. 만들지 않으면 기존 동작은 그대로다.

```csharp
var book = new PromiseBook(agenda);   // 한 세계에 하나

// 1. 대화 메뉴나 해석기가 확정한 부탁. 키트는 대사에서 부탁을 읽지 않는다.
var offer = new JobOffer(book.LastId + 1, "player", nuri.Id, "storage", "warehouse") { Until = 20 };
var reply = book.Offer(nuri, offer, options, valid);

// 2. 다른 시각을 제안받았으면 reply.Deal을 화면에 보여 주고 기다린다. 답하기 전에는 아무도 묶이지 않는다.
//    플레이어가 버튼을 눌렀을 때 부른다. shown은 그때 화면에 있던 Deal이다. NPC라면 confirmed 대신 WouldAgree(shown, wish)를 쓴다.
void OnAnswer(Deal shown, bool confirmed)
{
    if (confirmed) Show(book.Agree(shown, "player", nuri, options));   // 또 Countered면 새 Deal을 보여 주고 다시 묻는다.
    else book.Withdraw(shown.Offer.Id, "player", nuri);
}

// 3. 매 틱. 시계를 맞추고 끝난 일을 완료한 뒤에 부른다.
foreach (var end in book.Settle(nuri))
    if (end.Deed != null && npcs.TryGetValue(end.Deal.Offer.Requester, out var asker))
        asker.ObserveDeed(nextEventId++, end.Deed, importance: 20);
if (book.Due(nuri.Id) is { } due) book.Begin(due.Offer.Id, nuri, options, valid);
```

`options`에는 부탁받을 수 있는 일과 하던 일, 일정의 후보를 함께 준다. `Offer`, `Agree`, `Begin`이 돌려준 `Speech`를 [`SpeechFacts.Answer`](conversation.md#이름만-주고-실제-판단을-말하게-할-때)에 넣으면 “지금은 비질 때문에 창고에는 못 가지만 저녁에는 갈 수 있어요.”, “저녁에 창고에 갈게요.”처럼 실제 결과를 말한다. 시각의 이름은 `Label`이 `SpeechSubjectKind.Time`(Id는 틱)에 답한다. 모델이 없어도 행동은 같다.

| `Status` | 뜻 |
| --- | --- |
| `Started` | `TryAnswer`가 받아들여 지금 시작했다. |
| `Booked` | 둘 다 동의했다. Worker의 시간만 `SharedAgenda`에 비운다. |
| `Countered` | `Deal.StartsAt`을 제안했다. 부탁한 사람의 `Agree` 전에는 약속이 아니다. 그 시각이 지나면 만료된다. |
| `Declined`, `Unavailable` | 거절했거나 할 수 없다. 대상이 분명하지 않으면 `ambiguous`이므로 게임이 되묻는다. |
| `Ignored` | 이미 처리한 순번, 다른 사람, 아직 아닌 때다. 아무것도 바뀌지 않는다. |

- `JobOffer.StartsAt`을 주면 처음부터 그 시각을 부탁한다. 비어 있고 내키면 바로 `Booked`다. 이미 잡힌 시간은 `Urgency`가 높아도 빼앗지 않고 다음 빈 시각을 제안한다.
- `Agree`에는 상대가 본 `Deal`을 그대로 넘긴다. 규칙, 대상, 일정을 다시 견주어 시각이 찼거나 걸리는 시간이 달라졌으면 새 `Countered`가 돌아온다. 앞의 `Deal`로 다시 부르면 `Ignored`이므로 늦게 도착하거나 되풀이된 확인이 바뀐 시각을 받아들이지 않는다. 같은 일을 다시 부탁하면 앞의 제안은 닫힌다.
- `Begin`은 하던 자기 일을 접고 시작하지만, 다른 사람에게 맡은 일은 접지 않는다. 평가 함수, 대상 예약, 쿨다운, `valid`를 다시 확인하고 `NeedsConsent`인 일은 `TryApprove`를 기다리며, 기다리다 다음 일정과 겹치게 되면 `Settle`이 `Excused`로 거둔다. 그래서 승인은 그 틱의 `Settle` 뒤에 받는다. 약속보다 오래 걸리게 됐으면 `changed`, 늦어서 다음 일정과 겹치면 `occupied`이고 하던 일과 일정은 그대로다. `Unavailable`이면 `Deal.Until` 전까지 다시 부른다.
- 동의가 필요한 일을 바쁜 사람에게 지금 부탁하면 `consent_first`이며 시각을 제안하지 않는다. `StartsAt`을 정해 부탁한다. `Incident`, `Step`, `Goal.Aim`이 있는 일은 나중으로 약속할 수 없다.

`Settle`, `Withdraw`, `Cancel`과 응답의 `Ended`는 끝난 부탁을 한 번씩만 돌려준다.

| `End` | 언제 | `Deed` |
| --- | --- | --- |
| `Kept` | 실제로 완료했다. | 있음 |
| `Broken` | Worker가 약속한 뒤 거두거나 거절했다, 실패했다, 기한을 넘겼다, 더 급한 부탁을 택했다. | 있음 |
| `Excused` | 게임의 `Cancel`이나 직접 취소, 부탁한 사람의 `Withdraw`, 만료, 대상 소멸, 받지 못한 동의다. | 없음 |

- 신뢰는 `Deed`를 `ObserveDeed`에 넘길 때만 바뀐다. 말이나 동의만으로는 바뀌지 않는다. 어긴 뒤 같은 일을 같은 대상에 해내면 `Repaired`다. 약속의 결과는 `end.Deed`로만 전하고 `LastDeed`를 따로 넘기지 않는다.
- `Begin`을 부르지 않아 때를 놓치면 게임의 사정으로 보아 `Excused`다. `Begin`이 다른 사람의 일 때문에 막힌 뒤 끝내 시작하지 못했으면 `Broken`이다. 그 뒤의 `Begin`이 `occupied`나 `too_late`가 아닌 이유로 막혔으면 `Excused`다.
- `TryAnswer`를 직접 불러 true가 나오면 `book.Drop(nuri, decision)`도 부른다. 접은 약속이 `Broken`으로 끝난다. 부르지 않으면 `Settle`은 누가 일정을 지웠는지 몰라 `Excused`로 본다.
- `PromisedTo`가 있는 일정은 비워 둔 시간일 뿐이라 `SharedAgenda.TryComplete`로 마칠 수 없고 손님도 받지 않는다. `Pursue` 후보로 바꾸지 말고 `Begin`으로 시작한다. `NpcDriver`를 쓰면 부탁받은 일을 `Options`에도 늘 넣는다.
- `book.Capture()`를 각 NPC, `agenda.Capture()`와 같은 시점에 저장하고 `PromiseBook.Restore(saved, agenda, workers)`로 마지막에 잇는다. 제안, 약속, 진행 중인 일이 이어진다. 이전 토큰은 쓸 수 없고, 불러오기 전에 받은 제안과 약속의 `Speech`는 말하지 않는다. 결과의 증거는 저장되지 않는다. `Settle`과 `ObserveDeed`를 마친 뒤 저장하며, 끝난 부탁이 남아 있으면 `Capture`가 `InvalidOperationException`을 낸다. 진행 중인 일의 NPC를 `workers`에 모두 넘겨야 하고, 예약이나 하는 일이 약속과 하나라도 다르면 `InvalidDataException`이다. NPC만 따로 불러와 이전 장부에 쓸 수 없다. `AgentSnapshot`은 바뀌지 않는다. `SharedActivity`에 더한 `PromisedTo`와 `TargetId`가 없는 이전 저장도 읽는다.

[PromiseScene](../samples/Conversation/PromiseScene.cs)은 플레이어와 다미의 부탁을 같은 코드로 처리하고 중간에 저장한다. `dotnet run --project samples/Conversation -c Release -- --offline --promises --verify`로 실행한다. [장르 검사](../verification/PortScenarios.cs)의 `Promises`는 일곱 게임의 업무로 지킨 약속, 어기고 만회한 약속, 게임이 거둔 약속을 저장 전후로 비교한다. 대사는 모의 모델이므로 실제 모델의 말투는 보여 주지 않는다.

## 동료가 약속을 지키면 다음 선택도 달라질까?

```bash
dotnet run --project samples/Inn -c Release -- --promise
```

[PromiseShift](../samples/Inn/PromiseShift.cs)는 같은 일에 대한 첫 선택과 약속이 끝난 뒤의 선택을 비교한다. 다미가 누리에게 일을 부탁하면 `PromiseBook`이 누리의 일정을 잡는다. 약속한 일을 끝내거나 직접 철회하면 다미가 그 결과를 한 번 관찰한다. 게임이 취소한 일은 누리의 잘못으로 기록하지 않는다.

| 누리의 약속 | 다미가 기억한 신뢰 | 혼자 일하던 다미 | 함께 일하던 다미 |
|---|---:|---|---|
| 이행 | 70 | 함께 서빙 | 함께 서빙 |
| 본인이 철회 | 30 | 혼자 서빙 | 혼자 서빙 |
| 게임에서 취소 | 50 | 혼자 서빙 | 함께 서빙 |

이 숫자는 예제의 성향과 신뢰 변화량을 적용한 결과다. 두 행동의 기본 점수는 같고, 다음 선택은 `Decide`에 맡긴다. 약속 직후와 결과를 기억한 뒤에 저장하고 불러와도 선택과 실제 완료 횟수가 같아야 한다. 대사 생성이나 모델 호출은 없다.

## 같은 경험이 한 달 뒤의 행동을 바꾸게 할 때

새 API는 없다. 위의 `PromiseBook`에 `ObserveDeed`, `LearnFrom`과 `Opportunity.Partner`를 함께 쓴다. [카페](../samples/Ports/Cafe/Program.cs)의 `MonthOfMilk`와 [리듬](../samples/Ports/Rhythm/Program.cs)의 `MonthOnTour`는 매일 저녁 누구에게 맡길지 고르고 다음 날 실제 결과를 겪는다. 달력과 후보는 모두 같고, 상대가 일을 해냈는지만 다르다. `o`는 해낸 날, `x`는 실패한 날, `$`와 `s`는 맡기지 않은 날이다.

| 실행 | 카페 30일 | 리듬 30일 |
| --- | --- | --- |
| 늘 지킴 | `oooooooooooooooooooooooooooooo` 320코인 | `oooooooooooooooooooooooooooooo` 90점 |
| 맡을 때마다 실패 | `x$$$$$$$$$$x$$$$$$$$$$$$$$$$$$` 196코인 | `xssssssssxssssssssssssssssssss` 58점 |
| 첫날만 실패하고 뒤에 만회 | `x$$$$$$$$$$ooooooooooooooooooo` 280코인 | `xssssssssooooooooooooooooooooo` 80점 |
| 맡을 때마다 실패, 학습 끔 | `xx$$$$$$$$$x$$$$$$$$$$$x$$$$$$` 182코인 | `xssssssssxsssssssssxssssssssss` 57점 |

- 한 번 실패한 상대에게는 평소에 맡기지 않는다. 바쁜 날(카페 12·24일, 리듬 10·20일)에는 맡길 이유가 커져 다시 기회를 준다. 그날 해내면 `Repaired`가 되어 잃은 신뢰만 돌아오고 이후에도 맡긴다. 또 실패하면 다음 바쁜 날에도 맡기지 않는다. 언제 다시 맡길지는 대본이 아니라 점수로 정해진다.
- 부탁한 쪽이 배우려면 그 결과로 자기 일을 해 본 뒤 `LearnFrom`을 부른다. 맡기는 후보와 그 일의 `Teaches`에 같은 이름을 쓴다. 상대의 `Deed`로는 배울 수 없다.
- 신뢰는 일지에서 사건이 밀려나도 남고, 다툼은 실제로 해낼 때까지 열려 있다. 감정은 먼저 가라앉는다. 따라서 며칠 뒤에는 기분이 평온해도 서운한 이유를 말할 수 있다.
- 매일 결과를 `Settle`하고 `ObserveDeed`, `LearnFrom`까지 마친 뒤 저장한다. 배울 증거인 `LastDeed`는 저장되지 않는다.

[장르 검사](../verification/PortScenarios.cs)의 `SharedMonth`는 일곱 게임의 업무로 30일을 여섯 번 살고, 하루 두 번 저장한 결과와 비교한다. 일지는 소식 210건으로 채워 첫 실패를 밀어낸 뒤 만회한다. 사과하는 말로는 아무것도 바뀌지 않는지, 같은 결과를 두 번 전해도 한 번만 반영되는지, 다른 사람과의 관계가 그대로인지도 본다. 다른 사람에게 한 약속을 어긴 달은 늘 지킨 달과 행동이 같다. 점수와 날짜는 예제의 값이며 게임마다 조정한다. 대사는 프롬프트를 그대로 옮기는 모의 모델이므로 실제 모델의 말투는 확인하지 않는다.

## 부탁을 지나친 상대 대신 다른 사람을 찾게 할 때

어제 플레이어가 부탁을 지나쳤다면 오늘은 동료를 먼저 찾고, “왜?”라고 물으면 그 이유를 말한다. 플레이어가 실제로 도우면 다음 날 다시 플레이어에게 온다. 매일 같은 후보를 주며 누구를 고를지 날짜로 정하지 않는다.

```csharp
// 성격은 어떤 기억에 얼마나 흔들리는지만 정한다. 같은 목표에 상대만 다른 후보 둘을 매일 준다.
nuri.Persona = new Persona("누리", "부드러운 존댓말",
    new Trait("부탁을 지나치면 오래 기억함", memories: new Dictionary<string, int> { ["passed-by"] = -50 }));

// 답이 없던 부탁. 아무도 맡지 않았으므로 Deed도 약속도 아니고, 신뢰도 그대로다.
nuri.Observe(new Experience(passedBy, tick, "player", "passed-by", 80, TargetId: "nuri"));

// 플레이어가 이유를 물었다. 누구에게 갔는지는 게임이 정하지 않고 지금 하는 일에서 읽는다. 표시할 때 후보를 새로 만들어 다시 넘긴다.
var chosen = nuri.Execution.Current!.ActionId;
var facts = new SpeechFacts(Names) { Partner = new PartnerQuestion(chosen, world.Options(nuri)) { Allows = a => world.Allows(nuri, a) } };

// 플레이어가 일을 실제로 끝낸 뒤에만 부른다. 사과나 수락만으로는 부르지 않는다.
nuri.Observe(new Experience(next, tick, "player", "helped", 60, TargetId: "nuri"), trustDelta: 10, resolves: passedBy);
```

| 게임이 하는 일 | 키트가 하는 일 |
| --- | --- |
| 부탁을 플레이어에게 보여 주고, 부탁마다 새 표를 만들어 받는 사람과 기한을 확인한다. 불러오면 표를 새로 만들어 이전 화면의 답을 거절한다. | 스스로 다가가 부탁 행동을 끝내기까지. NPC에게는 `Errand`로 직접 전달한다. |
| 지나침, 거절, 실제 도움을 서로 다른 `Kind`로 `Observe`에 전한다. | 직접 겪은 미해결 기억만 점수에 넣는다. 목격하거나 전해 들은 사람은 영향을 받지 않는다. |
| `Memory`와 `Partner`의 이름과 공개 범위를 정한다. | 그 기억이 없었다면 플레이어를 골랐을 때만 이유로 본다. 표시 직전에 다시 확인한다. |
| 실제로 고른 후보를 `Chosen`에, 빠진 것이 없는 후보 목록을 `Options`에 넣는다. | `Chosen`을 그대로 믿지 않는다. 지금 하는 일이자 모든 후보 중 1등인지 확인한다. 목록에서 빠진 후보는 알 수 없다. |

- `NpcAgent.WhyNot(밀려난 사람, 고른 후보, 후보들)`은 모든 후보로 실제 판단을 두 번 한다. 한 번은 그대로, 한 번은 그 종류의 기억만 빼고 한다. 다른 사람이 1등이거나, 다른 일을 하고 있거나, 그 기억이 없어도 플레이어가 아니었거나, 막힌 후보거나, 명령받은 일이거나, ID가 겹치거나, 여러 단계 계획의 후보이거나, 여러 종류의 이유가 겹쳤으면 null이다. 확신할 수 없을 때는 말하지 않는다. 읽기만 하므로 받아 둔 `Plan`은 그대로 시작할 수 있다.
- 이미 가고 있어도 더 나은 셋째 사람이 나타나면 이유를 말하지 않는다. 아직 바꿀 만큼(20점) 앞서지 않아 하던 일을 계속하는 동안에도 그렇다.
- `EventId`는 그 사건 하나만 없었어도 플레이어를 골랐을 때만 있다. 비슷한 크기로 두 번 지나쳤다면 어느 하나의 탓이 아니므로 null이고, 이유는 `Kind` 전체다. 이름표에 넘기는 `SpeechSubject`에도 그 일을 한 사람(`TargetId`)과 `EventId`가 있다. “어제”처럼 한 번을 가리키는 이름은 `EventId`를 확인하고 붙인다.
- 밀려난 당사자가 물을 때만 답한다. 다른 사람이 묻거나 이유의 이름을 숨겼으면 턴을 만들지 않는다. `Partner`의 이름만 숨기면 누구에게 갔는지 빼고 말한다. 문장은 키트가 만든 목록에서만 고르므로 “약속을 어겼다”는 거짓 비난은 표시되지 않는다.
- 답을 만드는 사이 도움을 받아 이유가 사라지면 그 말은 버린다. 이미 한 말은 저장하지 않지만, 이유는 저장된 기억에서 다시 구하므로 불러온 뒤에도 같다. `Persona`와 이름표는 다시 넣는다.
- 맡고도 어긴 일은 여기에 쓰지 않는다. `ObserveDeed`가 연 다툼은 [Conflict 동기](conversation.md#자기-동기로-말하기)로 말한다.
- `Apply`에는 끝내 실패한 일도 온다. `deed.Status`가 `Completed`일 때만 부탁을 띄우고 재고를 바꾼다. 동료가 맡고 실패한 일은 `ObserveDeed`에 그대로 넘긴다.

`dotnet run --project samples/Conversation -c Release -- --offline --partner --verify`로 [사흘 장면](../samples/Conversation/PartnerScene.cs)을 본다. `[근거]`는 대사와 같은 상태에서 읽은 값이다. 후보와 점수(민호 60, 다미 50)는 모든 실행에서 같고, 둘째 날 민호가 한 일만 다르다.

| 옵션 | 둘째 날 | 고른 상대 | 부탁이 전해진 상대 |
| --- | --- | --- | --- |
| 없음 | 다미가 일을 맡은 것을 보고 남은 마당을 쓴다 | 민호, 다미, 민호 | 민호, 다미, 민호 |
| `--early-help` | 다미에게 가는 길에 마당을 쓴다 | 민호, 다미→민호, 민호 | 민호, 민호, 민호 |
| `--words-only` | 미안하다고만 한다 | 민호, 다미, 다미 | 민호, 다미, 다미 |
| `--no-help` | 아무것도 하지 않는다 | 민호, 다미, 다미 | 민호, 다미, 다미 |

이 장면의 첫 판은 가는 길에 도움을 받게 해 놓고 다미에게 전해지기를 기대해 `Wrong partner: player,player,player aired=3`으로 실패했다. 키트의 오류가 아니었다. 도움을 받은 순간 민호는 60+10점으로 다미의 50점을 전환 기준인 20점만큼 앞서므로, 누리가 이미 고른 다미 대신 민호에게 돌아선 것이 맞다. 점수를 고치지 않고 두 경우를 따로 검사한다. 고른 상대와 부탁이 실제로 전해진 상대는 다를 수 있으므로 게임도 `Apply`에서 전달을 확인한다.

하루가 끝날 때마다 게임 상태와 두 NPC를 한 파일로 저장하고 새 객체로 연다. 단위 시험은 매 틱 그렇게 해도 결과가 같은지, 다미가 맡고 실패해도 누리가 직접 마무리하는지 확인한다. `--offline` 대신 `18083`처럼 실행 중인 서버의 포트를 주면 모델이 답한다.

[PartnerScenarios](../verification/PartnerScenarios.cs)는 일곱 게임의 업무로 매일 도운 경우, 지나친 뒤 동료가 일을 맡은 다음 도운 경우, 가는 길에 도운 경우, 그대로 둔 경우, 사과만 한 경우, 솔직히 거절한 경우, 동료의 일이 금지된 경우를 비교한다. 여기서는 두 부탁의 점수 차이가 전환 기준보다 작아 가는 길에 도와도 동료에게 부탁을 마친다. 시각, 재고, 사건 순번, 기다리는 부탁과 받는 사람, 업무 상태까지 한 파일로 저장해 매 틱 새 세계에서 이어도 결과가 같다. 이전 화면의 답, 지어낸 표, 받는 사람이 없거나 다른 답은 거절한다. 규칙, 성격, 플레이어의 입력, 기록은 저장하지 않고 새로 넣는다. 게임마다 다른 것은 업무, 사람, 바뀌는 재고이며 흐름은 같다. 점수는 예제의 값이다. 대사는 모의 모델로 검사했고 실제 모델로는 아직 실행하지 않았다.

## 한 번 적은 성격으로 행동하고 말하게 할 때

대사용 성격은 “겁이 많음”인데 행동 점수에는 반영되지 않으면 겁쟁이가 태연히 절벽에 오른다. [Persona](../src/Npc.Autonomy/Persona.cs)에 성격을 한 번 적으면 행동 점수와 대사 프롬프트가 함께 읽는다. 넣지 않은 NPC는 점수, 프롬프트, 저장이 모두 그대로다.

```csharp
using System.Collections.Generic;
using Npc.Autonomy;
using Npc.Decision;

var ada = new Persona("에이다", "존댓말",
    new Trait("겁이 많은 정원사", work: new Dictionary<string, int> { ["danger"] = -60 }),
    new Trait("은혜를 잊지 않음", feelings: new Dictionary<string, int> { ["고마움"] = 100 }, manner: "고마운 마음에 살갑게 대함"),
    new Trait("거짓말을 싫어함", memories: new Dictionary<string, int> { ["lied"] = -100 }, manner: "속은 일이 남아 말이 짧음"));

using var npc = new NpcAgent("ada") { Persona = ada };
var climb = new Opportunity("climb", "goat", new Goal("day", 0), _ => Evaluation.Allow(50, "goat is stuck"))
    { Qualities = new Dictionary<string, int> { ["danger"] = 80 } };          // 50 - 60 * 80% = 2점
var scene = new SpeechScene(npc.Persona.Profile, "cleo", "클레오", "울타리 옆에 있다");
```

| `Trait` | 행동 | 대사 |
| --- | --- | --- |
| `Description` | `Score.PersonaReasons`에 이유로 남는다. | 모든 항목을 쉼표로 이어 성격으로 전한다. 합쳐서 80자까지다. |
| `Work` | 후보의 `Qualities`에 같은 이름이 있으면 점수 × 정도 ÷ 100을 더한다. | 전하지 않는다. |
| `Feelings`, `Memories` | 상대에 대한 감정의 강도, 직접 겪은 미해결 기억의 중요도에 비례해 더한다. | 해당하는 것이 남아 있는 상대에게만 `Manner`를 태도로 전한다. |

- 상대는 `Opportunity.Partner`, 부탁이면 `Requester`, 손님으로 가는 일정이면 주인이다. 다른 사람에 대한 감정과 기억은 점수에도 대사에도 쓰지 않는다. 소문, 목격, 해결되거나 만료된 사건도 뺀다. 화해하면 태도와 점수가 함께 돌아온다.
- 신뢰는 전과 같이 `Bond` 점수와 프롬프트의 신뢰 단계에 쓰인다. 성격에 따로 적지 않는다.
- `Decide`, `Pursue`, `ChoosePlan`, `WeighRequest`, `TryAnswer`가 같은 점수를 쓴다. `Score.Persona`는 이유의 합이다. 기본값이 0점 이하인 사건도 대담한 인물은 스스로 나설 수 있다.
- 성격은 게임의 `Block`, `Refuse`, `valid`, 예약, 쿨다운, 동의를 넘지 못한다. 요청 ID를 넘긴 `Decide`와 `Ask`의 명령은 다툼이 없으면 점수와 관계없이 받아들인다. 내키지 않을 때 거절하게 하려면 `TryAnswer`를 쓴다.
- 장면에 다른 성격을 적어도 `Persona`의 성격으로 말한다. 이름과 말투는 장면을 따르므로 상대마다 `Profile with { Voice = "반말" }`처럼 바꿀 수 있다.
- `Manner`는 그 상대에게 공개해도 되는 문장만 쓴다. 사건 내용은 넣지 않는다. 사건을 말하게 하려면 지금처럼 `describe`로 공개한다. 점수의 이유(`PersonaReasons`)는 디버그 화면용이다.
- **저장본에는 성격이 없다.** 게임의 인물 자료에 두고 `NpcAgent.Restore` 직후, 첫 판단 전에 `Persona`를 다시 넣는다. 잊으면 성격이 없는 NPC로 움직인다. 정의를 고치면 이전 저장에도 새 정의가 적용된다. 감정, 기억, 신뢰는 원래대로 저장본에서 읽는다.
- `Preferences`와 함께 쓰면 두 점수를 더한다. 같은 취향을 양쪽에 적지 않는다. `ReactionScene`의 반응은 계속 `Preferences`만 본다.

[생활](../samples/Ports/Life/Program.cs)의 `GoatOnTheCliff`에서 같은 부탁에 두 인물이 다르게 답하고, 고마움이나 거짓말이 그 상대에게만 영향을 주는 것을 볼 수 있다. [장르 검사](../verification/PortScenarios.cs)의 `Personalities`는 일곱 게임의 업무로 행동, 프롬프트, 저장 후 결과를 비교한다. 프롬프트에 들어간 내용까지만 확인하며, 모델이 그 성격을 얼마나 잘 살리는지는 평가하지 않는다.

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
