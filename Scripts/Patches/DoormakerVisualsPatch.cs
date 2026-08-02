using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MoreBakaOptions.Scripts.Doormaker;
using DoormakerMonster = MoreBakaOptions.Scripts.Doormaker.Doormaker;

namespace MoreBakaOptions.Scripts.Patches;

[HarmonyPatch]
public static class DoormakerVisualsPatch
{
    private const float SingleDoormakerXOffset = 180f;

    private static readonly AccessTools.FieldRef<NCreatureVisuals, Node2D> BodyRef =
        AccessTools.FieldRefAccess<NCreatureVisuals, Node2D>("_body");
    private static readonly AccessTools.FieldRef<NCreatureVisuals, Control> BoundsRef =
        AccessTools.FieldRefAccess<NCreatureVisuals, Control>("<Bounds>k__BackingField");
    private static readonly AccessTools.FieldRef<NCreatureVisuals, Marker2D> IntentPositionRef =
        AccessTools.FieldRefAccess<NCreatureVisuals, Marker2D>("<IntentPosition>k__BackingField");
    private static readonly AccessTools.FieldRef<NCreatureVisuals, Marker2D> OrbPositionRef =
        AccessTools.FieldRefAccess<NCreatureVisuals, Marker2D>("<OrbPosition>k__BackingField");
    private static readonly AccessTools.FieldRef<NCreatureVisuals, Marker2D> VfxSpawnPositionRef =
        AccessTools.FieldRefAccess<NCreatureVisuals, Marker2D>("<VfxSpawnPosition>k__BackingField");
    private static readonly AccessTools.FieldRef<NCombatRoom, List<NCreature>> CreatureNodesRef =
        AccessTools.FieldRefAccess<NCombatRoom, List<NCreature>>("_creatureNodes");
    private static readonly System.Reflection.MethodInfo? UpdateBoundsMethod =
        AccessTools.Method(typeof(NCreature), "UpdateBounds", [typeof(Node)]);

    [HarmonyPrefix]
    [HarmonyPatch(typeof(MonsterModel), nameof(MonsterModel.CreateVisuals))]
    public static bool CreateVisuals(MonsterModel __instance, ref NCreatureVisuals __result)
    {
        if (__instance is not DoormakerMonster)
        {
            return true;
        }

        __result = CreateDoormakerVisuals();
        return false;
    }

    private static NCreatureVisuals CreateDoormakerVisuals()
    {
        var root = new NCreatureVisuals
        {
            Name = "Doormaker"
        };

        var body = new Sprite2D
        {
            Name = "Visuals",
            UniqueNameInOwner = true,
            Position = new Vector2(1.0000001f, -278.00003f),
            Scale = new Vector2(0.29032356f, 0.29043055f),
            Texture = DoormakerAssets.LoadTexture(DoormakerAssets.ClosedDoorTexturePath)
        };
        root.AddChild(body);
        body.Owner = root;
        body.SetMeta("_edit_lock_", true);

        var bounds = new Control
        {
            Name = "Bounds",
            UniqueNameInOwner = true,
            Position = new Vector2(-256f, -574f),
            Size = new Vector2(524f, 579f),
            GrowHorizontal = Control.GrowDirection.Both,
            GrowVertical = Control.GrowDirection.Both,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        root.AddChild(bounds);
        bounds.Owner = root;
        bounds.SetMeta("_edit_lock_", true);

        var centerPos = new Marker2D
        {
            Name = "CenterPos",
            UniqueNameInOwner = true,
            Position = new Vector2(5f, -304f)
        };
        root.AddChild(centerPos);
        centerPos.Owner = root;
        centerPos.SetMeta("_edit_lock_", true);

        var intentPos = new Marker2D
        {
            Name = "IntentPos",
            UniqueNameInOwner = true,
            Position = new Vector2(4f, -673f)
        };
        root.AddChild(intentPos);
        intentPos.Owner = root;
        intentPos.SetMeta("_edit_lock_", true);

        BodyRef(root) = body;
        BoundsRef(root) = bounds;
        IntentPositionRef(root) = intentPos;
        OrbPositionRef(root) = intentPos;
        VfxSpawnPositionRef(root) = centerPos;

        return root;
    }

    [HarmonyPatch(typeof(NCombatRoom), "CreateEnemyNodes")]
    [HarmonyPostfix]
    [HarmonyPriority(Priority.Last)]
    public static void PositionSingleDoormaker(NCombatRoom __instance)
    {
        var enemyNodes = CreatureNodesRef(__instance)
            .Where(node => node.Entity.Side == CombatSide.Enemy)
            .ToList();
        if (enemyNodes.Count != 1 ||
            enemyNodes[0].Entity.Monster is not DoormakerMonster)
        {
            return;
        }

        var node = enemyNodes[0];
        node.Position += Vector2.Right * SingleDoormakerXOffset;
        UpdateBoundsMethod?.Invoke(node, [node.Visuals]);
    }
}
