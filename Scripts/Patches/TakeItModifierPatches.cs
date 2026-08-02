using System;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MoreBakaOptions.Scripts.Modifiers;

namespace MoreBakaOptions.Scripts.Patches;

[HarmonyPatch]
public static class TakeItModifierPatches
{
    [HarmonyPatch(typeof(EventOption), nameof(EventOption.Chosen))]
    [HarmonyPostfix]
    public static void RunTakeItAfterAncientOptionChosen(EventOption __instance, ref Task __result)
    {
        __result = RunAfterAncientOptionChosen(__result, __instance);
    }

    private static async Task RunAfterAncientOptionChosen(Task chosenTask, EventOption option)
    {
        await chosenTask;

        try
        {
            var runState = RunManager.Instance.DebugOnlyGetState();
            if (runState is null ||
                runState.CurrentActIndex is not (1 or 2) ||
                option.IsProceed ||
                runState.CurrentRoom is not EventRoom eventRoom ||
                eventRoom.LocalMutableEvent is not AncientEventModel)
            {
                return;
            }

            await MoreBakaTakeItModifier.RunForAct(runState, runState.CurrentActIndex);
        }
        catch (Exception ex)
        {
            Log.Error($"Failed to run MoreBaka take-it transfer after Ancient option: {ex}");
        }
    }
}
