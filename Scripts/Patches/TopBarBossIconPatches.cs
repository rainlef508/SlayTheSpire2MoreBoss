using System.Runtime.CompilerServices;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.sts2.Core.Nodes.TopBar;
using MoreBakaOptions.Scripts.Doormaker;

namespace MoreBakaOptions.Scripts.Patches;

[HarmonyPatch]
public static class TopBarBossIconPatches
{
    private const string SecondBossIconScenePath = "res://scenes/ui/top_bar/second_boss_icon.tscn";
    private const string ExtraBossIconNamePrefix = "MoreBakaOptionsTopBarBossIcon";
    private const float SecondaryBossIconStartX = 30f;
    private const float SecondaryBossIconStepX = 30f;
    private const float SecondaryBossIconY = 22f;

    private static readonly StringName TintColor = "tint_color";
    private static readonly ConditionalWeakTable<NTopBarBossIcon, ExtendedTopBarVisualState> ExtendedVisualStates = new();
    private static readonly AccessTools.FieldRef<NTopBarBossIcon, IRunState> RunStateRef =
        AccessTools.FieldRefAccess<NTopBarBossIcon, IRunState>("_runState");
    private static readonly AccessTools.FieldRef<NTopBarBossIcon, TextureRect> BossIconRef =
        AccessTools.FieldRefAccess<NTopBarBossIcon, TextureRect>("_bossIcon");
    private static readonly AccessTools.FieldRef<NTopBarBossIcon, TextureRect> BossIconOutlineRef =
        AccessTools.FieldRefAccess<NTopBarBossIcon, TextureRect>("_bossIconOutline");
    private static readonly AccessTools.FieldRef<NTopBarBossIcon, TextureRect> SecondBossIconRef =
        AccessTools.FieldRefAccess<NTopBarBossIcon, TextureRect>("_secondBossIcon");
    private static readonly AccessTools.FieldRef<NTopBarBossIcon, TextureRect> SecondBossIconOutlineRef =
        AccessTools.FieldRefAccess<NTopBarBossIcon, TextureRect>("_secondBossIconOutline");

    [HarmonyPatch(typeof(NMapScreen), nameof(NMapScreen.SetMap))]
    [HarmonyPostfix]
    [HarmonyPriority(Priority.Last)]
    public static void RefreshTopBarBossIconAfterMapSet(NMapScreen __instance, ActMap map)
    {
        if (map.SecondBossMapPoint == null &&
            !ExtraBossState.TryGetThirdBoss(map, out _) &&
            !ExtraBossState.TryGetDoubleFinalBoss(map, out _))
        {
            return;
        }

        RefreshBossIcons(__instance.GetTree()?.Root);
    }

    [HarmonyPatch(typeof(NTopBarBossIcon), nameof(NTopBarBossIcon.RefreshBossIcon))]
    [HarmonyPostfix]
    public static void RefreshModdedTopBarBossIcons(NTopBarBossIcon __instance)
    {
        RefreshModdedBossIconLayout(__instance);
    }

    [HarmonyPatch(typeof(NTopBarBossIcon), "OnRoomEntered")]
    [HarmonyPostfix]
    public static void RefreshModdedTopBarBossIconsAfterRoomEntered(NTopBarBossIcon __instance)
    {
        RefreshModdedBossIconLayout(__instance);
    }

    private static void RefreshModdedBossIconLayout(NTopBarBossIcon topBar)
    {
        var runState = RunStateRef(topBar);
        if (runState == null || runState.CurrentActIndex >= runState.Acts.Count)
        {
            HideCustomSlots(topBar);
            return;
        }

        if (!TryBuildExtendedBossGroups(runState, out var groups))
        {
            HideCustomSlots(topBar);
            RefreshDoormakerNativeSlots(topBar, runState.Acts[runState.CurrentActIndex]);
            return;
        }

        var visibleEncounters = GetVisibleEncounters(runState, groups);
        ApplyExtendedBossIconLayout(topBar, runState, visibleEncounters, groups);
    }

    private static bool TryBuildExtendedBossGroups(IRunState runState, out List<TopBarBossGroup> groups)
    {
        groups = [];
        var map = runState.Map;
        var hasThirdBoss = ExtraBossState.TryGetThirdBoss(map, out var thirdBoss);
        var hasDoubleFinalBoss = ExtraBossState.TryGetDoubleFinalBoss(map, out var doubleFinalBoss);
        if (!hasThirdBoss && !hasDoubleFinalBoss)
        {
            return false;
        }

        var act = runState.Acts[runState.CurrentActIndex];
        AddBossGroup(groups, map.BossMapPoint, GetRegisteredEncounter(map.BossMapPoint, act.BossEncounter));
        if (map.SecondBossMapPoint != null &&
            groups.All(group => !SamePoint(group.Point, map.SecondBossMapPoint)))
        {
            AddBossGroup(
                groups,
                map.SecondBossMapPoint,
                GetRegisteredEncounter(map.SecondBossMapPoint, act.SecondBossEncounter));
        }

        if (hasThirdBoss && groups.All(group => !SamePoint(group.Point, thirdBoss.Point)))
        {
            AddBossGroup(groups, thirdBoss.Point, thirdBoss.Encounter);
        }

        if (hasDoubleFinalBoss)
        {
            var finalGroup = groups.FirstOrDefault(group => SamePoint(group.Point, doubleFinalBoss.Point));
            if (finalGroup == null)
            {
                finalGroup = new TopBarBossGroup(doubleFinalBoss.Point, []);
                groups.Add(finalGroup);
            }

            if (finalGroup.Encounters.Count == 0)
            {
                finalGroup.Encounters.Add(doubleFinalBoss.PrimaryEncounter);
            }
            else
            {
                finalGroup.Encounters[0] = doubleFinalBoss.PrimaryEncounter;
            }

            // Do not de-duplicate this entry. A companion may intentionally be the same boss as an
            // earlier encounter, and the top bar must still represent both required fights.
            finalGroup.Encounters.Add(doubleFinalBoss.CompanionEncounter);
        }

        return groups.Any(group => group.Encounters.Count > 0);
    }

    private static EncounterModel? GetRegisteredEncounter(MapPoint? point, EncounterModel? fallback)
    {
        return point != null && ExtraBossState.TryGetBossEncounter(point, out var data)
            ? data.Encounter
            : fallback;
    }

    private static void AddBossGroup(
        ICollection<TopBarBossGroup> groups,
        MapPoint? point,
        EncounterModel? encounter)
    {
        if (point != null && encounter != null)
        {
            groups.Add(new TopBarBossGroup(point, [encounter]));
        }
    }

    private static List<EncounterModel> GetVisibleEncounters(
        IRunState runState,
        IReadOnlyList<TopBarBossGroup> groups)
    {
        if (runState.CurrentRoom?.IsVictoryRoom == true)
        {
            return [];
        }

        var firstVisibleGroup = 0;
        if (runState.CurrentMapPoint != null)
        {
            var currentGroup = groups
                .Select((group, index) => (group, index))
                .FirstOrDefault(entry => SamePoint(entry.group.Point, runState.CurrentMapPoint));
            if (currentGroup.group != null)
            {
                // Match the stock double-boss behavior: once a boss node is reached, the top bar
                // shows only the encounters that still remain after that node.
                firstVisibleGroup = currentGroup.index + 1;
            }
        }

        return groups
            .Skip(firstVisibleGroup)
            .SelectMany(group => group.Encounters)
            .ToList();
    }

    private static void ApplyExtendedBossIconLayout(
        NTopBarBossIcon topBar,
        IRunState runState,
        IReadOnlyList<EncounterModel> encounters,
        IReadOnlyList<TopBarBossGroup> groups)
    {
        var primaryIcon = BossIconRef(topBar);
        var primaryOutline = BossIconOutlineRef(topBar);
        if (primaryIcon == null || primaryOutline == null)
        {
            return;
        }

        var state = ExtendedVisualStates.GetValue(topBar, _ => new ExtendedTopBarVisualState());
        if (encounters.Count == 0)
        {
            primaryIcon.Hide();
            primaryOutline.Hide();
            SecondBossIconRef(topBar)?.Hide();
            SecondBossIconOutlineRef(topBar)?.Hide();
            state.HideAll();
            topBar.Hide();
            return;
        }

        topBar.Show();
        SetEncounterTextures(primaryIcon, primaryOutline, encounters[0]);
        primaryIcon.Show();
        primaryOutline.Show();

        var secondarySlots = new List<TopBarBossIconSlot>();
        if (encounters.Count > 1)
        {
            var stockSecondSlot = EnsureStockSecondBossSlot(topBar, primaryIcon);
            if (stockSecondSlot != null)
            {
                secondarySlots.Add(stockSecondSlot);
            }
        }

        var requiredCustomSlotCount = Math.Max(0, encounters.Count - 2);
        EnsureCustomSlots(state, primaryIcon, requiredCustomSlotCount);
        secondarySlots.AddRange(state.Slots.Take(requiredCustomSlotCount));

        for (var index = 0; index < secondarySlots.Count; index++)
        {
            var slot = secondarySlots[index];
            slot.Icon.Position = new Vector2(
                SecondaryBossIconStartX + SecondaryBossIconStepX * index,
                SecondaryBossIconY);
            SetEncounterTextures(slot.Icon, slot.Outline, encounters[index + 1]);
            slot.Show();
        }

        SecondBossIconRef(topBar)?.SetVisible(encounters.Count > 1);
        SecondBossIconOutlineRef(topBar)?.SetVisible(encounters.Count > 1);
        for (var index = requiredCustomSlotCount; index < state.Slots.Count; index++)
        {
            state.Slots[index].Hide();
        }

        RefreshSecondarySlotColors(runState, groups, secondarySlots);
    }

    private static TopBarBossIconSlot? EnsureStockSecondBossSlot(
        NTopBarBossIcon topBar,
        TextureRect primaryIcon)
    {
        var icon = SecondBossIconRef(topBar);
        var outline = SecondBossIconOutlineRef(topBar);
        if (icon != null && outline != null)
        {
            return new TopBarBossIconSlot(icon, outline);
        }

        var slot = CreateSecondaryBossSlot(primaryIcon, "MoreBakaOptionsStockSecondBossIcon");
        if (slot == null)
        {
            return null;
        }

        SecondBossIconRef(topBar) = slot.Icon;
        SecondBossIconOutlineRef(topBar) = slot.Outline;
        return slot;
    }

    private static void EnsureCustomSlots(
        ExtendedTopBarVisualState state,
        TextureRect primaryIcon,
        int requiredCount)
    {
        while (state.Slots.Count < requiredCount)
        {
            var slot = CreateSecondaryBossSlot(
                primaryIcon,
                $"{ExtraBossIconNamePrefix}{state.Slots.Count + 3}");
            if (slot == null)
            {
                return;
            }

            state.Slots.Add(slot);
        }
    }

    private static TopBarBossIconSlot? CreateSecondaryBossSlot(TextureRect primaryIcon, string name)
    {
        try
        {
            var scene = GD.Load<PackedScene>(SecondBossIconScenePath);
            var icon = scene?.Instantiate<TextureRect>();
            var outline = icon?.GetNodeOrNull<TextureRect>("%Outline");
            if (icon == null || outline == null)
            {
                icon?.QueueFree();
                Log.Warn("Could not instantiate the stock secondary boss icon for the extended top bar.");
                return null;
            }

            icon.Name = name;
            icon.MouseFilter = Control.MouseFilterEnum.Ignore;
            outline.MouseFilter = Control.MouseFilterEnum.Ignore;
            primaryIcon.AddChildSafely(icon);
            return new TopBarBossIconSlot(icon, outline);
        }
        catch (Exception ex)
        {
            Log.Warn($"Could not create an extended top-bar boss icon: {ex}");
            return null;
        }
    }

    private static void RefreshSecondarySlotColors(
        IRunState runState,
        IReadOnlyList<TopBarBossGroup> groups,
        IEnumerable<TopBarBossIconSlot> slots)
    {
        var act = runState.Acts[runState.CurrentActIndex];
        var hasReachedBossChain = runState.CurrentMapPoint != null &&
                                  groups.Any(group => SamePoint(group.Point, runState.CurrentMapPoint));
        var color = hasReachedBossChain ? act.MapTraveledColor : act.MapUntraveledColor;
        var tint = new Vector3(color.R, color.G, color.B);

        foreach (var slot in slots)
        {
            if (slot.Icon.Material is ShaderMaterial iconMaterial)
            {
                iconMaterial.SetShaderParameter(TintColor, tint);
            }

            if (slot.Outline.Material is ShaderMaterial outlineMaterial)
            {
                outlineMaterial.SetShaderParameter(TintColor, tint);
            }
        }
    }

    private static void RefreshDoormakerNativeSlots(NTopBarBossIcon topBar, ActModel act)
    {
        if (DoormakerAssets.IsDoormakerBoss(act.BossEncounter))
        {
            SetTexture(BossIconRef(topBar), DoormakerAssets.BossIconTexturePath);
            SetTexture(BossIconOutlineRef(topBar), DoormakerAssets.BossIconOutlineTexturePath);
        }

        if (DoormakerAssets.IsDoormakerBoss(act.SecondBossEncounter))
        {
            SetTexture(SecondBossIconRef(topBar), DoormakerAssets.BossIconTexturePath);
            SetTexture(SecondBossIconOutlineRef(topBar), DoormakerAssets.BossIconOutlineTexturePath);
        }
    }

    private static void SetEncounterTextures(
        TextureRect icon,
        TextureRect? outline,
        EncounterModel encounter)
    {
        var iconPath = DoormakerAssets.IsDoormakerBoss(encounter)
            ? DoormakerAssets.BossIconTexturePath
            : ImageHelper.GetRoomIconPath(MapPointType.Boss, RoomType.Boss, encounter.Id);
        var outlinePath = DoormakerAssets.IsDoormakerBoss(encounter)
            ? DoormakerAssets.BossIconOutlineTexturePath
            : ImageHelper.GetRoomIconOutlinePath(MapPointType.Boss, RoomType.Boss, encounter.Id);
        SetTexture(icon, iconPath);
        SetTexture(outline, outlinePath);
    }

    private static void RefreshBossIcons(Node? node)
    {
        if (node == null)
        {
            return;
        }

        if (node is NTopBarBossIcon bossIcon)
        {
            bossIcon.RefreshBossIcon();
        }

        foreach (var child in node.GetChildren())
        {
            RefreshBossIcons(child);
        }
    }

    private static void HideCustomSlots(NTopBarBossIcon topBar)
    {
        if (ExtendedVisualStates.TryGetValue(topBar, out var state))
        {
            state.HideAll();
        }
    }

    private static bool SamePoint(MapPoint? left, MapPoint? right)
    {
        return left != null &&
               right != null &&
               (ReferenceEquals(left, right) ||
                left.coord.col == right.coord.col && left.coord.row == right.coord.row);
    }

    private static void SetTexture(TextureRect? textureRect, string? path)
    {
        if (textureRect == null || string.IsNullOrEmpty(path))
        {
            return;
        }

        var texture = PreloadManager.Cache.GetAsset<Texture2D>(path) ?? GD.Load<Texture2D>(path);
        if (texture != null)
        {
            textureRect.Texture = texture;
            textureRect.Show();
        }
    }

    private sealed class TopBarBossGroup
    {
        public TopBarBossGroup(MapPoint point, List<EncounterModel> encounters)
        {
            Point = point;
            Encounters = encounters;
        }

        public MapPoint Point { get; }

        public List<EncounterModel> Encounters { get; }
    }

    private sealed class TopBarBossIconSlot
    {
        public TopBarBossIconSlot(TextureRect icon, TextureRect outline)
        {
            Icon = icon;
            Outline = outline;
        }

        public TextureRect Icon { get; }

        public TextureRect Outline { get; }

        public void Show()
        {
            Icon.Show();
            Outline.Show();
        }

        public void Hide()
        {
            Icon.Hide();
            Outline.Hide();
        }
    }

    private sealed class ExtendedTopBarVisualState
    {
        public List<TopBarBossIconSlot> Slots { get; } = [];

        public void HideAll()
        {
            foreach (var slot in Slots)
            {
                slot.Hide();
            }
        }
    }
}
