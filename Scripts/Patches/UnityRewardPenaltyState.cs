using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Combat.History;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Random;

namespace MoreBakaOptions.Scripts.Patches;

internal static class UnityRewardPenaltyState
{
    private static readonly ConditionalWeakTable<ICombatState, CombatRewardPenaltyData> CombatData = new();

    public static bool ShouldLoseRewards(ICombatState combatState, IReadOnlyList<Player> players, Player player, Rng rng)
    {
        if (players.Count <= 1)
        {
            return false;
        }

        var data = CombatData.GetOrCreateValue(combatState);
        RecordCurrentlyDeadPlayers(combatState, data);

        var deathCount = Math.Min(data.DeadPlayerKeys.Count, players.Count);
        if (deathCount <= 0)
        {
            return false;
        }

        data.EnsurePenalizedPlayers(players, deathCount, rng);
        return data.PenalizedPlayerKeys.Contains(GetPlayerKey(player));
    }

    public static void RecordPlayerDeath(ICombatState combatState, Player player)
    {
        if (!BelongsToCombat(combatState, player))
        {
            return;
        }

        var data = CombatData.GetOrCreateValue(combatState);
        data.DeadPlayerKeys.Add(GetPlayerKey(player));
    }

    public static void RecordPlayerDeath(Player player)
    {
        if (player.Creature.CombatState == null)
        {
            return;
        }

        var data = CombatData.GetOrCreateValue(player.Creature.CombatState);
        data.DeadPlayerKeys.Add(GetPlayerKey(player));
    }

    private static void RecordCurrentlyDeadPlayers(ICombatState combatState, CombatRewardPenaltyData data)
    {
        foreach (var player in combatState.Players)
        {
            if (player.Creature.IsDead)
            {
                data.DeadPlayerKeys.Add(GetPlayerKey(player));
            }
        }
    }

    private static bool BelongsToCombat(ICombatState combatState, Player player)
    {
        var playerKey = GetPlayerKey(player);
        return combatState.Players.Any(combatPlayer => GetPlayerKey(combatPlayer) == playerKey);
    }

    private static string GetPlayerKey(Player player)
    {
        return Convert.ToString(player.NetId, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
    }

    private sealed class CombatRewardPenaltyData
    {
        public readonly HashSet<string> DeadPlayerKeys = [];
        public HashSet<string> PenalizedPlayerKeys { get; private set; } = [];

        public void EnsurePenalizedPlayers(IReadOnlyList<Player> players, int count, Rng rng)
        {
            if (PenalizedPlayerKeys.Count > 0)
            {
                return;
            }

            var candidates = players
                .Select(GetPlayerKey)
                .OrderBy(key => key, StringComparer.Ordinal)
                .ToList();

            for (var i = 0; i < count && candidates.Count > 0; i++)
            {
                var selected = rng.NextItem(candidates);
                if (selected == null)
                {
                    break;
                }

                PenalizedPlayerKeys.Add(selected);
                candidates.Remove(selected);
            }
        }
    }
}

[HarmonyPatch]
public static class UnityRewardPenaltyPatches
{
    [HarmonyPatch(typeof(CombatManager), nameof(CombatManager.HandlePlayerDeath))]
    [HarmonyPrefix]
    public static void RecordHandledPlayerDeath(Player player)
    {
        UnityRewardPenaltyState.RecordPlayerDeath(player);
    }

    [HarmonyPatch(typeof(CombatHistory), nameof(CombatHistory.DamageReceived))]
    [HarmonyPostfix]
    public static void RecordFatalDamage(ICombatState combatState, DamageResult result)
    {
        var receiver = result.Receiver;
        if (result.WasTargetKilled && receiver.IsPlayer && receiver.Player != null)
        {
            UnityRewardPenaltyState.RecordPlayerDeath(combatState, receiver.Player);
        }
    }

    [HarmonyPatch(typeof(Player), nameof(Player.ReviveBeforeCombatEnd))]
    [HarmonyPrefix]
    public static void RecordDeathBeforeCombatEndRevive(Player __instance)
    {
        if (__instance.Creature.IsDead)
        {
            UnityRewardPenaltyState.RecordPlayerDeath(__instance);
        }
    }
}
