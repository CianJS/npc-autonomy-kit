# NPC Autonomy Kit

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

실제로 확인한 결과로 `Learn`을 호출한다. 상대와 상황에 따라 서로 다른 `ExperienceKey`를 주면 학습이 섞이지 않는다. 오래 기억할 사건은 `Observe` 대신 `Remember`로 보관한다. `TryBeginDialogue`에 대화 가능한 상대와 게임이 허용한 주제를 넘기고, 표시 직전에 `TryPresentDialogue`에서 상황을 다시 확인한다. 기본 `new DialogueService()`는 모델 없이 첫 표현을 사용한다. 로컬 모델을 쓰려면 별도 `CianJS.Npc.LocalLlm` 패키지를 연결한다.

직접 대사를 쓰지 않고 대화하려면 `Conversation`과 `SpeechScene`에 두 사람의 ID와 공개할 상황, 성격, 말투를 전달한다. `Conversation.Hear`로 플레이어 입력을 넣고, NPC끼리는 빈 대화로 시작한다. `TryBeginSpeech`는 상대에 대한 신뢰·감정과 공개된 기억을 조합해 모델에 요청한다. `TryPresentSpeech`에서 현재 대화와 장면을 다시 확인한다. 모델을 연결하지 않으면 이 경로에서는 새 말이 생기지 않는다. `Conversation.Capture()`는 NPC 저장본과 별도로 보관한다.

저장소의 `samples/Conversation`에서 직접 대화하거나 NPC끼리 대화하는 예를 볼 수 있다. `samples/Ports`와 `samples/Dialogue`에는 장르별 실행 예제가 있다. 설치와 저장 호환성은 `docs/ports.md`, 생성 대화는 `docs/conversation.md`, 검수한 표현은 `docs/dialogue.md`를 참조한다.
