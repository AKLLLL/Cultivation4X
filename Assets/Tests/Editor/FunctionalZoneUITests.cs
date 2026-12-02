using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Cultivation4X.WorldMap;
using Newtonsoft.Json;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

public sealed class FunctionalZoneUITests
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly string[] FreelyPlannedCrops = { "herb_qingling_zone", "herb_guiyuan_zone" };
    private readonly List<GameObject> created = new List<GameObject>();
    private PlayerManager player;
    private WorldMap map;
    private WorldMapProgressState progress;
    private WorldMapHudController hud;
    private WorldMap3DController controller;

    [SetUp]
    public void SetUp()
    {
        ClearStatics();
        player = Add<PlayerManager>();
        PlayerManager.Instance = player;
        player.playerData = new PlayerData
        {
            founding = new FoundingState
            {
                initialized = true, sectCreated = true, stage = FoundingStage.Cave,
                selectedWorldCellIndex = 2
            }
        };
        map = new WorldMap
        {
            width = 3, height = 1,
            cells = Enumerable.Range(0, 3).Select(index => new WorldCell
            {
                index = index, coord = new HexCoord(index, 0), isBuildable = true,
                landform = LandformType.Plain, biome = BiomeType.TemperateForest, moisture = 0.6f
            }).ToArray(),
            locations = new Dictionary<string, WorldLocation>()
        };
        progress = new WorldMapProgressState { isInfluenceDirty = false };
        foreach (WorldCell cell in map.cells)
        {
            progress.exploredCellIndices.Add(cell.index);
            progress.cellInfluences.Add(new CellInfluenceState
            {
                cellIndex = cell.index, value = 60, level = InfluenceLevel.Influence,
                controllerSectId = WorldMapProgressRules.PlayerSectOwnerId
            });
        }
        progress.mapSites.Add(new MapSiteData
        {
            siteId = "ui_sect_base", siteName = "测试宗门", siteType = MapSiteType.SectBase,
            cellIndex = 2, revealState = MapContentRevealState.Discovered
        });
        WorldMapSession.Set(map, progress);
        Assert.IsNull(SaveManager.Instance, "界面测试不得写用户存档");
    }

    [TearDown]
    public void TearDown()
    {
        for (int index = created.Count - 1; index >= 0; index--)
            if (created[index] != null) Object.DestroyImmediate(created[index]);
        created.Clear();
        WorldMapSession.Clear();
        ClearStatics();
    }

    [TestCase(1920f, 1080f, "herb_qingling_zone")]
    [TestCase(1280f, 720f, "herb_qingling_zone")]
    [TestCase(1920f, 1080f, "herb_guiyuan_zone")]
    [TestCase(1280f, 720f, "herb_guiyuan_zone")]
    public void MapChoices_PlanSelectedDefinitionAndShowItsActualProgress(float width, float height, string definitionId)
    {
        OpenMap(width, height, 0);
        Assert.That(Field<int>(hud, "selectedInfoTab"), Is.EqualTo(2));
        Button[] choices = PlanButtons();
        CollectionAssert.AreEquivalent(FreelyPlannedCrops.Select(id => "CellInteraction_plan_" + id),
            choices.Select(button => button.name));
        Assert.That(choices.Length, Is.EqualTo(2));
        AssertMapGeometry();
        foreach (Button choice in choices) AssertReachable(MapScroll(), choice);

        SectFunctionalZoneDefinition definition = SectFunctionalZoneCatalog.Get(definitionId);
        Button selected = choices.Single(button => button.name == "CellInteraction_plan_" + definitionId);
        Assert.That(Label(selected), Is.EqualTo("规划为" + definition.displayName));
        selected.onClick.Invoke();
        SectFunctionalZoneState zone = progress.functionalZones.Single();
        Assert.That(zone.definitionId, Is.EqualTo(definitionId));
        Assert.That(zone.zoneId, Is.EqualTo(SectFunctionalZoneRules.ZoneId(0)));
        Assert.That(zone.cellIndex, Is.EqualTo(0));
        Assert.That(zone.stage, Is.EqualTo(FunctionalZoneStage.Planned));
        Assert.That(map.cells[0].locationId, Is.Null.Or.Empty, "功能区不能创建第二份地点门面");

        RefreshMap(0);
        Assert.That(PlanButtons(), Is.Empty);
        SelectMapTab(0);
        string details = TextOf(hud);
        Assert.That(details, Does.Contain(definition.displayName));
        Assert.That(details, Does.Contain(SectFunctionalZoneRules.ProgressText(zone)));
        Assert.That(details, Does.Contain(ItemDatabase.FindDefinition(definition.outputItemId).itemName + " ×" + definition.outputCount));
        Assert.That(details, Does.Contain($"{SectFunctionalZoneRules.SuitabilityMultiplier(map.cells[0], definitionId):0.0} 倍"));
        WorldMapPresentationMarker marker = WorldMapPresentationMarkerFactory
            .CreateMapPresentationMarkers(map, progress, player.playerData).Single(item => item.id == zone.zoneId);
        Assert.That(marker.label, Does.StartWith(definition.displayName + "·"));

        SelectMapTab(2);
        Button cancel = CellButton("cancel_" + zone.zoneId);
        cancel.onClick.Invoke();
        Assert.That(progress.functionalZones, Has.Count.EqualTo(1), "第一次撤销仅进入确认");
        Assert.That(Label(CellButton("cancel_" + zone.zoneId)), Does.Contain("确认撤销"));
        CellButton("cancel_" + zone.zoneId).onClick.Invoke();
        Assert.That(progress.functionalZones, Is.Empty);
        RefreshMap(0);
        string otherId = FreelyPlannedCrops.Single(id => id != definitionId);
        CellButton("plan_" + otherId).onClick.Invoke();
        Assert.That(progress.functionalZones.Single().definitionId, Is.EqualTo(otherId));
        Assert.That(progress.functionalZones.Single().phaseProgress, Is.Zero);
        Assert.That(progress.mapSites.Single().siteId, Is.EqualTo("ui_sect_base"));
    }

    [TestCase(1920f, 1080f)]
    [TestCase(1280f, 720f)]
    public void NamedTransplantOpensOnThePlotAndOffersTheMonthlySchedule(float width, float height)
    {
        var warehouse = Add<WarehouseManager>(); WarehouseManager.Instance = warehouse;
        var roster = Add<NPCManager>(); NPCManager.Instance = roster;
        const string actorId = "ui_cutting";
        roster.RestoreCharacters(new[]
        {
            new CharacterState { characterId = actorId, displayName = "林禾", hasGeneratedProfile = true,
                initialFeatureId = FoundingRules.HerbApprenticeFeature, basePhysique = 12,
                realm = CultivationRealm.QiRefining, realmLayer = 1, health = HealthState.Healthy }
        });
        try
        {
            player.playerData.founding.selectedFounderIds.Add(actorId);
            Assert.IsTrue(warehouse.TryAddItem(NingluStock.ItemId, 1));
            OpenMap(width, height, 0);
            Button named = CellButton("transplant_" + actorId);
            Assert.That(Label(named), Does.Contain("林禾"));
            Assert.That(Label(named), Does.Contain("尚未安排宗务"));
            AssertReachable(MapScroll(), named);
            named.onClick.Invoke();
            RefreshMap(0);
            Assert.That(progress.functionalZones.Single().pendingTransplantDiscipleId, Is.EqualTo(actorId));
            var card = hud.GetComponentInChildren<HerbPlotWorkView>();
            Assert.IsNotNull(card, $"移栽安排后应显示药圃卡。选中格 {progress.functionalZones.Single().cellIndex}，当前页 {Field<int>(hud, "selectedInfoTab")}，实际内容 {TextOf(hud)}");
            Assert.That(Field<TMP_Text>(card, "work").text, Does.Contain("林禾"));
            AssertReachable(MapScroll(), CellButton("transplant_monthly_plan"));
            Assert.That(warehouse.GetItemCount(NingluStock.ItemId), Is.EqualTo(1));
            string cancelId = "cancel_" + progress.functionalZones.Single().zoneId;
            CellButton(cancelId).onClick.Invoke();
            CellButton(cancelId).onClick.Invoke();
            Assert.That(NingluStock.Available, Is.EqualTo(1));
        }
        finally { Object.DestroyImmediate(roster.GetRuntime(actorId).Data); }
    }

    [TestCase(1920f, 1080f)]
    [TestCase(1280f, 720f)]
    public void FormalCropChoices_ShowThreeCropsAndRefusalsBeforeStartingWork(float width, float height)
    {
        map.generationSettings = MapGenerationSettings.ForSectOpening(48621);
        player.playerData.founding.village.totalLabor = 2;
        var time = Add<TimeManager>();
        TimeManager.Instance = time;
        time.ResetForNewGame();
        var labor = Add<VillageLaborPanel>();
        if (Field<RectTransform>(labor, "panel") == null) Invoke(labor, "Awake");
        labor.Open(null);
        var laborText = Field<TMP_Text>(labor, "laborText");
        Assert.That(laborText.text, Does.Contain("2/2"));
        var warehouse = Add<WarehouseManager>();
        WarehouseManager.Instance = warehouse;
        Assert.IsTrue(warehouse.TryAddItem(NingluStock.ItemId, 1));
        OpenMap(width, height, 0);
        AssertMapGeometry();
        Button[] ordinary = PlanButtons();
        CollectionAssert.AreEquivalent(FreelyPlannedCrops.Select(id => "CellInteraction_plan_" + id),
            ordinary.Select(button => button.name));
        foreach (var button in ordinary)
        {
            Assert.IsTrue(button.interactable);
            AssertReachable(MapScroll(), button);
        }
        Button unavailable = CellButton("transplant_" + SectFunctionalZoneRules.NingluZoneId);
        Assert.IsFalse(unavailable.interactable);
        Assert.That(Label(unavailable), Does.Contain("凝露草药圃").And.Contain("药童"));
        AssertReachable(MapScroll(), unavailable);
        Assert.IsTrue(warehouse.RemoveItem(NingluStock.ItemId, 1));

        const string actorId = "formal_plot_apprentice";
        var roster = Add<NPCManager>();
        NPCManager.Instance = roster;
        roster.RestoreCharacters(new[] { new CharacterState { characterId = actorId, displayName = "林禾",
            hasGeneratedProfile = true, initialFeatureId = FoundingRules.HerbApprenticeFeature,
            realm = CultivationRealm.QiRefining, realmLayer = 1 } });
        try
        {
            player.playerData.founding.selectedFounderIds.Add(actorId);
            RefreshMap(0);
            unavailable = CellButton("transplant_" + actorId);
            Assert.IsFalse(unavailable.interactable);
            Assert.That(Label(unavailable), Does.Contain("凝露草药圃").And.Contain("种株"));
            AssertReachable(MapScroll(), unavailable);
            Assert.IsEmpty(progress.functionalZones);
            Assert.Zero(player.playerData.founding.village.reservedLabor);
            Assert.IsTrue(warehouse.TryAddItem(NingluStock.ItemId, 1));
            RefreshMap(0);
            Button available = CellButton("transplant_" + actorId);
            Assert.IsTrue(available.interactable);
            Assert.That(Label(available), Does.Contain("凝露草药圃").And.Contain("林禾"));
            AssertReachable(MapScroll(), available);
            available.onClick.Invoke();
            Assert.AreEqual(FunctionalZoneStage.ClearingWithLabor, progress.functionalZones.Single().stage);
            Assert.AreEqual(2, player.playerData.founding.village.reservedLabor);
            Assert.That(laborText.text, Does.Contain("0/2"));
            Assert.Zero(NingluStock.Available);
            RefreshMap(1);
            foreach (Button busy in PlanButtons())
            {
                Assert.IsFalse(busy.interactable);
                Assert.That(Label(busy), Does.Contain("劳力"));
                AssertReachable(MapScroll(), busy);
            }
            Assert.AreEqual(2, PlanButtons().Length, "合法空地上应保留两种普通药圃的用工提示");
            RefreshMap(0);
            var work = hud.GetComponentInChildren<HerbPlotWorkView>();
            Assert.NotNull(work);
            Assert.That(TextOf(work), Does.Contain("劳力").And.Contain("2"));
            AssertReachable(MapScroll(), CellButton("cancel_" + progress.functionalZones.Single().zoneId));
            time.AdvanceOneDayForTesting();
            Assert.AreEqual(1, time.CurrentDay);
            Assert.That(laborText.text, Does.Contain("2/2"), "保持打开的青石村劳力页必须在日结后更新");
            Assert.AreEqual(1, warehouse.GetItemCount(NingluStock.ItemId));
            Assert.Zero(NingluStock.Available);
        }
        finally { Object.DestroyImmediate(roster.GetRuntime(actorId).Data); }
    }

    [TestCase(1920f, 1080f, "herb_qingling_zone")]
    [TestCase(1280f, 720f, "herb_guiyuan_zone")]
    public void PlotActionCard_TracksCareAndHarvest(float width, float height, string definitionId)
    {
        Assert.IsTrue(SectFunctionalZoneRules.TryPlan(map, progress, 0, definitionId, out var zone, out var reason), reason);
        var definition = SectFunctionalZoneCatalog.Get(definitionId);
        zone.stage = FunctionalZoneStage.Operational;
        zone.harvestProgress = definition.harvestWork / 2f;
        OpenMap(width, height, 0);
        var card = hud.GetComponentInChildren<HerbPlotWorkView>();
        Assert.NotNull(card);
        Assert.That(Field<Image[]>(card, "plots").All(image => image.sprite && image.rectTransform.rect.width > 50f), Is.True);
        var fill = Field<RectTransform>(card, "fill");
        Assert.That(fill.rect.width, Is.EqualTo(((RectTransform)fill.parent).rect.width / 2f).Within(1f));
        Assert.That(Field<TMP_Text>(card, "next").text, Does.Contain("照料"));
        Assert.That(Field<TMP_Text>(card, "work").text, Is.EqualTo(SectFunctionalZoneRules.ProgressText(zone)));
        AssertReachable(MapScroll(), CellButton("cancel_" + zone.zoneId));

        zone.harvestProgress = definition.harvestWork;
        RefreshMap(0);
        card = hud.GetComponentInChildren<HerbPlotWorkView>();
        Assert.That(Field<TMP_Text>(card, "next").text, Does.Contain("待宗务采收"));
        Assert.That(zone.harvestProgress, Is.EqualTo(definition.harvestWork));
        Assert.IsTrue(SectFunctionalZoneRules.TryPerformWork(map, progress, zone, definition.harvestEffectId, out var result, out reason), reason);
        Assert.That(result.outputCount, Is.EqualTo(definition.outputCount));
        RefreshMap(0);
        card = hud.GetComponentInChildren<HerbPlotWorkView>();
        Assert.That(Field<RectTransform>(card, "fill").rect.width, Is.Zero.Within(1f));
        Assert.That(Field<TMP_Text>(card, "next").text, Does.Contain("照料"));
    }

    [TestCase(1920f, 1080f)]
    [TestCase(1280f, 720f)]
    public void DepartmentButtons_BindBothCropZonesAndResourceSummaryUsesDefinitionOutputs(float width, float height)
    {
        OpenMap(width, height, 0);
        SelectMapTab(2);
        CellButton("plan_herb_qingling_zone").onClick.Invoke();
        RefreshMap(1);
        SelectMapTab(2);
        CellButton("plan_herb_guiyuan_zone").onClick.Invoke();
        Assert.That(progress.functionalZones, Has.Count.EqualTo(2));
        Assert.IsTrue(SectOrganizationRules.TryCreate(player.playerData, "百草堂", out SectDepartmentState department, out string reason), reason);
        WarehouseManager warehouse = Add<WarehouseManager>();
        WarehouseManager.Instance = warehouse;
        warehouse.warehouseData.items = SectFunctionalZoneCatalog.All.Select((definition, index) =>
            new ItemStack { itemId = definition.outputItemId, count = index + 3 }).ToList();

        SectWorldInterface view = Add<SectWorldInterface>();
        if (Field<Canvas>(view, "canvas") == null) Invoke(view, "Awake");
        ConfigureCanvas(Field<Canvas>(view, "canvas"), width, height);
        view.OpenSectLayout();
        SectTab(view, 3).onClick.Invoke();
        Rebuild(view.GetComponent<RectTransform>());
        ScrollRect scroll = Field<RectTransform>(view, "sectManagerContent").GetComponentInChildren<ScrollRect>();
        Assert.NotNull(scroll, "部门绑定沿用现有可滚动组织面板");
        foreach (SectFunctionalZoneState zone in progress.functionalZones)
        {
            string zoneName = SectFunctionalZoneRules.DisplayName(map, zone);
            Button bind = view.GetComponentsInChildren<Button>().Single(button => Label(button) == "绑定　" + zoneName);
            Assert.That(bind.interactable, Is.True);
            AssertReachable(scroll, bind);
            bind.onClick.Invoke();
            Assert.That(zone.assignedDepartmentId, Is.EqualTo(department.departmentId));
            Rebuild(view.GetComponent<RectTransform>());
            scroll = Field<RectTransform>(view, "sectManagerContent").GetComponentInChildren<ScrollRect>();
        }
        SectTab(view, 4).onClick.Invoke();
        Rebuild(view.GetComponent<RectTransform>());
        string summary = TextOf(view);
        foreach (SectFunctionalZoneDefinition definition in SectFunctionalZoneCatalog.All)
            Assert.That(summary, Does.Contain(ItemDatabase.FindDefinition(definition.outputItemId).itemName + "：" +
                warehouse.GetItemCount(definition.outputItemId)));
        Assert.That(progress.functionalZones.Select(zone => zone.assignedDepartmentId), Is.All.EqualTo(department.departmentId));
    }

    [TestCase(MapContentRevealState.Hidden)]
    [TestCase(MapContentRevealState.Hinted)]
    public void HiddenContent_RemainsUnrevealedAndCannotBePlannedOver(MapContentRevealState revealState)
    {
        map.generationSettings = MapGenerationSettings.ForSectOpening(1);
        player.playerData.founding.village.totalLabor = 2;
        progress.exploredCellIndices.Remove(0);
        progress.mapSites.Add(new MapSiteData
        {
            siteId = "hidden_resource", siteName = "不可泄露的地点名", siteType = MapSiteType.Ruin,
            cellIndex = 0, revealState = revealState
        });
        OpenMap(1280f, 720f, 0);
        SelectMapTab(2);
        Assert.That(PlanButtons(), Is.Empty);
        Assert.IsFalse(hud.GetComponentsInChildren<Button>()
            .Any(button => button.name.StartsWith("CellInteraction_transplant_", StringComparison.Ordinal)));
        Assert.That(TextOf(hud), Does.Not.Contain("凝露草药圃"));
        Assert.That(TextOf(hud), Does.Not.Contain("不可泄露的地点名"));
        Assert.That(progress.functionalZones, Is.Empty);
        Assert.That(progress.mapSites.Last().revealState, Is.Not.EqualTo(MapContentRevealState.Discovered),
            "既有匿名线索规则可以揭示线索，规划入口不能发现地点内容");
    }

    [TestCase(1920f, 1080f)]
    [TestCase(1280f, 720f)]
    public void ExistingPlanButton_RechecksCurrentQualificationBeforeWriting(float width, float height)
    {
        OpenMap(width, height, 0);
        SelectMapTab(2);
        Button button = CellButton("plan_herb_guiyuan_zone");
        progress.cellInfluences.Single(influence => influence.cellIndex == 0).controllerSectId = "other_sect";
        Assert.IsFalse(SectFunctionalZoneRules.CanPlan(map, progress, 0, "herb_guiyuan_zone", out string reason));
        button.onClick.Invoke();
        Assert.That(progress.functionalZones, Is.Empty, "旧按钮提交必须重新检查当前规划资格");
        RefreshMap(0);
        Assert.That(PlanButtons(), Is.Empty);
        SelectMapTab(0);
        Assert.That(TextOf(hud), Does.Contain(reason));
    }

    [TestCase(1920f, 1080f)]
    [TestCase(1280f, 720f)]
    public void HandmadeVillageKeepsItsLocationActionsWithoutCropPlanning(float width, float height)
    {
        foreach (int index in new[] { 0, 1 })
            foreach (string id in FreelyPlannedCrops)
                Assert.IsTrue(SectFunctionalZoneRules.CanPlan(map, progress, index, id, out string reason), reason);
        WorldLocation village = WorldLocationRules.CreateStarterVillage(map, 2, progress);
        Assert.NotNull(village);
        int cellIndex = map.GetIndex(new HexCoord(village.position.x, village.position.y));
        Assert.That(progress.mapSites.Any(site => site.cellIndex == cellIndex), Is.False,
            "手建村庄不能由 MapSite 占用检查替代覆盖");
        string bindingBefore = JsonConvert.SerializeObject(village);
        OpenMap(width, height, cellIndex);
        Assert.That(Field<TMP_Text>(hud, "title").text, Is.EqualTo(village.name));
        Assert.That(Field<int>(hud, "selectedInfoTab"), Is.EqualTo(2));

        Assert.That(controller.SelectedLocation, Is.SameAs(village));
        Assert.That(PlanButtons(), Is.Empty, "两种作物都不能在手建村庄格出现规划按钮");
        AssertMapGeometry();
        foreach (LocationAction action in village.availableActions)
        {
            Button button = hud.GetComponentsInChildren<Button>().Single(item =>
                Label(item) == (action.cost > 0 ? action.displayName + "　消耗：" + action.cost : action.displayName));
            Assert.That(button.interactable, Is.EqualTo(action.available));
            AssertReachable(MapScroll(), button);
        }
        Button missions = hud.GetComponentsInChildren<Button>().Single(button =>
            Label(button) == $"地点任务（{village.availableMissionIds.Count}）");
        Assert.That(missions.interactable, Is.True);
        AssertReachable(MapScroll(), missions);
        Assert.That(village.availableActions, Has.Count.EqualTo(3));
        Assert.That(village.availableMissionIds, Has.Count.EqualTo(4));
        Assert.That(JsonConvert.SerializeObject(village), Is.EqualTo(bindingBefore));
        Assert.That(map.cells[cellIndex].locationId, Is.EqualTo(village.id));
        Assert.That(progress.functionalZones, Is.Empty);
        var panel = Field<RectTransform>(hud, "hudControls");
        Assert.That(panel.rect.width, Is.LessThan(width * .30f));
        Assert.That(panel.rect.height, Is.LessThan(height * .70f));
        hud.Refresh(map, progress, -1, false, true, false, player.playerData);
        Assert.IsFalse(panel.gameObject.activeSelf);
        hud.Refresh(map, progress, cellIndex, false, true, false, player.playerData);
        Assert.IsTrue(panel.gameObject.activeSelf);
        Assert.AreEqual(2, Field<int>(hud, "selectedInfoTab"));
    }

    [TestCase(1920f, 1080f, "herb_qingling_zone")]
    [TestCase(1280f, 720f, "herb_qingling_zone")]
    [TestCase(1920f, 1080f, "herb_guiyuan_zone")]
    [TestCase(1280f, 720f, "herb_guiyuan_zone")]
    public void ExistingPlanButtonRejectsNewLocationBindingWithoutChangingProgressOrInventory(
        float width, float height, string definitionId)
    {
        WarehouseManager warehouse = Add<WarehouseManager>();
        WarehouseManager.Instance = warehouse;
        string inventoryBefore = JsonConvert.SerializeObject(warehouse.warehouseData);
        OpenMap(width, height, 0);
        SelectMapTab(2);
        Button staleButton = CellButton("plan_" + definitionId);
        Assert.That(staleButton.interactable, Is.True);
        AssertMapGeometry();
        AssertReachable(MapScroll(), staleButton);

        WorldLocation location = WorldLocationRules.CreatePlayerSect(map, 0, "新绑定宗门");
        Assert.NotNull(location);
        string progressBefore = JsonConvert.SerializeObject(progress);
        string locationBefore = JsonConvert.SerializeObject(location);
        Assert.IsFalse(SectFunctionalZoneRules.CanPlan(map, progress, 0, definitionId, out string reason));
        Assert.That(staleButton.gameObject.activeInHierarchy, Is.True, "尚未刷新，点击的是地点绑定前生成的真实按钮");

        staleButton.onClick.Invoke();

        Assert.That(progress.functionalZones, Is.Empty);
        Assert.That(JsonConvert.SerializeObject(progress), Is.EqualTo(progressBefore));
        Assert.That(JsonConvert.SerializeObject(location), Is.EqualTo(locationBefore));
        Assert.That(map.cells[0].locationId, Is.EqualTo(location.id));
        Assert.That(JsonConvert.SerializeObject(warehouse.warehouseData), Is.EqualTo(inventoryBefore));
        Assert.IsNull(SaveManager.Instance);
        RefreshMap(0);
        Assert.That(PlanButtons(), Is.Empty);
        SelectMapTab(0);
        Assert.That(TextOf(hud), Does.Contain(reason));
    }

    private void OpenMap(float width, float height, int cellIndex)
    {
        GameObject root = NewObject("FunctionalZoneMapUI");
        GameObject hudObject = new GameObject("HUD");
        hudObject.transform.SetParent(root.transform, false);
        hud = hudObject.AddComponent<WorldMapHudController>();
        if (Field<Canvas>(hud, "hudCanvas") == null) Invoke(hud, "Awake");
        ConfigureCanvas(Field<Canvas>(hud, "hudCanvas"), width, height);
        GameObject interactionObject = new GameObject("Interaction");
        interactionObject.transform.SetParent(root.transform, false);
        interactionObject.AddComponent<WorldMapInteractionController>();
        controller = root.AddComponent<WorldMap3DController>();
        if (Field<WorldMapHudController>(controller, "hud") == null) Invoke(controller, "Awake");
        RefreshMap(cellIndex);
    }

    private void RefreshMap(int index)
    {
        controller.SelectCellFromUi(index);
        hud.SetVisible(true);
        hud.Refresh(map, progress, index, false, true, true, player.playerData);
        Rebuild(hud.GetComponent<RectTransform>());
    }

    private void SelectMapTab(int index)
    {
        Field<List<Button>>(hud, "infoTabButtons")[index].onClick.Invoke();
        Rebuild(hud.GetComponent<RectTransform>());
    }

    private void AssertMapGeometry()
    {
        RectTransform root = hud.GetComponent<RectTransform>();
        RectTransform panel = Field<RectTransform>(hud, "hudControls");
        Bounds panelBounds = BoundsIn(root, panel);
        Assert.That(panelBounds.min.x, Is.GreaterThanOrEqualTo(root.rect.xMin));
        Assert.That(panelBounds.max.x, Is.LessThanOrEqualTo(root.rect.xMax));
        Assert.That(MapScroll().viewport.rect.width, Is.GreaterThan(300f));
        Assert.That(MapScroll().viewport.rect.height, Is.GreaterThan(150f));
        foreach (Button tab in Field<List<Button>>(hud, "infoTabButtons"))
        {
            Assert.That(tab.GetComponent<RectTransform>().rect.width, Is.EqualTo(UIComponentStyles.CompactTabButtonWidth).Within(0.5f));
            Assert.That(tab.GetComponent<RectTransform>().rect.height, Is.EqualTo(UIComponentStyles.CompactTabBarHeight).Within(0.5f));
        }
    }

    private static void AssertReachable(ScrollRect scroll, Button button)
    {
        RectTransform rect = button.GetComponent<RectTransform>();
        Assert.That(button.gameObject.activeInHierarchy, Is.True);
        Assert.That(rect.rect.width, Is.GreaterThan(180f));
        Assert.That(rect.rect.height, Is.GreaterThanOrEqualTo(39.5f));
        Bounds inContent = BoundsIn(scroll.content, rect);
        float excess = scroll.content.rect.height - scroll.viewport.rect.height;
        if (excess > 0f)
            scroll.verticalNormalizedPosition = 1f - Mathf.Clamp01((scroll.content.rect.yMax - inContent.max.y) / excess);
        Canvas.ForceUpdateCanvases();
        Bounds visible = BoundsIn(scroll.viewport, rect);
        Assert.That(visible.min.x, Is.GreaterThanOrEqualTo(scroll.viewport.rect.xMin - 0.5f));
        Assert.That(visible.max.x, Is.LessThanOrEqualTo(scroll.viewport.rect.xMax + 0.5f));
        Assert.That(visible.min.y, Is.GreaterThanOrEqualTo(scroll.viewport.rect.yMin - 0.5f));
        Assert.That(visible.max.y, Is.LessThanOrEqualTo(scroll.viewport.rect.yMax + 0.5f));
        TMP_Text label = button.GetComponentInChildren<TMP_Text>();
        Assert.That(label.GetPreferredValues(label.text, label.rectTransform.rect.width, Mathf.Infinity).y,
            Is.LessThanOrEqualTo(label.rectTransform.rect.height + 1f));
    }

    private static Bounds BoundsIn(RectTransform parent, RectTransform rect)
    {
        Vector3[] corners = new Vector3[4];
        rect.GetWorldCorners(corners);
        Bounds bounds = new Bounds(parent.InverseTransformPoint(corners[0]), Vector3.zero);
        foreach (Vector3 corner in corners) bounds.Encapsulate(parent.InverseTransformPoint(corner));
        return bounds;
    }

    private static void ConfigureCanvas(Canvas canvas, float width, float height)
    {
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.GetComponent<RectTransform>().sizeDelta = new Vector2(width, height);
    }

    private static void Rebuild(RectTransform root)
    {
        for (int pass = 0; pass < 2; pass++)
        {
            Canvas.ForceUpdateCanvases();
            LayoutRebuilder.ForceRebuildLayoutImmediate(root);
            foreach (ScrollRect scroll in root.GetComponentsInChildren<ScrollRect>())
                LayoutRebuilder.ForceRebuildLayoutImmediate(scroll.content);
        }
        Canvas.ForceUpdateCanvases();
    }

    private Button CellButton(string id) => hud.GetComponentsInChildren<Button>().Single(button => button.name == "CellInteraction_" + id);
    private Button[] PlanButtons() => hud.GetComponentsInChildren<Button>().Where(button => button.name.StartsWith("CellInteraction_plan_", StringComparison.Ordinal)).ToArray();
    private ScrollRect MapScroll() => Field<RectTransform>(hud, "infoContent").GetComponentInParent<ScrollRect>();
    private static Button SectTab(SectWorldInterface view, int index) => Field<List<Button>>(view, "sectManagerTabButtons")[index];
    private static string Label(Button button) => button.GetComponentInChildren<TMP_Text>().text;
    private static string TextOf(Component view) => string.Join("\n", view.GetComponentsInChildren<TMP_Text>().Select(text => text.text));
    private static T Field<T>(object target, string name) => (T)target.GetType().GetField(name, PrivateInstance).GetValue(target);
    private static void Invoke(object target, string name) => target.GetType().GetMethod(name, PrivateInstance).Invoke(target, null);
    private T Add<T>() where T : Component => NewObject(typeof(T).Name).AddComponent<T>();
    private GameObject NewObject(string name) { GameObject result = new GameObject(name); created.Add(result); return result; }

    private static void ClearStatics()
    {
        PlayerManager.Instance = null;
        NPCManager.Instance = null;
        WarehouseManager.Instance = null;
        MissionManager.Instance = null;
        TimeManager.Instance = null;
        UIManager.Instance = null;
        ItemDatabase.Instance = null;
        foreach (Type type in new[] { typeof(SaveManager), typeof(EventManager), typeof(SectWorldInterface), typeof(GameFlowStateManager) })
            type.GetField("<Instance>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic)?.SetValue(null, null);
    }
}
