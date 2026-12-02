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

public class PendingInventorySaveTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly List<Object> created = new List<Object>();
    private TimeManager time;
    private WarehouseManager warehouse;
    private PlayerManager player;
    private NPCManager npcs;
    private MissionManager missions;
    private SaveManager capture;

    [SetUp]
    public void SetUp()
    {
        ClearStatics();
        WorldMapSession.Clear();
        time = Add<TimeManager>();
        TimeManager.Instance = time;
        warehouse = Add<WarehouseManager>();
        WarehouseManager.Instance = warehouse;
        player = Add<PlayerManager>();
        PlayerManager.Instance = player;
        npcs = Add<NPCManager>();
        NPCManager.Instance = npcs;
        missions = Add<MissionManager>();
        MissionManager.Instance = missions;
        RewardManager.Instance = Add<RewardManager>();
        capture = Add<SaveManager>();
        // 只使用CaptureState和JSON；所有玩法入口均看不到存档单例，不能触及用户存档。
        typeof(SaveManager).GetProperty("Instance").SetValue(null, null);
    }

    [TearDown]
    public void TearDown()
    {
        foreach (Object item in created) if (item != null) Object.DestroyImmediate(item);
        created.Clear();
        ClearStatics();
        WorldMapSession.Clear();
    }

    [TestCase(-3)]
    [TestCase(2)]
    public void SignedPendingDeltaSurvivesJsonAndIsCountedOnceInDayAndMonth(int change)
    {
        time.RestoreDay(28);
        time.RestoreWorldTime(new WorldTimeSaveData { dayProgress = 0.625f, selectedSpeed = 4f });
        Assert.IsTrue(warehouse.TryApplyBatch(new[]
            { new InventoryOperation(FacilityRules.BasicMaterialId, change) }).Success);
        GameState saved = RoundTrip();
        Assert.AreEqual(change, saved.worldTime.pendingItemChanges.Single().countChange);
        Assert.AreEqual(0.625f, saved.worldTime.dayProgress);
        Restore(saved);
        Assert.IsTrue(time.IsPaused);
        Assert.AreEqual(4f, time.SelectedSpeed);

        time.AdvanceOneDayForTesting();
        Assert.AreEqual(29, time.CurrentDay);
        Assert.AreEqual(change, time.UnreadDaySettlement.itemChanges.Single().countChange);
        Assert.AreEqual(change, player.playerData.growthFeedback.currentItemChanges.Single().countChange);
        GameState settled = RoundTrip();
        Assert.IsEmpty(settled.worldTime.pendingItemChanges);
        Restore(settled);
        time.AdvanceOneDayForTesting();
        Assert.AreEqual(30, time.CurrentDay);
        Assert.IsEmpty(time.UnreadDaySettlement.itemChanges);
        Assert.AreEqual(change, player.playerData.growthFeedback.reports.Single().itemChanges.Single().countChange);
        Assert.IsEmpty(time.CaptureWorldTime().pendingItemChanges);
        time.AcknowledgeMonthEnd();
        time.AdvanceOneDayForTesting();
        Assert.AreEqual(31, time.CurrentDay);
        Assert.IsEmpty(time.UnreadDaySettlement.itemChanges);
        Assert.IsEmpty(player.playerData.growthFeedback.currentItemChanges);
        Assert.AreEqual(1, player.playerData.growthFeedback.reports.Count);
    }

    [Test]
    public void MissionStartCostAndCompletionRewardRemainCorrectAcrossFullJsonRestore()
    {
        NPCRuntime actor = CreateActor();
        MissionData definition = RegisterMission("pending_production", 4);
        definition.itemCosts.Add(new ItemReward { itemId = FacilityRules.BasicMaterialId, count = 2 });
        Assert.IsTrue(missions.TryTriggerMission(definition.id, actor, out string reason), reason);
        Assert.AreEqual(3, warehouse.GetItemCount(FacilityRules.BasicMaterialId));
        GameState started = RoundTrip();
        Assert.AreEqual(-2, started.worldTime.pendingItemChanges.Single().countChange);
        Assert.AreEqual(MissionState.Active, started.activeMissions.Single().state);
        Restore(started);

        time.AdvanceOneDayForTesting();
        Assert.AreEqual(1, time.CurrentDay);
        Assert.IsEmpty(missions.GetActiveMissions());
        Assert.AreEqual(7, warehouse.GetItemCount(FacilityRules.BasicMaterialId));
        Assert.AreEqual(2, time.UnreadDaySettlement.itemChanges.Single().countChange,
            "同日报保留日内开工-2与日结交付+4，不能读档后漏掉成本");
        Assert.IsEmpty(time.CaptureWorldTime().pendingItemChanges);
        Restore(RoundTrip());
        time.AdvanceOneDayForTesting();
        Assert.AreEqual(7, warehouse.GetItemCount(FacilityRules.BasicMaterialId));
        Assert.IsEmpty(time.UnreadDaySettlement.itemChanges);
    }

    [Test]
    public void AwaitingRewardClaimPersistsItsDeltaAndDoesNotReplayAfterRestore()
    {
        NPCRuntime actor = CreateActor();
        MissionData definition = RegisterMission("pending_claim", 4);
        Mission mission = new Mission(definition, new MissionSaveData
            { state = MissionState.AwaitingReward, remainingDays = 0 }, actor);
        missions.AddActiveMission(mission);
        Assert.IsTrue(missions.TryClaimReward(mission, out string reason), reason);
        Assert.AreEqual(9, warehouse.GetItemCount(FacilityRules.BasicMaterialId));
        GameState claimed = RoundTrip();
        Assert.IsEmpty(claimed.activeMissions);
        Assert.AreEqual(4, claimed.worldTime.pendingItemChanges.Single().countChange);
        Restore(claimed);
        time.AdvanceOneDayForTesting();
        Assert.AreEqual(4, time.UnreadDaySettlement.itemChanges.Single().countChange);
        Restore(RoundTrip());
        time.AdvanceOneDayForTesting();
        Assert.IsEmpty(time.UnreadDaySettlement.itemChanges);
        Assert.AreEqual(9, warehouse.GetItemCount(FacilityRules.BasicMaterialId));
    }

    [Test]
    public void CaptureAndRestoreOwnTheirPendingDeltaCopiesAndResetClearsThem()
    {
        Assert.IsTrue(warehouse.RemoveItem(FacilityRules.BasicMaterialId, 2));
        WorldTimeSaveData saved = time.CaptureWorldTime();
        saved.pendingItemChanges[0].countChange = 99;
        Assert.AreEqual(-2, time.CaptureWorldTime().pendingItemChanges.Single().countChange);
        saved = time.CaptureWorldTime();
        time.RestoreWorldTime(saved);
        saved.pendingItemChanges[0].itemId = "changed_after_restore";
        saved.pendingItemChanges.Clear();
        Assert.AreEqual(FacilityRules.BasicMaterialId, time.CaptureWorldTime().pendingItemChanges.Single().itemId);
        Assert.IsTrue(warehouse.TryAddItem(FacilityRules.BasicMaterialId, 2));
        Assert.IsEmpty(time.CaptureWorldTime().pendingItemChanges, "日内增减抵消后不保存零条目");
        Assert.IsTrue(warehouse.RemoveItem(FacilityRules.BasicMaterialId, 1));
        time.ResetForNewGame();
        Assert.IsEmpty(time.CaptureWorldTime().pendingItemChanges);
    }

    [TestCase("null-list")]
    [TestCase("null-entry")]
    [TestCase("empty-id")]
    [TestCase("unknown-id")]
    [TestCase("duplicate")]
    [TestCase("zero")]
    [TestCase("negative-overflow")]
    [TestCase("impossible-start")]
    public void SaveValidationRejectsMalformedPendingDelta(string invalid)
    {
        GameState state = new GameState();
        ItemDayChange change = new ItemDayChange { itemId = FacilityRules.BasicMaterialId, countChange = -2 };
        state.worldTime.pendingItemChanges.Add(change);
        switch (invalid)
        {
            case "null-list": state.worldTime.pendingItemChanges = null; break;
            case "null-entry": state.worldTime.pendingItemChanges[0] = null; break;
            case "empty-id": change.itemId = " "; break;
            case "unknown-id": change.itemId = "pending_not_defined"; break;
            case "duplicate": state.worldTime.pendingItemChanges.Add(new ItemDayChange
                { itemId = change.itemId, countChange = 1 }); break;
            case "zero": change.countChange = 0; break;
            case "negative-overflow": change.countChange = int.MinValue; break;
            case "impossible-start": change.countChange = 6; break;
        }
        TargetInvocationException exception = Assert.Throws<TargetInvocationException>(() => ValidateTime(state));
        Assert.IsInstanceOf<InvalidDataException>(exception.InnerException);
    }

    [Test]
    public void SaveValidationAcceptsBothSignedBoundsAndRejectsOldVersion()
    {
        GameState state = new GameState();
        state.warehouse.items = new List<ItemStack>();
        state.worldTime.pendingItemChanges.Add(new ItemDayChange
            { itemId = FacilityRules.BasicMaterialId, countChange = -int.MaxValue });
        Assert.DoesNotThrow(() => ValidateTime(state));
        state.warehouse.items.Add(new ItemStack { itemId = FacilityRules.BasicMaterialId, count = int.MaxValue });
        state.worldTime.pendingItemChanges[0].countChange = int.MaxValue;
        Assert.DoesNotThrow(() => ValidateTime(state));
        MethodInfo deserialize = typeof(SaveManager).GetMethod("DeserializeCurrentVersion", BindingFlags.Static | BindingFlags.NonPublic);
        TargetInvocationException exception = Assert.Throws<TargetInvocationException>(() =>
            deserialize.Invoke(null, new object[] { "{\"version\":35}" }));
        Assert.AreEqual("SaveVersionMismatchException", exception.InnerException.GetType().Name);
        Assert.AreEqual(36, SaveDataVersion.Current);
        Assert.That(() => JsonConvert.DeserializeObject<WorldTimeSaveData>(
            "{\"pendingItemChanges\":[{\"itemId\":\"material_001\",\"countChange\":2147483648}]}"),
            Throws.InstanceOf<JsonException>());
    }

    [Test]
    public void SavePermissionRemainsBlockedUntilEventAndMissionResultsAreComplete()
    {
        MethodInfo permission = typeof(SaveManager).GetMethod("IsSaveAllowed", Private);
        Assert.IsTrue((bool)permission.Invoke(capture, new object[] { false }));
        EventManager events = Add<EventManager>();
        typeof(EventManager).GetProperty("Instance").SetValue(null, events);
        typeof(EventManager).GetProperty("IsResolvingEffects").SetValue(events, true);
        Assert.IsFalse((bool)permission.Invoke(capture, new object[] { false }));
        typeof(EventManager).GetProperty("IsResolvingEffects").SetValue(events, false);
        Mission marker = new Mission(new MissionData { id = "guard", needDays = 1 });
        foreach (string fieldName in new[] { "resolvingOutcome", "resolvingNode" })
        {
            FieldInfo field = typeof(MissionManager).GetField(fieldName, Private);
            field.SetValue(missions, marker);
            Assert.IsFalse((bool)permission.Invoke(capture, new object[] { false }));
            field.SetValue(missions, null);
        }
        Assert.IsTrue((bool)permission.Invoke(capture, new object[] { false }));
        Assert.IsNull(SaveManager.Instance);
    }

    [Test]
    public void ExplicitExpiredEventPreparationRecordsDeltaForTheNextSettlementOnce()
    {
        EventManager events = Add<EventManager>();
        typeof(EventManager).GetProperty("Instance").SetValue(null, events);
        EventDefinition definition = new EventDefinition
        {
            id = "pending_expiry", title = "到期资源", body = "默认领取", defaultOptionId = "receive",
            options = new List<EventOptionDefinition>
            {
                new EventOptionDefinition { id = "receive", text = "领取", outcomes = new List<EventOutcomeDefinition>
                {
                    new EventOutcomeDefinition { weight = 1, text = "收到材料", effects = new List<EventEffect>
                    { new EventEffect { type = EventEffectType.AddItem, participant = null,
                        value = FacilityRules.BasicMaterialId, amount = 2 } } }
                } }
            }
        };
        ((Dictionary<string, EventDefinition>)typeof(EventManager).GetField("definitions", Private)
            .GetValue(events)).Add(definition.id, definition);
        events.RestoreState(null, null, 1, 0, new[]
        {
            new EventInboxEntry { entryId = "pending_expiry_1", eventId = definition.id, createdDay = 1, expiresDay = 2 }
        });
        time.RestoreDay(2);
        // 正常时钟会因收件箱暂停；这里只走既有显式到期处理入口，不绕过时间暂停。
        Assert.IsTrue(events.PrepareForDayAdvance(2, out string reason), reason);
        Assert.IsEmpty(events.GetInbox());
        Assert.AreEqual("receive", events.GetHistory().Single().optionId,
            "本用例必须实际执行默认选项，不能把无效事件取消误当成成功");
        Assert.AreEqual(7, warehouse.GetItemCount(FacilityRules.BasicMaterialId));
        Assert.AreEqual(2, time.CaptureWorldTime().pendingItemChanges.Single().countChange);
        time.AdvanceOneDayForTesting();
        Assert.AreEqual(3, time.CurrentDay);
        Assert.AreEqual(2, time.UnreadDaySettlement.itemChanges.Single().countChange);
        Assert.IsEmpty(time.CaptureWorldTime().pendingItemChanges);
        time.AdvanceOneDayForTesting();
        Assert.AreEqual(4, time.CurrentDay);
        Assert.IsEmpty(time.UnreadDaySettlement.itemChanges);
        Assert.AreEqual(1, events.GetHistory().Count);
    }

    private GameState RoundTrip()
    {
        Assert.IsNull(SaveManager.Instance);
        GameState state = JsonConvert.DeserializeObject<GameState>(JsonConvert.SerializeObject(capture.CaptureState()));
        Assert.DoesNotThrow(() => ValidateTime(state));
        return state;
    }

    private void Restore(GameState state)
    {
        time.RestoreDay(state.currentDay);
        player.playerData = state.sect;
        warehouse.warehouseData = state.warehouse;
        npcs.RestoreCharacters(state.characters);
        foreach (NPCRuntime actor in npcs.GetAllNPC()) created.Add(actor.Data);
        missions.RestoreMissions(state.activeMissions);
        time.RestoreWorldTime(state.worldTime);
        time.RestoreUnreadSettlement(state.unreadDaySettlement);
        Assert.IsNull(SaveManager.Instance);
    }

    private NPCRuntime CreateActor()
    {
        npcs.RestoreCharacters(new[] { new CharacterState
        {
            characterId = "pending_actor", displayName = "测试弟子", hasGeneratedProfile = true,
            health = HealthState.Healthy, realm = CultivationRealm.QiRefining, realmLayer = 1,
            spiritRoot = new SpiritRootData()
        } });
        NPCRuntime actor = npcs.GetAllNPC().Single();
        created.Add(actor.Data);
        player.playerData.monthlyPlanTemplates.Add(new MonthlyPlanTemplate
        {
            id = "pending_free", name = "自由计划", discipleIds = new List<string> { actor.CharacterId },
            days = Enumerable.Repeat(MonthlyActivityType.Free, 30).ToList()
        });
        return actor;
    }

    private MissionData RegisterMission(string id, int rewardCount)
    {
        MissionData definition = new MissionData
        {
            id = id, name = "差额保存任务", missionType = MissionType.Production, needDays = 1,
            excellentScore = 9999, itemRewards = new List<ItemReward>
                { new ItemReward { itemId = FacilityRules.BasicMaterialId, count = rewardCount } }
        };
        ((Dictionary<string, MissionData>)typeof(MissionManager).GetField("missionTemplates", Private)
            .GetValue(missions)).Add(id, definition);
        return definition;
    }

    private static void ValidateTime(GameState state) => typeof(SaveManager)
        .GetMethod("ValidateWorldTimeState", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { state });

    private T Add<T>() where T : Component
    {
        GameObject root = new GameObject(typeof(T).Name);
        created.Add(root);
        return root.AddComponent<T>();
    }

    private static void ClearStatics()
    {
        TimeManager.Instance = null;
        WarehouseManager.Instance = null;
        PlayerManager.Instance = null;
        NPCManager.Instance = null;
        MissionManager.Instance = null;
        ItemDatabase.Instance = null;
        RewardManager.Instance = null;
        typeof(SaveManager).GetProperty("Instance").SetValue(null, null);
        typeof(EventManager).GetProperty("Instance").SetValue(null, null);
        typeof(DiscipleDecisionManager).GetProperty("Instance").SetValue(null, null);
        ExternalThreatRules.ResetForTests();
    }
}
