using System.Linq;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Runs;
using MoreBakaOptions.Scripts.Patches;

namespace MoreBakaOptions.Scripts.Modifiers;

public sealed class MoreBossExtraModifier : ExtraBossModifierBase
{
    private const int ActIndex = 2;

    protected override int TargetActIndex => ActIndex;

    protected override bool AllowThirdBoss => true;

    public static bool TryEnsureThirdBossRegistered(IRunState runState, ActMap map)
    {
        return TryEnsureThirdBossRegistered(runState, map, runState.CurrentActIndex);
    }

    public static bool TryEnsureThirdBossRegistered(IRunState runState, ActMap map, int actIndex)
    {
        if (actIndex == ActIndex && runState.Acts.Count > actIndex)
        {
            ExtraBossState.RegisterActBosses(runState.Acts[actIndex], map);
        }

        if (ExtraBossState.TryGetThirdBoss(map, out _))
        {
            return true;
        }

        if (actIndex != ActIndex ||
            runState.AscensionLevel < 10 ||
            runState.Acts.Count <= actIndex ||
            !runState.Modifiers.Any(modifier => modifier is MoreBossExtraModifier) ||
            map.SecondBossMapPoint == null)
        {
            return false;
        }

        var act = runState.Acts[actIndex];
        if (!act.HasSecondBoss)
        {
            return false;
        }

        var excludedBosses = new[] { act.BossEncounter, act.SecondBossEncounter }
            .Where(encounter => encounter != null)
            .Select(encounter => encounter!.Id)
            .ToHashSet();
        var bossOptions = DoormakerBossPool.GetBossEncounters(runState, act, actIndex)
            .Where(encounter => !excludedBosses.Contains(encounter.Id))
            .OrderBy(encounter => encounter.Id.ToString())
            .ToList();
        if (bossOptions.Count == 0)
        {
            return false;
        }

        var rng = new Rng(runState.Rng.Seed, "MoreBakaOptions_act_3_extra_boss");
        var extraBoss = rng.NextItem(bossOptions);
        if (extraBoss == null)
        {
            return false;
        }

        ExtraBossState.RegisterThirdBoss(act, map, extraBoss);
        Log.Info($"{nameof(MoreBossExtraModifier)} restored third boss {extraBoss.Id} for act 3 map.");
        return true;
    }
}
