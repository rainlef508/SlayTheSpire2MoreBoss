using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Audio;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Ascension;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.MonsterMoves.Intents;
using MegaCrit.Sts2.Core.MonsterMoves.MonsterMoveStateMachine;
using MegaCrit.Sts2.Core.Nodes.Audio;
using MegaCrit.Sts2.Core.Nodes.Vfx;

namespace MoreBakaOptions.Scripts.Doormaker;

public sealed class Doormaker : MonsterModel
{
    private const string DramaticOpenState = "DRAMATIC_OPEN";
    private const string HungerState = "HUNGER_MOVE";
    private const string ScrutinyState = "SCRUTINY_MOVE";
    private const string GraspState = "GRASP_MOVE";
    private const string NameLocKey = "DOORMAKER.name";
    private const string DramaticOpenLocKey = "DOORMAKER.moves.DRAMATIC_OPEN";
    private const string DramaticOpenSpeakLineLocKey = "DOORMAKER.moves.DRAMATIC_OPEN.speakLine";

    private const int GraspHitCount = 2;
    private int _originalHp;
    private bool _isPortalOpen;

    public override LocString Title => L10NMonsterLookup(_isPortalOpen ? NameLocKey : DramaticOpenLocKey);

    public override int MinInitialHp => AscensionHelper.GetValueIfAscension((AscensionLevel)8, 512, 489);

    public override int MaxInitialHp => MinInitialHp;

    public override DamageSfxType TakeDamageSfxType => (DamageSfxType)1;

    public override IEnumerable<string> AssetPaths => base.AssetPaths.Concat(DoormakerAssets.AssetPaths).Distinct();

    private static int HungerDamage => AscensionHelper.GetValueIfAscension((AscensionLevel)9, 35, 30);

    private static int ScrutinyDamage => AscensionHelper.GetValueIfAscension((AscensionLevel)9, 26, 24);

    private static int GraspDamage => AscensionHelper.GetValueIfAscension((AscensionLevel)9, 11, 10);

    private static int GraspStrengthGain => AscensionHelper.GetValueIfAscension((AscensionLevel)9, 4, 3);

    public override async Task AfterAddedToRoom()
    {
        await base.AfterAddedToRoom();
        _originalHp = Creature.MaxHp;
        await CreatureCmd.SetMaxAndCurrentHp(Creature, 999_999_999m);
        Creature.HpDisplay = HpDisplay.InfiniteWithoutNumbers;
    }

    protected override MonsterMoveStateMachine GenerateMoveStateMachine()
    {
        var dramaticOpen = new MoveState(DramaticOpenState, DramaticOpenMove, new SummonIntent())
        {
            FollowUpStateId = HungerState
        };
        var hunger = new MoveState(HungerState, HungerMove, new SingleAttackIntent(HungerDamage))
        {
            FollowUpStateId = ScrutinyState
        };
        var scrutiny = new MoveState(ScrutinyState, ScrutinyMove, new SingleAttackIntent(ScrutinyDamage))
        {
            FollowUpStateId = GraspState
        };
        var grasp = new MoveState(
            GraspState,
            GraspMove,
            new MultiAttackIntent(GraspDamage, GraspHitCount),
            new BuffIntent())
        {
            FollowUpStateId = HungerState
        };

        return new MonsterMoveStateMachine(
            [dramaticOpen, hunger, scrutiny, grasp],
            dramaticOpen);
    }

    private async Task DramaticOpenMove(IReadOnlyList<Creature> targets)
    {
        _isPortalOpen = true;
        await CreatureCmd.SetMaxAndCurrentHp(Creature, _originalHp);

        foreach (var power in Creature.Powers.ToList())
        {
            await PowerCmd.Remove(power);
        }

        Creature.HpDisplay = HpDisplay.Normal;
        await SwapPhasePower<HungerPower>();
        UpdateVisual(DoormakerAssets.HungerTexturePath);
        await Cmd.CustomScaledWait(0.2f, 0.6f, false, CancellationToken.None);
        TalkCmd.Play(
            L10NMonsterLookup(DramaticOpenSpeakLineLocKey),
            Creature,
            (VfxColor)3,
            (VfxDuration)6);
        await Cmd.CustomScaledWait(0.2f, 0.6f, false, CancellationToken.None);
        NRunMusicController.Instance?.UpdateMusicParameter("queen_progress", 1f);
    }

    private async Task HungerMove(IReadOnlyList<Creature> targets)
    {
        await DamageCmd.Attack(HungerDamage)
            .FromMonster(this)
            .WithAttackerAnim("Attack", 0.15f, null!)
            .WithHitFx("vfx/vfx_attack_blunt", null!, null!)
            .Execute(null!);
        await SwapPhasePower<ScrutinyPower>();
        await Cmd.Wait(0.2f, false);
        UpdateVisual(DoormakerAssets.ScrutinyTexturePath);
    }

    private async Task ScrutinyMove(IReadOnlyList<Creature> targets)
    {
        await DamageCmd.Attack(ScrutinyDamage)
            .FromMonster(this)
            .WithAttackerAnim("Attack", 0.15f, null!)
            .WithHitFx("vfx/vfx_bite", null!, null!)
            .Execute(null!);
        await SwapPhasePower<GraspPower>();
        await Cmd.Wait(0.2f, false);
        UpdateVisual(DoormakerAssets.GraspTexturePath);
    }

    private async Task GraspMove(IReadOnlyList<Creature> targets)
    {
        await DamageCmd.Attack(GraspDamage)
            .FromMonster(this)
            .WithHitCount(GraspHitCount)
            .WithAttackerAnim("Attack", 0.15f, null!)
            .WithHitFx("vfx/vfx_attack_blunt", null!, null!)
            .Execute(null!);
        await PowerCmd.Apply<StrengthPower>(null!, Creature, GraspStrengthGain, Creature, null!, false);
        await SwapPhasePower<HungerPower>();
        await Cmd.Wait(0.2f, false);
        UpdateVisual(DoormakerAssets.HungerTexturePath);
    }

    private async Task SwapPhasePower<TPower>()
        where TPower : PowerModel
    {
        foreach (var power in Creature.Powers.Where(IsPhasePower).ToList())
        {
            await PowerCmd.Remove(power);
        }

        await PowerCmd.Apply<TPower>(null!, Creature, 1, Creature, null!, false);
    }

    private static bool IsPhasePower(PowerModel power)
    {
        return power is HungerPower or ScrutinyPower or GraspPower;
    }

    private void UpdateVisual(string texturePath)
    {
        var body = Creature.GetCreatureNode()?.Visuals.GetCurrentBody();
        if (body is not Sprite2D sprite)
        {
            return;
        }

        sprite.Texture = DoormakerAssets.LoadTexture(texturePath);
        var scale = sprite.Scale;
        var tween = sprite.CreateTween();
        tween.TweenProperty(sprite, "scale", scale, 1.2)
            .From(scale * 0.5f)
            .SetEase(Tween.EaseType.Out)
            .SetTrans(Tween.TransitionType.Sine);
        tween.Parallel()
            .TweenProperty(sprite, "modulate", Colors.White, 0.5)
            .From(Colors.Black);
    }

    public Task AfterDeath(Creature creature)
    {
        if (creature == Creature)
        {
            NRunMusicController.Instance?.UpdateMusicParameter("queen_progress", 5f);
        }

        return Task.CompletedTask;
    }
}
