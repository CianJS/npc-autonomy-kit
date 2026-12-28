using System.Text.Json;
using Npc.Autonomy;
using Npc.Decision;
using Npc.Execution;
using Npc.Memory;

/// <summary>둘째 날 민호(플레이어)가 하는 일. 이것만 다르고 누리의 후보와 점수는 언제나 같다.</summary>
internal enum PlayerHelp { AfterHandoff, EnRoute, WordsOnly, None }

// 누리는 사흘 동안 매일 이불 널기를 부탁한다. 첫날 민호가 부탁을 지나치면 이튿날은 다미에게 가고, 민호가 “왜?”라고 묻는다.
// 누가 뽑힐지 정해 둔 곳은 없다. 이유는 누리의 기억에서, 질문의 대상은 누리가 실제로 하고 있는 일에서 읽는다.
internal static class PartnerScene
{
    private const string Player = "player";
    private const int Length = 10, Patience = 3;
    private static readonly Persona Nuri = new("누리", "부드러운 존댓말", new Trait("부지런하지만 낯을 가리는 여관 직원"),
        new Trait("부탁을 지나치면 오래 기억함", memories: new Dictionary<string, int> { ["passed-by"] = -50 }));

    private sealed record Plea(string To, int Until);

    // 이 게임이 저장해야 하는 전부. 여기 없는 것은 불러온 뒤 남지 않는다.
    private sealed record State
    {
        public int Tick { get; set; } = -1;
        public int Aired { get; set; }
        public long LastEvent { get; set; }
        public long PassedBy { get; set; }
        public int PassedOn { get; set; }
        public Plea? Plea { get; set; }
        public bool Blankets { get; set; }
        public bool Yard { get; set; }
        public bool Asked { get; set; }
        public bool Alone { get; set; }
        public bool HandedOver { get; set; }
        public bool Talked { get; set; }
        public bool Helped { get; set; }
    }

    private sealed record Save(State World, AgentSnapshot Nuri, AgentSnapshot Dami);

    // 화면에 남긴 기록. 판단에는 쓰지 않는다.
    private sealed class Diary
    {
        public readonly List<string>[] Chosen = [[], [], []], Delivered = [[], [], []], Done = [[], [], []];
        public readonly List<(string Listener, string Text)> Said = [];
        public static string Show(List<string>[] days) => string.Join(",", days.Select(d => string.Join(">", d)));
    }

    private sealed class Inn : INpcWorld
    {
        private readonly Diary _diary;
        private readonly PlayerHelp _help;
        private readonly bool _damiDrops;
        private readonly State _now;
        private readonly NpcDriver _nuri, _dami;

        public Inn(Diary diary, PlayerHelp help, bool damiDrops, Save? saved = null)
        {
            (_diary, _help, _damiDrops, _now) = (diary, help, damiDrops, saved?.World ?? new State());
            var board = new WorkBoard();
            NpcAgent Wake(string id, AgentSnapshot? mind) => mind == null ? new NpcAgent(id, board: board) : NpcAgent.Restore("inn", id, mind, board);
            var (nuri, dami) = (Wake("nuri", saved?.Nuri), Wake("dami", saved?.Dami));
            nuri.Persona = Nuri;   // 성격은 게임 데이터라 저장하지 않는다.
            (_nuri, _dami) = (new(nuri, this), new(dami, this));
        }

        public State World => _now;
        public int Trust => _nuri.Agent.Trust.Get(Player);
        public bool PromisedByPlayer => _nuri.Agent.Bonds.Any(b => b.PartnerId == Player);
        private int Day => _now.Tick / Length;
        private void Note(string text) => Console.WriteLine($"[{Day + 1}일째 {_now.Tick % Length}] {text}");

        public IReadOnlyList<Opportunity> Options(NpcAgent npc)
        {
            Opportunity Job(string id, string target, int score, int ticks, Func<NpcInput, bool> open) =>
                new(id, target, new("blankets", 0), i => open(i) ? Evaluation.Allow(score, "open") : Evaluation.Block("closed"), new ActionPolicy(ticks, Cooldown: 0));
            if (npc.Id == "dami") return [Job("air", "blankets", 40, 2, i => _now.Blankets && i.RequestedId == "air")];
            return
            [
                Job("ask-player", Player, 60, 2, _ => _now.Blankets && !_now.Asked) with { Partner = Player },
                Job("ask-dami", "dami", 50, 2, _ => _now.Blankets && !_now.Asked) with { Partner = "dami", Asks = new Errand(_dami.Agent, "air", "blankets") },
                Job("air", "blankets", 40, 2, _ => _now.Blankets && _now.Alone),
                Job("sweep", "yard", 20, 3, _ => _now.Yard) with { Goal = new("yard", 0) }
            ];
        }

        public IReadOnlyDictionary<string, int>? Facts(NpcAgent npc) => null;

        public bool Allows(NpcAgent npc, Activity job) => job.ActionId switch
        {
            "sweep" => _now.Yard, "air" => _now.Blankets && (npc.Id == "dami" || _now.Alone), _ => _now.Blankets && !_now.Asked
        };

        public int Apply(NpcAgent npc, Deed deed)
        {
            bool done = deed.Status == EndStatus.Completed;
            Note($"{npc.Id} {deed.ActionId}{(done ? "" : " 실패: " + deed.Reason)}");
            // 다미가 맡은 일의 결과는 지켰든 어겼든 누리도 안다.
            if (npc.Id == "dami" && deed.RequesterId == "nuri") _nuri.Agent.ObserveDeed(++_now.LastEvent, deed, 5);
            if (!done)
            {
                if (deed.ActionId == "air") _now.Alone = true;
                return 0;   // 실패한 부탁은 전해지지 않았고, 실패한 일은 끝나지 않았다.
            }
            switch (deed.ActionId)
            {
                case "sweep": _now.Yard = false; break;
                case "air": Air(npc.Id); break;
                case "ask-player":
                    (_now.Asked, _now.Plea) = (true, new Plea(Player, _now.Tick + Patience));
                    _diary.Delivered[Day].Add(Player);
                    break;
                case "ask-dami":
                    _now.Asked = true;
                    _now.HandedOver = _nuri.LastAnswer!.Status == HandoffStatus.Accepted;
                    _now.Alone = !_now.HandedOver;
                    _diary.Delivered[Day].Add("dami");
                    break;
            }
            return 0;
        }

        private void Air(string who)
        {
            (_now.Blankets, _now.Aired) = (false, _now.Aired + 1);
            _diary.Done[Day].Add(who);
        }

        // 일을 실제로 끝낸 뒤에만 부른다.
        private void Thank(long? resolves) =>
            _nuri.Agent.Observe(new Experience(++_now.LastEvent, _now.Tick, Player, "helped", 60, TargetId: "nuri"), 10, resolves: resolves);

        public async Task Next(DialogueService service)
        {
            _now.Tick++;
            _nuri.Agent.AdvanceTo(_now.Tick);
            _dami.Agent.AdvanceTo(_now.Tick);
            if (_now.Tick % Length == 0) (_now.Blankets, _now.Yard, _now.Asked, _now.Alone, _now.HandedOver) = (true, true, false, false, false);

            if (_now.Plea is { To: Player } plea)
            {
                if (Day > 0)
                {
                    _now.Plea = null;
                    Air(Player);
                    Note("민호가 이불을 널었다");
                    Thank(null);
                }
                else if (_now.Tick >= plea.Until)
                {
                    // 아무도 맡지 않았으므로 약속을 어긴 것이 아니다. 누리가 겪은 일로만 남긴다.
                    (_now.Plea, _now.Alone, _now.PassedBy, _now.PassedOn) = (null, true, ++_now.LastEvent, Day);
                    _nuri.Agent.Observe(new Experience(_now.PassedBy, _now.Tick, Player, "passed-by", 80, TargetId: "nuri"));
                    Note("민호가 부탁을 지나쳤다");
                }
            }
            // 민호는 누리가 자기가 아닌 누군가에게 가는 것을 보고 말을 건다.
            if (!_now.Talked && _nuri.Agent.Execution.Current is { } going && Options(_nuri.Agent).First(o => o.Id == going.ActionId).Partner is { } partner && partner != Player)
            {
                _now.Talked = true;
                Note($"누리가 {partner}에게 가고 있다");
                await Talk(service, going.ActionId);
                if (_help == PlayerHelp.WordsOnly) Console.WriteLine("민호  미안해요. 다음엔 꼭 도울게요.");
                if (_help == PlayerHelp.EnRoute) Sweep();
            }
            // 다미가 실제로 맡은 것을 본 다음 남은 일을 돕는다. 누리가 이미 쓸기 시작했다면 그 일은 거둬진다.
            if (_help == PlayerHelp.AfterHandoff && _now.HandedOver && !_now.Helped) Sweep();

            if (_nuri.Step(_now.Tick) is { Step: PursuitStep.Started or PursuitStep.Interrupted } &&
                _nuri.Agent.Execution.Current is { ActionId: "ask-player" or "ask-dami" } chosen) _diary.Chosen[Day].Add(chosen.TargetId!);
            if (_damiDrops && _dami.Agent.Execution.Current is { ActionId: "air", Remaining: 0 }) _dami.TryFail(_dami.Agent.CurrentToken, "젖음");
            _dami.Step(_now.Tick);
        }

        private void Sweep()
        {
            if (!_now.Yard) throw new Exception("Nothing was left to help with.");
            (_now.Yard, _now.Helped) = (false, true);
            Note("민호가 누리 대신 마당을 쓸었다");
            Thank(_now.PassedBy);
        }

        private async Task Talk(DialogueService service, string chosen)
        {
            var chat = new Conversation("nuri", Player);
            await Why(service, chosen, Player, "민호", "왜?", chat);
            await Why(service, chosen, Player, "민호", "왜요?", chat);
            await Why(service, chosen, "cleo", "클레오", "왜?", new Conversation("nuri", "cleo"));   // 상관없는 손님에게는 말하지 않는다.
        }

        private async Task Why(DialogueService service, string chosen, string listener, string name, string text, Conversation chat)
        {
            var npc = _nuri.Agent;
            Console.WriteLine($"{name}  {text}");
            chat.Hear(listener, text);
            // 화면에 보이는 근거도 대사가 쓰는 것과 같은 상태에서 읽는다.
            Console.WriteLine($"[근거] 듣는 사람={listener} 하는 일={chosen} " +
                (npc.WhyNot(listener, chosen, Options(npc), valid: a => Allows(npc, a))?.ToString() ?? "이 사람 때문에 바뀐 선택이 아님"));
            // 후보는 요청할 때와 표시할 때 각각 새로 만든다.
            SpeechScene Scene() => new(Nuri.Profile, listener, name, "여관 마당에서 일하는 중이다")
            {
                WhileWorking = true,
                Facts = new SpeechFacts(Names) { Partner = new PartnerQuestion(chosen, Options(npc)) { Allows = a => Allows(npc, a) } }
            };
            if (npc.TryBeginSpeech(chat, Scene(), service) is not { } turn) return;
            await turn.Ready;
            // 모델이 없거나 틀린 말을 했으면 여기서 턴이 정리되고 아무 말도 남지 않는다.
            if (!npc.TryPresentSpeech(turn, chat, Scene(), out var line)) return;
            _diary.Said.Add((listener, line!.Text));
            Console.WriteLine($"누리  {line.Text}");
        }

        // 게임이 정하는 것은 이름과 공개 범위뿐이다. 바로 어제의 그 사건 하나가 이유일 때만 “어제”라고 부른다.
        private SpeechLabel? Names(SpeechSubject subject) => subject switch
        {
            { Kind: SpeechSubjectKind.Memory, Id: "passed-by", TargetId: Player } =>
                new(subject.EventId == _now.PassedBy && _now.PassedOn == Day - 1 ? "어제 부탁을 지나친 일" : "부탁을 지나친 일"),
            { Kind: SpeechSubjectKind.Partner, Id: "dami" } => new("다미"),
            _ => null
        };

        // 세계와 두 NPC를 한 파일로 저장하고 새 객체로 연다. 이 객체는 더 쓰지 않는다.
        public Inn SaveAndOpen()
        {
            var file = JsonSerializer.Serialize(new Save(_now, _nuri.Agent.Capture("inn"), _dami.Agent.Capture("inn")));
            var late = _nuri.Agent.CurrentToken;
            _nuri.Agent.Dispose();
            _dami.Agent.Dispose();
            var next = new Inn(_diary, _help, _damiDrops, JsonSerializer.Deserialize<Save>(file)!);
            if (_nuri.TryFinish(late) || next._nuri.TryFinish(late)) throw new Exception("A callback from before the load worked.");
            return next;
        }

        public void Close()
        {
            _nuri.Agent.Dispose();
            _dami.Agent.Dispose();
        }
    }

    /// <summary>
    /// 표시한 말의 수를 돌려준다. 모델이 없으면 0이고 행동은 같다. damiDrops는 맡은 다미가 실패하는 경우다.
    /// 평소에는 하루가 끝날 때 저장하고 새로 연다. everyTick이면 매 틱 그렇게 하며 결과는 같아야 한다.
    /// </summary>
    public static async Task<int> Run(DialogueService service, bool offline, PlayerHelp help = PlayerHelp.AfterHandoff, bool damiDrops = false, bool everyTick = false)
    {
        var diary = new Diary();
        var inn = new Inn(diary, help, damiDrops);
        for (int tick = 0; tick < 3 * Length; tick++)
        {
            await inn.Next(service);
            if (everyTick || (tick + 1) % Length == 0) inn = inn.SaveAndOpen();
        }
        var (world, trust, promised) = (inn.World, inn.Trust, inn.PromisedByPlayer);
        inn.Close();

        string chosen = Diary.Show(diary.Chosen), delivered = Diary.Show(diary.Delivered), done = Diary.Show(diary.Done);
        // 후보와 점수는 같다. 가는 길에 도움을 받으면 60+10점이 50점을 20점 앞서므로 이미 고른 다미 대신 민호에게 돌아선다.
        var expected = help switch
        {
            PlayerHelp.AfterHandoff => ("player,dami,player", "player,dami,player", damiDrops ? "nuri,nuri,player" : "nuri,dami,player"),
            PlayerHelp.EnRoute => ("player,dami>player,player", "player,player,player", "nuri,player,player"),
            _ => ("player,dami,dami", "player,dami,dami", "nuri,dami,dami")
        };
        bool helped = help is PlayerHelp.AfterHandoff or PlayerHelp.EnRoute;
        if ((chosen, delivered, done) != expected || world.Aired != 3 || world.Helped != helped || !world.Talked || promised)
            throw new Exception($"Wrong partner: chosen={chosen} delivered={delivered} done={done} aired={world.Aired} promised={promised}");
        if (diary.Said.Any(s => s.Listener != Player || !s.Text.Contains("어제 부탁을 지나친 일") || s.Text.Contains("약속")) || offline && diary.Said.Count != 0)
            throw new Exception("Someone was told something the memory does not support.");
        Console.WriteLine($"PARTNER_SCENE_PASS help={help} shown={diary.Said.Count} chosen={chosen} delivered={delivered} done={done} trust={trust} cleo_told=0 restored=fresh_host");
        return diary.Said.Count;
    }
}
