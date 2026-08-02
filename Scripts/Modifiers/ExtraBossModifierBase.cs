using System.Linq;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Runs;
using MoreBakaOptions.Scripts.Patches;

namespace MoreBakaOptions.Scripts.Modifiers;

public abstract class ExtraBossModifierBase : ModifierModel
{
    protected abstract int TargetActIndex { get; }

    protected virtual bool AllowThirdBoss => false;

    private bool ShouldUseThirdBossSlot(IRunState runState)
    {
        return AllowThirdBoss && runState.AscensionLevel >= 10;
    }

    public override ActMap ModifyGeneratedMap(IRunState runState, ActMap map, int actIndex)
    {
        if (actIndex != TargetActIndex || actIndex >= runState.Acts.Count)
        {
            return map;
        }

        var act = runState.Acts[actIndex];
        var firstBoss = act.BossEncounter;
        if (firstBoss == null)
        {
            return map;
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
            Log.Warn($"{GetType().Name} could not find a non-duplicate boss encounter for act {actIndex + 1}.");
            return map;
        }

        var extraBoss = SelectExtraBoss(runState, bossOptions, actIndex);
        if (extraBoss == null)
        {
            Log.Warn($"{GetType().Name} rolled a null extra boss encounter for act {actIndex + 1}.");
            return map;
        }

        if (!act.HasSecondBoss)
        {
            act.SetSecondBossEncounter(extraBoss);
            var newMap = RecreateMapWithSecondBoss(runState, map, act, actIndex, firstBoss, extraBoss);
            ExtraBossState.RegisterActBosses(act, newMap);
            return newMap;
        }

        ExtraBossState.RegisterActBosses(act, map);

        if (!ShouldUseThirdBossSlot(runState))
        {
            return map;
        }

        ExtraBossState.RegisterThirdBoss(act, map, extraBoss);
        Log.Info($"{GetType().Name} added third boss {extraBoss.Id} in act {actIndex + 1}.");
        return map;
    }

    public override ActMap ModifyGeneratedMapLate(IRunState runState, ActMap map, int actIndex)
    {
        if (actIndex != TargetActIndex || actIndex >= runState.Acts.Count)
        {
            return map;
        }

        var act = runState.Acts[actIndex];
        if (!act.HasSecondBoss)
        {
            return map;
        }

        ExtraBossState.RegisterActBosses(act, map);

        if (!ShouldUseThirdBossSlot(runState))
        {
            if (act.SecondBossEncounter != null)
            {
                ExtraBossState.RegisterSecondBoss(map, act.SecondBossEncounter);
            }

            return map;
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
            return map;
        }

        var extraBoss = SelectExtraBoss(runState, bossOptions, actIndex);
        if (extraBoss != null)
        {
            ExtraBossState.RegisterThirdBoss(act, map, extraBoss);
        }

        return map;
    }

    private static EncounterModel? SelectExtraBoss(IRunState runState, System.Collections.Generic.IReadOnlyList<EncounterModel> bossOptions, int actIndex)
    {
        var rng = new Rng(runState.Rng.Seed, $"MoreBakaOptions_act_{actIndex + 1}_extra_boss");
        return rng.NextItem(bossOptions);
    }

    private static ActMap RecreateMapWithSecondBoss(
        IRunState runState,
        ActMap map,
        ActModel act,
        int actIndex,
        EncounterModel firstBoss,
        EncounterModel secondBoss)
    {
        var mapRng = new Rng(runState.Rng.Seed, $"act_{actIndex + 1}_map");
        var shouldReplaceTreasureWithElites = map is StandardActMap standardMap &&
                                              standardMap.ShouldReplaceTreasureWithElites;

        Log.Info($"Added second boss {secondBoss.Id} after first boss {firstBoss.Id} in act {actIndex + 1}.");

        var newMap = new StandardActMap(
            mapRng,
            act,
            runState.Players.Count > 1,
            shouldReplaceTreasureWithElites,
            true,
            null,
            true);
        ExtraBossState.RegisterSecondBoss(newMap, secondBoss);
        return newMap;
    }
}
