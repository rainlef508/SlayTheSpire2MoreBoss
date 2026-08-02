using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Runs;
using MoreBakaOptions.Scripts;

namespace MoreBakaOptions.Scripts.Modifiers;

public sealed class MoreBakaTakeItModifier : ModifierModel
{
    private const string LocTable = "modifiers";
    private const string SelectionPromptKey = "MORE_BAKA_TAKE_IT_MODIFIER.selectionPrompt";
    private static readonly ConditionalWeakTable<RunState, ActTransferCoordinator> Coordinators = new();

    public static Task RunForAct(RunState runState, int actIndex)
    {
        if (actIndex is not (1 or 2) ||
            !runState.Modifiers.Any(modifier => modifier is MoreBakaTakeItModifier) ||
            runState.Players.Count <= 1)
        {
            return Task.CompletedTask;
        }

        return Coordinators.GetValue(runState, _ => new ActTransferCoordinator()).RunOrJoin(runState, actIndex);
    }

    private static async Task RunTransfer(RunState runState, int actIndex)
    {
        var players = runState.Players
            .OrderBy(player => player.NetId)
            .ToList();
        var cardsPerPlayer = players.Count - 1;
        if (cardsPerPlayer <= 0)
        {
            return;
        }

        var selectionTasks = players
            .Select(player => SelectCardsForPlayer(runState, player, cardsPerPlayer))
            .ToList();

        var localPlayer = players.FirstOrDefault(player => player.NetId == RunManager.Instance.NetService.NetId);
        var localSelectionTask = localPlayer is null
            ? null
            : selectionTasks[players.IndexOf(localPlayer)];

        if (localSelectionTask is not null)
        {
            await localSelectionTask;
        }

        if (localPlayer is not null)
        {
            using var waitingOverlay = MoreBakaWaitingOverlay.ShowIfLocal(localPlayer);
            await Task.WhenAll(selectionTasks);
        }
        else
        {
            await Task.WhenAll(selectionTasks);
        }

        var selections = selectionTasks.Select(task => task.Result).ToList();
        var assignments = await AssignmentPlan.LoadFromHost(runState, actIndex, players, cardsPerPlayer);
        await ApplyTransfers(runState, players, selections, assignments);
    }

    private static async Task<OutgoingSelection> SelectCardsForPlayer(
        RunState runState,
        Player player,
        int requiredCount)
    {
        var selectableCards = GetSelectableCards(player, requiredCount);
        var actualSelectionCount = Math.Min(requiredCount, selectableCards.Count);
        var selectedCards = actualSelectionCount == 0
            ? []
            : selectableCards.Count == actualSelectionCount
                ? selectableCards.ToList()
                : await ChooseActualCards(player, selectableCards, actualSelectionCount);

        var orderedSelectedCards = OrderSelectedCards(selectableCards, selectedCards)
            .Select(card => TransferPick.FromDeck(card))
            .ToList();

        var defaultDefend = GetDefaultDefend(runState, player);
        while (orderedSelectedCards.Count < requiredCount)
        {
            orderedSelectedCards.Add(TransferPick.FromFallback(defaultDefend));
        }

        return new OutgoingSelection(
            player,
            orderedSelectedCards,
            selectedCards.Any(card => card.Rarity == CardRarity.Curse));
    }

    private static async Task<List<CardModel>> ChooseActualCards(
        Player player,
        IReadOnlyList<CardModel> selectableCards,
        int count)
    {
        var prefs = new CardSelectorPrefs(new LocString(LocTable, SelectionPromptKey), count)
        {
            Cancelable = false,
            RequireManualConfirmation = true,
            Comparison = CompareCards
        };

        var selected = await CardSelectCmd.FromSimpleGrid(
            new BlockingPlayerChoiceContext(),
            selectableCards,
            player,
            prefs);
        return selected.ToList();
    }

    private static List<CardModel> OrderSelectedCards(
        IReadOnlyList<CardModel> selectableCards,
        IReadOnlyList<CardModel> selectedCards)
    {
        var remainingSelections = selectedCards.ToList();
        var orderedCards = new List<CardModel>(selectedCards.Count);

        foreach (var candidate in selectableCards)
        {
            var selectedIndex = remainingSelections.FindIndex(card => ReferenceEquals(card, candidate));
            if (selectedIndex < 0)
            {
                selectedIndex = remainingSelections.FindIndex(card => card == candidate);
            }

            if (selectedIndex < 0)
            {
                continue;
            }

            orderedCards.Add(candidate);
            remainingSelections.RemoveAt(selectedIndex);
        }

        if (remainingSelections.Count > 0)
        {
            Log.Error($"MoreBaka take-it could not match {remainingSelections.Count} selected cards to the deck.");
        }

        return orderedCards;
    }

    private static List<CardModel> GetSelectableCards(Player player, int requiredCount)
    {
        var nonEternalCards = player.Deck.Cards
            .Where(card => !IsEternal(card))
            .ToList();
        var nonBasicCards = nonEternalCards
            .Where(card => !card.IsBasicStrikeOrDefend)
            .ToList();

        return nonBasicCards.Count >= requiredCount ? nonBasicCards : nonEternalCards;
    }

    private static bool IsEternal(CardModel card)
    {
        return card.Keywords.Contains(CardKeyword.Eternal);
    }

    private static CardModel GetDefaultDefend(RunState runState, Player player)
    {
        var canonicalDefend = player.Character.StartingDeck.FirstOrDefault(card =>
                card.IsBasicStrikeOrDefend && card.Tags.Contains(CardTag.Defend)) ??
            player.Character.StartingDeck.FirstOrDefault(card => card.Tags.Contains(CardTag.Defend)) ??
            player.Character.StartingDeck.FirstOrDefault(card => card.GainsBlock) ??
            player.Character.StartingDeck.First();

        return runState.CreateCard(canonicalDefend.CanonicalInstance, player);
    }

    private static async Task ApplyTransfers(
        RunState runState,
        IReadOnlyList<Player> players,
        IReadOnlyList<OutgoingSelection> selections,
        AssignmentPlan assignments)
    {
        var cardsToRemove = players.ToDictionary(player => player, _ => new List<CardModel>());
        var picksToAdd = players.ToDictionary(player => player, _ => new List<TransferPick>());

        for (var giverIndex = 0; giverIndex < selections.Count; giverIndex++)
        {
            var selection = selections[giverIndex];
            for (var pickIndex = 0; pickIndex < selection.Picks.Count; pickIndex++)
            {
                var recipientIndex = assignments.GetRecipientIndex(giverIndex, pickIndex);
                if (recipientIndex < 0 || recipientIndex >= players.Count || recipientIndex == giverIndex)
                {
                    Log.Error($"Invalid MoreBaka take-it assignment: giver={giverIndex}, pick={pickIndex}, recipient={recipientIndex}.");
                    continue;
                }

                var recipient = players[recipientIndex];
                var pick = selection.Picks[pickIndex];
                if (pick.RemoveFromDeck)
                {
                    cardsToRemove[selection.Player].Add(pick.Card);
                }

                picksToAdd[recipient].Add(pick);
            }
        }

        foreach (var cards in cardsToRemove.Values)
        {
            if (cards.Count > 0)
            {
                await CardPileCmd.RemoveFromDeck(cards, false);
            }
        }

        foreach (var (player, picks) in picksToAdd)
        {
            if (picks.Count == 0)
            {
                continue;
            }

            var cards = picks
                .Select(pick => CreateIncomingCard(runState, player, pick))
                .ToList();
            var results = await CardPileCmd.Add(cards, PileType.Deck, CardPilePosition.Bottom, null, false);
            CardCmd.PreviewCardPileAdd(results, 1.2f, CardPreviewStyle.GridLayout);
        }

        foreach (var selection in selections.Where(selection => selection.SelectedCurse))
        {
            var guilty = runState.CreateCard<Guilty>(selection.Player);
            var result = await CardPileCmd.Add(guilty, PileType.Deck, CardPilePosition.Bottom, null, false);
            CardCmd.PreviewCardPileAdd(result, 1.2f, CardPreviewStyle.GridLayout);
        }
    }

    private static CardModel CreateIncomingCard(RunState runState, Player recipient, TransferPick pick)
    {
        return pick.RemoveFromDeck
            ? CloneForRecipient(runState, recipient, pick.Card)
            : runState.CreateCard(pick.Card.CanonicalInstance, recipient);
    }

    private static CardModel CloneForRecipient(RunState runState, Player recipient, CardModel source)
    {
        return runState.LoadCard(source.ToSerializable(), recipient);
    }

    private static int CompareCards(CardModel a, CardModel b)
    {
        var rarityComparison = a.Rarity.CompareTo(b.Rarity);
        if (rarityComparison != 0)
        {
            return rarityComparison;
        }

        return string.Compare(a.Title, b.Title, StringComparison.CurrentCulture);
    }

    private static Player GetHostPlayer(RunState runState)
    {
        var hostNetId = GetHostNetId();
        return runState.Players.FirstOrDefault(player => player.NetId == hostNetId)
            ?? runState.Players.OrderBy(player => player.NetId).First();
    }

    private static ulong GetHostNetId()
    {
        var netService = RunManager.Instance.NetService;
        if (netService.Type == NetGameType.Client && netService is NetClientGameService clientService)
        {
            return clientService.HostNetId;
        }

        return netService.NetId;
    }

    private sealed class ActTransferCoordinator
    {
        private readonly Dictionary<int, Task> _tasks = [];
        private readonly object _lock = new();

        public Task RunOrJoin(RunState runState, int actIndex)
        {
            lock (_lock)
            {
                if (!_tasks.TryGetValue(actIndex, out var task))
                {
                    task = RunTransfer(runState, actIndex);
                    _tasks[actIndex] = task;
                }

                return task;
            }
        }
    }

    private sealed record OutgoingSelection(Player Player, List<TransferPick> Picks, bool SelectedCurse);

    private sealed record TransferPick(CardModel Card, bool RemoveFromDeck)
    {
        public static TransferPick FromDeck(CardModel card)
        {
            return new TransferPick(card, true);
        }

        public static TransferPick FromFallback(CardModel card)
        {
            return new TransferPick(card, false);
        }
    }

    private sealed class AssignmentPlan
    {
        private readonly int _picksPerPlayer;
        private readonly List<int> _recipientIndexes;

        private AssignmentPlan(int picksPerPlayer, List<int> recipientIndexes)
        {
            _picksPerPlayer = picksPerPlayer;
            _recipientIndexes = recipientIndexes;
        }

        public static async Task<AssignmentPlan> LoadFromHost(
            RunState runState,
            int actIndex,
            IReadOnlyList<Player> players,
            int picksPerPlayer)
        {
            var hostPlayer = GetHostPlayer(runState);
            var choiceId = RunManager.Instance.PlayerChoiceSynchronizer.ReserveChoiceId(hostPlayer);
            if (RunManager.Instance.NetService.NetId == hostPlayer.NetId)
            {
                var plan = Create(runState, actIndex, players, picksPerPlayer);
                RunManager.Instance.PlayerChoiceSynchronizer.SyncLocalChoice(
                    hostPlayer,
                    choiceId,
                    plan.ToChoiceResult());
                return plan;
            }

            var result = await RunManager.Instance.PlayerChoiceSynchronizer.WaitForRemoteChoice(hostPlayer, choiceId);
            return FromChoiceResult(result, players.Count, picksPerPlayer);
        }

        public int GetRecipientIndex(int giverIndex, int pickIndex)
        {
            var flatIndex = giverIndex * _picksPerPlayer + pickIndex;
            return flatIndex >= 0 && flatIndex < _recipientIndexes.Count ? _recipientIndexes[flatIndex] : -1;
        }

        private static AssignmentPlan Create(
            RunState runState,
            int actIndex,
            IReadOnlyList<Player> players,
            int picksPerPlayer)
        {
            var rng = new Rng(runState.Rng.Seed, $"MoreBakaOptions.TakeIt.Assignments.{actIndex}");
            var recipientIndexes = new List<int>(players.Count * picksPerPlayer);

            for (var giverIndex = 0; giverIndex < players.Count; giverIndex++)
            {
                var possibleRecipients = Enumerable.Range(0, players.Count)
                    .Where(index => index != giverIndex)
                    .ToList();
                rng.Shuffle(possibleRecipients);
                recipientIndexes.AddRange(possibleRecipients.Take(picksPerPlayer));
            }

            return new AssignmentPlan(picksPerPlayer, recipientIndexes);
        }

        private static AssignmentPlan FromChoiceResult(
            PlayerChoiceResult result,
            int playerCount,
            int picksPerPlayer)
        {
            try
            {
                var recipientIndexes = result.AsIndexes();
                var expectedCount = playerCount * picksPerPlayer;
                if (recipientIndexes.Count != expectedCount)
                {
                    return new AssignmentPlan(picksPerPlayer, Enumerable.Repeat(-1, expectedCount).ToList());
                }

                return new AssignmentPlan(picksPerPlayer, recipientIndexes);
            }
            catch
            {
                return new AssignmentPlan(picksPerPlayer, Enumerable.Repeat(-1, playerCount * picksPerPlayer).ToList());
            }
        }

        private PlayerChoiceResult ToChoiceResult()
        {
            return PlayerChoiceResult.FromIndexes(_recipientIndexes);
        }
    }
}
