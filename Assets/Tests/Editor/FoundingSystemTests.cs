using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using NUnit.Framework;
using UnityEngine;

public class FoundingSystemTests
{
    private readonly List<Object> objects = new List<Object>();

    [SetUp]
    public void SetUp()
    {
        PlayerManager.Instance = null;
        NPCManager.Instance = null;
        MissionManager.Instance = null;
        WarehouseManager.Instance = null;
        ItemDatabase.Instance = null;
        RewardManager.Instance = null;
        TimeManager.Instance = null;
        typeof(EventManager).GetProperty("Instance").SetValue(null, null);
        typeof(SaveManager).GetProperty("Instance").SetValue(null, null);
        ExternalThreatRules.ResetForTests();
        FoundingRules.ResetCatalogForTests();
    }

    [TearDown]
    public void TearDown()
    {
        foreach (Object item in objects) if (item != null) Object.DestroyImmediate(item);
        objects.Clear();
        PlayerManager.Instance = null;
        NPCManager.Instance = null;
        MissionManager.Instance = null;
        WarehouseManager.Instance = null;
        ItemDatabase.Instance = null;
        RewardManager.Instance = null;
        TimeManager.Instance = null;
        typeof(EventManager).GetProperty("Instance").SetValue(null, null);
        typeof(SaveManager).GetProperty("Instance").SetValue(null, null);
        ExternalThreatRules.ResetForTests();
        FoundingRules.ResetCatalogForTests();
    }

    [Test]
    public void CandidateGeneration_IsStableUniqueAndContainsHighSpiritRoot()
    {
        List<FounderCandidateData> first = FoundingRules.GenerateCandidates(12345);
        List<FounderCandidateData> second = FoundingRules.GenerateCandidates(12345);
        Assert.AreEqual(10, first.Count);
        for (int seed = 0; seed < 32; seed++)
            Assert.AreEqual(1, FoundingRules.GenerateCandidates(seed).Count(candidate =>
                candidate.initialFeatureId == FoundingRules.HerbApprenticeFeature), $"候选批次 {seed}");
        Assert.AreEqual(10, first.Select(item => item.displayName).Distinct().Count());
        Assert.AreEqual(JsonConvert.SerializeObject(first), JsonConvert.SerializeObject(second));
        Assert.IsTrue(first.Any(item => item.spiritRoot.quality >= SpiritRootQuality.High));
        Assert.IsTrue(first.All(item => Mathf.Abs(item.spiritRoot.gold + item.spiritRoot.wood +
            item.spiritRoot.water + item.spiritRoot.fire + item.spiritRoot.earth - 1f) < 0.001f));
        Assert.IsTrue(first.All(item => item.age >= 15 && item.age <= 18));
        Assert.IsTrue(first.All(item => item.attack >= 5 && item.attack <= 20));
        Assert.IsTrue(first.All(item => item.combatComprehension >= 5 && item.combatComprehension <= 20));
    }

    [Test]
    public void LegacyStateNormalization_InitializesFacilityAvailability()
    {
        GameState state = JsonConvert.DeserializeObject<GameState>(
            "{\"version\":3,\"sect\":{\"missionHallLevel\":2,\"trainingRoomLevel\":1,\"warehouseLevel\":1,\"secretRealmLevel\":1,\"alchemyRoomLevel\":1},\"characters\":[]}");
        SaveManager.MigrateState(state);
        Assert.AreEqual(SaveDataVersion.Current, state.version);
        Assert.IsTrue(state.sect.founding.completed);
        Assert.AreEqual(FoundingStage.Completed, state.sect.founding.stage);
        Assert.IsNotNull(state.sect.availableFacilities);
    }

    [Test]
    public void LegacyStateNormalization_PreservesIncompleteFounding()
    {
        GameState state = JsonConvert.DeserializeObject<GameState>(
            "{\"version\":4,\"sect\":{\"missionHallLevel\":0,\"trainingRoomLevel\":0,\"warehouseLevel\":0,\"secretRealmLevel\":0,\"alchemyRoomLevel\":0,\"founding\":{\"initialized\":true,\"completed\":false,\"stage\":\"Cave\",\"inheritancePreparationProgress\":42}}}");
        SaveManager.MigrateState(state);
        Assert.IsFalse(state.sect.founding.completed);
        Assert.AreEqual(42, state.sect.founding.inheritancePreparationProgress);
    }

    [Test]
    public void GeneratedFounders_RestoreWithoutScriptableObjectTemplates()
    {
        NPCManager manager = Add<NPCManager>("NPCs");
        List<FounderCandidateData> selected = FoundingRules.GenerateCandidates(77).Take(3).ToList();
        Assert.IsTrue(manager.CreateFounders(selected));
        List<CharacterState> saved = JsonConvert.DeserializeObject<List<CharacterState>>(
            JsonConvert.SerializeObject(manager.GetAllNPC().Select(item => item.Character).ToList()));

        GameObject managerObject = manager.gameObject;
        objects.Remove(managerObject);
        Object.DestroyImmediate(managerObject);
        NPCManager.Instance = null;
        NPCManager restored = Add<NPCManager>("RestoredNPCs");
        restored.RestoreCharacters(saved);

        Assert.AreEqual(3, restored.GetAllNPC().Count);
        Assert.AreEqual(selected[0].attack, restored.GetRuntime(selected[0].candidateId).Attack);
        Assert.AreEqual(selected[0].comprehension, restored.GetRuntime(selected[0].candidateId).Comprehension);
        Assert.AreEqual(selected[0].combatComprehension, restored.GetRuntime(selected[0].candidateId).CombatComprehension);
        Assert.AreEqual(selected[0].spiritRoot.quality, restored.GetRuntime(selected[0].candidateId).SpiritRootQuality);
    }

    [Test]
    public void MortalRealm_PreservesRealmEnumWhileNaqiUsesLayerState()
    {
        Assert.AreEqual(-1, (int)CultivationRealm.Mortal);
        Assert.AreEqual(0, (int)CultivationRealm.QiRefining);
        NPCData data = ScriptableObject.CreateInstance<NPCData>();
        objects.Add(data);
        data.npcID = "mortal";
        data.npcName = "凡人";
        CharacterState state = new CharacterState
        {
            characterId = "mortal",
            templateId = "mortal",
            displayName = "凡人",
            realm = CultivationRealm.Mortal,
            realmLayer = 1,
            naqiProgress = 100
        };
        NPCRuntime runtime = new NPCRuntime(data, state);
        Assert.AreEqual(CultivationRealm.Mortal, runtime.Realm);
        Assert.AreEqual(1, runtime.RealmLayer);
    }

    [Test]
    public void NewFoundingGame_UsesZeroFacilitiesButKeepsStarterResources()
    {
        WarehouseManager warehouse = Add<WarehouseManager>("Warehouse");
        WarehouseManager.Instance = warehouse;
        PlayerManager player = Add<PlayerManager>("Player");
        player.InitializeNewFoundingGame(91);
        Assert.AreEqual(100, warehouse.GetItemCount(FacilityRules.SpiritStoneId));
        Assert.IsFalse(player.HasFacility(FacilityType.MissionHall));
        Assert.AreEqual(10, player.playerData.founding.candidates.Count);
    }

    [Test]
    public void StoryRepair_BypassesMissionHallAndSpendsCostAtomically()
    {
        PlayerManager player = Add<PlayerManager>("Player");
        WarehouseManager warehouse = Add<WarehouseManager>("Warehouse");
        NPCManager npcs = Add<NPCManager>("NPCs");
        RewardManager rewards = Add<RewardManager>("Rewards");
        MissionManager missions = Add<MissionManager>("Missions");
        PlayerManager.Instance = player;
        WarehouseManager.Instance = warehouse;
        NPCManager.Instance = npcs;
        RewardManager.Instance = rewards;
        MissionManager.Instance = missions;
        player.InitializeNewFoundingGame(92);
        List<FounderCandidateData> selected = player.playerData.founding.candidates.Take(3).ToList();
        Assert.IsTrue(npcs.CreateFounders(selected));
        player.playerData.founding.selectedFounderIds = selected.Select(item => item.candidateId).ToList();
        player.playerData.founding.selectedTechniqueId = "qingmu";
        player.playerData.founding.stage = FoundingStage.Cave;
        missions.LoadMissionsFromJson();
        NPCRuntime actor = npcs.GetAllNPC()[0];

        Assert.IsTrue(missions.CanTriggerMission("founding_repair_spirit_array", actor, out string reason), reason);
        missions.TriggerMission("founding_repair_spirit_array", actor);
        Assert.AreEqual(1, missions.GetActiveMissions().Count);
        Assert.AreEqual(3, warehouse.GetItemCount(FacilityRules.BasicMaterialId));
        Mission repair = missions.GetActiveMissions().Single();
        repair.PassOneDay();
        repair.PassOneDay();
        repair.PassOneDay();
        Assert.IsTrue(player.HasFacility(FacilityType.TrainingRoom));
        Assert.IsTrue(actor.CanDispatch());
    }

    [Test]
    public void FoundingRepairCosts_AndLaborGatherReward_MatchEarlyTradeoffPlan()
    {
        MissionManager missions = Add<MissionManager>("Missions");
        MissionManager.Instance = missions;
        missions.LoadMissionsFromJson();

        AssertMissionMaterialCost(missions, "founding_repair_spirit_array", 2);
        AssertMissionMaterialCost(missions, "founding_repair_protection_array", 2);
        AssertMissionMaterialCost(missions, "founding_repair_inheritance_chamber", 3);
        AssertMissionMaterialCost(missions, "founding_repair_storage_chamber", 2);

        MissionData gather = missions.GetMissionData("founding_labor_gather");
        Assert.NotNull(gather);
        Assert.AreEqual(10, gather.laborCost);
        Assert.AreEqual(2, gather.itemRewards.Single(item => item.itemId == FacilityRules.BasicMaterialId).count);
    }

    [Test]
    public void IdleCoreFounder_AddsUnderstandingFromComprehension()
    {
        PlayerManager player = Add<PlayerManager>("Player");
        NPCManager npcs = Add<NPCManager>("NPCs");
        player.InitializeNewFoundingGame(93);
        List<FounderCandidateData> selected = player.playerData.founding.candidates.Take(3).ToList();
        Assert.IsTrue(npcs.CreateFounders(selected));
        player.playerData.founding.selectedFounderIds = selected.Select(item => item.candidateId).ToList();
        player.playerData.founding.selectedTechniqueId = "qingmu";
        player.playerData.founding.stage = FoundingStage.Cave;
        NPCRuntime actor = npcs.GetRuntime(selected[0].candidateId);
        player.ProcessIdleFounderDay(actor);
        Assert.AreEqual(1 + selected[0].comprehension / 10, player.playerData.founding.inheritancePreparationProgress);
        player.SetFacilityAvailableForStory(FacilityType.InheritanceChamber);
        player.ProcessIdleFounderDay(actor);
        Assert.AreEqual((1 + selected[0].comprehension / 10) * 2 + 1, player.playerData.founding.inheritancePreparationProgress);
    }

    private static void AssertMissionMaterialCost(MissionManager missions, string missionId, int expected)
    {
        MissionData data = missions.GetMissionData(missionId);
        Assert.NotNull(data, missionId);
        Assert.AreEqual(expected,
            data.itemCosts.Where(item => item.itemId == FacilityRules.BasicMaterialId).Sum(item => item.count),
            missionId);
    }

    [Test]
    public void VillageSupport_ReservesAndReturnsLabor()
    {
        PlayerManager player = Add<PlayerManager>("Player");
        player.InitializeNewFoundingGame(94);
        player.playerData.founding.stage = FoundingStage.Cave;
        player.AddVillageRelation(50);
        Assert.AreEqual(50, player.playerData.founding.village.totalLabor);
        Assert.IsTrue(player.TryReserveLabor(50, out string reason), reason);
        Assert.AreEqual(0, player.playerData.founding.village.totalLabor - player.playerData.founding.village.reservedLabor);
        player.ReleaseLabor(50);
        Assert.AreEqual(50, player.playerData.founding.village.totalLabor - player.playerData.founding.village.reservedLabor);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void FirstStage_AllowsRepairAndDeliveryInEitherOrderAndKeepsCompletionHistory(bool repairFirst)
    {
        PlayerManager player = Add<PlayerManager>("Player");
        PlayerManager.Instance = player;
        player.InitializeNewFoundingGame(95);
        FoundingState state = player.playerData.founding;
        state.stage = FoundingStage.Cave;
        state.sectCreated = true;
        state.selectedTechniqueId = "qingmu";
        state.selectedFounderIds = state.candidates.Take(3).Select(item => item.candidateId).ToList();
        Assert.IsTrue(ExternalThreatRules.ApplyBeastLairClearance(1));
        player.AddVillageRelation(50);
        Assert.IsTrue(player.RecordFirstGrowthApplied(state.selectedFounderIds[0], 1, 3));
        Assert.IsFalse(state.completed);
        if (repairFirst)
        {
            player.SetFacilityAvailableForStory(FacilityType.TrainingRoom);
            Assert.IsFalse(state.completed, "初始材料修复不能代替村民交付");
            player.RecordFirstLaborDelivery(4);
        }
        else
        {
            player.RecordFirstLaborDelivery(4);
            Assert.IsFalse(state.completed, "材料已经交付也仍需改善修炼条件");
            player.SetFacilityAvailableForStory(FacilityType.TrainingRoom);
        }
        Assert.IsTrue(state.completed);
        Assert.AreEqual(FoundingStage.Completed, state.stage);
        Assert.AreEqual(0, state.inheritancePreparationProgress);
        Assert.IsFalse(player.HasFacility(FacilityType.AlchemyRoom), "首阶段不会免费开放后续路线");
        int notifications = 0;
        player.OnFoundingChanged += () => notifications++;
        player.EvaluateFoundingCompletion();
        player.EvaluateFoundingCompletion();
        Assert.AreEqual(0, notifications, "重复评估不生成重复完成通知");
        player.AddVillageRelation(-100);
        player.ChangeVillageLabor(-100);
        Assert.IsTrue(state.completed);
        Assert.AreEqual(FoundingStage.Completed, state.stage);
    }

    [Test]
    public void FirstStage_OldPreparationAndOptionalRouteCannotReplaceGrowthAndSupplyEvidence()
    {
        PlayerManager player = Add<PlayerManager>("Player");
        PlayerManager.Instance = player;
        player.InitializeNewFoundingGame(115);
        FoundingState state = player.playerData.founding;
        state.stage = FoundingStage.Cave;
        state.sectCreated = true;
        state.selectedTechniqueId = "qingmu";
        state.inheritancePreparationProgress = 100;
        state.selectedFounderIds = state.candidates.Take(3).Select(item => item.candidateId).ToList();
        Assert.IsTrue(ExternalThreatRules.ApplyBeastLairClearance(1));
        player.AddVillageRelation(50);
        player.SetFacilityAvailableForStory(FacilityType.AlchemyRoom);
        player.SetFacilityAvailableForStory(FacilityType.Warehouse);
        player.RecordFirstLaborDelivery(2);
        Assert.IsFalse(state.completed);
        player.RecordFirstGrowthApplied(state.selectedFounderIds[0], 2, 3);
        Assert.IsFalse(state.completed, "其他修复不能代替聚灵阵");
        player.SetFacilityAvailableForStory(FacilityType.TrainingRoom);
        Assert.IsTrue(state.completed);
    }

    [TestCase("qingmu")]
    [TestCase("chiyang")]
    [TestCase("taixu")]
    public void CompletedFirstStage_AllowsInheritancePreparationAndOptionalRouteConstruction(string techniqueId)
    {
        PlayerManager.Instance = Add<PlayerManager>("Player");
        WarehouseManager.Instance = Add<WarehouseManager>("Warehouse");
        NPCManager.Instance = Add<NPCManager>("NPCs");
        RewardManager.Instance = Add<RewardManager>("Rewards");
        MissionManager.Instance = Add<MissionManager>("Missions");
        PlayerManager player = PlayerManager.Instance;
        player.InitializeNewFoundingGame(116);
        FoundingState state = player.playerData.founding;
        List<FounderCandidateData> selected = state.candidates.Take(3).ToList();
        Assert.IsTrue(NPCManager.Instance.CreateFounders(selected));
        state.selectedFounderIds = selected.Select(item => item.candidateId).ToList();
        state.selectedTechniqueId = techniqueId;
        state.sectCreated = true;
        state.stage = FoundingStage.Cave;
        state.inheritancePreparationProgress = 40;
        NPCRuntime actor = NPCManager.Instance.GetRuntime(state.selectedFounderIds[0]);
        ExternalThreatRules.ApplyBeastLairClearance(1);
        player.AddVillageRelation(50);
        player.SetFacilityAvailableForStory(FacilityType.TrainingRoom);
        player.RecordFirstLaborDelivery(2);
        player.RecordFirstGrowthApplied(actor.CharacterId, 1, 3);
        Assert.IsTrue(state.completed);
        MissionManager missions = MissionManager.Instance;
        missions.LoadMissionsFromJson();
        FoundingTechniqueOption route = FoundingRules.GetTechniqueOption(techniqueId);
        Assert.IsFalse(missions.CanTriggerMission(route.buildMissionId, actor, out string reason));
        StringAssert.Contains("100%", reason);
        Assert.IsFalse(player.HasFacility(route.unlockFacility));

        // 已有遗迹/事件仍调用这个入口；首阶段完成后增长不能被拦截。
        player.AddInheritancePreparation(60, actor);
        Assert.AreEqual(100, state.inheritancePreparationProgress);
        player.AddInheritancePreparation(20, actor);
        Assert.AreEqual(100, state.inheritancePreparationProgress);
        Assert.IsTrue(missions.CanTriggerMission(route.buildMissionId, actor, out reason), reason);
        missions.TriggerMission(route.buildMissionId, actor);
        Assert.AreEqual(50, state.village.reservedLabor);
        for (int day = 4; day < 4 + missions.GetMissionData(route.buildMissionId).needDays; day++)
            missions.ProcessDay(day);
        Assert.IsTrue(player.HasFacility(route.unlockFacility));
        Assert.AreEqual(0, state.village.reservedLabor);
        Assert.IsTrue(state.completed);
    }

    [Test]
    public void VillageHelp_CompletesStageOnlyAfterRestoringLaborAsWellAsRelation()
    {
        PlayerManager.Instance = Add<PlayerManager>("Player");
        WarehouseManager.Instance = Add<WarehouseManager>("Warehouse");
        NPCManager.Instance = Add<NPCManager>("NPCs");
        RewardManager.Instance = Add<RewardManager>("Rewards");
        MissionManager.Instance = Add<MissionManager>("Missions");
        PlayerManager player = PlayerManager.Instance;
        player.InitializeNewFoundingGame(117);
        FoundingState state = player.playerData.founding;
        List<FounderCandidateData> selected = state.candidates.Take(3).ToList();
        Assert.IsTrue(NPCManager.Instance.CreateFounders(selected));
        state.selectedFounderIds = selected.Select(item => item.candidateId).ToList();
        state.sectCreated = true;
        state.stage = FoundingStage.Cave;
        state.externalThreat.status = ExternalThreatStatus.Resolved;
        state.externalThreat.resolution = new ThreatResolutionRecord { plan = CombatPlanType.RetreatToCave };
        state.village.relation = 40;
        state.village.totalLabor = 0;
        state.village.supportLaborGranted = true;
        player.SetFacilityAvailableForStory(FacilityType.TrainingRoom);
        player.RecordFirstLaborDelivery(2);
        player.RecordFirstGrowthApplied(state.selectedFounderIds[0], 1, 3);
        Assert.IsFalse(state.completed, "退守Resolved并不代表恢复合作");
        bool completedWithoutLabor = false;
        player.OnFoundingChanged += () => completedWithoutLabor |= state.completed && state.village.totalLabor < 10;
        MissionManager missions = MissionManager.Instance;
        missions.LoadMissionsFromJson();
        NPCRuntime actor = NPCManager.Instance.GetRuntime(state.selectedFounderIds[0]);
        Assert.IsTrue(missions.CanTriggerMission("founding_village_help", actor, out string reason), reason);
        missions.TriggerMission("founding_village_help", actor);
        for (int day = 4; day <= 8; day++) missions.ProcessDay(day);
        Assert.AreEqual(60, state.village.relation);
        Assert.AreEqual(10, state.village.totalLabor);
        Assert.IsFalse(completedWithoutLabor);
        Assert.IsTrue(state.completed, "最后一份劳力恢复后即时完成，无需再空等一天");
    }

    [Test]
    public void FoundingCatalog_ReferencesExistingMissionsAndEvents()
    {
        MissionManager missions = Add<MissionManager>("Missions");
        EventManager events = Add<EventManager>("Events");
        missions.LoadMissionsFromJson();
        events.LoadDefinitions();
        Assert.AreEqual(3, FoundingRules.Catalog.techniqueOptions.Count);
        foreach (FoundingTechniqueOption technique in FoundingRules.Catalog.techniqueOptions)
        {
            Assert.IsNotNull(missions.GetMissionData(technique.buildMissionId), technique.buildMissionId);
            Assert.IsNotNull(missions.GetMissionData(technique.actionMissionId), technique.actionMissionId);
            Assert.IsTrue(events.GetDefinitions().Any(item => item.id == technique.milestoneEventId), technique.milestoneEventId);
        }
    }

    [Test]
    public void FailedRouteConstruction_ReturnsReservedLabor()
    {
        PlayerManager player = Add<PlayerManager>("Player");
        WarehouseManager warehouse = Add<WarehouseManager>("Warehouse");
        NPCManager npcs = Add<NPCManager>("NPCs");
        MissionManager missions = Add<MissionManager>("Missions");
        PlayerManager.Instance = player;
        WarehouseManager.Instance = warehouse;
        NPCManager.Instance = npcs;
        MissionManager.Instance = missions;
        player.InitializeNewFoundingGame(96);
        List<FounderCandidateData> selected = player.playerData.founding.candidates.Take(3).ToList();
        Assert.IsTrue(npcs.CreateFounders(selected));
        FoundingState state = player.playerData.founding;
        state.selectedFounderIds = selected.Select(item => item.candidateId).ToList();
        state.selectedTechniqueId = "qingmu";
        state.stage = FoundingStage.Cave;
        state.inheritancePreparationProgress = 100;
        player.SetFacilityAvailableForStory(FacilityType.TrainingRoom);
        player.AddVillageRelation(50);
        missions.LoadMissionsFromJson();
        NPCRuntime actor = npcs.GetAllNPC()[0];

        Assert.IsTrue(missions.CanTriggerMission("founding_build_alchemy", actor, out string reason), reason);
        missions.TriggerMission("founding_build_alchemy", actor);
        Assert.AreEqual(50, state.village.reservedLabor);
        missions.GetActiveMissions().Single().FailMission(false);
        Assert.AreEqual(0, state.village.reservedLabor);
        Assert.IsFalse(player.HasFacility(FacilityType.AlchemyRoom));
    }

    [Test]
    public void LaborMission_StartsWithoutNpcAndReturnsReservedLabor()
    {
        PlayerManager player = Add<PlayerManager>("Player");
        WarehouseManager warehouse = Add<WarehouseManager>("Warehouse");
        RewardManager rewards = Add<RewardManager>("Rewards");
        MissionManager missions = Add<MissionManager>("Missions");
        PlayerManager.Instance = player;
        WarehouseManager.Instance = warehouse;
        RewardManager.Instance = rewards;
        MissionManager.Instance = missions;
        player.InitializeNewFoundingGame(97);
        player.playerData.founding.stage = FoundingStage.Cave;
        player.AddVillageRelation(50);
        missions.LoadMissionsFromJson();

        Assert.IsTrue(missions.CanTriggerLaborMission("founding_labor_gather", out string reason), reason);
        missions.TriggerLaborMission("founding_labor_gather");
        Mission mission = missions.GetActiveMissions().Single();
        Assert.IsNull(mission.AssignedNPC);
        Assert.AreEqual(10, player.playerData.founding.village.reservedLabor);

        mission.PassOneDay();
        mission.PassOneDay();
        mission.PassOneDay();

        Assert.AreEqual(0, player.playerData.founding.village.reservedLabor);
        Assert.AreEqual(7, warehouse.GetItemCount(FacilityRules.BasicMaterialId));
        Assert.AreEqual(0, missions.GetActiveMissions().Count);
        Assert.AreEqual(1, player.playerData.founding.firstLaborDeliveryDay);
    }

    [TestCase("qingmu")]
    [TestCase("chiyang")]
    [TestCase("taixu")]
    public void MinimumFounders_AllTechniquesCanCooperateGatherAndRepair(string techniqueId)
    {
        PlayerManager player = Add<PlayerManager>("Player");
        WarehouseManager warehouse = Add<WarehouseManager>("Warehouse");
        NPCManager npcs = Add<NPCManager>("NPCs");
        RewardManager rewards = Add<RewardManager>("Rewards");
        MissionManager missions = Add<MissionManager>("Missions");
        PlayerManager.Instance = player;
        WarehouseManager.Instance = warehouse;
        NPCManager.Instance = npcs;
        RewardManager.Instance = rewards;
        MissionManager.Instance = missions;
        player.InitializeNewFoundingGame(109);
        FoundingState state = player.playerData.founding;
        foreach (FounderCandidateData candidate in state.candidates)
        {
            candidate.attack = candidate.intelligence = candidate.agility = candidate.physique = 5;
            candidate.comprehension = candidate.combatComprehension = 5;
            candidate.spiritRoot.quality = SpiritRootQuality.Mixed;
        }
        Assert.IsTrue(player.ConfirmFounderSelection(state.candidates.Take(3).Select(item => item.candidateId), out string reason), reason);
        Assert.IsTrue(player.SelectFoundingTechnique(techniqueId, out reason), reason);
        Assert.IsTrue(player.ConfirmSectFounding("测试宗门", out reason), reason);
        int site = Cultivation4X.WorldMap.WorldMapSession.Current.cells.First(item => item.isBuildable).index;
        Assert.IsTrue(player.ConfirmWorldSite(site, out reason), reason);
        missions.LoadMissionsFromJson();
        NPCRuntime actor = npcs.GetAllNPC()[0];
        Assert.AreEqual(50, actor.CombatPower);
        Assert.AreEqual(-1, state.firstLaborDeliveryDay, "初始材料不是村民交付证据");
        int day = 0;
        for (int round = 0; round < 3; round++)
        {
            Assert.IsTrue(missions.CanTriggerMission("founding_village_help", actor, out reason), reason);
            missions.TriggerMission("founding_village_help", actor);
            for (int work = 0; work < 5; work++) missions.ProcessDay(++day);
        }
        Assert.GreaterOrEqual(state.village.relation, 50);
        Assert.GreaterOrEqual(state.village.totalLabor, 10);
        Assert.AreEqual(ExternalThreatStatus.None, state.externalThreat.status,
            "只提高合作关系不能在物资真正交付前排程威胁");
        Assert.IsTrue(missions.CanTriggerLaborMission("founding_labor_gather", out reason), reason);
        missions.TriggerLaborMission("founding_labor_gather");
        for (int work = 0; work < 3; work++) missions.ProcessDay(++day);
        Assert.AreEqual(18, state.firstLaborDeliveryDay);
        Assert.AreEqual(ExternalThreatStatus.Scheduled, state.externalThreat.status);
        Assert.AreEqual(25, state.externalThreat.scheduledDay, "从实际交付日开始给七日预警");
        Assert.AreEqual(7, warehouse.GetItemCount(FacilityRules.BasicMaterialId));
        Assert.AreEqual(0, state.village.reservedLabor);
        Assert.IsTrue(missions.CanTriggerMission("founding_repair_spirit_array", actor, out reason), reason);
        missions.TriggerMission("founding_repair_spirit_array", actor);
        for (int work = 0; work < 3; work++) missions.ProcessDay(++day);
        Assert.IsTrue(player.HasFacility(FacilityType.TrainingRoom));
        Assert.AreEqual(5, warehouse.GetItemCount(FacilityRules.BasicMaterialId));
    }

    [Test]
    public void LaborDelivery_WaitsForRealWarehouseReceiptAndDoesNotReleaseOtherReservationOnClaim()
    {
        ItemDatabase.Instance = Add<ItemDatabase>("Items");
        InventoryTestCatalog.Register(ItemDatabase.Instance,
            Enumerable.Range(0, 10).Select(index => "filled_" + index).ToArray());
        PlayerManager.Instance = Add<PlayerManager>("Player");
        WarehouseManager.Instance = Add<WarehouseManager>("Warehouse");
        RewardManager.Instance = Add<RewardManager>("Rewards");
        MissionManager.Instance = Add<MissionManager>("Missions");
        TimeManager.Instance = Add<TimeManager>("Time");
        PlayerManager player = PlayerManager.Instance;
        WarehouseManager warehouse = WarehouseManager.Instance;
        MissionManager missions = MissionManager.Instance;
        player.InitializeNewFoundingGame(110);
        player.playerData.founding.stage = FoundingStage.Cave;
        player.AddVillageRelation(50);
        missions.LoadMissionsFromJson();
        warehouse.warehouseData.items.Clear();
        for (int index = 0; index < warehouse.GetCapacity(); index++)
            warehouse.warehouseData.items.Add(new ItemStack { itemId = "filled_" + index, count = 1 });
        missions.TriggerLaborMission("founding_labor_gather");
        Mission waiting = missions.GetActiveMissions().Single();
        for (int day = 1; day <= 3; day++) missions.ProcessDay(day);
        Assert.AreEqual(MissionState.AwaitingReward, waiting.State);
        Assert.AreEqual(-1, player.playerData.founding.firstLaborDeliveryDay);
        Assert.AreEqual(0, player.playerData.founding.village.reservedLabor);
        Assert.AreEqual(ExternalThreatStatus.None, player.playerData.founding.externalThreat.status);
        Assert.IsFalse(missions.TryClaimReward(waiting, out _));
        missions.EvaluateMission(waiting);
        Assert.AreEqual(-1, player.playerData.founding.firstLaborDeliveryDay);

        missions.TriggerLaborMission("founding_labor_build");
        Assert.AreEqual(20, player.playerData.founding.village.reservedLabor);
        // 使用真正的JSON往返，恢复等待领奖和另一项在途劳力，不触碰用户存档文件。
        player.playerData = JsonConvert.DeserializeObject<PlayerData>(JsonConvert.SerializeObject(player.playerData));
        warehouse.warehouseData = JsonConvert.DeserializeObject<WarehouseData>(JsonConvert.SerializeObject(warehouse.warehouseData));
        List<MissionSaveData> savedMissions = JsonConvert.DeserializeObject<List<MissionSaveData>>(
            JsonConvert.SerializeObject(missions.GetActiveMissions().Select(mission => mission.ToSaveData()).ToList()));
        missions.RestoreMissions(savedMissions);
        player.ReconcileReservedLabor(missions.GetActiveMissions());
        waiting = missions.GetActiveMissions().Single(mission => mission.Data.id == "founding_labor_gather");
        Assert.AreEqual(MissionState.AwaitingReward, waiting.State);
        Assert.AreEqual(-1, player.playerData.founding.firstLaborDeliveryDay);
        Assert.AreEqual(20, player.playerData.founding.village.reservedLabor,
            "恢复时仅在途地基任务占劳力，已完工采集不重新占用");
        Assert.AreEqual(5, missions.GetActiveMissions().Single(mission => mission.Data.id == "founding_labor_build").RemainingDays);
        warehouse.RemoveItem("filled_0", 1);
        TimeManager.Instance.RestoreDay(8);
        Assert.IsTrue(missions.TryClaimReward(waiting, out string reason), reason);
        Assert.AreEqual(9, player.playerData.founding.firstLaborDeliveryDay, "补领记录当前未结算日");
        Assert.AreEqual(16, player.playerData.founding.externalThreat.scheduledDay);
        Assert.AreEqual(2, warehouse.GetItemCount(FacilityRules.BasicMaterialId));
        Assert.AreEqual(20, player.playerData.founding.village.reservedLabor);
        Assert.IsFalse(missions.TryClaimReward(waiting, out _));
        missions.EvaluateMission(waiting);
        Assert.AreEqual(2, warehouse.GetItemCount(FacilityRules.BasicMaterialId));
        Assert.AreEqual(9, player.playerData.founding.firstLaborDeliveryDay);
        TimeManager.Instance = null;
    }

    [Test]
    public void GameFlowPermission_SectEstablishedOnlyDependsOnRealState()
    {
        FoundingState founded = new FoundingState { sectCreated = true, stage = FoundingStage.CandidateSelection, completed = false };
        FoundingState developing = new FoundingState { sectCreated = true, stage = FoundingStage.Cave, completed = false };
        FoundingState developed = new FoundingState { sectCreated = true, stage = FoundingStage.Completed, completed = true };
        FoundingState beforeFounding = new FoundingState { sectCreated = false, stage = FoundingStage.CandidateSelection, completed = false };

        Assert.IsTrue(GameFlowPermission.IsSectEstablished(founded),
            "sectCreated 是真实状态，不要求 stage 或 completed");
        Assert.IsTrue(GameFlowPermission.IsSectEstablished(developing));
        Assert.IsTrue(GameFlowPermission.IsSectEstablished(developed));
        Assert.IsFalse(GameFlowPermission.IsSectEstablished(beforeFounding));
        Assert.IsFalse(GameFlowPermission.IsFoundingDevelopmentComplete(developing));
        Assert.IsTrue(GameFlowPermission.IsFoundingDevelopmentComplete(developed));
        Assert.IsFalse(GameFlowPermission.HasReachedCave(founded));
        Assert.IsTrue(GameFlowPermission.HasReachedCave(developing));
    }

    [Test]
    public void OrdinaryMissionVisibility_RequiresSectCreatedInsteadOfDevelopmentComplete()
    {
        PlayerManager player = Add<PlayerManager>("Player");
        MissionManager manager = Add<MissionManager>("Missions");
        PlayerManager.Instance = player;
        MissionManager.Instance = manager;
        player.playerData.founding = new FoundingState
        {
            initialized = true,
            sectCreated = false,
            completed = false,
            stage = FoundingStage.Cave,
            village = new VillageState(),
            externalThreat = new ActiveThreatState()
        };
        MissionData ordinary = new MissionData { id = "perm-ordinary", missionRank = 1 };

        Assert.IsFalse(manager.IsMissionVisible(ordinary), "发展未完成前普通任务仍应按宗门成立状态解锁");
        player.playerData.founding.sectCreated = true;
        Assert.IsTrue(manager.IsMissionVisible(ordinary), "选址完成即宗门成立，普通任务应立即可见");
        Assert.IsFalse(player.playerData.founding.completed);
    }

    private T Add<T>(string name) where T : Component
    {
        GameObject obj = new GameObject(name);
        objects.Add(obj);
        return obj.AddComponent<T>();
    }
}
