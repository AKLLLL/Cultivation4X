using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Cultivation4X.WorldMap;
using Newtonsoft.Json;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

public class FunctionalZoneDefinitionTests
{
    private readonly List<Object> created = new List<Object>();
    private TimeManager time;
    private PlayerManager player;
    private NPCManager npcs;
    private WarehouseManager warehouse;
    private MonthlyPlanTemplate dutyPlan;
    private int[] zoneCells;
    private WorldMap Map => WorldMapSession.Current;
    private WorldMapProgressState Progress => WorldMapSession.Progress;

    [SetUp]
    public void SetUp()
    {
        ClearStatics();
        WorldMapSession.Clear();
        time = Add<TimeManager>(); TimeManager.Instance = time;
        player = Add<PlayerManager>(); PlayerManager.Instance = player;
        warehouse = Add<WarehouseManager>(); WarehouseManager.Instance = warehouse;
        warehouse.warehouseData = new WarehouseData { items = new List<ItemStack>() };
        npcs = Add<NPCManager>(); NPCManager.Instance = npcs;
        npcs.RestoreCharacters(new[] { Character("zone_a"), Character("zone_b") });
        TrackNpcData();
        WorldMap map = WorldGenerator.Generate(new MapGenerationSettings { width = 16, height = 16, seed = 109 });
        var progress = new WorldMapProgressState { isInfluenceDirty = false };
        // 先正常生成地图内容，捕获存档时的EnsureCandidates不应把新地点补到已规划测试区。
        WorldMapContentRules.EnsureCandidates(map, progress);
        zoneCells = map.cells.Where(cell => cell.isBuildable &&
                !progress.mapSites.Any(site => site.cellIndex == cell.index) &&
                !progress.resourceNodes.Any(node => node.cellIndex == cell.index))
            .Take(2).Select(cell => cell.index).ToArray();
        Assert.AreEqual(2, zoneCells.Length);
        foreach (int index in zoneCells)
        {
            // 领域夹具固定为一般适宜度，逐日工作量可与配置数字直接对照。
            map.cells[index].landform = LandformType.Plain;
            map.cells[index].biome = BiomeType.TemperateForest;
            map.cells[index].moisture = 0.4f;
            progress.exploredCellIndices.Add(index);
            progress.cellInfluences.Add(new CellInfluenceState
            {
                cellIndex = index, value = 60, level = InfluenceLevel.Influence,
                controllerSectId = WorldMapProgressRules.PlayerSectOwnerId
            });
        }
        WorldMapSession.Set(map, progress);
        dutyPlan = MonthlyPlanRules.CreateTemplate("药圃宗务");
        MonthlyPlanRules.Fill(dutyPlan, MonthlyActivityType.SectDuty);
        Assert.IsTrue(MonthlyPlanRules.BindDisciple(dutyPlan.id, "zone_a"));
        time.ResetForNewGame();
    }

    [TearDown]
    public void TearDown()
    {
        foreach (Object item in created) if (item != null) Object.DestroyImmediate(item);
        created.Clear();
        ClearStatics();
        WorldMapSession.Clear();
    }

    [Test]
    public void CuttingRequiresTheSelectedApprenticeAndCanBeReleasedBeforeHisDutyDay()
    {
        const string actor = "zone_b";
        npcs.GetRuntime(actor).Character.initialFeatureId = FoundingRules.HerbApprenticeFeature;
        Assert.IsTrue(warehouse.TryAddItem(NingluStock.ItemId, 1));
        Assert.IsFalse(SectFunctionalZoneRules.TryPlan(Map, Progress, zoneCells[0],
            SectFunctionalZoneRules.NingluZoneId, out _, out _));
        Assert.IsFalse(SectFunctionalZoneRules.TryArrangeTransplant(Map, Progress, zoneCells[0], actor, out _),
            "未选入创始队伍的特征不能解锁移栽");
        player.playerData.founding.selectedFounderIds.Add(actor);
        Assert.IsTrue(SectFunctionalZoneRules.TryArrangeTransplant(Map, Progress, zoneCells[0], actor,
            out string reason), reason);
        Assert.Zero(NingluStock.Available);
        Assert.IsFalse(warehouse.RemoveItem(NingluStock.ItemId, 1));
        Assert.IsFalse(SectFunctionalZoneRules.TryArrangeTransplant(Map, Progress, zoneCells[1], actor, out _));
        SectFunctionalZoneState zone = Progress.functionalZones.Single();
        Assert.IsFalse(SectFunctionalZoneRules.TryPerformWork(Map, Progress, zone, SectDutyEffectIds.OpenHerbLand,
            out _, out _));
        Advance();
        Assert.IsTrue(SectFunctionalZoneRules.IsPendingTransplant(zone), "其他弟子的宗务不能代做首日移栽");
        Assert.AreEqual(1, warehouse.GetItemCount(NingluStock.ItemId));
        Assert.IsTrue(SectFunctionalZoneRules.TryCancel(Progress, zone.cellIndex, out reason), reason);
        Assert.AreEqual(1, NingluStock.Available);
        Assert.IsTrue(SectFunctionalZoneRules.TryArrangeTransplant(Map, Progress, zoneCells[1], actor, out reason), reason);
        SectFunctionalZoneRules.CancelTransplantsFor(Progress, actor);
        Assert.IsEmpty(Progress.functionalZones);
        Assert.AreEqual(1, NingluStock.Available);
    }

    [Test]
    public void NamedDutyTakesPriorityAndOrdinaryDiscipleCanHarvestTheSamePlotRepeatedly()
    {
        const string actor = "zone_a";
        npcs.GetRuntime(actor).Character.initialFeatureId = FoundingRules.HerbApprenticeFeature;
        player.playerData.founding.selectedFounderIds.Add(actor);
        Assert.IsTrue(warehouse.TryAddItem(NingluStock.ItemId, 1));
        SectFunctionalZoneState ordinary = Plan(0, "herb_guiyuan_zone");
        AssignDepartment("旧药圃", actor, ordinary.zoneId);
        Assert.IsTrue(SectFunctionalZoneRules.TryArrangeTransplant(Map, Progress, zoneCells[1], actor,
            out string reason), reason);
        Advance();
        var zone = SectFunctionalZoneRules.GetZone(Progress, zoneCells[1]);
        Assert.AreEqual(FunctionalZoneStage.Operational, zone.stage);
        Assert.IsNull(zone.pendingTransplantDiscipleId);
        Assert.Zero(warehouse.GetItemCount(NingluStock.ItemId));
        Assert.AreEqual("sect_transplant_ninglu", time.UnreadDaySettlement.discipleResults
            .Single(entry => entry.discipleId == actor).actionId);
        Assert.IsTrue(SectFunctionalZoneRules.TryCancel(Progress, ordinary.cellIndex, out reason), reason);
        Assert.IsTrue(MonthlyPlanRules.UnbindDisciple(dutyPlan.id, actor));
        Assert.IsTrue(MonthlyPlanRules.BindDisciple(dutyPlan.id, "zone_b"));
        Advance(2);
        Assert.AreEqual(2f, zone.harvestProgress);
        Assert.Zero(warehouse.GetItemCount(NingluStock.ItemId));
        Advance();
        Assert.AreEqual(1, warehouse.GetItemCount(NingluStock.ItemId));
        Assert.AreEqual("sect_harvest_herbs", time.UnreadDaySettlement.discipleResults
            .Single(entry => entry.discipleId == "zone_b").actionId);
        Advance(3);
        Assert.AreEqual(2, warehouse.GetItemCount(NingluStock.ItemId));
    }

    [TestCase("herb_qingling_zone", BiomeType.Grassland)]
    [TestCase("herb_qingling_zone", BiomeType.Desert)]
    [TestCase("herb_guiyuan_zone", BiomeType.Grassland)]
    [TestCase("herb_guiyuan_zone", BiomeType.Desert)]
    public void FormalOrdinaryCrop_OneLaborDayThenOneTrialPlantingDuty(string definitionId, BiomeType biome)
    {
        UseSectOpeningLabor();
        WorldCell field = Map.cells[zoneCells[0]];
        field.biome = biome;
        field.moisture = biome == BiomeType.Desert ? 0.1f : 0.4f;
        var zone = Plan(0, definitionId);
        Assert.AreEqual(FunctionalZoneStage.ClearingWithLabor, zone.stage);
        Assert.AreEqual(2, player.playerData.founding.village.reservedLabor);
        Assert.IsFalse(SectFunctionalZoneRules.TryPlan(Map, Progress, zoneCells[1], definitionId, out _, out _));
        Assert.IsFalse(player.TryReserveLabor(1, out _), "施工的两名劳力不可再用于其他宗务");
        Advance();
        Assert.AreEqual(FunctionalZoneStage.Developing, zone.stage, "D1 只能开垦完工，当日弟子宗务不能抢先试种");
        Assert.Zero(player.playerData.founding.village.reservedLabor);
        Advance();
        Assert.AreEqual(FunctionalZoneStage.Operational, zone.stage);
        Assert.AreEqual("sect_plant_herbs", time.UnreadDaySettlement.discipleResults
            .Single(entry => entry.discipleId == "zone_a").actionId);
        Assert.Zero(zone.harvestProgress);
        Assert.Zero(warehouse.GetItemCount(SectFunctionalZoneCatalog.Get(definitionId).outputItemId));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void FormalPendingCutting_CancellationOrDeathReleasesOnlyItsOwnLaborAndStock(bool afterClearing)
    {
        UseSectOpeningLabor();
        const string actor = "zone_b";
        npcs.GetRuntime(actor).Character.initialFeatureId = FoundingRules.HerbApprenticeFeature;
        player.playerData.founding.selectedFounderIds.Add(actor);
        Assert.IsTrue(warehouse.TryAddItem(NingluStock.ItemId, 1));

        Plan(0, "herb_guiyuan_zone");
        Assert.IsFalse(SectFunctionalZoneRules.TryArrangeTransplant(Map, Progress, zoneCells[1], actor, out _));
        Assert.AreEqual(1, NingluStock.Available);
        Assert.IsTrue(SectFunctionalZoneRules.TryCancel(Progress, zoneCells[0], out string reason), reason);
        Assert.Zero(player.playerData.founding.village.reservedLabor);
        Assert.IsFalse(SectFunctionalZoneRules.TryCancel(Progress, zoneCells[0], out _));

        Assert.IsTrue(SectFunctionalZoneRules.TryArrangeTransplant(Map, Progress, zoneCells[1], actor, out reason), reason);
        Assert.IsTrue(SectFunctionalZoneRules.TryCancel(Progress, zoneCells[1], out reason), reason);
        Assert.Zero(player.playerData.founding.village.reservedLabor);
        Assert.AreEqual(1, NingluStock.Available);
        Assert.IsTrue(SectFunctionalZoneRules.TryArrangeTransplant(Map, Progress, zoneCells[1], actor, out reason), reason);
        Assert.AreEqual(2, player.playerData.founding.village.reservedLabor);
        if (afterClearing)
        {
            Advance();
            Assert.Zero(player.playerData.founding.village.reservedLabor);
            Plan(0, "herb_qingling_zone");
        }
        Assert.IsTrue(npcs.Kill(npcs.GetRuntime(actor), "药童死亡回归"));
        Assert.IsNull(SectFunctionalZoneRules.GetZone(Progress, zoneCells[1]));
        Assert.AreEqual(1, NingluStock.Available);
        Assert.AreEqual(afterClearing ? 2 : 0, player.playerData.founding.village.reservedLabor,
            "药童死亡只能释放自己药田尚在用的劳力，其他施工不受影响");
        Advance();
        Assert.Zero(player.playerData.founding.village.reservedLabor);
        Assert.AreEqual(1, NingluStock.Available);
    }

    private void UseSectOpeningLabor()
    {
        Map.generationSettings.sectOpening = true;
        player.playerData.founding.village.totalLabor = 2;
    }

    [TestCase("herb_qingling_zone", "herb_qingling", 8, 10, 4)]
    [TestCase("herb_guiyuan_zone", "herb_002", 10, 12, 6)]
    public void ConfiguredCropRunsThroughRealDailyDutyAndHarvest(string definitionId, string outputId,
        int plannedDays, int developingDays, int careDays)
    {
        SectFunctionalZoneDefinition definition = SectFunctionalZoneCatalog.Get(definitionId);
        Assert.NotNull(definition);
        Assert.IsTrue(definition.IsValid(out string reason), reason);
        Assert.AreEqual(plannedDays, definition.plannedWork);
        Assert.AreEqual(developingDays, definition.developingWork);
        Assert.AreEqual(careDays, definition.harvestWork);
        Assert.AreEqual(outputId, definition.outputItemId);
        Assert.AreEqual(1, definition.outputCount);
        SectFunctionalZoneState zone = Plan(0, definitionId);

        Advance(plannedDays - 1);
        Assert.AreEqual(FunctionalZoneStage.Planned, zone.stage);
        Assert.AreEqual(plannedDays - 1, zone.phaseProgress);
        Advance();
        Assert.AreEqual(FunctionalZoneStage.Developing, zone.stage);
        Assert.AreEqual(0f, zone.phaseProgress);
        Advance(developingDays - 1);
        Assert.AreEqual(developingDays - 1, zone.phaseProgress);
        Advance();
        Assert.AreEqual(FunctionalZoneStage.Operational, zone.stage);
        Assert.AreEqual(0f, zone.phaseProgress);
        Advance(careDays);
        Assert.AreEqual(careDays, zone.harvestProgress);
        Assert.AreEqual(0, warehouse.GetItemCount(outputId), "照料成熟与采收是两次实际宗务");
        Advance();
        Assert.AreEqual(1, warehouse.GetItemCount(outputId));
        Assert.AreEqual(0f, zone.harvestProgress);
        DiscipleDayResult result = time.UnreadDaySettlement.discipleResults.Single(item => item.discipleId == "zone_a");
        Assert.AreEqual(DiscipleActivityKind.SectDuty, result.actualActivity);
        Assert.AreEqual("sect_harvest_herbs", result.actionId);
        Assert.AreEqual(zone.zoneId, result.targetId);
        Assert.IsTrue(result.executed);
        ItemDayChange change = time.UnreadDaySettlement.itemChanges.Single();
        Assert.AreEqual(outputId, change.itemId);
        Assert.AreEqual(1, change.countChange);
        Assert.AreEqual(0, warehouse.GetItemCount(outputId == "herb_qingling" ? "herb_002" : "herb_qingling"));
        Advance();
        Assert.AreEqual(1, warehouse.GetItemCount(outputId));
        Assert.AreEqual(1f, zone.harvestProgress);
        Assert.IsEmpty(time.UnreadDaySettlement.itemChanges);
    }

    [TestCase("herb_qingling_zone", 8)]
    [TestCase("herb_guiyuan_zone", 10)]
    public void SecondDisciplePlantsImmediatelyAfterFirstFinishesClearing(string definitionId, int plannedDays)
    {
        SectFunctionalZoneState zone = Plan(0, definitionId);
        Advance(plannedDays - 1);
        Assert.IsTrue(MonthlyPlanRules.BindDisciple(dutyPlan.id, "zone_b"));
        Advance();
        Assert.AreEqual(FunctionalZoneStage.Developing, zone.stage);
        Assert.AreEqual(1f, zone.phaseProgress);
        var results = time.UnreadDaySettlement.discipleResults;
        Assert.AreEqual("sect_open_herb_land", results.Single(item => item.discipleId == "zone_a").actionId);
        Assert.AreEqual("sect_plant_herbs", results.Single(item => item.discipleId == "zone_b").actionId);
        Assert.IsTrue(results.All(item => item.executed && item.targetId == zone.zoneId));
    }

    [TestCase("herb_qingling_zone", "herb_qingling", 23)]
    [TestCase("herb_guiyuan_zone", "herb_002", 29)]
    public void FullWarehouseLosesConfiguredHarvestAndConsumesMaturity(string definitionId, string outputId,
        int firstHarvestDay)
    {
        SectFunctionalZoneState zone = Plan(0, definitionId);
        FillWarehouseWithout(outputId);
        string inventoryBefore = JsonConvert.SerializeObject(warehouse.warehouseData);
        Advance(firstHarvestDay);
        Assert.AreEqual(0, warehouse.GetItemCount(outputId));
        Assert.AreEqual(inventoryBefore, JsonConvert.SerializeObject(warehouse.warehouseData));
        Assert.AreEqual(0f, zone.harvestProgress);
        Assert.IsEmpty(time.UnreadDaySettlement.itemChanges);
        Assert.IsTrue(time.UnreadDaySettlement.newEventTitles.Any(text => text.Contains("仓库") && text.Contains("损失")));
        Advance();
        Assert.AreEqual(1f, zone.harvestProgress);
        Assert.AreEqual(0, warehouse.GetItemCount(outputId));
    }

    [Test]
    public void JsonRestoreKeepsBothCropDefinitionsDepartmentsAndProgressWithoutReplayingHarvest()
    {
        Plan(0, "herb_qingling_zone");
        Plan(1, "herb_guiyuan_zone");
        Assert.IsTrue(MonthlyPlanRules.BindDisciple(dutyPlan.id, "zone_b"));
        string qinglingDepartment = AssignDepartment("青灵堂", "zone_a", SectFunctionalZoneRules.ZoneId(zoneCells[0]));
        string guiyuanDepartment = AssignDepartment("归元堂", "zone_b", SectFunctionalZoneRules.ZoneId(zoneCells[1]));
        Advance(7);
        Assert.AreEqual(SectFunctionalZoneRules.ZoneId(zoneCells[0]),
            time.UnreadDaySettlement.discipleResults.Single(item => item.discipleId == "zone_a").targetId);
        Assert.AreEqual(SectFunctionalZoneRules.ZoneId(zoneCells[1]),
            time.UnreadDaySettlement.discipleResults.Single(item => item.discipleId == "zone_b").targetId);
        GameState saved = CaptureRoundTrip();
        ValidateZones(saved);
        Restore(saved);
        Assert.IsTrue(time.IsPaused);
        Assert.AreEqual(7, time.CurrentDay);
        Assert.AreEqual("herb_qingling_zone", Progress.functionalZones[0].definitionId);
        Assert.AreEqual("herb_guiyuan_zone", Progress.functionalZones[1].definitionId);
        Assert.AreEqual(qinglingDepartment, Progress.functionalZones[0].assignedDepartmentId);
        Assert.AreEqual(guiyuanDepartment, Progress.functionalZones[1].assignedDepartmentId);
        Assert.AreEqual(qinglingDepartment, SectOrganizationRules.DepartmentFor(player.playerData, "zone_a").departmentId);
        Assert.AreEqual(guiyuanDepartment, SectOrganizationRules.DepartmentFor(player.playerData, "zone_b").departmentId);
        Assert.AreEqual(7f, Progress.functionalZones[0].phaseProgress);
        Assert.AreEqual(7f, Progress.functionalZones[1].phaseProgress);
        Advance();
        Assert.AreEqual(FunctionalZoneStage.Developing, Progress.functionalZones[0].stage);
        Assert.AreEqual(0f, Progress.functionalZones[0].phaseProgress);
        Assert.AreEqual(8f, Progress.functionalZones[1].phaseProgress, "归元定义不能套用青灵的8点阈值");
        ValidateZones(CaptureRoundTrip());
        Advance(21);
        Assert.AreEqual(29, time.CurrentDay);
        Assert.AreEqual(2, warehouse.GetItemCount("herb_qingling"));
        Assert.AreEqual(1, warehouse.GetItemCount("herb_002"));
        ItemDayChange lastHarvest = time.UnreadDaySettlement.itemChanges.Single();
        Assert.AreEqual("herb_002", lastHarvest.itemId);
        Assert.AreEqual(1, lastHarvest.countChange);
        saved = CaptureRoundTrip();
        ValidateZones(saved);
        Restore(saved);
        Assert.AreEqual(2, warehouse.GetItemCount("herb_qingling"));
        Assert.AreEqual(1, warehouse.GetItemCount("herb_002"));
        Advance();
        Assert.AreEqual(30, time.CurrentDay);
        Assert.IsEmpty(time.UnreadDaySettlement.itemChanges);
        Assert.AreEqual(2, warehouse.GetItemCount("herb_qingling"));
        Assert.AreEqual(1, warehouse.GetItemCount("herb_002"));
        Assert.AreEqual(1, player.playerData.growthFeedback.reports.Count);
        Assert.IsNull(SaveManager.Instance);
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("missing_zone_definition")]
    public void PlanningRejectsMissingDefinitionWithoutCreatingFallback(string definitionId)
    {
        Assert.IsFalse(SectFunctionalZoneRules.TryPlan(Map, Progress, zoneCells[0], definitionId, out _, out string reason));
        Assert.IsNotEmpty(reason);
        Assert.IsEmpty(Progress.functionalZones);
    }

    [TestCase("herb_qingling_zone")]
    [TestCase("herb_guiyuan_zone")]
    public void SaveAndRestoreValidZoneUsesSavedMapRatherThanOccupiedSessionMap(string definitionId)
    {
        SectFunctionalZoneState zone = Plan(0, definitionId);
        Assert.IsTrue(SectFunctionalZoneRules.TryPerformWork(Map, Progress, zone,
            SectDutyEffectIds.OpenHerbLand, out _, out string reason), reason);
        GameState saved = CaptureRoundTrip();
        string savedZone = JsonConvert.SerializeObject(saved.worldMapProgress.functionalZones.Single());
        string savedInventory = JsonConvert.SerializeObject(saved.warehouse);
        Assert.DoesNotThrow(() => ValidateLocationBindings(saved));

        // 当前会话有地点，待加载快照没有；存档校验必须读取传入地图。
        BindHandmadeLocation(Map, zone.cellIndex, LocationType.Sect);
        Assert.NotNull(Map.GetLocationAt(Map.cells[zone.cellIndex]));
        Assert.IsNull(saved.worldMap.GetLocationAt(saved.worldMap.cells[zone.cellIndex]));
        Assert.DoesNotThrow(() => ValidateZones(saved), "合法功能区不能因自身存在或当前会话的地点而被拒绝");

        Restore(saved);
        Assert.AreEqual(savedZone, JsonConvert.SerializeObject(Progress.functionalZones.Single()));
        Assert.AreEqual(savedInventory, JsonConvert.SerializeObject(warehouse.warehouseData));
        Assert.IsNull(Map.GetLocationAt(Map.cells[zone.cellIndex]));
        Assert.DoesNotThrow(() => ValidateZones(saved));
        Assert.IsNull(SaveManager.Instance, "保存和恢复只在内存中进行");
    }

    [TestCase("herb_qingling_zone", LocationType.Village)]
    [TestCase("herb_guiyuan_zone", LocationType.Village)]
    [TestCase("herb_qingling_zone", LocationType.Sect)]
    [TestCase("herb_guiyuan_zone", LocationType.Sect)]
    public void SaveRejectsHandmadeLocationOverlapWithValidBidirectionalBinding(
        string definitionId, LocationType locationType)
    {
        SectFunctionalZoneState zone = Plan(0, definitionId);
        GameState saved = CaptureRoundTrip();
        Assert.DoesNotThrow(() => ValidateZones(saved), "冲突前的探索、地形、影响及功能区数据必须合法");
        WorldLocation location = BindHandmadeLocation(saved.worldMap, zone.cellIndex, locationType);
        Assert.DoesNotThrow(() => ValidateLocationBindings(saved), "拒绝不能来自地点双向绑定损坏");
        Assert.AreSame(location, saved.worldMap.GetLocationAt(saved.worldMap.cells[zone.cellIndex]));
        Assert.IsNull(Map.GetLocationAt(Map.cells[zone.cellIndex]), "当前会话保持无地点，校验必须读取待加载地图");
        string before = JsonConvert.SerializeObject(saved);

        TargetInvocationException exception = Assert.Throws<TargetInvocationException>(() => ValidateZones(saved));

        Assert.IsInstanceOf<InvalidDataException>(exception.InnerException);
        Assert.That(exception.InnerException.Message, Does.Contain("功能区"));
        Assert.AreEqual(before, JsonConvert.SerializeObject(saved), "拒绝时不能删除、迁移或修复地点和功能区");
        Assert.IsNull(SaveManager.Instance);
    }

    [TestCase("missing")]
    [TestCase("unknown")]
    [TestCase("type")]
    [TestCase("planned_limit")]
    [TestCase("developing_limit")]
    [TestCase("harvest_limit")]
    [TestCase("early_harvest")]
    [TestCase("nan")]
    [TestCase("infinity")]
    public void SaveRejectsInvalidDefinitionAndProgressWithoutRepairingIt(string corruption)
    {
        Plan(0, "herb_guiyuan_zone");
        GameState state = CaptureRoundTrip();
        SectFunctionalZoneState zone = state.worldMapProgress.functionalZones.Single();
        switch (corruption)
        {
            case "missing": zone.definitionId = null; break;
            case "unknown": zone.definitionId = "missing_zone_definition"; break;
            case "type": zone.type = (FunctionalZoneType)999; break;
            case "planned_limit": zone.phaseProgress = 10f; break;
            case "developing_limit": zone.stage = FunctionalZoneStage.Developing; zone.phaseProgress = 12f; break;
            case "harvest_limit": zone.stage = FunctionalZoneStage.Operational; zone.harvestProgress = 6.1f; break;
            case "early_harvest": zone.harvestProgress = 1f; break;
            case "nan": zone.phaseProgress = float.NaN; break;
            case "infinity": zone.harvestProgress = float.PositiveInfinity; break;
        }
        Assert.AreEqual(SaveDataVersion.Current, state.version, "当前版本的定义损坏必须由内容校验拒绝，不能混同旧版本拒绝");
        state = (GameState)typeof(SaveManager)
            .GetMethod("DeserializeCurrentVersion", BindingFlags.Static | BindingFlags.NonPublic)
            .Invoke(null, new object[] { JsonConvert.SerializeObject(state) });
        zone = state.worldMapProgress.functionalZones.Single();
        string before = JsonConvert.SerializeObject(zone);
        if (corruption == "missing" || corruption == "unknown" || corruption == "type")
        {
            Assert.IsFalse(SectFunctionalZoneRules.TryPerformWork(state.worldMap, state.worldMapProgress, zone,
                SectDutyEffectIds.OpenHerbLand, out _, out string reason));
            Assert.IsNotEmpty(reason);
            Assert.AreEqual(before, JsonConvert.SerializeObject(zone));
        }
        TargetInvocationException exception = Assert.Throws<TargetInvocationException>(() => ValidateZones(state));
        Assert.IsInstanceOf<InvalidDataException>(exception.InnerException);
        Assert.AreEqual(before, JsonConvert.SerializeObject(zone));
    }

    [Test]
    public void V32ZoneWithoutDefinitionIsRejectedAtVersionBoundary()
    {
        const string legacyJson = "{\"version\":32,\"worldMapProgress\":{\"functionalZones\":[" +
            "{\"zoneId\":\"sect_zone_cell_0\",\"cellIndex\":0,\"type\":\"HerbCultivation\"}]}}";
        TargetInvocationException exception = Assert.Throws<TargetInvocationException>(() => typeof(SaveManager)
            .GetMethod("DeserializeCurrentVersion", BindingFlags.Static | BindingFlags.NonPublic)
            .Invoke(null, new object[] { legacyJson }));
        Assert.IsInstanceOf<SaveVersionMismatchException>(exception.InnerException);
    }

    [Test]
    public void SaveUsesGuiyuanMaturityLimitRatherThanQinglingLimit()
    {
        Plan(0, "herb_guiyuan_zone");
        Advance(27);
        Assert.AreEqual(5f, Progress.functionalZones.Single().harvestProgress);
        Assert.DoesNotThrow(() => ValidateZones(CaptureRoundTrip()));
        Advance();
        Assert.AreEqual(6f, Progress.functionalZones.Single().harvestProgress);
        Assert.DoesNotThrow(() => ValidateZones(CaptureRoundTrip()));
    }

    private SectFunctionalZoneState Plan(int cell, string definitionId)
    {
        Assert.IsTrue(SectFunctionalZoneRules.TryPlan(Map, Progress, zoneCells[cell], definitionId,
            out SectFunctionalZoneState zone, out string reason), reason);
        Assert.AreEqual(definitionId, zone.definitionId);
        return zone;
    }

    private void Advance(int days = 1)
    {
        for (int index = 0; index < days; index++)
        {
            Assert.IsNull(SaveManager.Instance);
            if ((time.PauseReasons & PauseReason.MonthEnd) != 0) time.MarkSettlementRead();
            int before = time.CurrentDay;
            time.AdvanceOneDayForTesting();
            Assert.IsFalse(time.HasSettlementFailed);
            Assert.AreEqual(before + 1, time.CurrentDay);
        }
    }

    private string AssignDepartment(string name, string characterId, string zoneId)
    {
        Assert.IsTrue(SectOrganizationRules.TryCreate(player.playerData, name,
            out SectDepartmentState department, out string reason), reason);
        Assert.IsTrue(SectOrganizationRules.TrySetMembers(player.playerData, department.departmentId,
            new[] { characterId }, npcs.GetAllNPC().Select(npc => npc.CharacterId), out reason), reason);
        Assert.IsTrue(SectOrganizationRules.TrySetLeader(player.playerData, department.departmentId, characterId, out reason), reason);
        Assert.IsTrue(SectOrganizationRules.TryAssignZone(player.playerData, Progress, department.departmentId, zoneId, out reason), reason);
        return department.departmentId;
    }

    private GameState CaptureRoundTrip()
    {
        SaveManager capture = Add<SaveManager>();
        typeof(SaveManager).GetProperty("Instance").SetValue(null, null);
        Assert.IsNull(SaveManager.Instance, "仅捕获内存快照，禁止触及用户真实存档");
        return JsonConvert.DeserializeObject<GameState>(JsonConvert.SerializeObject(capture.CaptureState()));
    }

    private void Restore(GameState state)
    {
        time.RestoreDay(state.currentDay);
        player.playerData = state.sect;
        warehouse.warehouseData = state.warehouse;
        WorldMapSession.Set(state.worldMap, state.worldMapProgress);
        npcs.RestoreCharacters(state.characters);
        TrackNpcData();
        dutyPlan = player.playerData.monthlyPlanTemplates.Single();
        time.RestoreWorldTime(state.worldTime);
        time.RestoreUnreadSettlement(state.unreadDaySettlement);
    }

    private static void ValidateZones(GameState state) => typeof(SaveManager)
        .GetMethod("ValidateSectOrganization", BindingFlags.Static | BindingFlags.NonPublic)
        .Invoke(null, new object[] { state, state.worldMap, state.worldMapProgress });

    private static void ValidateLocationBindings(GameState state) => typeof(SaveManager)
        .GetMethod("ValidateWorldLocations", BindingFlags.Static | BindingFlags.NonPublic)
        .Invoke(null, new object[] { state.worldMap, state.worldMapProgress });

    private static WorldLocation BindHandmadeLocation(WorldMap targetMap, int cellIndex, LocationType type)
    {
        WorldCell cell = targetMap.cells[cellIndex];
        Assert.IsNull(targetMap.GetLocationAt(cell));
        var location = new WorldLocation
        {
            id = type == LocationType.Village ? WorldLocationRules.StarterVillageId : WorldLocationRules.PlayerSectId,
            type = type,
            name = type == LocationType.Village ? "青石村" : "测试宗门",
            ownerId = type == LocationType.Village ? "qingshi_village" : WorldMapProgressRules.PlayerSectOwnerId,
            position = new Vector2Int(cell.coord.col, cell.coord.row),
            state = LocationState.Active,
            level = 1
        };
        targetMap.locations.Add(location.id, location);
        cell.locationId = location.id;
        return location;
    }

    private void FillWarehouseWithout(string outputId)
    {
        ItemDatabase database = Add<ItemDatabase>(); ItemDatabase.Instance = database;
        Assert.IsNotNull(database.GetItem(FacilityRules.BasicMaterialId));
        var definitions = (Dictionary<string, ItemData>)typeof(ItemDatabase)
            .GetField("items", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(database);
        definitions.Add("zone_capacity_test", new ItemData { itemId = "zone_capacity_test" });
        foreach (string id in definitions.Keys.OrderBy(id => id))
        {
            if (warehouse.GetFreeSlotCount() == 0) break;
            if (id != outputId && !WarehouseManager.IsCapacityExemptItem(id))
                Assert.IsTrue(warehouse.TryAddItem(id, 1));
        }
        Assert.AreEqual(0, warehouse.GetFreeSlotCount());
    }

    private static CharacterState Character(string id) => new CharacterState
    {
        characterId = id, displayName = id, hasGeneratedProfile = true,
        health = HealthState.Healthy, realm = CultivationRealm.QiRefining, realmLayer = 1,
        spiritRoot = new SpiritRootData(), basePhysique = 12
    };

    private void TrackNpcData()
    {
        foreach (NPCRuntime npc in npcs.GetAllNPC())
            if (npc.Data != null && !created.Contains(npc.Data)) created.Add(npc.Data);
    }

    private T Add<T>() where T : Component
    {
        var root = new GameObject(typeof(T).Name);
        created.Add(root);
        return root.AddComponent<T>();
    }

    private static void ClearStatics()
    {
        TimeManager.Instance = null;
        PlayerManager.Instance = null;
        NPCManager.Instance = null;
        WarehouseManager.Instance = null;
        MissionManager.Instance = null;
        RewardManager.Instance = null;
        ItemDatabase.Instance = null;
        typeof(SaveManager).GetProperty("Instance").SetValue(null, null);
        typeof(EventManager).GetProperty("Instance").SetValue(null, null);
        typeof(DiscipleDecisionManager).GetProperty("Instance").SetValue(null, null);
        DiscipleAIConfigLoader.ResetForTests();
        ExternalThreatRules.ResetForTests();
    }
}
