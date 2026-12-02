using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Cultivation4X.WorldMap;

public class WorldTimeTests
{
    private readonly List<Object> created = new List<Object>();
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

    [SetUp]
    public void SetUp()
    {
        ClearStatics();
        WorldMapSession.Clear();
        WorldTimeConfigLoader.ClearCacheForTests();
    }

    [TearDown]
    public void TearDown()
    {
        foreach (Object item in created)
            if (item != null) Object.DestroyImmediate(item);
        created.Clear();
        ClearStatics();
        WorldMapSession.Clear();
        WorldTimeConfigLoader.ClearCacheForTests();
    }

    private static void ClearStatics()
    {
        TimeManager.Instance = null;
        NPCManager.Instance = null;
        PlayerManager.Instance = null;
        MissionManager.Instance = null;
        WarehouseManager.Instance = null;
        RewardManager.Instance = null;
        typeof(SaveManager).GetProperty("Instance").SetValue(null, null);
        typeof(EventManager).GetProperty("Instance").SetValue(null, null);
        typeof(DiscipleDecisionManager).GetProperty("Instance").SetValue(null, null);
        ExternalThreatRules.ResetForTests();
    }

    [TestCase(1, 1, 1, 1)]
    [TestCase(30, 1, 1, 30)]
    [TestCase(31, 1, 2, 1)]
    [TestCase(360, 1, 12, 30)]
    [TestCase(361, 2, 1, 1)]
    public void Calendar_ConvertsAbsoluteDay(int absoluteDay, int year, int month, int day)
    {
        GameDateTime result = GameCalendarRules.FromActiveDay(absoluteDay, 14.5f);
        Assert.AreEqual(year, result.year);
        Assert.AreEqual(month, result.month);
        Assert.AreEqual(day, result.day);
        Assert.AreEqual("14:30", result.TimeLabel, "旧时间格式仅作为派生展示兼容入口");
    }

    [Test]
    public void Config_UsesDailyDurationAndSpeedsWithoutHourRules()
    {
        WorldTimeConfig config = WorldTimeConfigLoader.Load();
        Assert.IsTrue(config.IsValid());
        Assert.AreEqual(30f, config.secondsPerDay);
        CollectionAssert.AreEqual(new[] { 1f, 2f, 4f }, config.speedMultipliers);
        CollectionAssert.AreEqual(new[] { 30f, 15f, 7.5f },
            config.speedMultipliers.Select(speed => config.secondsPerDay / speed).ToArray());
        string json = JsonConvert.SerializeObject(config);
        Assert.That(json, Does.Not.Contain("dayStartHour").And.Not.Contain("dayEndingHour"));
    }

    [Test]
    public void SaveRestore_PreservesDayProgressAndSpeedWithoutLockedPlan_AndLoadsPaused()
    {
        TimeManager time = AddTime();
        WorldTimeSaveData input = new WorldTimeSaveData { dayProgress = 0.625f, selectedSpeed = 4f };
        time.RestoreWorldTime(JsonConvert.DeserializeObject<WorldTimeSaveData>(JsonConvert.SerializeObject(input)));
        WorldTimeSaveData saved = time.CaptureWorldTime();
        Assert.AreEqual(0.625f, saved.dayProgress);
        Assert.AreEqual(4f, saved.selectedSpeed);
        Assert.That(JsonConvert.SerializeObject(saved),
            Does.Not.Contain("currentHour").And.Not.Contain("dailySchedule").And.Not.Contain("dayPrepared"));
        Assert.IsFalse(time.TryGetLockedActivity("disciple", 1, out _, out _));
        Assert.IsTrue(time.IsPaused);
    }

    [TestCase(1f)]
    [TestCase(2f)]
    [TestCase(4f)]
    public void RealtimeDuration_UsesSameSingleDailySettlementAtEverySpeed(float speed)
    {
        TimeManager time = AddTime();
        time.RestoreWorldTime(new WorldTimeSaveData { selectedSpeed = speed });
        int ended = 0;
        time.OnDayEnded += _ => ended++;
        time.AdvanceRealtimeSecondsForTesting(12f / speed);
        Assert.AreEqual(0.4f, time.DayProgress, 0.00001f);
        Assert.AreEqual(0, time.CurrentDay);
        time.AdvanceRealtimeSecondsForTesting(18f / speed);
        Assert.AreEqual(1, time.CurrentDay);
        Assert.AreEqual(2, time.ActiveDay);
        Assert.AreEqual(0f, time.DayProgress, 0.00001f);
        Assert.AreEqual(1, ended);
    }

    [Test]
    public void PausedFormalEntrypoints_DoNotAdvanceProgressOrLegacyEndDay()
    {
        TimeManager time = AddTime();
        time.RestoreWorldTime(new WorldTimeSaveData { dayProgress = 0.5f, selectedSpeed = 4f });
        time.AdvanceRealtimeSeconds(120f);
        time.EndDay();
        Assert.AreEqual(0, time.AdvanceDays(5));
        Assert.AreEqual(0, time.CurrentDay);
        Assert.AreEqual(0.5f, time.DayProgress);
    }

    [Test]
    public void PlanChangesBeforeSettlementApplyToday_AndOnlySettlementLocksExecution()
    {
        TimeManager time = AddTime();
        NPCRuntime npc = AddPlannedDisciple(out MonthlyPlanTemplate plan);
        time.RestoreWorldTime(new WorldTimeSaveData { dayProgress = 0.99f });
        MonthlyPlanRules.TrySetDay(plan, 1, MonthlyActivityType.Training, out _);
        Assert.AreEqual(MonthlyActivityType.Training, time.GetSchedule(npc.CharacterId).activity);
        Assert.IsFalse(time.TryGetLockedActivity(npc.CharacterId, 1, out _, out _));
        bool observedLock = false;
        int observedDay = 0;
        time.OnDayEnding += endingDate =>
        {
            observedDay = time.SettlementDay;
            observedLock = time.TryGetLockedActivity(npc.CharacterId, 1, out MonthlyActivityType activity, out _)
                && activity == MonthlyActivityType.Training;
            MonthlyPlanRules.TrySetDay(plan, 1, MonthlyActivityType.Free, out _);
        };
        time.AdvanceOneDayForTesting();
        Assert.IsTrue(observedLock);
        Assert.AreEqual(1, observedDay);
        DiscipleDayResult result = time.UnreadDaySettlement.discipleResults.Single();
        Assert.AreEqual(DiscipleActivityKind.Training, result.actualActivity);
        Assert.AreEqual(MonthlyActivityType.Training, result.scheduledActivity);
        Assert.Greater(result.naqiGain, 0f);
        Assert.IsFalse(time.TryGetLockedActivity(npc.CharacterId, 1, out _, out _));
    }

    [Test]
    public void PostSaveDayStarted_ReadsNextDaysPlan_WhileReentrantAdvanceStaysBlocked()
    {
        TimeManager time = AddTime();
        NPCRuntime npc = AddPlannedDisciple(out MonthlyPlanTemplate plan);
        MonthlyPlanRules.TrySetDay(plan, 1, MonthlyActivityType.Training, out _);
        int displayDay = 0;
        DiscipleActivityKind displayed = DiscipleActivityKind.Training;
        bool notificationKeptGuard = false;
        time.OnDayStarted += _ =>
        {
            displayDay = time.SettlementDay;
            displayed = DiscipleCurrentStateBuilder.Build(npc).actualActivity;
            notificationKeptGuard = time.IsAdvancingDay;
            time.AdvanceOneDayForTesting();
            time.PauseByPlayer();
        };
        time.AdvanceOneDayForTesting();
        Assert.AreEqual(2, displayDay);
        Assert.AreEqual(DiscipleActivityKind.Free, displayed);
        Assert.IsTrue(notificationKeptGuard);
        Assert.AreEqual(1, time.CurrentDay);
        Assert.IsTrue(time.IsPaused);
    }

    [Test]
    public void ChoiceCreatedDuringSettlement_FinishesDayThenBlocksFurtherElapsedTime()
    {
        TimeManager time = AddTime();
        MissionManager missions = Add<MissionManager>("TimeMissions");
        MissionManager.Instance = missions;
        Mission mission = new Mission(new MissionData
        {
            id = "time_choice", name = "日制节点", needDays = 3,
            nodes = new List<MissionNodeData>
            {
                new MissionNodeData
                {
                    title = "选择", triggerType = "Day", triggerValue = 1,
                    options = new List<MissionOptionData>
                    {
                        new MissionOptionData { text = "继续", requirementType = "None" }
                    }
                }
            }
        });
        mission.StartLaborMission();
        missions.AddActiveMission(mission);
        time.AdvanceRealtimeSecondsForTesting(90f);
        Assert.AreEqual(1, time.CurrentDay);
        Assert.AreEqual(MissionState.WaitingNode, mission.State);
        Assert.AreEqual(1, mission.ElapsedDays);
        Assert.IsTrue((time.PauseReasons & PauseReason.CriticalEvent) != 0);
        time.AdvanceOneDayForTesting();
        Assert.AreEqual(1, time.CurrentDay);
        mission.SelectOption(0);
        time.AdvanceOneDayForTesting();
        Assert.AreEqual(2, time.CurrentDay);
    }

    [Test]
    public void OrdinaryUnansweredEvent_StopsWithoutApplyingExpiryEffects()
    {
        TimeManager time = AddTime();
        EventManager events = Add<EventManager>("TimeEvents");
        typeof(EventManager).GetProperty("Instance").SetValue(null, events);
        events.LoadDefinitions();
        events.RestoreState(null, null, 1, 0, new[]
        {
            new EventInboxEntry { entryId = "pending", eventId = "cultivation_insight", createdDay = 0, expiresDay = 0 }
        });
        Assert.IsFalse(events.HasCriticalInbox);
        time.AdvanceRealtimeSecondsForTesting(120f);
        Assert.AreEqual(0, time.CurrentDay);
        Assert.AreEqual(1, events.GetInbox().Count);
        Assert.IsEmpty(events.GetHistory());
    }

    [Test]
    public void MonthEnd_BlocksEvenTestingAdvanceUntilExplicitAcknowledgement()
    {
        TimeManager time = AddTime();
        int monthEnds = 0;
        time.OnMonthEnded += _ => monthEnds++;
        time.AdvanceRealtimeSecondsForTesting(30f * 40f);
        Assert.AreEqual(30, time.CurrentDay);
        Assert.AreEqual(1, monthEnds);
        Assert.IsTrue((time.PauseReasons & PauseReason.MonthEnd) != 0);
        Assert.AreEqual(0, time.AdvanceDaysForTesting(1));
        time.MarkSettlementRead();
        Assert.AreEqual(1, time.AdvanceDaysForTesting(1));
        Assert.AreEqual(31, time.CurrentDay);
        Assert.AreEqual(2, time.CurrentDateTime.month);
        Assert.AreEqual(2, time.CurrentDateTime.day);
        Assert.AreEqual(1, monthEnds);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void MarkSettlementRead_ClearsUnreadBeforeNotifying(bool isMonthEnd)
    {
        TimeManager time = AddTime();
        time.RestoreUnreadSettlement(new DaySettlementSummary { day = 1, isMonthEnd = isMonthEnd });
        int notifications = 0;
        bool cleared = false;
        time.OnTimeChanged += _ => { notifications++; cleared = time.UnreadDaySettlement == null; };
        time.MarkSettlementRead();
        Assert.IsNull(time.UnreadDaySettlement);
        Assert.AreEqual(1, notifications);
        Assert.IsTrue(cleared);
        Assert.IsFalse((time.PauseReasons & PauseReason.MonthEnd) != 0);
        if (isMonthEnd) Assert.IsTrue((time.PauseReasons & PauseReason.Player) != 0);
    }

    [Test]
    public void NinetyDays_WithExplicitMonthAcknowledgement_HasNoDuplicateSettlement()
    {
        TimeManager time = AddTime();
        int days = 0, months = 0;
        time.OnDayEnded += _ => days++;
        time.OnMonthEnded += _ => months++;
        for (int month = 0; month < 3; month++)
        {
            Assert.AreEqual(30, time.AdvanceDaysForTesting(30));
            Assert.AreEqual(0, time.AdvanceDaysForTesting(1));
            time.MarkSettlementRead();
        }
        Assert.AreEqual(90, days);
        Assert.AreEqual(3, months);
        Assert.AreEqual(90, time.CurrentDay);
    }

    [Test]
    public void SettlementException_StopsEveryAdvanceUntilSuccessfulRestore()
    {
        TimeManager time = AddTime();
        PlayerManager player = Add<PlayerManager>("FailurePlayer");
        PlayerManager.Instance = player;
        player.playerData.growthFeedback.activeMonthIndex = 2;
        player.playerData.growthFeedback.currentStats.Add(new DiscipleMonthlyStats { discipleId = "invalid_month" });
        int notifications = 0;
        time.OnDayEnded += _ => notifications++;
        LogAssert.Expect(LogType.Error, new Regex("日结失败.*成长反馈月份错位", RegexOptions.Singleline));
        time.AdvanceOneDayForTesting();
        Assert.IsTrue(time.HasSettlementFailed);
        int partialDay = time.CurrentDay;
        time.EndDay();
        time.AdvanceOneDayForTesting();
        time.AdvanceRealtimeSecondsForTesting(300f);
        Assert.AreEqual(partialDay, time.CurrentDay);
        Assert.AreEqual(0, notifications);
        Assert.IsFalse(time.IsAdvancingDay);
        time.RestoreDay(0);
        Assert.IsTrue(time.HasSettlementFailed, "只改日期不能解除失败锁");
        time.RestoreWorldTime(new WorldTimeSaveData());
        Assert.IsFalse(time.HasSettlementFailed);
        Assert.IsTrue(time.IsPaused);
    }

    [Test]
    public void SubmittedResponse_RoundTripsAndConsumesOnlyItsDay_BeforeSameDayRaid()
    {
        TimeManager time = AddTime();
        NPCRuntime npc = AddPlannedDisciple(out MonthlyPlanTemplate plan);
        MonthlyPlanRules.Fill(plan, MonthlyActivityType.Training);
        ActiveThreatState threat = PrepareResponseScenario(npc, 3);
        Assert.IsTrue(ExternalThreatRules.TrySubmitResponse(new[] { npc }, CombatPlanType.SimpleDefense, out string reason), reason);
        Assert.AreEqual(3, WarehouseManager.Instance.GetItemCount(FacilityRules.BasicMaterialId));
        Assert.IsFalse(npc.CanDispatch());
        Assert.AreEqual(DiscipleActivityKind.ThreatResponse, DiscipleCurrentStateBuilder.Build(npc).actualActivity);
        PlayerManager.Instance.playerData = JsonConvert.DeserializeObject<PlayerData>(
            JsonConvert.SerializeObject(PlayerManager.Instance.playerData));
        time.RestoreWorldTime(JsonConvert.DeserializeObject<WorldTimeSaveData>(
            JsonConvert.SerializeObject(time.CaptureWorldTime())));
        threat = PlayerManager.Instance.playerData.founding.externalThreat;
        Assert.IsFalse(npc.CanDispatch(), "恢复待执行命令后人员仍被占用");

        time.AdvanceOneDayForTesting();

        Assert.AreEqual(ExternalThreatStatus.Resolved, threat.status);
        Assert.AreEqual(-1, threat.responseDay);
        Assert.AreEqual(0, threat.raidCount, "同日应战必须先于袭击压力");
        Assert.AreEqual(0, WarehouseManager.Instance.GetItemCount(FacilityRules.BasicMaterialId));
        DiscipleDayResult response = time.UnreadDaySettlement.discipleResults.Single();
        Assert.AreEqual(DiscipleActivityKind.ThreatResponse, response.actualActivity);
        Assert.IsTrue(response.executed);
        Assert.AreEqual(0f, response.naqiGain);
        Assert.AreEqual(1, PlayerManager.Instance.playerData.growthFeedback.currentStats.Single().threatResponseDays);
        Assert.AreEqual(1, threat.resolution.day);
        time.AdvanceOneDayForTesting();
        Assert.AreEqual(DiscipleActivityKind.Training, time.UnreadDaySettlement.discipleResults.Single().actualActivity);
        Assert.AreEqual(1, PlayerManager.Instance.playerData.growthFeedback.currentStats.Single().threatResponseDays);
        Assert.AreEqual(0, WarehouseManager.Instance.GetItemCount(FacilityRules.BasicMaterialId));
    }

    [Test]
    public void ResponseCancelledForMissingMaterials_StillConsumesPreparationDayWithoutTraining()
    {
        TimeManager time = AddTime();
        NPCRuntime npc = AddPlannedDisciple(out MonthlyPlanTemplate plan);
        MonthlyPlanRules.Fill(plan, MonthlyActivityType.Training);
        ActiveThreatState threat = PrepareResponseScenario(npc, 3);
        Assert.IsTrue(ExternalThreatRules.TrySubmitResponse(new[] { npc }, CombatPlanType.SimpleDefense, out string reason), reason);
        Assert.IsTrue(WarehouseManager.Instance.RemoveItem(FacilityRules.BasicMaterialId, 3));
        time.AdvanceOneDayForTesting();
        Assert.AreEqual(ExternalThreatStatus.Active, threat.status);
        Assert.AreEqual(-1, threat.responseDay);
        Assert.IsNull(threat.resolution);
        Assert.AreEqual(1, threat.raidCount, "取消不免除当天到期袭击");
        DiscipleDayResult result = time.UnreadDaySettlement.discipleResults.Single();
        Assert.AreEqual(DiscipleActivityKind.ThreatResponse, result.actualActivity);
        Assert.AreEqual("应战准备取消", result.actionDisplayName);
        Assert.IsFalse(result.executed);
        Assert.AreEqual(0f, result.naqiGain);
        Assert.AreEqual(1, PlayerManager.Instance.playerData.growthFeedback.currentStats.Single().threatResponseDays);
        time.AdvanceOneDayForTesting();
        Assert.AreEqual(DiscipleActivityKind.Training, time.UnreadDaySettlement.discipleResults.Single().actualActivity);
        Assert.IsNull(threat.resolution, "已取消命令不得在次日重试");
    }

    [Test]
    public void InjuryRecoveringOnResponseDay_CancelsBattleAndDoesNotGrantTraining()
    {
        TimeManager time = AddTime();
        NPCRuntime npc = AddPlannedDisciple(out MonthlyPlanTemplate plan);
        MonthlyPlanRules.Fill(plan, MonthlyActivityType.Training);
        ActiveThreatState threat = PrepareResponseScenario(npc, 3);
        Assert.IsTrue(ExternalThreatRules.TrySubmitResponse(new[] { npc }, CombatPlanType.SimpleDefense, out string reason), reason);
        npc.Character.health = HealthState.LightInjury;
        npc.SetState(NPCState.Injured, 1);
        time.AdvanceOneDayForTesting();
        Assert.AreEqual(HealthState.Healthy, npc.Health, "保留现有当日自动恢复结果");
        Assert.AreEqual(ExternalThreatStatus.Active, threat.status);
        Assert.IsNull(threat.resolution, "当天用于恢复的人不能又成功参战");
        Assert.AreEqual(-1, threat.responseDay);
        Assert.AreEqual(3, WarehouseManager.Instance.GetItemCount(FacilityRules.BasicMaterialId));
        DiscipleDayResult result = time.UnreadDaySettlement.discipleResults.Single();
        Assert.AreEqual(DiscipleActivityKind.ThreatResponse, result.actualActivity);
        Assert.IsFalse(result.executed);
        Assert.That(result.failureReason, Does.Contain("恢复"));
        Assert.AreEqual(0f, result.naqiGain);
        Assert.AreEqual(1, PlayerManager.Instance.playerData.growthFeedback.currentStats.Single().threatResponseDays);
        Assert.AreEqual(0, PlayerManager.Instance.playerData.growthFeedback.currentStats.Single().recoveryDays);
        time.AdvanceOneDayForTesting();
        Assert.AreEqual(DiscipleActivityKind.Training, time.UnreadDaySettlement.discipleResults.Single().actualActivity);
    }

    [Test]
    public void SavePermission_RejectsPartialFailedAndRestoringState_WithoutTouchingDisk()
    {
        TimeManager time = AddTime();
        SaveManager saves = Add<SaveManager>("SaveBarrier");
        typeof(SaveManager).GetProperty("Instance").SetValue(null, saves);
        MethodInfo permission = typeof(SaveManager).GetMethod("IsSaveAllowed", PrivateInstance);
        Assert.NotNull(permission);
        System.Func<bool, bool> allowed = completed => (bool)permission.Invoke(saves, new object[] { completed });
        Assert.IsTrue(allowed(false));
        Assert.IsFalse(allowed(true));
        typeof(TimeManager).GetField("isAdvancingDay", PrivateInstance).SetValue(time, true);
        Assert.IsFalse(allowed(false));
        Assert.IsFalse(allowed(true));
        typeof(TimeManager).GetProperty("IsSavingCompletedDay").SetValue(time, true);
        Assert.IsFalse(allowed(false));
        Assert.IsTrue(allowed(true));
        time.MarkSettlementFailed();
        Assert.IsFalse(allowed(false));
        Assert.IsFalse(allowed(true));
        time.RestoreWorldTime(new WorldTimeSaveData());
        typeof(SaveManager).GetField("isRestoringState", PrivateInstance).SetValue(saves, true);
        Assert.IsFalse(allowed(false));
        Assert.IsFalse(allowed(true));
    }

    private NPCRuntime AddPlannedDisciple(out MonthlyPlanTemplate plan)
    {
        PlayerManager player = Add<PlayerManager>("TimePlayer");
        PlayerManager.Instance = player;
        player.playerData = new PlayerData
        {
            founding = new FoundingState
            {
                initialized = true, sectCreated = true, stage = FoundingStage.Cave,
                village = new VillageState(), externalThreat = new ActiveThreatState()
            }
        };
        NPCManager npcs = Add<NPCManager>("TimeNpcs");
        NPCManager.Instance = npcs;
        npcs.RestoreCharacters(new[]
        {
            new CharacterState
            {
                characterId = "day_disciple", displayName = "日制弟子", hasGeneratedProfile = true,
                health = HealthState.Healthy, realm = CultivationRealm.QiRefining,
                realmLayer = 1, spiritRoot = new SpiritRootData()
            }
        });
        NPCRuntime npc = npcs.GetRuntime("day_disciple");
        if (npc.Data != null) created.Add(npc.Data);
        plan = MonthlyPlanRules.CreateTemplate("日制测试");
        MonthlyPlanRules.BindDisciple(plan.id, npc.CharacterId);
        return npc;
    }

    private ActiveThreatState PrepareResponseScenario(NPCRuntime npc, int materialCount)
    {
        npc.Data.attack = 300;
        npc.Character.baseAttack = 300;
        VillageState village = PlayerManager.Instance.playerData.founding.village;
        village.population = 100;
        village.relation = 50;
        village.totalLabor = 50;
        village.supportLaborGranted = true;
        ActiveThreatState threat = new ActiveThreatState
        {
            threatId = ExternalThreatRules.QingshiThreatId, status = ExternalThreatStatus.Active,
            activatedDay = 0, nextRaidDay = 1, intelligence = 100, discoveryNotificationEnqueued = true
        };
        PlayerManager.Instance.playerData.founding.externalThreat = threat;
        WarehouseManager warehouse = Add<WarehouseManager>("ResponseWarehouse");
        WarehouseManager.Instance = warehouse;
        warehouse.warehouseData = new WarehouseData
        {
            items = new List<ItemStack> { new ItemStack { itemId = FacilityRules.BasicMaterialId, count = materialCount } }
        };
        return threat;
    }

    private TimeManager AddTime()
    {
        TimeManager time = Add<TimeManager>("WorldTimeTest");
        TimeManager.Instance = time;
        return time;
    }

    private T Add<T>(string name) where T : Component
    {
        GameObject root = new GameObject(name);
        created.Add(root);
        return root.AddComponent<T>();
    }
}
