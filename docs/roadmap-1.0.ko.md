# NPC Autonomy Kit 0.5.0 → 1.0 개발 계획

## 최종 목표

**1.0 완료 조건 추가** — 저사양 CPU에서 미리 작성한 대사 목록 없이, 성격·기억·감정·현재 상황에 따라 플레이어 및 NPC와 한국어로 대화한다. 네 조건을 각각 하나씩 바꾼 비교, 저장 후 후속 질문, NPC 간 역할 교대, 행동과 발화의 분리, 1·2스레드 실측을 [생성 대화 검증](verification-speech.md)으로 확인한다. 기존 700ms 기준은 선택형 표현에만 적용한다.

새 게임에 키트를 연결하면 NPC가 명령 없이 할 일을 찾고, 동료와 일을 나누며, 함께 겪은 일에 따라 다음 날의 행동과 말이 달라진다. 전투와 언어 모델이 없는 게임에서도 이 경험을 제공하고, 장르를 바꿀 때 공통 코드를 고치지 않는다.

**먼저 증명할 장면**은 영업 중인 여관이다. 에드윈이 음식을 나르면 로즈가 손님을 맞는다. 에드윈이 먼저 응대하면 로즈는 빈 그릇을 치운다. 다음 날에는 전날의 분담과 관계에 따라 먼저 돕거나 도움을 청한다. 플레이어가 거절해도 영업은 이어진다. 게임을 저장했다 다시 시작해도 그 이유와 결과가 유지된다.

먼저 저장과 대화 장애를 해결하고, 한 사람의 자율행동에서 여러 사람의 협력으로 넓힌다. 각 버전은 개발 순서를 나타내는 제안이다. 단계마다 별도 릴리스를 내거나 같은 검사를 두 번 돌릴 필요는 없다. 아래 수치 중 0.5.0 실측을 제외한 값은 제안하는 합격 기준이다.

### 운영 방식

| 담당 | 책임 |
| --- | --- |
| Codex | 작업 전에 플레이 장면, 실패 조건, 변경 범위, 검증 방법을 정한다. 구현 후 요구사항과 전체 변경을 독립적으로 대조하고 가장 위험한 반례를 확인한다. |
| Claude Code | 한 번에 한 가지 동작을 맡는다. 기존 예제로 먼저 증명하고 부족한 부분만 구현한다. 결함은 실패하는 회귀 검사부터 만들고 수정 코드, 사용 문서, 검증 기록을 함께 넘긴다. |
| 역할 전환 | Claude Code를 쓸 수 없거나 Codex가 재현한 결함을 직접 고치는 편이 효율적이면 해당 변경의 구현자를 바꾼다. 이때 Claude Code가 독립 검토한다. 검토자가 없으면 독립 검토가 남았다고 표시한다. |

- GitHub에서는 한 가지 독립적으로 검토 가능한 변경을 PR 하나로 관리한다. 한 PR의 제품 코드는 한 명이 수정한다. 두 사람이 같은 기능을 따로 구현하지 않는다. 커밋·푸시·병합·출시는 각각 승인된 범위에서만 진행한다.
- 전달할 내용은 재현 입력, 기대 결과, 변경한 파일, 검증한 커밋 또는 소스 해시, 실행 결과와 미검증 범위다. 재검토는 지적 사항과 영향 범위에 집중한다. 같은 원인이 두 번 연속 재발하거나 검토와 수정이 세 차례에 이르면 남은 원인과 결정 사항을 보고한다.
- 공개 API나 기존 저장 의미, 게임의 대본·합류 조건을 바꿔야 한다면 호환성 영향과 선택지를 먼저 제시한다. 기능이 이미 합격하면 해당 구현은 생략한다.

## 0단계 · 기존 근거 확인 완료

**목표와의 연결** — 0.5.0에서 작동하는 판단·기억·실행을 보존하고 실제 플레이에서 남은 차이에 시간을 쓴다.

기준은 [0.5.0 커밋 81cfdae](https://github.com/CianJS/npc-autonomy-kit/commit/81cfdae19e2cc1aabb88eddedcfec923a76a78f1)와 [검증 기록](https://github.com/CianJS/npc-autonomy-kit/blob/81cfdae19e2cc1aabb88eddedcfec923a76a78f1/docs/verification-0.5.md?plain=1#L5-L22)이다. RPG·카페·생존·전략·생활·스포츠에서 이식 중 공통 소스 변경 0건을 확인했다. 총 24건은 6개 장르 × 단일 DLL·개별 모듈 × .NET 10·11 조합이다.

| 0.5.0에서 재사용할 기능 | 게임에 남기는 책임과 주의점 |
| --- | --- |
| [목표와 행동 후보](https://github.com/CianJS/npc-autonomy-kit/blob/81cfdae19e2cc1aabb88eddedcfec923a76a78f1/src/Npc.Autonomy/Opportunity.cs#L7-L28), [판단과 실행](https://github.com/CianJS/npc-autonomy-kit/blob/81cfdae19e2cc1aabb88eddedcfec923a76a78f1/src/Npc.Autonomy/NpcAgent.cs#L136-L250) | 게임이 가능한 행동과 제약을 준다. `Decide`는 현재 후보 중 하나를 고른다. 목표를 스스로 시작하고 유지하는 과정은 별도로 확인해야 한다. |
| [공동 예약](https://github.com/CianJS/npc-autonomy-kit/blob/81cfdae19e2cc1aabb88eddedcfec923a76a78f1/src/Npc.Autonomy/WorkBoard.cs#L4-L24), [실행 순서](https://github.com/CianJS/npc-autonomy-kit/blob/81cfdae19e2cc1aabb88eddedcfec923a76a78f1/docs/ports.md?plain=1#L41-L64) | `TryStart` 직전 대상과 규칙을 다시 확인한다. 이동과 실제 효과는 게임이 처리하며 `TryComplete` 성공 시 한 번만 반영한다. |
| [경험 학습](https://github.com/CianJS/npc-autonomy-kit/blob/81cfdae19e2cc1aabb88eddedcfec923a76a78f1/src/Npc.Autonomy/NpcAgent.cs#L103-L134), [장기 기억](https://github.com/CianJS/npc-autonomy-kit/blob/81cfdae19e2cc1aabb88eddedcfec923a76a78f1/src/Npc.Autonomy/Recollection.cs#L6-L53) | 게임이 관찰 범위와 결과를 정한다. `Observe`와 `Remember` 중 하나로 사건을 기록한다. `Learn`은 별도 순번을 쓴다. 장기 기록의 횟수만으로 습관이 학습되지는 않는다. |
| [저장과 복원](https://github.com/CianJS/npc-autonomy-kit/blob/81cfdae19e2cc1aabb88eddedcfec923a76a78f1/docs/ports.md?plain=1#L66-L88), [대화](https://github.com/CianJS/npc-autonomy-kit/blob/81cfdae19e2cc1aabb88eddedcfec923a76a78f1/docs/dialogue.md?plain=1#L55-L93) | 키트는 NPC별 상태를 저장한다. 게임은 세계 시계·사건 순번·업무 결과를 함께 복원하고 대사 표시를 최종 승인한다. |

**검증** — 0.5.0 리뷰의 재현 자료와 기존 시험을 작업별로 연결했다. 로컬 `artifacts/claude-review-05-81cfdae/`의 재현 프로그램은 관찰용이므로 종료 코드만 믿지 말고 아래 기대 결과를 검사에 옮긴다. 개발 시작 시 기준 커밋과 실제 변경분만 대조한다.

## 1단계 · 0.5.x 저장과 대화의 신뢰성

**목표와의 연결** — 저장 후 다른 사람의 기억이 섞이거나 한 명의 느린 대화 때문에 다음 NPC까지 기다리는 문제를 먼저 없앤다.

**첫 PR은 1A에 한정한다.** 다른 인물의 신뢰와 감정이 잘못 복원되는 사례부터 실패하는 테스트로 옮긴다. 1B는 같은 실행 상태와 연관되므로 1A 뒤에 처리한다. 독립적인 1C와 1D는 모델 검증 환경을 공유한다.

| 작업 | 구현 범위와 재사용 위치 | 검증 |
| --- | --- | --- |
| **1A · 저장 일관성** | [AgentSnapshot.Validate](https://github.com/CianJS/npc-autonomy-kit/blob/81cfdae19e2cc1aabb88eddedcfec923a76a78f1/src/Npc.Autonomy/AgentSnapshot.cs#L17-L55)와 [기존 회귀 사례](https://github.com/CianJS/npc-autonomy-kit/blob/81cfdae19e2cc1aabb88eddedcfec923a76a78f1/tests/Npc.Decision.Tests/IntegrityTests.cs#L29-L85)를 기준으로 신뢰·감정의 사건 주체, 해결 근거와 장기 기억의 충돌, 기본 신뢰도·일지 용량 누락을 처리한다. | 손상본은 예약 전에 거부한다. 근거가 정상 만료된 저장과 0.4·0.5 정상본은 복원한다. 신뢰도 0과 50을 구분한다. 생략값은 지원하는 직렬화 경로에서 같은 결과 또는 같은 명시적 실패를 낸다. |
| **1B · 실행 대상** | [하위 실행기](https://github.com/CianJS/npc-autonomy-kit/blob/81cfdae19e2cc1aabb88eddedcfec923a76a78f1/src/Npc.Execution/ActionRunner.cs#L70-L110)와 [저장 진입점](https://github.com/CianJS/npc-autonomy-kit/blob/81cfdae19e2cc1aabb88eddedcfec923a76a78f1/src/Npc.Persistence/Checkpoint.cs#L26-L51)에서 대상이 고정된 명령과 자신을 대상으로 하는 행동의 계약을 구분한다. | A를 열라는 수락이 B에 적용되지 않아야 한다. 시작·중단 저장·복원·완료를 확인한다. 카페의 휴식·정리, 거절 후 다른 대상 선택은 유지한다. 모든 명령에 일괄 동일성 검사를 넣지 않는다. |
| **1C · 연쇄 지연** | [대화 서비스](https://github.com/CianJS/npc-autonomy-kit/blob/81cfdae19e2cc1aabb88eddedcfec923a76a78f1/src/Npc.Autonomy/DialogueService.cs#L25-L92), [모델 연결](https://github.com/CianJS/npc-autonomy-kit/blob/81cfdae19e2cc1aabb88eddedcfec923a76a78f1/src/Npc.LocalLlm/LlamaCppModel.cs#L29-L64), [시간 초과 검사](https://github.com/CianJS/npc-autonomy-kit/blob/81cfdae19e2cc1aabb88eddedcfec923a76a78f1/tests/Npc.Decision.Tests/DialogueTests.cs#L70-L126)를 사용한다. 대사 반환 기한과 취소 정리를 분리한다. | 느린 취소 중에도 기본 대사가 먼저 도착한다. 서버가 아직 바쁘면 다음 요청은 추가 추론 대기 없이 기본 표현을 쓴다. 늦은 응답은 캐시에 남지 않고 정상 복귀 후 모델이 다시 응답한다. 기존 연쇄 시간 초과 12/12건을 같은 조건에서 0/12건으로 만든다. |
| **1D · 설치와 배포** | [서버 시작](https://github.com/CianJS/npc-autonomy-kit/blob/81cfdae19e2cc1aabb88eddedcfec923a76a78f1/tools/Start-LocalModel.ps1#L1-L24), [데모](https://github.com/CianJS/npc-autonomy-kit/blob/81cfdae19e2cc1aabb88eddedcfec923a76a78f1/tools/Demo-Dialogue.ps1#L1-L15)의 설치 경로를 호출 위치에서 해석한다. [패키지 검사](https://github.com/CianJS/npc-autonomy-kit/blob/81cfdae19e2cc1aabb88eddedcfec923a76a78f1/verification/verify-package.ps1#L8-L34)에 대화 패키지 소비자 검사를 더한다. | 공백이 있는 상대·절대경로에서 같은 설치본을 실행한다. 빈 캐시에서 기본 단독과 대화 패키지 설치를 구별한다. 둘을 배포할 때 대화 패키지 누락은 검사 실패다. |

상대가 떠났다가 바로 돌아올 때의 기본 표현은 현재 허용된 동작이다. 5단계 장면 평가에서 문제가 관찰될 때만 조정한다. 기한을 늘리거나, 요청 사이에 고정 대기를 넣거나, 모델을 항상 끄는 방식으로 통과시키지 않는다.

## 2단계 · 0.6 명령 없는 목표와 첫 실전 연결

**목표와의 연결** — 플레이어가 매번 지시하지 않아도 NPC가 필요한 일을 발견하고 상황이 바뀌면 스스로 다음 일을 고른다.

[카페의 선점·양보 예제](https://github.com/CianJS/npc-autonomy-kit/blob/81cfdae19e2cc1aabb88eddedcfec923a76a78f1/samples/Ports/Cafe/Program.cs#L31-L49)와 [실행 중단·복원 검사](https://github.com/CianJS/npc-autonomy-kit/blob/81cfdae19e2cc1aabb88eddedcfec923a76a78f1/tests/Npc.Decision.Tests/AgentTests.cs#L58-L124)에서 시작한다. 게임은 손님 대기, 일감, 체력처럼 판단에 필요한 사실과 가능한 행동을 제공한다. 키트가 상황에 맞는 목표를 명령 없이 세우고 유지하며, 긴급 상황에는 전환하며, 원래 일이 유효하면 복귀할 수 있는지 확인한다. 개별 게임이 정답 행동을 하나만 넘기는 방식은 제외한다. 목표 생성·유지에 같은 코드가 두 장르에서 필요할 때 공통 부분만 키트에 추가한다.

《마지막 여관》의 로컬 작업에는 0.4.0 패키지와 공동 근무 코드가 있다. 게임 저장소의 `docs/cards/NPC-02.md`를 먼저 읽는다. 미커밋 작업을 보존한 별도 검증 환경에서 `RoseShift.cs`의 판단·학습·저장 경로와 `RoseChecks.cs`를 재사용한다. 초기에 새 패키지 연결과 저장 호환성만 확인해 본편 연동 위험을 드러낸다.

**검증** — 동일한 시작 장면에서 에드윈의 행동만 바꾼다. 로즈가 인사와 정리 중 남은 일을 선택하고, 업무가 사라지면 중단해야 한다. 대본 진입 시 자율행동이 물러나며 그릇·주문·매출의 중복 처리는 0건이어야 한다. 전투·모델·외부 서버 없이 실행한다. 임시 합류 조건으로 얻은 성공은 본편 검증과 구분한다.

## 3단계 · 0.7 경험에 따른 행동 변화

**목표와의 연결** — 플레이어가 같은 상황에서 어제와 다른 선택을 보고 그 이유를 이해할 수 있게 한다.

[생존 예제의 결과 학습](https://github.com/CianJS/npc-autonomy-kit/blob/81cfdae19e2cc1aabb88eddedcfec923a76a78f1/samples/Ports/Survival/Program.cs#L54-L57), [학습 검사](https://github.com/CianJS/npc-autonomy-kit/blob/81cfdae19e2cc1aabb88eddedcfec923a76a78f1/tests/Npc.Decision.Tests/ExperienceTests.cs#L12-L60), [RPG 연속 장면](https://github.com/CianJS/npc-autonomy-kit/blob/81cfdae19e2cc1aabb88eddedcfec923a76a78f1/samples/Rpg/RpgStory.cs#L11-L25)을 기준으로 과거 성공·실패와 상대별 분담 경험을 다음 목표 선택에 연결한다. 게임은 실제로 일어난 결과를 보내고, 키트는 인물별로 누적·약화·회복을 처리한다. 성격만 바꾼 대조군에서는 신중한 NPC가 대안을 제시하고 적극적인 NPC가 먼저 맡는지 확인한다.

**검증** — 현재 상황과 신뢰도가 같은 두 NPC 중 반복해서 일을 떠맡은 NPC만 다음 날 도움을 요청한다. 역할이 바뀌거나 관계가 회복되면 선택도 다시 바뀐다. 실제 연속 실행과 중간 저장·복원 후 결과를 비교한다. [판단 근거](https://github.com/CianJS/npc-autonomy-kit/blob/81cfdae19e2cc1aabb88eddedcfec923a76a78f1/docs/ports.md?plain=1#L51-L64)의 점수·관련 사건 번호로 변화 원인을 확인한다. 특정 날짜·인물 이름·정확히 일곱 번이라는 분기로 결과를 고정하지 않는다.

## 4단계 · 0.8 NPC 간 협력과 관계

**목표와의 연결** — NPC가 플레이어 외의 동료에게도 먼저 요청하고 거절·교대·화해에 따라 역할을 바꾼다.

[스포츠의 역할 분담](https://github.com/CianJS/npc-autonomy-kit/blob/81cfdae19e2cc1aabb88eddedcfec923a76a78f1/samples/Ports/Sports/Program.cs#L13-L44), [생활 예제의 관찰 차이](https://github.com/CianJS/npc-autonomy-kit/blob/81cfdae19e2cc1aabb88eddedcfec923a76a78f1/samples/Ports/Life/Program.cs#L15-L37), [사건 전달 예제](https://github.com/CianJS/npc-autonomy-kit/blob/81cfdae19e2cc1aabb88eddedcfec923a76a78f1/samples/Shared/WorldEvent.cs#L5-L23)를 연결한다. 요청 → 수락 또는 거절 → 대안 선택 → 실행 결과가 관계에 반영되는 흐름을 만든다. 관찰과 전언은 게임이 허용한 수신자에게만 전달한다. 예제의 사건 배포 코드를 배포 DLL의 기능으로 가정하지 않는다.

**검증** — 세 명이 같은 일에 접근해도 한 명만 완료한다. 담당자가 떠나면 남은 NPC가 인수한다. 요청을 거절해도 무한 재요청이나 방치 없이 대안을 고른다. 직접 경험자·목격자·전해 들은 사람·모르는 사람의 판단을 비교한다. 화해한 사건은 과거 사실로 기억하되 미해결 갈등으로 계속 벌점을 주지 않는다.

## 5단계 · 0.9 자연스러운 대화와 실제 플레이

**목표와의 연결** — 말과 행동이 같은 기억에서 나오고, 모델이 느리거나 없어도 플레이어가 영업과 상호작용을 계속할 수 있어야 한다.

[대화 예제](https://github.com/CianJS/npc-autonomy-kit/blob/81cfdae19e2cc1aabb88eddedcfec923a76a78f1/samples/Dialogue/DialogueExamples.cs#L28-L86)와 [표시 직전 검사](https://github.com/CianJS/npc-autonomy-kit/blob/81cfdae19e2cc1aabb88eddedcfec923a76a78f1/src/Npc.Autonomy/DialogueTurn.cs#L40-L98)를 사용한다. 대화할 시점·상대·사실을 확정한 후 선택형 로컬 언어 모델이 표현을 고른다. [역할 분담](https://www.youtube.com/watch?v=o2kBd_mWFJk&t=225s), [반복 거절](https://www.youtube.com/watch?v=o2kBd_mWFJk&t=368s), [선물 회상](https://www.youtube.com/watch?v=o2kBd_mWFJk&t=526s)은 비전투 장면에서도 검증한다.

| 플레이 확인 | 합격 조건 |
| --- | --- |
| 공동 근무 | 동료가 먼저 일을 맡고, 플레이어가 선점하면 말과 행동 모두 바뀐다. 대본을 가로채지 않는다. |
| 거절과 관계 회복 | 실제 횟수를 기억하고 다음 제안 방식을 바꾼다. 관계 회복 후 같은 원망을 계속 반복하지 않는다. |
| 선물과 회상 | 다른 사건 72건과 저장·복원 뒤에도 받은 사람만 적절한 상대에게 회상한다. 상대가 바뀌거나 떠나면 폐기하고 미표시 대사를 언급 처리하지 않는다. |

**검증** — 같은 사건 입력으로 모델 끔·켬·지연·연결 끊김을 비교한다. 표현을 제외한 행동, 보상, 세계 상태는 같다. 처음 보는 검토자가 디버그 표시 없이 세 장면에서 누가 왜 행동을 바꿨는지 설명할 수 있어야 한다. 어색한 시점·반복·화자 혼동은 장면별로 기록한다. 속도만으로 자연스러움을 판정하지 않는다.

《마지막 여관》에서는 실제 플레이어 조작, 정상 합류 이후의 영업, 다음 날과 저장 후 재개까지 확인한다. 합류·외형·사건 입력이 본편에 준비되지 않았다면 별도로 미검증으로 남긴다. 이를 이유로 키트가 합류 시점이나 대사를 임의로 만들지 않는다. 독립 이식과 성능 검사는 계속 진행한다.

## 6단계 · 1.0 출시 후보와 최종 검증

**목표와의 연결** — 다른 개발자가 준비된 게임에 배포 패키지와 문서만으로 같은 수준의 NPC를 연결할 수 있어야 한다.

1. **배포 기준을 고정한다.** [설치 가이드](https://github.com/CianJS/npc-autonomy-kit/blob/81cfdae19e2cc1aabb88eddedcfec923a76a78f1/docs/ports.md?plain=1#L5-L36)와 실제 공개 API·저장 버전·지원 직렬화 조합을 대조한다. 확정한 소스에서 기본 패키지와 선택형 대화 패키지를 빌드하고 버전과 DLL 해시를 기록한다. 신규 장르를 보기 전에 이 후보를 고정한다.
2. **처음 보는 비전투 장르를 이식한다.** 기존 여섯 장르와 여관의 변형을 피하고 이 단계에서 사례를 선정한다. 시간·사건·행동 실행·저장 수단이 준비된 게임에 통합 담당자가 [문서](ports.md)와 패키지를 받은 시점부터 측정한다. **2작업일 이내**에 자발적 선택, 협업 또는 거절, 경험에 따른 다음 선택, 저장 후 재개를 보여준다. 게임별 규칙과 연결 코드만 허용한다. 공통 코드 수정, 판단기 복제, 미리 정한 장면별 정답으로 통과할 수 없다.
3. **검사에서 누락되지 않도록 한다.** [장르 검사](https://github.com/CianJS/npc-autonomy-kit/blob/81cfdae19e2cc1aabb88eddedcfec923a76a78f1/verification/verify-genres.sh#L46-L69)는 새 예제 폴더를 순회하지만 합격 하한은 6개다. 신규 이름의 `PORT_PASS`와 총 7개 이상을 모두 확인한다. [엔진 실행 목록](https://github.com/CianJS/npc-autonomy-kit/blob/81cfdae19e2cc1aabb88eddedcfec923a76a78f1/verification/EngineProbe.cs#L14-L21), [Unity 플레이어](https://github.com/CianJS/npc-autonomy-kit/blob/81cfdae19e2cc1aabb88eddedcfec923a76a78f1/verification/verify-unity-player.ps1#L26-L27), [대화 검사](https://github.com/CianJS/npc-autonomy-kit/blob/81cfdae19e2cc1aabb88eddedcfec923a76a78f1/verification/verify-dialogue.ps1#L39-L48), [엔진 대화 검사](https://github.com/CianJS/npc-autonomy-kit/blob/81cfdae19e2cc1aabb88eddedcfec923a76a78f1/verification/EngineDialogueProbe.cs#L26-L27)의 고정된 여섯 장르 목록과 수를 함께 갱신한다. 검증용 코드를 고쳐도 키트 DLL은 그대로여야 한다.
4. **후보를 판정한다.** 아래 표와 [전체 검증 명령](https://github.com/CianJS/npc-autonomy-kit/blob/81cfdae19e2cc1aabb88eddedcfec923a76a78f1/docs/verification-0.5.md?plain=1#L90-L132)을 대조한다. 장르명·직업·전투 전용 분기가 공통 소스에 추가되지 않았는지 변경 내역을 확인한다. 기존 무결성 검사를 약화하지 않는다. 실패하면 원인과 영향을 받는 범위만 고치고, 배포물이 바뀌면 새 후보를 식별해 영향 검사를 다시 한다.

**검증** — 기존 6개와 신규 1개 장르, 실제 게임 검증, 저장 호환성, 아래 성능·배포 조건이 모두 통과하고 차단 결함과 미결 계약이 없어야 1.0 완료로 판정한다. 독립 이식 중 공통 코드 수정이 필요했다면 해당 시도는 실패로 남기고, 개선 후 다른 미사용 사례로 독립 이식성을 확인한다.

## 반복을 줄이는 공통 검증 규칙

| 시점 | 실행할 검사 | 남길 증거 |
| --- | --- | --- |
| 개별 변경 | 변경된 모듈의 회귀 검사와 가장 위험한 반례를 실행한다. 실제 모델이 불필요한 취소·경쟁 조건은 제어 가능한 시험용 모델로 확인한다. | 수정 전 실패와 수정 후 결과, 같은 문제를 겪지 않는 대조군 |
| 각 개발 단계 종료 | [장르 검사](https://github.com/CianJS/npc-autonomy-kit/blob/81cfdae19e2cc1aabb88eddedcfec923a76a78f1/verification/verify-genres.sh#L19-L44)를 `bash verification/verify-genres.sh portable net10.0`으로 실행한다. 여섯 장르 각각에서 그 단계의 새 동작도 검사한다. 저장·배포 경로가 달라지면 모듈판도 검사한다. | 장르별 새 동작 결과, 같은 배포 방식 안에서 동일한 DLL 해시, `source_delta=0`. 새 회귀 파일은 단일판 복사 목록에 들어갔는지 확인 |
| 대화·서버 변경과 최종 후보 | [측정 절차](https://github.com/CianJS/npc-autonomy-kit/blob/81cfdae19e2cc1aabb88eddedcfec923a76a78f1/docs/verification-0.5.md?plain=1#L49-L66)로 현재 PC에서 GPU 없이 추론 1·2스레드를 각각 측정한다. 대사 캐시를 끄고 기존 여섯 장면 × 4회로 짧은 두 후보 24건씩 측정한다. 새 장르의 결과는 별도로 제시한다. 별도로 긴 요청 직후의 짧은 요청과 복귀를 검사한다. | 정상 시 실제 모델 선택 24/24건이 각각 700ms 이내. 평균·95백분위·대체 사유·스레드·메모리 기록. 5초 연결 검사, 자유 생성, 기본 표현은 이 성공률에서 제외 |
| 최종 후보 또는 해당 경로 변경 | [배포·엔진·장기 실행](https://github.com/CianJS/npc-autonomy-kit/blob/81cfdae19e2cc1aabb88eddedcfec923a76a78f1/docs/verification-0.5.md?plain=1#L68-L132)을 사용한다. .NET 10·11 × 단일판·모듈판, Unity 편집기·Windows 플레이어, Godot .NET과 두 패키지를 확인한다. | [8명 × 512틱](https://github.com/CianJS/npc-autonomy-kit/blob/81cfdae19e2cc1aabb88eddedcfec923a76a78f1/verification/Soak/Program.cs#L8-L20)에서 연속 실행과 저장·재개 상태가 매 틱 일치한다. 128명 × 8,192틱에서는 예약 누수와 이전 실행 콜백의 잘못된 성공이 0건이어야 한다. 실제 게임의 프레임 시간과 모델 대기 시간은 분리한다. |

**한 번 실행한 결과는 공유한다.** 같은 소스·산출물·검사 입력·실행 환경의 유효한 기록은 구현자와 검토자가 함께 쓴다. 후속 단계가 앞 단계의 검사를 포함하면 한 번만 실행한다. 신규 동작을 호출하지 않는 과거 통과 기록으로 새 기능을 승인하지 않는다. 성능 수치는 현재 PC의 제한된 추론 환경에만 적용한다.

**1.0 이후 검토할 범위** — 최근 네 발화보다 긴 대화 문맥, 대규모 사회 전체의 자동 시뮬레이션, 범용 경로 탐색·애니메이션·전투 엔진, 추가 언어·플랫폼 지원. 우선순위는 실제 게임의 필요가 확인될 때 다시 정한다.
