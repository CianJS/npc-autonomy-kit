using System.Text.Json;
using System.Text.Json.Serialization;
using Npc.Decision;
using Samples.Rpg;
using Samples.Cafe;
using Xunit;
using Xunit.Abstractions;

namespace Autonomy.Tests;

public class ScenarioTests(ITestOutputHelper output)
{
    private sealed record Expected(
        string? SelectedId, CommandResult Command, string Reason, string? RequestedEvidenceId);
    private sealed record Scenario(
        string Id, string Description, string Sample, NpcInput Input, Expected Expected);
    private sealed record Suite(string Version, Scenario[] Cases);

    private static Suite ReadSuite()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "NPC-판단-검증사례.json");
        return JsonSerializer.Deserialize<Suite>(File.ReadAllBytes(path), new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            RespectRequiredConstructorParameters = true,
            Converters = { new JsonStringEnumConverter<CommandResult>(allowIntegerValues: false) }
        }) ?? throw new InvalidDataException("Empty fixture");
    }

    private static readonly Suite Data = ReadSuite();

    // 0.1 배포본의 실제 출력과 후보별 상태, 점수, 사유, 사건 근거까지 대조한다.
    private static readonly Dictionary<string, JsonElement> Original = JsonSerializer
        .Deserialize<JsonElement[]>(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "cases.v01.json")))!
        .ToDictionary(row => row.GetProperty("id").GetString()!, row => row.GetProperty("actual"));

    public static IEnumerable<object[]> RpgIds =>
        Enumerable.Range(1, 11).Select(n => new object[] { $"R{n:00}" });

    [Theory]
    [MemberData(nameof(RpgIds))]
    public void Rpg(string id) => Verify(id, "Rpg", RpgRules.All);

    public static IEnumerable<object[]> CafeIds =>
        Enumerable.Range(1, 9).Select(n => new object[] { $"C{n:00}" });

    [Theory]
    [MemberData(nameof(CafeIds))]
    public void Cafe(string id) => Verify(id, "Cafe", CafeRules.All);

    [Fact]
    public void SuiteMatchesTheTwentyOriginalIds()
    {
        Assert.Equal("0.1", Data.Version);
        Assert.Equal(20, Original.Count);
        var ids = RpgIds.Concat(CafeIds).Select(x => (string)x[0]).Order(StringComparer.Ordinal);
        Assert.Equal(ids, Data.Cases.Select(c => c.Id).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void AlternatingActorsDoNotShareStateAcrossOneHundredCalls()
    {
        var decider = new Decider();
        var left = Data.Cases.Single(c => c.Id == "R04").Input with { NpcId = "first" };
        var right = Data.Cases.Single(c => c.Id == "R03").Input with { NpcId = "second" };
        for (int i = 0; i < 100; i++)
        {
            bool remembers = i % 2 == 0;
            var input = (remembers ? left : right) with { Revision = i / 2 };
            var result = decider.Decide(input, RpgRules.All);
            Assert.Equal(input.NpcId, result.NpcId);
            Assert.Equal(input.Revision, result.Revision);
            Assert.Equal(remembers ? "suggest" : "cross", result.SelectedId);
            Assert.Equal(remembers ? CommandResult.Refused : CommandResult.Accepted, result.Command);
            Assert.Equal(remembers ? "E1" : null, result.Trace.Single(t => t.Id == "cross").Evaluation.EvidenceId);
            Assert.Equal(30, input.Facts["trust"]);
        }
    }

    private void Verify(string id, string sample, IReadOnlyList<IActionRule> rules)
    {
        var scenario = Assert.Single(Data.Cases, c => c.Id == id);
        Assert.Equal(sample, scenario.Sample);
        var input = scenario.Input;
        var expected = scenario.Expected;
        var before = JsonSerializer.Serialize(input);
        var decider = new Decider();
        var normal = decider.Decide(input, rules);
        var reversed = decider.Decide(input, rules.Reverse().ToArray());

        var options = new JsonSerializerOptions { Converters = { new JsonStringEnumConverter() } };
        var recorded = JsonSerializer.Serialize(normal, options);
        Assert.Equal(recorded, JsonSerializer.Serialize(reversed, options));
        output.WriteLine($"{id} {recorded}");
        Assert.True(JsonElement.DeepEquals(Original[id], JsonSerializer.Deserialize<JsonElement>(recorded)),
            $"{id} differs from v0.1. Expected {Original[id]}, got {recorded}.");
        Assert.Equal(before, JsonSerializer.Serialize(input));
        Assert.Equal(input.NpcId, normal.NpcId);
        Assert.Equal(input.Revision, normal.Revision);
        Assert.Equal(expected.SelectedId, normal.SelectedId);
        Assert.Equal(expected.Command, normal.Command);
        Assert.Equal(expected.Reason, normal.Reason);
        var requested = normal.Trace.SingleOrDefault(t => t.Id == input.RequestedId);
        Assert.Equal(expected.RequestedEvidenceId, requested?.Evaluation.EvidenceId);

        Assert.Equal(rules.Select(r => r.Id).Order(StringComparer.Ordinal), normal.Trace.Select(t => t.Id));
        var selected = normal.Trace.SingleOrDefault(t => t.Id == normal.SelectedId);
        if (normal.SelectedId is not null)
            Assert.Equal(Eligibility.Allowed, selected?.Evaluation.Status);
        else
            Assert.DoesNotContain(normal.Trace, t => t.Evaluation.Status == Eligibility.Allowed);

        foreach (var (action, e) in normal.Trace)
        {
            if (e.Status == Eligibility.Allowed)
                Assert.Equal(action, e.Reason);
            else
                Assert.Equal(0, e.Score);
            if (e.EvidenceId is not null)
                Assert.Contains(input.Memories, m => m.EventId == e.EvidenceId);
        }
    }
}
