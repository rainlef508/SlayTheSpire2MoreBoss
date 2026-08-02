using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Bindings.MegaSpine;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves.Runs;
using MoreBakaOptions.Scripts.Doormaker;
using MoreBakaOptions.Scripts.Modifiers;

namespace MoreBakaOptions.Scripts.Patches;

[HarmonyPatch]
public static class ThirdBossPatches
{
    private const string DoubleBossVisualDonorMeta = "MoreBakaOptionsDoubleBossVisualDonor";
    private const string DoubleBossCompanionVisualName = "MoreBakaOptionsDoubleBossCompanionVisual";
    private const float DoubleBossIconScale = 0.6f;
    private const float DoubleBossIconHorizontalOffset = 48f;

    private static readonly ConditionalWeakTable<NBossMapPoint, DoubleBossMapIconVisualState> DoubleBossMapIconVisuals = new();
    private static readonly AccessTools.FieldRef<NMapScreen, Control> PointsRef =
        AccessTools.FieldRefAccess<NMapScreen, Control>("_points");
    private static readonly AccessTools.FieldRef<NMapScreen, IRunState> RunStateRef =
        AccessTools.FieldRefAccess<NMapScreen, IRunState>("_runState");
    private static readonly AccessTools.FieldRef<NMapScreen, float> DistYRef =
        AccessTools.FieldRefAccess<NMapScreen, float>("_distY");
    private static readonly AccessTools.FieldRef<NRewardsScreen, bool> RewardsScreenIsTerminalRef =
        AccessTools.FieldRefAccess<NRewardsScreen, bool>("_isTerminal");
    private static readonly AccessTools.FieldRef<NRewardsScreen, IRunState> RewardsScreenRunStateRef =
        AccessTools.FieldRefAccess<NRewardsScreen, IRunState>("_runState");
    private static readonly AccessTools.FieldRef<NBossMapPoint, bool> UsesSpineRef =
        AccessTools.FieldRefAccess<NBossMapPoint, bool>("_usesSpine");
    private static readonly AccessTools.FieldRef<NBossMapPoint, TextureRect> PlaceholderImageRef =
        AccessTools.FieldRefAccess<NBossMapPoint, TextureRect>("_placeholderImage");
    private static readonly AccessTools.FieldRef<NBossMapPoint, TextureRect> PlaceholderOutlineRef =
        AccessTools.FieldRefAccess<NBossMapPoint, TextureRect>("_placeholderOutline");
    private static readonly FieldInfo SpineSpriteField =
        AccessTools.Field(typeof(NBossMapPoint), "_spineSprite");
    private static readonly FieldInfo SpriteContainerField =
        AccessTools.Field(typeof(NBossMapPoint), "_spriteContainer");
    private static readonly FieldInfo AnimControllerField =
        AccessTools.Field(typeof(NBossMapPoint), "_animController");
    private static readonly FieldInfo MaterialField =
        AccessTools.Field(typeof(NBossMapPoint), "_material");
    private static readonly FieldInfo ActField =
        AccessTools.Field(typeof(NBossMapPoint), "_act");
    private static readonly FieldInfo ScreenField =
        AccessTools.Field(typeof(NMapPoint), "_screen");
    private static readonly FieldInfo BlackLayerColorField =
        AccessTools.Field(typeof(NBossMapPoint), "_blackLayerColor");
    private static readonly FieldInfo MapColorField =
        AccessTools.Field(typeof(NBossMapPoint), "_mapColor");
    private static readonly FieldInfo MapPointDictionaryField =
        AccessTools.Field(typeof(NMapScreen), "_mapPointDictionary");
    private static readonly FieldInfo PathsField =
        AccessTools.Field(typeof(NMapScreen), "_paths");
    private static readonly MethodInfo DrawPathsMethod =
        AccessTools.Method(typeof(NMapScreen), "DrawPaths");
    private static readonly MethodInfo RefreshColorInstantlyMethod =
        AccessTools.Method(typeof(NBossMapPoint), "RefreshColorInstantly");

    [HarmonyPatch(typeof(ActMap), nameof(ActMap.GetPoint), typeof(MapCoord))]
    [HarmonyPrefix]
    public static bool GetThirdBossPointByCoord(ActMap __instance, MapCoord coord, ref MapPoint __result)
    {
        if (!ExtraBossState.TryGetThirdBoss(__instance, out var data) ||
            data.Point.coord.col != coord.col ||
            data.Point.coord.row != coord.row)
        {
            return true;
        }

        __result = data.Point;
        return false;
    }

    [HarmonyPatch(typeof(ActMap), nameof(ActMap.GetPoint), typeof(int), typeof(int))]
    [HarmonyPrefix]
    public static bool GetThirdBossPointByColumnRow(ActMap __instance, int col, int row, ref MapPoint __result)
    {
        if (!ExtraBossState.TryGetThirdBoss(__instance, out var data) ||
            data.Point.coord.col != col ||
            data.Point.coord.row != row)
        {
            return true;
        }

        __result = data.Point;
        return false;
    }

    [HarmonyPatch(typeof(ActMap), nameof(ActMap.HasPoint))]
    [HarmonyPrefix]
    public static bool HasThirdBossPoint(ActMap __instance, MapCoord coord, ref bool __result)
    {
        if (!ExtraBossState.TryGetThirdBoss(__instance, out var data) ||
            data.Point.coord.col != coord.col ||
            data.Point.coord.row != coord.row)
        {
            return true;
        }

        __result = true;
        return false;
    }

    [HarmonyPatch(typeof(ActMap), nameof(ActMap.GetAllMapPoints))]
    [HarmonyPostfix]
    public static void IncludeThirdBossInAllMapPoints(ActMap __instance, ref IEnumerable<MapPoint> __result)
    {
        if (!ExtraBossState.TryGetThirdBoss(__instance, out var data))
        {
            return;
        }

        var points = __result.ToList();
        if (!points.Any(point => SameCoord(point.coord, data.Point.coord)))
        {
            points.Add(data.Point);
        }

        __result = points;
    }

    [HarmonyPatch(typeof(RunState), "set_Map")]
    [HarmonyPostfix]
    public static void RestoreThirdBossAfterMapSet(RunState __instance, ActMap value)
    {
        try
        {
            if (!ShouldHandleAct3BossMap(__instance, value))
            {
                return;
            }

            _ = MoreBossExtraModifier.TryEnsureThirdBossRegistered(__instance, value);
        }
        catch (Exception ex)
        {
            Log.Error($"Failed to restore third boss after map set: {ex}");
        }
    }

    [HarmonyPatch(typeof(RoomSet), "get_NextBossEncounter")]
    [HarmonyPrefix]
    public static bool GetThirdBossEncounter(RoomSet __instance, ref EncounterModel __result)
    {
        var runState = TryRestoreThirdBossFromCurrentRun();
        if (runState != null &&
            ExtraBossState.TryGetThirdBoss(runState.Map, out var currentMapData) &&
            IsAtMapPoint(runState, currentMapData.Point))
        {
            __result = currentMapData.Encounter;
            Log.Info($"Using registered third boss encounter {__result.Id} for current map point.");
            return false;
        }

        return true;
    }

    [HarmonyPatch(typeof(NRewardsScreen), "OnProceedButtonPressed")]
    [HarmonyPrefix]
    public static bool ReturnToMapAfterSecondOfThreeBosses(NRewardsScreen __instance)
    {
        if (!RewardsScreenIsTerminalRef(__instance))
        {
            return true;
        }

        var runState = RewardsScreenRunStateRef(__instance);
        if (!ShouldHandleAct3BossMap(runState, runState.Map))
        {
            return true;
        }

        var map = runState.Map;
        _ = MoreBossExtraModifier.TryEnsureThirdBossRegistered(runState, map);
        if (runState.CurrentActIndex < runState.Acts.Count)
        {
            ExtraBossState.RegisterActBosses(runState.Acts[runState.CurrentActIndex], map);
        }

        var currentCoord = runState.CurrentMapCoord;
        if (!ExtraBossState.TryGetThirdBoss(map, out _) ||
            map.SecondBossMapPoint == null ||
            !currentCoord.HasValue ||
            currentCoord.Value != map.SecondBossMapPoint.coord)
        {
            return true;
        }

        ExtraBossState.EnsureThirdBossLinked(map);
        _ = RunManager.Instance.ProceedFromTerminalRewardsScreen();
        return false;
    }

    [HarmonyPatch(typeof(NMapScreen), nameof(NMapScreen.SetMap))]
    [HarmonyPrefix]
    public static void UnlinkThirdBossBeforeBaseMapBuild(ActMap map)
    {
        try
        {
            ExtraBossState.UnlinkThirdBoss(map);
        }
        catch (Exception ex)
        {
            Log.Error($"Failed to unlink third boss before base map build: {ex}");
        }
    }

    [HarmonyPatch(typeof(NMapScreen), nameof(NMapScreen.SetMap))]
    [HarmonyPostfix]
    public static void AddThirdBossMapPoint(NMapScreen __instance, ActMap map)
    {
        try
        {
            var points = PointsRef(__instance);
            var runState = RunStateRef(__instance);
            if (points == null || runState == null)
            {
                return;
            }

            if (!ShouldHandleAct3BossMap(runState, map))
            {
                return;
            }

            _ = MoreBossExtraModifier.TryEnsureThirdBossRegistered(runState, map);
            if (runState.CurrentActIndex < runState.Acts.Count)
            {
                ExtraBossState.RegisterActBosses(runState.Acts[runState.CurrentActIndex], map);
            }

            RefreshAllRegisteredBossIcons(__instance);

            if (!ExtraBossState.TryGetThirdBoss(map, out var data) || map.SecondBossMapPoint == null)
            {
                return;
            }

            if (MapPointDictionaryField.GetValue(__instance) is IDictionary dictionary)
            {
                NBossMapPoint thirdNode;
                if (dictionary.Contains(data.Point.coord) &&
                    dictionary[data.Point.coord] is NBossMapPoint existingThirdBossNode)
                {
                    thirdNode = existingThirdBossNode;
                }
                else
                {
                    if (dictionary.Contains(data.Point.coord) &&
                        dictionary[data.Point.coord] is Node staleNode)
                    {
                        staleNode.GetParent()?.RemoveChild(staleNode);
                        staleNode.QueueFree();
                    }

                    thirdNode = NBossMapPoint.Create(data.Point, __instance, runState);
                    points.AddChild(thirdNode);
                }

                dictionary[data.Point.coord] = thirdNode;
                ConfigureThirdBossMapPoint(__instance, map, runState, points, thirdNode);
                RefreshAllRegisteredBossIcons(__instance);
            }
        }
        catch (Exception ex)
        {
            Log.Error($"Failed to add third boss map point: {ex}");
        }
    }

    [HarmonyPatch(typeof(ActModel), "get_AssetPaths")]
    [HarmonyPostfix]
    public static void IncludeExtraBossMapNodeAssets(ActModel __instance, ref IEnumerable<string> __result)
    {
        try
        {
            var runState = RunManager.Instance?.DebugOnlyGetState();
            var hasExtraBossModifier = runState?.Modifiers.Any(modifier =>
                modifier is MoreBossExtraModifier or MoreBossDoormakerModifier) == true;
            var hasDoubleFinalBossModifier = runState?.Modifiers.Any(modifier =>
                modifier is MoreBossDoubleFinalBossModifier) == true;
            if (runState == null ||
                runState.CurrentActIndex != DoormakerBossPool.TargetActIndex ||
                (!hasExtraBossModifier && !hasDoubleFinalBossModifier) ||
                runState.CurrentActIndex >= runState.Acts.Count ||
                !ReferenceEquals(runState.Acts[runState.CurrentActIndex], __instance))
            {
                return;
            }

            IEnumerable<string> extraPaths = [];
            if (hasExtraBossModifier)
            {
                extraPaths = extraPaths
                    .Concat(__instance.AllBossEncounters.SelectMany(encounter => encounter.MapNodeAssetPaths))
                    .Concat(DoormakerAssets.AssetPaths);
            }

            if (hasDoubleFinalBossModifier)
            {
                if (ExtraBossState.TryGetDoubleFinalBoss(runState.Map, out var doubleBoss))
                {
                    extraPaths = extraPaths
                        .Concat(doubleBoss.PrimaryEncounter.MapNodeAssetPaths)
                        .Concat(doubleBoss.CompanionEncounter.MapNodeAssetPaths);
                }
                else
                {
                    // Map registration normally precedes asset collection. Keep a broad fallback so a
                    // different map-generation mod cannot leave the companion icon unloaded.
                    extraPaths = extraPaths
                        .Concat(__instance.AllBossEncounters.SelectMany(encounter => encounter.MapNodeAssetPaths))
                        .Concat(DoormakerAssets.AssetPaths);
                }
            }

            __result = __result.Concat(extraPaths).Distinct().ToList();
        }
        catch (Exception ex)
        {
            Log.Error($"Failed to include extra boss map node assets: {ex}");
        }
    }

    private static void ConfigureThirdBossMapPoint(
        NMapScreen mapScreen,
        ActMap map,
        IRunState runState,
        Control points,
        NBossMapPoint thirdNode)
    {
        thirdNode.Scale = Vector2.One * 0.75f;

        if (thirdNode.GetParent() != points)
        {
            thirdNode.GetParent()?.RemoveChild(thirdNode);
            points.AddChild(thirdNode);
        }

        if (ExtraBossState.TryGetThirdBoss(map, out var data))
        {
            data.Point.PointType = MapPointType.Boss;
            RefreshThirdBossIcon(thirdNode, false);
        }

        NMapPoint? secondNode = null;
        if (MapPointDictionaryField.GetValue(mapScreen) is IDictionary dictionary &&
            map.SecondBossMapPoint != null &&
            dictionary.Contains(map.SecondBossMapPoint.coord))
        {
            secondNode = dictionary[map.SecondBossMapPoint.coord] as NMapPoint;
        }

        if (secondNode != null && map.SecondBossMapPoint != null)
        {
            thirdNode.Position = GetThirdBossMapPosition(mapScreen, secondNode);
            ExtraBossState.EnsureThirdBossLinked(map);
            EnsureThirdBossPath(mapScreen, map.SecondBossMapPoint, dataPoint: thirdNode.Point);
            if (runState.CurrentMapCoord.HasValue &&
                SameCoord(runState.CurrentMapCoord.Value, map.SecondBossMapPoint.coord))
            {
                thirdNode.State = MapPointState.Travelable;
            }
        }

        TryRefreshThirdBossVisuals(thirdNode);
    }

    private static Vector2 GetThirdBossMapPosition(NMapScreen mapScreen, NMapPoint secondNode)
    {
        var rowDistance = MathF.Abs(DistYRef(mapScreen));
        if (rowDistance <= 0f || float.IsNaN(rowDistance))
        {
            rowDistance = 180f;
        }

        return secondNode.Position + new Vector2(0f, -rowDistance);
    }

    private static void EnsureThirdBossPath(NMapScreen mapScreen, MapPoint secondPoint, MapPoint dataPoint)
    {
        if (!secondPoint.Children.Any(child => SameCoord(child.coord, dataPoint.coord)))
        {
            secondPoint.AddChildPoint(dataPoint);
        }

        var pathKey = (secondPoint.coord, dataPoint.coord);
        if (PathsField.GetValue(mapScreen) is IDictionary paths && paths.Contains(pathKey))
        {
            return;
        }

        if (MapPointDictionaryField.GetValue(mapScreen) is IDictionary dictionary &&
            dictionary.Contains(secondPoint.coord) &&
            dictionary[secondPoint.coord] is NMapPoint secondNode)
        {
            DrawPathsMethod.Invoke(mapScreen, [secondNode, secondPoint]);
        }
    }

    private static void TryRefreshThirdBossVisuals(NBossMapPoint thirdNode)
    {
        try
        {
            thirdNode.RefreshVisualsInstantly();
        }
        catch (NullReferenceException ex)
        {
            Log.Warn($"Skipped third boss map point visual refresh while node resources are incomplete: {ex.Message}");
        }
        catch (TargetInvocationException ex) when (ex.InnerException is NullReferenceException)
        {
            Log.Warn($"Skipped third boss map point color refresh while node resources are incomplete: {ex.InnerException.Message}");
        }
    }

    private static void RefreshAllRegisteredBossIcons(NMapScreen mapScreen)
    {
        try
        {
            if (MapPointDictionaryField.GetValue(mapScreen) is not IDictionary dictionary)
            {
                return;
            }

            foreach (var node in dictionary.Values.OfType<NBossMapPoint>())
            {
                RefreshRegisteredBossIcon(node, true);
                RefreshDoormakerBossIcon(node, true);
                RefreshDoubleFinalBossMapIcon(node);
            }
        }
        catch (Exception ex)
        {
            Log.Error($"Failed to refresh registered boss icons after map set: {ex}");
        }
    }

    [HarmonyPatch(typeof(SerializableActMap), nameof(SerializableActMap.FromActMap))]
    [HarmonyPostfix]
    public static void IncludeThirdBossInSerializedMap(ActMap map, ref SerializableActMap __result)
    {
        try
        {
            TryRestoreThirdBossForMap(map);
            if (!ExtraBossState.TryGetThirdBoss(map, out var data))
            {
                return;
            }

            __result.Points ??= [];
            if (!__result.Points.Any(point => SameCoord(point.Coord, data.Point.coord)))
            {
                __result.Points.Add(SerializableMapPoint.FromMapPoint(data.Point));
            }

            __result.GridWidth = Math.Max(__result.GridWidth, data.Point.coord.col + 1);
            __result.GridHeight = Math.Max(__result.GridHeight, data.Point.coord.row + 1);
            if (__result.SecondBossPoint != null)
            {
                __result.SecondBossPoint.ChildCoords ??= [];
                if (!__result.SecondBossPoint.ChildCoords.Any(coord => SameCoord(coord, data.Point.coord)))
                {
                    __result.SecondBossPoint.ChildCoords.Add(data.Point.coord);
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error($"Failed to serialize third boss map point: {ex}");
        }
    }

    private static IRunState? TryRestoreThirdBossFromCurrentRun()
    {
        try
        {
            var runState = RunManager.Instance?.DebugOnlyGetState();
            if (runState != null && ShouldHandleAct3BossMap(runState, runState.Map))
            {
                _ = MoreBossExtraModifier.TryEnsureThirdBossRegistered(runState, runState.Map);
            }

            return runState;
        }
        catch (Exception ex)
        {
            Log.Error($"Failed to restore third boss from current run: {ex}");
            return null;
        }
    }

    private static bool IsAtMapPoint(IRunState runState, MapPoint point)
    {
        try
        {
            if (runState.CurrentMapCoord.HasValue &&
                SameCoord(runState.CurrentMapCoord.Value, point.coord))
            {
                return true;
            }

            return runState.CurrentMapPoint != null &&
                   SameCoord(runState.CurrentMapPoint.coord, point.coord);
        }
        catch
        {
            return false;
        }
    }

    private static bool TryGetCurrentMapPoint(IRunState runState, out MapPoint point)
    {
        point = null!;
        try
        {
            if (runState.CurrentMapPoint != null)
            {
                point = runState.CurrentMapPoint;
                return true;
            }

            if (runState.CurrentMapCoord.HasValue &&
                runState.Map != null &&
                runState.Map.HasPoint(runState.CurrentMapCoord.Value))
            {
                point = runState.Map.GetPoint(runState.CurrentMapCoord.Value);
                return true;
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Could not resolve current map point for boss encounter lookup: {ex.Message}");
        }

        return false;
    }

    private static void TryRestoreThirdBossForMap(ActMap map)
    {
        try
        {
            var runState = RunManager.Instance?.DebugOnlyGetState();
            if (runState != null &&
                ReferenceEquals(runState.Map, map) &&
                ShouldHandleAct3BossMap(runState, map))
            {
                _ = MoreBossExtraModifier.TryEnsureThirdBossRegistered(runState, map);
            }
        }
        catch (Exception ex)
        {
            Log.Error($"Failed to restore third boss for serialized map: {ex}");
        }
    }

    [HarmonyPatch(typeof(NBossMapPoint), nameof(NBossMapPoint._Ready))]
    [HarmonyPostfix]
    public static void RefreshThirdBossIcon(NBossMapPoint __instance)
    {
        RefreshRegisteredBossIcon(__instance, false);
        RefreshThirdBossIcon(__instance, false);
        RefreshDoormakerBossIcon(__instance, false);
        RefreshDoubleFinalBossMapIcon(__instance);
    }

    [HarmonyPatch(typeof(NBossMapPoint), "RefreshColorInstantly")]
    [HarmonyPrefix]
    public static bool SkipUnsafeThirdBossColorRefresh(NBossMapPoint __instance)
    {
        RefreshDoubleFinalBossMapIconColor(__instance);
        if (!ExtraBossState.TryGetThirdBoss(__instance.Point, out _))
        {
            return true;
        }

        RefreshThirdBossColorSafely(__instance);
        return false;
    }

    private static void RefreshThirdBossIcon(NBossMapPoint mapPoint, bool refreshColor)
    {
        try
        {
            if (!ExtraBossState.TryGetThirdBoss(mapPoint.Point, out var data))
            {
                return;
            }

            if (data.Encounter.BossNodeSpineResource != null)
            {
                RefreshSpineIcon(mapPoint, data.Encounter);
            }
            else if (!string.IsNullOrEmpty(data.Encounter.BossNodePath))
            {
                UsesSpineRef(mapPoint) = false;
                if (SpineSpriteField.GetValue(mapPoint) is CanvasItem spineSprite)
                {
                    spineSprite.Visible = false;
                }

                if (DoormakerAssets.IsDoormakerBoss(data.Encounter))
                {
                    SetTexture(GetPlaceholderImage(mapPoint), DoormakerAssets.BossIconTexturePath);
                    SetTexture(GetPlaceholderOutline(mapPoint), DoormakerAssets.BossIconOutlineTexturePath);
                }
                else
                {
                    SetTexture(GetPlaceholderImage(mapPoint), data.Encounter.BossNodePath + ".png");
                    SetTexture(GetPlaceholderOutline(mapPoint), data.Encounter.BossNodePath + "_outline.png");
                }
            }

            if (refreshColor)
            {
                RefreshThirdBossColorSafely(mapPoint);
            }
        }
        catch (Exception ex)
        {
            Log.Error($"Failed to refresh third boss icon: {ex}");
        }
    }

    private static void RefreshRegisteredBossIcon(NBossMapPoint mapPoint, bool refreshColor)
    {
        try
        {
            if (!ExtraBossState.TryGetBossEncounter(mapPoint.Point, out var data))
            {
                return;
            }

            RefreshBossIcon(mapPoint, data.Encounter);

            if (refreshColor)
            {
                RefreshThirdBossColorSafely(mapPoint);
            }
        }
        catch (Exception ex)
        {
            Log.Error($"Failed to refresh registered boss icon: {ex}");
        }
    }

    private static void RefreshDoubleFinalBossMapIcon(NBossMapPoint mapPoint)
    {
        if (mapPoint.HasMeta(DoubleBossVisualDonorMeta) ||
            !ExtraBossState.TryGetDoubleFinalBoss(mapPoint.Point, out var data))
        {
            return;
        }

        if (DoubleBossMapIconVisuals.TryGetValue(mapPoint, out _))
        {
            RefreshDoubleFinalBossMapIconColor(mapPoint);
            return;
        }

        NBossMapPoint? visualDonor = null;
        Node2D? detachedCompanionVisual = null;
        var companionVisualAttached = false;
        try
        {
            if (ScreenField.GetValue(mapPoint) is not NMapScreen mapScreen ||
                !TryGetRunState(mapPoint, out var runState) ||
                SpriteContainerField.GetValue(mapPoint) is not Node2D primaryContainer)
            {
                Log.Warn("Skipped double final boss map icon because the base map point was not fully initialized.");
                return;
            }

            if (primaryContainer.GetNodeOrNull<Node2D>(DoubleBossCompanionVisualName) is { } staleVisual)
            {
                primaryContainer.RemoveChild(staleVisual);
                staleVisual.QueueFree();
            }

            visualDonor = NBossMapPoint.Create(data.Point, mapScreen, runState);
            visualDonor.Name = "MoreBakaOptionsDoubleBossVisualDonor";
            visualDonor.Visible = false;
            visualDonor.MouseFilter = Control.MouseFilterEnum.Ignore;
            visualDonor.FocusMode = Control.FocusModeEnum.None;
            visualDonor.ProcessMode = Node.ProcessModeEnum.Disabled;
            visualDonor.SetMeta(DoubleBossVisualDonorMeta, true);

            // Adding the hidden donor initializes the stock Spine/texture fields. It is never entered
            // into NMapScreen's map-point dictionary and therefore cannot become a second map button.
            mapPoint.AddChild(visualDonor);
            RefreshBossIcon(visualDonor, data.CompanionEncounter);

            if (SpriteContainerField.GetValue(visualDonor) is not Node2D companionContainer)
            {
                throw new InvalidOperationException("The stock boss map point did not expose its sprite container.");
            }

            detachedCompanionVisual = companionContainer;
            var companionImage = GetPlaceholderImage(visualDonor);
            var companionOutline = GetPlaceholderOutline(visualDonor);
            var companionMaterial = MaterialField.GetValue(visualDonor) as ShaderMaterial;
            var companionUsesSpine = UsesSpineRef(visualDonor);

            ClearRuntimeOwners(companionContainer);
            companionContainer.Name = DoubleBossCompanionVisualName;
            companionContainer.UniqueNameInOwner = false;
            // The donor lives under a hidden map point, so preserving its global transform converts
            // map-scroll coordinates into a huge local offset. Discard that transform and place the
            // visual explicitly inside the real boss point's sprite container.
            companionContainer.Reparent(primaryContainer, false);
            companionContainer.Position = new Vector2(DoubleBossIconHorizontalOffset, 0f);
            companionContainer.Rotation = 0f;
            companionContainer.Skew = 0f;
            companionContainer.Scale = Vector2.One * DoubleBossIconScale;
            companionContainer.Visible = true;
            companionVisualAttached = true;

            ApplyPrimaryDoubleBossIconLayout(mapPoint);

            var visualState = new DoubleBossMapIconVisualState(
                companionContainer,
                companionImage,
                companionOutline,
                companionMaterial,
                companionUsesSpine);
            DoubleBossMapIconVisuals.Add(mapPoint, visualState);
            RefreshDoubleFinalBossMapIconColor(mapPoint);
            Log.Info($"Showing double final boss map icons for {data.PrimaryEncounter.Id} and {data.CompanionEncounter.Id}.");
        }
        catch (Exception ex)
        {
            if (companionVisualAttached &&
                detachedCompanionVisual != null &&
                GodotObject.IsInstanceValid(detachedCompanionVisual))
            {
                detachedCompanionVisual.GetParent()?.RemoveChild(detachedCompanionVisual);
                detachedCompanionVisual.QueueFree();
            }

            Log.Warn($"Could not add the companion boss map icon; keeping the primary icon only: {ex}");
        }
        finally
        {
            if (visualDonor != null && GodotObject.IsInstanceValid(visualDonor))
            {
                visualDonor.QueueFree();
            }
        }
    }

    private static void ApplyPrimaryDoubleBossIconLayout(NBossMapPoint mapPoint)
    {
        var offset = new Vector2(-DoubleBossIconHorizontalOffset, 0f);
        ApplyDoubleBossVisualTransform(SpineSpriteField.GetValue(mapPoint) as CanvasItem, offset);
        ApplyDoubleBossVisualTransform(GetPlaceholderImage(mapPoint), offset);
        ApplyDoubleBossVisualTransform(GetPlaceholderOutline(mapPoint), offset);
    }

    private static void ApplyDoubleBossVisualTransform(CanvasItem? visual, Vector2 offset)
    {
        switch (visual)
        {
            case Node2D node2D:
                node2D.Position += offset;
                node2D.Scale *= DoubleBossIconScale;
                break;
            case Control control:
                control.Position += offset;
                control.Scale *= DoubleBossIconScale;
                break;
        }
    }

    private static void ClearRuntimeOwners(Node node)
    {
        node.Owner = null;
        node.UniqueNameInOwner = false;
        foreach (var child in node.GetChildren())
        {
            ClearRuntimeOwners(child);
        }
    }

    private static void RefreshDoubleFinalBossMapIconColor(NBossMapPoint mapPoint)
    {
        if (!DoubleBossMapIconVisuals.TryGetValue(mapPoint, out var visualState) ||
            ActField.GetValue(mapPoint) is not ActModel act)
        {
            return;
        }

        var imageColor = mapPoint.State is MapPointState.Travelable or MapPointState.Traveled
            ? act.MapTraveledColor
            : act.MapUntraveledColor;

        if (visualState.UsesSpine)
        {
            if (visualState.Material != null &&
                BlackLayerColorField.GetValue(null) is StringName blackLayerColor &&
                MapColorField.GetValue(null) is StringName mapColor)
            {
                visualState.Material.SetShaderParameter(blackLayerColor, imageColor);
                visualState.Material.SetShaderParameter(mapColor, act.MapBgColor);
            }
            else
            {
                visualState.Container.Modulate = imageColor;
            }

            return;
        }

        if (visualState.Image != null)
        {
            visualState.Image.SelfModulate = imageColor;
        }

        if (visualState.Outline != null)
        {
            visualState.Outline.SelfModulate = act.MapBgColor;
        }
    }

    private static void RefreshBossIcon(NBossMapPoint mapPoint, EncounterModel encounter)
    {
        if (encounter.BossNodeSpineResource != null)
        {
            RefreshSpineIcon(mapPoint, encounter);
            return;
        }

        if (string.IsNullOrEmpty(encounter.BossNodePath))
        {
            return;
        }

        UsesSpineRef(mapPoint) = false;
        if (SpineSpriteField.GetValue(mapPoint) is CanvasItem spineSprite)
        {
            spineSprite.Visible = false;
        }

        var imagePath = DoormakerAssets.IsDoormakerBoss(encounter)
            ? DoormakerAssets.BossIconTexturePath
            : encounter.BossNodePath + ".png";
        var outlinePath = DoormakerAssets.IsDoormakerBoss(encounter)
            ? DoormakerAssets.BossIconOutlineTexturePath
            : encounter.BossNodePath + "_outline.png";

        SetTexture(GetPlaceholderImage(mapPoint), imagePath);
        SetTexture(GetPlaceholderOutline(mapPoint), outlinePath);
    }

    private static void RefreshThirdBossColorSafely(NBossMapPoint mapPoint)
    {
        if (ActField.GetValue(mapPoint) is not ActModel act)
        {
            return;
        }

        var imageColor = mapPoint.State is MapPointState.Travelable or MapPointState.Traveled
            ? act.MapTraveledColor
            : act.MapUntraveledColor;

        if (GetPlaceholderImage(mapPoint) is { } placeholderImage)
        {
            placeholderImage.SelfModulate = imageColor;
        }

        if (GetPlaceholderOutline(mapPoint) is { } placeholderOutline)
        {
            placeholderOutline.SelfModulate = act.MapBgColor;
        }
    }

    private static void RefreshSpineIcon(NBossMapPoint mapPoint, EncounterModel encounter)
    {
        var skeletonData = encounter.BossNodeSpineResource;
        if (skeletonData == null)
        {
            return;
        }

        UsesSpineRef(mapPoint) = true;
        GetPlaceholderImage(mapPoint)?.Hide();
        GetPlaceholderOutline(mapPoint)?.Hide();

        var spineNode = SpineSpriteField.GetValue(mapPoint) as Node;
        if (spineNode is CanvasItem spineSprite)
        {
            spineSprite.Visible = true;
        }

        if (spineNode == null || AnimControllerField.GetValue(mapPoint) is not MegaSprite animController)
        {
            return;
        }

        animController.SetSkeletonDataRes(skeletonData);
        if (animController.GetNormalMaterial() is ShaderMaterial material)
        {
            MaterialField.SetValue(mapPoint, material);
        }

        // A newly swapped Spine skeleton may initialize on a later frame. The stock helper runs the
        // callback immediately when ready, or defers it safely until the animation state exists.
        spineNode.RunWhenSpineReady(
            animController,
            animationState => animationState.AddAnimation("animation", 0f, true, 0));
    }

    private static void SetTexture(TextureRect? textureRect, string path)
    {
        if (textureRect == null)
        {
            return;
        }

        var texture = PreloadManager.Cache.GetAsset<Texture2D>(path) ??
                      GD.Load<Texture2D>(path) ??
                      DoormakerAssets.LoadTexture(path);
        if (texture != null)
        {
            textureRect.Show();
            textureRect.Texture = texture;
        }
    }

    private static TextureRect? GetPlaceholderImage(NBossMapPoint mapPoint)
    {
        return PlaceholderImageRef(mapPoint) ?? mapPoint.GetNodeOrNull<TextureRect>("%PlaceholderImage");
    }

    private static TextureRect? GetPlaceholderOutline(NBossMapPoint mapPoint)
    {
        return PlaceholderOutlineRef(mapPoint) ?? mapPoint.GetNodeOrNull<TextureRect>("%PlaceholderOutline");
    }

    private static bool ShouldHandleAct3BossMap(IRunState? runState, ActMap? map)
    {
        return runState != null &&
               map != null &&
               runState.CurrentActIndex == DoormakerBossPool.TargetActIndex &&
               runState.CurrentActIndex < runState.Acts.Count &&
               ReferenceEquals(runState.Map, map) &&
               runState.Modifiers.Any(modifier =>
                   modifier is MoreBossExtraModifier or MoreBossDoormakerModifier or MoreBossDoubleFinalBossModifier);
    }

    private static bool SameCoord(MapCoord left, MapCoord right)
    {
        return left.col == right.col && left.row == right.row;
    }

    public static void RefreshDoormakerBossIcon(NBossMapPoint mapPoint, bool refreshColor)
    {
        try
        {
            if (!TryGetDoormakerEncounter(mapPoint, out var encounter) ||
                !DoormakerAssets.IsDoormakerBoss(encounter))
            {
                return;
            }

            UsesSpineRef(mapPoint) = false;
            if (SpineSpriteField.GetValue(mapPoint) is CanvasItem spineSprite)
            {
                spineSprite.Visible = false;
            }

            SetTexture(GetPlaceholderImage(mapPoint), DoormakerAssets.BossIconTexturePath);
            SetTexture(GetPlaceholderOutline(mapPoint), DoormakerAssets.BossIconOutlineTexturePath);

            if (refreshColor)
            {
                RefreshThirdBossColorSafely(mapPoint);
            }
        }
        catch (Exception ex)
        {
            Log.Error($"Failed to refresh Doormaker boss icon: {ex}");
        }
    }

    private static bool TryGetDoormakerEncounter(NBossMapPoint mapPoint, out EncounterModel? encounter)
    {
        encounter = null;
        if (ExtraBossState.TryGetThirdBoss(mapPoint.Point, out var thirdBoss))
        {
            encounter = thirdBoss.Encounter;
            return true;
        }

        if (ActField.GetValue(mapPoint) is not ActModel act)
        {
            return false;
        }

        if (TryGetRunState(mapPoint, out var runState) &&
            runState.Map != null)
        {
            if (SameCoord(runState.Map.BossMapPoint.coord, mapPoint.Point.coord))
            {
                encounter = act.BossEncounter;
                return true;
            }

            if (runState.Map.SecondBossMapPoint != null &&
                SameCoord(runState.Map.SecondBossMapPoint.coord, mapPoint.Point.coord))
            {
                encounter = act.SecondBossEncounter;
                return true;
            }
        }

        return false;
    }

    private static bool TryGetRunState(NBossMapPoint mapPoint, out IRunState runState)
    {
        runState = null!;
        var field = AccessTools.Field(typeof(NBossMapPoint), "_runState");
        if (field?.GetValue(mapPoint) is IRunState value)
        {
            runState = value;
            return true;
        }

        return false;
    }

    private sealed class DoubleBossMapIconVisualState
    {
        public DoubleBossMapIconVisualState(
            Node2D container,
            TextureRect? image,
            TextureRect? outline,
            ShaderMaterial? material,
            bool usesSpine)
        {
            Container = container;
            Image = image;
            Outline = outline;
            Material = material;
            UsesSpine = usesSpine;
        }

        public Node2D Container { get; }

        public TextureRect? Image { get; }

        public TextureRect? Outline { get; }

        public ShaderMaterial? Material { get; }

        public bool UsesSpine { get; }
    }
}
