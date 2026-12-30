# NPC Autonomy Kit

[한국어](README.md) · [Report a bug](https://github.com/CianJS/npc-autonomy-kit/issues/new?template=bug_report.yml) · [Suggest a change](https://github.com/CianJS/npc-autonomy-kit/issues/new?template=feature_request.yml) · [Contribute](CONTRIBUTING.md) · [MIT](LICENSE.md)

> **[Download v1.0.0](https://github.com/CianJS/npc-autonomy-kit/releases/tag/v1.0.0).** The 1.0 improvements on `main` build as package version `1.0.1` from source. Use a separate NuGet feed and cache. Back up existing saves first. The public release cannot read schema 3 saves. See [save compatibility](#saves-and-going-back-to-100), [candidate notes](docs/release-1.0.1.md) and [remaining checks](docs/integration-1.0.md).

Give a C# game character a set of possible actions, and let them choose based on experience, trust, and emotion. In the inn sample, Nuri greets guests when you carry a tray. Greet them yourself and she clears the table. Turn down her requests for help twice and she proposes another way to share the work.

## Will it work in my game?

**The core is a .NET Standard 2.1 DLL for C# games.** You can use the prebuilt release without compiling the kit. Building this repository and its samples requires the .NET 11 SDK.

| Environment | Integration | Tested configuration |
| --- | --- | --- |
| Unity 6 | [UPM and Inspector](integrations/Unity/README.md) | Windows x64 Mono and Linux x64 IL2CPP players, seven genres with save and restore. |
| Godot 4.8 .NET | [GDScript add-on](integrations/Godot/addons/npc_autonomy/README.md) or C# DLL reference | Editor registration and headless GDScript on Windows and Linux x64. |
| Unreal Engine 5 | [C++ source plugin and Blueprint component](integrations/Unreal/NpcAutonomy/README.md) | Experimental. Linux x64 native ABI tested from C++. Unreal Editor, UHT and Blueprints remain unverified. |
| Other C# hosts | Choose the portable DLL or the separate .NET 10 modules. | Windows build and package tests, plus seven genres on Ubuntu with both formats on .NET 10 and 11. |
| Optional local LLM | Add `Npc.LocalLlm` alongside the core. | Windows CPU/Vulkan and Linux CPU/CUDA. Linux generated 23/23 replies per profile and passed 22/23 content checks per profile. |

The engine adapters require a source build. Unity produced an ARM64 macOS app and an iOS Xcode project. Mac and mobile execution, Android builds, consoles and minimum hardware requirements remain unverified. [Platform results in Korean](docs/engine-adapters.md) · [Installation](#add-it-to-a-game) · [CI results](https://github.com/CianJS/npc-autonomy-kit/actions/workflows/ci.yml)

## Do I need an LLM?

The game defines what NPCs can see and do, checks success and applies results. The kit handles decisions, reservations, interruptions, cooperation, memory and restoring an agent. The C# core runs without a game engine, GPU, model or network. It also works in games without combat.

| What should the NPC do? | Where to start |
| --- | --- |
| Notice a rush and step in to help | Use [incident responses](docs/ports.md#본-일에-스스로-나서기) without a model. |
| Finish an order by another route when supplies run out | Give the [planner](docs/ports.md#여러-단계를-스스로-이어-가기) action requirements and effects. It can combine them without a scripted sequence. |
| Recall yesterday’s gift and reply in their own voice | Connect [local dialogue generation](#optional-local-dialogue) and provide memories and context. Authored lines also work. |

Incident responses, multi-step planning and the strategy features below require a source build.

### Choosing between solutions

**Start with the model-free planner.** If everyday jobs leave a goal blocked, the game can supply extra actions and nearby objects. Enable `new StrategyAdvisor(planWhenDeferred: true)` for a bounded search by action cost. With a local model connected, the kit works backwards from the goal. Only when multiple candidates remain does the model choose one or decline. The game still checks consent and applies each effect.

| Scene tested | Bounded search without a model | Local LLM enabled |
| --- | --- | --- |
| A canal closes before food can reach a village | Make three mule trips, then distribute food | Same sequence, zero inference calls |
| Change four couriers from hurried to frugal | All four keep their original routes | Three switch from paid bike rental to walking |
| Ask Nuri to tidy the storeroom when she has evening plans | She declines once and keeps sweeping | Same decision, with a freshly worded explanation |

In the December 28 comparison, both configurations completed 14/14 scenarios across seven genres. They followed identical steps in 13. The current short search also solves the busy café that previously exceeded its budget. With `completeWithRules: true`, the CPU planner finished a five-beat count-in and a nine-step greenhouse task after four model decisions. [Previous results and timings in Korean](docs/llm-comparison.md) · [Strategy API](docs/ports.md#막힌-목표의-순서를-로컬-모델에-묻기) · [Try the JSON scenes](verification/StrategyTrial/README.md).

Source builds enable [`Aim.FocusSearch`](docs/ports.md#여러-단계를-스스로-이어-가기) by default for new goals. An optional [`CpuStrategyQueue`](docs/ports.md#대화-중에도-별도-cpu-예산으로-요청-분산하기) lets other NPCs work on blocked goals while the player is talking. Use [game records](docs/conversation.md#장부나-약속을-확인할-때) for replies about confirmed schedules, ownership or amounts.

## Try the inn

Install Git and the [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0). The first build may contact NuGet.

```sh
git clone https://github.com/CianJS/npc-autonomy-kit.git
cd npc-autonomy-kit
dotnet build src/Npc.Autonomy -c Release
dotnet run --project samples/Inn -c Release -- --verify
```

Look for both `INN_PASS first=greet` and `INN_PASS first=tidy`. To play in Korean, replace `--verify` with `--play`. Choose **1** to serve food or **2** to greet a guest. At the next prompt, **1** keeps you busy with the ledger and **2** lets you help Nuri. This sample uses authored lines.

Run `dotnet run --project samples/Inn -c Release -- --promise` to see [how keeping or breaking a promise changes Dami’s choice of partner](samples/Inn/PromiseShift.cs) after a save and reload.

For a second noncombat game, run `dotnet run --project samples/Archive -c Release` to [play a coastal archive in Korean](samples/Archive/README.md). Reserve the shelf while the roof leaks and watch where the librarian moves the books. Append `-- --verify` to compare 90 days of choices, refusals and trust with and without a save during every shift.

## Try a shared activity

One guest applauds, another wants to sleep, and a server keeps working. A friend remembers a plan after a save and asks once when the player changes course. The player can still leave. The [sample](samples/Conversation/SocialScene.cs) and [integration notes in Korean](docs/social.md) cover invitations, limited speaking turns, and scheduled updates for offscreen characters. These additions require this source build. The original `v1.0.0` downloads predate them.

```sh
dotnet build src/Npc.LocalLlm -c Release
dotnet run --project samples/Conversation -c Release -- --social --offline --change --verify
```

Omit `--change` to keep the plan. With the optional model installed, run `./tools/Demo-Conversation.ps1 -Threads 2 -Social` to see the Korean lines generated for the guests and the friend.

In the source build, Nuri also keeps plans of her own. She means to visit the hot spring this evening. Ask her to help in the storeroom and she declines once. Ask again and she gives up the trip and comes along. When she is angry, she turns down every request and goes alone, and the number of refusals survives a save. Your rules decide what she refuses. The kit keeps the plan, who agreed to come, and whether she has already objected. See the [sample](samples/Conversation/OwnPlanScene.cs). With the model installed, `./tools/Demo-Conversation.ps1 -Threads 2 -OwnPlan` generates her refusal in Korean.

```sh
dotnet run --project samples/Conversation -c Release -- --own-plan --offline --verify
```

## Add it to a game

In this source build, the [engine adapters](docs/engine-adapters.md) plan up to 16 steps by default. Set `MaxSteps` and `MaxStates` for longer goals and check `LastPlanBlock` to distinguish an exhausted search budget from a missing route. Save [strategy memory](docs/ports.md) alongside your character to preserve refusals. `AllowRetry` lets the NPC ask again. Execution still needs consent.

For the new components, run this command from the repository root with the .NET 11 SDK, PowerShell 7 and an empty output directory.

```powershell
pwsh -File tools/Pack-EngineAdapters.ps1 -OutputDirectory artifacts/engines
```

Install the Unity tarball through Package Manager, extract the Godot ZIP into a Godot .NET project or extract the Unreal ZIP under `Plugins` and run the included native build script. Each engine package includes the portable core. The components select actions, reserve targets and wait for the game to confirm outcomes.

**Choose the character and the conversation UI.** In [Unity](integrations/Unity/README.md), add Autonomous NPC to your character and assign a shared HUD, a bubble prefab or a custom view to NPC Dialogue. In [Godot .NET](integrations/Godot/addons/npc_autonomy/README.md), assign existing Label nodes or use the built-in bubble. For silent units, omit dialogue. For a speaker without actions, turn off Enable Actions. Behavior and speech use the same actor's relationships and emotions. Only explicitly shared descriptions of direct memories are used. Add `-IncludeUnityModel` to the command above to build the optional Unity client. Local generation requires a separate model server. The experimental Unreal adapter can forward game-supplied text to your widget.

For prebuilt binaries, download [NPC-Autonomy-Kit-1.0.0.zip](https://github.com/CianJS/npc-autonomy-kit/releases/download/v1.0.0/NPC-Autonomy-Kit-1.0.0.zip) and follow the [1.0.0 installation guide](https://github.com/CianJS/npc-autonomy-kit/blob/v1.0.0/docs/install.md). The [release page](https://github.com/CianJS/npc-autonomy-kit/releases/tag/v1.0.0) also provides two NuGet packages and SHA-256 checksums.

To build from source, run `dotnet pack src/Npc.Autonomy -c Release` from the repository root. Choose one integration.

| Host | Use |
| --- | --- |
| Unity | Copy `artifacts/com.cianjs.npc-autonomy` into your project's `Packages` directory. |
| Godot .NET or another C# host | Reference `Npc.Autonomy.dll` from that folder. It targets .NET Standard 2.1. |
| Local NuGet | Add `artifacts/packages` as a source and install the `CianJS.Npc.Autonomy` 1.0.1 package you built. |
| Separate .NET 10 modules | Use the project references or DLLs described in the [development guide](docs/development.md). |

Start with a shared work board. Each NPC offers its own evaluation of the available work. Apply a world change only when completion succeeds.

```csharp
using Npc.Autonomy;
using Npc.Decision;

var board = new WorkBoard();
using var npc = new NpcAgent("helper", board: board);
bool pending = true;
var jobs = new[] {
    new Opportunity("help", "request:17", new Goal("team", 15),
        _ => pending ? Evaluation.Allow(30, "waiting") : Evaluation.Block("done"))
};
var step = npc.Pursue(jobs, _ => pending);
if (step.Step == PursuitStep.Started && npc.TryComplete(npc.CurrentToken, _ => pending))
    pending = false;
```

See the [inn simulation](samples/Inn/InnScenes.cs), [seven genre ports](samples/Ports), and [integration and save guide in Korean](docs/ports.md). The rhythm game, for example, uses the timing of each musician's last note to change parts in the next bar.

In this source build, you can also give each NPC its own `Need` list. Time and observed events raise or lower a need, and the NPC forms and keeps its own goal from it. The game still supplies the available actions and applies every effect. NPCs without needs behave as before and keep the same save version. The single DLL still writes the unused new fields to JSON as `null`; the separate modules omit them. This is not in the published 1.0.0 files. The [Cafe](samples/Ports/Cafe/Program.cs), [Life](samples/Ports/Life/Program.cs) and [RPG](samples/Ports/Rpg/Program.cs) ports show it.

The source build can also plan several steps. Describe what each action requires and is expected to change, and give a goal an `Aim`. The kit finds a bounded, deterministic route from the facts you pass, offers its first step, and plans again from the real facts after every result. The same three ports include failures, lost resources and goals without a route.

NPCs in the source build can also learn whom to rely on. When one accepts a request, tell the one who asked how it really ended. Kept promises make it ask that partner again. A broken one makes it look elsewhere, or refuse small favours in return, until the partner actually does that same job. An apology alone does not settle it.

They can also learn from what they did themselves. Name the situation in `ActionPolicy.Teaches` and, when the job has ended, pass the real result to `LearnFrom`. The NPC then leans towards or away from that action in that situation, even after it has forgotten the event, until new results say otherwise. Cancelled jobs and jobs the game stopped teach nothing.

To use all of this in a new game, implement `INpcWorld` (`Options`, `Facts`, `Allows`, `Apply`) and call `NpcDriver.Step(tick)` for each NPC. The driver runs every confirmed effect and lesson once, refuses late or repeated callbacks, retries, and delivers requests between NPCs. It uses the same `NpcAgent` calls and adds nothing to the save. The Cafe, Life, RPG and [Rhythm](samples/Ports/Rhythm/Program.cs) ports each combine all five features this way.

Generated dialogue can use the same state. `SpeechScene.Motive` turns the NPC's goal, a promise the listener broke, or its current job into a sentence you allow the model to see. Used motives are saved per listener, and a line whose motive ended while it was generated is dropped. When what may be disclosed changes, pass the current scene to `TryPresentSpeech` and `Prefetch` again: a line whose motive that scene hides or words differently is not shown, and an unsent prediction is withdrawn. See [the Korean guide](docs/conversation.md#자기-동기로-말하기).

Three more optional parts of the source build work without a model, and their guides are in Korean.

- [`Persona`](docs/social.md#한-번-적은-성격으로-행동하고-말하게-할-때) describes a character once, for both its choices and its generated lines.
- [`PromiseBook`](docs/social.md#부탁을-약속으로-만들고-실제로-지키게-할-때) turns a request into an agreed time. A counteroffer is not a promise until the other side agrees, and trust changes only with the real outcome.
- [`WhyNot`](docs/social.md#부탁을-지나친-상대-대신-다른-사람을-찾게-할-때) gives the remembered reason a character went to someone else instead of you.

```sh
dotnet run --project samples/Conversation -c Release -- --promises --offline --verify
dotnet run --project samples/Conversation -c Release -- --partner --offline --verify
```

## Saves and going back to 1.0.0

The 1.0.1 candidate accepts valid schema 1 and 2 saves. In the .NET tests it resumed the saves written by the published 1.0.0 DLLs, but those tests cannot cover every game, so try a copy of your own saves first. It keeps writing the same schema 2 until a character uses something 1.0.0 does not know: needs, incidents, history with a partner, lessons, used motives, or current or paused work with `Serves` or `Teaches`. Those saves are schema 3, and 1.0.0 refuses them.

- **Before the first save,** copy the whole 1.0.0 slot and leave that copy alone. Write 1.0.1 saves to a separate slot.
- **To go back,** reinstall the 1.0.0 files and open the copy. Later progress is not carried over. There is no converter, and changing the schema number to 2 can make 1.0.0 drop data without an error.
- **To check a save,** call `npc.Capture("my-game").FindV100Losses()`. An empty list means that character's snapshot holds no value that 1.0.0 lacks. If your 1.0.0 reader rejects unknown fields and you save with the single .NET Standard 2.1 DLL, also leave out `null` values when writing. The separate .NET 10 modules already omit them. The check covers one character and not the rest of your slot.
- **Save together** the world, its clock and event numbers, every character, and any `SharedAgenda`, `PromiseBook`, `Conversation` and `WakeSchedule` you use. Tokens are new after a load, so reconnect animations and ask again where consent was pending. Assign `Persona` again before the first decision. The [save guide in Korean](docs/ports.md#한-슬롯에-함께-저장할-것) has the full list.

Before 1.0.1, source builds wrote work with only `Serves` as schema 2, and 1.0.0 dropped the value silently. The candidate reads those saves and writes schema 3 while such work remains. This was checked on .NET with the DLLs from the published 1.0.0 archive. Exchanging saves with 1.0.0 inside Unity or Godot has not been tested.

## Optional local dialogue

On a Ryzen 9 5900X, with 128 active NPCs sharing one logical core with the local model, 23/23 replies arrived before the deadline in both runs. Median latency went from 6.65 to 6.67 seconds, p95 from 9.26 to 8.28 seconds. This test used a restricted desktop CPU. Low-end hardware remains untested.

In the [Unity 4K stress scene](docs/rendering.md), the paced GPU worker reached 59.919 fps and dual-worker routing reached 57.821 fps under standard rendering. With `-Buffered -PreciseClock -ResolveOnce`, dual-worker routing reached 59.997 fps over two minutes with all 48 replies delivered. These options can increase display latency and require a game that does not read intermediate render results.

The game can show model activity and response time independently. Pass a [`DialogueDisplaySettings`](src/Npc.Autonomy/DialogueDisplay.cs) instance to `turn.GetDisplay(settings)` on the game thread. `ShowModelIndicator` defaults to `true` and `ShowResponseTime` defaults to `false`. Hiding either leaves inference and dialogue history unchanged. In the Unity sample with dialogue enabled, press `F1` for settings, `I` for the indicator or `T` for the timer.

The conversation demo generates short **Korean** replies from the speaker's personality, memories, relationship, emotions, and current scene. On Windows x64 with PowerShell 7, install llama.cpp and the quantized Kanana model once. The model file is about 1.52 GB.

```powershell
./tools/Install-LocalModel.ps1 -Conversation
./tools/Demo-Conversation.ps1 -Threads 2 -Genre Inn
```

Ask `지난 장날에 내가 뭘 줬는지 기억나?` (“Remember what I gave you on market day?”). A blank line exits. Use `-Pair` in place of `-Genre Inn` to watch a conversation between NPCs, or `-Compare` to vary one condition at a time. For your own game, pack `src/Npc.LocalLlm` alongside the core.

This source build prefers Vulkan for inference and can start on the CPU if the GPU is unavailable. Run the installer again to add GPU support to an existing CPU installation. It reuses verified weights. Look for the reported layer count at startup. Use `-GpuLayers all` to require full GPU offload, `-GpuLayers 8` to limit it, or `-GpuLayers 0` to force CPU inference. See the [GPU measurements in Korean](docs/gpu.md).

If the first conversation causes a frame hitch, try calling `await NpcAgent.WarmUpSpeechAsync();` once while loading. If the game and model compete for CPU time, add `-PreferGame` to the launch command and compare. Both are optional and require this source build. The [rendering measurements in Korean](docs/rendering.md) show their effects.

If you are targeting 60 fps without lowering render quality or shortening replies, you can keep two servers warm and choose one for each request from recent CPU and GPU load. This is opt-in, requires the current source build, and is not in the published 1.0.0 archive or NuGet packages.

```powershell
./tools/Start-AdaptiveModel.ps1
```

```csharp
using Npc.Autonomy;
using Npc.LocalLlm;

// Once, while loading. RunGameAsync stands for your game session.
using var model = new AdaptiveLlamaCppModel(gpuPort: 18083, reliefPort: 18084);
using var load = new WindowsInferenceLoad(model); // Disposed before the model.
var dialogue = new DialogueService(model);        // Pass this one service to every NPC's TryBeginSpeech.
await NpcAgent.WarmUpSpeechAsync();
await RunGameAsync(dialogue);
```

The choice uses CPU load for the whole PC and GPU load for the game process only. Requests go to the GPU server right away at 90% CPU or higher, whatever the GPU load, or at 60% CPU or higher while GPU load is below 78%. Below 50% CPU, they move to the relief server once GPU load has stayed at 80% or higher for 0.40 seconds, or immediately at 90%. They return to the GPU server after 0.75 seconds in which every sample shows GPU load below 78% or CPU load at 60% or higher. The two conditions can alternate during that time. This keeps a brief CPU spike below 90% from sending requests to a busy GPU. Any other sample keeps the current server and restarts the wait. With no valid sample in the last second, requests use the relief server. A server that fails a request is avoided for 5 seconds unless the other one has also just failed. The failed request is not retried.

The relief server puts 8 of the model's 33 layers on the GPU and keeps the remaining 25 on the CPU. Both servers use the same weights, prompt, grammar, and generation settings. The setup needs memory for two model copies, uses more CPU time and VRAM, and may reply later. By default the relief server uses up to 6 CPU threads to read the prompt and to generate, never more than the PC's logical processors. Add `-ReliefThreads 4` to lower that to 4. To reduce the relief server's GPU footprint, start with `-ReliefLayers 4`, or `0` for CPU only. Both use more CPU and may delay replies. None of these settings guarantees 60 fps.

On some symmetric CPUs with two last-level caches, the launcher also keeps the relief server on the cores of the second cache. It does this once at startup and leaves scheduling to the OS if the CPU does not qualify. Setting `-ReliefLayers` or `-ReliefThreads` yourself turns placement off, so `-ReliefLayers 8` keeps the default layer count without it.

`model.LastDecision` shows the most recently dispatched request across all NPCs, so it may not describe an earlier line. `WindowsInferenceLoad` samples load automatically on Windows x64 with any engine. On other platforms, or if you prefer metrics your engine provides, replace it with `model.ReportLoad(cpu, gpu)` about every 0.2 seconds, using total CPU and game GPU utilization from 0 to 1. Do not use both, and do not derive load from capped frame time. With limited memory or no Vulkan, keep the single server and `LlamaCppModel`. See the [exact rules and options in Korean](docs/gpu.md#부하에-맞춰-서버-고르기).

The Windows x64 source build also has an opt-in worker that slows generation according to your game's frame times. Existing HTTP integrations keep working unchanged. See the [setup guide](docs/install.md#frame-paced-local-worker).

Add `-SingleSentence` to keep ordinary open-ended Korean replies to one complete sentence. This option also requires this source build.

```powershell
./tools/Demo-Conversation.ps1 -GpuLayers 24 -Threads 1 -SingleSentence -Verify
```

In C#, use `new LlamaCppModel(18083, singleSentence: true)` to request one complete sentence. By default the HTTP model may omit the optional second sentence when recent timings put the deadline at risk. Automatic turns, focused lines, declared motives and intents, and replies to settled requests keep their formats during automatic adjustment. Set `new LlamaCppModel(18083, singleSentence: false, adaptToBudget: false)` to opt out. See the [details in Korean](docs/conversation.md#한-문장으로-답하기).

For Korean questions about game state, expose only facts this speaker may share through [`SpeechScene.ReadRecords` and `RecallRecord`](docs/conversation.md). The kit looks up matching records and reports uncertainty when it cannot identify a single answer. These lookups do not require a running model.

Generated lines can be wrong. Missing or late replies are skipped. Game actions never depend on parsing the generated text. For precise wording, use the [approved-line sample](samples/Dialogue).

## Contributing and license

[Issues and pull requests](CONTRIBUTING.md) are welcome in English or Korean. A short example of what the player did and what the NPC did next helps us reproduce a problem. Please remove private data before posting.

[Kit CI](https://github.com/CianJS/npc-autonomy-kit/actions/workflows/ci.yml) tests each PR against seven genres, both distribution formats, and .NET 10 and 11. The Linux job also runs the packaged add-on in Godot .NET. [Apple Silicon checks](.github/workflows/apple-silicon.yml) run separately before release.

The kit and samples use the [MIT License](LICENSE.md). Keep the copyright and license notice with redistributions. The optional [llama.cpp](https://github.com/ggml-org/llama.cpp), [Kanana](https://huggingface.co/kakaocorp/kanana-1.5-2.1b-instruct-2505), and [Qwen3](https://huggingface.co/Qwen/Qwen3-0.6B-GGUF) downloads have their own licenses.
