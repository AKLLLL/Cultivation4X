using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Cultivation4X.WorldMap;
using Newtonsoft.Json;
using NUnit.Framework;
using UnityEngine;

public partial class FirstStageIntegrationTests
{
    private readonly List<Object> created = new List<Object>();
    private PlayerManager player;
    private NPCManager npcs;
    private WarehouseManager warehouse;
    private MissionManager missions;
    private EventManager events;
    private TimeManager time;
    private float speed;
    private int confirmedMonths;
    private int resolvedEvents;

    [SetUp]
    public void SetUp() => ResetScenario();

    [TearDown]
    public void TearDown() => ResetScenario();

    [TestCase("qingmu")]
    [TestCase("chiyang")]
    [TestCase("taixu")]
    public void MinimumFounders_CompleteFirstStageThroughRealDailySettlement(string techniqueId)
    {
        GameState result = RunScenario(techniqueId, 1f);
        Assert.IsTrue(result.sect.founding.completed);
        Assert.AreEqual(techniqueId, result.sect.founding.selectedTechniqueId);
        Assert.IsTrue(result.characters.All(character => character.spiritRoot.quality == SpiritRootQuality.Mixed));
    }

    [Test]
    public void FirstStage_SameCommandsAtSpeedOneAndFourProduceIdenticalGameplayAndRandomState()
    {
        GameState normal = RunScenario("qingmu", 1f);
        GameState fast = RunScenario("qingmu", 4f);
        Assert.AreEqual(normal.currentDay, fast.currentDay);
        Assert.AreEqual(1f, normal.worldTime.selectedSpeed);
        Assert.AreEqual(4f, fast.worldTime.selectedSpeed);
        Assert.AreEqual(normal.worldTime.dayProgress, fast.worldTime.dayProgress);
        Assert.AreEqual(JsonConvert.SerializeObject(normal.characters), JsonConvert.SerializeObject(fast.characters),
            "修炼、任务、伤病与人物经历应只由已结算日期和指令决定");
        Assert.AreEqual(JsonConvert.SerializeObject(normal.sect), JsonConvert.SerializeObject(fast.sect),
            "首阶段里程碑、威胁、村庄、功法与月报应完全一致");
        Assert.AreEqual(JsonConvert.SerializeObject(normal.warehouse), JsonConvert.SerializeObject(fast.warehouse));
        Assert.AreEqual(JsonConvert.SerializeObject(normal.worldMapProgress), JsonConvert.SerializeObject(fast.worldMapProgress));
        Assert.AreEqual(JsonConvert.SerializeObject(normal.activeMissions), JsonConvert.SerializeObject(fast.activeMissions));
        Assert.AreEqual(normal.randomSeed, fast.randomSeed);
        Assert.AreEqual(normal.randomRollCount, fast.randomRollCount);
        Assert.AreEqual(normal.nextInboxSequence, fast.nextInboxSequence);
        Assert.AreEqual(normal.eventGeneratedDay, fast.eventGeneratedDay);
        Assert.AreEqual(normal.eventGeneratedOrdinaryCount, fast.eventGeneratedOrdinaryCount);
        Assert.AreEqual(JsonConvert.SerializeObject(normal.eventHistory), JsonConvert.SerializeObject(fast.eventHistory));
        Assert.AreEqual(JsonConvert.SerializeObject(normal.pendingEvents), JsonConvert.SerializeObject(fast.pendingEvents));
        Assert.AreEqual(JsonConvert.SerializeObject(normal.eventInbox), JsonConvert.SerializeObject(fast.eventInbox));
        Assert.AreEqual(JsonConvert.SerializeObject(normal.unreadDaySettlement), JsonConvert.SerializeObject(fast.unreadDaySettlement));
    }

    [Test]
    public void QingmuDefense_FullStateRestoreExecutesOnceAndReachesFirstMonthReport()
    {
        NPCRuntime[] founders = InitializeScenario("qingmu", 1f, false);
        FoundingState founding = player.playerData.founding;
        Assert.IsTrue(founders.Any(npc => npc.Character.baseAttack > 5));
        Assert.AreEqual(SpiritRootQuality.High, founders[0].Character.spiritRoot.quality,
            "使用固定种子真实生成的首名高灵根候选，不注入成长或战力");

        Mission repair = StartMission("founding_repair_spirit_array", founders[1]);
        for (int help = 0; help < 2; help++)
        {
            Mission mission = StartMission("founding_village_help", founders[2]);
            Assert.AreEqual(0, mission.CultivationCombatPowerContribution,
                "连续帮助者尚未修炼，首次成长应用应留待真实护村验证");
            FinishMission(mission);
        }
        ResolvePendingEvents();
        Assert.AreEqual(MissionState.Completed, repair.State);
        Assert.IsTrue(player.HasFacility(FacilityType.TrainingRoom));
        Assert.AreEqual(50, founding.village.relation);
        Assert.AreEqual(50, founding.village.totalLabor);
        Assert.AreEqual(-1, founding.firstGrowthAppliedDay);
        Assert.AreEqual(3, warehouse.GetItemCount(FacilityRules.BasicMaterialId));

        Mission gather = StartLaborGather();
        int deliveryDay = time.CurrentDay + gather.RemainingDays;
        FinishMission(gather);
        Assert.AreEqual(deliveryDay, founding.firstLaborDeliveryDay);
        Assert.AreEqual(5, warehouse.GetItemCount(FacilityRules.BasicMaterialId));
        ActiveThreatState threat = founding.externalThreat;
        Assert.AreEqual(ExternalThreatStatus.Scheduled, threat.status);
        Assert.AreEqual(deliveryDay + 7, threat.scheduledDay);
        NPCRuntime scout = founders.OrderByDescending(npc => npc.Intelligence).First();
        for (int investigation = 0; investigation < 3; investigation++)
        {
            int intelligenceBefore = threat.intelligence;
            FinishMission(StartMission("qingshi_threat_investigation", scout));
            Assert.Greater(threat.intelligence, intelligenceBefore);
        }
        int warningIntelligence = threat.intelligence;
        while (time.CurrentDay < threat.scheduledDay) AdvanceDay();
        ResolvePendingEvents();
        Assert.AreEqual(ExternalThreatStatus.Active, threat.status);
        Assert.AreEqual(warningIntelligence, threat.intelligence);
        Assert.AreEqual(0, threat.raidCount);
        Assert.AreEqual(-1, founding.firstGrowthAppliedDay);
        Assert.IsFalse(founding.completed);
        Assert.IsTrue(founders.Any(npc => CharacterCapabilityRules.CalculateCultivationCombatPower(npc) > 0));
        CombatResolution preview = ExternalThreatRules.Preview(founders, CombatPlanType.SimpleDefense);
        Assert.NotNull(preview);
        AssertSuccessfulDefense(preview);

        // 同时保留真实在途劳力任务，验证完整恢复确实重建任务及劳力预占。
        Mission ongoingGather = StartLaborGather();
        int responseDay = time.ActiveDay;
        int materialsBefore = warehouse.GetItemCount(FacilityRules.BasicMaterialId);
        int defenseCost = ExternalThreatRules.GetDefinition(threat.threatId).defenseMaterialCost;
        string[] participantIds = founders.Select(npc => npc.CharacterId).ToArray();
        string expectedGrowthFounder = founders.First(npc =>
            CharacterCapabilityRules.CalculateCultivationCombatPower(npc) > 0).CharacterId;
        Assert.IsTrue(ExternalThreatRules.TrySubmitResponse(founders, CombatPlanType.SimpleDefense, out string reason), reason);
        Assert.AreEqual(materialsBefore, warehouse.GetItemCount(FacilityRules.BasicMaterialId));
        Assert.IsNull(threat.resolution);
        foreach (NPCRuntime npc in founders)
        {
            Assert.IsFalse(npc.CanDispatch());
            Assert.IsFalse(missions.CanTriggerMission("founding_village_help", npc, out _));
        }
        time.AdvanceRealtimeSecondsForTesting(7.5f / speed);
        Assert.AreEqual(responseDay - 1, time.CurrentDay);
        Assert.AreEqual(0.25f, time.DayProgress, 0.00001f);
        Assert.AreEqual(materialsBefore, warehouse.GetItemCount(FacilityRules.BasicMaterialId));
        GameState pending = CaptureStateInMemory();
        Assert.AreEqual(1, pending.activeMissions.Count);
        Assert.AreEqual(ongoingGather.RemainingDays, pending.activeMissions.Single().remainingDays);
        Assert.Greater(pending.sect.founding.village.reservedLabor, 0);
        NPCManager previousNpcs = npcs;
        RestoreScenario(pending);

        Assert.AreNotSame(previousNpcs, npcs);
        founders = participantIds.Select(npcs.GetRuntime).ToArray();
        Assert.IsTrue(founders.All(npc => npc != null && npc.Character.IsAlive));
        founding = player.playerData.founding;
        threat = founding.externalThreat;
        Assert.AreEqual(responseDay, time.ActiveDay);
        Assert.AreEqual(0.25f, time.DayProgress, 0.00001f);
        Assert.IsTrue(time.IsPaused, "完整恢复后应先暂停");
        Assert.AreEqual(CombatPlanType.SimpleDefense, threat.selectedPlan);
        Assert.AreEqual(responseDay, threat.responseDay);
        CollectionAssert.AreEqual(participantIds, threat.selectedCharacterIds);
        Assert.AreEqual(materialsBefore, warehouse.GetItemCount(FacilityRules.BasicMaterialId));
        Assert.AreEqual(JsonConvert.SerializeObject(pending.activeMissions),
            JsonConvert.SerializeObject(missions.GetActiveMissions().Select(mission => mission.ToSaveData()).ToList()));
        Assert.AreEqual(pending.sect.founding.village.reservedLabor, founding.village.reservedLabor);
        Assert.AreEqual(pending.randomSeed, events.RandomSeed);
        Assert.AreEqual(pending.randomRollCount, events.RandomRollCount);
        Assert.AreEqual(JsonConvert.SerializeObject(pending.eventHistory), JsonConvert.SerializeObject(events.GetHistory()));
        Assert.AreEqual(JsonConvert.SerializeObject(pending.eventInbox), JsonConvert.SerializeObject(events.GetInbox()));
        Assert.AreEqual(pending.activeEventEntryId, events.ActiveEventEntryId);
        Assert.AreEqual(pending.unreadDaySettlement.day, time.UnreadDaySettlement.day);
        foreach (NPCRuntime npc in founders)
        {
            Assert.IsTrue(ExternalThreatRules.IsReservedForResponse(npc.CharacterId, responseDay));
            Assert.IsFalse(npc.CanDispatch());
            Assert.IsFalse(missions.CanTriggerMission("founding_village_help", npc, out _));
            Assert.AreEqual(DiscipleActivityKind.ThreatResponse, DiscipleCurrentStateBuilder.Build(npc).actualActivity);
        }

        Dictionary<string, float> naqiBefore = founders.ToDictionary(npc => npc.CharacterId, npc => npc.Character.naqiProgress);
        Dictionary<string, int> layerBefore = founders.ToDictionary(npc => npc.CharacterId, npc => npc.RealmLayer);
        Dictionary<string, int> trainingBefore = player.playerData.growthFeedback.currentStats
            .ToDictionary(stats => stats.discipleId, stats => stats.actualTrainingDays);
        int responseSummaries = 0;
        int monthEnds = 0;
        time.OnDayEnded += summary =>
        {
            if (summary.discipleResults.Any(result => result.actualActivity == DiscipleActivityKind.ThreatResponse))
                responseSummaries++;
        };
        time.OnMonthEnded += _ => monthEnds++;
        AdvanceDay();
        Assert.AreEqual(responseDay, time.CurrentDay);
        Assert.AreEqual(materialsBefore - defenseCost, warehouse.GetItemCount(FacilityRules.BasicMaterialId));
        Assert.AreEqual(ExternalThreatStatus.Resolved, threat.status);
        Assert.AreEqual(-1, threat.responseDay);
        Assert.IsEmpty(threat.selectedCharacterIds);
        Assert.NotNull(threat.resolution);
        Assert.AreEqual(CombatPlanType.SimpleDefense, threat.resolution.plan);
        Assert.AreEqual(responseDay, threat.resolution.day);
        CollectionAssert.AreEqual(participantIds, threat.resolution.participantIds);
        AssertSuccessfulDefense(threat.resolution.combat);
        Assert.AreEqual(preview.resultTier, threat.resolution.combat.resultTier);
        Assert.AreEqual(0, threat.raidCount);
        Assert.AreEqual(responseDay, founding.firstGrowthAppliedDay);
        Assert.AreEqual(expectedGrowthFounder, founding.firstGrowthAppliedCharacterId);
        Assert.IsTrue(founding.completed);
        Assert.AreEqual(FoundingStage.Completed, founding.stage);
        Assert.GreaterOrEqual(founding.village.relation, 50);
        Assert.GreaterOrEqual(founding.village.totalLabor, 10);
        foreach (NPCRuntime npc in founders)
        {
            DiscipleDayResult result = time.UnreadDaySettlement.discipleResults.Single(item => item.discipleId == npc.CharacterId);
            Assert.AreEqual(MonthlyActivityType.Training, result.scheduledActivity);
            Assert.AreEqual(DiscipleActivityKind.ThreatResponse, result.actualActivity);
            Assert.IsTrue(result.executed);
            Assert.AreEqual(0f, result.naqiGain);
            Assert.AreEqual(naqiBefore[npc.CharacterId], npc.Character.naqiProgress);
            Assert.AreEqual(layerBefore[npc.CharacterId], npc.RealmLayer);
            DiscipleMonthlyStats stats = player.playerData.growthFeedback.currentStats.Single(item => item.discipleId == npc.CharacterId);
            Assert.AreEqual(trainingBefore[npc.CharacterId], stats.actualTrainingDays);
            Assert.AreEqual(1, stats.threatResponseDays);
        }
        string resolvedBattle = JsonConvert.SerializeObject(threat.resolution);
        Assert.AreEqual(1, time.UnreadDaySettlement.newEventTitles.Count(title => title == threat.resolution.narrative));
        AdvanceDay();
        Assert.AreEqual(materialsBefore - defenseCost, warehouse.GetItemCount(FacilityRules.BasicMaterialId),
            "后一天不重复扣防御费；恢复的采集任务此时仍未完工");
        Assert.IsTrue(time.UnreadDaySettlement.discipleResults.All(result => result.actualActivity != DiscipleActivityKind.ThreatResponse));
        while (time.CurrentDay < 31) AdvanceDay();
        ResolvePendingEvents();
        Assert.AreEqual(31, time.CurrentDay);
        Assert.AreEqual(1, responseSummaries);
        Assert.AreEqual(1, monthEnds);
        Assert.AreEqual(1, confirmedMonths);
        Assert.IsEmpty(missions.GetActiveMissions());
        Assert.AreEqual(0, founding.village.reservedLabor);
        Assert.AreEqual(resolvedBattle, JsonConvert.SerializeObject(threat.resolution));
        Assert.AreEqual(responseDay, founding.firstGrowthAppliedDay);
        Assert.AreEqual(expectedGrowthFounder, founding.firstGrowthAppliedCharacterId);
        Assert.IsTrue(founding.completed);
        SectMonthlyReport report = player.playerData.growthFeedback.reports.Single();
        Assert.AreEqual(1, report.startDay);
        Assert.AreEqual(30, report.endDay);
        Assert.AreEqual(3, report.disciples.Count);
        foreach (DiscipleMonthlyStats stats in report.disciples)
        {
            Assert.AreEqual(30, stats.settledDays);
            Assert.AreEqual(1, stats.threatResponseDays);
            Assert.AreEqual(30, stats.actualTrainingDays + stats.actualSectDutyDays + stats.actualFreeDays +
                stats.missionDays + stats.recoveryDays + stats.threatResponseDays);
        }
        Assert.AreEqual(3, player.playerData.growthFeedback.currentStats.Count);
        Assert.IsTrue(player.playerData.growthFeedback.currentStats.All(stats =>
            stats.monthIndex == 2 && stats.firstDay == 31 && stats.settledDays == 1 && stats.threatResponseDays == 0));
        player.EvaluateFoundingCompletion();
        player.EvaluateFoundingCompletion();
        Assert.AreSame(report, GrowthFeedbackRules.LatestReport(player.playerData));
        GameState completed = CaptureStateInMemory();
        Assert.AreEqual(1, completed.sect.growthFeedback.reports.Count);
        Assert.AreEqual(resolvedBattle, JsonConvert.SerializeObject(completed.sect.founding.externalThreat.resolution));
    }

    private static void AssertSuccessfulDefense(CombatResolution combat)
    {
        Assert.NotNull(combat);
        Assert.That(combat.resultTier, Is.EqualTo(CombatResultTier.PerfectVictory)
            .Or.EqualTo(CombatResultTier.Victory).Or.EqualTo(CombatResultTier.CostlyVictory),
            "Resolved不足以证明护村成功，必须取得实际胜利或惨胜");
    }

    private void CreateRuntimeManagers()
    {
        PlayerManager.Instance = player = Add<PlayerManager>("FirstStagePlayer");
        WarehouseManager.Instance = warehouse = Add<WarehouseManager>("FirstStageWarehouse");
        NPCManager.Instance = npcs = Add<NPCManager>("FirstStageNpcs");
        RewardManager.Instance = Add<RewardManager>("FirstStageRewards");
        MissionManager.Instance = missions = Add<MissionManager>("FirstStageMissions");
        TimeManager.Instance = time = Add<TimeManager>("FirstStageTime");
        TraitDatabase traits = Add<TraitDatabase>("FirstStageTraits");
        typeof(TraitDatabase).GetProperty("Instance").SetValue(null, traits);
        // TraitDatabase 当前仅在 Awake 中加载配置；EditMode 只填充同一配置字典，避免持久化场景对象。
        Dictionary<string, TraitDefinition> loadedTraits = (Dictionary<string, TraitDefinition>)typeof(TraitDatabase)
            .GetField("traits", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(traits);
        loadedTraits.Clear();
        foreach (TextAsset file in Resources.LoadAll<TextAsset>("Configs/Traits"))
            foreach (TraitDefinition trait in JsonConvert.DeserializeObject<List<TraitDefinition>>(file.text))
            {
                Assert.NotNull(trait);
                Assert.IsFalse(string.IsNullOrWhiteSpace(trait.id));
                Assert.IsFalse(loadedTraits.ContainsKey(trait.id), "重复特质配置：" + trait.id);
                loadedTraits.Add(trait.id, trait);
            }
        Assert.NotNull(traits.Get("cautious"), "全链测试必须加载真实特质配置");
        events = Add<EventManager>("FirstStageEvents");
        typeof(EventManager).GetProperty("Instance").SetValue(null, events);
        events.LoadDefinitions();
        DiscipleDecisionManager decisions = Add<DiscipleDecisionManager>("FirstStageDecisions");
        typeof(DiscipleDecisionManager).GetProperty("Instance").SetValue(null, decisions);
        Assert.IsNull(SaveManager.Instance, "集成测试不得启用会写入用户磁盘的存档单例");
    }

    private NPCRuntime[] InitializeScenario(string techniqueId, float selectedSpeed, bool minimumFounders,
        bool chooseProductionSite = false)
    {
        ResetScenario();
        speed = selectedSpeed;
        CreateRuntimeManagers();
        time.ResetForNewGame();
        time.RestoreWorldTime(new WorldTimeSaveData { selectedSpeed = speed });
        player.InitializeNewFoundingGame(109);
        FoundingState founding = player.playerData.founding;
        // 合法候选下界，仅在玩家确认选择之前设置；之后不注入成长、物资或剧情状态。
        foreach (FounderCandidateData candidate in founding.candidates.Where(_ => minimumFounders))
        {
            candidate.attack = candidate.intelligence = candidate.agility = candidate.physique = 5;
            candidate.comprehension = candidate.combatComprehension = 5;
            candidate.spiritRoot.quality = SpiritRootQuality.Mixed;
        }
        Assert.IsTrue(player.ConfirmFounderSelection(founding.candidates.Take(3).Select(item => item.candidateId), out string reason), reason);
        foreach (NPCRuntime npc in npcs.GetAllNPC()) if (npc.Data != null) created.Add(npc.Data);
        Assert.IsTrue(player.SelectFoundingTechnique(techniqueId, out reason), reason);
        Assert.IsTrue(player.ConfirmSectFounding("青石试炼宗", out reason), reason);
        int site = chooseProductionSite
            ? WorldMapSession.Current.cells.Where(cell => cell.isBuildable)
                .OrderByDescending(cell => WorldMapSession.Current.GetNeighborIndices(cell.index).Count(index =>
                    WorldMapSession.Current.cells[index].isBuildable &&
                    !WorldMapSession.Progress.mapSites.Any(content => content.cellIndex == index) &&
                    !WorldMapSession.Progress.resourceNodes.Any(node => node.cellIndex == index)))
                .ThenBy(cell => cell.index).First().index
            : WorldMapSession.Current.cells.First(cell => cell.isBuildable).index;
        Assert.IsTrue(player.ConfirmWorldSite(site, out reason), reason);
        missions.LoadMissionsFromJson();
        Assert.IsFalse(founding.completed);
        Assert.AreEqual(-1, founding.firstLaborDeliveryDay);
        Assert.AreEqual(-1, founding.firstGrowthAppliedDay);
        Assert.AreEqual(5, warehouse.GetItemCount(FacilityRules.BasicMaterialId));
        Assert.IsFalse(player.HasFacility(FacilityType.TrainingRoom));

        NPCRuntime[] founders = npcs.GetAllNPC().OrderBy(npc => npc.CharacterId).ToArray();
        Assert.AreEqual(3, founders.Length);
        if (minimumFounders)
            Assert.IsTrue(founders.All(npc => npc.Character.baseAttack == 5 && npc.Character.baseIntelligence == 5 &&
                npc.Character.baseAgility == 5 && npc.Character.basePhysique == 5 &&
                npc.Character.baseComprehension == 5 && npc.Character.baseCombatComprehension == 5));
        Assert.IsTrue(founders.All(npc => npc.CombatPower >= 50), "保留真实性格提供的属性修正");
        MonthlyPlanTemplate training = MonthlyPlanRules.CreateTemplate("初创修炼计划");
        Assert.NotNull(training);
        training.id = "first_stage_training"; // 固定测试指令的标识，便于比较完整存档快照。
        MonthlyPlanRules.Fill(training, MonthlyActivityType.Training);
        foreach (NPCRuntime npc in founders) Assert.IsTrue(MonthlyPlanRules.BindDisciple(training.id, npc.CharacterId));
        return founders;
    }

    private GameState RunScenario(string techniqueId, float selectedSpeed)
    {
        NPCRuntime[] founders = InitializeScenario(techniqueId, selectedSpeed, true);
        FoundingState founding = player.playerData.founding;

        Mission firstHelp = StartMission("founding_village_help", founders[2]);
        Assert.AreEqual(0, firstHelp.CultivationCombatPowerContribution);
        FinishMission(firstHelp);
        ResolvePendingEvents();
        Assert.AreEqual(30, founding.village.relation, "首次帮助与真实事件的改良农具选项合计建立初步信任");
        Assert.AreEqual(-1, founding.firstGrowthAppliedDay);
        // 最弱灵根允许花更多时间修炼；必须由实际日结取得正战力贡献再派遣。
        while (CharacterCapabilityRules.CalculateCultivationCombatPower(founders[0]) <= 0)
        {
            Assert.Less(time.CurrentDay, 30, "最低属性应能在首月取得首次可应用的修炼成长");
            AdvanceDay();
        }
        Mission grownHelp = StartMission("founding_village_help", founders[0]);
        Assert.Greater(grownHelp.CultivationCombatPowerContribution, 0);
        FinishMission(grownHelp);
        Assert.AreEqual(time.CurrentDay, founding.firstGrowthAppliedDay);
        Assert.AreEqual(founders[0].CharacterId, founding.firstGrowthAppliedCharacterId);
        Assert.AreEqual(50, founding.village.relation);
        Assert.GreaterOrEqual(founding.village.totalLabor, 10);
        Assert.AreEqual(ExternalThreatStatus.None, founding.externalThreat.status,
            "合作与成长仍不能替代实际物资交付");

        ResolvePendingEvents();
        Assert.IsTrue(missions.CanTriggerLaborMission("founding_labor_gather", out string reason), reason);
        missions.TriggerLaborMission("founding_labor_gather");
        Mission gather = missions.GetActiveMissions().Single(mission => mission.Data.id == "founding_labor_gather");
        Mission repair = StartMission("founding_repair_spirit_array", founders[2]);
        int expectedDeliveryDay = time.CurrentDay + gather.RemainingDays;
        FinishMission(gather);
        Assert.AreEqual(MissionState.Completed, repair.State);
        Assert.AreEqual(expectedDeliveryDay, founding.firstLaborDeliveryDay);
        Assert.IsTrue(player.HasFacility(FacilityType.TrainingRoom));
        Assert.AreEqual(5, warehouse.GetItemCount(FacilityRules.BasicMaterialId),
            "初始五份材料，修复消耗两份，村民实际交付两份");
        Assert.AreEqual(0, founding.village.reservedLabor);
        ActiveThreatState threat = founding.externalThreat;
        Assert.AreEqual(ExternalThreatStatus.Scheduled, threat.status);
        Assert.AreEqual(founding.firstLaborDeliveryDay + 7, threat.scheduledDay);
        ResolvePendingEvents();
        Assert.IsTrue(events.GetHistory().Any(record => record.eventId == "qingshi_threat_discovered"));
        Assert.IsFalse(founding.completed);

        for (int investigation = 0; investigation < 3; investigation++)
        {
            int intelligenceBefore = threat.intelligence;
            Assert.AreEqual(ExternalThreatStatus.Scheduled, threat.status);
            FinishMission(StartMission("qingshi_threat_investigation", founders[2]));
            Assert.Greater(threat.intelligence, intelligenceBefore);
        }
        int warningIntelligence = threat.intelligence;
        while (time.CurrentDay < threat.scheduledDay) AdvanceDay();
        Assert.AreEqual(ExternalThreatStatus.Active, threat.status);
        Assert.AreEqual(warningIntelligence, threat.intelligence, "进入兽群逼近阶段保留预警期调查成果");
        Assert.AreEqual(0, threat.raidCount);
        ResolvePendingEvents();
        int responseDay = time.ActiveDay;
        int materialsBeforeRetreat = warehouse.GetItemCount(FacilityRules.BasicMaterialId);
        Assert.IsTrue(ExternalThreatRules.TrySubmitResponse(null, CombatPlanType.RetreatToCave, out reason), reason);
        Assert.AreEqual(ExternalThreatStatus.Active, threat.status, "提交退守仍等待当日统一结算");
        Assert.AreEqual(responseDay, threat.responseDay);
        AdvanceDay();
        Assert.AreEqual(ExternalThreatStatus.Resolved, threat.status);
        Assert.AreEqual(responseDay, threat.resolution.day);
        Assert.AreEqual(CombatPlanType.RetreatToCave, threat.resolution.plan);
        Assert.AreEqual(-20, threat.resolution.relationChange);
        Assert.AreEqual(-20, threat.resolution.laborChange);
        Assert.AreEqual(30, founding.village.relation);
        Assert.AreEqual(materialsBeforeRetreat, warehouse.GetItemCount(FacilityRules.BasicMaterialId));
        Assert.IsFalse(founding.completed, "退守虽然结束威胁，村庄关系尚未恢复，不能提前完成");

        int laborAfterRetreat = founding.village.totalLabor;
        FinishMission(StartMission("founding_village_help", founders[0]));
        Assert.AreEqual(50, founding.village.relation);
        Assert.Greater(founding.village.totalLabor, laborAfterRetreat);
        Assert.IsTrue(founding.completed);
        Assert.AreEqual(FoundingStage.Completed, founding.stage);
        Assert.IsTrue(founders.All(npc => npc.Character.IsAlive));
        while (time.CurrentDay < 31) AdvanceDay();
        ResolvePendingEvents();
        Assert.Less(time.CurrentDay, 60, "最低属性闭环应能在第二个月结束前完成");
        Assert.AreEqual(1, confirmedMonths);
        Assert.Greater(resolvedEvents, 0);
        Assert.Greater(events.RandomRollCount, 0);
        Assert.IsEmpty(events.GetInbox());
        Assert.IsEmpty(missions.GetActiveMissions());
        SectGrowthFeedbackState feedback = player.playerData.growthFeedback;
        Assert.AreEqual(1, feedback.reports.Count);
        SectMonthlyReport firstMonth = feedback.reports.Single();
        Assert.AreEqual(1, firstMonth.startDay);
        Assert.AreEqual(30, firstMonth.endDay);
        Assert.AreEqual(3, firstMonth.disciples.Count);
        foreach (DiscipleMonthlyStats stats in firstMonth.disciples)
        {
            Assert.AreEqual(30, stats.settledDays);
            Assert.AreEqual(30, stats.actualTrainingDays + stats.actualSectDutyDays + stats.actualFreeDays +
                stats.missionDays + stats.recoveryDays + stats.threatResponseDays);
        }
        Assert.AreEqual(3, feedback.currentStats.Count);
        Assert.IsTrue(feedback.currentStats.All(stats => stats.monthIndex == 2 && stats.firstDay == 31 &&
            stats.settledDays == time.CurrentDay - 30));
        Assert.AreEqual(time.CurrentDay, feedback.lastProcessedDay);
        return CaptureStateInMemory();
    }

    private GameState CaptureStateInMemory()
    {
        Assert.IsNull(SaveManager.Instance);
        SaveManager capture = Add<SaveManager>("FirstStageCapture");
        // CaptureState无需存档单例；立刻解除注册，保证任何后续玩法入口都不能写用户磁盘。
        typeof(SaveManager).GetProperty("Instance").SetValue(null, null);
        try
        {
            GameState result = JsonConvert.DeserializeObject<GameState>(JsonConvert.SerializeObject(capture.CaptureState()));
            Assert.AreEqual(SaveDataVersion.Current, result.version);
            Assert.DoesNotThrow(() => SaveManager.ValidateWorldMapState(result));
            return result;
        }
        finally
        {
            Object.DestroyImmediate(capture.gameObject);
            typeof(SaveManager).GetProperty("Instance").SetValue(null, null);
        }
    }

    private void RestoreScenario(GameState snapshot)
    {
        // 先复制完整保存结构再销毁旧环境；期望快照不与恢复后的可变对象共享引用。
        GameState state = JsonConvert.DeserializeObject<GameState>(JsonConvert.SerializeObject(snapshot));
        Assert.AreEqual(SaveDataVersion.Current, state.version);
        Assert.DoesNotThrow(() => SaveManager.ValidateWorldMapState(state));
        SaveManager.MigrateState(state);
        ResetScenario();
        speed = state.worldTime.selectedSpeed;
        CreateRuntimeManagers();
        missions.LoadMissionsFromJson();
        // 与生产Load保持相同恢复顺序，使用各系统现有公开入口，无磁盘读写。
        time.RestoreDay(state.currentDay);
        player.playerData = state.sect;
        WorldMapSession.Set(state.worldMap, state.worldMapProgress);
        warehouse.warehouseData = state.warehouse;
        warehouse.NormalizeItems();
        npcs.RestoreCharacters(state.characters);
        foreach (NPCRuntime npc in npcs.GetAllNPC()) if (npc.Data != null) created.Add(npc.Data);
        missions.RestoreMissions(state.activeMissions);
        player.ReconcileReservedLabor(missions.GetActiveMissions());
        missions.RestoreDailyCandidates(state.missionCandidateDay < 0 ? state.currentDay : state.missionCandidateDay,
            state.dailyMissionCandidateIds);
        events.RestoreState(state.eventHistory, state.pendingEvents, state.randomSeed, state.randomRollCount,
            state.eventInbox, state.activeEventEntryId, state.nextInboxSequence,
            state.eventGeneratedDay, state.eventGeneratedOrdinaryCount);
        time.RestoreWorldTime(state.worldTime);
        time.RestoreUnreadSettlement(state.unreadDaySettlement);
        Assert.IsNull(SaveManager.Instance);
    }

    private Mission StartLaborGather()
    {
        Assert.IsNull(SaveManager.Instance);
        ResolvePendingEvents();
        Assert.IsTrue(missions.CanTriggerLaborMission("founding_labor_gather", out string reason), reason);
        missions.TriggerLaborMission("founding_labor_gather");
        return missions.GetActiveMissions().Single(mission => mission.Data.id == "founding_labor_gather");
    }

    private Mission StartMission(string missionId, NPCRuntime actor)
    {
        Assert.IsNull(SaveManager.Instance);
        ResolvePendingEvents();
        Assert.IsTrue(missions.CanTriggerMission(missionId, actor, out string reason), reason);
        missions.TriggerMission(missionId, actor);
        Assert.NotNull(actor.CurrentMission);
        Assert.AreEqual(missionId, actor.CurrentMission.Data.id);
        return actor.CurrentMission;
    }

    private void FinishMission(Mission mission)
    {
        int deadline = time.CurrentDay + mission.RemainingDays + 1;
        while (mission.State == MissionState.Active)
        {
            Assert.Less(time.CurrentDay, deadline, mission.Data.id);
            AdvanceDay();
        }
        Assert.AreEqual(MissionState.Completed, mission.State, mission.Data.id);
    }

    private void AdvanceDay()
    {
        Assert.IsNull(SaveManager.Instance);
        ResolvePendingEvents();
        int before = time.CurrentDay;
        if ((time.PauseReasons & PauseReason.MonthEnd) != 0)
        {
            Assert.AreEqual(0, before % 30);
            Assert.IsTrue(time.UnreadDaySettlement.isMonthEnd);
            time.AdvanceRealtimeSecondsForTesting(30f / speed);
            Assert.AreEqual(before, time.CurrentDay, "测试推进同样不能越过未确认月结");
            time.MarkSettlementRead();
            confirmedMonths++;
        }
        float initialProgress = time.DayProgress;
        float halfRemainingSeconds = (1f - initialProgress) * 15f / speed;
        time.AdvanceRealtimeSecondsForTesting(halfRemainingSeconds);
        Assert.AreEqual(before, time.CurrentDay);
        Assert.AreEqual((1f + initialProgress) / 2f, time.DayProgress, 0.00001f);
        time.AdvanceRealtimeSecondsForTesting(halfRemainingSeconds);
        Assert.IsFalse(time.HasSettlementFailed);
        Assert.AreEqual(before + 1, time.CurrentDay);
        Assert.AreEqual(0f, time.DayProgress);
        Assert.AreEqual(before + 1, time.UnreadDaySettlement.day);
        if (time.CurrentDay == 30)
        {
            Assert.IsTrue((time.PauseReasons & PauseReason.MonthEnd) != 0);
            Assert.AreEqual(31, time.ActiveDay);
            Assert.AreEqual(2, time.CurrentDateTime.month);
            Assert.AreEqual(1, time.CurrentDateTime.day);
        }
    }

    private void ResolvePendingEvents()
    {
        Assert.IsNull(SaveManager.Instance);
        int guard = 0;
        while (events.GetInbox().Count > 0)
        {
            Assert.Less(guard++, 20, "事件必须通过有效选择逐条解决");
            int beforeDay = time.CurrentDay;
            time.AdvanceRealtimeSecondsForTesting(30f / speed);
            Assert.AreEqual(beforeDay, time.CurrentDay, "未选择事件应暂停自动时间");
            Assert.IsTrue(events.OpenInboxEntry(events.GetInbox()[0].entryId));
            EventDefinition definition = events.GetActiveEvent().Definition;
            string preferred = definition.id == "founding_village_milestone" ? "teach_tools" : definition.defaultOptionId;
            EventOptionDefinition option = definition.options.OrderBy(item => item.id == preferred ? 0 : 1)
                .FirstOrDefault(item => events.IsOptionAvailable(item.id, out _) && CanResolveWithoutCasualties(item));
            Assert.NotNull(option, definition.id + " 应提供当前可执行且保全弟子的选择");
            int previousHistory = events.GetHistory().Count;
            Assert.IsTrue(events.ChooseOption(option.id), definition.id + ":" + option.id);
            Assert.AreEqual(previousHistory + 1, events.GetHistory().Count);
            resolvedEvents++;
        }
        Assert.IsNull(events.GetActiveEvent());
        Assert.IsEmpty(missions.GetWaitingNodeMissions(), "该路线任务配置不含选择节点；不得静默清理待选任务");
    }

    private bool CanResolveWithoutCasualties(EventOptionDefinition option) => option.outcomes != null &&
        option.outcomes.Count > 0 && option.outcomes.All(outcome => outcome.effects == null ||
            outcome.effects.All(effect => effect.type != EventEffectType.Kill && effect.type != EventEffectType.Injure &&
                effect.type != EventEffectType.PermanentTrauma && effect.type != EventEffectType.Recruit &&
                !(effect.type == EventEffectType.AddItem && effect.amount < 0) &&
                (effect.type != EventEffectType.RemoveItem || warehouse.HasItem(effect.value, effect.amount))));

    private T Add<T>(string name) where T : Component
    {
        GameObject root = new GameObject(name);
        created.Add(root);
        return root.AddComponent<T>();
    }

    private void ResetScenario()
    {
        foreach (Object item in created) if (item != null) Object.DestroyImmediate(item);
        created.Clear();
        PlayerManager.Instance = null;
        NPCManager.Instance = null;
        MissionManager.Instance = null;
        WarehouseManager.Instance = null;
        ItemDatabase.Instance = null;
        RewardManager.Instance = null;
        TimeManager.Instance = null;
        typeof(EventManager).GetProperty("Instance").SetValue(null, null);
        typeof(SaveManager).GetProperty("Instance").SetValue(null, null);
        typeof(DiscipleDecisionManager).GetProperty("Instance").SetValue(null, null);
        typeof(TraitDatabase).GetProperty("Instance").SetValue(null, null);
        ExternalThreatRules.ResetForTests();
        WorldMapSession.Clear();
        FoundingRules.ResetCatalogForTests();
        confirmedMonths = 0;
        resolvedEvents = 0;
    }
}
