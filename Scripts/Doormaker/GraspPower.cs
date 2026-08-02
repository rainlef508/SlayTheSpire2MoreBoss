using System.Collections.Generic;
using MegaCrit.Sts2.Core.HoverTips;

namespace MoreBakaOptions.Scripts.Doormaker;

public sealed class GraspPower : DoormakerCardAfflictionPower<Weighted>
{
    protected override IEnumerable<IHoverTip> ExtraHoverTips => [HoverTipFactory.ForEnergy(this)];
}
