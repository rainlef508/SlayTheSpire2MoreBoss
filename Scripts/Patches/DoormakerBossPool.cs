using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Runs;
using MoreBakaOptions.Scripts.Doormaker;
using MoreBakaOptions.Scripts.Modifiers;

namespace MoreBakaOptions.Scripts.Patches;

public static class DoormakerBossPool
{
    public const int TargetActIndex = 2;

    private static readonly Type[] ModelTypes =
    [
        typeof(DoormakerBoss),
        typeof(MoreBakaOptions.Scripts.Doormaker.Doormaker),
        typeof(HungerPower),
        typeof(ScrutinyPower),
        typeof(GraspPower),
        typeof(Devoured),
        typeof(Weighted)
    ];

    private static readonly ConditionalWeakTable<ActModel, object> RerolledActs = new();

    public static bool IsActive(IRunState runState)
    {
        return runState.Modifiers.Any(modifier => modifier is MoreBossDoormakerModifier);
    }

    public static IReadOnlyList<EncounterModel> GetBossEncounters(IRunState runState, ActModel act, int actIndex)
    {
        var bosses = act.AllBossEncounters.ToList();
        if (!ShouldInclude(runState, actIndex))
        {
            return bosses;
        }

        EnsureRegistered();
        var doormaker = ModelDb.Encounter<DoormakerBoss>();
        if (bosses.All(encounter => encounter.Id != doormaker.Id))
        {
            bosses.Add(doormaker);
        }

        return bosses
            .OrderBy(encounter => encounter.Id.ToString())
            .ToList();
    }

    public static void RerollActBosses(IRunState runState, ActModel act, int actIndex)
    {
        if (!ShouldInclude(runState, actIndex) || RerolledActs.TryGetValue(act, out _))
        {
            return;
        }

        RerolledActs.Add(act, new object());
        var bosses = GetBossEncounters(runState, act, actIndex);
        if (bosses.Count == 0)
        {
            return;
        }

        var rng = new Rng(runState.Rng.Seed, "MoreBakaOptions_act_3_doormaker_boss_pool");
        var firstBoss = rng.NextItem(bosses);
        if (firstBoss == null)
        {
            return;
        }

        act.SetBossEncounter(firstBoss);

        if (!act.HasSecondBoss)
        {
            Log.Info($"Doormaker boss pool selected act 3 boss {firstBoss.Id}.");
            return;
        }

        var secondBossOptions = bosses
            .Where(encounter => encounter.Id != firstBoss.Id)
            .ToList();
        var secondBoss = secondBossOptions.Count == 0 ? null : rng.NextItem(secondBossOptions);
        if (secondBoss != null)
        {
            act.SetSecondBossEncounter(secondBoss);
            Log.Info($"Doormaker boss pool selected act 3 bosses {firstBoss.Id}, {secondBoss.Id}.");
        }
    }

    public static bool EnsureRegistered()
    {
        var success = true;
        foreach (var type in ModelTypes)
        {
            if (ModelDb.Contains(type))
            {
                continue;
            }

            try
            {
                ModelDb.Inject(type);
                ModelDb.GetById<AbstractModel>(ModelDb.GetId(type)).InitId(ModelDb.GetId(type));
                Log.Info($"{type.Name} injected into ModelDb for Doormaker boss pool.");
            }
            catch (Exception ex)
            {
                success = false;
                Log.Error($"Failed to inject {type.Name}: {ex}");
            }
        }

        return success;
    }

    private static bool ShouldInclude(IRunState runState, int actIndex)
    {
        return actIndex == TargetActIndex &&
               runState.Acts.Count > actIndex &&
               IsActive(runState);
    }
}
