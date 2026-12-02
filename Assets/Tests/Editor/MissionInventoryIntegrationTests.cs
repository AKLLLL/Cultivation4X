using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using NUnit.Framework;
using UnityEngine;

public class MissionInventoryIntegrationTests
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly List<Object> created = new List<Object>();
    private MissionManager missions;
    private WarehouseManager warehouse;
    private PlayerManager player;
    private NPCRuntime actor;

    [SetUp]
    public void SetUp()
    {
        ClearSingletons();
        player = Add<PlayerManager>(); PlayerManager.Instance = player;
        player.playerData.founding = new FoundingState
        {
            initialized = true, sectCreated = true, stage = FoundingStage.Cave,
            village = new VillageState { relation = 50, totalLabor = 50 }
        };
        warehouse = Add<WarehouseManager>(); WarehouseManager.Instance = warehouse;
        warehouse.warehouseData.items.Clear();
        ItemDatabase database = Add<ItemDatabase>(); ItemDatabase.Instance = database;
        Dictionary<string, ItemData> definitions = Enumerable.Range(0, warehouse.GetCapacity())
            .ToDictionary(index => "slot_" + index, index => new ItemData { itemId = "slot_" + index });
        foreach (string id in new[] { "a", "b", FacilityRules.BasicMaterialId })
            definitions[id] = new ItemData { itemId = id };
        typeof(ItemDatabase).GetField("items", PrivateInstance).SetValue(database, definitions);
        typeof(ItemDatabase).GetField("isLoaded", PrivateInstance).SetValue(database, true);
        NPCManager.Instance = Add<NPCManager>();
        missions = Add<MissionManager>(); MissionManager.Instance = missions;
        RewardManager.Instance = Add<RewardManager>();
        NPCData data = ScriptableObject.CreateInstance<NPCData>(); created.Add(data);
        data.npcID = data.npcName = "inventory_actor";
        actor = new NPCRuntime(data);
        ((Dictionary<string, NPCRuntime>)typeof(NPCManager).GetField("npcById", PrivateInstance)
            .GetValue(NPCManager.Instance))[actor.CharacterId] = actor;
        ((List<NPCRuntime>)typeof(NPCManager).GetField("runtimes", PrivateInstance)
            .GetValue(NPCManager.Instance)).Add(actor);
    }

    [TearDown]
    public void TearDown()
    {
        foreach (Object item in created) if (item != null) Object.DestroyImmediate(item);
        created.Clear();
        ClearSingletons();
    }

    [TestCase(false)]
    [TestCase(true)]
    public void NodeResourceSegment_UsesDeclaredOrderAndOneAtomicCommit(bool addFirst)
    {
        FillWarehouse();
        MissionEffectData remove = ItemEffect("RemoveItem", "slot_0", 1);
        MissionEffectData add = ItemEffect("AddItem", "a", 2);
        Mission mission = StartNode(addFirst ? new[] { add, remove } : new[] { remove, add });
        int notifications = 0;
        warehouse.OnInventoryChanged += () => notifications++;
        string before = JsonConvert.SerializeObject(warehouse.warehouseData);
        mission.SelectOption(0);
        if (addFirst)
        {
            Assert.AreEqual(before, JsonConvert.SerializeObject(warehouse.warehouseData));
            Assert.AreEqual(MissionState.WaitingNode, mission.State);
            Assert.AreEqual(0, notifications);
            StringAssert.Contains("容量", mission.NodeFailureReason);
        }
        else
        {
            Assert.AreEqual(0, warehouse.GetItemCount("slot_0"));
            Assert.AreEqual(2, warehouse.GetItemCount("a"));
            Assert.AreEqual(MissionState.Active, mission.State);
            Assert.AreEqual(1, notifications);
        }
        Assert.IsFalse(missions.IsResolvingOutcome);
    }

    [Test]
    public void RealExplorationHelpOption_ZeroDelayContinuesWithUnchangedRemainingDays()
    {
        TextAsset config = Resources.Load<TextAsset>("Configs/Missions/exploration/exploration_001");
        Assert.IsNotNull(config);
        MissionData data = JsonConvert.DeserializeObject<MissionData>(config.text);
        Mission mission = StartMission(data);
        for (int day = 0; day < data.nodes[0].triggerValue; day++) mission.PassOneDay();
        Assert.AreEqual(MissionState.WaitingNode, mission.State);
        int optionIndex = mission.CurrentNode.options.FindIndex(option => option.text == "帮助他");
        Assert.GreaterOrEqual(optionIndex, 0);
        Assert.IsTrue(mission.CurrentNode.options[optionIndex].effects.Any(effect => effect.type == "Delay" && effect.value == 0));
        int days = mission.RemainingDays;
        mission.SelectOption(optionIndex);
        Assert.AreEqual(MissionState.Active, mission.State);
        Assert.AreEqual(days, mission.RemainingDays);
        Assert.AreEqual(1, mission.CurrentNodeIndex);
        Assert.IsNull(mission.NodeFailureReason);
    }

    [TestCase(-1, MissionState.Active)]
    [TestCase(-3, MissionState.Completed)]
    public void NegativeDelay_PreflightAndExecutionUseTheSameSignedChange(int change, MissionState expectedState)
    {
        Mission mission = StartNode(new MissionEffectData { type = "Delay", value = change });
        int days = mission.RemainingDays;
        bool preview = (bool)typeof(Mission).GetMethod("PreflightEffects", PrivateInstance)
            .Invoke(mission, new object[] { mission.CurrentNode.options[0] });
        Assert.IsTrue(preview, mission.NodeFailureReason);
        Assert.AreEqual(days, mission.RemainingDays, "预检不修改工期");
        Assert.AreEqual(MissionState.WaitingNode, mission.State);
        mission.SelectOption(0);
        Assert.AreEqual(days + change, mission.RemainingDays);
        Assert.AreEqual(expectedState, mission.State);
        Assert.AreEqual(1, mission.CurrentNodeIndex);
        Assert.IsNull(mission.NodeFailureReason);
        Assert.IsFalse(missions.IsResolvingOutcome);
    }

    [Test]
    public void NodeWholeChainPreflight_RejectsLaterShortageBeforeEarlierResourceOrDelay()
    {
        Stock("a", 2);
        Mission mission = StartNode(ItemEffect("RemoveItem", "a", 1),
            new MissionEffectData { type = "Delay", value = 3 }, ItemEffect("RemoveItem", "b", 1));
        int days = mission.RemainingDays;
        mission.SelectOption(0);
        Assert.AreEqual(MissionState.WaitingNode, mission.State);
        Assert.AreEqual(2, warehouse.GetItemCount("a"));
        Assert.AreEqual(days, mission.RemainingDays);
        StringAssert.Contains("材料不足", mission.NodeFailureReason);
    }

    [Test]
    public void NodeCommitNotification_CannotReenterOptionAndKeepsSaveProtectionUntilAdvance()
    {
        Stock("a", 2);
        Mission mission = StartNode(ItemEffect("RemoveItem", "a", 1), new MissionEffectData { type = "None" });
        bool protectedWindow = false;
        bool outcomeReentryRejected = false;
        int notifications = 0;
        warehouse.OnInventoryChanged += () =>
        {
            notifications++;
            protectedWindow = missions.IsResolvingOutcome && mission.State == MissionState.WaitingNode;
            mission.SelectOption(0);
            missions.EvaluateMission(mission);
            outcomeReentryRejected = mission.State == MissionState.WaitingNode;
        };
        mission.SelectOption(0);
        Assert.IsTrue(protectedWindow);
        Assert.IsTrue(outcomeReentryRejected);
        Assert.AreEqual(1, notifications);
        Assert.AreEqual(1, warehouse.GetItemCount("a"));
        Assert.AreEqual(1, mission.CurrentNodeIndex);
        Assert.AreEqual(MissionState.Active, mission.State);
        Assert.IsFalse(missions.IsResolvingOutcome);
    }

    [Test]
    public void NodeUnexpectedLaterFailure_KeepsExecutedEffectsAndTerminatesWithoutReplay()
    {
        Stock("a", 1); Stock("b", 1);
        Mission mission = StartNode(ItemEffect("RemoveItem", "a", 1),
            new MissionEffectData { type = "Delay", value = 2 }, ItemEffect("RemoveItem", "b", 1));
        int days = mission.RemainingDays;
        bool changedOtherStock = false;
        bool firstSegmentObserved = false;
        warehouse.OnInventoryChanged += () =>
        {
            if (changedOtherStock) return;
            changedOtherStock = true;
            firstSegmentObserved = warehouse.GetItemCount("a") == 0 && warehouse.GetItemCount("b") == 1 &&
                mission.RemainingDays == days && missions.IsResolvingOutcome;
            warehouse.RemoveItem("b", 1);
        };
        mission.SelectOption(0);
        Assert.IsTrue(firstSegmentObserved, "资源段之后才执行 Delay，不可将整条链先合并入库");
        Assert.AreEqual(MissionState.Failed, mission.State);
        Assert.AreEqual(days + 2, mission.RemainingDays);
        Assert.AreEqual(0, warehouse.GetItemCount("a"));
        Assert.AreEqual(0, warehouse.GetItemCount("b"));
        Assert.IsFalse(missions.GetActiveMissions().Contains(mission));
        Assert.IsNull(actor.CurrentMission);
        StringAssert.Contains("材料不足", mission.NodeFailureReason);
        string after = JsonConvert.SerializeObject(mission.ToSaveData());
        mission.SelectOption(0);
        Assert.AreEqual(after, JsonConvert.SerializeObject(mission.ToSaveData()));
        Assert.IsFalse(missions.IsResolvingOutcome);
    }

    [Test]
    public void RewardBatchFailure_AwardsNothingAndLaterClaimCompletesExactlyOnce()
    {
        Stock("a", 5); Stock("b", int.MaxValue);
        Mission mission = StartMission(NewData("reward", RewardItem("a", 2), RewardItem("b", 1)));
        missions.EvaluateMission(mission);
        Assert.AreEqual(MissionState.AwaitingReward, mission.State);
        Assert.AreEqual(5, warehouse.GetItemCount("a"));
        Assert.AreEqual(int.MaxValue, warehouse.GetItemCount("b"));
        Assert.IsFalse(missions.TryClaimReward(mission, out _));
        Assert.AreEqual(5, warehouse.GetItemCount("a"));
        Assert.IsTrue(warehouse.RemoveItem("b", 1));
        Mission detached = new Mission(mission.Data, mission.ToSaveData(), actor);
        Assert.IsFalse(missions.TryClaimReward(detached, out _), "已失效或未登记的任务引用不能领取奖励");
        Assert.AreEqual(5, warehouse.GetItemCount("a"));
        Mission newWork = StartMission(NewData("new_work"));
        bool protectedWindow = false;
        bool recursiveClaimRejected = false;
        int notifications = 0;
        warehouse.OnInventoryChanged += () =>
        {
            notifications++;
            protectedWindow = missions.IsResolvingOutcome && mission.State == MissionState.AwaitingReward;
            recursiveClaimRejected = !missions.TryClaimReward(mission, out _);
        };
        Assert.IsTrue(missions.TryClaimReward(mission, out string reason), reason);
        Assert.IsTrue(protectedWindow);
        Assert.IsTrue(recursiveClaimRejected);
        Assert.AreEqual(1, notifications);
        Assert.AreEqual(MissionState.Completed, mission.State);
        Assert.AreSame(newWork, actor.CurrentMission, "领取旧奖励不能释放或打断新任务");
        Assert.AreEqual(MissionState.Active, newWork.State);
        Assert.AreEqual(7, warehouse.GetItemCount("a"));
        Assert.AreEqual(int.MaxValue, warehouse.GetItemCount("b"));
        Assert.IsFalse(missions.TryClaimReward(mission, out _));
        Assert.AreEqual(7, warehouse.GetItemCount("a"));
        Assert.IsFalse(missions.IsResolvingOutcome);
    }

    [TestCase("null")]
    [TestCase("zero")]
    [TestCase("negative")]
    [TestCase("unknown")]
    public void InvalidRewardEntry_DoesNotDisappearOrAwardOtherEntries(string invalid)
    {
        ItemReward item = invalid == "null" ? null : RewardItem(invalid == "unknown" ? "undefined" : "b",
            invalid == "zero" ? 0 : invalid == "negative" ? -1 : 1);
        Mission mission = StartMission(NewData("invalid_reward", RewardItem("a", 1), item));
        missions.EvaluateMission(mission);
        Assert.AreEqual(MissionState.AwaitingReward, mission.State);
        Assert.AreEqual(0, warehouse.GetItemCount("a"));
        Assert.IsFalse(missions.TryClaimReward(mission, out _));
    }

    [Test]
    public void EmptyReward_CompletesWithoutInventoryNotification()
    {
        Mission mission = StartMission(NewData("no_reward"));
        int notifications = 0;
        warehouse.OnInventoryChanged += () => notifications++;
        missions.EvaluateMission(mission);
        Assert.AreEqual(MissionState.Completed, mission.State);
        Assert.AreEqual(0, notifications);
        Assert.IsFalse(missions.IsResolvingOutcome);
    }

    [Test]
    public void CostBatchRejectsWholeSubmissionAndStillDisplaysFullRequiredAmount()
    {
        Stock("a", 5); Stock("b", 1);
        Mission old = StartMission(NewData("disciple_ai_existing"));
        MissionData replacement = NewData("replacement");
        replacement.itemCosts = new List<ItemReward> { RewardItem("a", 3), RewardItem("b", 1), RewardItem("a", 3) };
        Templates[replacement.id] = replacement;
        string before = JsonConvert.SerializeObject(warehouse.warehouseData);
        ActionAvailability query = ActionAvailabilityRules.QueryMission(replacement, actor, ActionDecisionContext.ForPlayer());
        Assert.IsFalse(query.CanExecute);
        Assert.AreEqual(6L, query.Costs["a"]);
        Assert.AreEqual(1L, query.Costs["b"]);
        Assert.IsFalse(missions.TryTriggerMission(replacement.id, actor, out _));
        Assert.AreEqual(before, JsonConvert.SerializeObject(warehouse.warehouseData));
        Assert.AreSame(old, actor.CurrentMission);
        Assert.AreEqual(MissionState.Active, old.State);
    }

    [Test]
    public void LaborRewardBatch_RecordsDeliveryOnlyAfterCompleteCommitAndDoesNotReleaseOtherLabor()
    {
        FillWarehouse();
        MissionData data = NewData("labor_reward", RewardItem(FacilityRules.BasicMaterialId, 3), RewardItem("a", 1));
        data.needDays = 1; data.foundingAction = FoundingActionKind.LaborGather; data.laborCost = 10;
        Assert.IsTrue(player.TryReserveLabor(10, out _));
        Mission mission = new Mission(data); mission.StartLaborMission(); missions.AddActiveMission(mission);
        missions.ProcessDay(7);
        Assert.AreEqual(MissionState.AwaitingReward, mission.State);
        Assert.AreEqual(0, player.playerData.founding.village.reservedLabor);
        Assert.AreEqual(-1, player.playerData.founding.firstLaborDeliveryDay);
        Assert.AreEqual(0, warehouse.GetItemCount(FacilityRules.BasicMaterialId));
        Assert.IsTrue(warehouse.RemoveItem("slot_0", 1));
        Assert.IsFalse(missions.TryClaimReward(mission, out _), "只有一个空位仍不能发出前半奖励");
        Assert.AreEqual(0, warehouse.GetItemCount(FacilityRules.BasicMaterialId));
        Assert.AreEqual(-1, player.playerData.founding.firstLaborDeliveryDay);
        Assert.IsTrue(warehouse.RemoveItem("slot_1", 1));
        MissionData otherData = NewData("other_labor");
        otherData.foundingAction = FoundingActionKind.LaborBuild; otherData.laborCost = 20;
        Assert.IsTrue(player.TryReserveLabor(20, out _));
        Mission other = new Mission(otherData); other.StartLaborMission(); missions.AddActiveMission(other);
        Assert.IsTrue(missions.TryClaimReward(mission, out string reason), reason);
        Assert.AreEqual(3, warehouse.GetItemCount(FacilityRules.BasicMaterialId));
        Assert.AreEqual(1, warehouse.GetItemCount("a"));
        Assert.AreEqual(1, player.playerData.founding.firstLaborDeliveryDay, "补领使用当前行动日，而非此前完工日");
        Assert.AreEqual(20, player.playerData.founding.village.reservedLabor);
        Assert.AreEqual(MissionState.Active, other.State);
        Assert.IsFalse(missions.TryClaimReward(mission, out _));
        Assert.AreEqual(20, player.playerData.founding.village.reservedLabor);
    }

    private Mission StartNode(params MissionEffectData[] effects)
    {
        MissionData data = NewData("node");
        data.nodes.Add(new MissionNodeData { triggerType = "Day", triggerValue = 1,
            options = new List<MissionOptionData> { new MissionOptionData { requirementType = "None", effects = effects.ToList() } } });
        Mission mission = StartMission(data);
        mission.PassOneDay();
        Assert.AreEqual(MissionState.WaitingNode, mission.State);
        return mission;
    }

    private Mission StartMission(MissionData data)
    {
        Mission mission = new Mission(data); mission.StartMission(actor); missions.AddActiveMission(mission);
        return mission;
    }

    private static MissionData NewData(string id, params ItemReward[] rewards) => new MissionData
    {
        id = id, name = id, needDays = 3, nodes = new List<MissionNodeData>(), itemRewards = rewards.ToList()
    };
    private static ItemReward RewardItem(string id, int count) => new ItemReward { itemId = id, count = count };
    private static MissionEffectData ItemEffect(string type, string id, int count) =>
        new MissionEffectData { type = type, itemId = id, count = count };
    private void Stock(string id, int count) => warehouse.warehouseData.items.Add(new ItemStack { itemId = id, count = count });
    private void FillWarehouse()
    {
        for (int index = 0; index < warehouse.GetCapacity(); index++) Stock("slot_" + index, 1);
    }
    private Dictionary<string, MissionData> Templates => (Dictionary<string, MissionData>)
        typeof(MissionManager).GetField("missionTemplates", PrivateInstance).GetValue(missions);
    private T Add<T>() where T : Component
    {
        GameObject obj = new GameObject("MissionInventoryTest_" + typeof(T).Name); created.Add(obj);
        return obj.AddComponent<T>();
    }
    private static void ClearSingletons()
    {
        PlayerManager.Instance = null; NPCManager.Instance = null; MissionManager.Instance = null;
        WarehouseManager.Instance = null; RewardManager.Instance = null; TimeManager.Instance = null;
        ItemDatabase.Instance = null; RandomEventManager.Instance = null;
        typeof(EventManager).GetProperty("Instance").SetValue(null, null);
        typeof(SaveManager).GetProperty("Instance").SetValue(null, null);
        ExternalThreatRules.ResetForTests();
    }
}
