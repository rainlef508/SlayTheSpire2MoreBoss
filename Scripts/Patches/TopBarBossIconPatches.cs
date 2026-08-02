using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.sts2.Core.Nodes.TopBar;
using MoreBakaOptions.Scripts.Doormaker;

namespace MoreBakaOptions.Scripts.Patches;

[HarmonyPatch]
public static class TopBarBossIconPatches
{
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
    public static void RefreshTopBarBossIconAfterMapSet(NMapScreen __instance, ActMap map)
    {
        if (map.SecondBossMapPoint == null)
        {
            return;
        }

        RefreshBossIcons(__instance.GetTree()?.Root);
    }

    [HarmonyPatch(typeof(NTopBarBossIcon), nameof(NTopBarBossIcon.RefreshBossIcon))]
    [HarmonyPostfix]
    public static void RefreshDoormakerTopBarIcon(NTopBarBossIcon __instance)
    {
        var runState = RunStateRef(__instance);
        if (runState == null ||
            runState.CurrentActIndex >= runState.Acts.Count)
        {
            return;
        }

        var act = runState.Acts[runState.CurrentActIndex];
        if (DoormakerAssets.IsDoormakerBoss(act.BossEncounter))
        {
            SetTexture(BossIconRef(__instance), DoormakerAssets.BossIconTexturePath);
            SetTexture(BossIconOutlineRef(__instance), DoormakerAssets.BossIconOutlineTexturePath);
        }

        if (DoormakerAssets.IsDoormakerBoss(act.SecondBossEncounter))
        {
            SetTexture(SecondBossIconRef(__instance), DoormakerAssets.BossIconTexturePath);
            SetTexture(SecondBossIconOutlineRef(__instance), DoormakerAssets.BossIconOutlineTexturePath);
        }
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

    private static void SetTexture(TextureRect? textureRect, string path)
    {
        if (textureRect == null)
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
}
