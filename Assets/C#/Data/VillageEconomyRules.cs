using System;
using System.Linq;
using Cultivation4X.WorldMap;

public static partial class VillageEconomyRules
{
    public const string FlowerId = "awakening_flower";
    public const string GrainId = "village_grain";
    public const int FirstCareDay = 30;
    public const int SecondCareDay = 60;
    public const int CareWindowDays = 5;
    public const int HarvestDay = 90;
    public const int AdultAge = 16;
    private const int StartingPopulation = 48;
    private const int WorkersPerSite = 2;

    private static int Year(int day) => GameCalendarRules.FromActiveDay(day, 0f).year;
    private static int SeasonDay(int day) => (Math.Max(1, day) - 1) % GameCalendarRules.DaysPerYear + 1;
    public static int RequiredBuildingDays(VillageBuildingKind kind) =>
        kind == VillageBuildingKind.Farm ? 2 : 3;

    public static void Initialize(FoundingState founding, int centerCell, int day)
    {
        if (founding?.village == null || centerCell < 0)
            throw new ArgumentException("初始化村务需要已选定的村中心");
        VillageState village = founding.village;
        if (village.economy != null) return;
        village.population = StartingPopulation;
        village.economy = new VillageEconomyState
        {
            chiefId = founding.selectedFounderIds.First(), lastProcessedDay = day, stockYear = Year(day)
        };
        // 普通人用同龄人口组计数。开局其余成年人口已有参典经历。
        for (int month = 1; month <= 4; month++)
            village.economy.children.Add(new VillageAgeCohort
                { adultDay = day + month * GameCalendarRules.DaysPerMonth, count = 1 });
        for (int year = 1; year < AdultAge; year++)
            village.economy.children.Add(new VillageAgeCohort
                { adultDay = day + year * GameCalendarRules.DaysPerYear, count = 2 });
        village.economy.candidates.Add(new VillageAgeCohort { adultDay = day, count = 4 });
        RecountLabor(village);
    }

    private static void RecountLabor(VillageState village)
    {
        village.totalLabor = village.population - village.economy.children.Sum(group => group.count);
    }

    public static int AvailableBuilders(VillageState village)
    {
        if (village?.economy == null) return 0;
        int ordinaryCrews = village.economy.buildings.Count(b => !b.completed && b.kind != VillageBuildingKind.FlowerGarden);
        return Math.Max(0, village.totalLabor - village.reservedLabor - WorkersPerSite * ordinaryCrews);
    }

    public static bool Occupies(VillageState village, int cell) =>
        village?.economy?.buildings.Any(b => b.cellIndex == cell) == true;

    public static bool TryStartBuilding(FoundingState founding, WorldMap map, WorldMapProgressState progress,
        int cell, VillageBuildingKind kind, int day, out string reason)
    {
        VillageState village = founding?.village;
        if (village?.economy == null || !Enum.IsDefined(typeof(VillageBuildingKind), kind) ||
            !WorldMapProgressRules.IsValidCell(map, cell) ||
            !WorldMapProgressRules.IsValidCell(map, founding.selectedWorldCellIndex) || progress == null)
            return Fail("请选择有效的村寨地块", out reason);
        int center = founding.selectedWorldCellIndex;
        if (cell == center || !map.cells[cell].isBuildable || Occupies(village, cell) ||
            SectFunctionalZoneRules.GetZone(progress, cell) != null ||
            SectFunctionalZoneRules.HasConflictingContent(map, progress, cell))
            return Fail("该格无法建设", out reason);
        bool byCenter = map.GetNeighborIndices(center).Contains(cell);
        if (kind == VillageBuildingKind.FlowerGarden && !byCenter)
            return Fail("花圃须建在村中心灵泉的邻格", out reason);
        if (!byCenter && !map.GetNeighborIndices(cell).Any(i =>
            village.economy.buildings.Any(b => b.completed && b.cellIndex == i)))
            return Fail("建筑须与村中心或现有建筑相邻", out reason);
        if (kind != VillageBuildingKind.FlowerGarden && AvailableBuilders(village) < WorkersPerSite)
            return Fail("需要两名空闲普通村民", out reason);
        village.economy.buildings.Add(new VillageBuildingState
            { cellIndex = cell, kind = kind, plannedDay = day });
        reason = null;
        return true;
    }

    public static bool EndsStationToday(FoundingState founding, int cell, int day) =>
        founding?.village?.economy?.buildings.Any(b => b.cellIndex == cell &&
            b.kind == VillageBuildingKind.FlowerGarden && b.completed && b.flowerYear <= Year(day) &&
            (b.harvestedYear == Year(day) || SeasonDay(day) >= HarvestDay)) == true;

    public static bool TryWork(FoundingState founding, NPCManager roster, WarehouseManager warehouse,
        CharacterState actor, VillageWorkKind work, int cell, int day, out string reason)
    {
        if (founding?.village?.economy == null || actor == null || !actor.IsAlive ||
            actor.realm == CultivationRealm.Mortal || actor.mountainCellIndex != cell || day < 1 ||
            roster == null || !ReferenceEquals(roster.GetRuntime(actor.characterId)?.Character, actor))
            return Fail("修炼者须先到场", out reason);
        if (work == VillageWorkKind.HostCeremony)
        {
            if (cell != founding.selectedWorldCellIndex || actor.characterId != founding.village.economy.chiefId)
                return Fail("由村长在村中心主持", out reason);
            return TryHostCeremony(founding, roster, warehouse, day, out reason);
        }
        VillageBuildingState garden = founding.village.economy.buildings.FirstOrDefault(b =>
            b.cellIndex == cell && b.kind == VillageBuildingKind.FlowerGarden);
        if (garden == null) return Fail("此处尚未规划花圃", out reason);
        if (garden.lastWorkDay >= day) return Fail("花圃今日工作已完成", out reason);
        if (work == VillageWorkKind.BuildFlowerGarden && !garden.completed)
        {
            int otherLeaders = founding.village.economy.buildings.Count(b => b.kind == VillageBuildingKind.FlowerGarden &&
                b.lastBuildDay == day);
            if (AvailableBuilders(founding.village) < WorkersPerSite * (1 + otherLeaders))
                return Fail("花圃施工需要两名空闲村民随队", out reason);
            garden.lastBuildDay = day;
            garden.workDays++;
            garden.completed = garden.workDays >= RequiredBuildingDays(garden.kind);
            if (garden.completed)
                garden.flowerYear = SeasonDay(day) < HarvestDay ? Year(day) : Year(day) + 1;
        }
        else if (work == VillageWorkKind.TendFlowers && garden.completed && garden.flowerYear <= Year(day) &&
                 garden.harvestedYear < Year(day) && SeasonDay(day) <= HarvestDay)
        {
            BeginFlowerSeason(garden, Year(day));
            int season = SeasonDay(day);
            if (season >= FirstCareDay && season < FirstCareDay + CareWindowDays) garden.careMask |= 1;
            if (season >= SecondCareDay && season < SecondCareDay + CareWindowDays) garden.careMask |= 2;
            garden.tendedDays++;
        }
        else return Fail("当前没有可执行的花圃工作", out reason);
        garden.lastWorkDay = day;
        reason = null;
        return true;
    }

    private static void BeginFlowerSeason(VillageBuildingState building, int year)
    {
        if (building.flowerYear == year) return;
        building.careMask = 0;
        building.tendedDays = 0;
        building.flowerYear = year;
    }

    public static void ProcessDay(FoundingState founding, WarehouseManager warehouse, int day)
    {
        VillageState village = founding?.village;
        VillageEconomyState economy = village?.economy;
        if (economy == null || day <= economy.lastProcessedDay) return;
        if (warehouse == null) throw new InvalidOperationException("村务日结缺少仓库");
        for (int next = economy.lastProcessedDay + 1; next <= day; next++)
        {
            int year = Year(next);
            if (economy.stockYear != year)
            {
                int expired = warehouse.GetItemCount(FlowerId);
                if (expired > 0) ApplyStock(warehouse, FlowerId, -expired);
                economy.stockYear = year;
            }
            MatureCohorts(village, next);
            int workers = Math.Max(0, village.totalLabor - village.reservedLabor);
            foreach (VillageBuildingState building in economy.buildings)
            {
                if (!building.completed && building.kind != VillageBuildingKind.FlowerGarden &&
                    next > building.plannedDay && workers >= WorkersPerSite)
                {
                    workers -= WorkersPerSite;
                    building.workDays++;
                    building.completed = building.workDays >= RequiredBuildingDays(building.kind);
                }
                if (building.kind != VillageBuildingKind.FlowerGarden || !building.completed ||
                    building.flowerYear > year) continue;
                BeginFlowerSeason(building, year);
                if (SeasonDay(next) != HarvestDay || building.harvestedYear >= year) continue;
                int cared = (building.careMask & 1) + ((building.careMask >> 1) & 1);
                int flowers = cared == 0 ? 0 : 2 * cared + Math.Min(3, building.tendedDays / 10);
                if (flowers > 0) StoreHarvest(warehouse, FlowerId, flowers);
                building.harvestedYear = year;
            }
            if (next % GameCalendarRules.DaysPerMonth == 0) SettleVillageMonth(village, warehouse, next);
            economy.lastProcessedDay = next;
        }
    }

    private static void MatureCohorts(VillageState village, int day)
    {
        VillageEconomyState economy = village.economy;
        for (int i = economy.children.Count - 1; i >= 0; i--)
        {
            VillageAgeCohort group = economy.children[i];
            if (group.adultDay > day) continue;
            economy.candidates.Add(group);
            economy.children.RemoveAt(i);
        }
        RecountLabor(village);
    }

    private static void SettleVillageMonth(VillageState village, WarehouseManager warehouse, int day)
    {
        VillageEconomyState economy = village.economy;
        int farms = economy.buildings.Count(b => b.completed && b.kind == VillageBuildingKind.Farm);
        if (farms > 0) StoreHarvest(warehouse, GrainId, farms * 2);
        int beds = StartingPopulation + 4 * economy.buildings.Count(b => b.completed && b.kind == VillageBuildingKind.House);
        if (village.population >= beds || !warehouse.RemoveItem(GrainId, 2)) return;
        village.population++;
        economy.children.Add(new VillageAgeCohort { count = 1, adultDay = day + AdultAge * GameCalendarRules.DaysPerYear });
    }

    private static void StoreHarvest(WarehouseManager warehouse, string item, int produced)
    {
        ItemData definition = ItemDatabase.FindDefinition(item);
        if (definition == null) throw new InvalidOperationException("村务产物配置缺失：" + item);
        int accepted = Math.Min(produced, int.MaxValue - warehouse.GetItemCount(item));
        if (accepted > 0 && !warehouse.TryAddItem(item, accepted)) accepted = 0;
        if (accepted < produced)
            TimeManager.Instance?.RecordDayNotice($"{definition.itemName}收获 {produced}，入库 {accepted}，仓库未能收下 {produced - accepted}。");
    }

    private static void ApplyStock(WarehouseManager warehouse, string item, int delta)
    {
        InventoryBatchResult change = warehouse.TryApplyBatch(new[] { new InventoryOperation(item, delta) });
        if (!change.Success) throw new InvalidOperationException(change.Reason);
    }

    public static void ApplyRaidLoss(VillageState village, int populationLoss, int buildingsLost)
    {
        if (village?.economy == null) return;
        VillageEconomyState economy = village.economy;
        int victims = Math.Min(village.population, Math.Max(0, populationLoss));
        int children = economy.children.Sum(group => group.count);
        int previouslyTested = village.population - children - economy.eligibleAdults;
        int remaining = Math.Max(0, victims - previouslyTested);
        for (int i = economy.candidates.Count - 1; i >= 0 && remaining > 0; i--)
        {
            VillageAgeCohort group = economy.candidates[i];
            int affected = Math.Min(remaining, group.count);
            group.count -= affected;
            remaining -= affected;
            if (group.count == 0) economy.candidates.RemoveAt(i);
        }
        for (int i = economy.children.Count - 1; i >= 0 && remaining > 0; i--)
        {
            VillageAgeCohort group = economy.children[i];
            int affected = Math.Min(remaining, group.count);
            group.count -= affected;
            remaining -= affected;
            if (group.count == 0) economy.children.RemoveAt(i);
        }
        village.population -= victims;
        RecountLabor(village);
        int destroyed = Math.Min(Math.Max(0, buildingsLost), economy.buildings.Count);
        if (destroyed > 0) economy.buildings.RemoveRange(economy.buildings.Count - destroyed, destroyed);
    }

    private static bool Fail(string message, out string reason)
    {
        reason = message;
        return false;
    }
}

