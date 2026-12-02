using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using NUnit.Framework;
using UnityEngine;

public class SectVitalityTests
{
    private readonly List<Object> objects = new List<Object>();

    [SetUp]
    public void SetUp()
    {
        PlayerManager.Instance = null;
        WarehouseManager.Instance = null;
        ItemDatabase.Instance = null;
        MissionManager.Instance = null;
        NPCManager.Instance = null;
        RewardManager.Instance = null;
        UIManager.Instance = null;
        TimeManager.Instance = null;
        typeof(EventManager).GetProperty("Instance").SetValue(null, null);
        typeof(SaveManager).GetProperty("Instance").SetValue(null, null);
        ExternalThreatRules.ResetForTests();
        FoundingRules.ResetCatalogForTests();
    }

    [TearDown]
    public void TearDown()
    {
        foreach (Object item in objects) Object.DestroyImmediate(item);
        objects.Clear();
        PlayerManager.Instance = null;
        WarehouseManager.Instance = null;
        ItemDatabase.Instance = null;
        MissionManager.Instance = null;
        NPCManager.Instance = null;
        RewardManager.Instance = null;
        UIManager.Instance = null;
        TimeManager.Instance = null;
        typeof(EventManager).GetProperty("Instance").SetValue(null, null);
        typeof(SaveManager).GetProperty("Instance").SetValue(null, null);
        ExternalThreatRules.ResetForTests();
        FoundingRules.ResetCatalogForTests();
    }

    [Test]
    public void CombatPower_UsesRealmExperienceAndEquipmentWithoutLegacyTechniqueFlatBonus()
    {
        CreatePlayerWithTechnique("chiyang", 100);
        NPCRuntime npc = CreateRuntime(10, 8, 9, 7, CultivationRealm.QiRefining, 140);
        Assert.AreEqual(10 * 2 + 8 + 9 * 2 + 7 + 100 + 20 + 6,
            CharacterCapabilityRules.CalculateCombatPower(npc, 6));
    }

    [Test]
    public void CandidateGeneration_ProducesDifferentCombatPowerValues()
    {
        List<FounderCandidateData> candidates = FoundingRules.GenerateCandidates(418);
        Assert.AreEqual(10, candidates.Count);
        Assert.Greater(candidates.Select(CharacterCapabilityRules.CalculateCandidateCombatPower).Distinct().Count(), 1);
    }

    [Test]
    public void TechniqueCatalog_UsesApprovedLightweightProfiles()
    {
        Assert.AreEqual(1.08f, TechniqueRules.Get("qingmu").absorptionMultiplier);
        Assert.AreEqual(1.08f, TechniqueRules.Get("chiyang").refiningMultiplier);
        Assert.AreEqual(0.05f, TechniqueRules.Get("taixu").stabilityModifier);
        Assert.IsTrue(TechniqueRules.Get("qingmu").tags.Contains("alchemy"));
    }

    [Test]
    public void MissionCapability_EvaluatesInsufficientQualifiedAndExcellent()
    {
        MissionData data = new MissionData { requiredAttack = 10, requiredCombatPower = 70, excellentScore = 130 };
        NPCRuntime weak = CreateRuntime(9, 1, 1, 1, CultivationRealm.Mortal, 0);
        Assert.AreEqual(MissionResultTier.Insufficient, CharacterCapabilityRules.EvaluateMission(data, weak).tier);

        NPCRuntime qualified = CreateRuntime(10, 15, 15, 10, CultivationRealm.Mortal, 0);
        Assert.AreEqual(MissionResultTier.Qualified, CharacterCapabilityRules.EvaluateMission(data, qualified).tier);

        data.preferredTraitIds = new List<string> { "diligent" };
        data.preferredTechniqueTags = new List<string> { "combat" };
        PlayerManager player = CreatePlayerWithTechnique("chiyang", 100);
        Assert.IsTrue(player.LearnTechnique(qualified, "chiyang", true, true));
        player.AddTechniqueUnderstanding(100f, qualified);
        qualified.Character.AddTrait("diligent");
        data.excellentScore = 120;
        MissionCapabilityEvaluation excellent = CharacterCapabilityRules.EvaluateMission(data, qualified);
        Assert.IsTrue(excellent.techniqueMatched);
        Assert.IsTrue(excellent.traitMatched);
        Assert.AreEqual(MissionResultTier.Excellent, excellent.tier);
    }

    [Test]
    public void MissionSnapshot_PersistsCapabilityTierAndScore()
    {
        MissionData data = new MissionData { id = "snapshot", requiredAttack = 10 };
        NPCRuntime npc = CreateRuntime(15, 1, 1, 1, CultivationRealm.Mortal, 0);
        Mission mission = new Mission(data, new MissionSaveData { state = MissionState.Active }, npc);
        MissionSaveData saved = mission.ToSaveData();
        Assert.IsTrue(saved.hasCapabilitySnapshot);
        Assert.AreEqual(mission.CapabilityScore, saved.capabilityScore);
        Assert.AreEqual(mission.ResultTier, saved.resultTier);
    }

    [Test]
    public void CultivationPower_IsContinuousAcrossLayerAndDoesNotRewriteBaseAttributes()
    {
        NPCRuntime npc = CreateRuntime(5, 5, 5, 5, CultivationRealm.QiRefining, 0);
        Assert.AreEqual(50, npc.CombatPower);
        Assert.AreEqual(0, CharacterCapabilityRules.CalculateCultivationCombatPower(npc));
        int previous = npc.CombatPower;
        for (int totalProgress = 0; totalProgress <= 300; totalProgress++)
        {
            npc.Character.realmLayer = totalProgress == 300 ? 3 : totalProgress / 100 + 1;
            npc.Character.naqiProgress = totalProgress == 300 ? 100 : totalProgress % 100;
            Assert.GreaterOrEqual(npc.CombatPower, previous, "进入新层不能损失已经获得的战力");
            previous = npc.CombatPower;
        }
        Assert.AreEqual(60, CharacterCapabilityRules.CalculateCultivationCombatPower(npc));
        Assert.AreEqual(110, npc.CombatPower);
        Assert.AreEqual(5, npc.Attack);
        Assert.AreEqual(5, npc.Physique);
        Assert.AreEqual(0, npc.CombatExperience);
        npc.Character.realmLayer = 9;
        npc.Character.naqiProgress = 200;
        Assert.AreEqual(60, CharacterCapabilityRules.CalculateCultivationCombatPower(npc));
        npc.Character.realm = CultivationRealm.Foundation;
        Assert.AreEqual(0, CharacterCapabilityRules.CalculateCultivationCombatPower(npc), "本版只映射现有炼气成长范围");
    }

    [Test]
    public void CultivationPower_CanChangeCombatQualificationButCannotBypassAttackOrIntelligence()
    {
        NPCRuntime npc = CreateRuntime(5, 5, 5, 5, CultivationRealm.QiRefining, 0);
        npc.Data.intelligence = 5;
        MissionData data = new MissionData { requiredCombatPower = 60 };
        Assert.AreEqual(MissionResultTier.Insufficient, CharacterCapabilityRules.EvaluateMission(data, npc).tier);
        npc.Character.naqiProgress = 50;
        Assert.AreEqual(60, npc.CombatPower);
        Assert.AreEqual(MissionResultTier.Qualified, CharacterCapabilityRules.EvaluateMission(data, npc).tier);
        data.requiredAttack = 6;
        Assert.AreEqual(MissionResultTier.Insufficient, CharacterCapabilityRules.EvaluateMission(data, npc).tier);
        data.requiredAttack = 0;
        data.requiredIntelligence = 6;
        Assert.AreEqual(MissionResultTier.Insufficient, CharacterCapabilityRules.EvaluateMission(data, npc).tier);
    }

    [Test]
    public void MissionSnapshot_PreservesDispatchedCultivationContributionAfterGrowthAndRoundTrip()
    {
        NPCRuntime npc = CreateRuntime(5, 5, 5, 5, CultivationRealm.QiRefining, 0);
        npc.Character.naqiProgress = 50;
        MissionData data = new MissionData { id = "growth-snapshot", requiredCombatPower = 60 };
        Mission mission = new Mission(data, new MissionSaveData { state = MissionState.Active }, npc);
        Assert.AreEqual(10, mission.CultivationCombatPowerContribution);
        Assert.AreEqual(100, mission.CapabilityScore);
        npc.Character.realmLayer = 3;
        npc.Character.naqiProgress = 100;
        mission.CaptureCapabilitySnapshot();
        MissionSaveData saved = JsonConvert.DeserializeObject<MissionSaveData>(JsonConvert.SerializeObject(mission.ToSaveData()));
        Mission restored = new Mission(data, saved, npc);
        Assert.AreEqual(10, restored.CultivationCombatPowerContribution);
        Assert.AreEqual(100, restored.CapabilityScore);
        Assert.AreEqual(MissionResultTier.Qualified, restored.ResultTier);
        Assert.AreEqual(60, CharacterCapabilityRules.CalculateCultivationCombatPower(npc));
    }

    [Test]
    public void SuccessfulGrowthApplication_RecordsActionDayBeforeDelayedRewardAndRemainsHistorical()
    {
        ItemDatabase.Instance = Add<ItemDatabase>("Items");
        InventoryTestCatalog.Register(ItemDatabase.Instance,
            Enumerable.Range(0, 10).Select(index => "filled_" + index).ToArray());
        PlayerManager.Instance = Add<PlayerManager>("Player");
        WarehouseManager.Instance = Add<WarehouseManager>("Warehouse");
        NPCManager.Instance = Add<NPCManager>("NPCs");
        RewardManager.Instance = Add<RewardManager>("Rewards");
        MissionManager.Instance = Add<MissionManager>("Missions");
        PlayerManager player = PlayerManager.Instance;
        WarehouseManager warehouse = WarehouseManager.Instance;
        MissionManager missions = MissionManager.Instance;
        NPCRuntime npc = CreateRuntime(5, 5, 5, 5, CultivationRealm.QiRefining, 0);
        npc.Character.naqiProgress = 50;
        player.playerData.founding.selectedFounderIds.Add(npc.CharacterId);
        warehouse.warehouseData.items.Clear();
        for (int index = 0; index < warehouse.GetCapacity(); index++)
            warehouse.warehouseData.items.Add(new ItemStack { itemId = "filled_" + index, count = 1 });
        Mission mission = new Mission(new MissionData
        {
            id = "growth-application", name = "成长边界任务", needDays = 1, requiredCombatPower = 60,
            itemRewards = new List<ItemReward> { new ItemReward { itemId = FacilityRules.BasicMaterialId, count = 2 } }
        });
        mission.StartMission(npc);
        missions.AddActiveMission(mission);
        missions.ProcessDay(7);
        FoundingState state = player.playerData.founding;
        Assert.AreEqual(MissionState.AwaitingReward, mission.State);
        Assert.AreEqual(7, state.firstGrowthAppliedDay);
        Assert.AreEqual(npc.CharacterId, state.firstGrowthAppliedCharacterId);
        Assert.AreEqual(-1, state.firstLaborDeliveryDay, "普通任务奖励不能冒充村民供给");
        warehouse.RemoveItem("filled_0", 1);
        npc.Character.realmLayer = 3;
        npc.Character.naqiProgress = 100;
        Assert.IsTrue(missions.TryClaimReward(mission, out string reason), reason);
        Assert.IsFalse(missions.TryClaimReward(mission, out _));
        Assert.AreEqual(7, state.firstGrowthAppliedDay);
        Assert.AreEqual(10, mission.CultivationCombatPowerContribution);
        npc.Character.health = HealthState.Dead;
        Assert.IsFalse(player.RecordFirstGrowthApplied(npc.CharacterId, 60, 12));
        FoundingState restored = JsonConvert.DeserializeObject<FoundingState>(JsonConvert.SerializeObject(state));
        Assert.AreEqual(7, restored.firstGrowthAppliedDay);
        Assert.AreEqual(npc.CharacterId, restored.firstGrowthAppliedCharacterId);
    }

    [TestCase(0, 50, true)]
    [TestCase(50, 0, true)]
    [TestCase(60, 0, true)]
    [TestCase(60, 50, false)]
    public void GrowthApplication_RequiresCombatEvaluationPositiveDispatchedContributionAndFounder(
        int requiredCombatPower, float progress, bool founder)
    {
        PlayerManager.Instance = Add<PlayerManager>("Player");
        WarehouseManager.Instance = Add<WarehouseManager>("Warehouse");
        NPCManager.Instance = Add<NPCManager>("NPCs");
        RewardManager.Instance = Add<RewardManager>("Rewards");
        MissionManager.Instance = Add<MissionManager>("Missions");
        NPCRuntime npc = CreateRuntime(5, 5, 5, 5, CultivationRealm.QiRefining, 0);
        npc.Character.naqiProgress = progress;
        if (founder) PlayerManager.Instance.playerData.founding.selectedFounderIds.Add(npc.CharacterId);
        Mission mission = new Mission(new MissionData
        {
            id = "not-growth-evidence", name = "证据排除任务", needDays = 1,
            requiredCombatPower = requiredCombatPower, itemRewards = new List<ItemReward>()
        });
        mission.StartMission(npc);
        MissionManager.Instance.AddActiveMission(mission);
        npc.Character.naqiProgress = 100;
        MissionManager.Instance.ProcessDay(4);
        Assert.AreEqual(-1, PlayerManager.Instance.playerData.founding.firstGrowthAppliedDay);
    }

    [Test]
    public void ScheduledThreat_InvestigationIsVisibleAndCompletesBeforeActivation()
    {
        PlayerManager.Instance = Add<PlayerManager>("Player");
        WarehouseManager.Instance = Add<WarehouseManager>("Warehouse");
        NPCManager.Instance = Add<NPCManager>("NPCs");
        MissionManager.Instance = Add<MissionManager>("Missions");
        MissionManager manager = MissionManager.Instance;
        ActiveThreatState state = PlayerManager.Instance.playerData.founding.externalThreat;
        state.threatId = ExternalThreatRules.QingshiThreatId;
        state.status = ExternalThreatStatus.Scheduled;
        state.scheduledDay = 10;
        manager.LoadMissionsFromJson();
        MissionData investigation = manager.GetMissionPool().Single(data => data.threatMissionKind == ThreatMissionKind.Investigation);
        Assert.IsTrue(manager.IsMissionVisible(investigation));
        NPCRuntime npc = CreateRuntime(5, 5, 5, 5, CultivationRealm.QiRefining, 0);
        Assert.IsTrue(manager.CanTriggerMission(investigation.id, npc, out string reason), reason);
        manager.TriggerMission(investigation.id, npc);
        for (int day = 1; day <= investigation.needDays; day++) manager.ProcessDay(day);
        Assert.AreEqual(ExternalThreatStatus.Scheduled, state.status);
        Assert.Greater(state.intelligence, 0);
        int intelligence = state.intelligence;
        ExternalThreatRules.ProcessDay(10);
        Assert.AreEqual(ExternalThreatStatus.Active, state.status);
        Assert.AreEqual(intelligence, state.intelligence, "正式激活保留预警期调查所得");
        state.intelligence = 100;
        Assert.IsFalse(manager.IsMissionVisible(investigation));
    }

    [Test]
    public void SubmittedResponse_CannotBeBypassedByReplacingAnAutonomousMission()
    {
        PlayerManager.Instance = Add<PlayerManager>("Player");
        NPCManager.Instance = Add<NPCManager>("NPCs");
        MissionManager.Instance = Add<MissionManager>("Missions");
        TimeManager.Instance = Add<TimeManager>("Time");
        TimeManager.Instance.RestoreDay(4);
        MissionManager manager = MissionManager.Instance;
        NPCRuntime npc = CreateRuntime(5, 5, 5, 5, CultivationRealm.QiRefining, 0);
        Mission mission = new Mission(new MissionData
        {
            id = "disciple_ai_response_guard", name = "自主任务", isPlayerAssignable = false,
            needDays = 2, nodes = new List<MissionNodeData>()
        });
        mission.StartMission(npc);
        manager.AddActiveMission(mission);
        ActiveThreatState state = PlayerManager.Instance.playerData.founding.externalThreat;
        state.threatId = ExternalThreatRules.QingshiThreatId;
        state.status = ExternalThreatStatus.Active;
        state.responseDay = 5;
        state.selectedCharacterIds.Add(npc.CharacterId);
        Assert.IsFalse(manager.CanDispatchOrCancelAutonomous(npc));
        Assert.IsFalse(manager.TryCancelAutonomousMission(npc, out string reason));
        StringAssert.Contains("护村", reason);
        Assert.AreEqual(MissionState.Active, mission.State);
        state.responseDay = -1;
        Assert.IsTrue(manager.CanDispatchOrCancelAutonomous(npc));
        Assert.IsTrue(manager.TryCancelAutonomousMission(npc, out reason), reason);
        Assert.AreEqual(MissionState.Cancelled, mission.State);
    }

    [Test]
    public void ProtectionArrayAvailability_ReducesFailureInjuryWithoutUpgradeApi()
    {
        Assert.AreEqual(3, FacilityRules.FailureInjuryDays(false));
        Assert.AreEqual(1, FacilityRules.FailureInjuryDays(true));
        GameObject go = new GameObject("Player");
        objects.Add(go);
        PlayerManager player = go.AddComponent<PlayerManager>();
        player.SetFacilityAvailableForStory(FacilityType.MissionHall, false);
        Assert.IsFalse(player.HasFacility(FacilityType.MissionHall));
    }

    [Test]
    public void V4Migration_FillsGeneratedCombatDefaults()
    {
        GameState state = new GameState
        {
            version = 4,
            sect = new PlayerData(),
            characters = new List<CharacterState>
            {
                new CharacterState { hasGeneratedProfile = true, baseComprehension = 14, baseCombatComprehension = 0, combatExperience = -3 }
            }
        };
        SaveManager.MigrateState(state);
        Assert.AreEqual(SaveDataVersion.Current, state.version);
        Assert.AreEqual(14, state.characters[0].baseCombatComprehension);
        Assert.AreEqual(0, state.characters[0].combatExperience);
    }

    [Test]
    public void AwaitingExcellentCombatReward_GrantsCombatExperienceWhenClaimed()
    {
        PlayerManager.Instance = Add<PlayerManager>("Player");
        WarehouseManager.Instance = Add<WarehouseManager>("Warehouse");
        RewardManager.Instance = Add<RewardManager>("Rewards");
        MissionManager manager = Add<MissionManager>("Missions");
        MissionManager.Instance = manager;
        MissionData data = new MissionData { id = "combat-claim", name = "战斗任务", missionType = MissionType.Combat };
        NPCRuntime npc = CreateRuntime(10, 10, 10, 10, CultivationRealm.QiRefining, 0);
        Mission mission = new Mission(data, new MissionSaveData
        {
            state = MissionState.AwaitingReward,
            reward = new Reward(),
            hasCapabilitySnapshot = true,
            capabilityScore = 150,
            resultTier = MissionResultTier.Excellent
        }, npc);

        manager.AddActiveMission(mission);
        Assert.IsTrue(manager.TryClaimReward(mission, out string reason), reason);
        Assert.AreEqual(5, npc.CombatExperience);
        Assert.AreEqual(MissionState.Completed, mission.State);
    }

    [Test]
    public void FailedCombatMission_GrantsOneExperienceAndRecordsTier()
    {
        PlayerManager.Instance = Add<PlayerManager>("Player");
        NPCManager.Instance = Add<NPCManager>("NPCs");
        MissionManager manager = Add<MissionManager>("Missions");
        MissionManager.Instance = manager;
        NPCRuntime npc = CreateRuntime(5, 5, 5, 5, CultivationRealm.Mortal, 0);
        Mission mission = new Mission(new MissionData
        {
            id = "combat-failure",
            name = "战斗失败测试",
            missionType = MissionType.Combat,
            requiredCombatPower = 999,
            needDays = 1
        });
        mission.StartMission(npc);

        manager.EvaluateMission(mission);

        Assert.AreEqual(1, npc.CombatExperience);
        Assert.AreEqual(MissionState.Failed, mission.State);
        Assert.IsTrue(npc.Character.lifeRecords.Any(item => item.text.Contains("能力不足")));
    }

    [Test]
    public void ExcellentReward_AddsHalfSpiritStonesAndCultivationButNotOtherItems()
    {
        Mission mission = new Mission(new MissionData { id = "excellent-bonus" },
            new MissionSaveData
            {
                state = MissionState.Active,
                hasCapabilitySnapshot = true,
                resultTier = MissionResultTier.Excellent,
                reward = new Reward
                {
                    Items = new List<ItemReward>
                    {
                        new ItemReward { itemId = "item", count = 2 },
                        new ItemReward { itemId = FacilityRules.SpiritStoneId, count = 3 }
                    }
                }
            }, null);

        mission.ApplyExcellentRewardBonus();

        Assert.AreEqual(4, mission.Reward.Items.Single(item =>
            item.itemId == FacilityRules.SpiritStoneId).count);
        Assert.AreEqual(2, mission.Reward.Items[0].count);
    }

    [Test]
    public void StateDrivenMissions_UseReputationAndIgnoreDayRandomness()
    {
        PlayerManager player = Add<PlayerManager>("Player");
        PlayerManager.Instance = player;
        player.playerData.founding.sectCreated = true;
        player.playerData.founding.completed = true;
        player.playerData.founding.stage = FoundingStage.Completed;
        MissionManager manager = Add<MissionManager>("Missions");
        MissionManager.Instance = manager;
        manager.LoadMissionsFromJson();

        MissionData rankTwo = new MissionData { id = "rank-two", missionRank = 2 };
        MissionData rankThree = new MissionData { id = "rank-three", missionRank = 3 };
        Assert.IsFalse(manager.IsMissionVisible(rankTwo));
        player.playerData.reputation = 100;
        Assert.IsTrue(manager.IsMissionVisible(rankTwo));
        Assert.IsFalse(manager.IsMissionVisible(rankThree));
        player.playerData.reputation = 300;
        Assert.IsTrue(manager.IsMissionVisible(rankThree));

        manager.RefreshDailyCandidates(1, true);
        string[] first = manager.GetDailyMissionCandidateIds().ToArray();
        manager.RefreshDailyCandidates(99, true);
        CollectionAssert.AreEqual(first, manager.GetDailyMissionCandidateIds());
    }

    [Test]
    public void UIManager_AssignsVisualOrderFromPanelStack()
    {
        UIManager manager = Add<UIManager>("UI");
        GameObject first = new GameObject("First", typeof(RectTransform));
        GameObject second = new GameObject("Second", typeof(RectTransform));
        objects.Add(first);
        objects.Add(second);
        first.SetActive(false);
        second.SetActive(false);
        bool secondClosed = false;

        manager.OpenPanel(first);
        manager.OpenPanel(second, () => secondClosed = true);
        Assert.Greater(second.GetComponent<Canvas>().sortingOrder, first.GetComponent<Canvas>().sortingOrder);

        manager.CloseTopPanel();
        Assert.IsTrue(secondClosed);
        Assert.IsFalse(second.activeSelf);
        Assert.IsTrue(first.activeSelf);
    }

    private PlayerManager CreatePlayerWithTechnique(string techniqueId, int understanding)
    {
        GameObject go = new GameObject("Player");
        objects.Add(go);
        PlayerManager player = go.AddComponent<PlayerManager>();
        PlayerManager.Instance = player;
        player.playerData.founding.selectedTechniqueId = techniqueId;
        player.playerData.techniqueLibrary.Add(new SectTechniqueState { techniqueId = techniqueId });
        return player;
    }

    private NPCRuntime CreateRuntime(int attack, int agility, int physique, int combatComprehension,
        CultivationRealm realm, int combatExperience)
    {
        NPCData data = ScriptableObject.CreateInstance<NPCData>();
        objects.Add(data);
        data.npcID = System.Guid.NewGuid().ToString("N");
        data.npcName = "test";
        data.attack = attack;
        data.agility = agility;
        data.physique = physique;
        data.combatComprehension = combatComprehension;
        CharacterState state = new CharacterState
        {
            characterId = data.npcID,
            baseAttack = attack,
            baseAgility = agility,
            basePhysique = physique,
            baseCombatComprehension = combatComprehension,
            realm = realm,
            combatExperience = combatExperience
        };
        string techniqueId = PlayerManager.Instance?.playerData?.founding?.selectedTechniqueId;
        if (!string.IsNullOrWhiteSpace(techniqueId))
        {
            state.mainTechniqueId = techniqueId;
            state.techniqueProgresses.Add(new PersonalTechniqueProgress { techniqueId = techniqueId, understanding = 100f });
        }
        return new NPCRuntime(data, state);
    }

    private T Add<T>(string name) where T : Component
    {
        GameObject item = new GameObject(name);
        objects.Add(item);
        return item.AddComponent<T>();
    }
}
