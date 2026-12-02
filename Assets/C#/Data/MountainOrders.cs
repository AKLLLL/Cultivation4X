using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Cultivation4X.WorldMap;

public enum MountainOrderKind { Move, Scout, Clear, Rescue, BuildFlowerGarden, TendFlowers, Station, HostCeremony, RebuildCenter }

[Serializable]
public sealed class MountainOrderState
{
    public MountainOrderKind kind;
    public MountainReaction reaction;
    public List<int> route = new List<int>();
    public int target;
    public int next;
    public int lastAdvancedDay = -1;
}

internal static class MountainOrders
{
    internal const string Template = "mountain_order";
    internal static bool IsMountain => WorldMapSession.Current?.generationSettings?.singleMountain == true;

    internal static bool Walkable(WorldMap map, int cell)
    {
        if (map?.cells == null || cell < 0 || cell >= map.cells.Length) return false;
        var form = map.cells[cell].landform;
        return form != LandformType.ShallowWater && form != LandformType.DeepWater;
    }

    internal static bool CanFound(WorldMap map, WorldMapProgressState progress, int cell)
    {
        if (!Walkable(map, cell) || !map.cells[cell].isBuildable || progress?.mapSites == null ||
            SectFunctionalZoneRules.HasConflictingContent(map, progress, cell)) return false;
        return map.GetNeighborIndices(cell).Count(i => map.cells[i].isBuildable &&
            !SectFunctionalZoneRules.HasConflictingContent(map, progress, i)) >= 3 &&
            MountainThreatRules.CanFound(map, progress, cell);
    }

    // Each waypoint is chosen by the player. Fill only the intervening adjacent steps.
    internal static List<int> Path(WorldMap map, int from, int destination)
    {
        if (!Walkable(map, from) || !Walkable(map, destination)) return null;
        var previous = new Dictionary<int, int> { [from] = -1 };
        var queue = new Queue<int>();
        queue.Enqueue(from);
        while (queue.Count != 0 && !previous.ContainsKey(destination))
        {
            int current = queue.Dequeue();
            foreach (int next in map.GetNeighborIndices(current))
            {
                if (!Walkable(map, next) || previous.ContainsKey(next)) continue;
                previous.Add(next, current);
                queue.Enqueue(next);
            }
        }
        if (!previous.ContainsKey(destination)) return null;
        var route = new List<int>();
        for (int at = destination; at != from; at = previous[at]) route.Add(at);
        route.Reverse();
        return route;
    }

    internal static string Label(MountainOrderKind kind)
    {
        switch (kind)
        {
            case MountainOrderKind.Move: return "行军";
            case MountainOrderKind.Scout: return "探查";
            case MountainOrderKind.Clear: return "清剿兽巢";
            case MountainOrderKind.Rescue: return "现场救援";
            case MountainOrderKind.BuildFlowerGarden: return "带队建花圃";
            case MountainOrderKind.TendFlowers: return "照料开窍花";
            case MountainOrderKind.Station: return "驻守花圃";
            case MountainOrderKind.HostCeremony: return "主持大典";
            case MountainOrderKind.RebuildCenter: return "重建村中心";
            default: throw new ArgumentOutOfRangeException(nameof(kind));
        }
    }

    internal static bool TryDispatch(NPCRuntime actor, IReadOnlyList<int> waypoints,
        MountainOrderKind kind, MountainReaction reaction, out string message)
    {
        var map = WorldMapSession.Current;
        message = "人员或路线不可用";
        if (!IsMountain || actor == null || !actor.Character.IsAlive || actor.State == NPCState.Injured ||
            actor.Health != HealthState.Healthy ||
            MountainThreatRules.IsTerminal || MountainThreatRules.IsDown(actor.CharacterId) ||
            waypoints == null || waypoints.Count == 0 || !Enum.IsDefined(typeof(MountainOrderKind), kind) ||
            !Enum.IsDefined(typeof(MountainReaction), reaction)) return false;
        int target = waypoints[waypoints.Count - 1];
        var order = new MountainOrderState { kind = kind, reaction = reaction, target = target };
        int current = actor.Character.mountainCellIndex;
        foreach (int waypoint in waypoints)
        {
            var segment = Path(map, current, waypoint);
            if (segment == null) { message = "路线不能穿过水域"; return false; }
            order.route.AddRange(segment);
            current = waypoint;
        }
        var founding = PlayerManager.Instance.playerData.founding;
        if (TimeManager.Instance?.IsAdvancingDay == true)
        { message = "正在结算，稍后再下令"; return false; }
        if (kind == MountainOrderKind.Clear && !WorldMapSession.Progress.mapSites.Any(s =>
            s.cellIndex == target && s.siteType == MapSiteType.BeastLair &&
            s.revealState == MapContentRevealState.Discovered && MountainThreatRules.HasGarrison(target)))
        { message = "须先在此格发现活跃兽巢"; return false; }
        if (!ValidWorkTarget(founding, kind, target, actor, out message)) return false;
        var manager = MissionManager.Instance;
        if (manager == null || manager.IsSubmittingMission || manager.IsResolvingOutcome) return false;
        var old = actor.CurrentMission;
        if (old != null && old.MountainOrder == null) { message = "人物有其他事务"; return false; }
        var mission = manager.CreateMission(Template);
        if (mission == null) return false;
        if (old != null) old.CompleteMission();
        mission.MountainOrder = order;
        mission.StartMission(actor);
        if (actor.CurrentMission != mission)
        {
            message = "人物当前不可派遣";
            return false;
        }
        manager.AddActiveMission(mission);
        actor.Character.mountainReaction = reaction;
        message = actor.Character.displayName + "已领命：" + Label(kind);
        SaveManager.Instance?.AutoSave();
        return true;
    }

    private static bool ValidWorkTarget(FoundingState founding, MountainOrderKind kind, int target,
        NPCRuntime actor, out string message)
    {
        message = null;
        var economy = founding.village.economy;
        switch (kind)
        {
            case MountainOrderKind.HostCeremony:
                if (actor.CharacterId != economy.chiefId || target != founding.selectedWorldCellIndex)
                    message = "须由村长前往村中心主持";
                break;
            case MountainOrderKind.BuildFlowerGarden:
            case MountainOrderKind.TendFlowers:
            case MountainOrderKind.Station:
                bool completed = kind != MountainOrderKind.BuildFlowerGarden;
                if (!economy.buildings.Any(b => b.cellIndex == target && b.kind == VillageBuildingKind.FlowerGarden && b.completed == completed))
                    message = completed ? "请选择已建成的花圃" : "请先在目标格规划花圃";
                break;
            case MountainOrderKind.Rescue:
                if (!NPCManager.Instance.GetLivingNPC().Any(p => p.Character.mountainCellIndex == target && MountainThreatRules.IsDown(p.CharacterId)))
                    message = "此处没有等待救援的人";
                break;
            case MountainOrderKind.RebuildCenter:
                if (target != founding.selectedWorldCellIndex || founding.externalThreat.mountain.centerIntegrity >= MountainThreatRules.MaxIntegrity ||
                    founding.externalThreat.mountain.phase == MountainRaidPhase.Attacking)
                    message = "需等攻城结束后在受损村中心重建";
                break;
        }
        return message == null;
    }

    internal static void Advance(Mission mission, int day)
    {
        var actor = mission.AssignedNPC;
        var order = mission.MountainOrder;
        if (order.lastAdvancedDay >= day) return;
        order.lastAdvancedDay = day;
        if (MountainThreatRules.IsTerminal || actor == null || !actor.Character.IsAlive ||
            MountainThreatRules.IsDown(actor.CharacterId))
        { mission.CompleteMission(); return; }
        string encounter = null;
        if (order.next < order.route.Count)
        {
            actor.Character.mountainCellIndex = order.route[order.next++];
            bool stopped = MountainThreatRules.ResolveEncounter(actor, order.reaction, day, out encounter);
            if (!string.IsNullOrWhiteSpace(encounter)) actor.Character.mountainReport = encounter;
            if (stopped)
            {
                if (actor.CurrentMission == mission) mission.CompleteMission();
                return;
            }
            if (order.next < order.route.Count) return;
        }
        var founding = PlayerManager.Instance.playerData.founding;
        string message = "已到达指定位置";
        bool keep = false;
        switch (order.kind)
        {
            case MountainOrderKind.Scout:
                MountainThreatRules.TryScout(actor, order.target, day, out message);
                break;
            case MountainOrderKind.Clear:
                MountainThreatRules.TryClear(actor, order.target, day, out keep, out message);
                break;
            case MountainOrderKind.Rescue:
                MountainThreatRules.TryRescue(actor, order.target, day, out message);
                break;
            case MountainOrderKind.RebuildCenter:
                MountainThreatRules.TryRebuildCenter(actor, order.target, day, out message);
                break;
            case MountainOrderKind.BuildFlowerGarden:
            case MountainOrderKind.TendFlowers:
            case MountainOrderKind.Station:
            case MountainOrderKind.HostCeremony:
                VillageWorkKind work = order.kind == MountainOrderKind.BuildFlowerGarden ? VillageWorkKind.BuildFlowerGarden :
                    order.kind == MountainOrderKind.HostCeremony ? VillageWorkKind.HostCeremony : VillageWorkKind.TendFlowers;
                bool worked = VillageEconomyRules.TryWork(founding, NPCManager.Instance, WarehouseManager.Instance,
                    actor.Character, work, order.target, day, out message);
                keep = worked && (order.kind == MountainOrderKind.BuildFlowerGarden &&
                    founding.village.economy.buildings.Any(b => b.cellIndex == order.target && !b.completed) ||
                    order.kind == MountainOrderKind.Station && !VillageEconomyRules.EndsStationToday(founding, order.target, day));
                break;
        }
        message = message ?? Label(order.kind) + (keep ? " · 进行中" : " · 完成");
        actor.Character.mountainReport = string.IsNullOrWhiteSpace(encounter) ? message : encounter + "。 " + message;
        if (!keep && actor.CurrentMission == mission) mission.CompleteMission();
    }

    internal static void Validate(GameState state)
    {
        var map = state.worldMap;
        var characters = state.characters.ToDictionary(c => c.characterId);
        foreach (var actor in characters.Values)
            if ((state.sect.founding.sectCreated ? !Walkable(map, actor.mountainCellIndex) : actor.mountainCellIndex != -1) ||
                actor.mountainLastEncounterDay < -1 || actor.mountainLastEncounterDay > state.currentDay ||
                !Enum.IsDefined(typeof(MountainReaction), actor.mountainReaction))
                throw new InvalidDataException("村寨人物的位置与开局阶段不一致");
        var owners = new HashSet<string>();
        foreach (var mission in state.activeMissions)
        {
            var order = mission.mountainOrder;
            if ((mission.missionId == Template) != (order != null)) throw new InvalidDataException("派遣命令缺少任务载荷");
            if (order == null) continue;
            if (mission.state != MissionState.Active || mission.assignedCharacterId == null ||
                !characters.TryGetValue(mission.assignedCharacterId, out var actor) || !actor.IsAlive ||
                !owners.Add(actor.characterId) || !Walkable(map, order.target) || order.route == null ||
                order.next < 0 || order.next > order.route.Count || order.lastAdvancedDay < -1 ||
                order.lastAdvancedDay > state.currentDay ||
                !Enum.IsDefined(typeof(MountainOrderKind), order.kind) || !Enum.IsDefined(typeof(MountainReaction), order.reaction))
                throw new InvalidDataException("派遣任务与人物或路线不一致");
            int position = actor.mountainCellIndex;
            for (int i = 0; i < order.route.Count; i++)
            {
                int cell = order.route[i];
                if (!Walkable(map, cell) || (i > 0 && !map.GetNeighborIndices(order.route[i-1]).Contains(cell)))
                    throw new InvalidDataException("路线包含不可通行或不相邻格");
            }
            if (order.next > 0 && order.route[order.next-1] != position ||
                order.next == 0 && order.route.Count > 0 && !map.GetNeighborIndices(position).Contains(order.route[0]) ||
                (order.route.Count == 0 ? position : order.route.Last()) != order.target)
                throw new InvalidDataException("派遣路线与当前位置或目的地不一致");
        }
    }
}
