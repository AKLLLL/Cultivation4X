using System;
using System.Collections.Generic;
using System.Linq;
using Cultivation4X.WorldMap;

internal static partial class MountainThreatRules
{
    private static IEnumerable<NPCRuntime> LivingFighters() =>
        (NPCManager.Instance?.GetLivingNPC() ?? new List<NPCRuntime>()).Where(n =>
            n?.Character != null && n.Character.IsAlive && n.State != NPCState.Injured &&
            n.Health != HealthState.SeriousInjury && !IsDown(n.CharacterId));

    private static bool At(NPCRuntime actor, int cell) =>
        State != null && !IsTerminal && actor?.Character != null && actor.Character.IsAlive
        && actor.State != NPCState.Injured && !IsDown(actor.CharacterId) && actor.Character.mountainCellIndex == cell
        && NPCManager.Instance?.GetRuntime(actor.CharacterId) == actor;

    private static int StrikePower(NPCRuntime npc)
    {
        int power = CharacterCapabilityRules.CalculateCombatPower(npc) + VillageEconomyRules.AttackBonus(npc.Character);
        return Math.Min(5, 1 + Math.Max(0, power) / 65);
    }

    private static bool Hurt(NPCRuntime fighter, int day, int pressure)
    {
        int defense = VillageEconomyRules.DefenseBonus(fighter.Character);
        int chance = Math.Max(2, Math.Min(50, pressure * 4 - defense));
        uint roll = (uint)SeedDerivation.Derive(Map.effectiveSeed,
            $"mountain-hit-{fighter.CharacterId}-{fighter.Character.mountainCellIndex}-{day}");
        return roll % 100u < chance;
    }

    private static void Award(NPCRuntime npc, int count, int day) =>
        VillageEconomyRules.GainBattleExperience(npc.Character, 2 * count,
            SeedDerivation.Derive(Map.effectiveSeed, $"battle-{day}-{npc.CharacterId}"));

    internal static bool TryScout(NPCRuntime actor, int targetCell, int day, out string message)
    {
        if (!At(actor, targetCell)) { message = "必须由本人抵达目标格探查"; return false; }
        var site = Progress.mapSites.FirstOrDefault(s => s.cellIndex == targetCell && s.siteType != MapSiteType.SectBase);
        if (!Progress.exploredCellIndices.Contains(targetCell)) Progress.exploredCellIndices.Add(targetCell);
        WorldMapProgressRules.RevealCell(Map, Progress, targetCell);
        if (site != null && site.revealState != MapContentRevealState.Discovered)
        {
            site.revealState = MapContentRevealState.Discovered;
            site.discoveredDay = site.lastUpdatedDay = day;
            WorldMapContentRules.SynchronizeLegacyFlags(site);
            WorldLocationRules.SynchronizeFromMapSites(Map, Progress);
            message = $"发现{site.siteName}，原地待命";
        }
        else message = "探查完毕，原地待命";
        WorldMapSession.NotifyProgressChanged();
        return true;
    }

    internal static bool ResolveEncounter(NPCRuntime npc, MountainReaction reaction, int day, out string message)
    {
        message = null;
        if (npc?.Character == null || !At(npc, npc.Character.mountainCellIndex)) return false;
        if (State.phase == MountainRaidPhase.Attacking ||
            State.phase == MountainRaidPhase.Gathering && day >= State.expectedDay) return false;
        if (npc.Character.mountainLastEncounterDay == day) return false;
        npc.Character.mountainLastEncounterDay = day;
        int cell = npc.Character.mountainCellIndex;
        int center = WorldMapProgressRules.GetSectBase(Progress).cellIndex;
        if (cell == center) return false;
        int distance = DistanceToLair(cell);
        if (distance > 1) return false;
        uint roll = (uint)SeedDerivation.Derive(Map.effectiveSeed, $"patrol-{cell}-{day}-{npc.CharacterId}");
        if (roll % 100u >= (distance == 0 ? 45u : 25u)) return false;
        if (reaction == MountainReaction.Flee && TryFlee(npc))
        {
            message = "遇到巡兽，已撤至安全格待命";
            WorldMapSession.NotifyProgressChanged();
            return true;
        }
        bool counter = reaction == MountainReaction.Counter;
        if (Hurt(npc, day, counter ? 3 : 7))
        {
            Down(npc, day);
            message = $"{npc.Character.displayName}遇袭倒地，需要救援";
            return true;
        }
        if (counter) Award(npc, 1, day);
        message = counter ? "击退巡兽，继续原命令" : "绕过袭击，继续原命令";
        return false;
    }

    private static int DistanceToLair(int cell)
    {
        return LiveLairs(Progress).Select(s => HexCoord.Distance(Map.cells[cell].coord, Map.cells[s.cellIndex].coord))
            .DefaultIfEmpty(int.MaxValue).Min();
    }

    private static bool TryFlee(NPCRuntime npc)
    {
        int origin = npc.Character.mountainCellIndex;
        int center = WorldMapProgressRules.GetSectBase(Progress).cellIndex;
        var occupied = new HashSet<int>(VisibleRaiders());
        var queue = new Queue<int>();
        var visited = new HashSet<int> { origin };
        queue.Enqueue(origin);
        while (queue.Count != 0)
        {
            int current = queue.Dequeue();
            foreach (int next in Map.GetNeighborIndices(current))
            {
                if (!MountainOrders.Walkable(Map, next) || occupied.Contains(next) || !visited.Add(next)) continue;
                if ((next == center || DistanceToLair(next) > 1) && !Map.GetNeighborIndices(next).Any(occupied.Contains))
                {
                    npc.Character.mountainCellIndex = next;
                    return true;
                }
                queue.Enqueue(next);
            }
        }
        return false;
    }

    internal static bool HasGarrison(int cell) =>
        Progress?.mapSites?.Any(s => s.siteType == MapSiteType.BeastLair && s.cellIndex == cell &&
            s.revealState == MapContentRevealState.Discovered && s.siteState == MapSiteState.None) == true;

    internal static bool TryClear(NPCRuntime actor, int targetCell, int day, out bool continueFighting, out string message)
    {
        continueFighting = false;
        if (!At(actor, targetCell) || !HasGarrison(targetCell))
        { message = "清剿需要到达已发现且仍活跃的兽巢"; return false; }
        var site = Progress.mapSites.First(s => s.cellIndex == targetCell);
        int killed = Math.Min(site.mountainGuardCount, StrikePower(actor));
        site.mountainGuardCount -= killed;
        site.lastUpdatedDay = day;
        Award(actor, killed, day);
        if (site.mountainGuardCount > 0)
        {
            if (Hurt(actor, day, site.mountainGuardCount))
            {
                Down(actor, day);
                message = "清剿者倒地，守兽仍在";
            }
            else
            {
                continueFighting = true;
                message = $"正在交战，巢内余兽 {site.mountainGuardCount}";
            }
        }
        else
        {
            site.siteState = MapSiteState.Investigated;
            WorldMapContentRules.SynchronizeLegacyFlags(site);
            WorldLocationRules.SynchronizeFromMapSites(Map, Progress);
            site.mountainGuAwaitingDelivery = true;
            var s = State;
            if (!LiveLairs(Progress).Any())
            {
                s.outcome = MountainOutcome.Won;
                s.packs.Clear();
                message = "最后一处兽巢已清空，村寨获胜";
            }
            else if (s.phase == MountainRaidPhase.Gathering)
            {
                s.expectedDay += 7;
                message = s.warningStage > 0 ? $"兽巢已清除，攻城推迟到第 {s.expectedDay} 天" : "兽巢已清除，兽群集结推迟";
            }
            else message = "兽巢已清除";
            DeliverDrops();
            if (site.mountainGuAwaitingDelivery) message += "；仓库已满，战利蛊等待入库";
            Notice(message);
        }
        WorldMapSession.NotifyProgressChanged();
        return true;
    }

    internal static bool TryClear(NPCRuntime actor, int targetCell, int day, out string message) =>
        TryClear(actor, targetCell, day, out _, out message);

    private static void DeliverDrops()
    {
        var warehouse = WarehouseManager.Instance;
        if (warehouse == null) return;
        foreach (var site in Progress.mapSites.Where(s => s.mountainGuAwaitingDelivery))
        {
            uint roll = (uint)SeedDerivation.Derive(Map.effectiveSeed, "gu-" + site.siteId);
            string id = roll % 2 == 0 ? VillageEconomyRules.AttackGuId : VillageEconomyRules.DefenseGuId;
            var result = warehouse.TryApplyBatchSilently(new[] { new InventoryOperation(id, 1) });
            if (!result.Success) continue;
            site.mountainGuAwaitingDelivery = false;
            warehouse.PublishInventoryChanged();
        }
    }

    private static void Down(NPCRuntime npc, int day)
    {
        if (IsDown(npc.CharacterId)) return;
        State.wounded.Add(new MountainRescueWindow { characterId = npc.CharacterId, deadline = day + RescueDays });
        NPCManager.Instance.Injured(npc, RescueDays + 2, day);
        npc.Character.mountainReport = $"遭遇兽袭倒地，第 {day + RescueDays} 天结束前可救援";
        Notice($"{npc.Character.displayName}倒地，须于第 {day + RescueDays} 天结束前到场救援");
    }

    internal static bool TryRescue(NPCRuntime actor, int targetCell, int day, out string message)
    {
        if (!At(actor, targetCell)) { message = "救援者尚未到场"; return false; }
        var window = State.wounded.Where(w => w.deadline >= day && w.characterId != actor.CharacterId &&
            NPCManager.Instance.GetRuntime(w.characterId)?.Character.mountainCellIndex == targetCell)
            .OrderBy(w => w.deadline).ThenBy(w => w.characterId, StringComparer.Ordinal).FirstOrDefault();
        if (window == null) { message = "现场没有仍可救援的人"; return false; }
        var victim = NPCManager.Instance.GetRuntime(window.characterId);
        State.wounded.Remove(window);
        NPCManager.Instance.Injured(victim, 2, day);
        message = $"{victim.Character.displayName}已获现场救援，需休养两天";
        Notice(message);
        WorldMapSession.NotifyProgressChanged();
        return true;
    }

    private static void ResolveExpiredRescues(int day)
    {
        foreach (var window in State.wounded.ToArray())
        {
            var npc = NPCManager.Instance?.GetRuntime(window.characterId);
            if (npc == null || !npc.Character.IsAlive) { State.wounded.Remove(window); continue; }
            if (day < window.deadline) continue;
            State.wounded.Remove(window);
            bool died = NPCManager.Instance.Kill(npc, "倒地后未及时得到救援", day);
            Notice(died ? $"{npc.Character.displayName}伤重身亡" : $"{npc.Character.displayName}死里逃生，留下永久创伤");
        }
    }
}
