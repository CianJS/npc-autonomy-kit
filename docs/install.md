# NPC Autonomy Kit 1.0.1 로컬 후보

> **발행하지 않은 로컬 후보입니다.** 공개된 [`v1.0.0`](https://github.com/CianJS/npc-autonomy-kit/releases/tag/v1.0.0)과 다른 빌드이며 배포 승인을 받지 않았습니다. 1.0.1을 내려받을 곳은 없습니다. 함께 받은 `SHA256SUMS`로 파일을 확인하고, 이 후보만 담은 별도 로컬 피드와 별도 NuGet 캐시(`NUGET_PACKAGES`)에 설치하세요. 두 패키지의 1.0.0과 1.0.1을 섞지 마세요. 어떤 소스로 만들었는지는 `BUILD.json`에 있습니다. 아래의 `v1.0.0` 링크는 공개판의 것입니다.
>
> **저장 호환성.** .NET 시험에서는 공개판 1.0.0의 DLL이 쓴 저장을 읽고 이어 갔습니다. 모든 게임의 저장을 확인한 것은 아니므로 복사본으로 먼저 시험하세요. 욕구, 개입, 이력, 배운 것, 말한 동기, `Serves`나 `Teaches`가 있는 진행 중인 일이 담긴 저장은 스키마 3이며 공개판 `v1.0.0`이 거부합니다. 업데이트하기 전에 기존 저장을 백업해 원본 그대로 두고, 1.0.1의 저장은 별도 슬롯에 만드세요. 되돌아갈 때는 공개판 파일을 다시 설치하고 백업을 엽니다. 스키마 번호를 2로 고쳐 공개판에서 열지 마세요. 공개판이 잃을 값이 있는지는 `npc.Capture("my-game").FindV100Losses()`로 확인할 수 있습니다. 단일 DLL을 System.Text.Json 기본 설정으로 저장하면 쓰지 않는 필드가 `null`로 남습니다. 빼려면 저장할 때만 다음 옵션을 선택하세요.
>
> ```csharp
> using System.Text.Json;
> using System.Text.Json.Serialization;
>
> var compact = new JsonSerializerOptions { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
> var json = JsonSerializer.Serialize(npc.Capture("my-game"), compact);
> var data = JsonSerializer.Deserialize<AgentSnapshot>(json)!; // 읽을 때는 옵션이 필요 없습니다.
> ```
>
> 이 후보는 두 모양을 모두 읽고, 다시 저장한 상태와 이후 행동이 같은지 시험했습니다. 옵션은 스키마 번호를 바꾸지 않습니다. 0과 빈 목록까지 빼는 `WhenWritingDefault`는 쓰지 마세요.
>
> 새 값이 없는 스키마 2 저장은 .NET 시험에서 공개판도 기본 설정으로 두 모양을 모두 읽었습니다. 모르는 필드를 오류로 처리하도록 바꾼 게임에서는 빌드에 따라 다릅니다. .NET Standard 2.1 **단일 DLL**이 기본 설정으로 쓴 저장은 모르는 `null` 필드 때문에 거부되므로 위의 짧은 모양이 필요합니다. `Modules/net10.0`의 **개별 모듈**은 이 필드를 처음부터 쓰지 않아 기본 설정으로 쓴 저장도 열렸습니다. 시험 범위와 예외는 이 후보의 소스에 있는 `docs/release-1.0.1.md`에 적었습니다.

공개판 문서: [한국어](https://github.com/CianJS/npc-autonomy-kit/tree/v1.0.0) · [English quick start](https://github.com/CianJS/npc-autonomy-kit/blob/v1.0.0/README.en.md) · [Issues](https://github.com/CianJS/npc-autonomy-kit/issues/new/choose)

## 압축을 푼 뒤

기본 행동과 기억 기능에는 모델이 필요 없습니다. 아래에서 게임에 맞는 **한 가지 방식**을 선택하세요. 같은 프로젝트에 단일 DLL과 개별 모듈을 섞으면 형식이 중복됩니다.

| 환경 | 설치 |
| --- | --- |
| Unity 6 | Unity를 닫고 `Packages/com.cianjs.npc-autonomy` 폴더를 게임의 `Packages` 아래에 복사합니다. 로컬 대화가 필요하면 `com.cianjs.npc-local-llm` 폴더도 복사합니다. |
| Godot .NET 및 C# | `Packages/com.cianjs.npc-autonomy/Npc.Autonomy.dll`을 게임에 복사하고 참조합니다. 로컬 대화에는 `Packages/com.cianjs.npc-local-llm/Npc.LocalLlm.dll`도 참조합니다. 두 DLL의 대상은 .NET Standard 2.1입니다. |
| 모듈을 사용하는 기존 .NET 게임 | `Modules/net10.0` 안의 DLL을 사용합니다. `Npc.Persistence`도 이 폴더에 있습니다. |

NuGet을 쓴다면 이 ZIP과 함께 만들어진 1.0.1 `.nupkg` 파일을 같은 폴더에 놓고 로컬 패키지 원본으로 지정하세요. 기본 패키지는 `CianJS.Npc.Autonomy`입니다. 선택형 `CianJS.Npc.LocalLlm`을 설치하려면 둘 다 있어야 합니다. [릴리스 페이지](https://github.com/CianJS/npc-autonomy-kit/releases/tag/v1.0.0)의 패키지는 공개판 1.0.0입니다.

다음 링크는 공개판 1.0.0의 문서라 1.0.1에서 더한 기능은 나오지 않습니다. 이 후보의 안내는 후보 소스의 `docs` 폴더에 있습니다. [첫 C# 예제](https://github.com/CianJS/npc-autonomy-kit/blob/v1.0.0/src/Npc.Autonomy/README.md) · [엔진 연결과 저장](https://github.com/CianJS/npc-autonomy-kit/blob/v1.0.0/docs/ports.md) · [생성 대화](https://github.com/CianJS/npc-autonomy-kit/blob/v1.0.0/docs/conversation.md)

## 선택 사항 · 로컬 한국어 대화

Windows x64에서 압축을 푼 폴더를 PowerShell 7로 엽니다. 첫 명령은 llama.cpp와 약 1.52 GB의 Kanana 모델을 내려받습니다. 한 번 설치한 후에는 두 번째 명령만 실행합니다.

```powershell
./tools/Install-LocalModel.ps1 -Conversation
./tools/Start-LocalModel.ps1 -Conversation -Threads 2
```

서버가 실행되는 동안 게임에서 `127.0.0.1:18083`에 연결하세요. 생성 문장은 사실과 다를 수 있습니다. 아이템 지급이나 작업 완료 여부는 게임에서 판단하세요.

기본 설치는 Windows x64용 Vulkan과 CPU 실행 파일을 모두 준비합니다. GPU 초기화에 실패하면 자동 모드에서 CPU로 전환합니다. `-GpuLayers all`은 모든 레이어를 GPU에 올려야 시작하고, `-GpuLayers 8`은 8개만 올립니다. CPU 전용 설치와 실행은 각각 설치 명령에 `-CpuOnly`, 시작 명령에 `-GpuLayers 0`을 붙이세요. 게임 세션당 서버를 한 번 시작하고 준비 완료 로그에서 실제 적재 수를 확인하세요.

### 게임 부하에 맞춰 서버 고르기

`tools/Start-AdaptiveModel.ps1`이 들어 있는 이 1.0.1 후보에서만 쓸 수 있는 선택 기능입니다. 이미 공개된 1.0.0 압축 파일과 NuGet 패키지에는 없습니다. 같은 모델을 두 번 띄우고 요청마다 PC 전체의 CPU 사용률과 게임의 GPU 사용률을 보고 한쪽을 고릅니다.

CPU가 90% 이상이면 GPU 부하와 관계없이, 60% 이상이면 GPU가 78% 미만일 때 바로 GPU 서버를 씁니다. CPU가 50% 미만이면 GPU 80% 이상이 0.40초 이어지거나 90%에 이를 때 GPU를 덜 쓰는 Relief 서버로 옮깁니다. Relief에서는 GPU 78% 미만이거나 CPU 60% 이상인 상태가 0.75초 이어지면 GPU 서버로 돌아갑니다. 두 조건이 번갈아 맞아도 이어진 것으로 봅니다. CPU가 잠깐 바빠졌다고 붐비는 GPU로 바로 옮기지 않으려는 규칙입니다. 나머지 구간에서는 쓰던 서버를 유지하고 기다리던 시간을 다시 잽니다. 유효한 표본이 없거나 1초 넘게 끊기면 Relief를 씁니다. 요청에 실패한 서버는 다른 서버가 최근에 실패하지 않았다면 5초 동안 피합니다.

두 서버의 모델 가중치, 프롬프트, 문법, 생성 설정은 같습니다. 화질과 답변 길이는 바꾸지 않지만 메모리와 VRAM, CPU를 더 쓰고 답이 늦어질 수 있습니다. 60fps를 보장하지는 않습니다.

위의 설치 명령을 실행한 뒤 `Start-LocalModel.ps1` 대신 다음 명령을 실행합니다. 포트는 18083과 18084를 사용합니다.

```powershell
./tools/Start-AdaptiveModel.ps1
```

두 서버가 준비되면 게임 로딩 중에 다음 객체를 한 번 만듭니다. `RunGameAsync`는 게임의 세션 실행 함수입니다.

```csharp
using Npc.Autonomy;
using Npc.LocalLlm;

using var model = new AdaptiveLlamaCppModel(18083, 18084);
using var load = new WindowsInferenceLoad(model); // model보다 먼저 해제됩니다.
var dialogue = new DialogueService(model);        // 모든 NPC의 TryBeginSpeech에 전달합니다.
await NpcAgent.WarmUpSpeechAsync();
await RunGameAsync(dialogue);
```

최근 선택은 `model.LastDecision`에서 확인합니다. `WindowsInferenceLoad`를 쓰지 않는 게임은 약 0.2초마다 `model.ReportLoad(cpu, gpu)`로 PC 전체의 CPU 사용률과 게임의 GPU 사용률을 0에서 1 사이로 알립니다. 둘 중 하나만 사용하세요. Relief 서버는 기본적으로 33개 레이어 중 8개를 GPU에 올리고 나머지 25개를 CPU에서 처리합니다. 입력 처리와 생성에 CPU 스레드를 최대 6개 쓰며 PC의 논리 프로세서 수를 넘지 않습니다. `-ReliefThreads 4`를 붙이면 4개로 제한합니다. GPU 사용량을 더 줄이려면 시작 명령에 `-ReliefLayers 4`를, CPU로만 실행하려면 `-ReliefLayers 0`을 붙입니다. 두 설정 모두 CPU를 더 쓰고 답이 늦어질 수 있습니다.

마지막 단계 캐시(LLC)가 두 개인 일부 대칭형 CPU에서는 시작할 때 Relief 서버를 두 번째 LLC의 코어에 묶습니다. 조건이 맞지 않으면 운영체제의 스케줄링에 맡깁니다. `-ReliefLayers`나 `-ReliefThreads`를 직접 지정하면 배치를 시도하지 않으므로, 기본 레이어 수를 유지하면서 끄려면 `-ReliefLayers 8`을 붙이세요.

메모리가 부족하거나 Vulkan을 쓸 수 없는 PC에서는 `Start-LocalModel.ps1`과 `LlamaCppModel`을 그대로 사용하세요. 게임이 끝나면 `load`, `model` 순서로 해제하고 서버 창에서 Ctrl+C를 누릅니다.

### 프레임에 맞춰 생성 늦추기

게임이 프레임 시간을 알려 주면 별도 작업자 프로세스가 토큰 사이에서 쉬어 가며 대사를 만듭니다. 게임 진행과 화질은 그대로 두고 한두 문장의 답을 끝까지 생성하며, 답은 늦어질 수 있습니다. 프레임 속도와 응답 시간은 보장하지 않습니다.

`tools/PacedWorker`가 들어 있는 이 1.0.1 후보에서만 쓸 수 있는 Windows x64용 선택 기능입니다. 이미 공개된 1.0.0 압축 파일과 NuGet 패키지는 바뀌지 않았습니다. 위의 HTTP 서버와 `LlamaCppModel`, 포트를 받는 `AdaptiveLlamaCppModel`은 기존 코드 그대로 사용할 수 있습니다.

작업자는 소스로만 제공합니다. .NET 11 SDK를 설치하고 저장소나 압축을 푼 폴더의 루트에서 빌드하세요. 준비를 마치면 대화 생성은 오프라인으로 동작합니다.

```powershell
./tools/Install-LocalModel.ps1 -Conversation   # CPU만 쓸 PC에서는 -CpuOnly 추가
dotnet build tools/PacedWorker -c Release
```

모델은 기본 위치에 설치하세요. 작업자는 `-Directory`로 지정한 위치를 지원하지 않습니다. 빌드가 끝나면 `tools/PacedWorker/bin/Release/net10.0/win-x64` 폴더 전체를 게임과 함께, 다른 사용자가 바꿀 수 없는 로컬 폴더에 배포합니다. 모델과 llama.cpp DLL은 이 폴더에 없으므로 플레이어의 PC에도 같은 기본 설치와 .NET 10 런타임(x64)이 필요합니다.

로딩 중에 한 번 시작합니다. `workerPath`는 배포한 `Npc.PacedWorker.exe`의 절대 경로이고 `loadingCancelled`는 로딩 취소 토큰입니다.

```csharp
using System.Diagnostics;
using System.Threading;
using Npc.Autonomy;
using Npc.LocalLlm;

// CPU만 쓰려면 gpuLayers: 0, threads: 1 또는 2
using var paced = await PacedLlamaCppModel.StartAsync(workerPath, gpuLayers: 33, threads: 2, loadingCancelled);
LoadSample? latest = null;
using var load = WindowsInferenceLoad.Start((cpuLoad, gpuLoad) =>
    Volatile.Write(ref latest, new LoadSample(cpuLoad, gpuLoad)));
var dialogue = new DialogueService(paced);
await NpcAgent.WarmUpSpeechAsync();
await RunGameAsync(dialogue, OnFrame);

// 게임 스레드에서 프레임마다 한 번, 직전 프레임 전체 시간을 밀리초로 넘깁니다.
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

`WindowsInferenceLoad`는 새로 측정한 값만 알리며, 읽을 수 없는 PC에서는 콜백을 부르지 않습니다. 모르는 값은 위처럼 `-1`로 넘깁니다. 게임 스레드에서 `Wait()`나 `Sleep`, 빈 반복문으로 답을 기다리거나 부하를 흉내 내지 마세요.

직전 프레임에서 게임이 GPU 프레임 자리를 기다리며 막힌 시간을 잴 수 있다면 `ReportFrame`의 네 번째 선택 인자 `gpuQueueWaitMilliseconds`에 밀리초로 넘기세요. 이 값은 프레임 시간에 더하지 말고, 수직 동기화나 프레임 제한을 기다린 시간도 이 값에 넣지 마세요. 생략하면 0이므로 위 코드는 그대로 써도 되며, CPU 작업자는 이 값을 무시합니다.

GPU와 CPU 작업자를 함께 쓰려면 작업자, 센서, 서비스를 만드는 부분을 다음 코드로 바꿉니다. `OnFrame`에서는 `gpu`와 `relief` 모두에 `ReportFrame`을 호출하세요.

```csharp
using var gpu = await PacedLlamaCppModel.StartAsync(workerPath, gpuLayers: 33, threads: 2, loadingCancelled);
using var relief = await PacedLlamaCppModel.StartAsync(workerPath, gpuLayers: 0, threads: 2, loadingCancelled);
using var model = new AdaptiveLlamaCppModel(gpu, relief);
LoadSample? latest = null;
using var load = WindowsInferenceLoad.Start((cpuLoad, gpuLoad) =>
{
    Volatile.Write(ref latest, new LoadSample(cpuLoad, gpuLoad));
    model.ReportLoad(cpuLoad, gpuLoad);
});
var dialogue = new DialogueService(model);
```

대화가 없을 때도 작업자마다 모델이 메모리에 남습니다. CPU 작업자의 RAM과 GPU 작업자의 VRAM 및 RAM을 게임의 메모리 예산에 더하세요. 두 작업자를 쓰면 모델 두 벌이 필요합니다.

`AdaptiveLlamaCppModel`은 생성에 성공한 뒤부터 두 작업자를 함께 해제합니다. 시작 도중 예외가 나면 이미 시작한 작업자는 게임이 해제해야 하며, 위 코드에서는 각 `using`이 처리합니다. GPU를 쓸 수 없을 때 CPU로 자동 전환하지 않으므로 예외를 받아 CPU 작업자를 시작하거나 `new DialogueService()`로 생성 대화를 끄세요. 종료할 때는 진행 중인 대화를 취소하고 NPC, `load`, 모델 순서로 해제합니다.

## English

For Unity 6, copy the `com.cianjs.npc-autonomy` folder into your game's `Packages` directory. For Godot .NET or another .NET Standard 2.1 host, reference only `Npc.Autonomy.dll` from that folder. For local dialogue, add the corresponding `com.cianjs.npc-local-llm` folder or its DLL. Existing modular .NET 10 games can use the assemblies in `Modules/net10.0` instead of the portable DLL.

This archive is an unpublished 1.0.1 local candidate. Verify it with the `SHA256SUMS` you received alongside it. `BUILD.json` records the source it was built from. NuGet users can put the two 1.0.1 packages built with it in one directory and add that as a local source. For core behavior alone, only `CianJS.Npc.Autonomy` is needed. The packages on the release page are the public 1.0.0, so do not mix the two versions.

In the .NET tests, this candidate resumed saves written by the published 1.0.0 DLLs. That does not cover every game, so try a copy first. Back up your 1.0.0 saves and write 1.0.1 saves to a separate slot, because 1.0.0 refuses any save that uses the newer features. To go back, reinstall the 1.0.0 files and open the backup. Never change the schema number by hand. If your 1.0.0 reader rejects unknown fields, saves written by the single .NET Standard 2.1 DLL need the `null`-omitting option shown at the top. The separate .NET 10 modules omit those fields already.

The optional PowerShell commands above install and start a local server for Korean dialogue on Windows x64. The server tries Vulkan first and can fall back to CPU during startup. Pass `-GpuLayers all` to require full GPU offload or `-GpuLayers 0` to force CPU execution. If this archive contains `tools/Start-AdaptiveModel.ps1`, you can opt in to two warm servers and choose one per request from total CPU load and the game's own GPU load, using the commands and C# code above. This needs memory for two model copies, uses more CPU and VRAM, and does not guarantee 60 fps. The relief server puts 8 of 33 layers on the GPU by default. Add `-ReliefThreads 4` to limit it to 4 inference threads. Setting `-ReliefThreads` or `-ReliefLayers` yourself also turns off automatic CPU placement on eligible processors. The already published 1.0.0 archive and NuGet packages do not include this feature. The model is a separate download. The kit uses the MIT license. Keep the included `LICENSE.md` with redistributions. External tools and model weights have their own licenses.

### Frame-paced local worker

If this archive contains `tools/PacedWorker`, you can opt in to a separate Windows x64 process that pauses between tokens according to the frame times your game reports. Gameplay and render quality stay as they are, and replies are still generated in full, though they may arrive later. Frame rate and response time are not guaranteed. This requires the 1.0.1 candidate. The published 1.0.0 archive and NuGet packages are unchanged. Games using the HTTP server with `LlamaCppModel`, or `AdaptiveLlamaCppModel` with two ports, need no code changes.

The worker ships as source. Install the .NET 11 SDK and build from the root of the repository or the extracted archive. Dialogue runs offline once setup is complete.

```powershell
./tools/Install-LocalModel.ps1 -Conversation   # add -CpuOnly on a PC without GPU inference
dotnet build tools/PacedWorker -c Release
```

Keep the default model location. The worker does not support an installation made with `-Directory`. Ship the entire `tools/PacedWorker/bin/Release/net10.0/win-x64` folder with your game, in a local folder that other users cannot modify, and pass the absolute path of `Npc.PacedWorker.exe` to `StartAsync`. The folder contains neither the model nor the llama.cpp DLLs, so each player's PC also needs the default model installation and the .NET 10 Runtime (x64).

The C# examples in the Korean section above cover both setups.

- **One worker.** Use `gpuLayers: 33` for the GPU, or `gpuLayers: 0` with `threads: 1` or `2` for CPU only. Call `ReportFrame` once per frame on the game thread with the duration of the whole previous frame in milliseconds, including any VSync or frame-cap wait.
- **GPU and CPU workers.** Pass both to `new AdaptiveLlamaCppModel(gpu, relief)`. Call `ReportFrame` on each worker every frame, and `model.ReportLoad` once for each new load sample.

`WindowsInferenceLoad` calls back only with fresh samples and may never do so on a PC whose counters are unavailable. Treat a sample older than one second as unknown and pass `-1`. Never block or spin the game thread to wait for a reply or to imitate load.

Each worker keeps its model loaded between conversations. Add the CPU worker's RAM and the GPU worker's VRAM and RAM to your game's memory budget. Two workers need two copies of the model.

Once constructed, `AdaptiveLlamaCppModel` disposes both workers. If startup throws before then, your game must dispose any worker that already started, which the `using` declarations in the example do. There is no automatic CPU fallback, so catch the exception and start a CPU worker or turn generated dialogue off with `new DialogueService()`. At shutdown, cancel pending conversations, then dispose the NPCs, `load`, and the model in that order.
