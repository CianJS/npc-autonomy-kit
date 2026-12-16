using System.Text.Json;
using System.Text.Json.Nodes;
using Npc.Decision;
using Npc.Execution;
using Samples.Cafe;
using Samples.Rpg;
using Samples.Shared;
using Xunit;

namespace Autonomy.Tests;

public class CheckpointTests
{
    [Fact]
    public void SavingASecondTimeDoesNotPersistTransientTokens()
    {
        var original = ExecutionTests.Proposal();
        var saved = original.Save();
        Assert.DoesNotContain(original.Runner.CurrentToken.ToString(), saved);
        Assert.DoesNotContain(original.Runner.Generation.ToString(), saved);
        var loaded = Companion.Load(saved);
        Assert.Equal(saved, loaded.Save());
        Assert.Equal(original.Actor.Save(), loaded.Actor.Save());
    }

    [Fact]
    public void ManualFactsAndMemoriesCanBeReevaluatedAfterReload()
    {
        var npc = new Companion("A");
        var input = npc.Observe(true, 30, 20, "cross", new Memory("E7", "left", "player"));
        var old = new Decider().Decide(input, RpgRules.All);
        var loaded = Companion.Load(npc.Save());
        var fresh = loaded.Reevaluate();
        Assert.Equal(old.Trace.ToArray(), fresh.Trace.ToArray());
        Assert.False(loaded.TryStart(old));
        Assert.True(loaded.TryStart(fresh));
        Assert.Equal("E7", loaded.Runner.State.Current!.EvidenceId);
    }

    [Fact]
    public void PendingShiftRestoresDutyFatigueCustomerAndRequester()
    {
        var employee = new Worker("A", 80);
        var old = employee.Plan(true, 70, "serve");
        var loaded = Worker.Load(employee.Save());
        Assert.Equal(new ShiftState(true, 80, 70, null), loaded.World);
        Assert.Equal("manager", loaded.Runner.State.Pending!.RequesterId);
        var fresh = loaded.Reevaluate();
        Assert.Equal(old.Trace.ToArray(), fresh.Trace.ToArray());
        Assert.True(loaded.TryStart(fresh));
        loaded.AdvanceTo(1);
        var resumed = Worker.Load(loaded.Save());
        Assert.Equal(1, resumed.Runner.State.Current!.Remaining);
        resumed.AdvanceTo(2);
        Assert.False(resumed.TryComplete(loaded.Runner.CurrentToken));
        Assert.True(resumed.TryComplete(resumed.Runner.CurrentToken));
    }

    [Theory]
    [InlineData("Version")]
    [InlineData("Game")]
    [InlineData("Actor")]
    [InlineData("Clock")]
    [InlineData("Policy")]
    [InlineData("Target")]
    public void RejectMismatchedIdentitySchemaClockAndRules(string field)
    {
        var json = JsonNode.Parse(ExecutionTests.Proposal().Save())!;
        var execution = json["Execution"]!;
        var current = execution["Current"]!;
        switch (field)
        {
            case "Version": json["Version"] = 42; break;
            case "Game": json["Game"] = "cafe"; break;
            case "Actor": execution["NpcId"] = "B"; break;
            case "Clock": execution["Tick"] = 2; break;
            case "Policy": current["Policy"]!["Cooldown"] = 80; break;
            case "Target": current["Order"]!["TargetId"] = "cliff"; break;
        }
        Assert.Throws<InvalidDataException>(() => Companion.Load(json.ToJsonString()));
    }

    [Theory]
    [InlineData("Remaining", -1)]
    [InlineData("Remaining", 99)]
    [InlineData("Retries", 1)]
    [InlineData("RetryIn", 1)]
    [InlineData("Phase", (int)ActionPhase.Running)]
    [InlineData("Phase", 400)]
    [InlineData("Command", (int)CommandResult.Accepted)]
    public void InvalidExecutionCannotSilentlyBypassConsent(string field, int value)
    {
        var json = JsonNode.Parse(ExecutionTests.Proposal().Save())!;
        json["Execution"]!["Current"]![field] = value;
        Assert.ThrowsAny<ArgumentException>(() => Companion.Load(json.ToJsonString()));
    }

    [Fact]
    public void RejectUnknownMissingAndDuplicateFields()
    {
        var saved = ExecutionTests.Proposal().Save();
        Assert.Throws<JsonException>(() => Companion.Load(saved.Insert(1, "\"Extra\":1,")));
        Assert.Throws<JsonException>(() => Companion.Load(saved.Insert(1, "\"Version\":1,")));
        var root = JsonNode.Parse(saved)!;
        root["Execution"]!.AsObject().Remove("Suspended");
        Assert.Throws<JsonException>(() => Companion.Load(root.ToJsonString()));
    }

    [Fact]
    public void RejectCooldownForAnAlreadyRunningAction()
    {
        var root = JsonNode.Parse(ExecutionTests.Proposal().Save())!;
        root["Execution"]!["Cooldowns"]!.AsArray().Add(JsonSerializer.SerializeToNode(new Cooldown("suggest", "bridge", 1)));
        Assert.ThrowsAny<ArgumentException>(() => Companion.Load(root.ToJsonString()));
    }

    [Fact]
    public void WrongSubjectCannotSupplyTrustOrEmotionEvidence()
    {
        var root = JsonNode.Parse(ExecutionTests.Proposal().Actor.Save())!;
        root["State"]!["Journal"]!["History"]![0]!["Event"]!["SubjectId"] = "another";
        Assert.ThrowsAny<ArgumentException>(() => Actor.Load(root.ToJsonString()));
    }

    [Fact]
    public void LegacyPairCanBeUpgradedButMissingResolutionIsNotInvented()
    {
        var first = RpgStory.Observe(new Actor("A"), new(1, 1, "left", "player", ["A"]));
        var healed = RpgStory.Observe(first, new(2, 2, "reconciled", "player", ["A"], 1));
        var legacy = JsonNode.Parse(healed.Save())!;
        var rows = legacy["State"]!["Journal"]!["History"]!.AsArray();
        foreach (var row in rows)
        {
            row!.AsObject().Remove("Resolution");
            row.AsObject().Remove("Resolves");
            foreach (var key in new[] { "TargetId", "ObserverId", "Perception", "LocationId", "SourceEventId" })
                row["Event"]!.AsObject().Remove(key);
        }
        legacy["State"]!["Emotions"]!["Active"]![0]!.AsObject().Remove("SourceEventId");
        var loaded = Actor.Load(legacy.ToJsonString());
        Assert.Empty(loaded.Recall("player", "left"));
        Assert.Equal(1, loaded.Journal.History[1].Resolves);
        rows.RemoveAt(1);
        Assert.Throws<InvalidDataException>(() => Actor.Load(legacy.ToJsonString()));
    }

    [Fact]
    public void MissingUnexpiredReconciliationCannotBeSilentlyTrusted()
    {
        var a = RpgStory.Observe(new Actor("A"), new(1, 1, "left", "player", ["A"]));
        var saved = RpgStory.Observe(a, new(2, 2, "reconciled", "player", ["A"], 1)).Save();
        var root = JsonNode.Parse(saved)!;
        root["State"]!["Journal"]!["History"]!.AsArray().RemoveAt(1);
        Assert.ThrowsAny<ArgumentException>(() => Actor.Load(root.ToJsonString()));
    }
}
