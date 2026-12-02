using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Cultivation4X.WorldMap;
using Newtonsoft.Json;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

public class ItemUseTests
{
    private const string Healing = "healing_pill_001";
    private const string AuraHerb = "herb_002";
    private readonly List<Object> created = new List<Object>();
    private TimeManager time;
    private NPCManager npcs;
    private PlayerManager player;
    private WarehouseManager warehouse;
    private MissionManager missions;
    private NPCRuntime actor;
    private SaveManager capture;

    [SetUp]
    public void SetUp()
    {
        ClearStatics();
        WorldMapSession.Clear();
        time = Add<TimeManager>(); TimeManager.Instance = time;
        player = Add<PlayerManager>(); PlayerManager.Instance = player;
        npcs = Add<NPCManager>(); NPCManager.Instance = npcs;
        npcs.RestoreCharacters(new[] { new CharacterState
        {
            characterId = "item_use_actor", displayName = "用物弟子", hasGeneratedProfile = true,
            health = HealthState.Healthy, realm = CultivationRealm.QiRefining, realmLayer = 1,
            basePhysique = 12, spiritRoot = new SpiritRootData()
        } });
        actor = npcs.GetAllNPC().Single();
        created.Add(actor.Data);
        player.playerData.monthlyPlanTemplates.Add(new MonthlyPlanTemplate
        {
            id = "item_use_free", name = "自由安排", discipleIds = new List<string> { actor.CharacterId },
            days = Enumerable.Repeat(MonthlyActivityType.Free, 30).ToList()
        });
        warehouse = Add<WarehouseManager>(); WarehouseManager.Instance = warehouse;
        warehouse.warehouseData.items = new List<ItemStack>
        {
            new ItemStack { itemId = Healing, count = 5 }, new ItemStack { itemId = AuraHerb, count = 5 },
            new ItemStack { itemId = FacilityRules.BasicMaterialId, count = 5 },
            new ItemStack { itemId = "pill_001", count = 1 }
        };
        missions = Add<MissionManager>(); MissionManager.Instance = missions;
        RewardManager.Instance = Add<RewardManager>();
        capture = Add<SaveManager>();
        // 使用真实命令与JSON保存结构，但不注册存档单例，绝不写用户存档。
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

    [TestCase(HealthState.LightInjury)]
    [TestCase(HealthState.HeavyInjury)]
    [TestCase(HealthState.SeriousInjury)]
    public void HealingOnlyShortensOrdinaryRecoveryAndStopsAtTheLastDay(HealthState injury)
    {
        SetRecovery(5, injury);
        ItemUsePreview preview = ItemUseService.Query(Healing, actor.CharacterId);
        Assert.IsTrue(preview.CanUse, preview.Reason);
        Assert.AreEqual(2f, preview.ActualAmount);
        Assert.AreEqual(5, preview.RecoveryDaysBefore);
        Assert.AreEqual(3, preview.RecoveryDaysAfter);
        Assert.IsTrue(ItemUseService.TryUse(Healing, actor.CharacterId, out ItemUseResult first), first.Reason);
        Assert.AreEqual(2f, first.ActualAmount);
        Assert.AreEqual(3, actor.StateRemainDays);
        Assert.AreEqual(3, actor.Character.stateRemainDays);
        Assert.AreEqual(injury, actor.Health);
        Assert.AreEqual(NPCState.Injured, actor.State);
        Assert.AreEqual(NPCState.Injured, actor.Character.activityState);
        Assert.IsNull(actor.CurrentMission);
        Assert.IsTrue(ItemUseService.TryUse(Healing, actor.CharacterId, out _));
        Assert.AreEqual(1, actor.StateRemainDays);
        Assert.AreEqual(1, actor.Character.stateRemainDays);
        Assert.AreEqual(injury, actor.Health);
        Assert.IsFalse(ItemUseService.TryUse(Healing, actor.CharacterId, out _));
        Assert.AreEqual(3, warehouse.GetItemCount(Healing));
        Assert.AreEqual(-2, time.CaptureWorldTime().pendingItemChanges.Single().countChange);
    }

    [Test]
    public void OneActualRecoveryDayConsumesOneDoseAndDailySettlementStillRecordsRecovery()
    {
        SetRecovery(2);
        EventManager events = Add<EventManager>();
        typeof(EventManager).GetProperty("Instance").SetValue(null, events);
        int rolls = events.RandomRollCount;
        Assert.IsTrue(ItemUseService.TryUse(Healing, actor.CharacterId, out ItemUseResult result), result.Reason);
        Assert.AreEqual(1f, result.ActualAmount);
        Assert.AreEqual(1, actor.StateRemainDays);
        Assert.AreEqual(HealthState.LightInjury, actor.Health);
        Assert.AreEqual(rolls, events.RandomRollCount, "缩短计时不能提前触发恢复事件");
        Assert.IsEmpty(events.GetInbox());
        Assert.AreEqual(4, warehouse.GetItemCount(Healing));
        typeof(EventManager).GetProperty("Instance").SetValue(null, null);
        time.AdvanceOneDayForTesting();
        Assert.AreEqual(1, time.CurrentDay);
        Assert.AreEqual(DiscipleActivityKind.Recovery, time.UnreadDaySettlement.discipleResults.Single().actualActivity);
        Assert.AreEqual(0f, actor.Character.naqiProgress);
        Assert.AreEqual(NPCState.Idle, actor.State);
        Assert.AreEqual(HealthState.Healthy, actor.Health);
    }

    [TestCase("healthy")]
    [TestCase("permanent")]
    [TestCase("dead")]
    [TestCase("not-resting")]
    [TestCase("mission")]
    [TestCase("last-day")]
    [TestCase("missing-target")]
    public void InvalidHealingTargetHasNoInventoryOrCharacterSideEffects(string invalid)
    {
        SetRecovery(invalid == "last-day" ? 1 : 5);
        if (invalid == "healthy") actor.Character.health = HealthState.Healthy;
        if (invalid == "permanent") actor.Character.health = HealthState.PermanentTrauma;
        if (invalid == "dead") actor.Character.health = HealthState.Dead;
        if (invalid == "not-resting") actor.SetState(NPCState.Idle);
        if (invalid == "mission") AttachMission();
        AssertRejectedWithoutChanges(Healing, invalid == "missing-target" ? "not_owned" : actor.CharacterId);
    }

    [Test]
    public void RecoveryDomainRejectsForeignAndStaleRuntimeReferences()
    {
        SetRecovery(5);
        foreach (string id in new[] { "foreign", actor.CharacterId })
        {
            NPCRuntime foreign = new NPCRuntime(actor.Data, new CharacterState
            {
                characterId = id, health = HealthState.LightInjury,
                activityState = NPCState.Injured, stateRemainDays = 5
            });
            Assert.IsFalse(npcs.PreviewRecoveryReduction(foreign, 2, out _, out _));
            Assert.AreEqual(0, npcs.ApplyRecoveryReduction(foreign, 2));
            Assert.AreEqual(5, foreign.StateRemainDays);
        }
        Assert.IsFalse(npcs.PreviewRecoveryReduction(actor, 0, out _, out _));
        Assert.IsFalse(npcs.PreviewRecoveryReduction(actor, -1, out _, out _));
        Assert.AreEqual(5, actor.StateRemainDays);
    }

    [Test]
    public void AuraHerbRestoresOnlyAvailableHalfPointAndDoesNotStartProduction()
    {
        float capacity = DailyCultivationSimulator.AuraCapacity(actor);
        actor.Character.currentAura = capacity - 0.5f;
        ItemUsePreview preview = ItemUseService.Query(AuraHerb, actor.CharacterId);
        Assert.IsTrue(preview.CanUse, preview.Reason);
        Assert.AreEqual(0.5f, preview.ActualAmount);
        Assert.AreEqual(capacity, preview.AuraAfter);
        Assert.IsTrue(ItemUseService.TryUse(AuraHerb, actor.CharacterId, out ItemUseResult result), result.Reason);
        Assert.AreEqual(0.5f, result.ActualAmount);
        Assert.AreEqual(capacity, actor.CurrentAura);
        Assert.AreEqual(4, warehouse.GetItemCount(AuraHerb), "可用药草同时是炼丹材料，使用必须真实扣除");
        Assert.IsEmpty(missions.GetActiveMissions());
        Assert.IsNull(actor.CurrentMission);
        AssertRejectedWithoutChanges(AuraHerb, actor.CharacterId);
    }

    [TestCase("mission")]
    [TestCase("response")]
    [TestCase("injured")]
    public void AuraUseRejectsTaskThreatAndUnhealthyOccupations(string occupation)
    {
        if (occupation == "mission") AttachMission();
        if (occupation == "injured") SetRecovery(3);
        if (occupation == "response")
        {
            player.playerData.founding.village = new VillageState
                { population = 100, relation = 50, totalLabor = 50, supportLaborGranted = true };
            player.playerData.founding.externalThreat = new ActiveThreatState
            {
                threatId = ExternalThreatRules.QingshiThreatId, status = ExternalThreatStatus.Active,
                intelligence = 100, activatedDay = 0, nextRaidDay = 99, discoveryNotificationEnqueued = true
            };
            Assert.IsTrue(ExternalThreatRules.TrySubmitResponse(new[] { actor }, CombatPlanType.SimpleDefense,
                out string reason), reason);
        }
        AssertRejectedWithoutChanges(AuraHerb, actor.CharacterId);
    }

    [TestCase("unknown")]
    [TestCase("not-usable")]
    [TestCase("no-stock")]
    public void InvalidItemOrMissingStockCannotProduceAnEffect(string invalid)
    {
        string id = invalid == "unknown" ? "missing_item" : invalid == "not-usable" ? "pill_001" : AuraHerb;
        if (invalid == "no-stock") warehouse.warehouseData.items.RemoveAll(item => item.itemId == id);
        AssertRejectedWithoutChanges(id, actor.CharacterId);
    }

    [TestCase(PauseReason.Player)]
    [TestCase(PauseReason.None)]
    public void ItemUsePreservesPauseSpeedAndDayProgress(PauseReason pause)
    {
        time.RestoreWorldTime(new WorldTimeSaveData { selectedSpeed = 4f, dayProgress = 0.625f });
        typeof(TimeManager).GetProperty("PauseReasons").SetValue(time, pause);
        Assert.IsTrue(ItemUseService.TryUse(AuraHerb, actor.CharacterId, out ItemUseResult result), result.Reason);
        Assert.AreEqual(pause, time.PauseReasons);
        Assert.AreEqual(4f, time.SelectedSpeed);
        Assert.AreEqual(0.625f, time.DayProgress);
        Assert.AreEqual(0, time.CurrentDay);
    }

    [Test]
    public void RealDaySettlementRejectsItemUseBeforeAnyChargeOrEffect()
    {
        SetRecovery(5);
        bool attempted = false;
        bool accepted = true;
        time.OnDayEnding += endingDate =>
        {
            attempted = time.IsAdvancingDay;
            accepted = ItemUseService.TryUse(Healing, actor.CharacterId, out _);
        };
        time.AdvanceOneDayForTesting();
        Assert.IsTrue(attempted);
        Assert.IsFalse(accepted);
        Assert.AreEqual(5, warehouse.GetItemCount(Healing));
        Assert.AreEqual(4, actor.StateRemainDays, "仅发生正常一天休养推进");
        Assert.IsEmpty(time.UnreadDaySettlement.itemChanges);
        Assert.IsEmpty(time.CaptureWorldTime().pendingItemChanges);
    }

    [Test]
    public void NotificationObservesCompleteStateAndRejectsReentryDespiteSubscriberFailure()
    {
        SetRecovery(5);
        bool observed = false;
        bool reentered = true;
        bool guardObserved = false;
        bool queryAvailable = false;
        int notifications = 0;
        warehouse.OnInventoryChanged += () => throw new InvalidOperationException("expected item use notification failure");
        warehouse.OnInventoryChanged += () =>
        {
            notifications++;
            observed = warehouse.GetItemCount(Healing) == 4 && actor.StateRemainDays == 3 &&
                actor.Character.stateRemainDays == 3 && actor.Health == HealthState.LightInjury &&
                time.CaptureWorldTime().pendingItemChanges.Single().countChange == -1;
            guardObserved = ItemUseService.IsUsingItem;
            queryAvailable = ItemUseService.Query(Healing, actor.CharacterId).CanUse;
            reentered = ItemUseService.TryUse(Healing, actor.CharacterId, out _);
        };
        Assert.IsTrue(ItemUseService.TryUse(Healing, actor.CharacterId, out ItemUseResult result), result.Reason);
        Assert.IsTrue(observed);
        Assert.IsTrue(guardObserved);
        Assert.IsTrue(queryAvailable, "通知时UI应能重新查询完整现状");
        Assert.IsFalse(reentered);
        Assert.AreEqual(1, notifications);
        Assert.AreEqual(4, warehouse.GetItemCount(Healing));
        Assert.IsFalse(ItemUseService.IsUsingItem);
    }

    [Test]
    public void SaveGuardCoversOnlyMutationAndNotificationCanCaptureCompleteOutcome()
    {
        MethodInfo canSave = typeof(SaveManager).GetMethod("IsSaveAllowed", BindingFlags.Instance | BindingFlags.NonPublic);
        PropertyInfo committing = typeof(ItemUseService).GetProperty("IsCommittingItemUse",
            BindingFlags.Static | BindingFlags.NonPublic);
        Assert.IsTrue((bool)canSave.Invoke(capture, new object[] { false }));
        try
        {
            committing.SetValue(null, true);
            Assert.IsFalse((bool)canSave.Invoke(capture, new object[] { false }));
        }
        finally { committing.SetValue(null, false); }

        SetRecovery(5);
        bool observed = false;
        warehouse.OnInventoryChanged += () =>
        {
            GameState saved = capture.CaptureState();
            observed = (bool)canSave.Invoke(capture, new object[] { false }) && ItemUseService.IsUsingItem &&
                saved.characters.Single().stateRemainDays == 3 &&
                saved.warehouse.items.Single(item => item.itemId == Healing).count == 4 &&
                saved.worldTime.pendingItemChanges.Single().countChange == -1 &&
                saved.characters.Single().lifeRecords.Count(record => record.sourceId == Healing) == 1;
        };
        Assert.IsTrue(ItemUseService.TryUse(Healing, actor.CharacterId, out _));
        Assert.IsTrue(observed, "发布时保存窗口看到的必须是扣物、人物、经历和日内差额都完整的状态");
        Assert.IsNull(SaveManager.Instance);
    }

    [TestCase("mission-submit")]
    [TestCase("mission-result")]
    [TestCase("event")]
    [TestCase("failed-day")]
    public void ItemUseRejectsOtherCommitWindowsAndFailedSettlement(string window)
    {
        if (window == "mission-submit")
            typeof(MissionManager).GetField("submittingMission", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(missions, true);
        if (window == "mission-result")
            typeof(MissionManager).GetField("resolvingOutcome", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(missions, new Mission(new MissionData { id = "outcome_guard", needDays = 1 }));
        if (window == "event")
        {
            EventManager events = Add<EventManager>();
            typeof(EventManager).GetProperty("Instance").SetValue(null, events);
            typeof(EventManager).GetProperty("IsResolvingEffects").SetValue(events, true);
        }
        if (window == "failed-day") time.MarkSettlementFailed();
        AssertRejectedWithoutChanges(AuraHerb, actor.CharacterId);
        Assert.IsFalse(ItemUseService.IsUsingItem);
    }

    [Test]
    public void RealMissionCostNotificationCannotUseItemBeforeMissionRegistrationCompletes()
    {
        MissionData definition = new MissionData
        {
            id = "item_use_source_cost", name = "扣料任务", missionType = MissionType.Production, needDays = 2,
            itemCosts = new List<ItemReward> { new ItemReward { itemId = FacilityRules.BasicMaterialId, count = 1 } }
        };
        ((Dictionary<string, MissionData>)typeof(MissionManager)
            .GetField("missionTemplates", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(missions))
            .Add(definition.id, definition);
        Assert.IsTrue(ItemUseService.Query(AuraHerb, actor.CharacterId).CanUse);
        bool attempted = false;
        bool sourceGuard = false;
        bool actorStillFree = false;
        bool used = true;
        warehouse.OnInventoryChanged += () =>
        {
            if (attempted) return;
            attempted = true;
            sourceGuard = missions.IsSubmittingMission;
            actorStillFree = actor.CurrentMission == null && actor.State == NPCState.Idle;
            used = ItemUseService.TryUse(AuraHerb, actor.CharacterId, out _);
        };

        Assert.IsTrue(missions.TryTriggerMission(definition.id, actor, out string reason), reason);

        Assert.IsTrue(attempted);
        Assert.IsTrue(sourceGuard);
        Assert.IsTrue(actorStillFree, "必须在真实扣料通知而不是人物已Busy后测试源提交保护");
        Assert.IsFalse(used);
        Assert.AreEqual(0f, actor.CurrentAura);
        Assert.AreEqual(5, warehouse.GetItemCount(AuraHerb));
        Assert.AreEqual(4, warehouse.GetItemCount(FacilityRules.BasicMaterialId));
        Assert.AreEqual(definition.id, actor.CurrentMission.Data.id);
        Assert.AreEqual(MissionState.Active, actor.CurrentMission.State);
        Assert.AreEqual(1, missions.GetActiveMissions().Count);
        Assert.IsFalse(actor.Character.lifeRecords.Any(record => record.sourceId == AuraHerb));
        ItemDayChange delta = time.CaptureWorldTime().pendingItemChanges.Single();
        Assert.AreEqual(FacilityRules.BasicMaterialId, delta.itemId);
        Assert.AreEqual(-1, delta.countChange);
    }

    [Test]
    public void RealEventInventoryNotificationCannotUseItemBeforeEventOutcomeCompletes()
    {
        EventManager events = Add<EventManager>();
        typeof(EventManager).GetProperty("Instance").SetValue(null, events);
        EventDefinition definition = new EventDefinition
        {
            id = "item_use_source_event", title = "收到物资", defaultOptionId = "receive",
            options = new List<EventOptionDefinition>
            {
                new EventOptionDefinition { id = "receive", text = "领取", outcomes = new List<EventOutcomeDefinition>
                {
                    new EventOutcomeDefinition { text = "收到材料", weight = 1, effects = new List<EventEffect>
                    { new EventEffect { type = EventEffectType.AddItem, participant = null,
                        value = FacilityRules.BasicMaterialId, amount = 2 } } }
                } }
            }
        };
        ((Dictionary<string, EventDefinition>)typeof(EventManager)
            .GetField("definitions", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(events)).Add(definition.id, definition);
        Assert.IsTrue(ItemUseService.Query(AuraHerb, actor.CharacterId).CanUse);
        Assert.IsTrue(events.TryEnqueueEventById(definition.id, null));
        Assert.IsTrue(events.OpenInboxEntry(events.GetInbox().Single().entryId));
        bool attempted = false;
        bool sourceGuard = false;
        bool beforeHistory = false;
        bool used = true;
        warehouse.OnInventoryChanged += () =>
        {
            if (attempted) return;
            attempted = true;
            sourceGuard = events.IsResolvingEffects;
            beforeHistory = events.GetHistory().Count == 0;
            used = ItemUseService.TryUse(AuraHerb, actor.CharacterId, out _);
        };

        Assert.IsTrue(events.ChooseOption("receive"));

        Assert.IsTrue(attempted);
        Assert.IsTrue(sourceGuard);
        Assert.IsTrue(beforeHistory, "库存通知发生时事件终态尚未写入，用物必须被源提交保护拒绝");
        Assert.IsFalse(used);
        Assert.AreEqual(0f, actor.CurrentAura);
        Assert.AreEqual(5, warehouse.GetItemCount(AuraHerb));
        Assert.AreEqual(7, warehouse.GetItemCount(FacilityRules.BasicMaterialId));
        Assert.AreEqual("receive", events.GetHistory().Single().optionId);
        Assert.IsEmpty(events.GetInbox());
        Assert.IsNull(events.GetActiveEvent());
        Assert.IsFalse(actor.Character.lifeRecords.Any(record => record.sourceId == AuraHerb));
        ItemDayChange delta = time.CaptureWorldTime().pendingItemChanges.Single();
        Assert.AreEqual(FacilityRules.BasicMaterialId, delta.itemId);
        Assert.AreEqual(2, delta.countChange);
    }

    [TestCase(Healing)]
    [TestCase(AuraHerb)]
    public void UsedItemJsonRestoreDoesNotReplayEffectOrDailyAndMonthlyCost(string itemId)
    {
        time.RestoreDay(28);
        if (itemId == Healing) SetRecovery(5);
        Assert.IsTrue(ItemUseService.TryUse(itemId, actor.CharacterId, out ItemUseResult result), result.Reason);
        Assert.AreEqual(itemId == Healing ? 2f : 20f, result.ActualAmount);
        int remaining = actor.StateRemainDays;
        float aura = actor.CurrentAura;
        GameState used = RoundTrip();
        Assert.AreEqual(-1, used.worldTime.pendingItemChanges.Single().countChange);
        Restore(used);
        Assert.AreEqual(remaining, actor.StateRemainDays);
        Assert.AreEqual(aura, actor.CurrentAura);
        Assert.AreEqual(4, warehouse.GetItemCount(itemId));
        time.AdvanceOneDayForTesting();
        Assert.AreEqual(29, time.CurrentDay);
        Assert.AreEqual(-1, time.UnreadDaySettlement.itemChanges.Single().countChange);
        Assert.IsEmpty(time.CaptureWorldTime().pendingItemChanges);
        Restore(RoundTrip());
        time.AdvanceOneDayForTesting();
        Assert.AreEqual(30, time.CurrentDay);
        Assert.IsEmpty(time.UnreadDaySettlement.itemChanges);
        Assert.AreEqual(-1, player.playerData.growthFeedback.reports.Single().itemChanges.Single().countChange);
        Assert.AreEqual(4, warehouse.GetItemCount(itemId));
        Assert.IsNull(SaveManager.Instance);
    }

    private void AssertRejectedWithoutChanges(string itemId, string characterId)
    {
        string before = JsonConvert.SerializeObject(new { warehouse.warehouseData, actor.Character,
            time = time.CaptureWorldTime(), mission = actor.CurrentMission?.ToSaveData() });
        int notifications = 0;
        Action listener = () => notifications++;
        warehouse.OnInventoryChanged += listener;
        Assert.IsFalse(ItemUseService.Query(itemId, characterId).CanUse);
        Assert.IsFalse(ItemUseService.TryUse(itemId, characterId, out ItemUseResult result));
        Assert.IsFalse(result.Success);
        Assert.IsNotEmpty(result.Reason);
        Assert.AreEqual(before, JsonConvert.SerializeObject(new { warehouse.warehouseData, actor.Character,
            time = time.CaptureWorldTime(), mission = actor.CurrentMission?.ToSaveData() }));
        Assert.AreEqual(0, notifications);
        warehouse.OnInventoryChanged -= listener;
    }

    [Test]
    public void NingluOneNamedDay_RestoresAndAddsHalfOverTheSameUnmedicatedTraining()
    {
        warehouse.warehouseData.items.Add(new ItemStack { itemId = NingluStock.ItemId, count = 1 });
        player.playerData.monthlyPlanTemplates.Single().days[0] = MonthlyActivityType.Training;
        GameState baseline = RoundTrip();
        time.AdvanceOneDayForTesting();
        float normal = actor.Character.latestCultivationResult.naqiGain;
        Assert.Greater(normal, 0f);
        Restore(baseline);
        Assert.IsFalse(NingluTrainingRules.TrySchedule(actor.CharacterId, 31, out _), "循环模板的下月同一格不属于本次窗口");
        Assert.IsFalse(NingluTrainingRules.TrySchedule(actor.CharacterId, 2, out _), "自由日不可预约");
        Assert.IsTrue(NingluTrainingRules.TrySchedule(actor.CharacterId, 1, out string reason), reason);
        Assert.AreEqual(0, NingluStock.Available);
        Assert.IsFalse(warehouse.RemoveItem(NingluStock.ItemId, 1));
        Restore(RoundTrip());
        Assert.AreEqual(1, actor.Character.ningluTrainingDay);
        time.AdvanceOneDayForTesting();
        Assert.AreEqual(0, actor.Character.ningluTrainingDay);
        DailyCultivationResult result = time.UnreadDaySettlement.characterChanges.Single().cultivationResult;
        Assert.AreEqual(normal * 1.5f, result.naqiGain, 0.0001f);
        Assert.AreEqual(normal * 0.5f, result.ningluBonus, 0.0001f);
        Assert.AreEqual(-1, time.UnreadDaySettlement.itemChanges.Single(c => c.itemId == NingluStock.ItemId).countChange);
        Restore(RoundTrip());
        time.AdvanceOneDayForTesting();
        Assert.AreEqual(0, warehouse.GetItemCount(NingluStock.ItemId));
        Assert.IsFalse(time.UnreadDaySettlement.itemChanges.Any(c => c.itemId == NingluStock.ItemId));
    }

    [TestCase("改期")]
    [TestCase("养伤")]
    [TestCase("任务")]
    [TestCase("圆满")]
    [TestCase("当日自然圆满")]
    [TestCase("取消")]
    public void NingluMissedOrUnneededDose_ReleasesStockWithNoCharge(string condition)
    {
        warehouse.warehouseData.items.Add(new ItemStack { itemId = NingluStock.ItemId, count = 1 });
        MonthlyPlanTemplate template = player.playerData.monthlyPlanTemplates.Single();
        template.days[0] = MonthlyActivityType.Training;
        Assert.IsTrue(NingluTrainingRules.TrySchedule(actor.CharacterId, 1, out string reason), reason);
        switch (condition)
        {
            case "改期": template.days[0] = MonthlyActivityType.Free; break;
            case "养伤": SetRecovery(2); break;
            case "任务": AttachMission(); break;
            case "圆满":
            case "当日自然圆满":
                actor.Character.realmLayer = 3;
                actor.Character.naqiProgress = condition == "圆满" ? 100f : 99.99f;
                break;
            case "取消": Assert.IsTrue(NingluTrainingRules.TryCancel(actor.CharacterId, out reason), reason); break;
        }
        time.AdvanceOneDayForTesting();
        Assert.AreEqual(0, actor.Character.ningluTrainingDay);
        Assert.AreEqual(1, NingluStock.Available);
        Assert.IsFalse(time.UnreadDaySettlement.itemChanges.Any(c => c.itemId == NingluStock.ItemId));
        if (condition != "取消")
            Assert.IsTrue(time.UnreadDaySettlement.newEventTitles.Any(s => s.Contains("凝露草留在仓库")));
    }

    private void SetRecovery(int days, HealthState injury = HealthState.LightInjury)
    {
        actor.Character.health = injury;
        actor.SetState(NPCState.Injured, days);
    }

    private void AttachMission()
    {
        Mission mission = new Mission(new MissionData { id = "item_use_mission", name = "既有任务", needDays = 3 },
            new MissionSaveData { state = MissionState.Active, remainingDays = 3 }, actor);
        missions.AddActiveMission(mission);
    }

    private GameState RoundTrip()
    {
        Assert.IsNull(SaveManager.Instance);
        return JsonConvert.DeserializeObject<GameState>(JsonConvert.SerializeObject(capture.CaptureState()));
    }

    private void Restore(GameState state)
    {
        time.RestoreDay(state.currentDay);
        player.playerData = state.sect;
        warehouse.warehouseData = state.warehouse;
        npcs.RestoreCharacters(state.characters);
        actor = npcs.GetAllNPC().Single();
        created.Add(actor.Data);
        missions.RestoreMissions(state.activeMissions);
        time.RestoreWorldTime(state.worldTime);
        time.RestoreUnreadSettlement(state.unreadDaySettlement);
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
        ItemDatabase.Instance = null;
        RewardManager.Instance = null;
        typeof(SaveManager).GetProperty("Instance").SetValue(null, null);
        typeof(EventManager).GetProperty("Instance").SetValue(null, null);
        typeof(DiscipleDecisionManager).GetProperty("Instance").SetValue(null, null);
        ExternalThreatRules.ResetForTests();
    }
}
