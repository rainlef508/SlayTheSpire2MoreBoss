using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.sts2.Core.Nodes.TopBar;

namespace Moreboss.Scripts.Patches;

[HarmonyPatch(typeof(NMapScreen), nameof(NMapScreen.SetMap))]
public static class TopBarBossIconPatches
{
    [HarmonyPostfix]
    public static void RefreshTopBarBossIconAfterMapSet(NMapScreen __instance, ActMap map)
    {
        if (map.SecondBossMapPoint == null)
        {
            return;
        }

        RefreshBossIcons(__instance.GetTree()?.Root);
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
}
