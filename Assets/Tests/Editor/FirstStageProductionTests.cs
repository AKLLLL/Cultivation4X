using System.Collections.Generic;
using System.Linq;
using Cultivation4X.WorldMap;
using NUnit.Framework;

public partial class FirstStageIntegrationTests
{
    [Test]
    public void QingmuProduction_RealNewGameFarmingAlchemyAndItemUseSurviveRestoreAndMonthEnd()
    {
        NPCRuntime[] founders = InitializeScenario("qingmu", 4f, false, true);
        string patientId = founders[0].CharacterId;
        string qinglingWorkerId = founders[1].CharacterId;
        string guiyuanWorkerId = founders[2].CharacterId;
        MissionData exploration = missions.GetMissionData(WorldMapContentRules.ExploreMissionId);
        Assert.AreEqual(MissionResultTier.Insufficient, CharacterCapabilityRules.EvaluateMission(exploration, founders[0]).tier,
            "保留真实生成的低智力创始人，之后以实际探索失败获得普通伤势");
        Assert.AreNotEqual(MissionResultTier.Insufficient, CharacterCapabilityRules.EvaluateMission(exploration, founders[1]).tier);
        Assert.AreNotEqual(MissionResultTier.Insufficient, CharacterCapabilityRules.EvaluateMission(exploration, founders[2]).tier);
        Assert.AreEqual(0, warehouse.GetItemCount("herb_qingling"));
        Assert.AreEqual(0, warehouse.GetItemCount("herb_002"));
        Assert.AreEqual(0, warehouse.GetItemCount("healing_pill_001"));
        Assert.AreEqual(0, warehouse.GetItemCount("pill_001"));

        Mission repair = StartMission("founding_repair_spirit_array", founders[0]);
        Mission help = StartMission("founding_village_help", founders[1]);
        Mission preach = StartMission("founding_village_preach", founders[2]);
        FinishMission(help);
        Assert.AreEqual(MissionState.Completed, repair.State);
        Assert.AreEqual(MissionState.Completed, preach.State);
        EventInboxEntry village = events.GetInbox().Single(entry => entry.eventId == "founding_village_milestone");
        Assert.IsTrue(events.OpenInboxEntry(village.entryId));
        Assert.IsTrue(events.ChooseOption("repair_channel"));
        ResolvePendingEvents();
        Assert.AreEqual(50, player.playerData.founding.village.relation);
        Assert.AreEqual(50, player.playerData.founding.village.totalLabor);

        WorldMap map = WorldMapSession.Current;
        WorldMapProgressState progress = WorldMapSession.Progress;
        int[] cells = map.cells.Where(cell => cell.isBuildable &&
                cell.index != player.playerData.founding.selectedWorldCellIndex &&
                WorldMapInfluenceRules.GetCellState(map, progress, cell.index).level >= InfluenceLevel.Influence &&
                WorldMapInfluenceRules.GetCellState(map, progress, cell.index).controllerSectId == WorldMapProgressRules.PlayerSectOwnerId &&
                !progress.mapSites.Any(site => site.cellIndex == cell.index) &&
                !progress.resourceNodes.Any(node => node.cellIndex == cell.index))
            .OrderBy(cell => cell.index).Take(2).Select(cell => cell.index).ToArray();
        Assert.AreEqual(2, cells.Length, "通过合法驻地选址获得两个可探索、可规划的一环空地");
        Mission firstExplore = StartProductionExploration(cells[0], founders[1]);
        Mission secondExplore = StartProductionExploration(cells[1], founders[2]);
        FinishMission(firstExplore);
        Assert.AreEqual(MissionState.Completed, secondExplore.State);
        Assert.IsTrue(progress.exploredCellIndices.Contains(cells[0]));
        Assert.IsTrue(progress.exploredCellIndices.Contains(cells[1]));
        Assert.IsTrue(SectFunctionalZoneRules.TryPlan(map, progress, cells[0], "herb_qingling_zone",
            out SectFunctionalZoneState qingling, out string reason), reason);
        Assert.IsTrue(SectFunctionalZoneRules.TryPlan(map, progress, cells[1], "herb_guiyuan_zone",
            out SectFunctionalZoneState guiyuan, out reason), reason);
        BindProductionDepartment("青灵堂", qinglingWorkerId, qingling.zoneId);
        BindProductionDepartment("归元堂", guiyuanWorkerId, guiyuan.zoneId);
        MonthlyPlanTemplate duty = MonthlyPlanRules.CreateTemplate("两圃经营");
        MonthlyPlanRules.Fill(duty, MonthlyActivityType.SectDuty);
        Assert.IsTrue(MonthlyPlanRules.BindDisciple(duty.id, qinglingWorkerId));
        Assert.IsTrue(MonthlyPlanRules.BindDisciple(duty.id, guiyuanWorkerId));

        int studyCount = 0;
        while (player.playerData.founding.inheritancePreparationProgress < 100)
        {
            Assert.Less(studyCount++, 10);
            FinishMission(StartMission(PreparationMissionId, founders[0]));
            ResolvePendingEvents();
        }
        Assert.AreEqual(9, studyCount, "九次真实整理90点加真实青木里程碑10点");
        Assert.AreEqual(100, player.playerData.founding.inheritancePreparationProgress);
        Assert.IsFalse(player.HasFacility(FacilityType.AlchemyRoom));
        Mission build = StartMission("founding_build_alchemy", founders[0]);
        Assert.AreEqual(10, build.RemainingDays);
        Assert.AreEqual(50, player.playerData.founding.village.reservedLabor);
        FinishMission(build);
        Assert.IsTrue(player.HasFacility(FacilityType.AlchemyRoom));
        Assert.AreEqual(0, player.playerData.founding.village.reservedLabor);

        var harvestedZones = new HashSet<string>();
        while (warehouse.GetItemCount("herb_qingling") < 6 || warehouse.GetItemCount("herb_002") < 2 ||
               harvestedZones.Count < 2)
        {
            Assert.Less(time.CurrentDay, 140, "两名弟子通过实际宗务完成两种作物收获");
            AdvanceDay();
            foreach (DiscipleDayResult result in time.UnreadDaySettlement.discipleResults
                         .Where(item => item.executed && item.actionId == "sect_harvest_herbs"))
                harvestedZones.Add(result.targetId);
        }
        CollectionAssert.AreEquivalent(new[] { qingling.zoneId, guiyuan.zoneId }, harvestedZones);
        while (warehouse.GetItemCount(FacilityRules.SpiritStoneId) < 60)
        {
            int unexplored = map.cells.First(cell => !progress.exploredCellIndices.Contains(cell.index)).index;
            FinishMission(StartProductionExploration(unexplored, founders[1]));
        }
        ResolvePendingEvents();
        int herbsBefore = warehouse.GetItemCount("herb_qingling");
        int stonesBefore = warehouse.GetItemCount(FacilityRules.SpiritStoneId);
        Mission healing = StartMission("founding_route_alchemy", founders[0]);
        Assert.AreEqual(herbsBefore - 2, warehouse.GetItemCount("herb_qingling"));
        Assert.AreEqual(stonesBefore - 20, warehouse.GetItemCount(FacilityRules.SpiritStoneId));
        AdvanceDay();
        Assert.AreEqual(1, healing.RemainingDays);
        Assert.AreEqual(0, warehouse.GetItemCount("healing_pill_001"));
        GameState brewing = CaptureStateInMemory();
        RestoreScenario(brewing);
        Assert.IsTrue(time.IsPaused);
        NPCRuntime patient = npcs.GetRuntime(patientId);
        FinishMission(patient.CurrentMission);
        Assert.AreEqual(1, warehouse.GetItemCount("healing_pill_001"));
        FinishMission(StartMission("production_zhuji_001", patient));
        Assert.AreEqual(1, warehouse.GetItemCount("pill_001"));
        Assert.IsFalse(ItemUseService.Query("pill_001", patientId).CanUse);

        map = WorldMapSession.Current;
        progress = WorldMapSession.Progress;
        int failedTarget = map.cells.First(cell => !progress.exploredCellIndices.Contains(cell.index)).index;
        Assert.IsFalse(player.HasFacility(FacilityType.ProtectionArray));
        Mission failed;
        if (CharacterCapabilityRules.EvaluateMission(missions.GetMissionData(WorldMapContentRules.ExploreMissionId), patient)
            .tier == MissionResultTier.Insufficient)
        {
            failed = StartProductionExploration(failedTarget, patient);
            Assert.AreEqual(MissionResultTier.Insufficient, failed.ResultTier);
            for (int day = 0; day < 2; day++) AdvanceDay();
        }
        else
        {
            // 正常事件可能提高智力；届时改选现有战斗节点中实际不满足的正面迎战。
            failed = StartMission("combat_001", patient);
            for (int day = 0; day < 2; day++) AdvanceDay();
            Assert.AreEqual(MissionState.WaitingNode, failed.State);
            Assert.Less(patient.Attack, failed.CurrentNode.options[0].requirementValue);
            failed.SelectOption(0);
        }
        Assert.AreEqual(MissionState.Failed, failed.State);
        Assert.AreEqual(NPCState.Injured, patient.State);
        Assert.AreEqual(HealthState.LightInjury, patient.Health);
        Assert.AreEqual(3, patient.StateRemainDays);
        Assert.IsNull(patient.CurrentMission);
        Assert.IsTrue(ItemUseService.TryUse("healing_pill_001", patientId, out ItemUseResult healingUse), healingUse.Reason);
        Assert.AreEqual(2f, healingUse.ActualAmount);
        Assert.AreEqual(1, patient.StateRemainDays);
        Assert.AreEqual(0, warehouse.GetItemCount("healing_pill_001"));
        NPCRuntime auraTarget = npcs.GetRuntime(guiyuanWorkerId);
        int budsBefore = warehouse.GetItemCount("herb_002");
        float auraBefore = auraTarget.CurrentAura;
        Assert.Greater(budsBefore, 0);
        Assert.IsTrue(ItemUseService.TryUse("herb_002", guiyuanWorkerId, out ItemUseResult auraUse), auraUse.Reason);
        Assert.That(auraUse.ActualAmount, Is.GreaterThan(0f).And.LessThanOrEqualTo(20f));
        Assert.AreEqual(auraBefore + auraUse.ActualAmount, auraTarget.CurrentAura, 0.0001f);
        Assert.AreEqual(budsBefore - 1, warehouse.GetItemCount("herb_002"));

        MonthlyPlanTemplate training = MonthlyPlanRules.CreateTemplate("用药后修炼");
        MonthlyPlanRules.Fill(training, MonthlyActivityType.Training);
        foreach (NPCRuntime npc in npcs.GetAllNPC()) Assert.IsTrue(MonthlyPlanRules.BindDisciple(training.id, npc.CharacterId));
        ResolvePendingEvents();
        GameState used = CaptureStateInMemory();
        Assert.AreEqual(-1, used.worldTime.pendingItemChanges.Single(change => change.itemId == "healing_pill_001").countChange);
        Assert.AreEqual(-1, used.worldTime.pendingItemChanges.Single(change => change.itemId == "herb_002").countChange);
        int usedDay = time.ActiveDay;
        int monthReportCount = used.sect.growthFeedback.reports.Count;
        int healingDeltaBeforeUseDay = used.sect.growthFeedback.currentItemChanges
            .FirstOrDefault(item => item.itemId == "healing_pill_001")?.countChange ?? 0;
        int budDeltaBeforeUseDay = used.sect.growthFeedback.currentItemChanges
            .FirstOrDefault(item => item.itemId == "herb_002")?.countChange ?? 0;
        RestoreScenario(used);
        patient = npcs.GetRuntime(patientId);
        Assert.AreEqual(1, patient.StateRemainDays);
        Assert.AreEqual(0, warehouse.GetItemCount("healing_pill_001"));
        Assert.AreEqual(budsBefore - 1, warehouse.GetItemCount("herb_002"));
        Assert.AreEqual(auraBefore + auraUse.ActualAmount, npcs.GetRuntime(guiyuanWorkerId).CurrentAura, 0.0001f);
        AdvanceDay();
        Assert.AreEqual(DiscipleActivityKind.Recovery,
            time.UnreadDaySettlement.discipleResults.Single(item => item.discipleId == patientId).actualActivity);
        Assert.AreEqual(DiscipleActivityKind.Training,
            time.UnreadDaySettlement.discipleResults.Single(item => item.discipleId == guiyuanWorkerId).actualActivity);
        Assert.AreEqual(-1, time.UnreadDaySettlement.itemChanges.Single(item => item.itemId == "healing_pill_001").countChange);
        Assert.AreEqual(-1, time.UnreadDaySettlement.itemChanges.Single(item => item.itemId == "herb_002").countChange);
        Assert.AreEqual(HealthState.Healthy, patient.Health);
        AdvanceDay();
        Assert.IsFalse(time.UnreadDaySettlement.itemChanges.Any(item => item.itemId == "healing_pill_001" || item.itemId == "herb_002"));
        int monthEnd = ((usedDay - 1) / 30 + 1) * 30;
        while (time.CurrentDay < monthEnd) AdvanceDay();
        Assert.AreEqual(monthReportCount + 1, player.playerData.growthFeedback.reports.Count);
        SectMonthlyReport useMonth = player.playerData.growthFeedback.reports.Single(report => report.endDay == monthEnd);
        Assert.AreEqual(healingDeltaBeforeUseDay - 1,
            useMonth.itemChanges.FirstOrDefault(item => item.itemId == "healing_pill_001")?.countChange ?? 0);
        Assert.AreEqual(budDeltaBeforeUseDay - 1,
            useMonth.itemChanges.FirstOrDefault(item => item.itemId == "herb_002")?.countChange ?? 0);
        GameState month = CaptureStateInMemory();
        RestoreScenario(month);
        AdvanceDay();
        Assert.AreEqual(month.currentDay + 1, time.CurrentDay);
        Assert.AreEqual(monthReportCount + 1, player.playerData.growthFeedback.reports.Count);
        Assert.AreEqual(0, warehouse.GetItemCount("healing_pill_001"));
        Assert.AreEqual(1, warehouse.GetItemCount("pill_001"));
        Assert.IsNull(SaveManager.Instance);
    }

    private Mission StartProductionExploration(int cellIndex, NPCRuntime actor)
    {
        ResolvePendingEvents();
        Assert.IsTrue(missions.TryStartMapMission(new MapMissionContext
        {
            actionType = MapActionType.Explore, targetCellIndex = cellIndex
        }, actor, out string reason), reason);
        return actor.CurrentMission;
    }

    private void BindProductionDepartment(string name, string characterId, string zoneId)
    {
        Assert.IsTrue(SectOrganizationRules.TryCreate(player.playerData, name,
            out SectDepartmentState department, out string reason), reason);
        Assert.IsTrue(SectOrganizationRules.TrySetMembers(player.playerData, department.departmentId,
            new[] { characterId }, npcs.GetAllNPC().Select(npc => npc.CharacterId), out reason), reason);
        Assert.IsTrue(SectOrganizationRules.TrySetLeader(player.playerData, department.departmentId, characterId, out reason), reason);
        Assert.IsTrue(SectOrganizationRules.TryAssignZone(player.playerData, WorldMapSession.Progress,
            department.departmentId, zoneId, out reason), reason);
    }
}
