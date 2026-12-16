using Npc.Decision;
using Samples.Cafe;
using Samples.Rpg;
using Xunit;

namespace Autonomy.Tests;

public class ExtensionTests
{
    [Fact]
    public void AddingAnRpgActionDoesNotChangeEitherOriginalSet()
    {
        var brain = new Decider();
        var cafe = new Worker("staff", 80).Observe(true, 70, null);
        var rpg = new Companion("npc").Observe(false, 30, 20, null);
        var before = brain.Decide(cafe, CafeRules.All);
        var standard = brain.Decide(rpg, RpgRules.All);
        var extended = brain.Decide(rpg, [.. RpgRules.All, RpgRules.Scout]);
        var after = brain.Decide(cafe, CafeRules.All);

        Assert.Equal("follow", standard.SelectedId);
        Assert.Equal("scout", extended.SelectedId);
        Assert.Equal("check_detour", extended.Reason);
        Assert.Equal(5, extended.Trace.Count);
        Assert.Equal("serve", after.SelectedId);
        Assert.Equal(before.Trace.ToArray(), after.Trace.ToArray());
        Assert.DoesNotContain(CafeRules.All, r => r.Id == "scout");
        Assert.DoesNotContain(RpgRules.All, r => r.Id == "scout");
    }
}
