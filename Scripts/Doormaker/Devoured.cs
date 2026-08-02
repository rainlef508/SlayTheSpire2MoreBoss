using System.Collections.Generic;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Models;

namespace MoreBakaOptions.Scripts.Doormaker;

public sealed class Devoured : AfflictionModel
{
    private static readonly CardKeyword ExhaustKeyword = CardKeyword.Exhaust;

    private bool _appliedExhaust;

    public bool AppliedExhaust
    {
        get => _appliedExhaust;
        set
        {
            AssertMutable();
            _appliedExhaust = value;
        }
    }

    protected override IEnumerable<IHoverTip> ExtraHoverTips => [HoverTipFactory.FromKeyword(ExhaustKeyword)];

    public override bool CanAfflictCardType(CardType cardType)
    {
        return cardType == CardType.Attack || cardType == CardType.Skill;
    }
}
