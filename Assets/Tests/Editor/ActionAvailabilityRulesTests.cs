using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Cultivation4X.WorldMap;
using Newtonsoft.Json;
using NUnit.Framework;
using UnityEngine;

public class ActionAvailabilityRulesTests
{
    private const BindingFlags PrivateInstance = BindingFlags.NonPublic | BindingFlags.Instance;
    private readonly List<Object> created = new List<Object>();
    private MissionManager missions;
    private PlayerManager player;
    private WarehouseManager warehouse;
    private NPCRuntime actor;

    [SetUp]
    public void SetUp()
    {
        ClearSingletons();
        player = Add<PlayerManager>(); PlayerManager.Instance = player;
        warehouse = Add<WarehouseManager>(); WarehouseManager.Instance = warehouse;
        warehouse.warehouseData.items.Clear();
        NPCManager.Instance = Add<NPCManager>();
        missions = Add<MissionManager>(); MissionManager.Instance = missions;
        missions.LoadMissionsFromJson();
        RewardManager.Instance = Add<RewardManager>();
        actor = CreateActor("availability_actor");
        warehouse.AddItem(FacilityRules.SpiritStoneId, 100);
        warehouse.AddItem(FacilityRules.BasicMaterialId, 10);
    }

    [TearDown]
    public void TearDown()
    {
        foreach (Object item in created) if (item != null) Object.DestroyImmediate(item);
        created.Clear();
        ClearSingletons();
        WorldMapSession.Set(null, null);
    }

    [Test]
    public void ListPreview_RequiresActualActorBeforeExecution()
    {
        MissionData data = Register("test_player");
        ActionAvailability preview = ActionAvailabilityRules.QueryMission(data, null, ActionDecisionContext.ForPlayer());
        Assert.IsTrue(preview.Visible);
        Assert.IsTrue(preview.CanSelect);
        Assert.IsFalse(preview.CanExecute);
        Assert.AreEqual(ActionBlockReason.ActorRequired, preview.ReasonCode);
        Assert.IsTrue(ActionAvailabilityRules.QueryMission(data, actor, ActionDecisionContext.ForPlayer()).CanExecute);
    }

    [TestCase("missing")]
    [TestCase("materials")]
    [TestCase("labor")]
    [TestCase("injury")]
    public void RejectedPlayerSubmission_PreservesAutonomousMissionAndInventory(string failure)
    {
        Mission old = StartOldAutonomous();
        MissionData next = Register("test_replacement");
        if (failure == "materials") next.itemCosts.Add(new ItemReward { itemId = FacilityRules.BasicMaterialId, count = 11 });
        if (failure == "labor") next.laborCost = 1;
        if (failure == "injury") actor.Character.health = HealthState.LightInjury;
        string oldMission = JsonConvert.SerializeObject(old.ToSaveData());
        string oldCharacter = JsonConvert.SerializeObject(actor.Character);
        string inventory = JsonConvert.SerializeObject(warehouse.warehouseData);
        Assert.IsFalse(missions.TryTriggerMission(failure == "missing" ? "absent" : next.id, actor, out _));
        Assert.AreSame(old, actor.CurrentMission);
        Assert.AreEqual(oldMission, JsonConvert.SerializeObject(old.ToSaveData()));
        Assert.AreEqual(oldCharacter, JsonConvert.SerializeObject(actor.Character));
        Assert.AreEqual(inventory, JsonConvert.SerializeObject(warehouse.warehouseData));
        Assert.IsFalse(missions.IsSubmittingMission);
    }

    [Test]
    public void SuccessfulReplacement_CostNotificationIsInsideSaveProtectionAndRegistersExactlyOnce()
    {
        Mission old = StartOldAutonomous();
        MissionData next = Register("test_replacement");
        next.itemCosts.Add(new ItemReward { itemId = FacilityRules.BasicMaterialId, count = 2 });
        bool observed = false;
        bool protectionObserved = false;
        bool reentryRejected = false;
        warehouse.OnInventoryChanged += () =>
        {
            observed = true;
            protectionObserved = missions.IsSubmittingMission;
            reentryRejected = !missions.TryTriggerMission(next.id, actor, out _);
        };
        Assert.IsTrue(missions.TryTriggerMission(next.id, actor, out string reason), reason);
        Assert.IsTrue(observed);
        Assert.IsTrue(protectionObserved);
        Assert.IsTrue(reentryRejected, "同步通知不得重入提交");
        Assert.IsFalse(missions.IsSubmittingMission);
        Assert.AreEqual(MissionState.Cancelled, old.State);
        Assert.AreEqual(next.id, actor.CurrentMission.Data.id);
        Assert.AreEqual(1, missions.GetActiveMissions().Count);
        Assert.AreEqual(8, warehouse.GetItemCount(FacilityRules.BasicMaterialId));
    }

    [Test]
    public void AwaitingReward_ReleasesFacilityForPlayerAndAutonomousQueries()
    {
        MissionData recipe = Register("test_facility");
        recipe.isFacilityAction = recipe.requiresFacility = true;
        recipe.requiredFacility = FacilityType.AlchemyRoom;
        Mission finished = new Mission(recipe);
        finished.StartMission(actor);
        missions.AddActiveMission(finished);
        finished.WaitForReward();
        NPCManager.Instance.Recover(actor);
        Assert.IsNull(ActionAvailabilityRules.GetFacilityOccupant(FacilityType.AlchemyRoom));
        Assert.IsTrue(ActionAvailabilityRules.QueryMission(recipe, actor, ActionDecisionContext.ForPlayer()).CanExecute);
        Assert.IsTrue(ActionAvailabilityRules.QueryMission(recipe, actor, ActionDecisionContext.ForAutonomous(0)).CanExecute);
        Assert.That(missions.GetActiveMissions(), Has.Member(finished));
    }

    [TestCase("nodes")]
    [TestCase("cost")]
    [TestCase("story")]
    [TestCase("world_event")]
    [TestCase("map")]
    public void AutonomousPreselectionAndSubmission_RejectTheSameSourceRestrictions(string restriction)
    {
        MissionData data = Register("disciple_ai_restricted");
        data.isPlayerAssignable = false;
        if (restriction == "nodes") data.nodes.Add(new MissionNodeData());
        if (restriction == "cost") data.itemCosts.Add(new ItemReward { itemId = FacilityRules.BasicMaterialId, count = 1 });
        if (restriction == "story") data.isStoryAction = true;
        if (restriction == "world_event") data.missionType = MissionType.WorldEvent;
        if (restriction == "map") data.generatedByMap = true;
        ActionDefinition action = Action(data.id);
        ActionAvailability query = ActionAvailabilityRules.QueryAction(actor, Identity(), action,
            new ActionEvaluationContext { CurrentDay = 0 });
        Assert.IsFalse(query.CanExecute);
        Assert.IsNull(DiscipleMissionBridge.StartAutonomousMission(action, actor, out string reason));
        Assert.AreEqual(query.Reason, reason);
        Assert.IsNull(actor.CurrentMission);
        Assert.IsEmpty(missions.GetActiveMissions());
    }

    [Test]
    public void AutonomousOnlyTemplate_IsNotPlayerVisibleButUsesExistingMissionExecution()
    {
        MissionData data = Register("disciple_ai_only"); data.isPlayerAssignable = false;
        Assert.IsFalse(ActionAvailabilityRules.QueryMission(data, actor, ActionDecisionContext.ForPlayer()).CanExecute);
        Mission started = DiscipleMissionBridge.StartAutonomousMission(Action(data.id), actor, out string reason);
        Assert.IsNotNull(started, reason);
        Assert.AreSame(started, actor.CurrentMission);
        Assert.That(missions.GetActiveMissions(), Has.Member(started));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void DecisionRecord_IsWrittenOnlyAfterSuccessfulSubmission(bool missingNpcSystem)
    {
        MissionData data = Register("disciple_ai_decision"); data.isPlayerAssignable = false;
        ActionDefinition action = Action(data.id);
        DiscipleAIConfig config = new DiscipleAIConfig(); config.Actions.Add(action);
        DiscipleDecisionManager decision = Add<DiscipleDecisionManager>();
        if (missingNpcSystem) NPCManager.Instance = null;
        Assert.IsTrue(ActionAvailabilityRules.QueryAction(actor, Identity(), action,
            new ActionEvaluationContext { CurrentDay = 1 }).CanExecute, "先证明候选有效，随后提交才拒绝");
        typeof(DiscipleDecisionManager).GetMethod("ProcessDecisions", PrivateInstance).Invoke(decision,
            new object[] { new List<NPCRuntime> { actor }, config, Identity(), 1 });
        Assert.AreEqual(!missingNpcSystem, ExperienceGenerator.HasDecisionRecordOn(actor, 1));
        Assert.AreEqual(!missingNpcSystem, actor.CurrentMission != null);
    }

    [Test]
    public void EffectiveDuration_MatchesRuntimeAndAutonomousMonthBoundary()
    {
        MissionData data = Register("test_effective_duration");
        data.needDays = 2;
        data.isFacilityAction = data.requiresFacility = true;
        data.requiredFacility = FacilityType.AlchemyRoom;
        Assert.AreEqual(2, ActionAvailabilityRules.GetActualDuration(data));
        ActionAvailability lastDay = ActionAvailabilityRules.QueryMission(data, actor, ActionDecisionContext.ForAutonomous(29));
        Assert.AreEqual(30, lastDay.FirstExecutionDay);
        Assert.AreEqual(ActionBlockReason.ScheduleConflict, lastDay.ReasonCode);
        Assert.IsTrue(missions.TryTriggerMission(data.id, actor, out string reason), reason);
        Assert.AreEqual(2, actor.CurrentMission.RemainingDays);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void MapRejection_DuplicateAwaitingRewardOrMissingTemplateDoesNotCancelOldMission(bool missingTemplate)
    {
        WorldMap map = WorldGenerator.Generate(new MapGenerationSettings { width = 16, height = 16, seed = 773 });
        WorldMapSession.Set(map, new WorldMapProgressState());
        MapMissionContext context = new MapMissionContext { actionType = MapActionType.Explore, targetCellIndex = 0 };
        ActionAvailability initial = ActionAvailabilityRules.QueryMap(context, null, ActionDecisionContext.ForPlayer());
        Assert.IsTrue(initial.CanSelect, initial.Reason);
        if (missingTemplate) Templates.Remove(WorldMapContentRules.ExploreMissionId);
        else
        {
            Mission existing = new Mission(missions.GetMissionData(WorldMapContentRules.ExploreMissionId));
            existing.ConfigureMapMission(context, new Reward());
            existing.StartMission(actor);
            existing.WaitForReward();
            NPCManager.Instance.Recover(actor);
            missions.AddActiveMission(existing);
        }
        Mission old = StartOldAutonomous();
        string before = JsonConvert.SerializeObject(old.ToSaveData());
        Assert.AreEqual(missingTemplate ? ActionBlockReason.MissingDefinition : ActionBlockReason.DuplicateTarget,
            ActionAvailabilityRules.QueryMap(context, actor, ActionDecisionContext.ForPlayer()).ReasonCode);
        Assert.IsFalse(missions.TryStartMapMission(context, actor, out _));
        Assert.AreSame(old, actor.CurrentMission);
        Assert.AreEqual(before, JsonConvert.SerializeObject(old.ToSaveData()));
    }

    [Test]
    public void LegacyNode_OccupiedActorRejectsChildEventBeforeAnyItemConsumption()
    {
        RandomEventManager legacy = Add<RandomEventManager>(); RandomEventManager.Instance = legacy;
        MissionData child = Register("legacy_child");
        ((Dictionary<string, MissionData>)typeof(RandomEventManager).GetField("eventTemplates", PrivateInstance)
            .GetValue(legacy))[child.id] = child;
        MissionData parent = Register("legacy_parent");
        parent.nodes.Add(new MissionNodeData
        {
            triggerType = "Day", triggerValue = 1,
            options = new List<MissionOptionData> { new MissionOptionData
            {
                requirementType = "None", effects = new List<MissionEffectData>
                {
                    new MissionEffectData { type = "RemoveItem", itemId = FacilityRules.BasicMaterialId, count = 1 },
                    new MissionEffectData { type = "TriggerEvent", eventId = child.id }
                }
            } }
        });
        Mission mission = new Mission(parent); mission.StartMission(actor); missions.AddActiveMission(mission);
        mission.PassOneDay();
        Assert.AreEqual(MissionState.WaitingNode, mission.State);
        mission.SelectOption(0);
        Assert.AreEqual(10, warehouse.GetItemCount(FacilityRules.BasicMaterialId));
        Assert.AreEqual(MissionState.WaitingNode, mission.State);
        Assert.AreSame(mission, actor.CurrentMission);
        Assert.AreEqual(1, missions.GetActiveMissions().Count);
        Assert.IsNotEmpty(mission.NodeFailureReason);
    }

    private Mission StartOldAutonomous()
    {
        MissionData data = Register("disciple_ai_old"); data.isPlayerAssignable = false;
        Mission mission = new Mission(data); mission.StartMission(actor); missions.AddActiveMission(mission);
        return mission;
    }

    private Dictionary<string, MissionData> Templates => (Dictionary<string, MissionData>)
        typeof(MissionManager).GetField("missionTemplates", PrivateInstance).GetValue(missions);

    private MissionData Register(string id)
    {
        MissionData data = new MissionData { id = id, name = id, needDays = 2,
            nodes = new List<MissionNodeData>(), itemRewards = new List<ItemReward>() };
        Templates[id] = data;
        return data;
    }

    private static IdentityDefinition Identity() => DiscipleAIConfigLoader.Load().GetIdentity("inner_disciple");
    private static ActionDefinition Action(string missionId) => new ActionDefinition
        { id = "test_action", missionId = missionId, identityIds = new List<string> { "inner_disciple" } };

    private NPCRuntime CreateActor(string id)
    {
        NPCData data = ScriptableObject.CreateInstance<NPCData>(); created.Add(data);
        data.npcID = data.npcName = id;
        NPCRuntime npc = new NPCRuntime(data);
        ((Dictionary<string, NPCRuntime>)typeof(NPCManager).GetField("npcById", PrivateInstance).GetValue(NPCManager.Instance))[id] = npc;
        ((List<NPCRuntime>)typeof(NPCManager).GetField("runtimes", PrivateInstance).GetValue(NPCManager.Instance)).Add(npc);
        return npc;
    }

    private T Add<T>() where T : Component
    {
        GameObject obj = new GameObject("ActionAvailabilityTest_" + typeof(T).Name); created.Add(obj);
        return obj.AddComponent<T>();
    }

    private static void ClearSingletons()
    {
        PlayerManager.Instance = null; NPCManager.Instance = null; MissionManager.Instance = null;
        WarehouseManager.Instance = null; RewardManager.Instance = null; TimeManager.Instance = null;
        RandomEventManager.Instance = null;
        typeof(EventManager).GetProperty("Instance").SetValue(null, null);
        typeof(SaveManager).GetProperty("Instance").SetValue(null, null);
        typeof(DiscipleDecisionManager).GetProperty("Instance").SetValue(null, null);
        ExternalThreatRules.ResetForTests(); DiscipleAIConfigLoader.ResetForTests();
    }
}
