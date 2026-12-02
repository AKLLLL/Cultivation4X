using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Cultivation4X.WorldMap;
using Newtonsoft.Json;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

public sealed class ProductionRecipeUITests
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    private const string OrdinaryHealingId = "production_001";
    private const string RouteHealingId = "founding_route_alchemy";
    private const string ZhujiId = "production_zhuji_001";
    private readonly List<Object> created = new List<Object>();
    private PlayerManager player;
    private MissionManager missions;
    private WarehouseManager warehouse;
    private NPCManager npcs;

    [SetUp]
    public void SetUp()
    {
        ClearStatics();
        WorldMapSession.Clear();
        PlayerManager.Instance = player = Add<PlayerManager>();
        player.playerData = new PlayerData
        {
            availableFacilities = new List<FacilityType> { FacilityType.AlchemyRoom },
            founding = new FoundingState
            {
                initialized = true, sectCreated = true, stage = FoundingStage.Cave,
                selectedTechniqueId = "chiyang", village = new VillageState()
            }
        };
        NPCManager.Instance = npcs = Add<NPCManager>();
        npcs.RestoreCharacters(Enumerable.Range(1, 12).Select(index => new CharacterState
        {
            characterId = "recipe_actor_" + index.ToString("00"), displayName = "炼丹弟子" + index.ToString("00"),
            hasGeneratedProfile = true, realm = CultivationRealm.QiRefining,
            baseAttack = 10, baseIntelligence = 10, baseAgility = 10, basePhysique = 10,
            baseComprehension = 10, baseCombatComprehension = 10
        }));
        foreach (NPCRuntime npc in npcs.GetAllNPC()) created.Add(npc.Data);
        WarehouseManager.Instance = warehouse = Add<WarehouseManager>();
        MissionManager.Instance = missions = Add<MissionManager>();
        missions.LoadMissionsFromJson();
        MissionData[] recipes = new[] { OrdinaryHealingId, RouteHealingId, ZhujiId }
            .Select(missions.GetMissionData).ToArray();
        Assert.That(recipes, Is.All.Not.Null, "测试必须使用三张真实配方配置");
        warehouse.warehouseData.items = recipes.SelectMany(recipe => recipe.itemCosts)
            .GroupBy(cost => cost.itemId).Select(group => new ItemStack
                { itemId = group.Key, count = group.Sum(cost => cost.count) + 10 }).ToList();
        UIManager manager = Add<UIManager>();
        UIManager.Instance = manager;
        manager.Configure(manager.transform, manager.transform, manager.transform, null, null,
            Array.Empty<UIWindowRegistration>());
        Assert.IsNull(SaveManager.Instance, "界面测试不得触及用户存档");
    }

    [TearDown]
    public void TearDown()
    {
        for (int index = created.Count - 1; index >= 0; index--)
            if (created[index] != null) Object.DestroyImmediate(created[index]);
        created.Clear();
        ClearStatics();
        WorldMapSession.Clear();
    }

    [TestCase(1920f, 1080f, false)]
    [TestCase(1280f, 720f, false)]
    [TestCase(1920f, 1080f, true)]
    [TestCase(1280f, 720f, true)]
    public void BothProductionEntrances_ShowOneHealingRecipeAndIndependentZhuji(float width, float height, bool qingmu)
    {
        player.playerData.founding.selectedTechniqueId = qingmu ? "qingmu" : "chiyang";
        string healingId = qingmu ? RouteHealingId : OrdinaryHealingId;
        CollectionAssert.AreEquivalent(new[] { healingId, ZhujiId },
            ProductionCatalog.GetVisibleRecipes(FacilityType.AlchemyRoom).Select(recipe => recipe.id));
        AlchemyPanel view = OpenAlchemy(width, height);
        ScrollRect scroll = RecipeScroll(view);
        Button[] choices = scroll.content.GetComponentsInChildren<Button>()
            .Where(button => button.name.StartsWith("Recipe_", StringComparison.Ordinal)).ToArray();
        CollectionAssert.AreEquivalent(new[] { "Recipe_" + healingId, "Recipe_" + ZhujiId }, choices.Select(button => button.name));
        Assert.That(choices.All(button => button.gameObject.activeInHierarchy && button.interactable), Is.True);
        AssertPanelGeometry(view, width, height);
        foreach (Button choice in choices) AssertReachable(scroll, choice);
        string text = TextOf(view);
        Assert.That(text, Does.Contain(ItemName("healing_pill_001")).And.Contain(ItemName("pill_001")),
            "列表必须说明两张配方的真实产物，不能都只显示丹药数量");

        MissionPanel missionView = OpenOtherMissions(width, height);
        Button[] missionButtons = missionView.GetComponentsInChildren<Button>();
        foreach (string recipeId in new[] { healingId, ZhujiId })
        {
            string name = missions.GetMissionData(recipeId).name;
            Assert.AreEqual(1, missionButtons.Count(button => Label(button).StartsWith(name, StringComparison.Ordinal)),
                "普通任务页应使用同一替代规则，只显示一个入口：" + recipeId);
        }
        string hiddenName = missions.GetMissionData(qingmu ? OrdinaryHealingId : RouteHealingId).name;
        string visibleName = missions.GetMissionData(healingId).name;
        if (hiddenName != visibleName)
            Assert.IsFalse(missionButtons.Any(button => Label(button).StartsWith(hiddenName, StringComparison.Ordinal)));
    }

    [TestCase(1920f, 1080f)]
    [TestCase(1280f, 720f)]
    public void SelectingZhuji_ScrollsToLastDiscipleAndSubmitsTheConfiguredRecipe(float width, float height)
    {
        AlchemyPanel view = OpenAlchemy(width, height);
        RecipeButton(view, ZhujiId).onClick.Invoke();
        Rebuild(view, width, height);
        ScrollRect scroll = RecipeScroll(view);
        Button[] actors = scroll.content.GetComponentsInChildren<Button>()
            .Where(button => button.name.StartsWith("Actor_", StringComparison.Ordinal)).ToArray();
        Assert.AreEqual(npcs.GetLivingNPC().Count, actors.Length);
        Assert.That(scroll.content.rect.height, Is.GreaterThan(scroll.viewport.rect.height + 1f),
            "足够多的弟子必须真正进入滚动内容，而不是挤扁按钮或撑出面板");
        AssertPanelGeometry(view, width, height);
        foreach (Button button in actors) AssertButtonGeometry(scroll, button);
        Button last = actors.Last();
        AssertReachable(scroll, last);
        Assert.IsTrue(last.gameObject.activeInHierarchy && last.interactable);
        NPCRuntime selected = npcs.GetRuntime(last.name.Substring("Actor_".Length));
        Dictionary<string, int> before = warehouse.warehouseData.items.ToDictionary(item => item.itemId, item => item.count);
        MissionData data = missions.GetMissionData(ZhujiId);

        last.onClick.Invoke();
        Rebuild(view, width, height);

        Mission running = missions.GetActiveMissions().Single();
        Assert.AreEqual(ZhujiId, running.Data.id);
        Assert.AreSame(selected, running.AssignedNPC);
        Assert.AreSame(running, selected.CurrentMission);
        Assert.AreEqual(data.needDays, running.RemainingDays);
        foreach (IGrouping<string, ItemReward> cost in data.itemCosts.GroupBy(item => item.itemId))
            Assert.AreEqual(before[cost.Key] - cost.Sum(item => item.count), warehouse.GetItemCount(cost.Key));
        Assert.That(TextOf(view), Does.Contain(selected.Character.displayName)
            .And.Contain("剩余 " + data.needDays + " 天"));
        AssertPanelGeometry(view, width, height);
        Assert.IsNull(SaveManager.Instance);
    }

    [TestCase(1920f, 1080f)]
    [TestCase(1280f, 720f)]
    public void AlchemyWindow_RealDaySettlementRefreshesRemainingDaysAndCompletion(float width, float height)
    {
        TimeManager.Instance = Add<TimeManager>();
        TimeManager time = TimeManager.Instance;
        RewardManager.Instance = Add<RewardManager>();
        player.playerData.monthlyPlanTemplates.Add(new MonthlyPlanTemplate
        {
            id = "recipe_ui_free", name = "自由安排",
            discipleIds = npcs.GetLivingNPC().Select(npc => npc.CharacterId).ToList(),
            days = Enumerable.Repeat(MonthlyActivityType.Free, 30).ToList()
        });
        AlchemyPanel view = OpenAlchemy(width, height);
        typeof(AlchemyPanel).GetMethod("Start", PrivateInstance).Invoke(view, null);
        // EditMode手动执行帧钩子；旧界面没有LateUpdate时保持原样，以实际陈旧文字证明失败。
        Action renderFrame = () =>
        {
            typeof(AlchemyPanel).GetMethod("LateUpdate", PrivateInstance)?.Invoke(view, null);
            Rebuild(view, width, height);
        };

        RecipeButton(view, OrdinaryHealingId).onClick.Invoke();
        Rebuild(view, width, height);
        Button actorButton = view.GetComponentsInChildren<Button>()
            .First(button => button.name.StartsWith("Actor_", StringComparison.Ordinal));
        actorButton.onClick.Invoke();
        renderFrame();
        Mission running = missions.GetActiveMissions().Single();
        Assert.AreEqual(2, running.RemainingDays, "使用真实2日疗伤丹配方");
        Assert.That(TextOf(view), Does.Contain("剩余 2 天"));
        int herbAfterStart = warehouse.GetItemCount("herb_qingling");
        int stoneAfterStart = warehouse.GetItemCount(FacilityRules.SpiritStoneId);
        int pillsBeforeCompletion = warehouse.GetItemCount("healing_pill_001");

        Button beforeSettlement = RecipeButton(view, OrdinaryHealingId);
        bool sawAdvancingNotification = false;
        bool deferredDuringNotification = false;
        Action<int> inspectNotification = _ =>
        {
            sawAdvancingNotification = time.IsAdvancingDay;
            renderFrame();
            deferredDuringNotification = ReferenceEquals(beforeSettlement, RecipeButton(view, OrdinaryHealingId));
        };
        time.OnDayPassed += inspectNotification;
        try { time.AdvanceOneDayForTesting(); }
        finally { time.OnDayPassed -= inspectNotification; }
        Assert.AreEqual(1, time.CurrentDay);
        Assert.AreEqual(1, running.RemainingDays, "真实任务必须先完成本日工作");
        Assert.IsTrue(sawAdvancingNotification);
        Assert.IsTrue(deferredDuringNotification, "日结通知期间即使执行帧钩子，也不能重新计算按钮");
        renderFrame();
        Assert.That(TextOf(view), Does.Contain("剩余 1 天").And.Not.Contain("剩余 2 天"),
            "丹房持续打开时，应通过真实日结通知更新剩余日数");
        Assert.IsFalse(RecipeButton(view, OrdinaryHealingId).interactable);

        time.AdvanceOneDayForTesting();
        Assert.AreEqual(2, time.CurrentDay);
        Assert.AreEqual(MissionState.Completed, running.State);
        renderFrame();
        Assert.That(TextOf(view), Does.Not.Contain("当前炼丹：").And.Not.Contain("剩余 1 天"));
        Assert.IsTrue(RecipeButton(view, OrdinaryHealingId).interactable,
            "完工后的界面须读取最终人员和设施占用");
        Assert.AreEqual(pillsBeforeCompletion + 1, warehouse.GetItemCount("healing_pill_001"));
        Assert.AreEqual(herbAfterStart, warehouse.GetItemCount("herb_qingling"));
        Assert.AreEqual(stoneAfterStart, warehouse.GetItemCount(FacilityRules.SpiritStoneId));
        AssertPanelGeometry(view, width, height);
        Assert.IsNull(SaveManager.Instance);
    }

    [TestCase(1920f, 1080f)]
    [TestCase(1280f, 720f)]
    public void AlchemyWindow_InventoryAndExternalStartRefreshOnlyAfterTheCommand(float width, float height)
    {
        warehouse.warehouseData.items.RemoveAll(item => item.itemId == "herb_002");
        AlchemyPanel view = OpenAlchemy(width, height);
        Button unavailable = RecipeButton(view, ZhujiId);
        Assert.IsFalse(unavailable.interactable);
        Assert.IsTrue(warehouse.TryAddItem("herb_002", 1));
        Assert.AreSame(unavailable, RecipeButton(view, ZhujiId), "库存通知只标记变化");
        Assert.IsFalse(unavailable.interactable);
        RenderAlchemyFrame(view, width, height);
        Assert.IsTrue(RecipeButton(view, ZhujiId).interactable);
        RecipeButton(view, ZhujiId).onClick.Invoke();
        Rebuild(view, width, height);
        Button staleActor = ActorButtons(view).First();
        Button.ButtonClickedEvent staleClick = staleActor.onClick;
        NPCRuntime actor = npcs.GetRuntime(staleActor.name.Substring("Actor_".Length));
        Button beforeStart = RecipeButton(view, ZhujiId);
        bool costNotificationSeen = false;
        bool sourceStillSubmitting = false;
        bool actorNotBoundYet = false;
        bool treeUnchangedDuringCost = false;
        Action inspectCost = () =>
        {
            costNotificationSeen = true;
            sourceStillSubmitting = missions.IsSubmittingMission;
            actorNotBoundYet = actor.CurrentMission == null;
            treeUnchangedDuringCost = ReferenceEquals(beforeStart, RecipeButton(view, ZhujiId));
        };
        MissionPanel otherEntrance = OpenOtherMissions(width, height);
        otherEntrance.SelectMission(ZhujiId);
        otherEntrance.SetSelectedNPC(actor);
        warehouse.OnInventoryChanged += inspectCost;
        try { otherEntrance.OnStartButtonClick(); }
        finally { warehouse.OnInventoryChanged -= inspectCost; }
        Assert.IsTrue(costNotificationSeen && sourceStillSubmitting && actorNotBoundYet);
        Assert.IsTrue(treeUnchangedDuringCost, "不能在扣料早于任务登记时重绘旧可执行状态");
        Assert.AreSame(beforeStart, RecipeButton(view, ZhujiId));
        Assert.AreEqual(1, missions.GetActiveMissions().Count);
        Assert.AreEqual(ZhujiId, actor.CurrentMission.Data.id);

        RenderAlchemyFrame(view, width, height);
        Assert.That(TextOf(view), Does.Contain("剩余 5 天"));
        Assert.IsFalse(RecipeButton(view, ZhujiId).interactable);
        Assert.IsEmpty(ActorButtons(view));
        Assert.IsNull(PendingRecipe(view), "设施已占用时取消旧选人展开");
        Button afterRefresh = RecipeButton(view, ZhujiId);
        RenderAlchemyFrame(view, width, height);
        Assert.AreSame(afterRefresh, RecipeButton(view, ZhujiId), "没有新通知时不反复重建");
        string inventory = JsonConvert.SerializeObject(warehouse.warehouseData);
        Assert.IsFalse(missions.CanTriggerMission(ZhujiId, actor, out string reason));
        LogAssert.Expect(LogType.Warning, reason);
        staleClick.Invoke();
        Assert.AreEqual(1, missions.GetActiveMissions().Count, "旧候选回调仍须重新检查资格");
        Assert.AreEqual(inventory, JsonConvert.SerializeObject(warehouse.warehouseData));
        AssertPanelGeometry(view, width, height);
    }

    [TestCase(1920f, 1080f)]
    [TestCase(1280f, 720f)]
    public void AlchemyWindow_FacilityChangesAndReplacementCancelOnlyInvalidSelection(float width, float height)
    {
        player.SetFacilityAvailableForStory(FacilityType.AlchemyRoom, false);
        AlchemyPanel view = OpenAlchemy(width, height);
        Assert.That(TextOf(view), Does.Contain("暂无已开放的炼丹配方"));
        player.SetFacilityAvailableForStory(FacilityType.AlchemyRoom);
        Assert.That(TextOf(view), Does.Contain("暂无已开放的炼丹配方"));
        RenderAlchemyFrame(view, width, height);
        RecipeButton(view, OrdinaryHealingId).onClick.Invoke();
        Rebuild(view, width, height);
        Assert.AreEqual(OrdinaryHealingId, PendingRecipe(view));

        Assert.IsTrue(warehouse.RemoveItem("herb_qingling", warehouse.GetItemCount("herb_qingling")));
        RenderAlchemyFrame(view, width, height);
        Assert.AreEqual(OrdinaryHealingId, PendingRecipe(view), "缺料不使仍可见的配方选择失效");
        Assert.AreEqual(npcs.GetLivingNPC().Count, ActorButtons(view).Length);
        Assert.IsTrue(ActorButtons(view).All(button => !button.interactable));
        Assert.IsTrue(warehouse.TryAddItem("herb_qingling", 10));
        RenderAlchemyFrame(view, width, height);
        Assert.IsTrue(ActorButtons(view).All(button => button.interactable));

        // 构造青木路线已选定的状态，再通过真实设施开放入口发布变化。
        player.playerData.founding.selectedTechniqueId = "qingmu";
        player.SetFacilityAvailableForStory(FacilityType.AlchemyRoom);
        RenderAlchemyFrame(view, width, height);
        CollectionAssert.AreEquivalent(new[] { RouteHealingId, ZhujiId }, RecipeIds(view));
        Assert.IsNull(PendingRecipe(view), "被路线配方替代隐藏的旧配方必须取消选择");
        Assert.IsEmpty(ActorButtons(view));
        RecipeButton(view, RouteHealingId).onClick.Invoke();
        player.SetFacilityAvailableForStory(FacilityType.AlchemyRoom, false);
        RenderAlchemyFrame(view, width, height);
        Assert.IsNull(PendingRecipe(view));
        Assert.IsEmpty(RecipeIds(view));
        Assert.IsEmpty(missions.GetActiveMissions());
    }

    [TestCase(1920f, 1080f)]
    [TestCase(1280f, 720f)]
    public void AlchemyWindow_RosterNotificationsPreservePixelOffsetAndClampShorterContent(float width, float height)
    {
        AlchemyPanel view = OpenAlchemy(width, height);
        RecipeButton(view, ZhujiId).onClick.Invoke();
        Rebuild(view, width, height);
        ScrollRect scroll = RecipeScroll(view);
        AssertReachable(scroll, ActorButtons(view).Last());
        float offset = ScrollOffset(scroll);
        Assert.That(offset, Is.GreaterThan(20f));
        Transform before = scroll.content.GetChild(0);
        Assert.IsTrue(warehouse.TryAddItem(FacilityRules.SpiritStoneId, 1));
        player.SetFacilityAvailableForStory(FacilityType.AlchemyRoom);
        RestoreRecipeActors(20);
        Assert.AreSame(before, scroll.content.GetChild(0), "同帧多种通知不能各自重建界面");
        RenderAlchemyFrame(view, width, height);
        Assert.AreEqual(ZhujiId, PendingRecipe(view));
        Assert.AreEqual(20, ActorButtons(view).Length);
        Assert.That(ScrollOffset(scroll), Is.EqualTo(offset).Within(2f), "增长后保留像素偏移，不同比例跳到别处");
        Transform after = scroll.content.GetChild(0);
        Assert.AreNotSame(before, after);
        RenderAlchemyFrame(view, width, height);
        Assert.AreSame(after, scroll.content.GetChild(0), "同帧通知合并后只刷新一次");
        AssertReachable(scroll, ActorButtons(view).Last());
        float previousOffset = ScrollOffset(scroll);
        RestoreRecipeActors(3);
        RenderAlchemyFrame(view, width, height);
        Assert.AreEqual(ZhujiId, PendingRecipe(view));
        Assert.AreEqual(3, ActorButtons(view).Length);
        float remainingRange = Mathf.Max(0f, scroll.content.rect.height - scroll.viewport.rect.height);
        Assert.That(ScrollOffset(scroll), Is.EqualTo(Mathf.Min(previousOffset, remainingRange)).Within(2f));
        Assert.That(scroll.verticalNormalizedPosition, Is.InRange(-0.00001f, 1.00001f),
            "ScrollRect按浮点边界反算归一化位置时允许微小舍入误差，像素偏移仍须满足上方clamp断言");
        AssertReachable(scroll, ActorButtons(view).Last());
        AssertPanelGeometry(view, width, height);
    }

    [TestCase(1920f, 1080f)]
    [TestCase(1280f, 720f)]
    public void AlchemyWindow_HiddenPanelRestoresOnceWithoutResettingSelectionOrScroll(float width, float height)
    {
        AlchemyPanel view = OpenAlchemy(width, height);
        RecipeButton(view, ZhujiId).onClick.Invoke();
        Rebuild(view, width, height);
        ScrollRect scroll = RecipeScroll(view);
        AssertReachable(scroll, ActorButtons(view).Last());
        float offset = ScrollOffset(scroll);
        GameObject panel = view.transform.Find("AlchemyRoom").gameObject;
        Transform before = scroll.content.GetChild(0);
        UIManager.Instance.ClosePanel(panel);
        RenderAlchemyFrame(view, width, height);
        Assert.IsTrue(warehouse.TryAddItem(FacilityRules.SpiritStoneId, 1));
        player.SetFacilityAvailableForStory(FacilityType.AlchemyRoom);
        RenderAlchemyFrame(view, width, height);
        Assert.IsFalse(panel.activeInHierarchy);
        Assert.AreSame(before, scroll.content.GetChild(0), "关闭时不能重建隐藏内容");
        Assert.AreEqual(ZhujiId, PendingRecipe(view));

        UIManager.Instance.OpenPanel(panel); // 直接恢复子面板，不调用会重置选择的AlchemyPanel.Open。
        RenderAlchemyFrame(view, width, height);
        Assert.AreEqual(ZhujiId, PendingRecipe(view));
        Assert.AreEqual(12, ActorButtons(view).Length);
        Assert.That(ScrollOffset(scroll), Is.EqualTo(offset).Within(2f));
        Transform after = scroll.content.GetChild(0);
        Assert.AreNotSame(before, after);
        RenderAlchemyFrame(view, width, height);
        Assert.AreSame(after, scroll.content.GetChild(0));
        AssertReachable(scroll, ActorButtons(view).Last());

        UIManager.Instance.ClosePanel(panel);
        RenderAlchemyFrame(view, width, height);
        UIManager.Instance.OpenPanel(panel);
        RenderAlchemyFrame(view, width, height);
        Assert.AreNotSame(after, scroll.content.GetChild(0), "无通知时隐藏恢复也应重新读取一次状态");
        Assert.AreEqual(ZhujiId, PendingRecipe(view));
        AssertPanelGeometry(view, width, height);
    }

    [TestCase(1920f, 1080f)]
    [TestCase(1280f, 720f)]
    public void AlchemyWindow_LongRecipeAndActorListsKeepBottomActionsReachableAfterRefresh(float width, float height)
    {
        var templates = (Dictionary<string, MissionData>)typeof(MissionManager)
            .GetField("missionTemplates", PrivateInstance).GetValue(missions);
        for (int index = 0; index < 10; index++)
        {
            MissionData extra = JsonConvert.DeserializeObject<MissionData>(
                JsonConvert.SerializeObject(missions.GetMissionData(OrdinaryHealingId)));
            extra.id = "recipe_ui_extra_" + index.ToString("00");
            extra.name = "界面测试配方" + index.ToString("00");
            templates.Add(extra.id, extra);
        }
        AlchemyPanel view = OpenAlchemy(width, height);
        ScrollRect scroll = RecipeScroll(view);
        string lastId = RecipeIds(view).Last();
        Assert.AreEqual(12, RecipeIds(view).Length);
        AssertReachable(scroll, RecipeButton(view, lastId));
        RecipeButton(view, lastId).onClick.Invoke();
        Rebuild(view, width, height);
        AssertReachable(scroll, ActorButtons(view).Last());
        float offset = ScrollOffset(scroll);
        Assert.IsTrue(warehouse.TryAddItem(FacilityRules.SpiritStoneId, 1));
        RenderAlchemyFrame(view, width, height);
        Assert.AreEqual(lastId, PendingRecipe(view));
        Assert.That(ScrollOffset(scroll), Is.EqualTo(offset).Within(2f));
        Assert.AreEqual(12, ActorButtons(view).Length);
        AssertReachable(scroll, ActorButtons(view).Last());
        Assert.IsTrue(ActorButtons(view).Last().interactable);
        AssertPanelGeometry(view, width, height);
        Assert.IsEmpty(missions.GetActiveMissions());
    }

    [Test]
    public void AlchemyWindow_LateSourcesBindAndRepeatedLifecycleDoesNotDuplicateSubscriptions()
    {
        PlayerManager.Instance = null;
        WarehouseManager.Instance = null;
        NPCManager.Instance = null;
        AlchemyPanel view = OpenAlchemy(1280f, 720f);
        Assert.That(TextOf(view), Does.Contain("系统尚未初始化"));
        PlayerManager.Instance = player;
        WarehouseManager.Instance = warehouse;
        NPCManager.Instance = npcs;
        TimeManager.Instance = Add<TimeManager>();
        TimeManager time = TimeManager.Instance;
        RenderAlchemyFrame(view, 1280f, 720f);
        Assert.AreEqual(2, RecipeIds(view).Length);
        AssertNotificationCounts(view, time, warehouse, player, npcs, 1);
        for (int index = 0; index < 3; index++)
        {
            typeof(AlchemyPanel).GetMethod("OnEnable", PrivateInstance).Invoke(view, null);
            typeof(AlchemyPanel).GetMethod("Start", PrivateInstance).Invoke(view, null);
            view.OpenFromSectLayout();
            RenderAlchemyFrame(view, 1280f, 720f);
        }
        AssertNotificationCounts(view, time, warehouse, player, npcs, 1);
        Transform before = RecipeScroll(view).content.GetChild(0);
        RenderAlchemyFrame(view, 1280f, 720f);
        Assert.AreSame(before, RecipeScroll(view).content.GetChild(0));
        RecipeButton(view, ZhujiId).onClick.Invoke();
        Rebuild(view, 1280f, 720f);
        ScrollRect scroll = RecipeScroll(view);
        AssertReachable(scroll, ActorButtons(view).Last());
        float offset = ScrollOffset(scroll);
        before = scroll.content.GetChild(0);

        TimeManager.Instance = null;
        TimeManager newTime = Add<TimeManager>(); TimeManager.Instance = newTime;
        PlayerManager.Instance = null;
        PlayerManager newPlayer = Add<PlayerManager>(); PlayerManager.Instance = newPlayer;
        newPlayer.playerData = player.playerData;
        WarehouseManager.Instance = null;
        WarehouseManager newWarehouse = Add<WarehouseManager>(); WarehouseManager.Instance = newWarehouse;
        newWarehouse.warehouseData = JsonConvert.DeserializeObject<WarehouseData>(JsonConvert.SerializeObject(warehouse.warehouseData));
        NPCManager.Instance = null;
        NPCManager newNPCs = Add<NPCManager>(); NPCManager.Instance = newNPCs;
        newNPCs.RestoreCharacters(npcs.GetAllNPC().Select(npc => npc.Character).ToList());
        foreach (NPCRuntime npc in newNPCs.GetAllNPC()) created.Add(npc.Data);
        view.enabled = false;
        typeof(AlchemyPanel).GetMethod("OnDisable", PrivateInstance).Invoke(view, null);
        AssertNotificationCounts(view, time, warehouse, player, npcs, 0);
        AssertNotificationCounts(view, newTime, newWarehouse, newPlayer, newNPCs, 0);
        Assert.DoesNotThrow(() => warehouse.TryAddItem(FacilityRules.SpiritStoneId, 1));
        RenderAlchemyFrame(view, 1280f, 720f);
        Assert.AreSame(before, scroll.content.GetChild(0), "脚本禁用期间不重建");
        view.enabled = true;
        typeof(AlchemyPanel).GetMethod("OnEnable", PrivateInstance).Invoke(view, null);
        RenderAlchemyFrame(view, 1280f, 720f);
        AssertNotificationCounts(view, newTime, newWarehouse, newPlayer, newNPCs, 1);
        Assert.AreEqual(ZhujiId, PendingRecipe(view));
        Assert.That(ScrollOffset(scroll), Is.EqualTo(offset).Within(2f));

        WarehouseManager.Instance = warehouse;
        RenderAlchemyFrame(view, 1280f, 720f);
        AssertNotificationCounts(view, newTime, warehouse, newPlayer, newNPCs, 1);
        AssertNotificationCounts(view, time, newWarehouse, player, npcs, 0);

        // 当前单例再次变化但尚未到下一帧时，销毁也必须向实际已订阅的来源解绑。
        WarehouseManager.Instance = newWarehouse;
        // 此EditMode夹具手动执行普通MonoBehaviour生命周期；与Awake/OnEnable/OnDisable一致。
        typeof(AlchemyPanel).GetMethod("OnDestroy", PrivateInstance).Invoke(view, null);
        Object.DestroyImmediate(view.gameObject);
        AssertNotificationCounts(view, newTime, newWarehouse, newPlayer, newNPCs, 0);
        AssertNotificationCounts(view, time, warehouse, player, npcs, 0);
        Assert.DoesNotThrow(() => newWarehouse.TryAddItem(FacilityRules.SpiritStoneId, 1));
        Assert.DoesNotThrow(() => newPlayer.SetFacilityAvailableForStory(FacilityType.AlchemyRoom));
        Assert.DoesNotThrow(newNPCs.ClearCharacters);
        Assert.IsNull(SaveManager.Instance);
    }

    [TestCase(1920f, 1080f)]
    [TestCase(1280f, 720f)]
    public void MissingZhujiIngredient_LeavesHealingAvailableAndBothViewsShowTheSameRefusal(float width, float height)
    {
        warehouse.warehouseData.items.RemoveAll(item => item.itemId == "herb_002");
        NPCRuntime actor = npcs.GetLivingNPC().First();
        Assert.IsFalse(missions.CanTriggerMission(ZhujiId, actor, out string reason));
        Assert.That(reason, Does.Contain("不足"));
        AlchemyPanel view = OpenAlchemy(width, height);
        Button refused = RecipeButton(view, ZhujiId);
        Assert.IsFalse(refused.interactable);
        Assert.That(Label(refused), Does.Contain(reason));
        Assert.That(Label(refused), Does.Contain("归元青芽"));
        Assert.That(Label(refused), Does.Not.Contain("herb_002"));
        Assert.IsTrue(RecipeButton(view, OrdinaryHealingId).interactable);
        AssertReachable(RecipeScroll(view), refused);

        MissionPanel missionView = OpenOtherMissions(width, height);
        string name = missions.GetMissionData(ZhujiId).name;
        Button missionChoice = missionView.GetComponentsInChildren<Button>()
            .Single(button => Label(button).StartsWith(name, StringComparison.Ordinal));
        Assert.IsFalse(missionChoice.interactable);
        Assert.That(Label(missionChoice), Does.Contain(reason));
        Assert.That(Label(missionChoice), Does.Contain("归元青芽"));
        Assert.That(Label(missionChoice), Does.Not.Contain("herb_002"));
        missionView.SelectMission(ZhujiId);
        missionView.SetSelectedNPC(actor);
        string inventory = JsonConvert.SerializeObject(warehouse.warehouseData);
        missionView.OnStartButtonClick();
        Assert.IsEmpty(missions.GetActiveMissions());
        Assert.IsNull(actor.CurrentMission);
        Assert.AreEqual(inventory, JsonConvert.SerializeObject(warehouse.warehouseData));
        Assert.That(TextOf(missionView), Does.Contain(reason));
    }

    private AlchemyPanel OpenAlchemy(float width, float height)
    {
        AlchemyPanel view = Add<AlchemyPanel>();
        if (typeof(AlchemyPanel).GetField("panel", PrivateInstance).GetValue(view) == null)
            typeof(AlchemyPanel).GetMethod("Awake", PrivateInstance).Invoke(view, null);
        view.OpenFromSectLayout();
        Rebuild(view, width, height);
        return view;
    }

    private static void RenderAlchemyFrame(AlchemyPanel view, float width, float height)
    {
        typeof(AlchemyPanel).GetMethod("LateUpdate", PrivateInstance).Invoke(view, null);
        Rebuild(view, width, height);
    }

    private void RestoreRecipeActors(int count)
    {
        npcs.RestoreCharacters(Enumerable.Range(1, count).Select(index => new CharacterState
        {
            characterId = "recipe_actor_" + index.ToString("00"), displayName = "炼丹弟子" + index.ToString("00"),
            hasGeneratedProfile = true, realm = CultivationRealm.QiRefining,
            baseAttack = 10, baseIntelligence = 10, baseAgility = 10, basePhysique = 10,
            baseComprehension = 10, baseCombatComprehension = 10
        }));
        foreach (NPCRuntime npc in npcs.GetAllNPC()) created.Add(npc.Data);
    }

    private static Button[] ActorButtons(AlchemyPanel view) => view.GetComponentsInChildren<Button>()
        .Where(button => button.name.StartsWith("Actor_", StringComparison.Ordinal)).ToArray();

    private static string[] RecipeIds(AlchemyPanel view) => view.GetComponentsInChildren<Button>()
        .Where(button => button.name.StartsWith("Recipe_", StringComparison.Ordinal))
        .Select(button => button.name.Substring("Recipe_".Length)).ToArray();

    private static string PendingRecipe(AlchemyPanel view) =>
        (string)typeof(AlchemyPanel).GetField("pendingMissionId", PrivateInstance).GetValue(view);

    private static float ScrollOffset(ScrollRect scroll) =>
        Mathf.Max(0f, scroll.content.rect.height - scroll.viewport.rect.height) *
        (1f - Mathf.Clamp01(scroll.verticalNormalizedPosition));

    private static void AssertNotificationCounts(AlchemyPanel view, TimeManager time,
        WarehouseManager inventory, PlayerManager sect, NPCManager roster, int expected)
    {
        foreach (KeyValuePair<object, string> source in new[]
        {
            new KeyValuePair<object, string>(time, "OnDayPassed"),
            new KeyValuePair<object, string>(inventory, "OnInventoryChanged"),
            new KeyValuePair<object, string>(sect, "OnFoundingChanged"),
            new KeyValuePair<object, string>(roster, "OnRosterChanged")
        })
        {
            Delegate listeners = (Delegate)source.Key.GetType().GetField(source.Value, PrivateInstance).GetValue(source.Key);
            int actual = listeners?.GetInvocationList().Count(listener => ReferenceEquals(listener.Target, view)) ?? 0;
            Assert.AreEqual(expected, actual, source.Value + "应只保留当前界面的一份订阅");
        }
    }

    private MissionPanel OpenOtherMissions(float width, float height)
    {
        GameObject root = new GameObject("ProductionRecipeUI_MissionPanel", typeof(RectTransform));
        created.Add(root);
        root.SetActive(false);
        MissionPanel view = root.AddComponent<MissionPanel>();
        RuntimeUIFactory.Canvas(root, 840);
        typeof(MissionPanel).GetField("missionPanel", PrivateInstance).SetValue(view, root);
        view.npcNameText = RuntimeUIFactory.Text(root.transform, string.Empty);
        typeof(MissionPanel).GetMethod("OnEnable", PrivateInstance).Invoke(view, null);
        view.OpenSectRepairs();
        view.GetComponentsInChildren<Button>().Single(button => Label(button) == "其他任务").onClick.Invoke();
        Rebuild(view, width, height);
        return view;
    }

    private static void Rebuild(Component view, float width, float height)
    {
        view.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
        RectTransform root = view.GetComponent<RectTransform>();
        root.sizeDelta = new Vector2(width, height);
        Canvas.ForceUpdateCanvases();
        LayoutRebuilder.ForceRebuildLayoutImmediate(root);
        Canvas.ForceUpdateCanvases();
        LayoutRebuilder.ForceRebuildLayoutImmediate(root);
        Canvas.ForceUpdateCanvases();
    }

    private static void AssertPanelGeometry(AlchemyPanel view, float width, float height)
    {
        RectTransform root = view.GetComponent<RectTransform>();
        RectTransform panel = view.transform.Find("AlchemyRoom").GetComponent<RectTransform>();
        Bounds bounds = RectBoundsIn(root, panel);
        Assert.That(bounds.min.x, Is.GreaterThanOrEqualTo(-width / 2f - 1f));
        Assert.That(bounds.max.x, Is.LessThanOrEqualTo(width / 2f + 1f));
        Assert.That(bounds.min.y, Is.GreaterThanOrEqualTo(-height / 2f - 1f));
        Assert.That(bounds.max.y, Is.LessThanOrEqualTo(height / 2f + 1f));
        ScrollRect scroll = RecipeScroll(view);
        Assert.IsTrue(scroll.viewport.gameObject.activeInHierarchy);
        Assert.That(scroll.viewport.rect.width, Is.GreaterThan(200f));
        Assert.That(scroll.viewport.rect.height, Is.GreaterThan(150f));
        Button close = panel.GetComponentsInChildren<Button>().Single(button => button.name == "CloseButton");
        Bounds closeBounds = RectBoundsIn(panel, close.GetComponent<RectTransform>());
        Bounds viewportBounds = RectBoundsIn(panel, scroll.viewport);
        Assert.IsTrue(close.gameObject.activeInHierarchy && close.interactable);
        Assert.That(close.GetComponent<RectTransform>().rect.height, Is.GreaterThanOrEqualTo(38f));
        Assert.That(closeBounds.min.y, Is.GreaterThanOrEqualTo(panel.rect.yMin - 1f));
        Assert.That(closeBounds.max.y, Is.LessThanOrEqualTo(viewportBounds.min.y + 1f),
            "关闭按钮保留在滚动区域下方，不能被长配方或选人列表推走");
    }

    private static void AssertButtonGeometry(ScrollRect scroll, Button button)
    {
        RectTransform rect = button.GetComponent<RectTransform>();
        Assert.That(rect.rect.height, Is.GreaterThanOrEqualTo(38f));
        Assert.That(rect.rect.width, Is.GreaterThan(200f));
        Bounds bounds = RectBoundsIn(scroll.content, rect);
        Assert.That(bounds.min.x, Is.GreaterThanOrEqualTo(scroll.content.rect.xMin - 1f));
        Assert.That(bounds.max.x, Is.LessThanOrEqualTo(scroll.content.rect.xMax + 1f));
    }

    private static void AssertReachable(ScrollRect scroll, Button button)
    {
        AssertButtonGeometry(scroll, button);
        Bounds target = RectBoundsIn(scroll.content, button.GetComponent<RectTransform>());
        float range = scroll.content.rect.height - scroll.viewport.rect.height;
        float offset = scroll.content.rect.yMax - target.center.y - scroll.viewport.rect.height / 2f;
        scroll.verticalNormalizedPosition = range <= 0f ? 1f : 1f - Mathf.Clamp01(offset / range);
        Canvas.ForceUpdateCanvases();
        Bounds visible = RectBoundsIn(scroll.viewport, button.GetComponent<RectTransform>());
        Assert.That(visible.min.y, Is.GreaterThanOrEqualTo(scroll.viewport.rect.yMin - 1f));
        Assert.That(visible.max.y, Is.LessThanOrEqualTo(scroll.viewport.rect.yMax + 1f));
    }

    private static Bounds RectBoundsIn(RectTransform relativeTo, RectTransform target)
    {
        // 只取实际控件矩形；滚动内容超出 Mask 的部分不能算进外层面板/视口边界。
        Vector3[] corners = new Vector3[4];
        target.GetWorldCorners(corners);
        Bounds bounds = new Bounds(relativeTo.InverseTransformPoint(corners[0]), Vector3.zero);
        for (int index = 1; index < corners.Length; index++) bounds.Encapsulate(relativeTo.InverseTransformPoint(corners[index]));
        return bounds;
    }

    private static ScrollRect RecipeScroll(AlchemyPanel view) => view.GetComponentsInChildren<ScrollRect>().Single();
    private static Button RecipeButton(AlchemyPanel view, string id) =>
        view.GetComponentsInChildren<Button>().Single(button => button.name == "Recipe_" + id);
    private static string Label(Button button) => button.GetComponentInChildren<TMP_Text>().text;
    private static string TextOf(Component view) => string.Join("\n", view.GetComponentsInChildren<TMP_Text>().Select(text => text.text));
    private static string ItemName(string id) => ItemDatabase.FindDefinition(id)?.itemName ?? id;

    private T Add<T>() where T : Component
    {
        GameObject root = new GameObject("ProductionRecipeUI_" + typeof(T).Name, typeof(RectTransform));
        created.Add(root);
        return root.AddComponent<T>();
    }

    private static void ClearStatics()
    {
        UIManager.Instance = null;
        PlayerManager.Instance = null;
        NPCManager.Instance = null;
        MissionManager.Instance = null;
        WarehouseManager.Instance = null;
        RewardManager.Instance = null;
        TimeManager.Instance = null;
        ItemDatabase.Instance = null;
        typeof(EventManager).GetProperty("Instance").SetValue(null, null);
        typeof(SaveManager).GetProperty("Instance").SetValue(null, null);
        typeof(DiscipleDecisionManager).GetProperty("Instance").SetValue(null, null);
        ExternalThreatRules.ResetForTests();
    }
}
