using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Runs;
using MoreBakaOptions.Scripts;

namespace MoreBakaOptions.Scripts.Modifiers;

public sealed class MoreBakaSealedDraftModifier : ModifierModel
{
    private const int DefaultPackSize = 30;
    private const int DefaultCardsToDraft = 10;
    private const int DefaultInitialUpgradedCards = 5;
    private const string LocTable = "modifiers";
    private const string SelectionPromptKey = "MORE_BAKA_SEALED_DRAFT_MODIFIER.selectionPrompt";
    private static readonly ConditionalWeakTable<RunState, DraftCoordinator> Drafts = new();

    public override bool ClearsPlayerDeck => true;

    public override Func<Task> GenerateNeowOption(EventModel eventModel)
    {
        var owner = eventModel.Owner;
        return owner is null ? () => Task.CompletedTask : () => RunOrJoinDraft(owner);
    }

    private static Task RunOrJoinDraft(Player owner)
    {
        if (owner.RunState is not RunState runState)
        {
            Log.Error("MoreBaka sealed draft could not start because the player's run state is not a RunState.");
            return Task.CompletedTask;
        }

        return Drafts.GetValue(runState, _ => new DraftCoordinator()).RunOrJoin(runState);
    }

    private sealed class DraftCoordinator
    {
        private readonly object _lock = new();
        private Task? _task;

        public Task RunOrJoin(RunState runState)
        {
            lock (_lock)
            {
                _task ??= RunDraft(runState);
                return _task;
            }
        }
    }

    private static async Task RunDraft(RunState runState)
    {
        var players = runState.Players
            .OrderBy(player => player.NetId)
            .ToList();

        if (players.Count == 0)
        {
            return;
        }

        var draftState = new DraftState(runState, players);
        draftState.Settings = await DraftSettings.LoadFromHost(runState);
        draftState.InitializePacks();

        await Task.WhenAll(players.Select((_, index) => ProcessPlayerQueue(draftState, index)));

        RemovePandorasBox(runState);
    }

    private static async Task ProcessPlayerQueue(DraftState draftState, int playerIndex)
    {
        var playerState = draftState.PlayerStates[playerIndex];

        while (true)
        {
            var pack = await draftState.WaitForNextPack(playerIndex);
            if (pack is null)
            {
                return;
            }

            var selectedCard = await ChooseCard(playerState.Player, pack);
            if (selectedCard is null)
            {
                Log.Error($"MoreBaka sealed draft received no selected card for player {playerState.Player.NetId}.");
                continue;
            }

            var deckCard = CreateDeckCard(draftState.RunState, playerState.Player, selectedCard);
            if (draftState.FinishPick(playerIndex, pack, selectedCard, deckCard))
            {
                await AddDraftCardToDeck(deckCard);
            }
        }
    }

    private static async Task AddDraftCardToDeck(CardModel deckCard)
    {
        await CardPileCmd.Add(deckCard, PileType.Deck, CardPilePosition.Bottom, null, false);
    }

    private static async Task<CardModel?> ChooseCard(Player player, DraftPack pack)
    {
        var prefs = new CardSelectorPrefs(new LocString(LocTable, SelectionPromptKey), 1)
        {
            Cancelable = false,
            RequireManualConfirmation = true,
            Comparison = CompareCards
        };

        var selectedCards = (await CardSelectCmd.FromSimpleGridForRewards(
            new BlockingPlayerChoiceContext(),
            pack.Cards.ToList(),
            player,
            prefs)).ToList();

        if (selectedCards.Count != 1)
        {
            Log.Error($"MoreBaka sealed draft expected exactly 1 selected card, got {selectedCards.Count}.");
        }

        return selectedCards.FirstOrDefault();
    }

    private static CardModel CreateDeckCard(RunState runState, Player owner, CardModel source)
    {
        var deckCard = runState.CreateCard(source.CanonicalInstance, owner);
        for (var i = 0; i < source.CurrentUpgradeLevel && deckCard.IsUpgradable; i++)
        {
            deckCard.UpgradeInternal();
        }

        return deckCard;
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

    private static void RemovePandorasBox(RunState runState)
    {
        foreach (var player in runState.Players)
        {
            player.RelicGrabBag.Remove(ModelDb.Relic<PandorasBox>());
        }

        runState.SharedRelicGrabBag.Remove(ModelDb.Relic<PandorasBox>());
    }

    private sealed record DraftSettings(int PackSize, int CardsToDraft, int InitialUpgradedCards)
    {
        public static DraftSettings Default { get; } = Create(
            DefaultPackSize,
            DefaultCardsToDraft,
            DefaultInitialUpgradedCards);

        public static async Task<DraftSettings> LoadFromHost(RunState runState)
        {
            var hostPlayer = GetHostPlayer(runState);
            var netService = RunManager.Instance.NetService;

            if (runState.Players.Count <= 1 ||
                netService.Type is NetGameType.None or NetGameType.Singleplayer or NetGameType.Replay)
            {
                return FromLocalConfig();
            }

            var choiceId = RunManager.Instance.PlayerChoiceSynchronizer.ReserveChoiceId(hostPlayer);
            if (netService.NetId == hostPlayer.NetId)
            {
                var settings = FromLocalConfig();
                RunManager.Instance.PlayerChoiceSynchronizer.SyncLocalChoice(
                    hostPlayer,
                    choiceId,
                    settings.ToChoiceResult());
                return settings;
            }

            var result = await RunManager.Instance.PlayerChoiceSynchronizer.WaitForRemoteChoice(hostPlayer, choiceId);
            return FromChoiceResult(result);
        }

        private static DraftSettings FromLocalConfig()
        {
            return Create(
                ReadConfigInt(ModConfigBridge.SealedDraftPackSizeKey, DefaultPackSize),
                ReadConfigInt(ModConfigBridge.SealedDraftCardsToDraftKey, DefaultCardsToDraft),
                ReadConfigInt(ModConfigBridge.SealedDraftInitialUpgradesKey, DefaultInitialUpgradedCards));
        }

        private static DraftSettings FromChoiceResult(PlayerChoiceResult result)
        {
            try
            {
                var values = result.AsIndexes();
                if (values.Count < 3)
                {
                    return Default;
                }

                return Create(values[0], values[1], values[2]);
            }
            catch
            {
                return Default;
            }
        }

        private PlayerChoiceResult ToChoiceResult()
        {
            return PlayerChoiceResult.FromIndexes([PackSize, CardsToDraft, InitialUpgradedCards]);
        }

        private static DraftSettings Create(int packSize, int cardsToDraft, int initialUpgradedCards)
        {
            var clampedPackSize = Math.Max(1, packSize);
            var clampedCardsToDraft = Math.Clamp(cardsToDraft, 1, clampedPackSize);
            var clampedInitialUpgradedCards = Math.Clamp(initialUpgradedCards, 0, clampedPackSize);
            return new DraftSettings(clampedPackSize, clampedCardsToDraft, clampedInitialUpgradedCards);
        }

        private static int ReadConfigInt(string key, int fallback)
        {
            var value = ModConfigBridge.GetValue<float>(key, fallback);
            return Convert.ToInt32(MathF.Round(value));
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
    }

    private sealed class DraftState
    {
        private readonly object _lock = new();
        private readonly List<DraftPack> _packs = [];
        private bool _isComplete;

        public DraftState(RunState runState, IReadOnlyList<Player> players)
        {
            RunState = runState;
            PlayerStates = players.Select(player => new DraftPlayerState(player)).ToList();
        }

        public RunState RunState { get; }
        public DraftSettings Settings { get; set; } = DraftSettings.Default;
        public IReadOnlyList<DraftPlayerState> PlayerStates { get; }

        public void InitializePacks()
        {
            var signals = new List<TaskCompletionSource>();
            for (var i = 0; i < PlayerStates.Count; i++)
            {
                var pack = new DraftPack(i, CreatePack(PlayerStates[i].Player, i));
                _packs.Add(pack);
                EnqueuePackLocked(i, pack, signals);
            }

            SignalWaiters(signals);
        }

        public async Task<DraftPack?> WaitForNextPack(int playerIndex)
        {
            while (true)
            {
                Task? waitTask = null;
                DraftPack? pack = null;
                var shouldStop = false;
                var signals = new List<TaskCompletionSource>();

                lock (_lock)
                {
                    if (_isComplete)
                    {
                        return null;
                    }

                    if (PlayerStates[playerIndex].DeckCards.Count >= Settings.CardsToDraft)
                    {
                        ForwardPendingPacksLocked(playerIndex, signals);
                        shouldStop = true;
                    }
                    else
                    {
                        pack = DequeuePackLocked(playerIndex);
                        if (pack is null)
                        {
                            waitTask = PlayerStates[playerIndex].CreateOrGetWaitTask();
                        }
                    }
                }

                SignalWaiters(signals);

                if (shouldStop)
                {
                    return null;
                }

                if (pack is not null)
                {
                    return pack;
                }

                if (waitTask is null)
                {
                    return null;
                }

                using var waitingOverlay = MoreBakaWaitingOverlay.ShowIfLocal(PlayerStates[playerIndex].Player);
                await waitTask;
            }
        }

        public bool FinishPick(int playerIndex, DraftPack pack, CardModel selectedCard, CardModel deckCard)
        {
            var signals = new List<TaskCompletionSource>();
            var isCompleteAfterPick = false;

            lock (_lock)
            {
                var selectedIndex = pack.Cards.FindIndex(result => ReferenceEquals(result.Card, selectedCard));
                if (selectedIndex < 0)
                {
                    selectedIndex = pack.Cards.FindIndex(result => result.Card == selectedCard);
                }

                if (selectedIndex < 0)
                {
                    Log.Error($"MoreBaka sealed draft could not find selected card {selectedCard.Id} in pack {pack.Id}.");
                    return false;
                }

                pack.Cards.RemoveAt(selectedIndex);
                pack.PickCount++;
                PlayerStates[playerIndex].DeckCards.Add(deckCard);

                if (PlayerStates[playerIndex].DeckCards.Count >= Settings.CardsToDraft)
                {
                    ForwardPendingPacksLocked(playerIndex, signals);
                }

                if (PlayerStates.All(player => player.DeckCards.Count >= Settings.CardsToDraft))
                {
                    CompleteLocked(signals);
                    isCompleteAfterPick = true;
                }

                if (!isCompleteAfterPick)
                {
                    var nextPlayerIndex = FindNextPlayerIndex(playerIndex);
                    if (nextPlayerIndex >= 0 && pack.Cards.Count > 0)
                    {
                        EnqueuePackLocked(nextPlayerIndex, pack, signals);
                    }
                }
            }

            SignalWaiters(signals);
            return true;
        }

        private void ForwardPendingPacksLocked(int playerIndex, List<TaskCompletionSource> signals)
        {
            var pendingPacks = PlayerStates[playerIndex].PendingPacks.ToList();
            PlayerStates[playerIndex].PendingPacks.Clear();

            foreach (var pendingPack in pendingPacks)
            {
                var nextPlayerIndex = FindNextPlayerIndex(playerIndex);
                if (nextPlayerIndex < 0 || pendingPack.Cards.Count == 0)
                {
                    continue;
                }

                EnqueuePackLocked(nextPlayerIndex, pendingPack, signals);
            }
        }

        private List<CardCreationResult> CreatePack(Player player, int packId)
        {
            var options = new CardCreationOptions(
                    [player.Character.CardPool],
                    CardCreationSource.Other,
                    CardRarityOddsType.RegularEncounter,
                    null)
                .WithFlags(CardCreationFlags.IsCardReward | CardCreationFlags.ForceRarityOddsChange | CardCreationFlags.NoUpgradeRoll)
                .WithRngOverride(new Rng(RunState.Rng.Seed, $"MoreBakaOptions.SealedDraft.Pack.{packId}.{player.NetId}"));

            var cards = CardFactory.CreateForReward(player, Settings.PackSize, options).ToList();
            UpgradeInitialCards(cards, new Rng(RunState.Rng.Seed, $"MoreBakaOptions.SealedDraft.Upgrades.{packId}.{player.NetId}"));
            return cards;
        }

        private void UpgradeInitialCards(IReadOnlyList<CardCreationResult> cards, Rng rng)
        {
            var upgradableCards = cards
                .Select(result => result.Card)
                .Where(card => card.IsUpgradable && !card.IsUpgraded)
                .ToList();

            rng.Shuffle(upgradableCards);

            foreach (var card in upgradableCards.Take(Settings.InitialUpgradedCards))
            {
                card.UpgradeInternal();
            }
        }

        private DraftPack? DequeuePackLocked(int playerIndex)
        {
            var pendingPacks = PlayerStates[playerIndex].PendingPacks;
            if (pendingPacks.Count == 0)
            {
                return null;
            }

            var pack = pendingPacks[0];
            pendingPacks.RemoveAt(0);
            return pack;
        }

        private void EnqueuePackLocked(int playerIndex, DraftPack pack, List<TaskCompletionSource> signals)
        {
            var pendingPacks = PlayerStates[playerIndex].PendingPacks;
            pendingPacks.Add(pack);
            pendingPacks.Sort(ComparePacks);
            PlayerStates[playerIndex].TakeWaiter(signals);
        }

        private int FindNextPlayerIndex(int playerIndex)
        {
            for (var offset = 1; offset <= PlayerStates.Count; offset++)
            {
                var candidate = (playerIndex + offset) % PlayerStates.Count;
                if (PlayerStates[candidate].DeckCards.Count < Settings.CardsToDraft)
                {
                    return candidate;
                }
            }

            return -1;
        }

        private void CompleteLocked(List<TaskCompletionSource> signals)
        {
            _isComplete = true;
            foreach (var playerState in PlayerStates)
            {
                playerState.TakeWaiter(signals);
            }
        }

        private static void SignalWaiters(List<TaskCompletionSource> signals)
        {
            foreach (var signal in signals)
            {
                signal.TrySetResult();
            }
        }

        private static int ComparePacks(DraftPack a, DraftPack b)
        {
            var pickComparison = a.PickCount.CompareTo(b.PickCount);
            return pickComparison != 0 ? pickComparison : a.Id.CompareTo(b.Id);
        }
    }

    private sealed class DraftPlayerState(Player player)
    {
        private TaskCompletionSource? _waiter;

        public Player Player { get; } = player;
        public List<DraftPack> PendingPacks { get; } = [];
        public List<CardModel> DeckCards { get; } = [];

        public Task CreateOrGetWaitTask()
        {
            _waiter ??= new TaskCompletionSource();
            return _waiter.Task;
        }

        public void TakeWaiter(List<TaskCompletionSource> signals)
        {
            var waiter = _waiter;
            _waiter = null;
            if (waiter is not null)
            {
                signals.Add(waiter);
            }
        }
    }

    private sealed class DraftPack(int id, List<CardCreationResult> cards)
    {
        public int Id { get; } = id;
        public int PickCount { get; set; }
        public List<CardCreationResult> Cards { get; } = cards;
    }

}
