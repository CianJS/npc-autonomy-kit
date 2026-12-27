using System.Diagnostics;
using System.Text.Json;
using Npc.Autonomy;
using Npc.Decision;
using Npc.Execution;
using Npc.Memory;

internal static class SocialScene
{
    public static async Task Run(DialogueService service, bool offline, bool verify, bool change)
    {
        int requests = 0, shown = 0;
        using var traveler = new NpcAgent("traveler", preferences: new Dictionary<string, int> { ["listen"] = 30 });
        using var guest = new NpcAgent("guest", preferences: new Dictionary<string, int> { ["quiet"] = 20 });
        using var server = new NpcAgent("server");
        using var away = new NpcAgent("away");
        var performance = new Experience(1, 0, "player", "music", 40, Perception: PerceptionType.Witness);
        var choices = new[] { new Reaction("listen", 0, true), new Reaction("quiet", 0, true) };
        server.Pursue([new("serve", "tray", new("work", 0), _ => Evaluation.Allow(50, "order"), new ActionPolicy(2))], _ => true);
        var token = server.CurrentToken;
        Console.WriteLine("여관에서 민호가 기타를 연주합니다.");
        using (var audience = new ReactionScene(performance.Id, maxSpeakers: offline ? 0 : 2, spacing: 10))
        {
            foreach (var actor in new[] { guest, traveler, server })
            {
                actor.Observe(performance);
                var reaction = audience.Consider(actor, choices);
                Console.WriteLine(reaction?.Id switch
                {
                    "listen" => "연우가 박자를 맞추며 박수를 칩니다.",
                    "quiet" => "소담이 눈을 비비며 연주자를 돌아봅니다.",
                    _ => "직원은 묵묵히 서빙을 계속합니다."
                });
            }
            if (audience.Consider(away, choices) != null) throw new Exception("An absent listener reacted.");

            // 게임에서는 장면 진행값과 실제 렌더링 시점으로 호출한다. 여기서는 두 시점만 재현한다.
            foreach (int position in new[] { 5, 15 })
            {
                var next = audience.NextSpeaker(position);
                if (next == null) continue;
                bool ask = next.Agent == traveler;
                var scene = new SpeechScene(ask
                    ? new("연우", "낯선 곡을 좋아하는 호기심 많은 여행자", "짧고 자연스러운 존댓말")
                    : new("소담", "아침 일찍 길을 떠나야 해서 잠을 자고 싶은 손님", "짧고 자연스러운 존댓말"),
                    "player", "민호", "밤이 깊은 여관 홀에서 민호가 기타를 연주하고 있다.",
                    Intent: ask ? "연주가 마음에 들어 곡의 이름을 묻는다." : "내가 잠들 수 있게 기타 소리를 낮춰 달라고 부탁한다.")
                {
                    Focus = ask ? new("곡", SpeechForm.Question) : new("소리", SpeechForm.Request, firstPerson: true)
                };
                var chat = new Conversation(next.Agent.Id, "player");
                var timer = Stopwatch.StartNew();
                var turn = audience.TryBeginSpeech(position, next, chat, scene, service);
                await Show(ask ? "song" : "quiet", next.Agent, chat, scene, turn, timer,
                    text => ask ? text.Contains("이름") || text.Contains("제목") || text.Contains("무슨 곡") || text.Contains("어떤 곡")
                        : text.Contains("줄여") || text.Contains("낮춰"));
            }
        }

        // 장면이 끝난 뒤 게임 시간을 건너뛴다. 실제로 일이 끝날 때만 다음 행동을 정한다.
        var wake = new WakeSchedule();
        wake.Schedule(server.Id, 2);
        wake.AdvanceTo(4, 2, alarm =>
        {
            server.AdvanceTo(alarm.Tick);
            if (!server.TryComplete(token, a => a.TargetId == "tray")) throw new Exception("Missing delivery.");
            Console.WriteLine("서빙을 마친 직원이 돌아옵니다.");
        });

        using var friend = new NpcAgent("friend", tick: 4, preferences: new Dictionary<string, int> { ["social"] = 30 });
        var agenda = new SharedAgenda(4);
        var plan = friend.Decide([
            new("invite", "player", new("social", 0), _ => Evaluation.Allow(20, "free")),
            new("rest", null, new("rest", 0), _ => Evaluation.Allow(35, "tired"))
        ]);
        if (plan.Selected?.Id != "invite" || !friend.TryStart(plan, _ => true) ||
            !friend.TryComplete(friend.CurrentToken, _ => true) || !agenda.TryInvite(1, "market", friend.Id, 6, 9, "player"))
            throw new Exception("Invitation not offered.");
        Console.WriteLine("도윤이 저녁 야시장 동행을 제안합니다. 민호가 수락합니다.");
        if (!agenda.TryRespond(1, "player", true)) throw new Exception("Missing consent.");
        friend.Remember("market", new(2, 4, "player", "promise", 70, Pinned: true, TargetId: friend.Id));
        wake.Schedule(friend.Id, 6);
        var save = JsonSerializer.Serialize(new Save(agenda.Capture(), wake.Capture(), friend.Capture("inn")));
        var loaded = JsonSerializer.Deserialize<Save>(save)!;
        agenda = SharedAgenda.Restore(loaded.Agenda);
        wake = WakeSchedule.Restore(loaded.Wakes);
        using var actorAfterLoad = NpcAgent.Restore("inn", friend.Id, loaded.Friend);
        wake.AdvanceTo(6, 1, alarm =>
        {
            actorAfterLoad.AdvanceTo(alarm.Tick);
            agenda.AdvanceTo(alarm.Tick);
        });
        var conflict = agenda.FindConflict("player", 6, 8) ?? throw new Exception("Lost reservation.");
        if (!agenda.TryRequestChange(conflict.Id, "player") || agenda.TryRequestChange(conflict.Id, "player"))
            throw new Exception("Expected one reminder.");
        Console.WriteLine("불러온 뒤 민호가 창고로 가려 하자 도윤이 약속을 떠올립니다.");
        if (!offline)
        {
            var scene = new SpeechScene(new("도윤", "약속을 소중히 여기는 동료", "친근한 반말"),
                "player", "민호", "저녁이 됐는데 민호가 창고를 정리하러 가려 한다.",
                Intent: "오늘 저녁에 하기로 했던 약속을 구체적으로 상기시킨다.");
            var chat = new Conversation(friend.Id, "player");
            var timer = Stopwatch.StartNew();
            var reminder = actorAfterLoad.TryBeginSpeech(chat, scene, service,
                e => e.Kind == "promise" ? "민호와 오늘 저녁에 같이 야시장에 가기로 약속했다." : null);
            await Show("promise", actorAfterLoad, chat, scene, reminder, timer, text => text.Contains("야시장"));
        }
        if (!agenda.TryReconfirm(conflict.Id, "player", !change)) throw new Exception("Consent not recorded.");
        bool done = agenda.TryComplete(conflict.Id, activity => activity.Includes("player") && activity.Includes(friend.Id));
        if (done == change || !done && !agenda.TryCancel(conflict.Id)) throw new Exception("Schedule conflict.");
        actorAfterLoad.Observe(new(3, 6, "player", done ? "kept" : "cancelled", 60, TargetId: friend.Id), resolves: 2);
        Console.WriteLine(done ? "두 사람은 함께 야시장에 갑니다." : "민호가 일정을 바꿨습니다. 동행은 취소됩니다.");
        if (verify && (offline ? requests != 0 : requests != 3 || shown != 3))
            throw new Exception($"Unexpected speech results: shown={shown} requested={requests}");
        Console.WriteLine($"SOCIAL_PASS requests={requests} shown={shown} kept={done} reminders=1");

        async Task Show(string stage, NpcAgent actor, Conversation chat, SpeechScene scene, SpeechTurn? turn,
            Stopwatch watch, Func<string, bool> approve)
        {
            if (turn == null) return;
            requests++;
            await turn.Ready;
            bool displayed = actor.TryPresentSpeech(turn, chat, scene, out var line, approve);
            if (verify) Console.WriteLine($"SPEECH stage={stage} source={turn.Source} shown={displayed} ms={watch.ElapsedMilliseconds}");
            if (!displayed) return;
            shown++;
            Console.WriteLine($"{scene.Speaker.Name}  {line!.Text}");
        }
    }

    private sealed record Save(SharedAgendaSnapshot Agenda, WakeScheduleSnapshot Wakes, AgentSnapshot Friend);
}
