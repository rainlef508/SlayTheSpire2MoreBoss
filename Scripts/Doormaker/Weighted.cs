using System.Collections.Generic;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Models;

namespace MoreBakaOptions.Scripts.Doormaker;

public sealed class Weighted : AfflictionModel
{
    public override bool HasExtraCardText => true;

    protected override IEnumerable<IHoverTip> ExtraHoverTips => [HoverTipFactory.ForEnergy(Card)];

    public override Task OnPlay(PlayerChoiceContext choiceContext, Creature? target)
    {
        return PlayerCmd.LoseEnergy(Amount, Card.Owner);
    }
}
