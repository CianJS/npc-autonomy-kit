using System.Diagnostics;
using Npc.Autonomy;

// SpeechScheduler를 게임 루프에 연결하는 예제. 모델은 하나이고 대사는 모두 실제로 생성한다.
internal static class ScheduledScene
{
    public static async Task Run(IDialogueModel model, bool verify)
    {
        // 세계 하나에 서비스와 스케줄러를 하나씩 둔다. 느린 PC에서도 세 요청이 차례를 기다릴 수 있게 기한을 늘린다.
        var calls = new CallLog(model);
        using var scheduler = new SpeechScheduler(new DialogueService(calls), lifetimeMilliseconds: 60000);
        using var nuri = new NpcAgent("nuri");
        using var dami = new NpcAgent("dami");
        using var sodam = new NpcAgent("sodam");
        var hall = new SpeechProfile("누리", "다정한 여관 직원", "존댓말");
        var kitchen = new SpeechProfile("다미", "시원시원한 주방 동료", "친근한 존댓말");

        Console.WriteLine("[미리 생성] 민호가 여관으로 다가옵니다.");
        var talk = new Conversation(nuri.Id, "player");
        var welcome = new SpeechScene(hall, "player", "민호", "저녁 장사 준비를 마친 여관에 민호가 들어왔다",
            Intent: "민호에게 반갑게 인사하고 자리를 권한다");
        await Predict(nuri, talk, welcome, 1);
        var timer = Stopwatch.StartNew();
        await Show("prefetch", nuri, talk, welcome, Ask(nuri, talk, welcome, SpeechPriority.Player), timer);
        if (calls.Started.Length != 1) throw new Exception("The prediction was not reused.");

        Console.WriteLine("[상황 변경] 다미가 할 말을 준비하는 사이 빵이 모두 팔렸습니다.");
        var bread = new Conversation(dami.Id, "player");
        var baking = new SpeechScene(kitchen, "player", "민호", "방금 구운 빵이 화덕에서 나왔다", Intent: "민호에게 갓 구운 빵을 권한다");
        await Predict(dami, bread, baking, 2);
        var soldOut = baking with { Situation = "오늘 구운 빵이 모두 팔렸다", Intent = "민호에게 빵이 다 팔렸다고 알린다" };
        timer.Restart();
        var fresh = await Show("changed", dami, bread, soldOut, Ask(dami, bread, soldOut, SpeechPriority.Player), timer);
        // 두 상황의 문장이 우연히 같을 수 있으므로 글자 대신 어느 생성에서 나온 대사인지 확인한다.
        if (calls.Started.Length != 3 || calls.Started[2] != soldOut.Situation || fresh != calls.LastText)
            throw new Exception("The changed scene was not generated afresh.");

        Console.WriteLine("[우선순위] 소담의 잡담, 다미의 부탁, 민호의 질문이 차례로 들어옵니다.");
        var far = new SpeechScene(new("소담", "일찍 일어나는 손님", "존댓말"), dami.Id, "다미", "창가에서 비가 그치기를 기다린다",
            Intent: "다미에게 비가 언제 그칠지 묻는다");
        var near = new SpeechScene(kitchen, nuri.Id, "누리", "저녁에 쓸 채소를 다듬고 있다", Intent: "누리에게 채소 손질을 도와 달라고 부탁");
        var asked = welcome with { Situation = "오늘 저녁 메뉴는 따뜻한 국밥이다", Intent = null };
        const string question = "오늘 저녁 메뉴는 뭐예요?";
        Console.WriteLine($"민호  {question}");
        talk.Hear("player", question);
        var farChat = new Conversation(sodam.Id, dami.Id);
        var nearChat = new Conversation(dami.Id, nuri.Id);
        timer.Restart();
        var background = Ask(sodam, farChat, far, SpeechPriority.Background);
        var nearby = Ask(dami, nearChat, near, SpeechPriority.Nearby);
        var player = Ask(nuri, talk, asked, SpeechPriority.Player);
        await Show("player", nuri, talk, asked, player, timer);
        await Show("nearby", dami, nearChat, near, nearby, timer);
        await Show("background", sodam, farChat, far, background, timer);
        if (!calls.Started.Skip(3).SequenceEqual([asked.Situation, near.Situation, far.Situation]))
            throw new Exception("Queued speech ignored priority.");
        Console.WriteLine("SCHEDULE_PASS generated=6 shown=5 prefetch_reused=1 stale_shown=0 order=player,nearby,background");

        // 게임에서는 프레임마다 Pump를 한 번 부르고 다음 프레임으로 넘어간다. 이 콘솔 예제만 기다리는 루프를 쓴다.
        async Task Frames(Func<bool> done)
        {
            var limit = Stopwatch.StartNew();
            for (scheduler.Pump(); !done(); scheduler.Pump())
            {
                if (limit.Elapsed > TimeSpan.FromSeconds(90)) throw new TimeoutException("Scheduled speech did not finish.");
                await Task.Delay(16);
            }
        }

        async Task Predict(NpcAgent npc, Conversation chat, SpeechScene scene, int call)
        {
            if (!scheduler.Prefetch(npc, chat, scene)) throw new Exception("Prediction was not queued.");
            await Frames(() => calls.Finished == call);
            if (chat.Lines.Count != 0) throw new Exception("A prediction was recorded as speech.");
        }

        SpeechTurn Ask(NpcAgent npc, Conversation chat, SpeechScene scene, SpeechPriority priority) =>
            scheduler.Request(npc, chat, scene, priority) ?? throw new Exception("Speech was not queued.");

        async Task<string> Show(string stage, NpcAgent npc, Conversation chat, SpeechScene scene, SpeechTurn turn, Stopwatch watch)
        {
            await Frames(() => turn.Ready.IsCompleted);
            bool shown = npc.TryPresentSpeech(turn, chat, scene, out var line);
            if (verify) Console.WriteLine($"SPEECH stage={stage} source={turn.Source} shown={shown} ms={watch.ElapsedMilliseconds}");
            if (!shown) throw new Exception($"Speech was not shown: {stage} {turn.Source}");
            Console.WriteLine($"{scene.Speaker.Name}  {line!.Text}");
            return line.Text;
        }
    }

    // 예제의 주장을 확인하려고 실제 모델 호출만 센다. 게임에는 필요 없다.
    private sealed class CallLog(IDialogueModel model) : IDialogueModel
    {
        private readonly object _sync = new();
        private readonly List<string> _started = new();
        private int _finished;
        private string? _lastText;
        public string[] Started { get { lock (_sync) return _started.ToArray(); } }
        public int Finished { get { lock (_sync) return _finished; } }
        public string? LastText { get { lock (_sync) return _lastText; } }

        public async Task<string?> GenerateAsync(DialoguePrompt prompt, CancellationToken cancellationToken)
        {
            lock (_sync) _started.Add(prompt.Scene);
            string? text = null;
            try { return text = await model.GenerateAsync(prompt, cancellationToken).ConfigureAwait(false); }
            finally
            {
                lock (_sync) (_finished, _lastText) = (_finished + 1, text);
            }
        }
    }
}
