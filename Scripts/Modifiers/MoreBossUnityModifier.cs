using System.Collections.Generic;
using System.Linq;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MoreBakaOptions.Scripts.Patches;

namespace MoreBakaOptions.Scripts.Modifiers;

public sealed class MoreBossUnityModifier : ModifierModel
{
    public override bool TryModifyRewardsLate(Player player, List<Reward> rewards, AbstractRoom? room)
    {
        if (RunState.Players.Count <= 1 ||
            room is not CombatRoom combatRoom ||
            ShouldLetNoExtraBossRewardsModifierHandleThisNode())
        {
            return false;
        }

        var rng = new Rng(RunState.Rng.Seed, BuildRewardPenaltyContext(room));
        if (!UnityRewardPenaltyState.ShouldLoseRewards(combatRoom.CombatState, RunState.Players, player, rng))
        {
            return false;
        }

        var parentRewardSet = rewards.Count > 0 ? rewards[0].ParentRewardSet : null;
        var goldReward = new GoldReward(1, player, false);
        if (parentRewardSet != null)
        {
            goldReward.ParentRewardSet = parentRewardSet;
        }

        rewards.Clear();
        rewards.Add(goldReward);
        return true;
    }

    private bool ShouldLetNoExtraBossRewardsModifierHandleThisNode()
    {
        return ExtraBossState.IsModExtraBossPoint(RunState.CurrentMapPoint) &&
               RunState.Modifiers.Any(modifier => modifier is MoreBossNoExtraBossRewardsModifier);
    }

    private string BuildRewardPenaltyContext(AbstractRoom room)
    {
        var coord = RunState.CurrentMapCoord;
        var col = coord?.col ?? -1;
        var row = coord?.row ?? -1;
        return $"MoreBakaOptions_unity_reward_penalty_{RunState.CurrentActIndex}_{RunState.ActFloor}_{RunState.CurrentRoomCount}_{room.Id}_{col}_{row}";
    }
}
