using System.Collections.Generic;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MoreBakaOptions.Scripts.Patches;

namespace MoreBakaOptions.Scripts.Modifiers;

public sealed class MoreBossNoExtraBossRewardsModifier : ModifierModel
{
    public override bool TryModifyRewardsLate(Player player, List<Reward> rewards, AbstractRoom? room)
    {
        if (!ExtraBossState.IsModExtraBossPoint(RunState.CurrentMapPoint))
        {
            return false;
        }

        rewards.Clear();
        return true;
    }
}
