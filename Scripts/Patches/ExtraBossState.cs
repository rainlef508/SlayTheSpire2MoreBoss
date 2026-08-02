using System.Runtime.CompilerServices;
using System.Linq;
using HarmonyLib;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.Rooms;

namespace MoreBakaOptions.Scripts.Patches;

public sealed class ExtraBossData
{
    public ExtraBossData(MapPoint point, EncounterModel encounter)
    {
        Point = point;
        Encounter = encounter;
    }

    public MapPoint Point { get; }

    public EncounterModel Encounter { get; }
}

public sealed class DoubleFinalBossData
{
    public DoubleFinalBossData(MapPoint point, EncounterModel primaryEncounter, EncounterModel companionEncounter)
    {
        Point = point;
        PrimaryEncounter = primaryEncounter;
        CompanionEncounter = companionEncounter;
    }

    public MapPoint Point { get; }

    public EncounterModel PrimaryEncounter { get; }

    public EncounterModel CompanionEncounter { get; }
}

public static class ExtraBossState
{
    private static readonly ConditionalWeakTable<ActMap, ExtraBossData> ThirdBossByMap = new();
    private static readonly ConditionalWeakTable<MapPoint, ExtraBossData> ThirdBossByPoint = new();
    private static readonly ConditionalWeakTable<MapPoint, ExtraBossData> ModExtraBossByPoint = new();
    private static readonly ConditionalWeakTable<MapPoint, ExtraBossData> BossEncounterByPoint = new();
    private static readonly ConditionalWeakTable<RoomSet, ExtraBossData> ThirdBossByRooms = new();
    private static readonly ConditionalWeakTable<ActMap, DoubleFinalBossData> DoubleFinalBossByMap = new();
    private static readonly ConditionalWeakTable<MapPoint, DoubleFinalBossData> DoubleFinalBossByPoint = new();
    private static readonly ConditionalWeakTable<EncounterModel, object> ExpandedDoubleFinalBossEncounters = new();
    private static readonly ConditionalWeakTable<MonsterModel, DoubleFinalBossCompanionData> CompanionEncounterByMonster = new();
    private static readonly AccessTools.FieldRef<ActModel, RoomSet> RoomsRef =
        AccessTools.FieldRefAccess<ActModel, RoomSet>("_rooms");
    private static readonly AccessTools.FieldRef<RoomSet, int> BossEncountersVisitedRef =
        AccessTools.FieldRefAccess<RoomSet, int>("bossEncountersVisited");

    public static void RegisterSecondBoss(ActMap map, EncounterModel encounter)
    {
        if (map.SecondBossMapPoint == null)
        {
            return;
        }

        var data = new ExtraBossData(map.SecondBossMapPoint, encounter);
        ModExtraBossByPoint.Remove(map.SecondBossMapPoint);
        ModExtraBossByPoint.Add(map.SecondBossMapPoint, data);
        RegisterBossEncounter(map.SecondBossMapPoint, encounter);
    }

    public static void RegisterActBosses(ActModel act, ActMap map)
    {
        if (map.BossMapPoint == null || act.BossEncounter == null)
        {
            return;
        }

        if (map.SecondBossMapPoint != null &&
            SameCoord(map.BossMapPoint.coord, map.SecondBossMapPoint.coord))
        {
            var rooms = RoomsRef(act);
            var encounter = BossEncountersVisitedRef(rooms) > 0 && act.SecondBossEncounter != null
                ? act.SecondBossEncounter
                : act.BossEncounter;
            RegisterBossEncounter(map.BossMapPoint, encounter);
            return;
        }

        RegisterBossEncounter(map.BossMapPoint, act.BossEncounter);

        if (map.SecondBossMapPoint != null && act.SecondBossEncounter != null)
        {
            RegisterBossEncounter(map.SecondBossMapPoint, act.SecondBossEncounter);
        }
    }

    public static void RegisterBossEncounter(MapPoint point, EncounterModel encounter)
    {
        var data = new ExtraBossData(point, encounter);
        BossEncounterByPoint.Remove(point);
        BossEncounterByPoint.Add(point, data);
    }

    public static void RegisterThirdBoss(ActModel act, ActMap map, EncounterModel encounter)
    {
        if (map.SecondBossMapPoint == null)
        {
            return;
        }

        var secondPoint = map.SecondBossMapPoint;
        var thirdCoord = new MapCoord(secondPoint.coord.col, secondPoint.coord.row + 1);
        var thirdPoint = secondPoint.Children.FirstOrDefault(point => SameCoord(point.coord, thirdCoord)) ??
                         GetExistingPoint(map, thirdCoord) ??
                         new MapPoint(thirdCoord.col, thirdCoord.row);
        thirdPoint.PointType = MapPointType.Boss;
        thirdPoint.CanBeModified = false;
        foreach (var child in thirdPoint.Children.ToList())
        {
            thirdPoint.RemoveChildPoint(child);
        }

        var data = new ExtraBossData(thirdPoint, encounter);
        ThirdBossByMap.Remove(map);
        ThirdBossByMap.Add(map, data);
        ThirdBossByPoint.Remove(thirdPoint);
        ThirdBossByPoint.Add(thirdPoint, data);
        ModExtraBossByPoint.Remove(thirdPoint);
        ModExtraBossByPoint.Add(thirdPoint, data);
        RegisterBossEncounter(thirdPoint, encounter);

        var rooms = RoomsRef(act);
        ThirdBossByRooms.Remove(rooms);
        ThirdBossByRooms.Add(rooms, data);
    }

    public static void EnsureThirdBossLinked(ActMap map)
    {
        if (!TryGetThirdBoss(map, out var data) || map.SecondBossMapPoint == null)
        {
            return;
        }

        foreach (var point in map.GetAllMapPoints())
        {
            if (SameCoord(point.coord, map.SecondBossMapPoint.coord))
            {
                continue;
            }

            foreach (var child in point.Children.Where(child => SameCoord(child.coord, data.Point.coord)).ToList())
            {
                point.RemoveChildPoint(child);
            }
        }

        if (!map.SecondBossMapPoint.Children.Any(point => SameCoord(point.coord, data.Point.coord)))
        {
            map.SecondBossMapPoint.AddChildPoint(data.Point);
        }
    }

    public static void UnlinkThirdBoss(ActMap map)
    {
        if (!TryGetThirdBoss(map, out var data) || map.SecondBossMapPoint == null)
        {
            return;
        }

        foreach (var child in map.SecondBossMapPoint.Children
                     .Where(point => SameCoord(point.coord, data.Point.coord))
                     .ToList())
        {
            map.SecondBossMapPoint.RemoveChildPoint(child);
        }
    }

    private static MapPoint? GetExistingPoint(ActMap map, MapCoord coord)
    {
        try
        {
            return map.HasPoint(coord) ? map.GetPoint(coord) : null;
        }
        catch
        {
            return null;
        }
    }

    private static bool SameCoord(MapCoord left, MapCoord right)
    {
        return left.col == right.col && left.row == right.row;
    }

    public static bool TryGetThirdBoss(ActMap map, out ExtraBossData data)
    {
        return ThirdBossByMap.TryGetValue(map, out data);
    }

    public static bool TryGetThirdBoss(MapPoint point, out ExtraBossData data)
    {
        return ThirdBossByPoint.TryGetValue(point, out data);
    }

    public static bool TryGetBossEncounter(MapPoint point, out ExtraBossData data)
    {
        return BossEncounterByPoint.TryGetValue(point, out data) ||
               ThirdBossByPoint.TryGetValue(point, out data) ||
               ModExtraBossByPoint.TryGetValue(point, out data);
    }

    public static bool TryGetThirdBoss(RoomSet rooms, out ExtraBossData data)
    {
        return ThirdBossByRooms.TryGetValue(rooms, out data);
    }

    public static bool IsModExtraBossPoint(MapPoint? point)
    {
        return point != null && ModExtraBossByPoint.TryGetValue(point, out _);
    }

    public static void RegisterDoubleFinalBoss(ActMap map, MapPoint point, EncounterModel primaryEncounter, EncounterModel companionEncounter)
    {
        if (DoubleFinalBossByMap.TryGetValue(map, out var oldData))
        {
            DoubleFinalBossByPoint.Remove(oldData.Point);
            DoubleFinalBossByMap.Remove(map);
        }

        var data = new DoubleFinalBossData(point, primaryEncounter, companionEncounter);
        DoubleFinalBossByMap.Add(map, data);
        DoubleFinalBossByPoint.Remove(point);
        DoubleFinalBossByPoint.Add(point, data);
    }

    public static bool TryGetDoubleFinalBoss(MapPoint? point, out DoubleFinalBossData data)
    {
        if (point == null)
        {
            data = null!;
            return false;
        }

        return DoubleFinalBossByPoint.TryGetValue(point, out data);
    }

    public static bool TryGetDoubleFinalBoss(ActMap? map, out DoubleFinalBossData data)
    {
        if (map != null && DoubleFinalBossByMap.TryGetValue(map, out data))
        {
            return true;
        }

        data = null!;
        return false;
    }

    public static bool TryGetDoubleFinalBoss(ActMap? map, EncounterModel encounter, out DoubleFinalBossData data)
    {
        if (map != null &&
            DoubleFinalBossByMap.TryGetValue(map, out data) &&
            data.PrimaryEncounter.Id == encounter.Id)
        {
            return true;
        }

        data = null!;
        return false;
    }

    public static bool MarkDoubleFinalBossExpanded(EncounterModel encounter)
    {
        if (ExpandedDoubleFinalBossEncounters.TryGetValue(encounter, out _))
        {
            return false;
        }

        ExpandedDoubleFinalBossEncounters.Add(encounter, new object());
        return true;
    }

    public static void RegisterCompanionMonster(MonsterModel monster, EncounterModel companionEncounter)
    {
        CompanionEncounterByMonster.Remove(monster);
        CompanionEncounterByMonster.Add(monster, new DoubleFinalBossCompanionData(companionEncounter));
    }

    public static bool TryGetCompanionEncounter(MonsterModel monster, out EncounterModel companionEncounter)
    {
        if (CompanionEncounterByMonster.TryGetValue(monster, out var data))
        {
            companionEncounter = data.CompanionEncounter;
            return true;
        }

        companionEncounter = null!;
        return false;
    }

    private sealed class DoubleFinalBossCompanionData
    {
        public DoubleFinalBossCompanionData(EncounterModel companionEncounter)
        {
            CompanionEncounter = companionEncounter;
        }

        public EncounterModel CompanionEncounter { get; }
    }
}
