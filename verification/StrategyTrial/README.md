# 새 장면에서 전략 검증하기

`run <cases.json> <port> --complete-with-rules`는 추론 한도가 소진되면 이미 선택한 순서를 유지하고 CPU가 남은 단계를 찾는다. `decisions[].by`는 모델 선택이면 `model`, 남은 후보에서 CPU가 결정하면 `planner`, 한 후보만 가능하면 `rule`이다. 이 옵션을 생략한 실행과 구분한다. `queue`는 독립된 준비가 많은 사례를 선별 끔 64·128상태와 켬 1·64·128상태로 비교한다.

게임 쪽에서는 [사물과 기본 행동](../../docs/ports.md#지금-있는-물건으로-행동-만들기)을 제공한다. 완성한 순서는 입력하지 않는다. 이 검사는 C#으로 만든 논리 세계에서 동작한다. 그래픽, 물리 충돌, 음성, 실제 플레이어의 반응은 별도 검증이 필요하다.

[모델 사용 전후 비교와 재현 순서](../../docs/llm-comparison.md)에서 같은 입력을 두 경로로 실행한 결과를 볼 수 있다. [일곱 장르](examples/genres.json)는 `perturb`로 조건을 바꿀 수 있다. [배달](examples/delivery.json)은 성격만 바꾸는 실험, [바쁜 카페와 재료 소진](examples/cafe-load.json), [온실과 합주](examples/limits.json)는 탐색과 추론의 한도를 확인하는 실험이다.

저장소 루트에서 .NET 11과 PowerShell 7로 실행한다. 이 도구는 소스에만 들어 있다. 먼저 [예제](cases.json)를 다른 파일로 복사해 새로운 장면을 만든다.

```powershell
dotnet build src/Npc.LocalLlm -c Release -warnaserror
dotnet build verification/StrategyTrial -c Release -warnaserror
dotnet verification/StrategyTrial/bin/Release/net11.0/StrategyTrial.dll focus verification/StrategyTrial/examples/genres.json
dotnet verification/StrategyTrial/bin/Release/net11.0/StrategyTrial.dll queue verification/StrategyTrial/examples
dotnet verification/StrategyTrial/bin/Release/net11.0/StrategyTrial.dll check verification/StrategyTrial/cases.json
```

위 검사는 서버를 띄우지 않는다. `focus`는 기본·변경 상황에 독립 업무를 0개, 4개, 8개 추가한다. 8개 조건에서는 NPC ID를 8개 더 써서 순서에 따른 차이도 본다. 선별 전 성공한 경로의 단계·대상·비용이 바뀌거나 선별 후 게임이 완료를 확인하지 못하면 실패한다. `check`는 평소 임무만으로 막히는지 확인한 다음, 모든 행동을 본 기존 계획기의 순서로 실행과 거절을 시험한다. 실제 모델을 쓰려면 [로컬 모델](../../src/Npc.LocalLlm/README.md)을 먼저 설치하고 다음 중 한 가지 조건을 택한다. `-NoBuild`는 바로 위에서 빌드한 파일을 쓴다.

```powershell
pwsh -NoProfile -File tools/Demo-Strategy.ps1 -NoBuild -Threads 1 -GpuLayers 0 -Cases verification/StrategyTrial/cases.json
pwsh -NoProfile -File tools/Demo-Strategy.ps1 -NoBuild -Threads 2 -GpuLayers all -Cases verification/StrategyTrial/cases.json
```

`queue`는 모의 대화 응답을 보류한 채 일곱 명이 한 CPU 대기열을 공유한다. FIFO 순서와 한 프레임 한 건, 실제 행동 완료를 확인한다. 온실의 64상태와 128상태는 서로 독립된 새 시도다. 이전 탐색을 이어 간 기록이나 실제 렌더링 시간은 측정하지 않는다.

로컬 대화 서버가 실행 중이면 `queue` 명령 끝에 포트 번호를 추가한다. 모의 검사 후 새 대화 요청을 한 번 보낸다. 응답이 오기 전에 일곱 명의 작업이 모두 끝나고, 화면에 표시할 수 있는 답에 장면의 단서인 보리차가 들어 있어야 성공한다. 실제 게임 프레임 속도는 [별도 렌더링 검사](../../docs/rendering.md)로 측정한다.

## 장면 작성

- JSON 배열의 한 항목이 장면 하나다. `name`은 별도 저장에 쓰는 게임 이름이고 `goal`은 목표 ID다. `aim.done`에 관측으로 판별할 조건을 적는다. `facts`에 처음 아는 값, `names`에 각 사실과 속성의 짧은 표시 이름을 넣는다. 모델에는 표시 이름이 전달되므로 가상 자료만 쓴다.
- `duties`는 평소에 평가하는 일, `objects`는 쓸 수 있는 물건과 성질, `verbs`는 물건에 적용할 행동 틀이다. `extras`에 물건이 필요 없는 추가 행동을 넣을 수 있다. 물건 자리의 `fits`는 조합 시점의 조건, `requires`는 실행 직전에 갖출 조건, `effects`는 게임이 적용할 변화다. 역할별 속성은 물건마다 구별한다.
- 선택 항목 `personality`는 NPC의 성격 설명이다. `perturb`에 수정할 사실과 물건을 적고 `check`에는 `--perturbed`, 데모에는 `-Perturbed`를 붙이면 바뀐 조건에서 시작한다. 해결 불가능 대조는 `noSolutionExpected`를 켠다. 이 값은 모델에게 보내지 않으며, 전체 행동으로 길을 찾거나 실제로 목표를 달성하면 검사가 실패한다.
- 장면은 16개 행동, 24개 사실, 행동별 조건과 효과 각각 6개까지다. 완성한 행동 이름은 32자 이내로 구별되게 짓는다. 제안은 최대 12단계, 실제 추론은 최대 4회다. 조건이나 정답 순서를 모델에 따로 지시하지 않는다.

## 결과 해석

| 기록 | 확인할 값 |
|---|---|
| `SCENE` | 최초 시도다. `decisions`에 선택지와 실제 선택이 나온다. `rule`은 후보가 하나였으며 `model`은 모델에 물었다. `advisory_calls`는 전략 요청 횟수, `http_calls`는 실제 추론 요청 횟수다. |
| `FOLLOW` | `NpcDriver.Follow`로 실행한 순서, 게임의 초기값과 최종값, 단계별 효과를 기록한다. `state=Confirmed`와 `goal_reached=true`를 함께 확인한다. |
| `CONTROL` | 같은 행동을 모두 준 기존 계획기의 경로다. 이 결과는 최초 응답에 쓰지 않는다. |
| `PLAN_ONLY` | `check`에서 별도 NPC가 `planWhenDeferred: true`와 `spareTime: false`로 직접 세운 계획을 실행한다. `met`은 안전 조건, `confirmed`는 실제 달성 여부다. |
| `PLAN_AFTER_REFUSAL` | 첫 거절 직후의 기억으로 짧은 탐색을 별도로 실행한다. 같은 행동을 반복하지 않고 새 동의를 받는지, 대안이 없으면 멈추는지 확인한다. |
| `REPLAY` | 같은 순서로 동의, 회수, 지연, 효과 누락, 중복 콜백을 검사한다. 물건이 없는 대조는 별도로 어댑터를 호출한다. `skipped`는 검증에서 제외된 이유다. |
| `MEMORY` | 확인된 순서를 저장하고 새 게임에서 복원한다. 같은 순서와 결과, 추가 요청 0회, 권한 철회 후 효과와 남은 성공 기록 0건을 모두 확인한다. |
| `AFTER_REFUSAL` | 별도 대조에서 첫 행동의 동의를 거부한 뒤 실패 원인이 전해졌는지, 다음 제안이 달라졌는지, 실제로 해결했는지를 따로 표시한다. |
| `WORKLOAD` | 평소 상황과 여유 없는 상황에서 각각 1,000번 판단한다. `high_load`는 호출자가 여유 없음을 알려 준 조건이다. 실제 GPU 부하는 [별도 렌더링 검사](../UnityRender/strategy-load.md)에서 측정한다. |
| `SUMMARY` | `complete`는 측정과 보호 조건 충족 여부다. 모델의 거절·실패도 기록한다. `model_involved_multistep`은 모델이 적어도 한 번 선택하고 두 단계 이상을 실제 마친 경우만 센다. `rule_only_confirmed`는 따로 본다. |

거절 후의 선택까지 시험하려면 `tools/Demo-Strategy.ps1`에 `-AfterRefusal`을, 실행기를 직접 쓰면 `--after-refusal`을 붙인다. `check`에서는 거절된 번호의 제외와 짧은 탐색을 확인한다. `run`에서는 이전 제안을 그대로 재생해 첫 행동을 거절하고 같은 사물과 행동을 다시 제공한다. 거절된 단계가 제안 어디에든 다시 나오면 실패다. 대안에는 각 단계마다 새로 동의한다. `AFTER_REFUSAL`에서 `repeated`는 반복, `confirmed`는 해결, `http_calls`는 추가 모델 호출 횟수다. 선택지가 하나만 남으면 호출은 0회다. 이 대조는 첫 시도의 성공률에 합산하지 않는다.

```powershell
./tools/Start-LocalModel.ps1 -Conversation -Threads 2 -GpuLayers all -Port 0 -Run {
    param($port, $worker)
    dotnet verification/StrategyTrial/bin/Release/net11.0/StrategyTrial.dll run verification/StrategyTrial/cases.json $port --after-refusal
    if ($LASTEXITCODE) { throw "Strategy trial failed" }
}
```
