using System.Collections.Generic;
using System.Linq;
using Cultivation4X.WorldMap;
using NUnit.Framework;
using UnityEngine;

public class ActionOccupancyTests
{
    private static SectFunctionalZoneDefinition Qingling => SectFunctionalZoneCatalog.Get(SectFunctionalZoneCatalog.DefaultDefinitionId);
    private readonly List<Object> created = new List<Object>();
    private TimeManager time;
    private NPCManager npcs;
    private PlayerManager player;

    [SetUp]
    public void SetUp()
    {
        ClearStatics();
        WorldMapSession.Clear();
        DiscipleAIConfigLoader.ResetForTests();
        time = Add<TimeManager>("OccupationTime");
        TimeManager.Instance = time;
        player = Add<PlayerManager>("OccupationPlayer");
        PlayerManager.Instance = player;
        player.playerData = new PlayerData
        {
            founding = new FoundingState
            {
                initialized = true, sectCreated = true, stage = FoundingStage.Cave,
                village = new VillageState(), externalThreat = new ActiveThreatState()
            }
        };
        npcs = Add<NPCManager>("OccupationNpcs");
        NPCManager.Instance = npcs;
        MissionManager.Instance = Add<MissionManager>("OccupationMissions");
        WarehouseManager.Instance = Add<WarehouseManager>("OccupationWarehouse");
        RewardManager.Instance = Add<RewardManager>("OccupationRewards");
    }

    [TearDown]
    public void TearDown()
    {
        foreach (Object item in created) if (item != null) Object.DestroyImmediate(item);
        created.Clear();
        ClearStatics();
        WorldMapSession.Clear();
        DiscipleAIConfigLoader.ResetForTests();
    }

    [TestCase(MissionState.Active)]
    [TestCase(MissionState.WaitingNode)]
    public void MissionOccupationIsSharedByDispatchScheduleAndCurrentState(MissionState state)
    {
        NPCRuntime npc = CreateDisciples(1, MonthlyActivityType.Training)[0];
        Mission mission = RestoreMission(npc, state, 2);

        ActionOccupancyResult result = ActionOccupancyRules.Query(npc, 1);
        Assert.AreEqual(ActionOccupancyKind.Mission, result.Kind);
        Assert.AreSame(mission, result.Mission);
        Assert.IsFalse(npc.CanDispatch());
        Assert.IsTrue(time.GetSchedule(npc.CharacterId).missionOccupied);
        Assert.AreEqual(mission.Data.id, time.GetSchedule(npc.CharacterId).segments[0].actionId);
        Assert.AreEqual(DiscipleActivityKind.Mission, DiscipleCurrentStateBuilder.Build(npc).actualActivity);
    }

    [Test]
    public void AwaitingRewardReleasesLiveOccupationButDoesNotRewriteCapturedDay()
    {
        NPCRuntime npc = CreateDisciples(1, MonthlyActivityType.Training)[0];
        Mission mission = RestoreMission(npc, MissionState.Active, 1);
        DayOccupationSnapshot snapshot = ActionOccupancyRules.Capture(npc, 1);
        mission.WaitForReward();
        npcs.Recover(npc);

        Assert.AreEqual(ActionOccupancyKind.None, ActionOccupancyRules.Query(npc, 1).Kind);
        Assert.IsTrue(npc.CanDispatch());
        Assert.AreEqual(ActionOccupancyKind.Mission, ActionOccupancyRules.Query(npc, 1, snapshot).Kind);
        Assert.IsTrue(ActionOccupancyRules.Query(npc, 2, snapshot).CanDispatch,
            "D日完成或待领奖不能把D+1仍锁作原任务日");
        Assert.IsFalse(time.GetSchedule(npc.CharacterId).missionOccupied);
    }

    [TestCase(MonthlyActivityType.Training)]
    [TestCase(MonthlyActivityType.SectDuty)]
    public void FinishingMissionConsumesItsDayWithoutExtraPlannedWork(MonthlyActivityType planned)
    {
        NPCRuntime npc = CreateDisciples(1, planned)[0];
        Mission mission = RestoreMission(npc, MissionState.Active, 1);
        MissionManager.Instance.AddActiveMission(mission);

        time.AdvanceOneDayForTesting();

        Assert.AreEqual(1, time.CurrentDay);
        Assert.AreEqual(MissionState.Completed, mission.State);
        DiscipleDayResult result = time.UnreadDaySettlement.discipleResults.Single();
        Assert.AreEqual(planned, result.scheduledActivity);
        Assert.AreEqual(DiscipleActivityKind.Mission, result.actualActivity);
        Assert.AreEqual(0f, result.naqiGain);
        DiscipleMonthlyStats stats = player.playerData.growthFeedback.currentStats.Single();
        Assert.AreEqual(1, stats.missionDays);
        Assert.AreEqual(0, stats.actualTrainingDays + stats.actualSectDutyDays);
    }

    [Test]
    public void LastRecoveryDayRemainsRecoveryAndNextDayUsesLiveState()
    {
        NPCRuntime npc = CreateDisciples(1, MonthlyActivityType.Training)[0];
        npcs.Injured(npc, 1);
        Assert.AreEqual("recovery", time.GetSchedule(npc.CharacterId).segments[0].actionId);

        time.AdvanceOneDayForTesting();

        Assert.AreEqual(HealthState.Healthy, npc.Health);
        Assert.AreEqual(NPCState.Idle, npc.State);
        Assert.AreEqual(DiscipleActivityKind.Recovery, time.UnreadDaySettlement.discipleResults.Single().actualActivity);
        Assert.AreEqual(0f, npc.Character.naqiProgress);
        Assert.AreEqual(1, player.playerData.growthFeedback.currentStats.Single().recoveryDays);
        Assert.AreEqual(DiscipleActivityKind.Training, DiscipleCurrentStateBuilder.Build(npc).actualActivity);
        Assert.IsNull(time.GetLockedOccupationSnapshot(npc.CharacterId, 1));

        time.AdvanceOneDayForTesting();
        Assert.AreEqual(DiscipleActivityKind.Training, time.UnreadDaySettlement.discipleResults.Single().actualActivity);
    }

    [Test]
    public void LightInjuryDuringMissionKeepsMissionExecution()
    {
        NPCRuntime npc = CreateDisciples(1, MonthlyActivityType.Training)[0];
        Mission mission = RestoreMission(npc, MissionState.Active, 2);
        MissionManager.Instance.AddActiveMission(mission);
        npcs.Injured(npc, 2);

        Assert.AreSame(mission, npc.CurrentMission);
        Assert.AreEqual(NPCState.Busy, npc.State);
        Assert.AreEqual(ActionOccupancyKind.Mission, ActionOccupancyRules.Query(npc, 1).Kind);
        time.AdvanceOneDayForTesting();

        Assert.AreEqual(MissionState.Active, mission.State);
        Assert.AreEqual(1, mission.RemainingDays);
        Assert.AreEqual(DiscipleActivityKind.Mission, time.UnreadDaySettlement.discipleResults.Single().actualActivity);
        Assert.AreEqual(0f, npc.Character.naqiProgress);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void DayEndAutonomyStartsNextDayAfterMissionOrRecoveryFinishes(bool recovering)
    {
        NPCRuntime npc = CreateDisciples(1, MonthlyActivityType.Training)[0];
        MonthlyPlanTemplate plan = player.playerData.monthlyPlanTemplates.Single();
        for (int index = 1; index < plan.days.Count; index++) plan.days[index] = MonthlyActivityType.Free;
        MissionManager.Instance.LoadMissionsFromJson();
        DiscipleDecisionManager decisions = Add<DiscipleDecisionManager>("OccupationDecisions");
        typeof(DiscipleDecisionManager).GetProperty("Instance").SetValue(null, decisions);
        DiscipleAIDebug.EnableLog = false;
        Mission original = null;
        if (recovering)
        {
            npcs.Injured(npc, 1);
        }
        else
        {
            original = RestoreMission(npc, MissionState.Active, 1);
            MissionManager.Instance.AddActiveMission(original);
        }

        time.AdvanceOneDayForTesting();

        Assert.AreEqual(1, time.CurrentDay);
        Assert.IsFalse(time.HasSettlementFailed);
        Assert.AreEqual(HealthState.Healthy, npc.Health);
        if (original != null) Assert.AreEqual(MissionState.Completed, original.State);
        DiscipleDayResult result = time.UnreadDaySettlement.discipleResults.Single();
        Assert.AreEqual(recovering ? DiscipleActivityKind.Recovery : DiscipleActivityKind.Mission,
            result.actualActivity);
        Assert.AreEqual(0f, result.naqiGain);
        Assert.AreEqual(0f, npc.Character.naqiProgress, "任务完成或休养归零日不能补发原计划修炼");
        Mission next = npc.CurrentMission;
        Assert.IsNotNull(next, "日末自主决策须读取D+1现场，不能被D日已完成的占用快照挡住");
        Assert.IsTrue(MissionManager.IsAutonomousMission(next.Data));
        Assert.AreEqual(MissionState.Active, next.State);
        Assert.AreEqual(0, next.ElapsedDays, "日末安排的自主任务从D+1工作，不能再消费D");
        Assert.AreEqual(next.Data.needDays, next.RemainingDays);
        Assert.IsTrue(ExperienceGenerator.HasDecisionRecordOn(npc, 1));
    }

    [Test]
    public void CancelledResponseStillConsumesTheCapturedDay()
    {
        NPCRuntime npc = CreateDisciples(1, MonthlyActivityType.Training)[0];
        player.playerData.founding.village = new VillageState
            { population = 100, totalLabor = 50, relation = 50, supportLaborGranted = true };
        ActiveThreatState threat = new ActiveThreatState
        {
            threatId = ExternalThreatRules.QingshiThreatId, status = ExternalThreatStatus.Active,
            activatedDay = 0, nextRaidDay = 99, intelligence = 100, discoveryNotificationEnqueued = true
        };
        player.playerData.founding.externalThreat = threat;
        WarehouseManager.Instance.warehouseData.items = new List<ItemStack>
            { new ItemStack { itemId = FacilityRules.BasicMaterialId, count = 3 } };
        Assert.IsTrue(ExternalThreatRules.TrySubmitResponse(new[] { npc }, CombatPlanType.SimpleDefense, out string reason), reason);
        Assert.AreEqual(ActionOccupancyKind.ThreatResponse, ActionOccupancyRules.Query(npc, 1).Kind);
        Assert.IsFalse(npc.CanDispatch());
        Assert.IsTrue(WarehouseManager.Instance.RemoveItem(FacilityRules.BasicMaterialId, 3));

        time.AdvanceOneDayForTesting();

        DiscipleDayResult result = time.UnreadDaySettlement.discipleResults.Single();
        Assert.AreEqual(DiscipleActivityKind.ThreatResponse, result.actualActivity);
        Assert.IsFalse(result.executed);
        Assert.AreEqual(0f, result.naqiGain);
        Assert.AreEqual(1, player.playerData.growthFeedback.currentStats.Single().threatResponseDays);
        Assert.AreEqual(-1, threat.responseDay);
        Assert.IsEmpty(threat.selectedCharacterIds);
    }

    [Test]
    public void SameDayDutyReevaluatesZoneAfterEarlierDiscipleChangesItsStage()
    {
        CreateDisciples(2, MonthlyActivityType.SectDuty);
        WorldMap map = new WorldMap
        {
            width = 1, height = 1,
            cells = new[] { new WorldCell { index = 0, coord = new HexCoord(0, 0), isBuildable = true,
                landform = LandformType.Plain, biome = BiomeType.Grassland, moisture = 0.4f } }
        };
        SectFunctionalZoneState zone = new SectFunctionalZoneState
        {
            definitionId = SectFunctionalZoneCatalog.DefaultDefinitionId,
            zoneId = SectFunctionalZoneRules.ZoneId(0), cellIndex = 0,
            stage = FunctionalZoneStage.Planned, phaseProgress = Qingling.plannedWork - 1f
        };
        WorldMapProgressState progress = new WorldMapProgressState { isInfluenceDirty = false };
        progress.exploredCellIndices.Add(0);
        progress.cellInfluences.Add(new CellInfluenceState { cellIndex = 0, value = 60,
            level = InfluenceLevel.Influence, controllerSectId = WorldMapProgressRules.PlayerSectOwnerId });
        progress.functionalZones.Add(zone);
        WorldMapSession.Set(map, progress);

        time.AdvanceOneDayForTesting();

        Assert.AreEqual(FunctionalZoneStage.Developing, zone.stage);
        Assert.AreEqual(1f, zone.phaseProgress, "第二人应在同日对已形成的试种地继续工作");
        List<DiscipleDayResult> results = time.UnreadDaySettlement.discipleResults;
        Assert.AreEqual(2, results.Count);
        Assert.IsTrue(results.All(item => item.actualActivity == DiscipleActivityKind.SectDuty && item.executed));
        Assert.AreNotEqual(results[0].actionId, results[1].actionId);
        Assert.IsTrue(results.All(item => item.targetId == zone.zoneId));
    }

    private Mission RestoreMission(NPCRuntime npc, MissionState state, int remainingDays) =>
        new Mission(new MissionData { id = "occupation_mission", name = "占用任务", needDays = remainingDays },
            new MissionSaveData { state = state, remainingDays = remainingDays }, npc);

    private List<NPCRuntime> CreateDisciples(int count, MonthlyActivityType activity)
    {
        npcs.RestoreCharacters(Enumerable.Range(0, count).Select(index => new CharacterState
        {
            characterId = "occupation_" + index, displayName = "占用弟子" + index,
            hasGeneratedProfile = true, health = HealthState.Healthy, realm = CultivationRealm.QiRefining,
            realmLayer = 1, spiritRoot = new SpiritRootData()
        }));
        List<NPCRuntime> result = npcs.GetLivingNPC().OrderBy(item => item.CharacterId).ToList();
        created.AddRange(result.Select(item => item.Data));
        player.playerData.monthlyPlanTemplates = new List<MonthlyPlanTemplate>
        {
            new MonthlyPlanTemplate { id = "occupation_plan", name = "占用计划",
                days = Enumerable.Repeat(activity, 30).ToList(), discipleIds = result.Select(item => item.CharacterId).ToList() }
        };
        return result;
    }

    private T Add<T>(string name) where T : Component
    {
        GameObject root = new GameObject(name);
        created.Add(root);
        return root.AddComponent<T>();
    }

    private static void ClearStatics()
    {
        TimeManager.Instance = null;
        NPCManager.Instance = null;
        PlayerManager.Instance = null;
        MissionManager.Instance = null;
        WarehouseManager.Instance = null;
        RewardManager.Instance = null;
        ItemDatabase.Instance = null;
        typeof(SaveManager).GetProperty("Instance").SetValue(null, null);
        typeof(EventManager).GetProperty("Instance").SetValue(null, null);
        typeof(DiscipleDecisionManager).GetProperty("Instance").SetValue(null, null);
        ExternalThreatRules.ResetForTests();
    }
}
