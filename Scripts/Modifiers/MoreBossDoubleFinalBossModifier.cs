using System.Linq;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Runs;
using MoreBakaOptions.Scripts.Patches;

namespace MoreBakaOptions.Scripts.Modifiers;

public sealed class MoreBossDoubleFinalBossModifier : ModifierModel
{
    private const int FinalActIndex = 2;

    public override ActMap ModifyGeneratedMap(IRunState runState, ActMap map, int actIndex)
    {
        RegisterDoubleFinalBoss(runState, map, actIndex);
        return map;
    }

    public override ActMap ModifyGeneratedMapLate(IRunState runState, ActMap map, int actIndex)
    {
        RegisterDoubleFinalBoss(runState, map, actIndex);
        return map;
    }

    private static void RegisterDoubleFinalBoss(IRunState runState, ActMap map, int actIndex)
    {
        if (actIndex != FinalActIndex || actIndex >= runState.Acts.Count)
        {
            return;
        }

        var act = runState.Acts[actIndex];
        _ = MoreBossExtraModifier.TryEnsureThirdBossRegistered(runState, map, actIndex);
        var finalPoint = GetFinalBossPoint(map);
        var primaryEncounter = GetFinalBossEncounter(act, map);
        if (finalPoint == null || primaryEncounter == null)
        {
            return;
        }

        var excludedBosses = new[] { act.BossEncounter, act.SecondBossEncounter, primaryEncounter }
            .Where(encounter => encounter != null)
            .Select(encounter => encounter!.Id)
            .ToHashSet();
        if (ExtraBossState.TryGetThirdBoss(map, out var thirdBoss))
        {
            excludedBosses.Add(thirdBoss.Encounter.Id);
        }

        var bossOptions = DoormakerBossPool.GetBossEncounters(runState, act, actIndex)
            .Where(encounter => !excludedBosses.Contains(encounter.Id))
            .OrderBy(encounter => encounter.Id.ToString())
            .ToList();
        if (bossOptions.Count == 0)
        {
            bossOptions = DoormakerBossPool.GetBossEncounters(runState, act, actIndex)
                .Where(encounter => encounter.Id != primaryEncounter.Id)
                .OrderBy(encounter => encounter.Id.ToString())
                .ToList();
        }

        if (bossOptions.Count == 0)
        {
            Log.Warn("MoreBossDoubleFinalBossModifier could not find a companion boss for the final boss node.");
            return;
        }

        var rng = new Rng(runState.Rng.Seed, "MoreBakaOptions_act_3_double_final_boss");
        var companionEncounter = rng.NextItem(bossOptions);
        if (companionEncounter == null)
        {
            return;
        }

        ExtraBossState.RegisterDoubleFinalBoss(map, finalPoint, primaryEncounter, companionEncounter);
        Log.Info($"MoreBossDoubleFinalBossModifier added companion boss {companionEncounter.Id} to final boss {primaryEncounter.Id}.");
    }

    private static MapPoint? GetFinalBossPoint(ActMap map)
    {
        if (ExtraBossState.TryGetThirdBoss(map, out var thirdBoss))
        {
            return thirdBoss.Point;
        }

        return map.SecondBossMapPoint ?? map.BossMapPoint;
    }

    private static EncounterModel? GetFinalBossEncounter(ActModel act, ActMap map)
    {
        if (ExtraBossState.TryGetThirdBoss(map, out var thirdBoss))
        {
            return thirdBoss.Encounter;
        }

        return act.SecondBossEncounter ?? act.BossEncounter;
    }
}
