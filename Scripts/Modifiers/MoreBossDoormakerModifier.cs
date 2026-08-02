using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;
using MoreBakaOptions.Scripts.Patches;

namespace MoreBakaOptions.Scripts.Modifiers;

public sealed class MoreBossDoormakerModifier : ModifierModel
{
    public override ActMap ModifyGeneratedMap(IRunState runState, ActMap map, int actIndex)
    {
        if (actIndex == DoormakerBossPool.TargetActIndex && actIndex < runState.Acts.Count)
        {
            DoormakerBossPool.RerollActBosses(runState, runState.Acts[actIndex], actIndex);
            ExtraBossState.RegisterActBosses(runState.Acts[actIndex], map);
        }

        return map;
    }
}
