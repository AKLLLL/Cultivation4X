using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Cultivation4X.WorldMap;
using Newtonsoft.Json;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

public sealed class EventInventoryBatchTests
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    private const string NewRewardId = "event_batch_test_reward";
    private const string CallbackItemId = "event_batch_test_callback";
    private readonly List<Object> created = new List<Object>();
    private WarehouseManager warehouse;
    private EventManager events;
    private RewardManager rewards;
    private NPCRuntime actor;

    [SetUp]
    public void SetUp()
    {
        ClearStatics();
        WorldMapSession.Clear();
        PlayerManager.Instance = Add<PlayerManager>();
        PlayerManager.Instance.playerData = new PlayerData { reputation = 0 };
        NPCManager.Instance = Add<NPCManager>();
        NPCManager.Instance.RestoreCharacters(new[] { new CharacterState
        {
            characterId = "inventory_event_actor", displayName = "测试弟子", hasGeneratedProfile = true,
            realm = CultivationRealm.QiRefining, baseAttack = 10, basePhysique = 10
        } });
        actor = NPCManager.Instance.GetRuntime("inventory_event_actor");
        created.Add(actor.Data);
        WarehouseManager.Instance = warehouse = Add<WarehouseManager>();
        warehouse.warehouseData.items = new List<ItemStack>
            { new ItemStack { itemId = FacilityRules.BasicMaterialId, count = 5 } };
        ItemDatabase.Instance = Add<ItemDatabase>();
        Assert.NotNull(ItemDatabase.Instance.GetItem(FacilityRules.BasicMaterialId));
        Dictionary<string, ItemData> definitions = (Dictionary<string, ItemData>)typeof(ItemDatabase)
            .GetField("items", PrivateInstance).GetValue(ItemDatabase.Instance);
        // 现有配置恰好十种占槽物品；额外合法定义只用于满仓替换边界，不写生产配置。
        definitions.Add(NewRewardId, new ItemData { itemId = NewRewardId, itemName = "测试奖励" });
        definitions.Add(CallbackItemId, new ItemData { itemId = CallbackItemId, itemName = "回调物品" });
        RewardManager.Instance = rewards = Add<RewardManager>();
        events = Add<EventManager>();
        events.LoadDefinitions();
        Assert.IsNull(SaveManager.Instance, "自动测试不得写入用户磁盘存档");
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

    [TestCase(false)]
    [TestCase(true)]
    public void FullWarehouse_ContinuousResourcesRespectDeclarationOrderWithoutPartialWrites(bool addFirst)
    {
        FillWarehouse();
        EventEffect remove = Resource(EventEffectType.RemoveItem, FacilityRules.BasicMaterialId, 1);
        EventEffect add = Resource(EventEffectType.AddItem, NewRewardId, 1);
        OpenEvent(addFirst ? new[] { add, remove } : new[] { remove, add });
        int notifications = 0;
        warehouse.OnInventoryChanged += () => notifications++;
        string before = JsonConvert.SerializeObject(warehouse.warehouseData);

        Assert.AreEqual(!addFirst, events.ChooseOption("take"));

        Assert.AreEqual(addFirst ? 0 : 1, notifications);
        if (addFirst)
        {
            Assert.AreEqual(before, JsonConvert.SerializeObject(warehouse.warehouseData));
            Assert.AreEqual(1, events.GetInbox().Count);
            Assert.IsEmpty(events.GetHistory());
            Assert.NotNull(events.GetActiveEvent());
        }
        else
        {
            Assert.AreEqual(0, warehouse.GetItemCount(FacilityRules.BasicMaterialId));
            Assert.AreEqual(1, warehouse.GetItemCount(NewRewardId));
            Assert.AreEqual(FacilityRules.WarehouseSlots, warehouse.GetUsedSlotCount());
            Assert.AreEqual("take", events.GetHistory().Single().optionId);
            Assert.IsEmpty(events.GetInbox());
        }
        Assert.IsFalse(events.IsResolvingEffects);
    }

    [Test]
    public void RepeatedResourceId_CombinedShortageRejectsTheWholeEventBeforeAnyEffect()
    {
        OpenEvent(Resource(EventEffectType.RemoveItem, FacilityRules.BasicMaterialId, 2),
            new EventEffect { type = EventEffectType.AddReputation, amount = 3 },
            Resource(EventEffectType.RemoveItem, FacilityRules.BasicMaterialId, 4));
        int notifications = 0;
        warehouse.OnInventoryChanged += () => notifications++;

        Assert.IsFalse(events.ChooseOption("take"));

        Assert.AreEqual(5, warehouse.GetItemCount(FacilityRules.BasicMaterialId));
        Assert.AreEqual(0, PlayerManager.Instance.playerData.reputation);
        Assert.AreEqual(0, notifications);
        Assert.AreEqual(1, events.GetInbox().Count);
        Assert.IsEmpty(events.GetHistory());
    }

    [Test]
    public void InterleavedEffects_PreserveObservableOrderAndProtectSavingUntilSourceIsComplete()
    {
        int presentedNotifications = 0;
        events.OnEventPresented += _ => throw new InvalidOperationException("synthetic presenter");
        events.OnEventPresented += _ => presentedNotifications++;
        LogAssert.Expect(LogType.Warning, "事件界面显示失败，事件仍可处理: synthetic presenter");
        string entryId = OpenEvent(Resource(EventEffectType.RemoveItem, FacilityRules.BasicMaterialId, 1),
            new EventEffect { type = EventEffectType.AddReputation, amount = 3 },
            Resource(EventEffectType.AddItem, "herb_001", 1));
        SaveManager saves = Add<SaveManager>();
        typeof(SaveManager).GetProperty("Instance").SetValue(null, null);
        MethodInfo permission = typeof(SaveManager).GetMethod("IsSaveAllowed", PrivateInstance);
        Func<bool> saveAllowed = () => (bool)permission.Invoke(saves, new object[] { false });
        List<int> observedReputation = new List<int>();
        List<bool> protectedCallbacks = new List<bool>();
        warehouse.OnInventoryChanged += () =>
        {
            observedReputation.Add(PlayerManager.Instance.playerData.reputation);
            protectedCallbacks.Add(events.IsResolvingEffects && !saveAllowed() &&
                !events.ChooseOption("take") && !events.OpenInboxEntry(entryId) &&
                !events.PrepareForDayAdvance(1, out _));
        };
        events.OnEventResolved += _ => throw new InvalidOperationException("synthetic observer");
        bool resolvedAfterCompletion = false;
        events.OnEventResolved += record => resolvedAfterCompletion = !events.IsResolvingEffects && saveAllowed() &&
            events.GetActiveEvent() == null && events.GetInbox().Count == 0 &&
            events.GetHistory().Single() == record && warehouse.GetItemCount("herb_001") == 1;
        LogAssert.Expect(LogType.Warning, "事件界面刷新失败，处理结果已保留: synthetic observer");

        Assert.IsTrue(events.ChooseOption("take"));

        Assert.AreEqual(1, presentedNotifications, "一个显示订阅者异常不能阻止其他界面显示和后续处理");
        CollectionAssert.AreEqual(new[] { 0, 3 }, observedReputation,
            "中间人物效果必须在两个资源段之间执行，不得提前合并全部资源");
        Assert.That(protectedCallbacks, Is.All.True);
        Assert.IsTrue(resolvedAfterCompletion, "一个界面订阅者失败不能阻止后续订阅者看到完整终态");
        Assert.AreEqual(4, warehouse.GetItemCount(FacilityRules.BasicMaterialId));
        Assert.IsFalse(events.ChooseOption("take"));
        Assert.IsNull(SaveManager.Instance);
    }

    [Test]
    public void ExpiredDefaultOption_UsesTheSameProtectedResourceCommand()
    {
        OpenEvent(Resource(EventEffectType.AddItem, FacilityRules.BasicMaterialId, 1),
            new EventEffect { type = EventEffectType.AddReputation, amount = 2 });
        bool protectedCallback = false;
        warehouse.OnInventoryChanged += () => protectedCallback = events.IsResolvingEffects;

        Assert.IsTrue(events.PrepareForDayAdvance(1, out string reason), reason);

        Assert.IsTrue(protectedCallback);
        Assert.AreEqual(6, warehouse.GetItemCount(FacilityRules.BasicMaterialId));
        Assert.AreEqual(2, PlayerManager.Instance.playerData.reputation);
        Assert.AreEqual("take", events.GetHistory().Single().optionId);
        Assert.IsEmpty(events.GetInbox());
        Assert.IsFalse(events.IsResolvingEffects);
    }

    [Test]
    public void UnexpectedLaterSegmentFailure_RecordsInterruptedTerminalStateAndCannotReplay()
    {
        FillWarehouse();
        string entryId = OpenEvent(Resource(EventEffectType.RemoveItem, FacilityRules.BasicMaterialId, 1),
            new EventEffect { type = EventEffectType.AddReputation, amount = 7 },
            Resource(EventEffectType.AddItem, NewRewardId, 1));
        bool callbackUsedSlot = false;
        bool callbackRan = false;
        warehouse.OnInventoryChanged += () =>
        {
            if (callbackRan) return;
            callbackRan = true;
            callbackUsedSlot = warehouse.TryAddItem(CallbackItemId, 1);
        };

        Assert.IsTrue(events.ChooseOption("take"), "已执行部分效果后，true 表示事件已完成中断处理");

        Assert.IsTrue(callbackUsedSlot);
        Assert.AreEqual(0, warehouse.GetItemCount(FacilityRules.BasicMaterialId));
        Assert.AreEqual(1, warehouse.GetItemCount(CallbackItemId));
        Assert.AreEqual(0, warehouse.GetItemCount(NewRewardId));
        Assert.AreEqual(7, PlayerManager.Instance.playerData.reputation);
        EventHistoryRecord record = events.GetHistory().Single();
        Assert.AreEqual("cancelled", record.optionId);
        Assert.That(record.resultText, Does.Contain("中断").And.Contain("已发生的变化保留"));
        Assert.IsNull(events.GetActiveEvent());
        Assert.IsEmpty(events.GetInbox());
        Assert.IsFalse(events.IsResolvingEffects);
        Assert.IsFalse(events.OpenInboxEntry(entryId));
        Assert.IsFalse(events.ChooseOption("take"));
        List<EventHistoryRecord> restored = JsonConvert.DeserializeObject<List<EventHistoryRecord>>(
            JsonConvert.SerializeObject(events.GetHistory()));
        events.RestoreState(restored, null, events.RandomSeed, events.RandomRollCount);
        Assert.IsFalse(events.ChooseOption("take"));
        Assert.AreEqual(1, events.GetHistory().Count);
        Assert.AreEqual(7, PlayerManager.Instance.playerData.reputation);
    }

    [Test]
    public void RewardBatch_FailedLaterItemCannotPartiallyGrantEarlierReward()
    {
        FillWarehouse();
        Reward reward = new Reward { Items = new List<ItemReward>
        {
            new ItemReward { itemId = FacilityRules.BasicMaterialId, count = 2 },
            new ItemReward { itemId = NewRewardId, count = 1 }
        } };
        int notifications = 0;
        warehouse.OnInventoryChanged += () => notifications++;

        Assert.IsFalse(rewards.CanGiveReward(reward));
        Assert.IsFalse(rewards.TryGiveReward(actor, reward));

        Assert.AreEqual(1, warehouse.GetItemCount(FacilityRules.BasicMaterialId));
        Assert.AreEqual(0, warehouse.GetItemCount(NewRewardId));
        Assert.AreEqual(0, notifications);
        Assert.IsTrue(warehouse.RemoveItem("herb_001", 1));
        notifications = 0;
        Assert.IsTrue(rewards.CanGiveReward(reward));
        Assert.IsTrue(rewards.TryGiveReward(actor, reward));
        Assert.AreEqual(3, warehouse.GetItemCount(FacilityRules.BasicMaterialId));
        Assert.AreEqual(1, warehouse.GetItemCount(NewRewardId));
        Assert.AreEqual(1, notifications);
        Assert.IsNull(actor.CurrentMission, "奖励入口不替来源创建或终结任务");
    }

    [Test]
    public void EmptyRewardsAreValid_ButNullZeroAndNegativeEntriesAreRejected()
    {
        int notifications = 0;
        warehouse.OnInventoryChanged += () => notifications++;
        Reward empty = new Reward();
        Assert.IsTrue(rewards.CanGiveReward(empty));
        Assert.IsTrue(rewards.TryGiveReward(actor, empty));
        empty.Items = null;
        Assert.IsTrue(rewards.TryGiveReward(actor, empty));
        Reward zero = new Reward { Items = new List<ItemReward>
            { new ItemReward { itemId = "unused_zero_id", count = 0 } } };
        Assert.IsFalse(rewards.CanGiveReward(zero));
        Assert.IsFalse(rewards.TryGiveReward(actor, zero));
        Reward nullEntry = new Reward { Items = new List<ItemReward> { null } };
        Assert.IsFalse(rewards.CanGiveReward(nullEntry));
        Assert.IsFalse(rewards.TryGiveReward(actor, nullEntry));
        Reward invalid = new Reward { Items = new List<ItemReward>
            { new ItemReward { itemId = FacilityRules.BasicMaterialId, count = -1 } } };
        Assert.IsFalse(rewards.CanGiveReward(invalid));
        Assert.IsFalse(rewards.TryGiveReward(actor, invalid));
        Assert.AreEqual(5, warehouse.GetItemCount(FacilityRules.BasicMaterialId));
        Assert.AreEqual(0, notifications);
    }

    [TestCase("null")]
    [TestCase("zero")]
    [TestCase("negative")]
    [TestCase("undefined")]
    public void InvalidEventEffect_RejectsTheWholeChainBeforeValidEarlierResources(string invalidKind)
    {
        EventEffect invalid = invalidKind == "null" ? null : invalidKind == "undefined"
            ? new EventEffect { type = (EventEffectType)int.MaxValue }
            : Resource(EventEffectType.AddItem, "unknown_item", invalidKind == "zero" ? 0 : -1);
        OpenEvent(Resource(EventEffectType.RemoveItem, FacilityRules.BasicMaterialId, 1), invalid);

        Assert.IsFalse(events.ChooseOption("take"));

        Assert.AreEqual(5, warehouse.GetItemCount(FacilityRules.BasicMaterialId));
        Assert.IsEmpty(events.GetHistory());
        Assert.AreEqual(1, events.GetInbox().Count);
        Assert.IsFalse(events.IsResolvingEffects);
    }

    private string OpenEvent(params EventEffect[] effects)
    {
        EventDefinition definition = new EventDefinition
        {
            id = "inventory_batch_event", title = "库存批次事件", expiresAfterDays = 1, defaultOptionId = "take",
            participants = new List<EventParticipantRule> { new EventParticipantRule() },
            options = new List<EventOptionDefinition>
            {
                new EventOptionDefinition { id = "take", text = "执行", outcomes = new List<EventOutcomeDefinition>
                    { new EventOutcomeDefinition { text = "执行完成", effects = effects.ToList() } } },
                new EventOptionDefinition { id = "leave", text = "离开", outcomes = new List<EventOutcomeDefinition>
                    { new EventOutcomeDefinition { text = "离开" } } }
            }
        };
        Dictionary<string, EventDefinition> definitions = (Dictionary<string, EventDefinition>)typeof(EventManager)
            .GetField("definitions", PrivateInstance).GetValue(events);
        definitions.Clear();
        definitions.Add(definition.id, definition);
        Assert.IsTrue(events.TryEnqueueEventById(definition.id, actor));
        string entryId = events.GetInbox().Single().entryId;
        Assert.IsTrue(events.OpenInboxEntry(entryId));
        return entryId;
    }

    private void FillWarehouse()
    {
        List<ItemData> items = Resources.LoadAll<TextAsset>("Configs/Items")
            .Select(asset => JsonConvert.DeserializeObject<ItemData>(asset.text))
            .Where(item => item != null && !WarehouseManager.IsCapacityExemptItem(item.itemId))
            .OrderBy(item => item.itemId == FacilityRules.BasicMaterialId ? 0 : 1)
            .ThenBy(item => item.itemId).Take(FacilityRules.WarehouseSlots).ToList();
        Assert.AreEqual(FacilityRules.WarehouseSlots, items.Count);
        warehouse.warehouseData.items = items.Select(item => new ItemStack { itemId = item.itemId, count = 1 }).ToList();
    }

    private static EventEffect Resource(EventEffectType type, string id, int count) =>
        new EventEffect { type = type, value = id, amount = count };

    private T Add<T>() where T : Component
    {
        GameObject root = new GameObject("EventInventoryBatchTest_" + typeof(T).Name);
        root.SetActive(false);
        created.Add(root);
        return root.AddComponent<T>();
    }

    private static void ClearStatics()
    {
        PlayerManager.Instance = null;
        NPCManager.Instance = null;
        MissionManager.Instance = null;
        WarehouseManager.Instance = null;
        RewardManager.Instance = null;
        ItemDatabase.Instance = null;
        TimeManager.Instance = null;
        typeof(EventManager).GetProperty("Instance").SetValue(null, null);
        typeof(SaveManager).GetProperty("Instance").SetValue(null, null);
        ExternalThreatRules.ResetForTests();
    }
}
