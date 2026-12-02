using System;
using System.Collections.Generic;
using System.Linq;
using Cultivation4X.WorldMap;

// 日结由 ExternalThreatRules 调用。所有持久状态在地图地点、角色和本局威胁快照。
internal static partial class MountainThreatRules
{
    internal const int MaxIntegrity = 18;
    internal const int StartingGuards = 4;
    internal const int BeastsPerLair = 6;
    internal const int ExpansionInterval = 60;
    internal const int RescueDays = 4;
    private const int OmenDays = 35;
    private const int WarningDays = 10;
    private const string LairPrefix = "mountain_lair_";
    private static WorldMap Map => WorldMapSession.Current;
    private static WorldMapProgressState Progress => WorldMapSession.Progress;
    private static FoundingState Founding => PlayerManager.Instance?.playerData?.founding;
    private static MountainThreatState State => OnMountain ? Founding?.externalThreat?.mountain : null;
    internal static bool OnMountain => Map?.generationSettings?.singleMountain == true;
    internal static bool IsTerminal => State != null && State.outcome != MountainOutcome.Playing;
    internal static bool IsDown(string id) => State?.wounded?.Any(w => w.characterId == id) == true;
    internal static IEnumerable<int> VisibleRaiders() =>
        State?.packs?.Where(p => p.count > 0).Select(p => p.cellIndex).Distinct() ?? Enumerable.Empty<int>();

    internal static string DescribeCell(int cell)
    {
        if (State == null || cell < 0) return "";
        int attackers = State.packs.Where(p => p.cellIndex == cell).Sum(p => p.count);
        var site = LiveLairs(Progress).FirstOrDefault(l => l.cellIndex == cell &&
            l.revealState == MapContentRevealState.Discovered);
        string lair = site == null ? "" : $"巢中守兽 {site.mountainGuardCount}";
        return attackers > 0 ? $"攻城怪物 {attackers}" + (lair.Length > 0 ? "　" + lair : "") : lair;
    }

    internal static bool IsValidLairId(MapSiteData site) =>
        site?.siteType == MapSiteType.BeastLair && (site.siteId == WorldMapContentRules.CandidateId(MapSiteType.BeastLair)
        || site.siteId == LairPrefix + site.cellIndex);

    private static IEnumerable<MapSiteData> LiveLairs(WorldMapProgressState progress) =>
        progress.mapSites.Where(s => s.siteType == MapSiteType.BeastLair && s.siteState == MapSiteState.None);

    // 返回步行距离。村中心和怪群沿同一套非水域六角邻接移动。
    private static Dictionary<int, int> WalkingDistances(WorldMap map, int origin)
    {
        var distances = new Dictionary<int, int>();
        if (!MountainOrders.Walkable(map, origin)) return distances;
        var frontier = new Queue<int>();
        frontier.Enqueue(origin);
        distances.Add(origin, 0);
        while (frontier.Count > 0)
        {
            int cell = frontier.Dequeue();
            foreach (int next in map.GetNeighborIndices(cell))
            {
                if (!MountainOrders.Walkable(map, next) || distances.ContainsKey(next)) continue;
                distances.Add(next, distances[cell] + 1);
                frontier.Enqueue(next);
            }
        }
        return distances;
    }

    private static bool Available(WorldMap map, WorldMapProgressState progress, VillageState village, int cell)
    {
        return MountainOrders.Walkable(map, cell) && string.IsNullOrEmpty(map.cells[cell].locationId)
            && !progress.mapSites.Any(s => s.cellIndex == cell)
            && !progress.resourceNodes.Any(n => n.cellIndex == cell)
            && !progress.functionalZones.Any(z => z.cellIndex == cell)
            && !VillageEconomyRules.Occupies(village, cell);
    }

    internal static bool CanFound(WorldMap map, WorldMapProgressState progress, int center)
    {
        var distances = WalkingDistances(map, center);
        if (LiveLairs(progress).Any(s => distances.TryGetValue(s.cellIndex, out int steps) && steps >= 3))
            return true;
        // 选址会先将占据中心的一个候选地点顺延。给顺延和不可达兽巢各留一个位置。
        int required = progress.mapSites.Any(s => s.cellIndex == center && s.siteType != MapSiteType.BeastLair) ? 2 : 1;
        return distances.Where(pair => pair.Value >= 3 && Available(map, progress, null, pair.Key))
            .Take(required).Count() == required;
    }

    internal static void Initialize(WorldMap map, WorldMapProgressState progress, FoundingState founding, int day)
    {
        if (founding.externalThreat.mountain != null) return;
        var center = WorldMapProgressRules.GetSectBase(progress);
        var distances = WalkingDistances(map, center.cellIndex);
        var first = LiveLairs(progress).Single();
        var available = distances.Where(pair => pair.Value >= 3 && Available(map, progress, founding.village, pair.Key))
            .OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key).Select(pair => pair.Key).ToList();
        if (!distances.TryGetValue(first.cellIndex, out int steps) || steps < 3)
        {
            if (available.Count == 0) throw new InvalidOperationException("可步行区域内没有容纳兽巢的格子");
            first.cellIndex = available[0];
            available.RemoveAt(0);
        }
        first.mountainGuardCount = StartingGuards;
        for (int i = 0; i < 2 && available.Count > 0; i++)
        {
            int target = available.OrderByDescending(c => LiveLairs(progress).Min(s =>
                HexCoord.Distance(map.cells[c].coord, map.cells[s.cellIndex].coord))).ThenBy(c => c).First();
            CreateLair(progress, target);
            available.Remove(target);
        }
        var state = new MountainThreatState { centerIntegrity = MaxIntegrity, lastProcessedDay = day };
        founding.externalThreat.mountain = state;
        ScheduleYear(state, map.effectiveSeed, GameCalendarRules.FromActiveDay(day + 1, 0).year, day);
    }

    private static void CreateLair(WorldMapProgressState progress, int cell)
    {
        var site = WorldMapContentRules.CreateCandidate(MapSiteType.BeastLair, cell);
        site.siteId = LairPrefix + cell;
        site.mountainGuardCount = StartingGuards;
        progress.mapSites.Add(site);
    }

    private static void ScheduleYear(MountainThreatState state, int seed, int year, int day)
    {
        int jitter = (int)((uint)SeedDerivation.Derive(seed, "mountain-year-" + year) % 45u);
        state.raidYear = year;
        state.expectedDay = Math.Max(day + WarningDays + 1, (year - 1) * GameCalendarRules.DaysPerYear + 235 + jitter);
        state.phase = MountainRaidPhase.Gathering;
        state.warningStage = 0;
        state.firstGoal = state.endGoal = state.killCount = 0;
    }

    private static void Notice(string text)
    {
        if (State != null) State.latestNotice = text;
        TimeManager.Instance?.RecordThreatNotice(text);
    }

    internal static string Summary(bool showGoals = true)
    {
        var s = State;
        if (s == null) return "选址建寨后开始守山";
        if (s.outcome == MountainOutcome.Won) return "全山兽巢已清除，村寨获胜";
        if (s.outcome == MountainOutcome.Lost) return "村中心失守，击杀未达首个目标，本局失败";
        string status = s.phase == MountainRaidPhase.Attacking
            ? (showGoals ? $"兽群攻寨　击杀 {s.killCount}/{s.endGoal}　存续目标 {s.firstGoal}" : "兽群攻寨")
            : s.phase == MountainRaidPhase.Ended
                ? (showGoals ? $"本年度攻城已结束　击杀 {s.killCount}/{s.endGoal}" : "本年度攻城已结束")
            : s.warningStage == 0 ? "山中尚无攻城征兆"
            : s.warningStage == 1 ? $"山中兽踪增多，预计第 {s.expectedDay} 天集结"
            : $"攻城预警：预计第 {s.expectedDay} 天袭来";
        string rescues = string.Join("、", s.wounded.OrderBy(w => w.deadline).Select(w =>
            $"{NPCManager.Instance?.GetRuntime(w.characterId)?.Character.displayName ?? w.characterId}（第{w.deadline}天前）"));
        return status + $"　村中心 {s.centerIntegrity}/{MaxIntegrity}"
            + (string.IsNullOrEmpty(s.latestNotice) ? "" : "\n" + s.latestNotice)
            + (rescues.Length == 0 ? "" : "\n待救：" + rescues);
    }

    internal static void ProcessDay(int day)
    {
        var state = State;
        if (state == null || IsTerminal || state.lastProcessedDay >= day) return;
        state.lastProcessedDay = day;
        ResolveExpiredRescues(day);
        foreach (var npc in LivingFighters().Where(n => n.CurrentMission == null && n.State == NPCState.Idle).ToList())
        {
            ResolveEncounter(npc, npc.Character.mountainReaction, day, out string report);
            if (report != null) npc.Character.mountainReport = report;
        }
        DeliverDrops();
        if (state.phase == MountainRaidPhase.Ended && GameCalendarRules.FromActiveDay(day, 0f).year > state.raidYear)
            ScheduleYear(state, Map.effectiveSeed, GameCalendarRules.FromActiveDay(day, 0f).year, day);
        if (day % ExpansionInterval == 0) ExpandOne(day);
        if (state.phase == MountainRaidPhase.Gathering)
        {
            int until = state.expectedDay - day;
            if (until <= 0) BeginRaid();
            else if (until <= WarningDays && state.warningStage < 2)
            {
                state.warningStage = 2;
                Notice($"攻城预警：兽群预计第 {state.expectedDay} 天开始进攻，请安排回防。");
            }
            else if (until <= OmenDays && state.warningStage == 0)
            {
                state.warningStage = 1;
                Notice("山中兽踪骤增，兽群开始聚集。");
            }
        }
        if (state.phase == MountainRaidPhase.Attacking) AdvancePacks(day);
    }

    private static void ExpandOne(int day)
    {
        var lairs = LiveLairs(Progress).OrderBy(s => s.cellIndex).ToList();
        if (lairs.Count == 0) return;
        int center = WorldMapProgressRules.GetSectBase(Progress).cellIndex;
        var emptyLairs = Progress.mapSites.Where(s => s.siteType == MapSiteType.BeastLair &&
            s.siteState == MapSiteState.Investigated && !s.mountainGuAwaitingDelivery).ToDictionary(s => s.cellIndex);
        var cells = lairs.SelectMany(s => Map.GetNeighborIndices(s.cellIndex)).Distinct()
            .Where(c => HexCoord.Distance(Map.cells[c].coord, Map.cells[center].coord) >= 2 &&
                (emptyLairs.ContainsKey(c) || Available(Map, Progress, Founding.village, c))).OrderBy(c => c).ToList();
        if (cells.Count == 0) return;
        int pick = (int)((uint)SeedDerivation.Derive(Map.effectiveSeed, "nest-growth-" + day) % (uint)cells.Count);
        int target = cells[pick];
        if (emptyLairs.TryGetValue(target, out var reclaimed))
        {
            reclaimed.siteState = MapSiteState.None;
            reclaimed.mountainGuardCount = StartingGuards;
            reclaimed.revealState = MapContentRevealState.Hidden;
            reclaimed.discoveredDay = reclaimed.lastUpdatedDay = -1;
            WorldMapContentRules.SynchronizeLegacyFlags(reclaimed);
            WorldLocationRules.SynchronizeFromMapSites(Map, Progress);
        }
        else CreateLair(Progress, target);
        // 新形成的巢可以在下一次现场探查中发现；历史上曾探过的格也允许复查。
        WorldMapSession.NotifyProgressChanged();
    }

    private static void BeginRaid()
    {
        var state = State;
        foreach (var site in LiveLairs(Progress).OrderBy(s => s.cellIndex))
            state.packs.Add(new MountainBeastPack { cellIndex = site.cellIndex, count = BeastsPerLair });
        state.firstGoal = state.packs.Count * 2;
        state.endGoal = state.packs.Sum(p => p.count);
        state.phase = MountainRaidPhase.Attacking;
        Notice($"兽群出巢：来敌 {state.endGoal}，最低守城目标 {state.firstGoal}。");
    }

    private static void AdvancePacks(int day)
    {
        var state = State;
        int center = WorldMapProgressRules.GetSectBase(Progress).cellIndex;
        var distance = WalkingDistances(Map, center);
        var defenders = LivingFighters().OrderBy(n => n.CharacterId, StringComparer.Ordinal).ToList();
        foreach (var pack in state.packs)
        {
            if (pack.cellIndex != center)
                pack.cellIndex = Map.GetNeighborIndices(pack.cellIndex).First(c =>
                    distance.TryGetValue(c, out int d) && d < distance[pack.cellIndex]);
        }
        foreach (var fighter in defenders)
        {
            var pack = state.packs.FirstOrDefault(p => p.count > 0 && p.cellIndex == fighter.Character.mountainCellIndex);
            if (pack == null) continue;
            bool guarding = pack.cellIndex == center && fighter.CurrentMission == null;
            var reaction = guarding ? MountainReaction.Counter :
                (fighter.CurrentMission?.MountainOrder?.reaction ?? fighter.Character.mountainReaction);
            fighter.Character.mountainLastEncounterDay = day;
            if (reaction == MountainReaction.Flee && TryFlee(fighter))
            {
                fighter.Character.mountainReport = "遭遇攻城兽群，已撤至安全格待命";
                if (fighter.CurrentMission?.MountainOrder != null) fighter.CurrentMission.CompleteMission();
                continue;
            }
            if (reaction != MountainReaction.Counter)
            {
                fighter.Character.mountainReport = reaction == MountainReaction.Ignore
                    ? "遭遇攻城兽群，按令无视，继续原行动" : "兽群包围，暂无安全退路";
                if (Hurt(fighter, day, pack.count)) Down(fighter, day);
                continue;
            }
            int kills = Math.Min(pack.count, StrikePower(fighter));
            pack.count -= kills;
            state.killCount += kills;
            Award(fighter, kills, day);
            fighter.Character.mountainReport = $"迎击攻城兽群，击杀 {kills} 只";
            if (pack.count > 0 && Hurt(fighter, day, pack.count)) Down(fighter, day);
        }
        state.packs.RemoveAll(p => p.count == 0);
        if (state.killCount >= state.endGoal)
        {
            EndRaid(false);
            return;
        }
        int impact = state.packs.Where(p => p.cellIndex == center).Sum(p => p.count);
        state.centerIntegrity = Math.Max(0, state.centerIntegrity - impact);
        if (impact > 0 && state.centerIntegrity == 0) EndRaid(true);
        WorldMapSession.NotifyProgressChanged();
    }

    private static void EndRaid(bool breached)
    {
        var s = State;
        s.raidYear = GameCalendarRules.FromActiveDay(s.lastProcessedDay, 0f).year;
        s.phase = MountainRaidPhase.Ended;
        s.packs.Clear();
        if (breached && s.killCount < s.firstGoal)
        {
            s.outcome = MountainOutcome.Lost;
            Notice("村中心被攻破，击杀未达第一目标，村寨陷落。");
        }
        else if (breached)
        {
            int surviving = s.endGoal - s.killCount;
            int lost = (int)Math.Ceiling(Founding.village.population * (double)surviving / (2 * s.endGoal));
            int buildings = (int)Math.Ceiling(3d * surviving / s.endGoal);
            VillageEconomyRules.ApplyRaidLoss(Founding.village, lost, buildings);
            Notice($"村中心失守，击杀 {s.killCount}/{s.endGoal}，村寨得以存续。可派人重建村中心。");
        }
        else Notice("守城成功，攻城兽群已尽数消灭。");
        WorldMapSession.NotifyProgressChanged();
    }

    internal static bool TryRebuildCenter(NPCRuntime actor, int targetCell, int day, out string message)
    {
        if (!At(actor, targetCell) || WorldMapProgressRules.GetSectBase(Progress)?.cellIndex != targetCell
            || State.phase == MountainRaidPhase.Attacking || State.centerIntegrity >= MaxIntegrity)
        { message = "需在受损村中心现场、攻城结束后修复"; return false; }
        State.centerIntegrity = MaxIntegrity;
        message = "村中心重建完成";
        Notice(message);
        return true;
    }
}
