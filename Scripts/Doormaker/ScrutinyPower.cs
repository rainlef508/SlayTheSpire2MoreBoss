using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.Models;

namespace MoreBakaOptions.Scripts.Doormaker;

public sealed class ScrutinyPower : PowerModel
{
    public override PowerType Type => (PowerType)1;

    public override PowerStackType StackType => (PowerStackType)2;

    public override bool ShouldDraw(Player player, bool naturalDraw)
    {
        if (naturalDraw)
        {
            return true;
        }

        Flash();
        return false;
    }
}
