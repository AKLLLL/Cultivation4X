using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Cultivation4X.WorldMap;
using Newtonsoft.Json;
using NUnit.Framework;
using UnityEngine;

public class ProductionRecipeTests
{
    private readonly List<Object> created = new List<Object>();
    private TimeManager time;
    private PlayerManager player;
    private NPCManager npcs;
    private WarehouseManager warehouse;
    private MissionManager missions;
    private NPCRuntime actor;

    [SetUp]
    public void SetUp()
    {
        ClearStatics();
        WorldMapSession.Clear();
        time = Add<TimeManager>(); TimeManager.Instance = time;
        player = Add<PlayerManager>(); PlayerManager.Instance = player;
        player.playerData.founding.selectedTechniqueId = "chiyang";
        warehouse = Add<WarehouseManager>(); WarehouseManager.Instance = warehouse;
        warehouse.warehouseData.items = new List<ItemStack>
        {
            new ItemStack { itemId = "herb_qingling", count = 20 },
            new ItemStack { itemId = "herb_002", count = 10 },
            new ItemStack { itemId = FacilityRules.SpiritStoneId, count = 200 },
            new ItemStack { itemId = FacilityRules.BasicMaterialId, count = 5 }
        };
        npcs = Add<NPCManager>(); NPCManager.Instance = npcs;
        npcs.RestoreCharacters(new[] { new CharacterState
        {
            characterId = "recipe_actor", displayName = "炼丹弟子", hasGeneratedProfile = true,
            realm = CultivationRealm.QiRefining, realmLayer = 1, health = HealthState.Healthy,
            spiritRoot = new SpiritRootData()
        } });
        actor = npcs.GetAllNPC().Single();
        created.Add(actor.Data);
        player.playerData.monthlyPlanTemplates.Add(new MonthlyPlanTemplate
        {
            id = "recipe_free", name = "自由安排", discipleIds = new List<string> { actor.CharacterId },
            days = Enumerable.Repeat(MonthlyActivityType.Free, 30).ToList()
        });
        missions = Add<MissionManager>(); MissionManager.Instance = missions;
        missions.LoadMissionsFromJson();
        RewardManager.Instance = Add<RewardManager>();
    }

    [TearDown]
    public void TearDown()
    {
        foreach (Object item in created) if (item != null) Object.DestroyImmediate(item);
        created.Clear();
        ClearStatics();
        WorldMapSession.Clear();
    }

    [TestCase("production_001", 2, 2, 0, 20, "healing_pill_001")]
    [TestCase("founding_route_alchemy", 2, 2, 0, 20, "healing_pill_001")]
    [TestCase("production_zhuji_001", 5, 4, 1, 40, "pill_001")]
    public void RealProductionUsesConfiguredCostDurationAndOneReward(string recipeId, int days,
        int qinglingCost, int secondaryCost, int stoneCost, string outputId)
    {
        bool route = recipeId == "founding_route_alchemy";
        if (route) player.playerData.founding.selectedTechniqueId = "qingmu";
        MissionData definition = missions.GetMissionData(recipeId);
        Assert.IsNotNull(definition);
        Assert.AreEqual(route, definition.isStoryAction);
        Assert.AreEqual(route ? FoundingActionKind.RouteAlchemy : FoundingActionKind.None, definition.foundingAction);
        Assert.AreEqual(days, definition.needDays);
        Assert.AreEqual(MissionType.Production, definition.missionType);
        Assert.IsTrue(definition.requiresFacility && definition.isFacilityAction);
        Assert.AreEqual(FacilityType.AlchemyRoom, definition.requiredFacility);
        CollectionAssert.AreEquivalent(secondaryCost == 0
            ? new[] { "herb_qingling:2", "LingShi_001:20" }
            : new[] { "herb_qingling:4", "herb_002:1", "LingShi_001:40" },
            definition.itemCosts.Select(item => item.itemId + ":" + item.count).ToArray());
        Assert.IsTrue(ProductionCatalog.GetVisibleRecipes(FacilityType.AlchemyRoom).Any(item => item.id == recipeId));
        ActionAvailability preview = ActionAvailabilityRules.QueryMission(definition, actor, ActionDecisionContext.ForPlayer());
        Assert.IsTrue(preview.CanExecute, preview.Reason);
        Assert.AreEqual(days, preview.Duration);
        ItemReward previewReward = ActionAvailabilityRules.GetActualItemRewards(definition).Single();
        Assert.AreEqual(outputId, previewReward.itemId);
        Assert.AreEqual(1, previewReward.count);

        Assert.IsTrue(missions.TryTriggerMission(recipeId, actor, out string reason), reason);
        Mission mission = actor.CurrentMission;
        Assert.AreEqual(days, mission.RemainingDays);
        Assert.AreEqual(20 - qinglingCost, warehouse.GetItemCount("herb_qingling"));
        Assert.AreEqual(10 - secondaryCost, warehouse.GetItemCount("herb_002"));
        Assert.AreEqual(200 - stoneCost, warehouse.GetItemCount(FacilityRules.SpiritStoneId));
        Assert.AreEqual(5, warehouse.GetItemCount(FacilityRules.BasicMaterialId), "炼丹不再消耗基础建筑材料");
        for (int day = 1; day < days; day++)
        {
            time.AdvanceOneDayForTesting();
            Assert.AreEqual(day, time.CurrentDay);
            Assert.AreEqual(MissionState.Active, mission.State);
            Assert.AreEqual(days - day, mission.RemainingDays);
            Assert.AreEqual(0, warehouse.GetItemCount(outputId));
        }
        time.AdvanceOneDayForTesting();
        Assert.AreEqual(days, time.CurrentDay);
        Assert.AreEqual(MissionState.Completed, mission.State);
        Assert.AreEqual(1, warehouse.GetItemCount(outputId));
        Assert.AreEqual(1, time.UnreadDaySettlement.itemChanges.Single(item => item.itemId == outputId).countChange);
        Assert.IsNull(actor.CurrentMission);
        time.AdvanceOneDayForTesting();
        Assert.AreEqual(1, warehouse.GetItemCount(outputId));
        Assert.IsFalse(missions.TryClaimReward(mission, out _));
        Assert.IsEmpty(missions.GetActiveMissions());
    }

    [Test]
    public void RouteReplacementOnlyHidesItsMatchingRecipeAndKeepsZhujiVisible()
    {
        player.playerData.founding.selectedTechniqueId = "qingmu";
        string[] qingmu = VisibleIds();
        CollectionAssert.Contains(qingmu, "founding_route_alchemy");
        CollectionAssert.Contains(qingmu, "production_zhuji_001");
        CollectionAssert.DoesNotContain(qingmu, "production_001");
        Assert.AreEqual("production_001", missions.GetMissionData("founding_route_alchemy").replacesRecipeId);
        Assert.IsFalse(missions.CanTriggerMission("production_001", actor, out _),
            "被路线替代的旧入口不能绕过目录再次提交");
        warehouse.warehouseData.items.Clear();
        CollectionAssert.AreEquivalent(qingmu, VisibleIds(), "缺料只禁止开工，不隐藏目录");
        Assert.IsFalse(missions.CanTriggerMission("founding_route_alchemy", actor, out _));
        player.playerData.founding.selectedTechniqueId = "chiyang";
        string[] otherRoute = VisibleIds();
        CollectionAssert.Contains(otherRoute, "production_001");
        CollectionAssert.Contains(otherRoute, "production_zhuji_001");
        CollectionAssert.DoesNotContain(otherRoute, "founding_route_alchemy");
        player.SetFacilityAvailableForStory(FacilityType.AlchemyRoom, false);
        Assert.IsEmpty(VisibleIds(), "目录沿用丹房开放门槛");
    }

    [TestCase("production_001", "herb_qingling", 1)]
    [TestCase("production_zhuji_001", "herb_002", 0)]
    public void MissingRecipeMaterialRejectsStartWithoutCostOrOccupation(string recipeId, string itemId, int amount)
    {
        warehouse.warehouseData.items.Single(item => item.itemId == itemId).count = amount;
        warehouse.NormalizeItems();
        string before = JsonConvert.SerializeObject(warehouse.warehouseData);
        Assert.IsFalse(missions.TryTriggerMission(recipeId, actor, out string reason));
        Assert.IsNotEmpty(reason);
        Assert.AreEqual(before, JsonConvert.SerializeObject(warehouse.warehouseData));
        Assert.IsNull(actor.CurrentMission);
        Assert.AreEqual(NPCState.Idle, actor.State);
        Assert.IsEmpty(missions.GetActiveMissions());
        Assert.IsEmpty(time.CaptureWorldTime().pendingItemChanges);
    }

    [Test]
    public void FullWarehouseWaitsForClaimAndDoesNotBlockOtherRecipeOrRepeatReward()
    {
        Assert.IsTrue(missions.TryTriggerMission("production_001", actor, out string reason), reason);
        Mission first = actor.CurrentMission;
        string freedItemId = FillWarehouseWithout("healing_pill_001");
        time.AdvanceDaysForTesting(2);
        Assert.AreEqual(MissionState.AwaitingReward, first.State);
        Assert.AreEqual(0, warehouse.GetItemCount("healing_pill_001"));
        Assert.IsNull(actor.CurrentMission);
        Assert.IsNull(ActionAvailabilityRules.GetFacilityOccupant(FacilityType.AlchemyRoom));
        Assert.IsFalse(missions.TryClaimReward(first, out _));
        Assert.IsTrue(missions.TryTriggerMission("production_zhuji_001", actor, out reason), reason);
        Mission second = actor.CurrentMission;
        Assert.AreNotSame(first, second);
        Assert.IsTrue(warehouse.RemoveItem(freedItemId, warehouse.GetItemCount(freedItemId)));
        Assert.IsTrue(missions.TryClaimReward(first, out reason), reason);
        Assert.AreEqual(MissionState.Completed, first.State);
        Assert.AreEqual(1, warehouse.GetItemCount("healing_pill_001"));
        Assert.AreSame(second, actor.CurrentMission, "补领旧奖励不能清除弟子的新生产任务");
        Assert.IsFalse(missions.TryClaimReward(first, out _));
        time.AdvanceOneDayForTesting();
        Assert.AreEqual(1, warehouse.GetItemCount("healing_pill_001"));
        Assert.AreEqual(4, second.RemainingDays);
    }

    [Test]
    public void FiveDayRecipeContinuesFromJsonWithoutRestartOrRepeatedCompletion()
    {
        Assert.IsTrue(missions.TryTriggerMission("production_zhuji_001", actor, out string reason), reason);
        time.AdvanceOneDayForTesting();
        Assert.AreEqual(4, actor.CurrentMission.RemainingDays);
        Assert.IsNull(SaveManager.Instance);
        SaveManager capture = Add<SaveManager>();
        typeof(SaveManager).GetProperty("Instance").SetValue(null, null);
        GameState state = JsonConvert.DeserializeObject<GameState>(JsonConvert.SerializeObject(capture.CaptureState()));
        time.RestoreDay(state.currentDay);
        player.playerData = state.sect;
        warehouse.warehouseData = state.warehouse;
        npcs.RestoreCharacters(state.characters);
        actor = npcs.GetAllNPC().Single();
        created.Add(actor.Data);
        missions.RestoreMissions(state.activeMissions);
        time.RestoreWorldTime(state.worldTime);
        time.RestoreUnreadSettlement(state.unreadDaySettlement);
        Assert.IsTrue(time.IsPaused);
        Assert.AreEqual(4, actor.CurrentMission.RemainingDays);
        Assert.AreEqual(16, warehouse.GetItemCount("herb_qingling"));
        Assert.AreEqual(9, warehouse.GetItemCount("herb_002"));
        Assert.AreEqual(160, warehouse.GetItemCount(FacilityRules.SpiritStoneId));
        time.AdvanceDaysForTesting(3);
        Assert.AreEqual(4, time.CurrentDay);
        Assert.AreEqual(1, actor.CurrentMission.RemainingDays);
        Assert.AreEqual(0, warehouse.GetItemCount("pill_001"));
        time.AdvanceOneDayForTesting();
        Assert.AreEqual(5, time.CurrentDay);
        Assert.AreEqual(1, warehouse.GetItemCount("pill_001"));
        Assert.IsEmpty(missions.GetActiveMissions());
        time.AdvanceOneDayForTesting();
        Assert.AreEqual(1, warehouse.GetItemCount("pill_001"));
        Assert.IsEmpty(time.UnreadDaySettlement.itemChanges);
        Assert.IsNull(SaveManager.Instance);
    }

    private string[] VisibleIds() => ProductionCatalog.GetVisibleRecipes(FacilityType.AlchemyRoom)
        .Select(item => item.id).ToArray();

    private string FillWarehouseWithout(string outputId)
    {
        ItemDatabase database = Add<ItemDatabase>();
        ItemDatabase.Instance = database;
        Assert.IsNotNull(database.GetItem(FacilityRules.BasicMaterialId));
        var definitions = (Dictionary<string, ItemData>)typeof(ItemDatabase)
            .GetField("items", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(database);
        // 正式定义排除产物后仅余9种占槽物品；测试显式增加一个定义，不改游戏配置。
        definitions.Add("recipe_capacity_test", new ItemData { itemId = "recipe_capacity_test" });
        string firstAdded = null;
        foreach (string id in definitions.Keys.OrderBy(id => id))
        {
            if (warehouse.GetFreeSlotCount() == 0) break;
            if (id == outputId || WarehouseManager.IsCapacityExemptItem(id) || warehouse.GetItemCount(id) > 0) continue;
            Assert.IsTrue(warehouse.TryAddItem(id, 1));
            if (firstAdded == null) firstAdded = id;
        }
        Assert.AreEqual(0, warehouse.GetFreeSlotCount());
        Assert.IsNotNull(firstAdded);
        return firstAdded;
    }

    private T Add<T>() where T : Component
    {
        GameObject root = new GameObject(typeof(T).Name);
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
        ExternalThreatRules.ResetForTests();
    }
}
