using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.Models;

namespace MoreBakaOptions.Scripts.Doormaker;

public abstract class DoormakerCardAfflictionPower<TAffliction> : PowerModel
    where TAffliction : AfflictionModel
{
    public override PowerType Type => (PowerType)1;

    public override PowerStackType StackType => (PowerStackType)2;

    public override async Task AfterApplied(Creature? applier, CardModel? cardSource)
    {
        foreach (var card in GetPlayerCards(Owner.CombatState).ToList())
        {
            await Afflict(card);
        }
    }

    public override Task AfterCardEnteredCombat(CardModel card)
    {
        return Afflict(card);
    }

    public Task AfterCardEnteredCombat(ICombatState combatState, CardModel card)
    {
        return combatState == Owner.CombatState ? Afflict(card) : Task.CompletedTask;
    }

    public override Task AfterRemoved(Creature oldOwner)
    {
        foreach (var card in GetPlayerCards(oldOwner.CombatState).ToList())
        {
            if (card.Affliction is not TAffliction affliction)
            {
                continue;
            }

            BeforeClearAffliction(card, affliction);
            CardCmd.ClearAffliction(card);
        }

        return Task.CompletedTask;
    }

    protected virtual bool ShouldAfflict(CardModel card)
    {
        return card.Affliction == null;
    }

    protected virtual void AfterAfflicted(CardModel card, TAffliction affliction)
    {
    }

    protected virtual void BeforeClearAffliction(CardModel card, TAffliction affliction)
    {
    }

    private async Task Afflict(CardModel card)
    {
        if (!ShouldAfflict(card))
        {
            return;
        }

        var affliction = await CardCmd.Afflict<TAffliction>(card, Amount);
        if (affliction != null)
        {
            AfterAfflicted(card, affliction);
        }
    }

    private static IEnumerable<CardModel> GetPlayerCards(ICombatState? combatState)
    {
        return combatState?.Players.SelectMany(player => player.PlayerCombatState?.AllCards ?? []) ?? [];
    }
}
