using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Afflictions;
using MegaCrit.Sts2.Core.Models.Powers;
using MoreBakaOptions.Scripts.Doormaker;

namespace MoreBakaOptions.Scripts.Patches;

/// <summary>
/// A card has only one native Affliction slot. When Queen and Doormaker share a combat, Bound would
/// otherwise be rejected while Weighted or Devoured occupies that slot. Temporarily suspend the
/// Doormaker affliction while Bound is active, preserve its gameplay effect, then restore it.
/// </summary>
[HarmonyPatch]
public static class DoormakerQueenCompatibilityPatches
{
    private static readonly CardKeyword ExhaustKeyword = CardKeyword.Exhaust;
    private static readonly ConditionalWeakTable<ChainsOfBindingPower, SuspendedCardState> SuspendedCards = new();

    [HarmonyPatch(typeof(ChainsOfBindingPower), nameof(ChainsOfBindingPower.AfterCardDrawn))]
    [HarmonyPrefix]
    private static void SuspendDoormakerAfflictionBeforeBinding(
        ChainsOfBindingPower __instance,
        CardModel card,
        out SuspendedDoormakerAffliction? __state)
    {
        __state = null;
        if (!ReferenceEquals(card.Owner, __instance.Owner.Player) ||
            __instance.CombatState.CurrentSide != __instance.Owner.Side)
        {
            return;
        }

        var sourcePower = FindSourcePower(__instance, card.Affliction);
        if (sourcePower == null || card.Affliction is not (Weighted or Devoured))
        {
            return;
        }

        __state = new SuspendedDoormakerAffliction(
            sourcePower,
            card.Affliction.Amount,
            card.Affliction is Devoured { AppliedExhaust: true });
        CardCmd.ClearAffliction(card);
    }

    [HarmonyPatch(typeof(ChainsOfBindingPower), nameof(ChainsOfBindingPower.AfterCardDrawn))]
    [HarmonyPostfix]
    private static void FinishDoormakerAfflictionSuspension(
        ChainsOfBindingPower __instance,
        CardModel card,
        SuspendedDoormakerAffliction? __state,
        ref Task __result)
    {
        if (__state != null)
        {
            __result = TrackBindingOrRestore(__result, __instance, card, __state);
        }
    }

    [HarmonyPatch(typeof(ChainsOfBindingPower), nameof(ChainsOfBindingPower.BeforeCardPlayed))]
    [HarmonyPostfix]
    private static void PreserveWeightedEnergyLoss(
        ChainsOfBindingPower __instance,
        CardPlay cardPlay,
        ref Task __result)
    {
        if (SuspendedCards.TryGetValue(__instance, out var state) &&
            state.Cards.TryGetValue(cardPlay.Card, out var suspension) &&
            suspension.SourcePower is GraspPower)
        {
            __result = LoseSuspendedWeightedEnergy(__result, cardPlay.Card, suspension.Amount);
        }
    }

    [HarmonyPatch(typeof(ChainsOfBindingPower), nameof(ChainsOfBindingPower.BeforeSideTurnEnd))]
    [HarmonyPostfix]
    private static void RestoreDoormakerAfflictionsAfterBoundClears(
        ChainsOfBindingPower __instance,
        IEnumerable<Creature> participants,
        ref Task __result)
    {
        if (participants.Contains(__instance.Owner) &&
            SuspendedCards.TryGetValue(__instance, out var state) &&
            state.Cards.Count > 0)
        {
            __result = RestoreAfterTurnEnd(__result, state);
        }
    }

    private static PowerModel? FindSourcePower(
        ChainsOfBindingPower bindingPower,
        AfflictionModel? affliction)
    {
        var enemyPowers = bindingPower.CombatState.Enemies.SelectMany(enemy => enemy.Powers);
        return affliction switch
        {
            Weighted => enemyPowers.OfType<GraspPower>().FirstOrDefault(),
            Devoured => enemyPowers.OfType<HungerPower>().FirstOrDefault(),
            _ => null
        };
    }

    private static async Task TrackBindingOrRestore(
        Task bindingTask,
        ChainsOfBindingPower bindingPower,
        CardModel card,
        SuspendedDoormakerAffliction suspension)
    {
        try
        {
            await bindingTask;
        }
        catch
        {
            await RestoreSuspendedAffliction(card, suspension);
            throw;
        }

        if (card.Affliction is Bound)
        {
            var state = SuspendedCards.GetValue(bindingPower, _ => new SuspendedCardState());
            state.Cards[card] = suspension;
            return;
        }

        // Queen may decline to bind because her per-turn quota is already filled. In that case the
        // temporary suspension must be invisible and the Doormaker affliction returns immediately.
        await RestoreSuspendedAffliction(card, suspension);
    }

    private static async Task LoseSuspendedWeightedEnergy(
        Task bindingTask,
        CardModel card,
        int amount)
    {
        await bindingTask;
        await PlayerCmd.LoseEnergy(amount, card.Owner);
    }

    private static async Task RestoreAfterTurnEnd(Task turnEndTask, SuspendedCardState state)
    {
        await turnEndTask;
        var cards = state.Cards.ToList();
        state.Cards.Clear();
        foreach (var (card, suspension) in cards)
        {
            await RestoreSuspendedAffliction(card, suspension);
        }
    }

    private static async Task RestoreSuspendedAffliction(
        CardModel card,
        SuspendedDoormakerAffliction suspension)
    {
        try
        {
            if (!IsPowerActive(suspension.SourcePower) || card.Affliction != null)
            {
                ClearRetainedExhaust(card, suspension);
                return;
            }

            switch (suspension.SourcePower)
            {
                case GraspPower:
                    await CardCmd.Afflict<Weighted>(card, suspension.Amount);
                    break;
                case HungerPower:
                    await RestoreDevoured(card, suspension);
                    break;
            }
        }
        catch (Exception ex)
        {
            ClearRetainedExhaust(card, suspension);
            Log.Warn($"Could not restore a Doormaker card affliction after Queen's Bound expired: {ex}");
        }
    }

    private static async Task RestoreDevoured(
        CardModel card,
        SuspendedDoormakerAffliction suspension)
    {
        // Devoured itself owns the Exhaust keyword only when AppliedExhaust is true. Remove and
        // reapply that keyword around restoration so the new affliction keeps the same ownership.
        ClearRetainedExhaust(card, suspension);
        var devoured = await CardCmd.Afflict<Devoured>(card, suspension.Amount);
        if (devoured != null && !card.Keywords.Contains(ExhaustKeyword))
        {
            CardCmd.ApplyKeyword(card, ExhaustKeyword);
            devoured.AppliedExhaust = true;
        }
    }

    private static void ClearRetainedExhaust(
        CardModel card,
        SuspendedDoormakerAffliction suspension)
    {
        if (suspension.RetainedExhaust && card.Keywords.Contains(ExhaustKeyword))
        {
            CardCmd.RemoveKeyword(card, ExhaustKeyword);
        }
    }

    private static bool IsPowerActive(PowerModel power)
    {
        return power.Owner.Powers.Any(candidate => ReferenceEquals(candidate, power));
    }

    private sealed record SuspendedDoormakerAffliction(
        PowerModel SourcePower,
        int Amount,
        bool RetainedExhaust);

    private sealed class SuspendedCardState
    {
        public Dictionary<CardModel, SuspendedDoormakerAffliction> Cards { get; } =
            new(ReferenceEqualityComparer.Instance);
    }
}
