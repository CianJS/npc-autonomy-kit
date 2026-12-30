using System.Text.Json;
using Npc.Autonomy;
using Npc.Decision;
using Npc.Execution;

// 바닷가 기록관. 게임은 물건, 근무 조건, 누가 어떤 사건을 봤는지와 실제 결과만 제공한다.
internal sealed record Day(bool Leak = false, bool ShelfInUse = false, string? OnTour = null,
    string? Misfiled = null, bool BindingFailed = false);

internal sealed record Shift(int Day, string Action, string Worker, string? Refused, string? Reason,
    DeedEffect Result, int Trust, int Volumes, int MemoryCount);

internal sealed class Archive : IDisposable
{
    internal static readonly string[] Team = ["보라", "여울", "하람"];
    private const string Collection = "breakwater";
    private const string Desk = "drying-table";
    private static readonly ActionPolicy Instant = new(Cooldown: 0);
    private static readonly Persona Curator = new("솔", "존댓말",
        new Trait("자료의 순서를 중시하는 사서", memories: new Dictionary<string, int> { ["misfiled"] = -30 }));
    private WorkBoard _board = new();
    private NpcAgent _sol;
    private NpcAgent[] _team;
    private readonly int _rotation;
    private int _day, _volumes;
    private int[] _waiting = new int[Team.Length];

    public Archive(bool rotate = true)
    {
        _rotation = rotate ? 18 : 0;
        _sol = new NpcAgent("솔", board: _board) { Persona = Curator };
        _team = Team.Select(id => new NpcAgent(id, board: _board)).ToArray();
    }

    public int LongestWait => _waiting.Max();
    public int OpenReports => _sol.Recollections.Values.Count(report => report.ResolvedBy == null);
    public int ArchivedReports => _sol.Recollections.Values.Count(report => report.ResolvedBy != null &&
        !_sol.Journal.History.Any(row => row.Event.Id == report.Latest.Id));

    private string Protect(Day input)
    {
        using var shelf = input.ShelfInUse ? _board.TryReserve("shelf", "player") : null;
        long id = _sol.Journal.LastId + 1;
        if (input.Leak)
            _sol.Observe(new(id, _day, "roof", "drip", 80, TargetId: _sol.Id));
        var protect = new Goal("protect", 0);
        var hazard = new Incident(id, Within: 1);
        Opportunity[] options = [
            new("대출 접수", "counter", new("lend", 0), _ => Evaluation.Allow(40, "open"), Instant),
            new("서가로 대피", "shelf", protect, _ => Evaluation.Allow(10, "dry"), Instant) { Incident = hazard },
            new("방수 수레로 대피", "cart", protect, _ => Evaluation.Allow(5, "covered"), Instant) { Incident = hazard }
        ];
        var plan = _sol.Decide(options);
        var chosen = plan.Selected ?? throw new InvalidOperationException("No front desk action");
        if (!_sol.TryStart(plan, _ => true) || !_sol.TryComplete(_sol.CurrentToken, _ => true))
            throw new InvalidOperationException("Front desk action failed");
        return chosen.Id;
    }

    public Shift Step(Day input, bool reloadDuringWork = false)
    {
        _day++;
        _sol.AdvanceTo(_day);
        foreach (var member in _team) member.AdvanceTo(_day);
        var action = Protect(input);
        if (input.Misfiled is { } who)
        {
            // 같은 미해결 신고는 하나로 관리한다. 확인할 때까지 담당자별 한 자리만 보존한다.
            var key = "index:" + who;
            if (!_sol.Recollections.TryGetValue(key, out var report) || report.ResolvedBy != null)
                _sol.Remember(key, new(_sol.Journal.LastId + 1, _day, who, "misfiled", 90,
                    Pinned: true, TargetId: _sol.Id));
        }

        var goal = new Goal("preserve", 0);
        var candidates = new List<Opportunity>();
        for (int i = 0; i < Team.Length; i++)
        {
            string name = Team[i];
            // 이 게임의 근무 배정 기준이다. 숙련도 외에 쉬었던 기간도 반영한다.
            int priority = 80 - i * 4 + Math.Min(_waiting[i], 10) * _rotation;
            candidates.Add(new("ask-" + name, name, goal, _ => Evaluation.Allow(priority, "available"), Instant)
                { Partner = name });
        }

        string? refused = null, reason = null;
        int index;
        while (true)
        {
            var plan = _sol.Decide(candidates);
            var ask = plan.Selected ?? throw new InvalidOperationException("No restorer");
            index = Array.IndexOf(Team, ask.Partner);
            foreach (var name in Team)
                if (_sol.WhyNot(name, ask.Id, candidates) is { Kind: "misfiled" } why)
                    reason = $"{why.PassedOver}의 분류 착오가 선택에 영향을 줬어요.";
            if (!_sol.TryStart(plan, _ => true)) throw new InvalidOperationException("Request failed");
            var worker = _team[index];
            var bind = new Opportunity("rebind", Desk, goal, _ =>
                input.OnTour == worker.Id ? Evaluation.Refuse("guiding") : Evaluation.Allow(50, "free"), Instant);
            var reply = _sol.Ask(_sol.CurrentToken, ask.Id, worker, [bind], bind.Id, Desk, _ => true);
            if (reply.Status == HandoffStatus.Accepted) break;
            if (reply.Status != HandoffStatus.Refused || refused != null) throw new InvalidOperationException("Unexpected handoff");
            refused = worker.Id;
            reason = null;
            candidates.Remove(ask);
        }

        // 복원 도중에도 중복 예약·이전 실행 토큰을 허용하지 않는다.
        if (reloadDuringWork) Reload(index);
        var assigned = _team[index];
        if (_board.OwnerOf(Desk) != assigned.Id) throw new InvalidOperationException("Lost table");
        var token = assigned.CurrentToken;
        if (!(input.BindingFailed ? assigned.TryFail(token, "loose") : assigned.TryComplete(token, _ => true)) ||
            _board.OwnerOf(Desk) != null || assigned.TryComplete(token, _ => true))
            throw new InvalidOperationException("Incorrect completion");
        var proof = assigned.LastDeed ?? throw new InvalidOperationException("Missing completion");
        var effect = _sol.ObserveDeed(_sol.Journal.LastId + 1, proof, 8);
        if (_sol.ObserveDeed(_sol.Journal.LastId + 1, proof, 8) != DeedEffect.None)
            throw new InvalidOperationException("Duplicate evidence");
        if (!input.BindingFailed)
        {
            _volumes++;
            if (_sol.Recollections.TryGetValue("index:" + assigned.Id, out var memory) && memory.ResolvedBy == null)
                _sol.Observe(new(_sol.Journal.LastId + 1, _day, assigned.Id, "checked", 35, TargetId: _sol.Id),
                    resolves: memory.Latest.Id);
        }
        for (int i = 0; i < Team.Length; i++) _waiting[i] = i == index ? 0 : _waiting[i] + 1;
        if (_team.Any(n => n.Trust.Get(assigned.Id) != 50 || n.Bonds.Count != 0 || n.Recollections.Count != 0))
            throw new InvalidOperationException("Private observations spread");
        return new(_day, action, assigned.Id, refused, reason, effect, _sol.Trust.Get(assigned.Id),
            _volumes, _sol.Journal.History.Count);
    }

    private sealed record Save(int Day, int Volumes, int[] Waiting, AgentSnapshot Sol, AgentSnapshot[] Team);

    public string Capture() => JsonSerializer.Serialize(new Save(_day, _volumes, _waiting,
        _sol.Capture(Collection), _team.Select(n => n.Capture(Collection)).ToArray()));

    private void Reload(int index)
    {
        var old = _team[index].CurrentToken;
        var snapshot = JsonSerializer.Deserialize<Save>(Capture())!;
        ReleaseAgents();
        _board = new WorkBoard();
        (_day, _volumes, _waiting) = (snapshot.Day, snapshot.Volumes, snapshot.Waiting);
        _sol = NpcAgent.Restore(Collection, "솔", snapshot.Sol, _board);
        _sol.Persona = Curator;
        _team = Team.Select((name, i) => NpcAgent.Restore(Collection, name, snapshot.Team[i], _board)).ToArray();
        if (_team[index].TryComplete(old, _ => true)) throw new InvalidOperationException("Stale token");
    }

    public void Dispose() => ReleaseAgents();

    private void ReleaseAgents()
    {
        _sol.Dispose();
        foreach (var member in _team) member.Dispose();
    }
}
