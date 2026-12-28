using Npc.Autonomy;
using Npc.Decision;
using Xunit;

namespace Tests;

/// <summary>도서관에서 높은 책장의 책을 꺼낸다. 어떤 물건을 밟고 올라갈지는 틀에 적지 않는다.</summary>
public sealed class AffordanceTests
{
    private static Dictionary<string, int> Has(params (string Name, int Value)[] values) => values.ToDictionary(v => v.Name, v => v.Value);

    private static Affordance[] Verbs() =>
    [
        new("reach", "{step} 밟고 {shelf} 책 꺼내기",
            new ObjectSlot("shelf", "stores") { Requires = [new("books")], Effects = [new("books", -1)] },
            new ObjectSlot("step", "bears") { Fits = [new("height", 40)], Requires = [new("steady")] })
            { Effects = [new("book", 1)] },
        new("steady", "{step} 고정하기", new ObjectSlot("step", "bears") { Requires = [new("steady", 0, 0)], Effects = [new("steady", 1, true)] })
    ];

    private static WorldObject Shelf(int n, int books = 1) => new("shelf:" + n, "책장 " + n, ["stores"], Has(("books", books)));
    private static readonly WorldObject Ladder = new("ladder", "사다리", ["bears"], Has(("height", 90), ("steady", 0)));
    private static readonly WorldObject Trunk = new("trunk", "여행 가방", ["bears", "opens"], Has(("height", 45), ("steady", 0)));
    private static readonly WorldObject[] Decoys =
    [
        new("globe", "지구본", ["spins"], Has(("height", 60), ("steady", 1))),               // 쓰임새가 다르다.
        new("cushion", "방석", ["bears"], Has(("height", 10), ("steady", 0))),              // 낮다.
        new("stool", "의자", ["bears"], Has(("steady", 1))),                                // 높이를 모른다.
        new("cabinet", "숨은 상자", ["bears"], Has(("height", 80), ("steady", 1))) { Available = false },
        new("desk", "남의 책상", ["bears"], Has(("height", 70), ("steady", 1))) { Owner = "reader" }
    ];

    private static AffordanceBinding Bind(params WorldObject[] objects) => new Affordances(Verbs()).Bind("clerk", objects);

    private static Dictionary<string, int> Facts(WorldObject[] objects)
    {
        var facts = new Dictionary<string, int> { ["book"] = 0, ["lent"] = 0 };
        Affordances.AddFacts(facts, objects);
        return facts;
    }

    // 게임이 직접 적은 마지막 단계. 책이 있어야 빌려준다.
    private static readonly PlanStep Lend = new([new("book")], [new("lent", 1), new("book", -1)]);
    private static readonly Goal Reader = new("reader", 0) { Aim = new([new("lent")]) };

    private static Plan Decide(NpcAgent npc, WorldObject[] objects, IEnumerable<StrategyPrimitive> primitives, Goal goal) =>
        npc.Decide([new("lend", "desk:front", goal, _ => Evaluation.Allow(1, "ok")) { Step = Lend },
            .. primitives.Select(p => new Opportunity(p.Id, p.TargetId, goal, _ => Evaluation.Allow(1, "ok")) { Step = p.Step })], Facts(objects));

    [Theory]
    [InlineData("ladder")]
    [InlineData("trunk")] // 틀을 바꾸지 않고 대신 쓴다.
    [InlineData(null)]
    public void OneTemplateFindsWhateverFitsAndJoinsTheGamesOwnSteps(string? present)
    {
        WorldObject[] objects = [.. Decoys, Shelf(1), .. new[] { Ladder, Trunk }.Where(o => o.Id == present)];
        var bound = Bind(objects);
        Assert.False(bound.Overflow);
        // 높이를 모르는 의자도 고정할 수는 있지만 밟고 올라갈 물건으로는 쓰지 않는다.
        string[] expected = present == null ? ["steady(cushion)", "steady(stool)"]
            : [$"reach(shelf:1,{present})", "steady(cushion)", "steady(stool)", $"steady({present})"];
        Assert.Equal(expected.Order(StringComparer.Ordinal), bound.Primitives.Select(p => p.Id));

        using var npc = new NpcAgent("clerk");
        var plan = Decide(npc, objects, bound.Primitives, Reader);
        if (present == null)
        {
            Assert.Equal(PlanImpasse.NoRoute, plan.Impasses["reader"]);
            return;
        }
        Assert.Equal([$"steady({present})", $"reach(shelf:1,{present})", "lend"], plan.Routes["reader"]);
        var reach = bound.Primitives[0];
        Assert.Equal(("reach", "shelf:1"), (reach.Verb, reach.TargetId));
        Assert.Equal(["shelf:1", present], reach.Objects);
        Assert.Equal((present == "trunk" ? "여행 가방" : "사다리") + " 밟고 책장 1 책 꺼내기", reach.Label);
    }

    [Fact]
    public void TheOrderOfTemplatesAndObjectsChangesNothing()
    {
        WorldObject[] objects = [.. Decoys, Shelf(2), Shelf(1), Trunk, Ladder];
        string Describe(AffordanceBinding bound) => string.Join("\n", bound.Primitives.Select(p => p.Label + ":" + p.Id + ":" +
            string.Join(",", p.Step.Requires) + ":" + string.Join(",", p.Step.Effects)));
        var expected = Describe(Bind(objects));
        Assert.Equal(8, expected.Split('\n').Length);
        for (int turn = 1; turn < objects.Length; turn++)
            Assert.Equal(expected, Describe(new Affordances([.. Verbs().Reverse()]).Bind("clerk", [.. objects[turn..], .. objects[..turn]])));
        Assert.Equal(expected, Describe(Bind([.. objects.Reverse()])));
    }

    [Fact]
    public void AnEffectOnOneObjectNeverPreparesAnother()
    {
        // 책장 1은 비었고 사다리는 이미 고정돼 있지만, 이 목표에는 가방이 고정되어야 한다.
        WorldObject[] objects = [Shelf(1, books: 0), Shelf(2), Trunk, Ladder with { Properties = Has(("height", 90), ("steady", 1)) }];
        var bound = Bind(objects);
        using var npc = new NpcAgent("clerk");
        Assert.Equal(["reach(shelf:2,ladder)", "lend"], Decide(npc, objects, bound.Primitives, Reader).Routes["reader"]);

        var tidy = new Goal("tidy", 0) { Aim = new([new(WorldObject.Fact("trunk", "steady"))]) };
        Assert.Equal(["steady(trunk)"], Decide(npc, objects, bound.Primitives, tidy).Routes["tidy"]);
        // 가방을 고정하는 행동이 없으면 고정된 사다리가 대신하지 않는다.
        Assert.Equal(PlanImpasse.NoRoute, Decide(npc, objects, bound.Primitives.Where(p => p.Id != "steady(trunk)"), tidy).Impasses["tidy"]);
    }

    [Fact]
    public void OneObjectServesSeveralVerbsButNeverTwoSlotsOfOneAction()
    {
        var verbs = new Affordances([.. Verbs(),
            new("stack", "{top}을 {base}에 쌓기", new ObjectSlot("top", "bears"), new ObjectSlot("base", "bears")) { Effects = [new("tower", 1)] },
            new("pack", "{box}에 책 담기", new ObjectSlot("box", "opens") { Effects = [new("full", 1, true)] })]); // full은 아직 몰라도 정해진 값이 된다.
        Assert.Equal(["pack(trunk)", "stack(ladder,trunk)", "stack(trunk,ladder)", "steady(ladder)", "steady(trunk)"],
            verbs.Bind("clerk", [Trunk, Ladder]).Primitives.Select(p => p.Id));
        Assert.DoesNotContain(verbs.Bind("clerk", [Trunk]).Primitives, p => p.Verb == "stack");
    }

    [Fact]
    public void OwnersAndTheGamesOwnCheckDecideWhatIsBound()
    {
        var asked = new List<string>();
        var bound = new Affordances(Verbs()).Bind("clerk", [.. Decoys, Shelf(1), Ladder, Trunk with { Owner = "clerk" }], (verb, objects) =>
        {
            asked.Add(verb + ":" + string.Join("+", objects.Select(o => o.Id)));
            return objects.All(o => o.Id != "ladder");
        });
        Assert.Equal(["reach(shelf:1,trunk)", "steady(cushion)", "steady(stool)", "steady(trunk)"], bound.Primitives.Select(p => p.Id));
        // 숨은 물건과 남의 물건은 게임에 묻기 전에 빠진다.
        Assert.Equal(["reach:shelf:1+ladder", "reach:shelf:1+trunk", "steady:cushion", "steady:ladder", "steady:stool", "steady:trunk"], asked);
        var facts = Facts(Decoys);
        Assert.DoesNotContain(facts.Keys, f => f.StartsWith("cabinet"));
        Assert.Equal(70, facts["desk#height"]);
    }

    [Theory]
    [InlineData("actions")]
    [InlineData("combinations")]
    [InlineData("facts")]
    [InlineData("objects")]
    public void PastALimitNothingIsOfferedRatherThanAnArbitraryPart(string limit)
    {
        WorldObject[] Many(int count) => [.. Enumerable.Range(0, count).Select(i => Trunk with { Id = "trunk:" + i, Label = "가방 " + i })];
        AffordanceBinding Try(int count) => limit switch
        {
            "actions" => Bind(Many(count)),
            "combinations" => new Affordances([Verbs()[0]]).Bind("clerk", [Shelf(1), .. Many(count)], (_, _) => false),
            "facts" => new Affordances([new("move", "{a} 옮기기", new ObjectSlot("a", "bears")
                { Requires = [new("steady"), new("height")], Effects = [new("moved", 1, true)] })]).Bind("clerk", Many(count)),
            _ => new Affordances([]).Bind("clerk", Many(count))
        };
        // 조합은 책장 하나와 가방 수를 합한 만큼 살펴본다. 물건 수의 한도가 먼저 걸리므로 조합은 책장을 늘려 넘긴다.
        int most = limit switch { "actions" => 16, "facts" => 8, "combinations" => 255, _ => 256 };
        Assert.False(Try(most).Overflow);
        var over = limit != "combinations" ? Try(most + 1)
            : new Affordances([Verbs()[0]]).Bind("clerk", [.. Enumerable.Range(0, 8).Select(i => Shelf(i)), .. Many(200)], (_, _) => false);
        Assert.True(over.Overflow);
        Assert.Empty(over.Primitives);
    }

    [Theory]
    [InlineData("listed twice")]
    [InlineData("listed twice, once hidden")]
    [InlineData("same label")]
    [InlineData("ambiguous id")]
    [InlineData("no label")]
    [InlineData("long label")]
    public void AmbiguousObjectsAreRefused(string how)
    {
        WorldObject[] objects = how switch
        {
            "listed twice" => [Trunk, Trunk with { Label = "다른 가방" }],
            "listed twice, once hidden" => [Trunk, Trunk with { Available = false }],
            "same label" => [Trunk, Ladder with { Label = Trunk.Label }],
            "ambiguous id" => [Trunk with { Id = "a#b" }],
            "no label" => [Trunk with { Label = " " }],
            _ => [Trunk with { Label = new string('가', StrategyProblem.MaxLabelLength) }]
        };
        Assert.Throws<ArgumentException>(() => Bind(objects));
    }

    [Theory]
    [InlineData("twice")]
    [InlineData("no slot")]
    [InlineData("four slots")]
    [InlineData("same role")]
    [InlineData("takes anything")]
    [InlineData("slot missing from the label")]
    [InlineData("unknown slot in the label")]
    [InlineData("no effect")]
    [InlineData("two effects on one property")]
    [InlineData("impossible range")]
    [InlineData("object fact written by hand")]
    [InlineData("too many conditions")]
    [InlineData("free")]
    public void AMalformedTemplateIsRefusedBeforeAnyObjectIsSeen(string how)
    {
        var good = Verbs()[1];
        ObjectSlot Slot(string role) => good.Slots[0] with { Role = role };
        Affordance[] verbs = how switch
        {
            "twice" => [good, good],
            "no slot" => [good with { Slots = [], Label = "쉬기", Effects = [new("calm", 1)] }],
            "four slots" => [new("x", "{a}{b}{c}{d}", Slot("a"), Slot("b"), Slot("c"), Slot("d"))],
            "same role" => [good with { Slots = [Slot("step"), Slot("step")] }],
            "takes anything" => [good with { Slots = [Slot("step") with { Can = [] }] }],
            "slot missing from the label" => [good with { Label = "고정하기" }],
            "unknown slot in the label" => [good with { Label = "{step}을 {wall}에 고정하기" }],
            "no effect" => [good with { Slots = [Slot("step") with { Effects = [] }] }],
            "two effects on one property" => [good with { Slots = [Slot("step") with { Effects = [new("steady", 1), new("steady", 2)] }] }],
            "impossible range" => [good with { Slots = [Slot("step") with { Fits = [new("height", 3, 1)] }] }],
            "object fact written by hand" => [good with { Requires = [new("trunk#steady")] }],
            "too many conditions" => [good with { Requires = [.. Enumerable.Range(0, 6).Select(i => new FactRange("f" + i))] }],
            _ => [good with { Cost = 0 }]
        };
        Assert.Throws<ArgumentException>(() => new Affordances(verbs));
    }

    [Fact]
    public void FactsAreAddedWholeOrNotAtAll()
    {
        WorldObject Wide(int count) => Trunk with { Properties = Enumerable.Range(0, count).ToDictionary(i => "p" + i, i => i) };
        var many = Enumerable.Range(0, Affordances.MaxObjects + 1).Select(i => Trunk with { Id = "trunk:" + i }).ToArray();
        var facts = new Dictionary<string, int> { ["trunk#steady"] = 7 };
        Assert.False(Affordances.AddFacts(facts, many));
        Assert.Throws<ArgumentException>(() => Affordances.AddFacts(facts, [Ladder, Trunk])); // 앞선 사다리도 남기지 않는다.
        Assert.Throws<ArgumentException>(() => Affordances.AddFacts(facts, [Wide(Affordances.MaxTraits + 1)]));
        Assert.Equal(["trunk#steady"], facts.Keys);

        Assert.True(Affordances.AddFacts(facts, [Wide(Affordances.MaxTraits)]));
        Assert.Equal(1 + Affordances.MaxTraits, facts.Count);
        Assert.True(Affordances.AddFacts(new Dictionary<string, int>(), many[1..]));
        Assert.Throws<ArgumentException>(() => Bind(Wide(Affordances.MaxTraits + 1)));
        Assert.Throws<ArgumentException>(() => Bind(Trunk with { Can = [.. Enumerable.Range(0, Affordances.MaxTraits + 1).Select(i => "c" + i)] }));
    }

    [Fact]
    public void TheGamesCheckCannotChangeWhatIsBoundNowOrLater()
    {
        var verbs = new Affordances(Verbs());
        var live = Has(("height", 45), ("steady", 0));
        string[] can = ["bears"];
        WorldObject[] objects = [Shelf(1), Trunk with { Can = can, Properties = live }];
        string Describe(AffordanceBinding bound) => string.Join("\n", bound.Primitives.Select(p => p.Id + p.Label +
            string.Join(",", p.Step.Requires) + string.Join(",", p.Step.Effects)));
        var expected = Describe(verbs.Bind("clerk", objects));
        var changed = verbs.Bind("clerk", objects, (verb, bound) =>
        {
            Assert.Contains(verb, new[] { "reach", "steady" });
            foreach (var thing in bound)
            {
                Assert.False(thing.Can is string[]);
                Assert.Throws<NotSupportedException>(() => ((IList<string>)thing.Can)[0] = "opens");
                Assert.Throws<NotSupportedException>(() => ((IDictionary<string, int>)thing.Properties!)["height"] = 1);
            }
            Assert.Throws<NotSupportedException>(() => ((IList<WorldObject>)bound)[0] = Ladder);
            // 게임이 가진 원본을 바꿔도 이미 시작한 묶기는 그대로다.
            live.Clear();
            can[0] = "opens";
            return true;
        });
        Assert.Equal(expected, Describe(changed));
        (live["height"], live["steady"], can[0]) = (45, 0, "bears");
        Assert.Equal(expected, Describe(verbs.Bind("another", objects)));
    }

    // 개수만 알려 준다. 내용을 읽으면 한도를 확인하기 전에 복사한 것이다.
    private sealed class Endless : IReadOnlyList<string>
    {
        public int Count => int.MaxValue;
        public string this[int index] => throw new InvalidOperationException("Read before the limit was checked.");
        public IEnumerator<string> GetEnumerator() => throw new InvalidOperationException("Read before the limit was checked.");
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    [Theory]
    [InlineData("untouched", true)]
    [InlineData("two plain actions with one label", true)]
    [InlineData("endless objects", false)]
    [InlineData("endless objects without a verb", false)]
    [InlineData("objects without a verb", false)]
    [InlineData("verb without objects", false)]
    [InlineData("four objects", false)]
    [InlineData("same object twice", false)]
    [InlineData("invalid object", false)]
    [InlineData("invalid verb", false)]
    [InlineData("another target", false)]
    [InlineData("another object", false)]
    [InlineData("another verb", false)]
    [InlineData("another id", false)]
    [InlineData("label of a plain action", false)]
    public async Task ABoundActionKeepsItsIdentityOnTheWayToTheModel(string how, bool accepted)
    {
        WorldObject[] objects = [Shelf(1), Trunk];
        var reach = Bind(objects).Primitives[0];
        Assert.Equal("reach(shelf:1,trunk)", reach.Id);
        StrategyPrimitive Of(params string[] ids) => reach with { Id = $"reach({string.Join(",", ids)})", TargetId = ids[0], Objects = ids };
        var lend = new StrategyPrimitive("lend", "desk:front", "책 빌려주기", Lend);
        StrategyPrimitive[] offer = how switch
        {
            "untouched" => [reach, lend],
            "two plain actions with one label" => [reach, lend, lend with { TargetId = "desk:back" }],
            "endless objects" => [reach with { Objects = new Endless() }],
            "endless objects without a verb" => [lend with { Objects = new Endless() }],
            "objects without a verb" => [reach with { Verb = null }],
            "verb without objects" => [lend with { Verb = "lend" }],
            "four objects" => [Of("a", "b", "c", "d")],
            "same object twice" => [Of("a", "a")],
            "invalid object" => [Of("a", "b#c")],
            "invalid verb" => [reach with { Verb = "re,ach", Id = "re,ach(shelf:1,trunk)" }],
            "another target" => [reach with { TargetId = "trunk" }],
            "another object" => [reach with { Objects = ["shelf:1", "ladder"] }],
            "another verb" => [reach with { Verb = "steady" }],
            "another id" => [reach with { Id = "reach" }],
            _ => [reach, lend with { Label = reach.Label }]
        };
        using var npc = new NpcAgent("clerk");
        using var advisor = new StrategyAdvisor(new Searcher());
        var plan = Decide(npc, objects, [], Reader);
        StrategyRequest? Ask() => advisor.TryRequest(npc, plan, "reader", offer, f => f);
        if (accepted) await Ask()!.Ready.WaitAsync(TimeSpan.FromSeconds(8));
        else
        {
            Assert.Throws<ArgumentException>(() => Ask());
            Assert.False(advisor.IsBusy);
        }
    }

    // 처음 보는 자료만으로 순서를 찾는 대역. 물건이나 행동의 ID를 모른다.
    private sealed class Searcher : IStrategyModel
    {
        public Task<IReadOnlyList<int>?> ProposeAsync(StrategyProblem problem, CancellationToken token)
        {
            bool Holds(IEnumerable<FactRange> ranges, Dictionary<string, int> facts) =>
                ranges.All(r => facts.TryGetValue(r.Fact, out int value) && value >= r.Min && value <= r.Max);
            var open = new Queue<(Dictionary<string, int> Facts, int[] Order)>([(new(problem.Facts), [])]);
            while (open.TryDequeue(out var at))
            {
                if (Holds(problem.Aim.Done, at.Facts)) return Task.FromResult<IReadOnlyList<int>?>(at.Order);
                if (at.Order.Length == 4) continue;
                for (int i = 0; i < problem.Primitives.Count; i++)
                {
                    if (!Holds(problem.Primitives[i].Step.Requires, at.Facts)) continue;
                    var after = new Dictionary<string, int>(at.Facts);
                    foreach (var e in problem.Primitives[i].Step.Effects)
                        if (e.Set) after[e.Fact] = e.Value;
                        else if (after.ContainsKey(e.Fact)) after[e.Fact] += e.Value;
                    open.Enqueue((after, [.. at.Order, i]));
                }
            }
            return Task.FromResult<IReadOnlyList<int>?>([]);
        }
    }

    [Fact]
    public async Task ABlockedGoalIsAskedWithTheObjectsOfThatMoment()
    {
        using var npc = new NpcAgent("clerk");
        using var advisor = new StrategyAdvisor(new Searcher(), cooldownMilliseconds: 0, restMilliseconds: 0);
        async Task<StrategyRequest> Ask(params WorldObject[] objects)
        {
            var plan = Decide(npc, objects, [], Reader);
            Assert.Equal(PlanImpasse.NoRoute, plan.Impasses["reader"]);
            var bound = Bind(objects);
            string Name(string fact) => fact switch
                { "books" => "남은 책", "height" => "높이", "steady" => "고정됨", "book" => "손에 든 책", "lent" => "빌려준 책", _ => throw new InvalidOperationException(fact) };
            var request = advisor.TryRequest(npc, plan, "reader", [.. bound.Primitives, new("lend", "desk:front", "책 빌려주기", Lend)], f => bound.LabelOf(f, Name))!;
            await request.Ready.WaitAsync(TimeSpan.FromSeconds(8));
            while (advisor.IsBusy) await Task.Delay(5);
            return request;
        }
        var usual = await Ask([.. Decoys, Shelf(1), Ladder]);
        Assert.Equal(["steady", "reach", null], usual.Steps.Select(s => s.Verb));
        Assert.Equal(["shelf:1", "ladder"], usual.Steps[1].Objects);
        Assert.Equal("사다리 높이", usual.Problem.FactLabels["ladder#height"]);

        var changed = await Ask([.. Decoys, Shelf(1), Trunk]);
        Assert.Equal(["shelf:1", "trunk"], changed.Steps[1].Objects);
        var words = changed.Problem.Primitives.Select(p => p.Label).Concat(changed.Problem.FactLabels.Values).ToArray();
        Assert.Contains(words, w => w.Contains("여행 가방"));
        foreach (var absent in new[] { "사다리", "숨은 상자", "남의 책상" }) Assert.DoesNotContain(words, w => w.Contains(absent));

        Assert.Equal(StrategyOutcome.NoIdea, (await Ask([.. Decoys, Shelf(1)])).Outcome);
    }
}
