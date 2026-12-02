using System;
using System.Collections.Generic;
using System.Linq;
using Cultivation4X.WorldMap;
using Newtonsoft.Json;
using NUnit.Framework;
using UnityEngine;

public class VillageEconomyTests
{
    private const int Center = 12;
    private GameObject root;
    private FoundingState founding;
    private NPCManager roster;
    private WarehouseManager warehouse;
    private WorldMap map;
    private WorldMapProgressState progress;
    private CharacterState Chief => roster.GetRuntime("chief").Character;
    private VillageEconomyState Economy => founding.village.economy;

    [SetUp]
    public void SetUp()
    {
        NPCManager.Instance = null;
        WarehouseManager.Instance = null;
        ItemDatabase.Instance = null;
        TimeManager.Instance = null;
        PlayerManager.Instance = null;
        root = new GameObject("Village Economy Test");
        roster = root.AddComponent<NPCManager>();
        NPCManager.Instance = roster;
        warehouse = root.AddComponent<WarehouseManager>();
        WarehouseManager.Instance = warehouse;
        ItemDatabase.Instance = root.AddComponent<ItemDatabase>();
        warehouse.warehouseData = new WarehouseData();
        roster.RestoreCharacters(new[] { new CharacterState {
            characterId = "chief", displayName = "村长", hasGeneratedProfile = true,
            mountainCellIndex = Center, realm = CultivationRealm.QiRefining
        }});
        founding = new FoundingState { selectedWorldCellIndex = Center, sectCreated = true,
            selectedFounderIds = new List<string> { "chief" } };
        map = new WorldMap { width = 5, height = 5, cells = Enumerable.Range(0, 25).Select(i => new WorldCell
            { index = i, coord = new HexCoord(i % 5, i / 5), landform = LandformType.Plain, isBuildable = true }).ToArray() };
        map.generationSettings = new MapGenerationSettings { singleMountain = true };
        progress = new WorldMapProgressState();
        VillageEconomyRules.Initialize(founding, Center, 0);
    }

    [TearDown]
    public void TearDown()
    {
        foreach (NPCRuntime person in roster.GetAllNPC())
            if (person.Data != null && person.Data.hideFlags == HideFlags.DontSave)
                UnityEngine.Object.DestroyImmediate(person.Data);
        UnityEngine.Object.DestroyImmediate(root);
        NPCManager.Instance = null;
        WarehouseManager.Instance = null;
        ItemDatabase.Instance = null;
        PlayerManager.Instance = null;
    }

    [Test]
    public void HouseFarmAndGarden_ShareWorkforceAndReserveDistinctCells()
    {
        int[] cells = map.GetNeighborIndices(Center).Take(3).ToArray();
        int labor = VillageEconomyRules.AvailableBuilders(founding.village);
        Build(cells[0], VillageBuildingKind.House);
        Build(cells[1], VillageBuildingKind.Farm);
        Build(cells[2], VillageBuildingKind.FlowerGarden);
        Assert.AreEqual(labor - 4, VillageEconomyRules.AvailableBuilders(founding.village));
        Assert.IsFalse(VillageEconomyRules.TryStartBuilding(founding, map, progress, cells[0], VillageBuildingKind.Farm, 0, out _));
        Settle(3);
        Assert.IsTrue(Economy.buildings.Take(2).All(b => b.completed));
        Assert.AreEqual(0, Economy.buildings[2].workDays);
        Assert.IsFalse(Work(VillageWorkKind.BuildFlowerGarden, cells[2], 4));
        Chief.mountainCellIndex = cells[2];
        for (int d = 4; d <= 6; d++) { Assert.IsTrue(Work(VillageWorkKind.BuildFlowerGarden, cells[2], d)); Settle(d); }
        Assert.IsTrue(Economy.buildings[2].completed);
        int population = founding.village.population;
        Settle(30);
        Assert.AreEqual(population + 1, founding.village.population);
        Assert.AreEqual(0, warehouse.GetItemCount(VillageEconomyRules.GrainId));
        VillageEconomyRules.ApplyRaidLoss(founding.village, 3, 1);
        Assert.AreEqual(population - 2, founding.village.population);
        Assert.IsFalse(VillageEconomyRules.Occupies(founding.village, cells[2]));
        Validate(30);
    }

    [TestCase(0, 0)]
    [TestCase(1, 2)]
    [TestCase(2, 4)]
    [TestCase(3, 7)]
    public void AnnualHarvest_CareLossAndResidenceBonus_AreIdempotent(int care, int expected)
    {
        int cell = CompleteGarden();
        for (int d = 4; d <= VillageEconomyRules.HarvestDay; d++)
        {
            if (care == 3 || care >= 1 && d == VillageEconomyRules.FirstCareDay ||
                care >= 2 && d == VillageEconomyRules.SecondCareDay)
                Assert.IsTrue(Work(VillageWorkKind.TendFlowers, cell, d));
            Settle(d);
        }
        Settle(VillageEconomyRules.HarvestDay);
        Assert.AreEqual(expected, warehouse.GetItemCount(VillageEconomyRules.FlowerId));
        Validate(VillageEconomyRules.HarvestDay);
        Settle(GameCalendarRules.DaysPerYear + 1);
        Assert.AreEqual(0, warehouse.GetItemCount(VillageEconomyRules.FlowerId));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void Ceremony_AutomaticSeatsAndStableRosterIncludingZeroTalent(bool allFail)
    {
        int cell = CompleteGarden();
        for (int d = 4; d <= VillageEconomyRules.HarvestDay; d++)
        {
            if (d == VillageEconomyRules.FirstCareDay) Assert.IsTrue(Work(VillageWorkKind.TendFlowers, cell, d));
            Settle(d);
        }
        int day = VillageEconomyRules.HarvestDay;
        int candidates = Economy.eligibleAdults;
        int population = founding.village.population;
        founding.worldSeed = Enumerable.Range(0, 1000).First(seed =>
        {
            var roll = new System.Random(unchecked(seed * 19349663 ^ 73856093));
            return allFail ? roll.Next(100) >= 40 && roll.Next(100) >= 40 : roll.Next(100) < 40;
        });
        Chief.mountainCellIndex = Center;
        Assert.IsTrue(Work(VillageWorkKind.HostCeremony, Center, day));
        Assert.AreEqual(candidates - 2, Economy.eligibleAdults);
        Assert.AreEqual(2, Economy.lastTested);
        Assert.AreEqual(allFail, Economy.lastAwakened == 0);
        Assert.AreEqual(population - Economy.lastAwakened, founding.village.population);
        Assert.AreEqual(0, warehouse.GetItemCount(VillageEconomyRules.FlowerId));
        Assert.AreEqual(1 + Economy.lastAwakened, roster.GetAllNPC().Count);
        Assert.IsTrue(roster.GetAllNPC().All(npc => npc.Character.mountainCellIndex == Center));
        var restored = JsonConvert.DeserializeObject<FoundingState>(JsonConvert.SerializeObject(founding));
        founding = restored;
        Assert.IsFalse(Work(VillageWorkKind.HostCeremony, Center, day));
        Validate(day);
    }

    [Test]
    public void TalentLimitsGrowthAndGu_FailedReplacementRetainsOldGu()
    {
        Chief.spiritRoot.quality = SpiritRootQuality.Mixed;
        var other = new CharacterState { characterId = "other", spiritRoot = new SpiritRootData { quality = SpiritRootQuality.High } };
        VillageEconomyRules.GainBattleExperience(Chief, 100, 42);
        VillageEconomyRules.GainBattleExperience(other, 100, 42);
        Assert.AreEqual(1, Chief.traitIds.Count);
        Assert.AreEqual(4, other.traitIds.Count);
        Assert.Greater(other.combatExperience, Chief.combatExperience);
        Assert.IsTrue(warehouse.TryAddItem(VillageEconomyRules.AttackGuId, 1));
        Assert.IsTrue(VillageEconomyRules.TryBindGu(Chief, warehouse, VillageEconomyRules.AttackGuId, -1, out _));
        Assert.IsFalse(VillageEconomyRules.TryBindGu(Chief, warehouse, VillageEconomyRules.DefenseGuId, 0, out _));
        Assert.AreEqual(VillageEconomyRules.AttackGuId, Chief.bondedGu.Single());
        Assert.IsTrue(warehouse.TryAddItem(VillageEconomyRules.DefenseGuId, 1));
        Assert.IsFalse(VillageEconomyRules.TryBindGu(Chief, warehouse, VillageEconomyRules.DefenseGuId, -1, out _));
        Assert.IsTrue(VillageEconomyRules.TryBindGu(Chief, warehouse, VillageEconomyRules.DefenseGuId, 0, out _));
        Assert.AreEqual(0, warehouse.GetItemCount(VillageEconomyRules.AttackGuId));
        Assert.AreEqual(VillageEconomyRules.DefenseGuId, Chief.bondedGu.Single());
        Assert.IsTrue(VillageEconomyRules.TryDestroyGu(Chief, 0, out _));
        Assert.IsEmpty(Chief.bondedGu);
        Assert.AreEqual(0, warehouse.GetItemCount(VillageEconomyRules.DefenseGuId));
    }

    [Test]
    public void ChiefDeath_DestroysBondedGuAndSuccessorCanHost()
    {
        var player = root.AddComponent<PlayerManager>();
        PlayerManager.Instance = player;
        player.playerData.founding = founding;
        int cell = CompleteGarden();
        for (int day = 4; day <= VillageEconomyRules.HarvestDay; day++)
        {
            if (day == VillageEconomyRules.FirstCareDay) Assert.IsTrue(Work(VillageWorkKind.TendFlowers, cell, day));
            Settle(day);
        }
        founding.selectedFounderIds.Add("second");
        roster.AddAwakenedVillagers(new[] { new CharacterState { characterId = "second", displayName = "继任者",
            hasGeneratedProfile = true, mountainCellIndex = Center } });
        Chief.bondedGu.Add(VillageEconomyRules.AttackGuId);
        Assert.IsTrue(roster.Kill(roster.GetRuntime("chief"), "测试", VillageEconomyRules.HarvestDay));
        Assert.AreEqual("second", Economy.chiefId);
        Assert.AreEqual("chief", founding.selectedFounderIds[0]);
        Assert.IsEmpty(Chief.bondedGu);
        Assert.IsTrue(VillageEconomyRules.TryWork(founding, roster, warehouse, roster.GetRuntime("second").Character,
            VillageWorkKind.HostCeremony, Center, VillageEconomyRules.HarvestDay, out string reason), reason);
        Validate(VillageEconomyRules.HarvestDay);
    }

    [Test]
    public void AgeCohorts_PersistUntestedAdultsAndMatureOnSchedule()
    {
        int initialCandidates = Economy.eligibleAdults;
        Settle(29);
        Assert.AreEqual(initialCandidates, Economy.eligibleAdults);
        Settle(30);
        Assert.AreEqual(initialCandidates + 1, Economy.eligibleAdults);
        Settle(GameCalendarRules.DaysPerYear - 1);
        Assert.AreEqual(initialCandidates + 4, Economy.eligibleAdults);
        Settle(GameCalendarRules.DaysPerYear + 1);
        Assert.AreEqual(initialCandidates + 6, Economy.eligibleAdults);
        Validate(GameCalendarRules.DaysPerYear + 1);
    }

    [Test]
    public void CeremonyOnBirthday_IncludesThisDaysAdultsBeforeDailyEconomyRuns()
    {
        Settle(119);
        Economy.candidates.Clear();
        Assert.AreEqual(0, Economy.eligibleAdults);
        Assert.IsTrue(warehouse.TryAddItem(VillageEconomyRules.FlowerId, 1));
        Assert.IsTrue(Work(VillageWorkKind.HostCeremony, Center, 120));
        Assert.AreEqual(1, Economy.lastTested);
        Settle(120);
        Assert.AreEqual(0, Economy.eligibleAdults);
        Validate(120);
    }

    private int CompleteGarden()
    {
        int cell = map.GetNeighborIndices(Center).First();
        Build(cell, VillageBuildingKind.FlowerGarden);
        Chief.mountainCellIndex = cell;
        for (int d = 1; d <= 3; d++) { Assert.IsTrue(Work(VillageWorkKind.BuildFlowerGarden, cell, d)); Settle(d); }
        return cell;
    }

    [TestCase(false)]
    [TestCase(true)]
    public void HarvestAtQuantityLimit_CommitsWhatFitsBeforeFeedingAndCannotRepeat(bool alreadyAtLimit)
    {
        PrepareHarvest(true);
        int before = alreadyAtLimit ? int.MaxValue : int.MaxValue - 1;
        warehouse.warehouseData.items.Clear();
        Assert.IsTrue(warehouse.TryAddItem(VillageEconomyRules.FlowerId, before));
        Assert.IsTrue(warehouse.TryAddItem(VillageEconomyRules.GrainId, before));
        int population = founding.village.population;
        Settle(VillageEconomyRules.HarvestDay);
        Assert.AreEqual(int.MaxValue, warehouse.GetItemCount(VillageEconomyRules.FlowerId));
        Assert.AreEqual(int.MaxValue - 2, warehouse.GetItemCount(VillageEconomyRules.GrainId));
        Assert.AreEqual(population + 1, founding.village.population);
        founding = JsonConvert.DeserializeObject<FoundingState>(JsonConvert.SerializeObject(founding));
        Settle(VillageEconomyRules.HarvestDay);
        Assert.AreEqual(int.MaxValue - 2, warehouse.GetItemCount(VillageEconomyRules.GrainId));
        Assert.AreEqual(population + 1, founding.village.population);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void FullWarehouse_OnlyCapacityExemptCropsFit(bool exempt)
    {
        PrepareHarvest(true);
        warehouse.warehouseData.items.Clear();
        if (!exempt)
        {
            ItemDatabase.FindDefinition(VillageEconomyRules.FlowerId).tags.Remove("warehouse_capacity_exempt");
            ItemDatabase.FindDefinition(VillageEconomyRules.GrainId).tags.Remove("warehouse_capacity_exempt");
        }
        FillOrdinarySlots(warehouse.GetCapacity());
        Assert.AreEqual(0, warehouse.GetFreeSlotCount());
        int population = founding.village.population;
        Settle(VillageEconomyRules.HarvestDay);
        Assert.AreEqual(exempt ? 2 : 0, warehouse.GetItemCount(VillageEconomyRules.FlowerId));
        Assert.AreEqual(0, warehouse.GetItemCount(VillageEconomyRules.GrainId));
        Assert.AreEqual(population + (exempt ? 1 : 0), founding.village.population);
        Assert.AreEqual(0, warehouse.GetFreeSlotCount());
    }

    [Test]
    public void FullWarehouse_FoodSpentAfterFlowerHarvestCannotRetroactivelyFreeItsSlot()
    {
        PrepareHarvest(false);
        warehouse.warehouseData.items.Clear();
        // 本例在本次测试的数据库实例内取消豁免，验证规则跟随定义。
        ItemDatabase.FindDefinition(VillageEconomyRules.FlowerId).tags.Remove("warehouse_capacity_exempt");
        ItemDatabase.FindDefinition(VillageEconomyRules.GrainId).tags.Remove("warehouse_capacity_exempt");
        FillOrdinarySlots(warehouse.GetCapacity() - 1);
        Assert.IsTrue(warehouse.TryAddItem(VillageEconomyRules.GrainId, 2));
        Assert.AreEqual(0, warehouse.GetFreeSlotCount());
        int population = founding.village.population;
        Settle(VillageEconomyRules.HarvestDay);
        Assert.AreEqual(0, warehouse.GetItemCount(VillageEconomyRules.FlowerId));
        Assert.AreEqual(1, warehouse.GetFreeSlotCount());
        Assert.AreEqual(population + 1, founding.village.population);
        Settle(VillageEconomyRules.HarvestDay);
        Assert.AreEqual(0, warehouse.GetItemCount(VillageEconomyRules.FlowerId));
    }

    private void PrepareHarvest(bool includeFarm)
    {
        int garden = CompleteGarden();
        int[] free = map.GetNeighborIndices(Center).Where(cell => cell != garden).ToArray();
        Assert.IsTrue(VillageEconomyRules.TryStartBuilding(founding, map, progress, free[0],
            VillageBuildingKind.House, 3, out string reason), reason);
        if (includeFarm)
            Assert.IsTrue(VillageEconomyRules.TryStartBuilding(founding, map, progress, free[1],
                VillageBuildingKind.Farm, 3, out reason), reason);
        Settle(VillageEconomyRules.FirstCareDay - 1);
        Assert.IsTrue(Work(VillageWorkKind.TendFlowers, garden, VillageEconomyRules.FirstCareDay));
        Settle(VillageEconomyRules.HarvestDay - 1);
    }

    private void FillOrdinarySlots(int count)
    {
        var ids = Resources.LoadAll<TextAsset>("Configs/Items")
            .Select(asset => JsonConvert.DeserializeObject<ItemData>(asset.text).itemId)
            .Where(id => id != VillageEconomyRules.FlowerId && id != VillageEconomyRules.GrainId &&
                !WarehouseManager.IsCapacityExemptItem(id)).Take(count).ToList();
        Assert.AreEqual(count, ids.Count);
        foreach (string id in ids) Assert.IsTrue(warehouse.TryAddItem(id, 1));
    }

    private void Build(int cell, VillageBuildingKind kind) =>
        Assert.IsTrue(VillageEconomyRules.TryStartBuilding(founding, map, progress, cell, kind, 0, out string reason), reason);

    private void Settle(int day) => VillageEconomyRules.ProcessDay(founding, warehouse, day);

    private bool Work(VillageWorkKind kind, int cell, int day) =>
        VillageEconomyRules.TryWork(founding, roster, warehouse, Chief, kind, cell, day, out _);

    private void Validate(int day) => VillageEconomyRules.Validate(new GameState
    {
        currentDay = day, worldMap = map, worldMapProgress = progress, sect = new PlayerData { founding = founding },
        characters = roster.GetAllNPC().Select(n => n.Character).ToList()
    });
}

