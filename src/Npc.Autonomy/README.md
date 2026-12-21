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
var plan = npc.Decide(jobs);
if (npc.TryStart(plan, _ => pending) && npc.TryComplete(npc.CurrentToken, _ => pending))
    pending = false;
```

같은 세계의 NPC와 플레이어는 `WorkBoard`를 공유한다. 게임 스레드에서 `AdvanceTo(tick)`으로 시간을 진행한다. 평가와 검증 함수는 상태를 읽기만 한다. `TryComplete`가 성공할 때 보상이나 자원 변경을 적용한다. `Capture(gameId)`로 얻은 상태를 게임과 함께 저장하고, 불러올 때 새 보드에 `NpcAgent.Restore(gameId, npcId, snapshot, board)`를 호출한다. 진행 중인 행동의 토큰은 새로 받는다.

0.5.0부터 중요한 사건을 `Observe` 대신 `Remember`로 보관할 수 있다. `TryBeginDialogue`에 대화 가능한 상대와 게임이 허용한 주제를 넘기고, 표시 직전에 `TryPresentDialogue`에서 상황을 다시 확인한다. 기본 `new DialogueService()`는 모델 없이 첫 표현을 사용한다. 로컬 모델을 쓰려면 별도 `CianJS.Npc.LocalLlm` 패키지를 연결한다.

저장소의 `samples/Ports`와 `samples/Dialogue`에 장르별 실행 예제가 있고 `docs/ports.md`와 `docs/dialogue.md`에 설치와 저장 호환성, 대화 처리 절차가 있다.
