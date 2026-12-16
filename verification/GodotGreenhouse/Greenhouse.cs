using System;
using System.Collections.Generic;
using Godot;
using Npc.Decision;

// 세 번째 게임의 자동 실행 검증 장면. 기존 DLL과 Godot의 노드만 사용한다.
public partial class Greenhouse : Node
{
    private readonly Decider _decider = new();
    private readonly IActionRule[] _rules =
    [
        new ActionRule("water", input => input.Facts["soil"] == 0
            ? Evaluation.Block("plant_gone")
            : input.Facts["wet"] == 1
                ? Evaluation.Refuse("already_wet")
                : Evaluation.Allow(80, "dry")),
        new ActionRule("inspect", _ => Evaluation.Allow(10, "check_room"))
    ];
    private long _revision;
    private int _waterCount;

    public override void _Ready()
    {
        try
        {
            var soil = GetNode("Soil");
            soil.SetMeta("wet", false);
            var first = Decide(null);
            Check(first.SelectedId == "water" && first.Command == CommandResult.None, "autonomous");
            Check(TryApply(first) && soil.GetMeta("wet").AsBool(), "applied");
            Check(!TryApply(first), "duplicate");
            var wet = Decide("water");
            Check(wet.Command == CommandResult.Refused && wet.SelectedId == "inspect"
                && wet.Reason == "already_wet", "refusal");

            soil.SetMeta("wet", false);
            var pending = Decide("water");
            Check(pending.Command == CommandResult.Accepted, "accepted");
            RemoveChild(soil);
            soil.Free();
            Check(!TryApply(pending), "target disappeared");
            var gone = Decide("water");
            Check(gone.Command == CommandResult.Unavailable && gone.Reason == "plant_gone"
                && gone.SelectedId == "inspect" && _waterCount == 1, "unavailable");
            GD.Print("GODOT_PORT_PASS  water_count=1");
            GetTree().Quit();
        }
        catch (Exception ex)
        {
            GD.PushError(ex.ToString());
            GetTree().Quit(1);
        }
    }

    private Decision Decide(string? request)
    {
        var soil = GetNodeOrNull("Soil");
        var facts = new Dictionary<string, int>
        {
            ["soil"] = soil == null ? 0 : 1,
            ["wet"] = soil != null && soil.GetMeta("wet").AsBool() ? 1 : 0
        };
        return _decider.Decide(new NpcInput("gardener", ++_revision, request, facts, []), _rules);
    }

    private bool TryApply(Decision result)
    {
        var soil = GetNodeOrNull("Soil");
        if (result.NpcId != "gardener" || result.Revision != _revision || result.SelectedId != "water"
            || soil == null || soil.GetMeta("wet").AsBool())
            return false;

        soil.SetMeta("wet", true);
        ++_revision;
        ++_waterCount;
        return true;
    }

    private static void Check(bool ok, string step)
    {
        if (!ok) throw new InvalidOperationException(step);
        GD.Print($"PASS  {step}");
    }
}
