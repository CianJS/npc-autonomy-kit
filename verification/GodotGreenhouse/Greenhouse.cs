using System;
using System.Collections.Generic;
using Godot;
using Npc.Decision;
using Npc.Execution;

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
    private ActionRunner _runner = new("gardener");
    private int _waterCount;

#if LOCAL_DIALOGUE
    public override async void _Ready()
#else
    public override void _Ready()
#endif
    {
        try
        {
#if PORTABLE_KIT
            GD.Print("PORTABLE_ENGINE_PASS " + EngineProbe.Run());
#endif
#if LOCAL_DIALOGUE
            var args = OS.GetCmdlineUserArgs();
            GD.Print(await EngineDialogueProbe.Run(int.Parse(args[0]), Array.IndexOf(args, "conversation") >= 0));
#endif
            var soil = GetNode("Soil");
            soil.SetMeta("wet", false);
            var stale = Decide("water");
            _runner = new ActionRunner(_runner.State);
            Check(!TryApply(stale), "old scene rejected");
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
            Check(_runner.TryStart(pending, new(Duration: 1), CanWater), "started");
            var oldToken = _runner.CurrentToken;
            _runner = new ActionRunner(_runner.State);
            Check(!_runner.TryComplete(_runner.CurrentToken, CanWater), "remaining time");
            _runner.AdvanceTo(1);
            Check(!_runner.TryComplete(oldToken, CanWater), "old completion rejected");
            RemoveChild(soil);
            soil.Free();
            Check(!_runner.TryComplete(_runner.CurrentToken, CanWater)
                && _runner.State.Last?.Reason == "target_unavailable", "target disappeared");
            _runner.AdvanceTo(2);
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
        return _decider.Decide(new NpcInput("gardener", _runner.Observe(request, "Soil"), request, facts, []),
            _runner.Filter(_rules, "Soil"));
    }

    private bool CanWater(Activity job)
    {
        var soil = GetNodeOrNull("Soil");
        return job.ActionId == "water" && job.Order.TargetId == "Soil"
            && soil != null && !soil.GetMeta("wet").AsBool();
    }

    private bool TryApply(Decision result)
    {
        if (!_runner.TryStart(result, new(Cooldown: 0), CanWater)
            || !_runner.TryComplete(_runner.CurrentToken, CanWater))
            return false;

        GetNode("Soil").SetMeta("wet", true);
        ++_waterCount;
        return true;
    }

    private static void Check(bool ok, string step)
    {
        if (!ok) throw new InvalidOperationException(step);
        GD.Print($"PASS  {step}");
    }
}
