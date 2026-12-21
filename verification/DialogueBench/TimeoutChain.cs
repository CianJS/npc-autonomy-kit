using System.Diagnostics;
using System.Text.Json;
using Npc.Autonomy;

internal static class TimeoutChain
{
    // Use the same long and short scenes as the original one-slot reproduction.
    private static readonly string[] Choices = [
        "무사해서 정말 다행이야. 다음에는 꼭 같이 가자.",
        "구해 줘서 고마워. 함께라면 다시 도전할 수 있을 거야.",
        "우리가 함께 지킨 마을이잖아. 모두가 기다리고 있어.",
        "지난번 약속을 아직도 기억해 주다니 조금 놀랐어.",
        "너무 무리하지는 마. 나도 이제는 좀 도와주고 싶어.",
        "이번 일은 내게 맡겨 줘. 네가 쉬는 동안 내가 지킬게.",
        "설마 이렇게 빨리 돌아올 줄은 몰랐어. 반갑다.",
        "혼자서 해내기 어려운 일이었는데 정말 고마웠어.",
        "우리 다음에는 조금 더 여유 있게 출발하는 게 어때?",
        "다친 곳은 이제 괜찮아? 많이 걱정하고 있었어.",
        "돌아올 거라고 믿었어. 나도 이제 같이 가도 될까?",
        "오랜만이야. 마을 사람들에게도 네 소식을 알려야겠어."
    ];

    public static async Task Check(DialogueService service, TextWriter output)
    {
        foreach (char key in "ABC")
        {
            var shortLine = new DialoguePrompt($"방문{key} 들꽃 선물을 떠올린다.", "수줍은 반말", "고마웠어.", "참 기뻤어.");
            var longLine = new DialoguePrompt($"{key} 숲에서 사라진 동료가 동굴을 찾아 헤매다 다시 돌아왔다. 오랫동안 걱정하던 나는 안도하며 말을 건넨다.",
                "마을 경비병, 차분한 반말", Choices);
            var control = await service.ReplyAsync(shortLine, "기본");
            var first = await service.ReplyAsync(longLine, "기본");
            await Task.Delay(17); // The next frame, without retrying the second NPC.
            var elapsed = Stopwatch.StartNew();
            var second = await service.ReplyAsync(shortLine, "기본");
            double ms = elapsed.Elapsed.TotalMilliseconds;

            // A separate recovery probe. Only Busy can be retried, never a failed inference.
            DialogueResult recovered;
            do
            {
                await Task.Delay(100);
                recovered = await service.ReplyAsync(shortLine, "기본");
            } while (recovered.Source == DialogueSource.Busy && elapsed.ElapsedMilliseconds < 8000);

            var log = JsonSerializer.Serialize(new {
                mode = "chain", key, control = control.Source.ToString(), first = first.Source.ToString(),
                second = second.Source.ToString(), ms, recovered = recovered.Source.ToString(),
                recoveryMs = elapsed.Elapsed.TotalMilliseconds
            });
            Console.WriteLine(log);
            output.WriteLine(log);
            output.Flush();
            if (control.Source != DialogueSource.Model || first.Source != DialogueSource.Timeout ||
                second.Source != DialogueSource.Busy || second.Text != "기본" || ms > 100 ||
                recovered.Source != DialogueSource.Model)
                throw new InvalidOperationException("Expected a real timeout, immediate fallback and model recovery.");
        }
    }
}
