using System;
using System.Threading;
using System.Threading.Tasks;
using Npc.Autonomy;
using Npc.Engine;
using Npc.Unity;
using UnityEngine;

public sealed class ComponentProbe : MonoBehaviour
{
    public NpcDialoguePanel Panel;
    public NpcBubble Prefab;

    private sealed class TestModel : IDialogueModel
    {
        public string Prompt;
        public readonly TaskCompletionSource<string> Reply = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<string> GenerateAsync(DialoguePrompt prompt, CancellationToken token)
        {
            Prompt = prompt.Messages[0].Content;
            token.Register(() => Reply.TrySetCanceled());
            return Reply.Task;
        }
    }

    private static async Task Until(Func<bool> done, string message, int seconds = 8)
    {
        float start = Time.realtimeSinceStartup;
        while (!done() && Time.realtimeSinceStartup - start < seconds) await Task.Yield();
        Check(done(), message);
    }

    private static void Check(bool ok, string why)
    {
        if (!ok) throw new Exception(why);
    }

    private async void Start()
    {
        try
        {
            GameplayProbe.Run(Resources.Load<TextAsset>("Games").text);
            var scene = GetComponent<AutonomousNpc>();
            await CheckUi(scene);
            Check(scene.Profile.Personality == "신중함" && scene.Profile.Memories[0].TrustDelta == -25 &&
                scene.Profile.Actions[1].NeedsConsent && scene.LastEventId == 1 && scene.NeedLevel == 40, "inspector");
            Check(scene.Step(2) && scene.ActionId == "eat" && scene.NeedLevel == 50, "need");
            Check(scene.Consent(scene.Ticket, true) && scene.Finish(scene.Ticket, true) && scene.NeedLevel == 0, "relief");
            foreach (var row in new[] { "Cafe brew wash", "Life deliver wait", "Rhythm duet count",
                "Rpg heal fetch", "Sports pass screen", "Strategy ferry cart", "Survival filter boil" })
            {
                var data = row.Split(' ');
                RunGame(data[0], data[1], data[2], scene.Board);
            }
            Debug.Log("NPC_COMPONENT_PASS games=7 inspector=true save=true stale=0");
            Application.Quit(0);
        }
        catch (Exception ex)
        {
            Debug.LogException(ex);
            Debug.LogError("NPC_COMPONENT_FAIL");
            Application.Quit(1);
        }
    }

    private async Task CheckUi(AutonomousNpc scene)
    {
        var view = scene.GetComponent<NpcDialogue>();
        Check(view && view.Anchor.name == "Head" && view.View is NpcBubble && view.ShowResponseTime &&
            !view.ShowModelIndicator && view.Speaker == "민" && scene.Speech.Profile.Voice == "정중한 존댓말", "UI bindings");
        string label = null;
        view.TextChanged.AddListener(s => label = s);
        view.ShowLine("어서 오세요.");
        Check(label == view.Text && label == "어서 오세요." && !view.Pending && !view.TryRequest("반가워요"), "custom UI");
        view.enabled = false;
        Check(label == "", "clear on disable");
        var guide = GameObject.Find("Guide").GetComponent<AutonomousNpc>();
        Check(guide.CharacterId == "guide" && guide.Speech.Profile.Name == "안내인" && guide.Step(1) &&
            guide.Ticket == 0, "profile asset");
        var bubble = guide.gameObject.AddComponent<NpcDialogue>();
        bubble.ShowLine("길을 알려 드릴게요.");
        Check(guide.GetComponent<NpcBubble>() && view.Text == "", "default bubble");
        bubble.Hide();
        bubble.View = Prefab;
        bubble.ShowLine("길을 알려 드릴게요.");
        var clone = guide.transform.GetChild(0).GetComponent<NpcBubble>();
        Check(clone && clone != Prefab && clone.MaxWidth == 309 && clone.enabled, "bubble prefab");
        string text = null, name = null, status = null;
        Panel.SpeakerChanged.AddListener(s => name = s);
        Panel.TextChanged.AddListener(s => text = s);
        Panel.StatusChanged.AddListener(s => status = s);
        bubble.View = Panel;
        await Until(() => Panel.Current == bubble, "runtime view switch");
        view.View = Panel;
        view.enabled = true;
        view.ShowLine("어서 오세요.");
        bubble.Hide();
        Check(Panel.Current == view && name == "민" && text == "어서 오세요." && status == "", "panel ownership");
        var model = new TestModel();
        bubble.EnableModel = true;
        bubble.SetService(new DialogueService(model));
        bubble.Situation = "손님과 정원 앞에서 만났다";
        bubble.ListenerName = "지수";
        bubble.ShowResponseTime = true;
        bubble.PublicMemories = new[] { new NpcDialogue.PublicMemory { Kind = "seed", Description = "해바라기 씨앗을 받았다" } };
        Check(guide.ObserveInteraction(1, "player", "seed", 15, "기쁨", 90), "shared state");
        Check(bubble.TryRequest("어디로 갈까요?") && !bubble.TryRequest("다른 길은요?"), "single request");
        await Until(() => bubble.Display.Indicator == ModelIndicator.Generating && model.Prompt != null, "loading");
        Check(name == "안내인" && text == "" && status.Contains("Local AI") && model.Prompt.Contains("해바라기") &&
            model.Prompt.Contains("기쁨"), "model status and prompt");
        model.Reply.SetResult("정원으로 안내할게요.");
        await Until(() => !bubble.Pending, "answer never arrived");
        Check(text == "정원으로 안내할게요." && status.EndsWith(" ms") && status.Contains("Local AI"), "generated response");
        bubble.ShowModelIndicator = false;
        await Until(() => !status.Contains("Local AI") && status.EndsWith(" ms"), "hide icon only");
        bubble.ShowResponseTime = false;
        await Until(() => status == "" && text == "정원으로 안내할게요.", "hide timing only");
        var pending = new TestModel();
        bubble.SetService(new DialogueService(pending));
        Check(bubble.TryRequest("다시 알려 주세요."), "delayed start");
        await Until(() => pending.Prompt != null, "delayed call");
        view.ShowLine("다음 손님이요.");
        await Until(() => pending.Reply.Task.IsCanceled, "cancel prior model");
        Check(Panel.Current == view && text == "다음 손님이요." && !bubble.Pending, "stale panel takeover");
        var changed = new TestModel();
        bubble.SetService(new DialogueService(changed));
        Check(bubble.TryRequest("어디로 가죠?"), "changed listener start");
        bubble.ListenerId = "other";
        await Until(() => !bubble.Pending, "listener not canceled");
        Check(!guide.Speech.Pending && text == "" && Panel.Current == null, "listener changed");
        var args = Environment.GetCommandLineArgs();
        int port = Array.IndexOf(args, "-npcModelPort");
        if (port >= 0)
        {
            var provider = gameObject.AddComponent<NpcLocalModel>();
            provider.Port = int.Parse(args[port + 1]);
            Check(provider.Installed, "local model package");
            bubble.SetService(null);
            bubble.LocalModel = provider;
            bubble.ListenerId = "player";
            bubble.Situation = "지수와 함께 정원에 해바라기를 심으려고 한다";
            bubble.ShowModelIndicator = bubble.ShowResponseTime = true;
            Check(bubble.TryRequest("우리 무슨 꽃을 심을까요?"), "start local model");
            await Until(() => status == "Local AI …", "no model activity");
            await Until(() => !bubble.Pending, "model timeout", 15);
            Check(bubble.Display.Indicator == ModelIndicator.Generated && bubble.Display.ResponseMilliseconds.HasValue &&
                !string.IsNullOrEmpty(text) && name == "안내인" && status.EndsWith(" ms"), "live model answer");
            Debug.Log($"UNITY_LIVE_PASS busy=true status={status} reply={text}");
            bubble.EndConversation();
        }

        var npc = new GameObject("Executor").AddComponent<AutonomousNpc>();
        npc.SecondsPerTick = 0;
        npc.Profile.Actions = new[] { new ActionConfig { Id = "fetch", NeedsConsent = true } };
        var relay = npc.gameObject.AddComponent<NpcActionRelay>();
        var binding = new NpcActionRelay.Binding { ActionId = "fetch" };
        long began = 0, ended = 0;
        binding.Started.AddListener(t => began = t);
        binding.Cancelled.AddListener(t => ended = t);
        relay.Bindings = new[] { binding };
        npc.ActionExecutor = relay;
        Check(npc.Step(0) && began == 0 && npc.Consent(npc.Ticket, true) && began == npc.Ticket && began != 0, "executor");
        Check(npc.SetAvailable("fetch", false) && ended == began && !npc.Finish(began, true), "executor cancellation");
        Debug.Log("UNITY_BINDING_PASS profile=true prefab=true shared_panel=true model_stub=true cancellation=true executor=true");
    }

    private static void RunGame(string game, string preferred, string alternate, NpcBoard board)
    {
        AutonomousNpc Create(string id)
        {
            var npc = new GameObject(id).AddComponent<AutonomousNpc>();
            npc.SecondsPerTick = 0;
            npc.Board = board;
            npc.Profile = new ActorConfig {
                Game = game, Id = id, Personality = "친절함",
                Actions = new[] {
                    new ActionConfig { Id = preferred, Priority = 5, Affinity = 20, Target = "shared", NeedsConsent = true },
                    new ActionConfig { Id = alternate, Priority = 15 }
                }
            };
            return npc;
        }
        var a = Create("민호");
        long request = 0, started = 0, cancelled = 0;
        int count = 0;
        a.ConsentRequested.AddListener((id, t) => { Check(id == preferred, "wrong proposal"); request = t; count++; });
        a.ActionStarted.AddListener((id, t) => started = t);
        a.ActionCancelled.AddListener((id, t) => cancelled = t);
        Check(a.Step(0) && a.Step(0) && count == 1 && request != 0 && !a.Finish(request, true), "before consent");
        var b = Create("지수");
        Check(b.Step(0) && b.ActionId == alternate && b.Finish(b.Ticket, true), "reservation");
        Check(a.Consent(request, false) && a.Step(1) && a.ActionId == alternate && a.Finish(started, true), "decline");
        Check(a.AllowRetry(preferred) && a.Step(2) && count == 2 && a.Consent(request, true), "retry");
        Check(a.Phase == ActorPhase.Running && started != request && !a.Finish(request, true), "stale consent");
        var save = a.CaptureJson();
        bool restarted = false;
        a.ActionCancelled.AddListener((_, __) => restarted = a.Step(2));
        a.enabled = false;
        Check(cancelled == started && !restarted && !a.Finish(started, true), "release on disable");
        var loaded = Create("민호");
        long resumed = 0;
        loaded.ActionStarted.AddListener((id, t) => resumed = t);
        loaded.Profile.Game = "other";
        bool rejected = false;
        try { loaded.LoadJson(save); }
        catch (System.IO.InvalidDataException) { rejected = true; }
        loaded.Profile.Game = game;
        Check(rejected && !loaded.Step(2) && loaded.Ticket == 0, "rejected save started a new actor");
        loaded.LoadJson(save);
        Check(loaded.Step(2) && resumed != 0 && resumed != started && !loaded.Finish(started, true), "load");
        Check(loaded.Finish(resumed, true, 80) && !loaded.Finish(resumed, true), "double finish");
        Check(b.Step(3) && b.ActionId == preferred && b.SetAvailable(preferred, false) && b.Ticket == 0, "withdraw target");
        AutonomousNpc Planner()
        {
            var agent = Create("planner");
            agent.Profile.FocusSearch = true;
            var finish = agent.Profile.Actions[0];
            var prepare = agent.Profile.Actions[1];
            prepare.Goal = finish.Goal = "done";
            prepare.Provides = new[] { "ready" };
            finish.Consumes = new[] { "ready" };
            finish.Provides = new[] { "done" };
            return agent;
        }
        var limited = Planner();
        limited.Profile.MaxSteps = 1;
        Check(limited.Step(0) && limited.Ticket == 0 && limited.LastPlanBlock == PlanBlock.BudgetExhausted, "depth limit");
        Destroy(limited.gameObject);
        var planner = Planner();
        Check(planner.Step(0) && planner.ActionId == alternate && planner.Finish(planner.Ticket, true), "prepare");
        Check(planner.SetFact("ready", true) && planner.Step(1) && planner.ActionId == preferred, "plan step");
        var snapshot = planner.CaptureJson();
        var old = planner.Ticket;
        Check(planner.Cancel(old), "release");
        var again = Planner();
        again.LoadJson(snapshot);
        int stopped = 0;
        long stoppedTicket = 0;
        string stoppedId = null;
        var restoredTicket = again.Ticket;
        again.ActionCancelled.AddListener((id, t) => { stoppedId = id; stoppedTicket = t; stopped++; });
        Check(!again.Consent(old, true) && again.SetFact("ready", false) && stopped == 1 && again.Ticket == 0 &&
            stoppedId == preferred && stoppedTicket == restoredTicket && restoredTicket != old, "stale plan");
        Check(again.Step(2) && again.ActionId == alternate, "replan");
        var replacement = again.Ticket;
        again.enabled = false;
        Check(stopped == 2 && stoppedId == alternate && stoppedTicket == replacement && replacement != restoredTicket &&
            again.Ticket == 0 && !again.Finish(replacement, true), "replacement not cancelled on disable");
        Debug.Log("UNITY_GOAL_PASS " + game);
        Destroy(planner.gameObject);
        Destroy(again.gameObject);
        Destroy(a.gameObject);
        Destroy(b.gameObject);
        Destroy(loaded.gameObject);
    }
}
