internal static class Program
{
    public static void Main(string[] args)
    {
        if (args is ["--verify"]) { Verify(); return; }
        if (args.Length != 0) throw new ArgumentException("Use --verify or run without arguments to play.");

        using var archive = new Archive();
        Console.WriteLine("파도 기록관  ·  비가 새는 날, 오래된 책과 동료의 신뢰를 지켜 주세요.");
        for (int day = 1; ; day++)
        {
            bool leak = day % 3 == 1;
            Console.WriteLine($"\n{day}일째  {(leak ? "빗물이 떨어집니다." : "햇볕이 듭니다.")}");
            Console.WriteLine("그대로 두려면 Enter, 서가 사용 1, 보라에게 견학 안내 부탁 2, 분류 착오 신고 3, 제본 실패 4, 종료 q");
            var input = Console.ReadLine()?.Trim();
            if (input is null or "q") return;
            var shift = archive.Step(new(leak, input == "1", input == "2" ? "보라" : null,
                input == "3" ? "보라" : null, input == "4"));
            Console.WriteLine($"{(leak ? "누수 발생" : "맑은 날")} · 사서의 선택은 ‘{shift.Action}’입니다.");
            if (shift.Refused != null) Console.WriteLine($"{shift.Refused} 님은 견학 중이라 다른 동료에게 부탁했습니다.");
            if (shift.Reason != null) Console.WriteLine(shift.Reason);
            string outcome = shift.Result switch
            {
                Npc.Autonomy.DeedEffect.Broken => "제본 실패",
                Npc.Autonomy.DeedEffect.Repaired => "지난 실패 만회",
                _ => "제본 완료"
            };
            Console.WriteLine($"{shift.Worker} 님 · {outcome} · 사서의 신뢰 {shift.Trust} · 보존한 책 {shift.Volumes}권");
        }
    }

    public static void Verify()
    {
        static void Require(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException(message);
        }

        static Shift First(Day input)
        {
            using var game = new Archive();
            return game.Step(input);
        }
        var calm = First(new());
        var spill = First(new(Leak: true));
        var cart = First(new(Leak: true, ShelfInUse: true));
        var no = First(new(OnTour: calm.Worker));
        var error = First(new(Misfiled: calm.Worker));
        Require(calm.Action == "대출 접수" && spill.Action == "서가로 대피" && cart.Action == "방수 수레로 대피", "No intervention");
        Require(no.Refused == calm.Worker && no.Worker != calm.Worker && no.Reason == null, "Refusal repeated");
        Require(error.Reason != null && error.Worker != calm.Worker && calm.Reason == null, "Unsupported explanation");
        using (var reports = new Archive())
        {
            reports.Step(new(Misfiled: calm.Worker));
            reports.Step(new(Misfiled: calm.Worker, OnTour: calm.Worker));
            Require(reports.OpenReports == 1, "Duplicate report or premature resolution");
            for (int i = 0; i < 7 && reports.OpenReports > 0; i++)
                reports.Step(new(), reloadDuringWork: true);
            Require(reports.OpenReports == 0, "Old report not closed by the returning worker");
        }

        using var direct = new Archive();
        using var resumed = new Archive();
        using var noRotation = new Archive(rotate: false);
        var shifts = new int[Archive.Team.Length];
        int maxWait = 0, controlWait = 0, missed = 0, repaired = 0, declined = 0, restored = 0;
        for (int day = 1; day <= 90; day++)
        {
            var weather = new Day(day % 3 == 1, day % 4 == 0, day % 5 == 0 ? Archive.Team[day % 3] : null,
                day % 17 == 0 ? Archive.Team[day % 3] : null, day % 13 == 1 && day < 80);
            var current = direct.Step(weather);
            Require(current == resumed.Step(weather, reloadDuringWork: true), $"Changed decision on day {day}");
            Require(direct.Capture() == resumed.Capture(), $"Save diverged on day {day}");
            if (current.Refused != null) declined++;
            Require(current.Worker != weather.OnTour, "Tour guide assigned twice");
            if (weather.BindingFailed) missed++; else restored++;
            if (current.Result == Npc.Autonomy.DeedEffect.Repaired) repaired++;
            Require((current.Result == Npc.Autonomy.DeedEffect.Broken) == weather.BindingFailed &&
                current.Volumes == restored && current.MemoryCount <= 64, "Incorrect outcome");
            shifts[Array.IndexOf(Archive.Team, current.Worker)]++;
            maxWait = Math.Max(maxWait, direct.LongestWait);
            noRotation.Step(weather);
            controlWait = Math.Max(controlWait, noRotation.LongestWait);
        }
        Require(missed > 0 && missed == repaired && declined > 0, "Missing social consequences");
        Require(shifts.All(n => n > 0) && maxWait < 7 && controlWait > maxWait, "Unfair rota");
        Require(resumed.OpenReports == 0 && resumed.ArchivedReports > 0, "Lost resolution after journal turnover");
        Console.WriteLine($"ARCHIVE_PASS days=90 saves=90 work={string.Join(',', shifts)} max_idle={maxWait} " +
            $"refused={declined} failed={missed} repaired={repaired} volumes={restored} control_idle={controlWait} " +
            $"closed_after_eviction={resumed.ArchivedReports}");
    }
}
