using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using Moreboss.Scripts.Modifiers;

namespace Moreboss.Scripts.Patches;

[HarmonyPatch]
public static class ModifierPatches
{
    private static readonly Type[] ModifierTypes =
    [
        typeof(MoreBossGoodModifier),
        typeof(MoreBossBadModifier),
        typeof(MoreBossExtraModifier),
        typeof(MoreBossDoubleFinalBossModifier),
        typeof(MoreBossUnityModifier),
        typeof(MoreBossNoExtraBossRewardsModifier)
    ];

    [HarmonyPatch(typeof(ModelDb), nameof(ModelDb.GoodModifiers), MethodType.Getter)]
    [HarmonyPostfix]
    public static void AddGoodModifier(ref IReadOnlyList<ModifierModel> __result)
    {
        EnsureRegistered();
    }

    [HarmonyPatch(typeof(ModelDb), nameof(ModelDb.BadModifiers), MethodType.Getter)]
    [HarmonyPostfix]
    public static void AddBadModifier(ref IReadOnlyList<ModifierModel> __result)
    {
        EnsureRegistered();
        AddModifier<MoreBossGoodModifier>(ref __result);
        AddModifier<MoreBossBadModifier>(ref __result);
        AddModifier<MoreBossExtraModifier>(ref __result);
        AddModifier<MoreBossDoubleFinalBossModifier>(ref __result);
        AddModifier<MoreBossUnityModifier>(ref __result);
        AddModifier<MoreBossNoExtraBossRewardsModifier>(ref __result);
    }

    private static void AddModifier<T>(ref IReadOnlyList<ModifierModel> result)
        where T : ModifierModel
    {
        if (!ModelDb.Contains(typeof(T)) || result.Any(modifier => modifier.GetType() == typeof(T)))
        {
            return;
        }

        result = result.Concat([ModelDb.Modifier<T>()]).ToList();
    }

    private static void EnsureRegistered()
    {
        foreach (var type in ModifierTypes)
        {
            if (ModelDb.Contains(type))
            {
                continue;
            }

            try
            {
                ModelDb.Inject(type);
                ModelDb.GetById<ModifierModel>(ModelDb.GetId(type)).InitId(ModelDb.GetId(type));
                Log.Info($"{type.Name} modifier injected into ModelDb.");
            }
            catch (Exception ex)
            {
                Log.Error($"Failed to inject {type.Name} modifier: {ex}");
            }
        }
    }
}
