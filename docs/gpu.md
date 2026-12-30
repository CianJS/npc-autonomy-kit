# 로컬 대화 GPU 가속

[생성 대화](conversation.md) · [여관 현장 반응](social.md) · [검수 대사 선택](dialogue.md)

1.0 소스에 포함된 Windows x64 실행기는 같은 PC의 Vulkan 장치를 우선 사용한다. GPU가 맡는 부분은 로컬 언어 모델의 추론이다. 행동 선택, 동의 확인, 저장과 복원은 모델을 끈 상태에서도 그대로 동작한다. 기본 방식인 서버 하나를 쓸 때는 게임과 모델이 서버의 주소와 포트로 연결되므로 게임의 C# 코드를 바꿀 필요가 없다. 한 문장 답변과 [부하에 맞춘 서버 선택](#부하에-맞춰-서버-고르기)은 직접 켜는 선택 기능이며, 필요한 코드는 아래에서 따로 설명한다.

## 사용법

기존 `v1.0.0` 배포 파일은 CPU 전용이다. 이 소스의 `tools` 폴더에서 제공하는 스크립트 세 개(`Install-LocalModel`, `LocalModel`, `Start-LocalModel`)를 함께 사용한다. 서버 하나를 쓰는 기본 방식에는 이 세 개면 된다. PowerShell 7에서 저장소 루트를 연다.

```powershell
./tools/Install-LocalModel.ps1 -Conversation
./tools/Demo-Conversation.ps1 -Social -Verify
```

첫 명령은 설치하거나 CPU 전용 설치를 갱신할 때만 필요하다. 기본 위치에서 두 모델은 [llama.cpp b13368 Windows Vulkan 배포본](https://github.com/ggml-org/llama.cpp/releases/tag/b13368) 한 개를 공유한다. 기존에 해시가 일치하는 가중치는 다시 받지 않는다. 추가 Vulkan 압축 파일은 약 30.7 MB다. 별도 경로를 지정하려면 설치와 시작에 같은 `-Directory`를 사용한다.

| 시작 또는 데모 옵션 | 동작 |
| --- | --- |
| 생략 또는 `-GpuLayers auto` | 첫 번째 Vulkan 장치에 맞춰 적재량을 조절한다. 런타임이 설치되지 않았거나 GPU를 초기화할 수 없으면 CPU로 시작한다. |
| `-GpuLayers all` | 모델 레이어 전체를 GPU에 올리지 못하면 오류로 종료한다. GPU 성능을 측정할 때 사용한다. |
| `-GpuLayers 8` | 최대 8개 레이어를 GPU에 올리고 나머지는 CPU로 처리한다. GPU가 필요하다. |
| `-GpuLayers 0` | CPU 전용 실행 파일을 사용한다. GPU 런타임까지 생략하려면 설치할 때 `-CpuOnly`를 사용한다. |
| `-PreferGame` | 준비가 끝난 모델 서버의 CPU 우선순위를 `BelowNormal`로 낮춘다. 이미 `Idle`이면 유지한다. 생략하면 우선순위를 바꾸지 않는다. |

`-Threads`는 CPU 추론·배치 작업의 스레드 수다. GPU 사용 여부는 준비 완료 로그의 `backend`와 `gpu_layers`로 확인한다. 예를 들어 `backend=Vulkan gpu_layers=33/33`이면 서버가 33개 레이어 전부를 올렸다는 뜻이다. 설치 파일의 해시가 다르면 실행을 중단한다. 게임이나 테스트가 시작된 뒤에는 예외가 발생해도 CPU로 다시 실행하지 않는다.

`-PreferGame`은 게임과 모델이 부족한 CPU 시간을 나눠 쓸 때 시도한다. GPU 우선순위와 모델 품질 설정은 바꾸지 않으며 대사가 늦어질 수 있다. CPU 자원을 제한해 함께 쓰게 한 시험에서 스레드 1개일 때는 응답 대기 중 프레임 시간의 99백분위가 개선됐지만, 스레드 2개일 때는 전체 구간의 99백분위가 조금 나빠졌다. 같은 `backend`와 `gpu_layers`인지 확인하고 자신의 게임에서 켠 결과와 끈 결과를 비교한다. 자세한 조건은 [렌더링 병행 측정](rendering.md)에 있다.

짧은 대답이 어울리는 게임에서는 [한 문장 답변](conversation.md#한-문장으로-답하기)으로 추론량을 줄일 수 있다. 서버 옵션이 아니므로 게임에서 모델 객체를 만들 때 켠다. 효과와 편차는 [4K 병행 측정](rendering.md#-singlesentence의-효과)에 정리했다.

무거운 3D 장면과 함께 쓴다면 24개 레이어부터 시험해 본다. 둘 중 한 명령으로 서버를 띄운다.

```powershell
# CPU에 여유가 있고 평소의 짧은 대답을 빨리 받고 싶을 때
./tools/Start-LocalModel.ps1 -Conversation -GpuLayers 24 -Threads 2

# 게임이 CPU를 많이 쓸 때
./tools/Start-LocalModel.ps1 -Conversation -GpuLayers 24 -Threads 1
```

게임에서는 장면에 맞는 답변 길이를 고른다.

```csharp
using var model = new LlamaCppModel(18083, singleSentence: true); // 평소의 짧은 대답
// 이유나 사연이 중요한 이야기에는 기본값인 new LlamaCppModel(18083)을 쓴다.
```

CPU 경쟁이 없는 [4K 시험](rendering.md#레이어-24개-cpu-경쟁-없음)에서 스레드 2개에 한 문장을 켜자 응답 중앙값이 833ms에서 542ms로 줄었지만, 20ms를 넘은 프레임은 3,600개 중 28개에서 31개로 늘었다. [CPU 경쟁을 더한 시험](rendering.md#cpu-경쟁을-더한-시험)에서 한 문장은 스레드 1개로 3회 모두, 별도로 실행한 스레드 2개로는 3회 중 1회 성공했다. PC 한 대에서 적은 횟수로 얻은 출발점일 뿐 응답 시간을 보장하지 않는다. 레이어, 스레드, 답변 길이는 부하에 따라 자동으로 바뀌지 않으므로 자신의 게임에서 비교해 정한다.

게임에 연결할 때는 세션 시작 시 서버를 한 번 띄우고 준비 완료 뒤 `127.0.0.1:18083`으로 요청한다. 대화마다 서버를 새로 띄우면 초기화 비용이 반복된다.

```powershell
./tools/Start-LocalModel.ps1 -Conversation -Threads 2
```

자동 모드의 [메모리 맞춤 옵션](https://github.com/ggml-org/llama.cpp/blob/b13368/tools/server/README.md)은 시작 시점의 가용 메모리에서 1,536 MiB를 남기는 것을 목표로 한다. 이후의 게임 렌더링 부하까지 반영하지는 않는다. 장면 전환 때 그래픽 메모리가 부족하면 다음 시작 시 레이어 수를 줄이거나 CPU 모드를 택한다.

## 부하에 맞춰 서버 고르기

게임의 해상도와 렌더링 품질을 유지하면서 60fps를 목표로 할 때 시험할 선택 기능이다. 같은 모델을 GPU 서버와 Relief 서버에 하나씩 미리 띄우고, 대사 요청을 보내는 순간에만 최근 부하를 보고 한쪽을 고른다. Relief 서버는 기본적으로 33개 레이어 중 8개를 GPU에 올리고(8/33) 나머지 25개는 CPU에서 처리해 렌더링에 GPU를 더 남긴다. 대신 CPU와 메모리를 더 쓰고 답이 늦어질 수 있다. 게임의 그래픽을 낮추거나 답변을 짧은 한 문장으로 제한하지 않는다.

이 기능은 현재 1.0 소스 빌드에서 직접 켜야 하며, 이미 공개된 1.0.0 압축 파일과 NuGet 패키지에는 없다. 이전 소스에서 이 기능을 쓰던 게임도 공개 API가 그대로이므로 연결 코드를 바꿀 필요가 없다. **60fps도, 그래픽 메모리(VRAM)의 여유도 보장하지 않는다.** Relief를 고른 동안에도 모든 레이어를 올린 GPU 서버가 VRAM을 계속 차지한다. 게임이 혼자서도 60fps를 내지 못하거나 CPU와 GPU가 모두 붐비면 느린 프레임이 남는다.

이전 선택 기준과 Relief 12/33 레이어로 진행한 RTX 3070 Ti PC의 4K 비교에서는 GPU 서버 하나를 고정해 쓴 쪽이 더 나았다. 고정 방식은 3회 모두 프레임 기준을 지켰고 응답 중앙값이 801ms였다. 자동 선택은 3회 중 2회만 지켰고 1,301ms였다. 이 수치는 현재 기본값의 결과가 아니다. 서버 하나로 프레임이 안정적이라면 그대로 쓰고, 추론 때문에 렌더링 GPU가 모자랄 때 이 기능을 켜서 비교한다.

### 1. 서버 두 개 띄우기

PowerShell 7로 저장소 루트에서 실행한다. 이미 Vulkan 런타임까지 설치했다면 첫 명령은 생략한다. 시작 스크립트는 같은 폴더의 `LocalModel.ps1`, `Start-LocalModel.ps1`을 함께 사용한다.

```powershell
./tools/Install-LocalModel.ps1 -Conversation
./tools/Start-AdaptiveModel.ps1
```

`Adaptive dialogue ready.`가 나오면 두 서버가 모두 준비된 것이다. 게임 로딩 중에 시작해 세션 동안 계속 쓴다.

| 서버 | 기본 포트 | 기본 설정 | 바꾸는 옵션 |
| --- | ---: | --- | --- |
| GPU | 18083 | 모든 레이어를 GPU에 적재, 스레드 2개 | `-GpuPort`, `-GpuThreads` |
| Relief | 18084 | 33개 중 8개 레이어를 GPU에 적재, 스레드 최대 6개, `-PreferGame`, `-NoOpOffload`, `-NoPoll`, 조건이 맞으면 [CPU 배치](#relief-서버의-cpu-배치) | `-ReliefPort`, `-ReliefThreads`, `-ReliefLayers` |

Relief는 입력 처리와 생성에 같은 수의 스레드를 쓰며, 기본값은 PC의 논리 프로세서 수를 넘지 않는다. 스레드를 더 줄이면 게임에 CPU가 더 남지만 답이 늦어질 수 있다.

```powershell
./tools/Start-AdaptiveModel.ps1 -ReliefThreads 4  # 입력 처리와 생성 모두 4개
```

`-NoPoll`은 `--poll 0 --poll-batch 0`을 전달해 작업을 기다리는 스레드가 CPU를 계속 점유하지 않게 한다. GPU 서버에는 적용하지 않는다.

`-NoOpOffload`는 llama.cpp에 `--no-op-offload`를 전달한다. 시스템 메모리에 둔 텐서의 연산을 GPU로 넘기지 않게 하는 옵션이며, 키트가 설치하는 b13368이 [지원한다](https://github.com/ggml-org/llama.cpp/blob/b13368/tools/server/README.md). 따라서 기본값에서 CPU에 남긴 25개 레이어의 계산이 렌더링 GPU로 옮겨 가지 않는다. Relief 서버의 GPU 사용량을 더 줄이려면 다음 중 하나로 시작한다. CPU를 더 쓰고 답이 늦어질 수 있다.

```powershell
./tools/Start-AdaptiveModel.ps1 -ReliefLayers 4  # 4개만 GPU에 적재
./tools/Start-AdaptiveModel.ps1 -ReliefLayers 0  # GPU를 쓰지 않음
```

`-ReliefThreads`와 `-ReliefLayers`는 지정한 값을 그대로 쓴다. 둘 중 하나라도 직접 지정하면 값이 기본값과 같아도 아래의 [CPU 배치](#relief-서버의-cpu-배치)는 시도하지 않는다.

- 해시가 같은 모델 파일을 두 번 적재하므로 메모리도 두 벌만큼 필요하다. 메모리가 부족하거나 Vulkan을 쓸 수 없으면 `./tools/Start-LocalModel.ps1 -Conversation -GpuLayers auto` 또는 `-GpuLayers 0`으로 서버 하나만 띄우고 `LlamaCppModel`을 사용한다. 두 서버 방식은 시작할 때 CPU로 자동 전환하지 않는다.
- 포트가 이미 사용 중이거나 서버 하나라도 준비하지 못하면 오류로 끝나고 띄운 서버를 정리한다. `0`을 지정하면 빈 포트를 고르므로 로그의 `fast`와 `relief` 포트를 게임에 전달한다.
- Ctrl+C를 누르거나 한쪽 서버가 종료되면 둘 다 정리한다. PowerShell 프로세스를 강제로 끝내면 정리가 실행되지 않아 서버가 남을 수 있다.
- 게임과 수명을 맞추려면 `-Run`을 쓴다. 블록이 끝나면 두 서버도 종료된다. 블록이 실행되는 동안에는 스크립트가 서버의 종료를 감시하지 않는다.

```powershell
./tools/Start-AdaptiveModel.ps1 -Run { Start-Process -FilePath './MyGame.exe' -Wait }
```

#### Relief 서버의 CPU 배치

마지막 단계 캐시(LLC)가 두 개인 대칭형 CPU에서는 시작 스크립트가 Relief 서버를 두 번째 LLC의 코어에 묶는다. 두 번째 LLC는 번호가 가장 낮은 논리 프로세서가 없는 쪽이다. 다음 조건을 모두 만족할 때만 적용한다.

- `-ReliefLayers`와 `-ReliefThreads`를 둘 다 생략했다.
- x64 PC이고 모든 논리 프로세서의 프로세서 그룹, NUMA 노드, 효율 등급이 같다.
- LLC가 정확히 두 개이고 물리 코어 수가 같다. 코어마다 논리 프로세서 수도 같다.
- LLC 하나의 물리 코어 수가 Relief 스레드 수 이상이다. 기본값이 6개인 PC라면 LLC마다 물리 코어가 6개 이상 있어야 한다.
- 서버가 물려받은 선호도 마스크가 모든 논리 프로세서를 포함하고, 확인하는 순간 파킹되거나 따로 할당된 프로세서가 없다.

하나라도 맞지 않거나 확인에 실패하면 물려받은 마스크를 바꾸지 않고 운영체제의 스케줄링에 맡긴다. 이 때문에 시작이 실패하지는 않는다. 로그에는 적용했을 때 `Relief CPU placement=second LLC`, 시도했지만 적용하지 못했을 때 `Relief CPU placement=OS scheduling`이 나온다.

배치는 두 서버가 준비된 뒤 Relief 서버 프로세스에 한 번만 적용한다. 게임과 GPU 서버의 마스크는 바꾸지 않으며 실행 중에 부하나 CPU 상태를 보고 다시 배치하지도 않는다. 그 코어를 Relief 전용으로 비워 두는 기능이 아니므로 게임 스레드도 같은 코어에서 실행될 수 있다. 프레임이나 응답이 나아진다고 보장하지 않는다.

배치를 끄고 물려받은 마스크를 유지하려면 기본값을 직접 지정한다. `-ReliefThreads`를 지정해도 꺼진다.

```powershell
./tools/Start-AdaptiveModel.ps1 -ReliefLayers 8
```

[Relief 서버만 띄울 때](#relief-서버만-띄우기)도 같은 조건과 로그를 쓰며, 그 서버가 준비된 뒤 한 번 시도한다.

배치 판단 코드는 저장소 루트에서 PowerShell 7로 확인한다. 가상의 CPU 구성만 검사하므로 모델이 필요 없고 서버도 띄우지 않는다. 통과하면 `PLACEMENT_PASS`가 나온다. 자신의 PC에 적용됐는지는 위의 시작 로그로 확인한다.

```powershell
./verification/verify-placement.ps1
```

### 2. 게임에 연결하기

두 서버가 준비된 뒤 게임 로딩 중에 한 번 만든다. `RunGameAsync`는 게임의 세션 실행 함수다.

```csharp
using Npc.Autonomy;
using Npc.LocalLlm;

using var model = new AdaptiveLlamaCppModel(gpuPort: 18083, reliefPort: 18084);
using var load = new WindowsInferenceLoad(model); // model보다 먼저 해제된다.
var dialogue = new DialogueService(model);        // 모든 NPC가 이 객체 하나를 공유한다.

await NpcAgent.WarmUpSpeechAsync();               // 대화 코드 준비. 실제 서버는 호출하지 않는다.
await RunGameAsync(dialogue);
```

#### 프레임과 대화 기한을 함께 고려하기

게임이 프레임을 측정한다면 매 프레임 한 번 `model.ReportFrame(frameMs, responseBudgetMilliseconds: 2000, gpuQueueWaitMilliseconds: waitMs, targetFrameMilliseconds: 1000d / 60)`을 부른다. 예시의 2초는 다음 대화가 필요할 때까지의 목표다. 실제 요청의 시간 제한은 대화 서비스와 스케줄러가 계속 관리한다. GPU가 이전 프레임을 끝내기를 기다리며 막힌 시간만 `waitMs`에 넣고, 알 수 없으면 0을 쓴다. 수직 동기화나 프레임 속도를 맞추려고 기다린 시간은 포함하지 않는다.

- 반복된 GPU 대기나 프레임 초과와 높은 GPU 사용률이 함께 관측되면 CPU에 여유가 있는지 확인한다. 한 번의 멈춤으로 옮기지 않는다.
- 각 장치의 최근 15초 이내 완료 시간과 예측 오차를 기록한다. 최근 오차의 가중 평균 3배를 여유로 두고, 기한을 넘길 위험이 크면 여유가 있는 장치를 고려한다. 프레임과 GPU 대기가 안정되고 GPU 사용률이 직전 GPU 추론 시작 때보다 20%p 이상 낮아지면 당시 지연 추정치를 쓰지 않는다.
- 속도를 조절하는 두 작업자에서는 기한 때문에 옮긴 GPU가 비슷한 부하에서 기한을 지키고 프레임도 안정적이면 계속 쓴다. CPU의 이전 표본이 만료됐다는 이유로 되돌아가지 않는다. GPU가 90% 이상이거나 반복해서 밀리면 이 우선권을 쓰지 않는다. CPU 전용 작업자는 CPU 부하가 50% 미만일 때 유효한 GPU 대기 시간을 프레임에서 빼고 속도를 정한다.
- 렌더링과 경합하는 GPU를 계속 써야 할 때는 최근 추론 시간과 남은 예산 안에서 시작을 최대 5ms 늦출 수 있다. 실제 대기는 운영체제의 타이머에 따라 달라진다. 두 서버를 자동 선택하는 동안에는 대화 문법과 길이를 경로에 따라 바꾸지 않는다.
- `model.LastDecision.Reason`은 `Load`, `FramePressure`, `ResponseBudget`, `Failure` 중 하나다. `StartDelayMilliseconds`는 게임에 양보하도록 계산한 시간이다. 선택을 위해 같은 발화를 두 번 생성하지 않는다.
- 250ms 동안 프레임 보고가 없거나 부하 표본이 유효하지 않으면 기존 장치 선택 방식으로 돌아간다. 두 작업자를 직접 띄웠다면 각 작업자의 `ReportFrame`도 계속 호출한다. 응답 시간이 긴 장면, 메모리 부족, 모델을 꺼도 느린 게임에서는 기한을 넘길 수 있다.

기존 NPC 코드는 그대로 두고 `TryBeginSpeech`에 넘기는 서비스만 바꾼다. `chat`, `scene`, `PublicFact`는 [생성 대화 예제](conversation.md)와 같다.

```csharp
var pending = npc.TryBeginSpeech(chat, scene, dialogue, PublicFact);

// 이후 프레임에서 확인한다.
if (pending?.Ready.IsCompleted == true)
{
    var choice = model.LastDecision; // 진단용. 모든 NPC를 통틀어 마지막으로 보낸 요청이며 pending의 선택이 아닐 수 있다.
    Console.WriteLine($"#{choice.Number} {choice.Route} cpu={choice.Cpu:P0} gpu={choice.Gpu:P0} " +
        $"age={choice.SampleAge?.TotalMilliseconds:F0}ms avoided={choice.AvoidedFailure}");
    // 이어서 기존처럼 TryPresentSpeech를 호출한다.
}
```

`LastDecision`은 가장 최근에 보낸 요청의 서버 선택이며 대사의 성공 여부나 특정 NPC의 기록이 아니다. 그사이 다른 NPC가 요청을 보냈다면 그 선택으로 바뀌므로 앞선 대사가 어느 서버를 썼는지 알 수 없다. 혼잡이나 캐시 때문에 보내지 않은 요청은 기록되지 않아 이전 선택이 그대로 남는다. `Number`가 늘었다면 새 요청을 보냈다는 뜻일 뿐 누구의 요청인지는 알려 주지 않는다. `DialogueService`를 NPC마다 만들면 두 서버가 동시에 생성할 수 있으니 하나만 공유한다.

Unity의 `MonoBehaviour`처럼 객체를 필드에 보관한다면 종료할 때 진행 중인 대화를 취소하고 NPC, `load`, `model` 순서로 해제한 뒤 서버를 끈다.

### 부하를 직접 알리기

`WindowsInferenceLoad`는 Windows x64용 자동 센서다. 만들어 두면 약 200ms마다 PC 전체의 CPU 사용률과 **게임 프로세스**의 GPU 사용률을 알린다. GPU 값은 게임의 3D·그래픽·연산 엔진 중 가장 바쁜 값이다. 모델 서버나 녹화 프로그램처럼 다른 프로세스가 쓰는 GPU는 포함하지 않는다.

Windows x64가 아니거나 엔진이 제공하는 측정값을 쓴다면 `WindowsInferenceLoad`를 만들지 말고 약 0.2초마다 평균값을 직접 알린다. **한 세션에서는 둘 중 하나만 사용한다.**

```csharp
// cpuPercent는 PC 전체, gpuPercent는 게임의 렌더링 GPU 사용률이며 둘 다 0..100이다.
model.ReportLoad(cpu: cpuPercent / 100.0, gpu: gpuPercent / 100.0); // 0..1로 바꿔 전달
```

게임의 GPU 값 대신 장치 전체의 GPU 사용률을 쓸 수도 있다. 이 값에는 다른 프로그램과 GPU 서버의 생성 부하도 들어가므로 Relief를 더 자주 고른다. 세션 중에 두 기준을 섞지 않는다. 60fps로 제한된 프레임 시간은 쓰지 않는다. 제한을 기다린 시간이 들어 있어 GPU가 한가해도 약 16.7ms가 나온다.

### 선택 규칙

새 표본마다 위에서부터 처음 맞는 규칙을 적용하고, 결과는 다음 요청부터 쓴다. `WindowsInferenceLoad`를 쓸 때 아래의 CPU는 모델 서버까지 포함한 PC 전체의 사용률이고, GPU는 게임 프로세스만의 사용률이다.

| 최근 부하 | 지금 서버 | 선택 |
| --- | --- | --- |
| CPU 90% 이상 | 어느 쪽이든 | GPU 부하와 관계없이 즉시 GPU |
| CPU 60% 이상, GPU 78% 미만 | 어느 쪽이든 | 즉시 GPU |
| CPU 50% 미만, GPU 90% 이상 | 어느 쪽이든 | 즉시 Relief |
| CPU 50% 미만, GPU 80% 이상 | GPU | 0.40초 이어지면 Relief |
| GPU 78% 미만 또는 CPU 60% 이상 | Relief | 0.75초 이어지면 GPU |
| 나머지 | 어느 쪽이든 | 현재 서버 유지 |

Relief에서 GPU 서버로 돌아갈 때는 두 조건 중 하나만 맞으면 된다. 표본마다 맞는 조건이 번갈아 바뀌어도 이어진 것으로 보고, 처음 맞은 표본부터 0.75초를 잰다.

표의 ‘나머지’에 해당하는 표본이 하나라도 들어오면 기다리던 0.40초나 0.75초를 처음부터 다시 잰다. 서버를 옮길 때도 초기화한다. 시간은 표본 수가 아니라 실제로 흐른 시간이며, 새 표본이 들어올 때 확인한다. 약 200ms마다 표본을 받으면 정해진 시간보다 조금 늦게 옮길 수 있다.

예를 들어 GPU 서버를 쓰는 동안 CPU가 50% 이상 60% 미만이면 GPU가 90%를 넘어도 옮기지 않는다. Relief를 쓰는 동안 CPU가 60% 미만이고 GPU가 78% 이상이면 Relief에 머문다. 들어가는 값과 나오는 값을 벌려 경계 근처에서 요청마다 서버가 바뀌는 일을 줄이려는 것이다.

Relief는 CPU를 많이 쓰므로 이미 바쁜 CPU에 추론까지 더하지 않으려고 CPU 부하도 본다. 하지만 GPU까지 붐빌 때 GPU 서버로 옮기면 추론이 렌더링과 GPU를 나눠 써서 느린 프레임이 늘 수 있다. 그래서 GPU가 78% 이상이면 CPU가 잠깐 60%를 넘은 것만으로는 Relief를 떠나지 않는다. 바쁜 상태가 0.75초 이어지거나 CPU가 90%에 이르면 GPU가 붐벼도 GPU 서버를 고른다. PC 전체의 CPU 사용률에는 Relief의 추론도 들어가므로 Relief의 답에 이어지는 요청은 GPU 서버로 갈 수 있다.

이전 소스는 CPU에 여유가 있으면 GPU 55%나 68%부터 바로 Relief로 옮겼다. 게임의 GPU 사용률이 70~77.6%쯤이어서 GPU에 아직 여유가 있을 때도 느린 Relief로 보내 CPU를 낭비할 수 있었다. 현재는 유효한 표본이 이어지는 동안 CPU가 50% 미만이고 GPU 80% 이상이 이어지거나 90%에 이를 때만 Relief로 옮긴다.

대신 80% 아래에서도 추론이 렌더링과 GPU를 나눠 쓴다. 이전 기준을 정할 때 참고한 4K 예비 시험에는 GPU가 70~74%일 때 GPU 서버를 써서 프레임을 놓친 경우가 있었다. PC 한 대에서 적은 횟수로 얻은 과거 기록이며 현재 기본값의 결과가 아니다. 기준값은 PC에 맞춰 자동으로 바뀌지 않으므로 자신의 게임에서 프레임 시간과 응답을 함께 확인한다.

- 시작 직후, 유효한 표본이 없을 때, 마지막 표본이 1초를 넘었을 때는 Relief를 쓴다. NaN이나 0..1을 벗어난 값을 받으면 이전 표본도 버린다. 표본이 돌아오면 그 전에 GPU 서버를 썼더라도 Relief에서 시작해 위 규칙을 적용하고 시간도 다시 잰다. 카운터를 읽지 못하는 PC에서는 계속 Relief를 쓴다.
- 연결 실패, HTTP 오류, 15초 전송 제한 초과가 발생한 서버는 5초 동안 피하고 다른 서버를 쓴다. 이때는 부하로 고른 서버와 다를 수 있으며 `AvoidedFailure`가 `true`가 된다. 두 서버가 모두 최근에 실패했다면 부하로 고른 쪽을 쓴다.
- 실패한 요청은 다시 보내지 않으므로 그 대사는 건너뛴다. 생성 중인 요청을 다른 서버로 옮기지도 않는다. 요청 직후 장면이 무거워지면 이미 시작한 GPU 추론은 끝까지 진행된다.
- 대사의 제한 시간이 지나거나 호출을 취소하면 호출자는 기다리지 않고 바로 결과나 취소를 받는다. 이미 보낸 HTTP 요청은 뒤에서 계속되며, 응답을 다 받거나 오류 또는 15초 전송 제한으로 끝나야 생성 슬롯이 풀린다.
- 슬롯이 풀리기 전에 들어온 새 생성 요청은 **대기열에 넣지 않고** 바로 `Busy`로 끝낸다. 나중에 자동으로 실행되지 않으므로 필요하면 게임이 다시 요청한다. 검수 대사를 고르는 `ReplyAsync`는 캐시에 답이 있으면 이때도 바로 돌려준다.

어느 서버를 골라도 모델 가중치, 프롬프트, 2,048토큰 문맥, 문법과 생성 설정은 같다. `-SingleSentence`에 해당하는 설정은 없다. 다만 연산 장치가 다르므로 문장이 글자까지 같다고 보장할 수는 없다. 효과는 게임과 PC에 따라 달라지므로 [4K 비교 절차](rendering.md#부하에-맞춘-서버-선택-비교하기)로 확인한다.

## Relief 서버만 띄우기

세션 내내 렌더링으로 GPU가 바빠 자동 선택이 계속 Relief만 고르는 게임이라면 `-ReliefOnly`로 Relief 서버 하나만 띄울 수 있다. 직접 켜는 선택 기능이며 현재 1.0 소스 빌드에만 있다.

```powershell
./tools/Start-AdaptiveModel.ps1 -ReliefOnly
```

`Relief dialogue ready.`가 나오면 기존 `LlamaCppModel`을 연결한다. 프로토콜, 모델 파일, 프롬프트와 생성 설정은 다른 HTTP 방식과 같다.

```csharp
using var model = new LlamaCppModel(18084);
var dialogue = new DialogueService(model);
```

| 방식 | 띄우는 모델 | 게임의 연결 객체 | 실행 중 동작 |
| --- | --- | --- | --- |
| `Start-AdaptiveModel.ps1` | HTTP 서버 두 개 | `AdaptiveLlamaCppModel` | 요청마다 부하를 보고 서버를 고른다 |
| `Start-AdaptiveModel.ps1 -ReliefOnly` | HTTP 서버 한 개 | `LlamaCppModel` | 항상 Relief를 쓴다 |
| [`Npc.PacedWorker.exe`](#프레임에-맞춰-생성-늦추기) | 게임이 띄우는 작업자 프로세스 | `PacedLlamaCppModel` | 프레임 시간을 보고 토큰 사이에서 쉰다 |

- 레이어, 스레드, 우선순위, `-NoPoll`, `-NoOpOffload`, [CPU 배치](#relief-서버의-cpu-배치)는 두 서버 방식의 Relief와 같은 코드로 적용한다. `-ReliefPort`, `-ReliefLayers`, `-ReliefThreads`도 그대로 쓴다. CPU 배치가 적용됐는지는 시작 로그로만 판단한다.
- GPU 서버가 없으므로 모델은 한 벌만 적재한다. 대신 GPU가 한가해져도 빠른 서버로 옮기지 않고, 서버가 실패했을 때 피할 곳도 없다. 장면마다 부하가 크게 달라지면 두 서버 방식을 쓴다.
- `-GpuPort`나 `-GpuThreads`를 함께 지정하면 서버를 띄우기 전에 오류로 끝난다.
- `-Run` 블록은 Relief 포트와 서버 프로세스를 차례로 받는다. 두 서버 방식의 블록은 전처럼 GPU 포트, Relief 포트, GPU 서버 프로세스, Relief 서버 프로세스를 받는다.
- 블록이 끝나거나 오류가 나거나 Ctrl+C를 누르면 서버를 정리한다. PowerShell 프로세스를 강제로 끝내면 서버가 남을 수 있다.

```powershell
./tools/Start-AdaptiveModel.ps1 -ReliefOnly -ReliefPort 0 -Run {
    param($port, $server)
    Start-Process -FilePath './MyGame.exe' -ArgumentList '-modelPort',$port -Wait # 인자 이름은 게임에 맞춘다.
}
```

서버 하나만 띄운 구성은 [PC 한 대에서만 측정했다](#서버-하나의-4k-측정). 두 서버 방식의 결과나 `Npc.PacedWorker.exe`의 결과를 이 구성의 성능으로 보지 않는다. 60fps도 보장하지 않으며 CPU를 더 쓰고 답이 늦어질 수 있다. [4K 측정](rendering.md#직접-측정하기)에서는 `verify-frame-budget.ps1 -Mode Relief`로 같은 기준에 따라 확인한다.

시작 인자, 콜백, 오류와 정리 순서는 가짜 서버로 확인한다. 모델과 네트워크를 쓰지 않으며 통과하면 `RELIEF_PASS`가 나온다. 실제 배치와 프레임은 확인하지 않는다.

```powershell
./verification/verify-relief.ps1
```

### 서버 하나의 4K 측정

Ryzen 9 5900X, RTX 3070 Ti 8 GB에서 `verify-frame-budget.ps1 -Mode Relief`로 쟀다. 4K, MSAA 4배, 렌더링 패스 9개에 고정된 Kanana 모델을 쓰고 요청은 한 번에 하나만 보냈다. 시작 로그로 8/33 레이어, CPU 스레드 6개, 두 번째 LLC, 보통보다 낮은 우선순위, `-NoPoll`과 `-NoOpOffload`를 확인했다. 아래 실행은 모두 같은 렌더링 빌드다.

| 실행 | 프레임 | 평균 fps | p99 | 최장 | 20ms 초과 | 답변 | 응답 중앙값 / 최장 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Relief 1 | 1,200 | 59.990 | 16.7953ms | 17.0930ms | 0 | 8/8 | 1,308.7 / 1,617.1ms |
| Relief 2 | 1,200 | 59.992 | 16.7873ms | 16.9513ms | 0 | 8/8 | 1,309.1 / 1,651.5ms |
| Relief 장시간 | 7,200 | 59.991 | 16.7944ms | 17.1181ms | 0 | 48/48 | 1,267.5 / 1,757.2ms |

- 장시간의 48건은 같은 장면 8개를 되풀이한 것이다. 같은 길이의 자동 선택도 48건을 모두 Relief로 보냈다. 두 실행의 대사는 글자까지 같았고 NPC의 행동 기록도 같았다.
- 같은 빌드에서 GPU 33/33을 쓴 기존 작업자는 두 번 모두 기준을 넘지 못했다. 20ms를 넘은 프레임이 12개와 9개였다. 작업자의 실험판은 두 번 중 한 번 마지막 답이 늦어 측정에 실패했으므로 비교에서 모두 뺐다.
- HTTP 서버 하나를 쓰는 이 경로의 결과이며 `Npc.PacedWorker.exe`의 결과가 아니다. 실제 저사양 PC와 다른 게임에서는 재지 않았다.

## 프레임에 맞춰 생성 늦추기

`PacedLlamaCppModel`은 게임이 알려 준 프레임 시간을 보고 토큰 사이에서 쉬어 가며 대사를 만든다. 모델은 게임이 띄운 별도 프로세스인 `Npc.PacedWorker.exe`에서 실행된다. 행동 결정과 저장, 화질은 그대로 두며 답변도 기본 HTTP 방식처럼 한두 문장을 끝까지 생성한다. 많이 쉴수록 답이 늦어지고, 제한 시간을 넘긴 대사는 건너뛴다. 프레임 속도와 응답 시간은 보장하지 않는다. 4K 병행 결과와 Unity 적용 방법은 [1.0 후보 측정](rendering.md#10-후보-측정-프레임에-맞춰-늦추는-작업자)에 있다.

Windows x64에서 현재 1.0 소스를 직접 빌드해 켜는 선택 기능이다. 이미 공개된 1.0.0 압축 파일과 NuGet 패키지는 바뀌지 않았고 이 기능도 들어 있지 않다. HTTP 서버를 쓰는 `LlamaCppModel`과 포트 두 개를 받는 `AdaptiveLlamaCppModel`은 그대로 동작하므로 기존 게임은 코드를 고칠 필요가 없다. 검수 대사를 고르는 `ReplyAsync`에는 계속 `LlamaCppModel`을 사용한다.

### 작업자 준비하기

PowerShell 7과 .NET 11 SDK로 저장소 루트에서 실행한다. 첫 설치와 첫 빌드에는 네트워크가 필요할 수 있고, 준비를 마친 뒤의 대화 생성은 오프라인으로 동작한다.

```powershell
./tools/Install-LocalModel.ps1 -Conversation   # CPU만 쓸 PC에서는 -CpuOnly 추가
dotnet build src/Npc.LocalLlm -c Release
dotnet build tools/PacedWorker -c Release
```

- 작업자는 기본 설치 위치의 모델과 llama.cpp만 읽는다. `-Directory`로 다른 곳에 설치한 모델은 사용할 수 없다. 기본 위치는 Windows 사용자 계정마다 따로 있다.
- 실행 파일은 `tools/PacedWorker/bin/Release/net10.0/win-x64`에 생긴다. 이 폴더의 파일을 모두 함께 게임에 넣는다. 게임을 실행할 PC에는 .NET 10 런타임(x64)이 필요하다.
- 모델과 llama.cpp DLL은 빌드 결과에 포함되지 않는다. 플레이어의 PC에도 같은 기본 설치가 필요하다.
- 다른 사용자나 프로그램이 바꿀 수 없는 로컬 폴더에 배포하고, 게임이 정한 절대 경로만 `StartAsync`에 넘긴다. 플레이어 입력이나 설정 파일의 경로를 그대로 쓰지 않는다.

### 작업자 하나로 시작하기

로딩 중에 한 번 시작해 세션 동안 공유한다. `workerPath`는 배포한 `Npc.PacedWorker.exe`의 절대 경로, `loadingCancelled`는 로딩을 그만둘 때 취소하는 토큰, `RunGameAsync`는 게임의 세션 실행 함수다.

```csharp
using System.Diagnostics;
using System.Threading;
using Npc.Autonomy;
using Npc.LocalLlm;

using var paced = await PacedLlamaCppModel.StartAsync(workerPath, gpuLayers: 33, threads: 2, loadingCancelled);
LoadSample? latest = null;
using var load = WindowsInferenceLoad.Start((cpuLoad, gpuLoad) =>
    Volatile.Write(ref latest, new LoadSample(cpuLoad, gpuLoad))); // 측정 스레드에서 호출된다.
var dialogue = new DialogueService(paced); // 모든 NPC가 공유한다.
await NpcAgent.WarmUpSpeechAsync();
await RunGameAsync(dialogue, OnFrame);

// 게임 스레드에서 프레임마다 한 번. 직전 프레임 전체 시간을 밀리초로 넘긴다.
void OnFrame(double frameMilliseconds)
{
    var sample = Volatile.Read(ref latest);
    if (sample != null && Stopwatch.GetTimestamp() - sample.At > Stopwatch.Frequency) sample = null; // 1초 지난 값
    paced.ReportFrame(frameMilliseconds, sample?.Cpu ?? -1, sample?.Gpu ?? -1);
}

sealed class LoadSample
{
    public readonly double Cpu, Gpu;
    public readonly long At = Stopwatch.GetTimestamp();
    public LoadSample(double cpu, double gpu) { Cpu = cpu; Gpu = gpu; }
}
```

GPU를 쓰지 않으려면 시작하는 줄만 바꾼다. 스레드는 1개나 2개부터 시험해 게임에 남는 CPU와 답변 속도를 비교한다.

```csharp
using var paced = await PacedLlamaCppModel.StartAsync(workerPath, gpuLayers: 0, threads: 1, loadingCancelled);
```

프레임 시간에는 수직 동기화나 프레임 제한을 기다린 시간도 넣는다. Unity라면 `Update`에서 `Time.unscaledDeltaTime * 1000.0`을 넘긴다. 보고가 끊기면 작업자는 쉬지 않고 생성한다.

게임이 GPU 프레임 자리가 비기를 기다리며 막힌 시간을 잴 수 있다면 네 번째 선택 인자 `gpuQueueWaitMilliseconds`로 함께 알린다. 프레임 간격이 일정해도 렌더링이 밀리기 시작한 것을 작업자가 알 수 있다. `OnFrame`의 마지막 줄을 다음과 같이 바꾼다. `queueWaitMilliseconds`는 게임이 직전 프레임에서 직접 잰 값이다.

```csharp
paced.ReportFrame(frameMilliseconds, sample?.Cpu ?? -1, sample?.Gpu ?? -1, gpuQueueWaitMilliseconds: queueWaitMilliseconds);
```

실제로 막혀 있던 시간만 밀리초로 넘긴다. 이 값을 `frameMilliseconds`에 더하지 않으며, 수직 동기화나 프레임 제한처럼 일부러 기다린 시간은 이 값에 넣지 않는다. 생략하면 0이므로 인자를 세 개만 넘기는 기존 코드는 그대로 쓸 수 있다. `gpuLayers: 0`인 CPU 작업자는 이 값을 무시한다.

작업자가 생성을 늦추는 정도는 0단계부터 3단계까지다. 대기가 0.5ms 이상이면 2단계 이상으로 늦춘다. 3.5ms 이상이면 25ms 이상 걸린 프레임과 똑같이 3단계로 약 0.04초 동안 멈춘다. 계속 느린 게임에서도 생성이 이어지도록 이 멈춤은 0.30초에 한 번까지만 시작한다. 멈춤이 끝나면 2단계로 내려가고, 부하가 줄면 약 0.25초마다 한 단계씩 돌아온다.

프롬프트는 0단계부터 차례로 최대 128, 64, 32, 32토큰씩 나눠 처리하고, 답변은 어느 단계에서나 한 토큰씩 생성한다. 단계가 올라가도 모델과 답변 품질 설정은 바뀌지 않는다.

`WindowsInferenceLoad`는 새로 측정한 값이 있을 때만 콜백을 부른다. 시작 직후이거나 카운터를 읽을 수 없는 PC에서는 값이 오지 않을 수 있다. 모르는 값은 `-1`로 넘기고, 이때도 프레임 시간은 계속 알린다. 콜백에서는 값만 저장하고 바로 반환한다.

시작과 대사는 `await`나 `Ready.IsCompleted`로 확인한다. 게임 스레드에서 `Wait()`, `.Result`, `Sleep`, 빈 반복문으로 기다리거나 바쁜 상태를 흉내 내면 게임이 멈추고 보고하는 프레임 시간도 틀어진다.

### GPU와 CPU 작업자를 함께 쓰기

렌더링 때문에 GPU가 바쁠 때 새 요청을 CPU 작업자로 보내려면 두 작업자를 `AdaptiveLlamaCppModel`에 넘긴다. 위 예제에서 작업자, 센서, 서비스를 만드는 부분과 `OnFrame`의 마지막 줄을 다음과 같이 바꾼다.

```csharp
using var gpu = await PacedLlamaCppModel.StartAsync(workerPath, gpuLayers: 33, threads: 2, loadingCancelled);
using var relief = await PacedLlamaCppModel.StartAsync(workerPath, gpuLayers: 0, threads: 2, loadingCancelled);
using var model = new AdaptiveLlamaCppModel(gpu, relief);
LoadSample? latest = null;
using var load = WindowsInferenceLoad.Start((cpuLoad, gpuLoad) =>
{
    Volatile.Write(ref latest, new LoadSample(cpuLoad, gpuLoad));
    model.ReportLoad(cpuLoad, gpuLoad); // 새 표본마다 한 번. 다음 요청을 보낼 작업자를 고른다.
});
var dialogue = new DialogueService(model);

// OnFrame의 마지막 줄. 두 작업자에 모두 알린다.
gpu.ReportFrame(frameMilliseconds, sample?.Cpu ?? -1, sample?.Gpu ?? -1);
relief.ReportFrame(frameMilliseconds, sample?.Cpu ?? -1, sample?.Gpu ?? -1);
```

첫 번째 인자에는 GPU 레이어가 하나 이상인 작업자를, 두 번째에는 `gpuLayers: 0`인 작업자를 넘긴다. 선택은 요청을 보낼 때 한 번 하며 생성 중인 대사는 옮기지 않는다. 부하를 모르면 GPU 작업자를 쓴다. 앞의 [선택 규칙](#선택-규칙) 표는 HTTP 서버용이다. 작업자의 기준은 조정 중이므로 게임이 특정 수치에 의존하지 않게 한다.

### 메모리와 종료

작업자는 대화가 없을 때도 모델을 메모리에 올려 둔다. CPU 작업자의 모델은 RAM을, GPU 작업자의 모델은 올린 레이어만큼 VRAM을 세션 내내 차지하며 GPU 작업자도 RAM을 일부 쓴다. 두 작업자를 함께 쓰면 모델도 두 벌이 올라간다. 가장 무거운 장면의 게임 메모리에 이 양을 더해 예산을 잡고, 부족하면 작업자를 하나만 쓴다.

`AdaptiveLlamaCppModel` 생성에 성공하면 이 객체가 두 작업자의 해제를 맡는다. 그 전에 두 번째 작업자의 시작이나 생성자가 실패하면 이미 시작한 작업자는 게임이 해제해야 한다. 위 코드는 각 작업자에도 `using`을 붙여 이 경우를 처리하며, 여러 번 해제해도 안전하다. 객체를 필드에 보관하는 게임은 `catch`에서 시작된 작업자를 해제한다.

종료할 때는 진행 중인 대화를 취소하고 NPC, `load`, 모델 순서로 해제한다. 모델 파일이나 런타임이 없거나 요청한 GPU 레이어를 올리지 못하면 `StartAsync`가 예외를 던지고, CPU로 자동 전환하지 않는다. 게임은 이 예외를 받아 CPU 작업자를 시작하거나 `new DialogueService()`로 생성 대화를 끌 수 있다. 실행 중에 끝난 작업자는 다시 시작되지 않는다.

### 콘솔에서 확인하기

작업자로 직접 대화해 보려면 저장소 루트에서 실행한다. 빈 줄을 보내면 끝난다.

```powershell
$worker = (Resolve-Path ./tools/PacedWorker/bin/Release/net10.0/win-x64/Npc.PacedWorker.exe).Path
dotnet run --project samples/Conversation -c Release -- --paced $worker --gpu-layers 33 --threads 2
```

끝에 `--verify`를 붙이면 여러 장면의 대사를 자동으로 검사한다. `--schedule --verify`는 [미리 생성과 우선순위 예제](conversation.md#미리-생성과-우선순위-예제)를 작업자로 실행한다. CPU만 쓰려면 `--gpu-layers 0`을 지정한다. 이 콘솔 예제는 화면을 그리지 않아 프레임을 보고하지 않으므로 프레임에 미치는 영향은 자신의 게임에서 확인한다.

## 실측

2026년 12월 22일 Windows x64, Ryzen 9 5900X, RTX 3070 Ti 8 GB, NVIDIA 드라이버 621.14. [Kanana 1.5 2.1B Q4_K_M](verification-speech.md)과 2,048토큰 문맥, 슬롯 하나, 온도 0, 생성 한도 64토큰, 제한 시간 12초를 사용했다. 두 실행 모두 서버 준비 후 논리 CPU 마스크 5와 스레드 2개를 썼다. 같은 8개 장면의 입력 23개를 같은 순서로 보내 재시도 없이 모두 내용 검사를 통과했다.

```powershell
./tools/Demo-Conversation.ps1 -Threads 2 -GpuLayers 0 -Verify
./tools/Demo-Conversation.ps1 -Threads 2 -GpuLayers all -Verify
```

| 항목 | CPU | GPU 33/33 |
| --- | ---: | ---: |
| 서버 준비 시간 | 1.740초 | 2.908초 |
| 준비 후 첫 발화 | 3.495초 | 2.854초 |
| 23건 중앙값 | 2.914초 | 0.134초 |
| 95백분위 | 4.129초 | 2.212초 |
| 최장 | 4.521초 | 2.854초 |
| 23건 대기 시간 합계 | 64.636초 | 10.508초 |
| 서버 최대 작업 집합 | 1,841.2 MiB | 1,173.9 MiB |

시간은 `TryBeginSpeech`부터 `TryPresentSpeech`까지다. 서버 준비 시간은 모델 해시 확인 후부터 계산하며 위 GPU 실행에서는 준비 추론 320ms가 포함됐다. 첫 실험에서는 서버가 준비됐다고 응답한 뒤에도 첫 대사가 12초를 넘겼다. 현재는 게임 데이터를 받기 전에 별도 입력으로 두 토큰을 생성해 GPU가 실제로 작동하는지 확인한다. 이후에도 입력에 따라 지연이 남아 GPU 실행 23건 중 18건이 700ms 이내였다.

`-Verify`는 Windows에 해당 성능 카운터가 있으면 실행 종료 직전 서버 프로세스의 GPU 메모리를 표시한다. 위 전체 적재 실행의 전용 메모리는 1,631 MiB, 공유 메모리는 173.2 MiB였다. 이는 순간 측정값이다. 별도 [여관 예제](social.md)에서 `-GpuLayers 8`로 실행하니 세 대사 모두 표시됐고 전용 538.5 MiB, 공유 1,032.7 MiB를 사용했다. 일부 적재 시 전용 메모리 절감과 CPU·공유 메모리 부담을 함께 고려한다.

## 연동 확인

- 생성 모델을 실행한 채 128명의 일정을 98,304틱 동안 진행했다. 12,582,912회 상태를 갱신하고 7,212,908건의 일을 끝냈다. 대화 슬롯 한 개에서 211건을 생성·표시했다. 시뮬레이션 틱 95백분위는 0.650ms였다.
- CPU 시험과 동일한 Unity 6000.7 Windows 플레이어와 Godot 4.8 .NET 프로젝트에서 7개 장르 검사를 통과했다. 손님의 말을 생성하는 동안 직원은 일을 완료했다. 두 엔진 모두 화면을 띄우지 않았다.
- 검수 대사를 고르는 Qwen3 0.6B는 29개 레이어를 모두 올렸다. 7개 장르, 단일·모듈형, .NET 10·11의 28개 조합에서 공통 소스 변경이 없었다. Kanana의 자유 입력과 후속 답변은 생활·카페 예제의 4개 독립 프로젝트에서 확인했다.
- 별도 프로세스에서 Vulkan 드라이버를 사용할 수 없도록 설정했을 때 기본 모드는 CPU로 한 번 시작했고, `all`은 게임 실행 전 오류로 종료했다.

위 12월 22일 결과는 한 PC에서 화면 렌더링 없이 측정했다. 이후 Unity D3D11로 3D 카페를 화면 밖에 렌더링하면서 Vulkan 추론을 병행한 결과는 [렌더링 병행 측정](rendering.md)에 따로 정리했다. 다른 GPU와 실제 저사양 PC, 병행 중 최대 메모리, 모니터에 표시되기까지의 지연은 아직 측정하지 않았다.
