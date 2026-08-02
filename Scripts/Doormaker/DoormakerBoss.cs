using System.Collections.Generic;
using System.Linq;
using Godot;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Rooms;

namespace MoreBakaOptions.Scripts.Doormaker;

public sealed class DoormakerBoss : EncounterModel
{
    public override RoomType RoomType => RoomType.Boss;

    public override string BossNodePath => DoormakerAssets.BossNodePath;

    public override string CustomBgm => "event:/music/act3_boss_queen";

    public override IEnumerable<MonsterModel> AllPossibleMonsters => [ModelDb.Monster<Doormaker>()];

    public override IEnumerable<string> ExtraAssetPaths => base.ExtraAssetPaths.Concat(DoormakerAssets.AssetPaths).Distinct();

    protected override IReadOnlyList<(MonsterModel, string?)> GenerateMonsters()
    {
        return [(ModelDb.Monster<Doormaker>().ToMutable(), null!)];
    }

    public override float GetCameraScaling()
    {
        return 0.9f;
    }

    public override Vector2 GetCameraOffset()
    {
        return Vector2.Down * 60f;
    }
}
