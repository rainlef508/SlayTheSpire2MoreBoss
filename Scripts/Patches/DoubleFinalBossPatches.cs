using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace Moreboss.Scripts.Patches;

[HarmonyPatch]
public static class DoubleFinalBossPatches
{
    private const float DoubleBossScale = 0.75f;

    private static readonly AccessTools.FieldRef<EncounterModel, IReadOnlyList<(MonsterModel Monster, string Slot)>> MonstersWithSlotsRef =
        AccessTools.FieldRefAccess<EncounterModel, IReadOnlyList<(MonsterModel Monster, string Slot)>>("_monstersWithSlots");
    private static readonly AccessTools.FieldRef<NCombatRoom, List<NCreature>> CreatureNodesRef =
        AccessTools.FieldRefAccess<NCombatRoom, List<NCreature>>("_creatureNodes");
    private static readonly MethodInfo? PositionEnemiesMethod =
        AccessTools.Method(typeof(NCombatRoom), "PositionEnemies", [typeof(List<NCreature>), typeof(float)]);

    [HarmonyPatch(typeof(EncounterModel), nameof(EncounterModel.GenerateMonstersWithSlots))]
    [HarmonyPostfix]
    public static void AddCompanionBossMonsters(EncounterModel __instance, IRunState runState)
    {
        try
        {
            if (!TryGetActiveDoubleFinalBoss(__instance, runState, out var data) ||
                !ExtraBossState.MarkDoubleFinalBossExpanded(__instance))
            {
                return;
            }

            var currentMonsters = MonstersWithSlotsRef(__instance);
            if (currentMonsters == null)
            {
                return;
            }

            var companionEncounter = data.CompanionEncounter.ToMutable();
            companionEncounter.GenerateMonstersWithSlots(runState);

            var expandedMonsters = currentMonsters.ToList();
            var extraMonsters = companionEncounter.MonstersWithSlots.ToList();
            for (var i = 0; i < extraMonsters.Count; i++)
            {
                var (monster, slot) = extraMonsters[i];
                expandedMonsters.Add((monster, RemapSlotForPrimaryScene(__instance, expandedMonsters, slot, i)!));
                ExtraBossState.RegisterCompanionMonster(monster, companionEncounter);
            }

            MonstersWithSlotsRef(__instance) = expandedMonsters;
            Log.Info($"Double final boss expanded {__instance.Id} with {companionEncounter.Id}.");
        }
        catch (Exception ex)
        {
            Log.Error($"Failed to add companion final boss monsters: {ex}");
        }
    }

    [HarmonyPatch(typeof(EncounterModel), nameof(EncounterModel.GetAssetPaths))]
    [HarmonyPostfix]
    public static void AddCompanionBossAssets(EncounterModel __instance, IRunState runState, ref IEnumerable<string> __result)
    {
        try
        {
            if (!TryGetActiveDoubleFinalBoss(__instance, runState, out var data))
            {
                return;
            }

            __result = __result
                .Concat(data.CompanionEncounter.GetAssetPaths(runState))
                .Distinct()
                .ToList();
        }
        catch (Exception ex)
        {
            Log.Error($"Failed to add companion final boss assets: {ex}");
        }
    }

    [HarmonyPatch(typeof(EncounterModel), nameof(EncounterModel.GetCameraScaling))]
    [HarmonyPostfix]
    public static void ZoomOutDoubleFinalBoss(EncounterModel __instance, ref float __result)
    {
        var runState = GetCurrentRunState();
        if ((runState != null && TryGetActiveDoubleFinalBoss(__instance, runState, out _)) ||
            TryGetActiveDoubleFinalBoss(__instance, GetCurrentMapPoint(), out _))
        {
            __result *= 0.74f;
        }
    }

    [HarmonyPatch(typeof(EncounterModel), nameof(EncounterModel.GetCameraOffset))]
    [HarmonyPostfix]
    public static void CenterDoubleFinalBossCamera(EncounterModel __instance, ref Vector2 __result)
    {
        var runState = GetCurrentRunState();
        if ((runState != null && TryGetActiveDoubleFinalBoss(__instance, runState, out _)) ||
            TryGetActiveDoubleFinalBoss(__instance, GetCurrentMapPoint(), out _))
        {
            __result += new Vector2(150f, 80f);
        }
    }

    [HarmonyPatch(typeof(CombatState), nameof(CombatState.CreateCreature))]
    [HarmonyPostfix]
    public static void NotifyCompanionEncounterOnSpawn(MonsterModel monster, Creature __result)
    {
        if (__result != null && ExtraBossState.TryGetCompanionEncounter(monster, out var companionEncounter))
        {
            companionEncounter.OnCreatureSpawned(__result);
        }
    }

    [HarmonyPatch(typeof(NCombatRoom), "CreateEnemyNodes")]
    [HarmonyPostfix]
    public static void ArrangeDoubleFinalBossNodes(NCombatRoom __instance)
    {
        TryArrangeDoubleFinalBossNodes(__instance, true);
    }

    [HarmonyPatch(typeof(NCombatRoom), nameof(NCombatRoom.TransitionToActiveCombat))]
    [HarmonyPostfix]
    public static void ArrangeDoubleFinalBossNodesAfterTransition(NCombatRoom __instance)
    {
        TryArrangeDoubleFinalBossNodes(__instance, false);
    }

    private static void TryArrangeDoubleFinalBossNodes(NCombatRoom room, bool logResult)
    {
        try
        {
            var creatureNodes = CreatureNodesRef(room);
            var companionNodes = creatureNodes
                .Where(IsCompanionBossNode)
                .ToList();
            if (companionNodes.Count == 0)
            {
                return;
            }

            var enemyNodes = creatureNodes
                .Where(node => node.Entity.Side == CombatSide.Enemy)
                .ToList();
            ApplyDoubleBossScale(enemyNodes);
            ArrangeBossesWithBaseEnemyLayout(room, enemyNodes);
            ApplyDoubleBossScale(enemyNodes);

            if (logResult)
            {
                Log.Info($"Arranged double final boss nodes with base enemy layout: enemies={enemyNodes.Count}, companion={companionNodes.Count}.");
            }
        }
        catch (Exception ex)
        {
            Log.Error($"Failed to arrange double final boss nodes: {ex}");
        }
    }

    private static bool TryGetActiveDoubleFinalBoss(
        EncounterModel encounter,
        MapPoint? currentPoint,
        out DoubleFinalBossData data)
    {
        if (ExtraBossState.TryGetDoubleFinalBoss(currentPoint, out data) &&
            data.PrimaryEncounter.Id == encounter.Id)
        {
            return true;
        }

        data = null!;
        return false;
    }

    private static bool TryGetActiveDoubleFinalBoss(
        EncounterModel encounter,
        IRunState runState,
        out DoubleFinalBossData data)
    {
        if (TryGetActiveDoubleFinalBoss(encounter, GetCurrentMapPoint(runState), out data))
        {
            return true;
        }

        if (ExtraBossState.TryGetDoubleFinalBoss(runState.Map, encounter, out data))
        {
            return true;
        }

        if (ExtraBossState.TryGetDoubleFinalBoss(runState.Map, out data) &&
            IsRegisteredFinalBossEncounter(encounter, runState.Map, data))
        {
            return true;
        }

        data = null!;
        return false;
    }

    private static bool IsRegisteredFinalBossEncounter(
        EncounterModel encounter,
        ActMap map,
        DoubleFinalBossData data)
    {
        if (data.PrimaryEncounter.Id == encounter.Id)
        {
            return true;
        }

        return ExtraBossState.TryGetThirdBoss(map, out var thirdBoss) &&
               SameCoord(thirdBoss.Point.coord, data.Point.coord) &&
               thirdBoss.Encounter.Id == encounter.Id;
    }

    private static bool SameCoord(MapCoord left, MapCoord right)
    {
        return left.col == right.col && left.row == right.row;
    }

    private static IRunState? GetCurrentRunState()
    {
        try
        {
            return RunManager.Instance?.DebugOnlyGetState();
        }
        catch
        {
            return null;
        }
    }

    private static MapPoint? GetCurrentMapPoint(IRunState runState)
    {
        try
        {
            return runState.CurrentMapPoint;
        }
        catch
        {
            return null;
        }
    }

    private static MapPoint? GetCurrentMapPoint()
    {
        try
        {
            return RunManager.Instance?.DebugOnlyGetState()?.CurrentMapPoint;
        }
        catch
        {
            return null;
        }
    }

    private static string? RemapSlotForPrimaryScene(
        EncounterModel primaryEncounter,
        IReadOnlyList<(MonsterModel Monster, string Slot)> currentMonsters,
        string? originalSlot,
        int extraIndex)
    {
        if (!primaryEncounter.HasScene)
        {
            return null;
        }

        var slots = primaryEncounter.Slots;
        if (slots.Count > 0)
        {
            return slots[(currentMonsters.Count + extraIndex) % slots.Count];
        }

        if (currentMonsters.Count > 0)
        {
            return currentMonsters[currentMonsters.Count - 1].Slot;
        }

        return null;
    }

    private static bool IsCompanionBossNode(NCreature node)
    {
        var monster = node.Entity.Monster;
        return node.Entity.Side == CombatSide.Enemy &&
               monster != null &&
               ExtraBossState.TryGetCompanionEncounter(monster, out _);
    }

    private static void ArrangeBossesWithBaseEnemyLayout(NCombatRoom room, List<NCreature> enemyNodes)
    {
        if (enemyNodes.Count == 0)
        {
            return;
        }

        if (PositionEnemiesMethod == null)
        {
            Log.Error("Failed to arrange double final boss nodes: NCombatRoom.PositionEnemies was not found.");
            return;
        }

        PositionEnemiesMethod.Invoke(room, [enemyNodes, DoubleBossScale]);
    }

    private static void ApplyDoubleBossScale(IEnumerable<NCreature> nodes)
    {
        foreach (var node in nodes)
        {
            node.SetDefaultScaleTo(DoubleBossScale, 0f);
            node.Scale = Vector2.One * DoubleBossScale;
        }
    }

}
