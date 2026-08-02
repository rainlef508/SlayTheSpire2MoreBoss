using System.Collections.Generic;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Models;

namespace MoreBakaOptions.Scripts.Doormaker;

public sealed class HungerPower : DoormakerCardAfflictionPower<Devoured>
{
    private static readonly CardKeyword ExhaustKeyword = CardKeyword.Exhaust;

    protected override IEnumerable<IHoverTip> ExtraHoverTips => HoverTipFactory.FromAffliction<Devoured>(Amount);

    protected override bool ShouldAfflict(CardModel card)
    {
        return base.ShouldAfflict(card) &&
               (card.Type == CardType.Attack || card.Type == CardType.Skill);
    }

    protected override void AfterAfflicted(CardModel card, Devoured affliction)
    {
        if (card.Keywords.Contains(ExhaustKeyword))
        {
            return;
        }

        CardCmd.ApplyKeyword(card, ExhaustKeyword);
        affliction.AppliedExhaust = true;
    }

    protected override void BeforeClearAffliction(CardModel card, Devoured affliction)
    {
        if (affliction.AppliedExhaust)
        {
            CardCmd.RemoveKeyword(card, ExhaustKeyword);
        }
    }
}
