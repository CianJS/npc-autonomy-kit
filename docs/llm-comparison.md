# NPC에게 로컬 LLM이 필요한 순간

**NPC가 스스로 일하고 문제를 풀게 하려면 우선 모델 없이 시작하세요.** 두 가지 방법으로 같은 목적을 이룰 수 있을 때 성격을 짧은 글로 알려 주고 선택을 맡기거나, 기억을 반영한 대사를 매번 새로 표현하고 싶을 때 로컬 LLM이 유용합니다. 꼭 지켜야 할 약속이나 자원 한도는 게임의 조건으로 명시하세요.

아래는 [PR #6](https://github.com/CianJS/npc-autonomy-kit/pull/6)의 [`7fbcfc7` 소스](https://github.com/CianJS/npc-autonomy-kit/tree/7fbcfc7ce2e566e7039dc54f162668ced8173247)로 2026년 12월 28일에 실행한 비교입니다. 예제는 게임 상태와 완료 신호를 모사한 C# 환경에서 실행했습니다. `v1.0.0` 다운로드에는 이 전략 요청 API가 없습니다.

## 행동은 누가 결정하나요?

게임은 NPC가 볼 수 있는 사실, 물건의 쓰임, 행동 조건과 효과를 제공합니다. 키트는 그 안에서 목표를 세우고 행동을 조합합니다. 예를 들어 수로가 막힌 마을에 식량 세 상자를 보내야 할 때, 보급선을 쓰던 NPC는 노새로 한 상자씩 세 번 옮기고 배급을 시작했습니다. **이 순서 전체를 미리 작성하지 않았고 모델 호출도 없었습니다.**

| 필요한 기능 | 모델 없이 | 로컬 LLM을 연결하면 |
| --- | --- | --- |
| 일상적인 자율 행동 | 욕구와 경험을 반영해 일정을 정하고, 사건에 개입하고, 부탁을 수락하거나 거절합니다. | 같은 코어가 판단합니다. 대화와 행동 제안은 따로 켤 수 있습니다. |
| 평소 업무만으로 목표에 도달할 수 없을 때 | 추가 행동을 포함한 짧은 탐색을 켜면 비용 순으로 경로를 찾습니다. | 키트가 목표에서 거꾸로 필요한 조건을 찾습니다. 후보가 하나면 그대로 진행하고, 여러 개면 모델이 표시된 행동을 하나 고르거나 거절합니다. |
| 성격과 선택 | 게임이 정한 선호도와 비용을 쓸 수 있습니다. 짧은 탐색은 성격 문장의 뜻을 해석하지 않습니다. | 허용된 선택지 사이에서 성격 문장과 상황을 참고합니다. 선택이 의도와 맞는지 확인해야 합니다. |
| 대화 | 행동만 보여 주거나 게임이 준비한 문장을 쓸 수 있습니다. | 게임이 건넨 기억, 말투, 감정과 최근 대화를 바탕으로 새 문장을 생성합니다. |
| 권한과 결과 | 게임이 동의, 행동 가능 여부와 실제 효과를 확인합니다. | 같은 검사를 거칩니다. 모델이 새 실행 명령을 등록하거나 세계 상태를 직접 바꿀 수 없습니다. |

[기본 계획](ports.md#여러-단계를-스스로-이어-가기)과 [추가 행동 탐색](ports.md#막힌-목표의-순서를-로컬-모델에-묻기)을 구분하세요. 이 비교의 모든 장면은 평소 임무만 주면 `NoRoute`가 되도록 만들었습니다. 양쪽에 **같은 추가 행동**을 준 뒤 새로 계획하도록 했습니다.

- **짧은 탐색**은 `new StrategyAdvisor(planWhenDeferred: true)`로 선택합니다. 실험은 호출 감지용 대역을 넣고 `spareTime: false`로 요청해 대역 호출 0회를 확인했습니다. [탐색 한도](../src/Npc.Autonomy/Planning.cs)는 `Aim`이 정한 범위에서 최대 64개 상태와 12단계입니다.
- **LLM 연결**은 [후보를 좁히는 코드](../src/Npc.LocalLlm/StrategyFrontier.cs)와 [모델의 선택](../src/Npc.LocalLlm/LlamaCppStrategyModel.cs)을 함께 씁니다. 한 제안에 최대 4회 추론하고 12단계까지 연결합니다. 이미 보낸 요청이 실패해도 짧은 탐색으로 자동 재시도하지 않습니다.
- **일반 계획기 대조**는 별도 NPC에게 가능한 행동을 처음부터 전부 주고 일반 탐색을 실행합니다. 이 예제의 상태 한도는 기본값 512개입니다. 대조 결과는 어느 쪽에도 전달하지 않았습니다.

## 일곱 장르에서 길을 찾았나요?

[카페·생활·리듬·RPG·스포츠·전략·생존](../verification/StrategyTrial/examples/genres.json)에서 기본 조건과 자원·시간·환경을 바꾼 조건을 각각 새로 시작했습니다. 첫 제안 한 번을 그대로 실행하고 게임 상태에서 목표 달성을 확인했습니다.

| 관측 | 짧은 탐색 | LLM 연결, GPU |
| --- | ---: | ---: |
| 기본 조건에서 완료 | 7/7 | 7/7 |
| 조건을 바꾼 뒤 완료 | 7/7 | 7/7 |
| 첫 시도에서 완료한 행동 | 37단계 | 37단계 |
| 모델이 직접 선택한 단계 | 0 | 9 |
| 같은 첫 행동을 거절한 별도 실험에서 대안으로 완료 | 9/14 | 9/14 |
| 거절한 행동을 다시 제안 | 0/14 | 0/14 |

**14개 중 13개는 행동 순서까지 같았습니다.** 카페에서만 짧은 탐색은 통원두를 갈았고, LLM은 밀봉한 원두 가루를 꺼냈습니다. 두 NPC 모두 핸드 드리퍼로 커피를 내려 손님에게 건넸지만 남은 재료가 달라졌습니다. 이 표본에서는 LLM을 연결해도 해결 건수가 늘지 않았습니다.

LLM을 연결한 14개 중 실제 추론은 8개 장면에서만 발생했습니다. 37단계 중 28단계는 후보가 하나였습니다. 확인된 순서를 저장한 뒤 새 세계에 불러오자 14개 모두 같은 결과를 냈고 추가 추론은 없었습니다.

거절 실험은 GPU 실행에서 고른 첫 행동을 거절하고 **같은 거절 기록**을 두 경로에 줬습니다. 5개 장면은 양쪽 모두 멈췄습니다. 부목 사용을 거절한 RPG에서는 모델이 천막으로 들것을 먼저 만들고, 짧은 탐색은 퇴로부터 확보하기 시작했습니다. 두 경로 모두 부상자를 대피시켰습니다.

## 성격을 바꾸면 달라지나요?

[편지 배달](../verification/StrategyTrial/examples/delivery.json)에서 자전거는 동전 2개와 3분, 걷기는 동전 0개와 25분이 듭니다. 시작할 때 동전은 3개입니다. 네 NPC 각각의 ID, 목표, 사실, 비용, 도구와 보기 순서를 그대로 두고 **성격 문장만** 바꿨습니다. 두 행동의 계획 비용은 같습니다. 실행 전에 서두르면 자전거, 절약하면 도보를 선호한다는 기준을 정했습니다.

| 성격 | 짧은 탐색 | LLM 연결, GPU |
| --- | --- | --- |
| 빨리 끝내고 싶고 비용에는 개의치 않음 | 자전거 3명, 도보 1명 | 자전거 3명, 도보 1명 |
| 시간이 걸려도 푼돈까지 아낌 | 자전거 3명, 도보 1명 | 도보 4명 |
| 성격을 바꾼 뒤 선택을 바꾼 NPC | 0/4 | 3/4 |

모두 편지를 배달했습니다. LLM을 켠 한 명은 서두를 때도 걸었습니다. 이 작은 실험은 자유롭게 적은 성격이 선택에 영향을 준 사례입니다. 모든 NPC가 일관되게 행동한다는 보장은 없습니다. “동전은 최소 두 개 남긴다”처럼 필수 조건이라면 목표나 행동 조건에 넣으세요.

[여관 예제](../samples/Conversation/OwnPlanScene.cs)에서 누리는 두 방식 모두 온천 약속 때문에 첫 창고 정리 부탁을 거절했습니다. 저장하고 불러온 뒤 두 번째 부탁에는 따라갔습니다. 모델을 켜자 첫 거절에 다음 문장이 추가됐습니다.

> 죄송하지만 오늘 저녁에는 온천에 가기로 결정해서, 창고 정리는 어려울 것 같습니다.

게임이 거절 여부와 말할 이유를 먼저 정해 전달했습니다. 모델이 표현을 만들었고 예제는 온천을 언급했는지 확인했습니다. 같은 검사의 화난 날 대사는 게임이 미리 작성했습니다.

## 어느 쪽이 막히나요?

탐색과 추론 한도를 확인하려고 [카페의 업무와 재료](../verification/StrategyTrial/examples/cafe-load.json), [온실과 합주](../verification/StrategyTrial/examples/limits.json)를 따로 구성했습니다. 위 14개와 합산하지 않았습니다.

| 조건 | 짧은 탐색 | LLM 연결, GPU | 모든 행동을 받은 일반 계획기 |
| --- | --- | --- | --- |
| 커피 준비와 무관한 일 10개를 더해 총 15개 행동 | 제안 없음 | 원두 가루 봉지 열기 → 드립 → 제공 | 통원두 갈기 → 드립 → 제공 |
| 네 화단에 모종을 심고 물을 준 뒤 온실 개방 | 제안 없음 | 4회 추론 후 한도 도달 | 9단계로 완료 |
| 스틱과 페달 중 하나를 매 박 고르고 다섯 박 뒤 합주 | 6단계로 완료 | 4회 추론 후 한도 도달 | 6단계로 완료 |
| 통원두와 원두 가루가 모두 소진된 카페 | 중단 | 추론 없이 중단 | 경로 없음 |

바쁜 카페에서 키트는 목표와 무관한 일을 걸러 낸 뒤 모델에 **통원두 갈기와 봉지 열기**만 제시했습니다. 다섯 박 합주는 선택이 다섯 번 필요해 요청 한도를 넘었습니다. 완성하지 못한 제안은 실행하지 않았습니다.

**LLM을 켜야만 풀린 장면은 없었습니다.** 별도 대조에서 모든 행동을 처음부터 받은 일반 계획기는 위 14개와 추가 실험의 해법이 있는 3개에서 모두 경로를 찾았습니다. 그 경로를 실행해 목표 달성까지 확인했습니다. 게임이 노출하지 않은 행동은 후보에 들어가지 않습니다. 이 실험으로 임의의 상황을 전부 해결할 수 있다고 판단할 수는 없습니다.

## 제안을 기다리는 시간

기본 7개 장면에서만 별도로 측정했습니다. 각 설정에서 같은 순서로 한 번씩 실행했고 모두 7개를 완료했습니다. 거절 실험은 끄고, 모델을 연결한 각 설정에서 총 8회 추론했습니다. 단위는 밀리초입니다.

| 설정 | 첫 장면 | 다음 6개 범위 | 7개 중앙값 |
| --- | ---: | ---: | ---: |
| 모델 없는 짧은 탐색 | 9.0 | 0.1–0.6 | **0.2** |
| Vulkan, GPU 33/33 레이어, 2스레드 | 340.7 | 102.0–193.9 | **132.6** |
| GPU 끔, CPU 2스레드 | 5,985.8 | 3,851.6–6,392.0 | **4,509.5** |
| GPU 끔, CPU 1스레드 | 12,463.3 | 8,121.9–12,600.7 | **9,551.4** |

`latency_ms`는 판단을 시작해 제안이 결정되기까지 경과한 시간입니다. 서버 시작, 실제 행동을 마칠 때까지의 시간, 게임의 프레임 시간은 제외했습니다. 첫 장면은 연결과 초기화 비용을 포함할 수 있고 이후에는 공통 입력의 캐시가 영향을 줄 수 있습니다. 스포츠에서 CPU 두 설정은 패스를, GPU는 스크린을 선택했습니다. 실행 환경을 바꾸면 같은 모델의 선택도 달라질 수 있습니다.

- Windows x64, .NET 11, Ryzen 9 5900X, RTX 3070 Ti 8GB에서 [Kanana 1.5 2.1B Instruct 2505 Q4_K_M](../tools/LocalModel.ps1)을 사용했습니다. CPU 전용 시험은 추론과 배치 스레드를 함께 제한하고 서버에 논리 CPU 1개 또는 2개를 배정했습니다. 실제 저사양 기기나 렌더링 중 성능은 별도 확인이 필요합니다.
- [llama.cpp](../tools/Start-LocalModel.ps1) b13368, 문맥 2,048토큰, 슬롯 1개, 온도 0, 제안 제한 시간 20초입니다. 답변은 후보 이름 하나 또는 거절로 제한합니다. 서버 시작은 GPU 3.49초, CPU 2스레드 2.40초, 1스레드 3.25초가 별도로 들었습니다.
- 저사양에서는 평소 업무와 확인된 순서를 우선 사용하세요. 새 계획이 필요하면 `planWhenDeferred: true`를 켜고 여유가 없을 때 `spareTime: false`를 전달합니다. 게임은 로딩 중 `await StrategyAdvisor.PrepareAsync()`로 요청 코드를 준비하고 플레이 중에는 제안을 비동기로 확인할 수 있습니다. [렌더링과 함께 측정한 기록](../verification/UnityRender/strategy-load.md)도 참고하세요.

## 직접 비교하기

이 문서가 포함된 소스의 루트에서 .NET 11 SDK와 PowerShell 7로 실행합니다. [실행기 설명](../verification/StrategyTrial/README.md)에 각 로그의 의미가 있습니다.

```powershell
dotnet build src/Npc.LocalLlm -c Release -warnaserror
dotnet build verification/StrategyTrial -c Release -warnaserror
$trial = 'verification/StrategyTrial/bin/Release/net11.0/StrategyTrial.dll'
$scenes = 'verification/StrategyTrial/examples'
dotnet $trial check "$scenes/genres.json" --after-refusal
dotnet $trial check "$scenes/genres.json" --perturbed --after-refusal
dotnet run --project samples/Conversation -c Release -- --own-plan --offline --verify
```

실제 모델 비교에는 Windows x64와 [로컬 모델 설치](../src/Npc.LocalLlm/README.md)가 필요합니다. 이미 설치했다면 첫 줄을 건너뜁니다.

```powershell
./tools/Install-LocalModel.ps1 -Conversation
./tools/Demo-Strategy.ps1 -NoBuild -Threads 2 -GpuLayers all -Cases "$scenes/genres.json" -AfterRefusal
./tools/Demo-Strategy.ps1 -NoBuild -Threads 2 -GpuLayers all -Cases "$scenes/genres.json" -AfterRefusal -Perturbed
./tools/Demo-Conversation.ps1 -Threads 2 -GpuLayers all -PreferGame -OwnPlan -Verify
```

- **달성 여부**는 모델 없이 `PLAN_ONLY.confirmed`, 모델을 켜면 `FOLLOW.state=Confirmed`와 `goal_reached=true`로 확인합니다. `CONTROL`과 `REPLAY`의 `unchanged`는 `check`에서 일반 계획기가 찾은 경로와 실행 결과입니다. `SUMMARY.complete`는 안전 검사와 측정이 끝났다는 뜻입니다.
- **거절 후 대안**은 같은 `run`의 `AFTER_REFUSAL`과 `PLAN_AFTER_REFUSAL`을 비교합니다. `SCENE.http_calls`는 최초 제안에서 실제로 모델을 부른 횟수입니다.
- **시간 비교**는 기본 조건에서 거절 검사를 빼고 실행합니다. GPU는 `-Threads 2 -GpuLayers all`, CPU는 `-Threads 2 -GpuLayers 0`과 `-Threads 1 -GpuLayers 0`을 사용합니다.
- **한도 비교**는 `genres.json` 대신 `limits.json`과 `cafe-load.json`을 각각 사용합니다. 기본 조건에서 거절 검사를 뺍니다.

배달 비교는 다음과 같이 성격 문장만 바꾼 사본을 만듭니다. 배열의 순서가 NPC ID를 결정하므로 순서를 유지합니다.

```powershell
$fast = "$scenes/delivery.json"
$frugal = "artifacts/delivery-frugal.json"
$people = Get-Content -Raw -Encoding utf8 $fast | ConvertFrom-Json
foreach ($person in $people) {
    $person.personality = '시간이 걸려도 지출을 꺼리고 푼돈까지 아끼는 꼼꼼한 성격'
}
ConvertTo-Json -InputObject $people -Depth 16 | Set-Content -Encoding utf8 $frugal
foreach ($sceneFile in $fast, $frugal) {
    dotnet $trial check $sceneFile
    if ($LASTEXITCODE) { throw "배달 장면 검사 실패" }
}
./tools/Start-LocalModel.ps1 -Conversation -Port 0 -Threads 2 -GpuLayers all -PreferGame -NoPoll -Run {
    param($apiPort, $worker)
    foreach ($sceneFile in $fast, $frugal) {
        dotnet $trial run $sceneFile $apiPort
        if ($LASTEXITCODE) { throw "배달 장면 측정 실패" }
    }
}
```
