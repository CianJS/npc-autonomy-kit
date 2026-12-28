# 부하를 보고 전략을 묻기

`StrategyBudget`은 선택 사항이다. 느린 프레임이나 바쁜 장치 없이 1초가 이어졌을 때만 `StrategyAdvisor`가 새로 묻게 한다. 막는 것은 **새 전략 추론**뿐이다. 평소 판단, 경로 찾기, 기억, 대화와 이미 보낸 요청은 그대로다.

## 게임에 붙이기

게임마다 `StrategyBudget`, `StrategyAdvisor`, 모델을 하나씩 만들어 모든 NPC가 공유하고 가장 급한 NPC부터 묻는다. 아래에서 `stuck`, `Urgency`, `OfferedTo`, `NameOf`는 게임이 준다.

```csharp
using var model = new LlamaCppStrategyModel(18083);
await StrategyAdvisor.PrepareAsync(); // 로딩 중 한 번. 프레임 안에서 Wait나 Result로 기다리지 않는다.
using var advisor = new StrategyAdvisor(model);
var budget = new StrategyBudget(); // 모델 서버가 CPU만 쓰면 new StrategyBudget(cpuOnly: true)
using var load = WindowsInferenceLoad.Start(budget.ReportLoad); // 64비트 Windows의 실제 CPU·GPU 부하

// 프레임마다
budget.ReportFrame(lastFrameMilliseconds);
if (budget.HasSpareTime && !advisor.IsBusy) // 목록을 만들기 전에 값싼 조건부터 본다.
    foreach (var (npc, plan, goalId) in stuck.OrderByDescending(s => Urgency(s)))
        if (advisor.TryRequest(npc, plan, goalId, OfferedTo(npc), NameOf, budget.HasSpareTime) != null) break;
```

- 기준은 `FrameBudget`과 같다. 20ms를 넘는 프레임, 평균 17.5ms 초과, CPU 0.90 이상, 게임의 GPU 0.75 이상(0.62 아래로 내려갈 때까지 유지), 0.5ms 이상의 GPU 대기가 모두 여유 없음이다.
- 프레임 보고가 0.25초, 알리던 부하가 1초 넘게 끊기면 다시 1초 동안 여유가 이어져야 한다. 두 프레임 사이에 부하 보고가 재개돼도 같다. 계속 바쁜 게임에서는 한 번도 묻지 않을 수 있다.
- 계속 바쁠 때 짧은 탐색을 쓰려면 `new StrategyAdvisor(model, planWhenDeferred: true)`로 만들고 위 바깥 조건을 `if (!advisor.IsBusy)`로 바꾼다. 여유가 없어도 막힌 목표가 새로 생겼을 때 한 번 요청하고, 받은 `request`를 보관해 `Ready`가 끝나면 `Follow`로 확인한다. 매 프레임 모든 NPC의 행동 목록을 다시 만들지 않는다. `request.FromPlanner`이면 모델 호출 없이 사물과 행동의 조건·비용을 비교했다.
- Windows가 아니면 `load`를 만들지 말고 직접 잰 값을 약 0.2초마다 `ReportLoad`에 알리거나 프레임만 알린다. 측정을 그만두면 `ReportLoad(-1, -1)`을 부른다. 부하를 모르면 60fps로 제한된 게임의 높은 GPU 사용률은 보이지 않는다.
- 목표가 30fps이거나 여유를 직접 정하는 게임은 `StrategyBudget` 없이 자기 값을 `spareTime`에 넘긴다.

## 측정하기

아직 실행하지 않았으며 결과도 없다. `StrategyProbe.cs`는 `-StrategyPort`를 줄 때만 동작한다. 서버는 미리 띄워 준비 추론까지 마친다. 먼저 `dotnet build -c Release`와 `-Unity` 빌드가 필요하다.

```powershell
$step = @{ Built = $benchPath; Port = 0; Width = 3840; Passes = 9; Warmup = 120; Frames = 1200; LoadStep = $true }
./verification/measure-render.ps1 @step                                                    # 기준: 전략 코드 없음
./verification/measure-render.ps1 @step -StrategyPort $strategyPort -StrategyMode always   # 450번 프레임에 바로
./verification/measure-render.ps1 @step -StrategyPort $strategyPort -StrategyMode always -WarmUpStrategy
./verification/measure-render.ps1 @step -StrategyPort $strategyPort -StrategyMode guarded  # 450번부터 여유가 생기면
./verification/measure-render.ps1 @step -StrategyPort $strategyPort -StrategyMode adaptive # 450번에 여유가 없으면 짧은 탐색
```

`-LoadStep`을 빼면 끝까지 무거운 대조 실행이다. 같은 빌드로 순서를 바꿔 여러 번 실행하고 느려진 결과도 함께 적는다.

`-WarmUpStrategy`는 플레이어 시작 시 `StrategyAdvisor.PrepareAsync()`로 첫 판단과 전략 전달에 필요한 공통 코드를 별도 스레드에서 준비한다. 준비용 NPC와 세계만 쓰고 실제 모델에 요청하지 않는다. 한 런타임에서는 같은 작업을 공유한다. 모델 적재와 서버 예열은 별도다. 게임에서도 로딩 중 호출하고, 준비가 끝난 뒤 게임을 시작하려면 로딩 함수에서 비동기로 기다린다. 실제 장면의 목표와 사물을 만들고 묻는 시점은 두 조건에서 같다.

`strategy.json`의 `dispatchMs`는 준비를 시작하는 데 든 시간이고 `preparationMs`는 시작부터 완료까지의 시간이다. `preparedAtEvent`가 거짓이면 목표가 발생할 때까지 준비되지 않은 것이다. `decisionMs`와 `enqueueMs`는 사건 시점의 첫 판단과 요청을 만드는 시간이다. `frames.csv`에서 사건 프레임과 모델 응답 대기 구간을 따로 비교한다. 준비로 첫 요청 비용이 줄어도 같은 GPU에서 추론할 때의 경합은 남을 수 있다.

- 막힌 목표 하나에 서로 다른 도구로 푸는 두 단계짜리 방법 두 개와 무관한 행동 하나를 준다. 답은 기록만 하고 맞는지 확인하거나 세계에 적용하지 않는다. `answer`는 어댑터가 받아들인 번호이며 서버의 원문이 아니다.
- `always`, `guarded`, `adaptive`는 같은 센서와 프레임 보고를 쓴다. 기준 실행에는 센서도 없으므로 기준과의 차이에는 센서 비용이 들어간다. `fromPlanner=true`인 제안은 `modelCalls=0`이어야 한다. 이 검사는 제안 시점까지 측정한다. 행동 완료와 동의는 별도로 [장면 검사](../StrategyTrial/README.md)에서 확인한다.
- `strategy.csv`는 프레임마다 여유, 미룸, 응답 대기와 그때의 부하를, `strategy.json`은 보낸 프레임과 걸린 시간을 남긴다. 프레임 시간은 기존 `frames.csv`를 쓴다.
- `NotAsked`는 끝까지 미뤘다는 뜻이고 `Pending`은 마지막 프레임까지 답이 오지 않았다는 뜻이다. 묻지 않은 실행으로 추론 비용이 없다고 말하지 않는다.
