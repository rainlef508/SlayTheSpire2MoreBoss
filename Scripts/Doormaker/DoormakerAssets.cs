using System.Collections.Generic;
using Godot;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Models;

namespace MoreBakaOptions.Scripts.Doormaker;

public static class DoormakerAssets
{
    public const string BossEncounterId = "DOORMAKER_BOSS";
    public const string MonsterId = "DOORMAKER";

    public const string BossNodePath = "res://MoreBakaOptions/doormaker/doormaker_boss_icon";
    public const string BossIconTexturePath = BossNodePath + ".png";
    public const string BossIconOutlineTexturePath = BossNodePath + "_outline.png";
    public const string RunHistoryIconTexturePath = "res://images/ui/run_history/doormaker_boss.png";
    public const string RunHistoryIconOutlineTexturePath = "res://images/ui/run_history/doormaker_boss_outline.png";
    public const string ClosedDoorTexturePath = "res://MoreBakaOptions/doormaker/door_maker_placeholder_1.webp";
    public const string ScrutinyTexturePath = "res://MoreBakaOptions/doormaker/door_maker_placeholder_2.webp";
    public const string HungerTexturePath = "res://MoreBakaOptions/doormaker/door_maker_placeholder_3.webp";
    public const string GraspTexturePath = "res://MoreBakaOptions/doormaker/door_maker_placeholder_4.webp";

    public static readonly IReadOnlyList<string> AssetPaths =
    [
        BossIconTexturePath,
        BossIconOutlineTexturePath,
        RunHistoryIconTexturePath,
        RunHistoryIconOutlineTexturePath,
        ClosedDoorTexturePath,
        ScrutinyTexturePath,
        HungerTexturePath,
        GraspTexturePath
    ];

    public static bool IsDoormakerBoss(EncounterModel? encounter)
    {
        return encounter?.Id.ToString() == BossEncounterId;
    }

    public static Texture2D? LoadTexture(string path)
    {
        var resolvedPath = ResolveTexturePath(path);
        return PreloadManager.Cache.GetAsset<Texture2D>(resolvedPath) ?? GD.Load<Texture2D>(resolvedPath);
    }

    public static string ResolveTexturePath(string path)
    {
        return path;
    }
}
