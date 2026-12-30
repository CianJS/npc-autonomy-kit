# NPC Autonomy Kit

> 1.0.1은 발행하지 않은 로컬 후보다. 직접 빌드한 패키지 폴더를 원본으로 지정해 설치한다. 내려받을 수 있는 공개판은 `v1.0.0`이며, 아래 기능 중 일부는 공개판에 없다. 저장을 옮기기 전에 소스의 `docs/release-1.0.1.md`를 읽는다.

.NET Standard 2.1 호환 게임에 설치하는 단일 DLL이다. 게임이 행동 후보와 세계 상태를 넘기고 결과를 한 번만 적용한다. 네트워크나 언어 모델을 사용하지 않는다. 같은 프로젝트에는 이 패키지와 개별 `Npc.*` 모듈 중 한 방식을 선택한다.

```csharp
using Npc.Autonomy;
using Npc.Decision;

var team = new WorkBoard();
using var npc = new NpcAgent("helper", board: team);
bool pending = true;
var jobs = new[] {
    new Opportunity("help", "request:17", new Goal("team", 15),
        _ => pending ? Evaluation.Allow(30, "waiting") : Evaluation.Block("done"))
};
var step = npc.Pursue(jobs, _ => pending);
if (step.Step == PursuitStep.Started && npc.TryComplete(npc.CurrentToken, _ => pending))
    pending = false;
```

같은 세계의 NPC와 플레이어는 `WorkBoard`를 공유한다. 게임 스레드에서 `AdvanceTo(tick)`으로 시간을 진행한다. 평가와 검증 함수는 상태를 읽기만 한다. `TryComplete`가 성공할 때 보상이나 자원 변경을 적용한다. `Capture(gameId)`로 얻은 상태를 게임과 함께 저장하고, 불러올 때 새 보드에 `NpcAgent.Restore(gameId, npcId, snapshot, board)`를 호출한다. 진행 중인 행동의 토큰은 새로 받는다.

여러 후보를 주면 `Pursue`가 명령 없이 시작하고 더 급한 일로 전환한 뒤 유효한 작업을 이어간다. `margin`의 기본값은 20점이다. 없어진 일은 검증 함수에서 거부한다. 명시적 요청에는 `Decide`와 `TryStart`를 쓴다. 다른 NPC에게 요청하려면 그 NPC의 ID를 대상으로 하는 행동을 시작하고, 완료할 시점에 `Ask`에 토큰과 정확한 일감의 키를 넘긴다. 상대의 수락과 실제 업무 완료는 별개다.

생성할 때 `Need` 목록을 주면 NPC가 시간과 관찰한 사건에 따라 `CurrentGoal`을 스스로 세우고 유지한다. 욕구를 돕는 행동에는 `ActionPolicy.Serves`를 지정한다. 욕구는 `TryComplete`가 성공할 때만 한 번 줄어든다. 욕구를 주지 않으면 판단과 저장 버전은 달라지지 않는다. 이 단일 DLL은 쓰지 않는 새 필드를 생략하지 않고 JSON에 `null`로 적는다.

후보에 `Incident = new Incident(사건 순번, Within: 유효 틱)`을 주면 그 사건을 직접 보거나 겪은 NPC만 요청 없이 나설 수 있다. 사건의 중요도가 점수에 더해지고, 합계가 0 이하이면 나서지 않는다. 사건 하나에는 한 번만 나선다. 그 사건이 해결됐다고 관찰하거나 일지에서 잃으면 하던 개입은 곧바로 취소된다. 허용 여부는 평가 함수와 `valid`가 정하며, `TryComplete`에도 같은 `valid`를 넘겨 효과 직전에 다시 확인한다.

여러 단계가 필요한 목표에는 `Goal.Aim`에 이룬 상태를, 후보의 `Step`에 조건과 예상 결과를 적는다. 키트는 `facts`로 받은 사실에서 가장 비용이 작은 경로를 정해진 한도 안에서 찾아 첫 단계만 내놓는다. 예상 결과를 실제로 여기지 않으며, 판단할 때마다 바뀐 사실에서 다시 찾는다. 경로는 `Plan.Routes`에서 읽고 저장하지 않는다.

다른 NPC에게 부탁한 일이 끝나면 부탁한 NPC의 `ObserveDeed(순번, 상대.LastDeed, 중요도)`로 실제 결과를 알린다. 지킨 약속은 신뢰를 올리고, 어긴 약속은 신뢰를 내리며 다툼으로 남는다. 후보에 `Partner`를 적으면 그 신뢰가 점수에 더해진다. 다툼 중에는 사소한 부탁을 하지도 들어주지도 않으며, 상대가 같은 일을 실제로 끝내야 풀린다. 사과만으로는 풀리지 않는다.

직접 해 본 일에서 오래 배우게 하려면 `ActionPolicy.Teaches`에 상황 이름을 적고, 일이 끝난 직후 `LearnFrom(LastDeed, 결과)`로 -100~100의 실제 결과를 알린다. 경향은 결과 쪽으로 1/4씩 움직여 `Score.Lesson`으로 더해지고, 사건을 잊은 뒤에도 남으며 반대 결과를 겪으면 바뀐다. 취소되거나 게임이 막은 일에서는 배우지 않는다.

위 기능을 함께 쓰려면 `INpcWorld`에 후보(`Options`), 아는 사실(`Facts`), 허락(`Allows`), 효과(`Apply`)를 구현하고 `new NpcDriver(npc, world)`의 `Step(tick)`을 부른다. 완료와 효과, 학습, 재시도, 부탁 전달의 순서를 지키고 늦거나 중복된 콜백을 거부한다. 저장할 상태는 계속 `NpcAgent`에만 있다.

생성 대화에 NPC 자신의 이유를 담으려면 `SpeechScene.Motive`에서 목표, 듣는 상대가 어긴 약속, 하는 일을 공개할 문장으로 바꾼다. 말한 동기는 상대별로 저장되고, 생성 중에 끝난 동기의 말은 버린다. 공개 범위가 바뀌면 지금의 장면을 `TryPresentSpeech`와 `Prefetch`에 다시 넘긴다. 그 장면이 숨기거나 달리 설명한 동기의 말은 표시하지 않고, 아직 보내지 않은 예측도 거둔다. `OnlyNewMotive`를 켜면 새 동기가 있을 때만 먼저 말을 건다.

시간이 지나면 약해지는 보정에는 실제로 확인한 결과로 `Learn`을 호출한다. 상대와 상황에 따라 서로 다른 `ExperienceKey`를 주면 학습이 섞이지 않는다. 오래 기억할 사건은 `Observe` 대신 `Remember`로 보관한다. `TryBeginDialogue`에 대화 가능한 상대와 게임이 허용한 주제를 넘기고, 표시 직전에 `TryPresentDialogue`에서 상황을 다시 확인한다. 기본 `new DialogueService()`는 모델 없이 첫 표현을 사용한다. 로컬 모델을 쓰려면 별도 `CianJS.Npc.LocalLlm` 패키지를 연결한다.

직접 대사를 쓰지 않고 대화하려면 `Conversation`과 `SpeechScene`에 두 사람의 ID와 공개할 상황, 성격, 말투를 전달한다. `Conversation.Hear`로 플레이어 입력을 넣고, NPC끼리는 빈 대화로 시작한다. `TryBeginSpeech`는 상대에 대한 신뢰·감정과 공개된 기억을 조합해 모델에 요청한다. `TryPresentSpeech`에서 현재 대화와 장면을 다시 확인한다. 모델을 연결하지 않으면 이 경로에서는 새 말이 생기지 않는다. `Conversation.Capture()`는 NPC 저장본과 별도로 보관한다.

`SpeechTurn`과 `DialogueTurn`의 `GetDisplay(settings)`는 게임이 그릴 모델 작동 상태와 응답 시간을 반환한다. `DialogueDisplaySettings`의 `ShowModelIndicator`(기본 켬)와 `ShowResponseTime`(기본 끔)을 독립적으로 바꿀 수 있다. 두 표시를 모두 꺼도 생성과 대화 기록은 계속된다.

저장소의 `samples/Conversation`에서 직접 대화하거나 NPC끼리 대화하는 예를 볼 수 있다. `samples/Ports`와 `samples/Dialogue`에는 장르별 실행 예제가 있다. 설치와 저장 호환성은 `docs/ports.md`, 생성 대화는 `docs/conversation.md`, 검수한 표현은 `docs/dialogue.md`를 참조한다.
