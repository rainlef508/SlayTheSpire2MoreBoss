using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace MoreBakaOptions.Scripts.Patches;

[HarmonyPatch]
public static class DoubleFinalBossPatches
{
    private const float DoubleBossScale = 0.75f;
    private const float BossLaneOffsetRatio = 0.32f;
    private const float BossGroupPadding = 35f;
    private const float BossGroupVerticalOffset = 45f;
    private const decimal FacedBossDamageMultiplier = 0.5m;
    private const string FacingPowerLocKey = "MORE_BOSS_FACING_POWER";
    private const string LeftGroupPowerLocKey = "MORE_BOSS_LEFT_GROUP_POWER";
    private const string RightGroupPowerLocKey = "MORE_BOSS_RIGHT_GROUP_POWER";

    private static readonly AccessTools.FieldRef<EncounterModel, IReadOnlyList<(MonsterModel Monster, string Slot)>> MonstersWithSlotsRef =
        AccessTools.FieldRefAccess<EncounterModel, IReadOnlyList<(MonsterModel Monster, string Slot)>>("_monstersWithSlots");
    private static readonly AccessTools.FieldRef<NCombatRoom, List<NCreature>> CreatureNodesRef =
        AccessTools.FieldRefAccess<NCombatRoom, List<NCreature>>("_creatureNodes");
    private static readonly MethodInfo? PositionEnemiesMethod =
        AccessTools.Method(typeof(NCombatRoom), "PositionEnemies", [typeof(List<NCreature>), typeof(float)]);
    private static readonly ConditionalWeakTable<ICombatState, object> DirectionalPowersApplied = new();
    private static readonly object DirectionalPowersLock = new();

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

            var companionEncounter = data.CompanionEncounter.ToMutable();
            __result = __result
                .Concat(companionEncounter.GetAssetPaths(runState))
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
            __result += Vector2.Down * 80f;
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

    [HarmonyPatch(typeof(Creature), nameof(Creature.AfterAddedToRoom))]
    [HarmonyPostfix]
    public static void AddDirectionalPowersAfterCompanionAdded(Creature __instance, ref Task __result)
    {
        if (__instance.Monster == null ||
            !ExtraBossState.TryGetCompanionEncounter(__instance.Monster, out _))
        {
            return;
        }

        __result = AddDirectionalPowersAfterCompanionAdded(__result, __instance);
    }

    [HarmonyPatch(typeof(PowerCmd), nameof(PowerCmd.Remove), [typeof(PowerModel)])]
    [HarmonyPrefix]
    public static bool PreserveDirectionalGroupPowerDuringPhaseChange(
        PowerModel power,
        ref Task __result)
    {
        if (!ShouldPreserveDirectionalGroupPower(power))
        {
            return true;
        }

        // The left/right powers are structural group markers in a double-boss combat. Some
        // multi-form bosses (such as Doormaker) clear all of their powers while changing form.
        // Treat that removal as a no-op so the player can still face this boss group afterward.
        __result = Task.CompletedTask;
        return false;
    }

    [HarmonyPatch(typeof(PowerModel), nameof(PowerModel.ShouldPowerBeRemovedAfterOwnerDeath))]
    [HarmonyPostfix]
    public static void PreserveDirectionalGroupPowerThroughBossRevival(
        PowerModel __instance,
        ref bool __result)
    {
        if (__result && ShouldPreserveDirectionalGroupPower(__instance))
        {
            // Test Subject changes form by dying without leaving combat. Its normal death cleanup
            // removes ordinary powers, so keep the structural group marker through that cleanup.
            __result = false;
        }
    }

    [HarmonyPatch(typeof(SurroundedPower), nameof(SurroundedPower.ModifyDamageMultiplicative))]
    [HarmonyPostfix]
    public static void ModifyDamageFromDirectionalDoubleBoss(
        SurroundedPower __instance,
        Creature target,
        Creature? dealer,
        ref decimal __result)
    {
        if (target != __instance.Owner ||
            dealer == null ||
            dealer.Side != CombatSide.Enemy ||
            target.CombatState == null ||
            !target.CombatState.Enemies.Any(IsCompanionBoss))
        {
            return;
        }

        var dealerIsLeft = dealer.HasPower<BackAttackLeftPower>();
        var dealerIsRight = dealer.HasPower<BackAttackRightPower>();
        if (!dealerIsLeft && !dealerIsRight)
        {
            return;
        }

        var dealerIsFaced = __instance.Facing switch
        {
            SurroundedPower.Direction.Left => dealerIsLeft,
            SurroundedPower.Direction.Right => dealerIsRight,
            _ => false
        };
        __result = dealerIsFaced ? FacedBossDamageMultiplier : 1m;
    }

    [HarmonyPatch(typeof(PowerModel), nameof(PowerModel.Title), MethodType.Getter)]
    [HarmonyPostfix]
    public static void UseDoubleBossDirectionalPowerTitle(PowerModel __instance, ref LocString __result)
    {
        if (TryGetDoubleBossDirectionalPowerLocKey(__instance, out var locKey))
        {
            __result = new LocString("powers", $"{locKey}.title");
        }
    }

    [HarmonyPatch(typeof(PowerModel), nameof(PowerModel.Description), MethodType.Getter)]
    [HarmonyPostfix]
    public static void UseDoubleBossDirectionalPowerDescription(PowerModel __instance, ref LocString __result)
    {
        ReplaceDoubleBossDirectionalPowerDescription(__instance, ref __result);
    }

    [HarmonyPatch(typeof(PowerModel), nameof(PowerModel.SmartDescription), MethodType.Getter)]
    [HarmonyPostfix]
    public static void UseDoubleBossDirectionalPowerSmartDescription(PowerModel __instance, ref LocString __result)
    {
        ReplaceDoubleBossDirectionalPowerDescription(__instance, ref __result);
    }

    [HarmonyPatch(typeof(PowerModel), nameof(PowerModel.RemoteDescription), MethodType.Getter)]
    [HarmonyPostfix]
    public static void UseDoubleBossDirectionalPowerRemoteDescription(PowerModel __instance, ref LocString __result)
    {
        ReplaceDoubleBossDirectionalPowerDescription(__instance, ref __result);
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
            var primaryNodes = enemyNodes
                .Where(node => !IsCompanionBossNode(node))
                .ToList();
            ApplyDoubleBossScale(enemyNodes);
            ArrangeBossesWithBaseEnemyLayout(room, enemyNodes);
            ApplyDoubleBossScale(enemyNodes);
            CenterPlayers(room, creatureNodes);
            ArrangeBossGroups(room, primaryNodes, companionNodes);

            if (logResult)
            {
                Log.Info($"Arranged double final boss nodes around centered players: left={primaryNodes.Count}, right={companionNodes.Count}.");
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

    private static bool IsCompanionBoss(Creature creature)
    {
        return creature.Side == CombatSide.Enemy &&
               creature.Monster != null &&
               ExtraBossState.TryGetCompanionEncounter(creature.Monster, out _);
    }

    private static bool ShouldPreserveDirectionalGroupPower(PowerModel power)
    {
        if (power is not (BackAttackLeftPower or BackAttackRightPower))
        {
            return false;
        }

        var owner = power.Owner;
        return owner != null &&
               owner.Side == CombatSide.Enemy &&
               owner.CombatState != null &&
               owner.CombatState.Enemies.Any(IsCompanionBoss);
    }

    private static bool TryGetDoubleBossDirectionalPowerLocKey(PowerModel power, out string locKey)
    {
        locKey = power switch
        {
            SurroundedPower => FacingPowerLocKey,
            BackAttackLeftPower => LeftGroupPowerLocKey,
            BackAttackRightPower => RightGroupPowerLocKey,
            _ => string.Empty
        };
        if (locKey.Length == 0)
        {
            return false;
        }

        var owner = power.Owner;
        return owner != null &&
               owner.CombatState != null &&
               owner.CombatState.Enemies.Any(IsCompanionBoss);
    }

    private static void ReplaceDoubleBossDirectionalPowerDescription(PowerModel power, ref LocString description)
    {
        if (TryGetDoubleBossDirectionalPowerLocKey(power, out var locKey))
        {
            description = new LocString("powers", $"{locKey}.description");
        }
    }

    private static async Task AddDirectionalPowersAfterCompanionAdded(Task originalTask, Creature companion)
    {
        await originalTask;

        try
        {
            var combatState = companion.CombatState;
            if (combatState == null)
            {
                return;
            }

            var primaryBosses = combatState.Enemies.Where(enemy => !IsCompanionBoss(enemy)).ToList();
            var companionBosses = combatState.Enemies.Where(IsCompanionBoss).ToList();
            if (primaryBosses.Count == 0 || companionBosses.Count == 0 ||
                !TryMarkDirectionalPowersApplied(combatState))
            {
                return;
            }

            var choiceContext = new ThrowingPlayerChoiceContext();
            await PowerCmd.Apply<SurroundedPower>(
                choiceContext,
                combatState.GetOpponentsOf(companion),
                1m,
                companion,
                null!,
                false);
            await PowerCmd.Apply<BackAttackLeftPower>(
                choiceContext,
                primaryBosses,
                1m,
                companion,
                null!,
                false);
            await PowerCmd.Apply<BackAttackRightPower>(
                choiceContext,
                companionBosses,
                1m,
                companion,
                null!,
                false);

            Log.Info($"Applied Kaiser Crab directional powers to double final boss combat: left={primaryBosses.Count}, right={companionBosses.Count}.");
        }
        catch (Exception ex)
        {
            Log.Error($"Failed to apply double final boss directional powers: {ex}");
        }
    }

    private static bool TryMarkDirectionalPowersApplied(ICombatState combatState)
    {
        lock (DirectionalPowersLock)
        {
            if (DirectionalPowersApplied.TryGetValue(combatState, out _))
            {
                return false;
            }

            DirectionalPowersApplied.Add(combatState, new object());
            return true;
        }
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

    private static void CenterPlayers(NCombatRoom room, IReadOnlyList<NCreature> creatureNodes)
    {
        var allyNodes = creatureNodes
            .Where(node => node.Entity.Side == CombatSide.Player)
            .ToList();
        if (allyNodes.Count > 0)
        {
            NCombatRoom.PositionPlayersAndPets(allyNodes, DoubleBossScale, true);
        }
    }

    private static void ArrangeBossGroups(
        NCombatRoom room,
        IReadOnlyList<NCreature> primaryNodes,
        IReadOnlyList<NCreature> companionNodes)
    {
        if (primaryNodes.Count == 0 || companionNodes.Count == 0)
        {
            return;
        }

        var roomSize = room.Size;
        var roomWidth = roomSize.X > 0f ? roomSize.X : 1920f;
        var roomTransform = room.GetGlobalTransform();
        var inverseRoomTransform = roomTransform.AffineInverse();
        var enemyY = primaryNodes
            .Concat(companionNodes)
            .Select(node => (inverseRoomTransform * node.GlobalPosition).Y)
            .Average();
        var centerX = roomWidth * 0.5f;
        var laneOffset = roomWidth * BossLaneOffsetRatio;

        ArrangeBossGroup(roomTransform, primaryNodes, centerX - laneOffset, enemyY);
        ArrangeBossGroup(roomTransform, companionNodes, centerX + laneOffset, enemyY);
    }

    private static void ArrangeBossGroup(
        Transform2D roomTransform,
        IReadOnlyList<NCreature> nodes,
        float centerX,
        float centerY)
    {
        var orderedNodes = nodes
            .OrderBy(node => node.Entity.CombatId ?? uint.MaxValue)
            .ToList();
        var widths = orderedNodes
            .Select(GetScaledCreatureWidth)
            .ToList();
        var totalWidth = widths.Sum() + BossGroupPadding * Math.Max(0, orderedNodes.Count - 1);
        var cursorX = centerX - totalWidth * 0.5f;

        for (var i = 0; i < orderedNodes.Count; i++)
        {
            var width = widths[i];
            var nodeCenterX = cursorX + width * 0.5f;
            var verticalOffset = orderedNodes.Count > 1 && i % 2 == 1
                ? -BossGroupVerticalOffset
                : 0f;
            orderedNodes[i].GlobalPosition = roomTransform * new Vector2(nodeCenterX, centerY + verticalOffset);
            cursorX += width + BossGroupPadding;
        }
    }

    private static float GetScaledCreatureWidth(NCreature node)
    {
        return node.Visuals.Bounds.Size.X * Math.Abs(node.Scale.X);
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
