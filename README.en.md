# NPC Autonomy Kit 1.0.0

[한국어](README.md) · [Report a bug](https://github.com/CianJS/npc-autonomy-kit/issues/new?template=bug_report.yml) · [Suggest a change](https://github.com/CianJS/npc-autonomy-kit/issues/new?template=feature_request.yml) · [Contribute](CONTRIBUTING.md) · [MIT](LICENSE.md)

Give a C# game character a set of possible actions, and let them choose based on experience, trust, and emotion. In the inn sample, Nuri greets guests when you carry a tray. Greet them yourself and she clears the table. Turn down her requests for help twice and she proposes another way to share the work.

The game defines goals and valid actions, advances time, and applies the result. The kit handles choice, reservations, interruptions, cooperation, memory, and restoring an agent. The core runs without a game engine, model, GPU, or network connection.

## Try the inn

Install Git and the [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0). The first build may contact NuGet.

```sh
git clone https://github.com/CianJS/npc-autonomy-kit.git
cd npc-autonomy-kit
dotnet build src/Npc.Autonomy -c Release
dotnet run --project samples/Inn -c Release -- --verify
```

Look for both `INN_PASS first=greet` and `INN_PASS first=tidy`. To play in Korean, replace `--verify` with `--play`. Choose **1** to serve food or **2** to greet a guest. At the next prompt, **1** keeps you busy with the ledger and **2** lets you help Nuri. This sample uses authored lines.

## Add it to a game

For prebuilt binaries, download [NPC-Autonomy-Kit-1.0.0.zip](https://github.com/CianJS/npc-autonomy-kit/releases/download/v1.0.0/NPC-Autonomy-Kit-1.0.0.zip) and follow the [installation guide](docs/install.md). The [release page](https://github.com/CianJS/npc-autonomy-kit/releases/tag/v1.0.0) also provides two NuGet packages and SHA-256 checksums.

To build from source, run `dotnet pack src/Npc.Autonomy -c Release` from the repository root. Choose one integration.

| Host | Use |
| --- | --- |
| Unity | Copy `artifacts/com.cianjs.npc-autonomy` into your project's `Packages` directory. |
| Godot .NET or another C# host | Reference `Npc.Autonomy.dll` from that folder. It targets .NET Standard 2.1. |
| Local NuGet | Add `artifacts/packages` as a source and install `CianJS.Npc.Autonomy` 1.0.0. |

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

## Optional local dialogue

The conversation demo generates short **Korean** replies from the speaker's personality, memories, relationship, emotions, and current scene. On Windows x64 with PowerShell 7, install llama.cpp and the quantized Kanana model once. The model file is about 1.52 GB.

```powershell
./tools/Install-LocalModel.ps1 -Conversation
./tools/Demo-Conversation.ps1 -Threads 2 -Genre Inn
```

Ask `지난 장날에 내가 뭘 줬는지 기억나?` (“Remember what I gave you on market day?”). A blank line exits. Use `-Pair` in place of `-Genre Inn` to watch a conversation between NPCs, or `-Compare` to vary one condition at a time. For your own game, pack `src/Npc.LocalLlm` alongside the core.

The demo runs inference on the CPU. In [one test on a Ryzen 9 5900X](docs/verification-speech.md), median response times were 6.17 seconds with one inference thread and 2.95 seconds with two. Results depend on hardware. Generated lines can be wrong. Missing or late replies are skipped. Game actions never depend on parsing the generated text. For precise wording, use the [approved-line sample](samples/Dialogue).

## Contributing and license

[Issues and pull requests](CONTRIBUTING.md) are welcome in English or Korean. A short example of what the player did and what the NPC did next helps us reproduce a problem. Please remove private data before posting.

[Kit CI](https://github.com/CianJS/npc-autonomy-kit/actions/workflows/ci.yml) tests each PR against seven genres, both distribution formats, and .NET 10 and 11.

The kit and samples use the [MIT License](LICENSE.md). Keep the copyright and license notice with redistributions. The optional [llama.cpp](https://github.com/ggml-org/llama.cpp), [Kanana](https://huggingface.co/kakaocorp/kanana-1.5-2.1b-instruct-2505), and [Qwen3](https://huggingface.co/Qwen/Qwen3-0.6B-GGUF) downloads have their own licenses.
