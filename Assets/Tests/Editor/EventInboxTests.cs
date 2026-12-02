using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using NUnit.Framework;
using UnityEngine;

public class EventInboxTests
{
    private readonly List<Object> created = new List<Object>();

    [SetUp]
    public void SetUp()
    {
        ClearStatics();
    }

    [TearDown]
    public void TearDown()
    {
        foreach (Object item in created) Object.DestroyImmediate(item);
        created.Clear();
        ClearStatics();
    }

    private static void ClearStatics()
    {
        NPCManager.Instance = null;
        MissionManager.Instance = null;
        PlayerManager.Instance = null;
        WarehouseManager.Instance = null;
        TimeManager.Instance = null;
        typeof(EventManager).GetProperty("Instance").SetValue(null, null);
        typeof(SaveManager).GetProperty("Instance").SetValue(null, null);
        typeof(DiscipleDecisionManager).GetProperty("Instance").SetValue(null, null);
        Cultivation4X.WorldMap.WorldMapSession.Clear();
    }

    [Test]
    public void LegacyEventDefinitions_AreMigratedToSourcesAndSafeDefaults()
    {
        EventManager manager = Add<EventManager>("Events");
        manager.LoadDefinitions();
        Assert.GreaterOrEqual(manager.GetDefinitions().Count, 20);
        Assert.IsTrue(manager.GetDefinitions().All(item => item.sources.Count > 0));
        Assert.IsTrue(manager.GetDefinitions().All(item => item.expiresAfterDays > 0));
        Assert.IsTrue(manager.GetDefinitions().All(item => !string.IsNullOrEmpty(item.defaultOptionId)));
        Assert.AreEqual("destroy", manager.GetDefinitions().Single(item => item.id == "forbidden_method").defaultOptionId);
        Assert.AreEqual("mark", manager.GetDefinitions().Single(item => item.id == "dangerous_ruins").defaultOptionId);
        Assert.AreEqual("contain", manager.GetDefinitions().Single(item => item.id == "alchemy_fire").defaultOptionId);
    }

    [Test]
    public void CriticalInboxEntry_BlocksDayAdvance()
    {
        NPCManager npcs = Add<NPCManager>("NPCs");
        NPCManager.Instance = npcs;
        NPCRuntime actor = CreateRuntime(npcs, "critical-actor");
        EventManager manager = Add<EventManager>("Events");
        manager.LoadDefinitions();
        manager.RestoreState(null, null, 1, 0, new[]
        {
            new EventInboxEntry { entryId = "critical", eventId = "old_enemy", createdDay = 1, expiresDay = -1,
                participantIds = new Dictionary<string, string> { { "actor", actor.CharacterId } } }
        });
        Assert.IsFalse(manager.PrepareForDayAdvance(1, out string reason));
        Assert.IsNotEmpty(reason);
    }

    [Test]
    public void InvalidCriticalInboxEntry_IsCancelledBeforeBlocking()
    {
        EventManager manager = Add<EventManager>("Events");
        manager.LoadDefinitions();
        manager.RestoreState(null, null, 1, 0, new[]
        {
            new EventInboxEntry { entryId = "invalid", eventId = "old_enemy", createdDay = 1, expiresDay = -1 }
        });
        Assert.IsTrue(manager.PrepareForDayAdvance(1, out _));
        Assert.IsEmpty(manager.GetInbox());
        Assert.AreEqual("cancelled", manager.GetHistory().Single().optionId);
    }

    [Test]
    public void FullInbox_BlocksWithoutDroppingEntries()
    {
        NPCManager npcs = Add<NPCManager>("NPCs");
        NPCManager.Instance = npcs;
        NPCRuntime actor = CreateRuntime(npcs, "inbox-actor");
        EventManager manager = Add<EventManager>("Events");
        manager.LoadDefinitions();
        List<EventInboxEntry> entries = Enumerable.Range(0, EventManager.InboxCapacity)
            .Select(i => new EventInboxEntry { entryId = "e" + i, eventId = "cultivation_insight", createdDay = 1, expiresDay = 99,
                participantIds = new Dictionary<string, string> { { "actor", actor.CharacterId } } }).ToList();
        manager.RestoreState(null, null, 1, 0, entries);
        Assert.IsFalse(manager.PrepareForDayAdvance(1, out _));
        Assert.AreEqual(EventManager.InboxCapacity, manager.GetInbox().Count);
    }

    [Test]
    public void SaveRoundTrip_PreservesInboxActiveIdAndSettlement()
    {
        GameState source = new GameState
        {
            activeEventEntryId = "e1",
            nextInboxSequence = 4,
            eventGeneratedDay = 8,
            eventGeneratedOrdinaryCount = 2,
            eventInbox = new List<EventInboxEntry> { new EventInboxEntry { entryId = "e1", eventId = "wounded_beast" } },
            unreadDaySettlement = new DaySettlementSummary { day = 8, itemChanges = new List<ItemDayChange>
                { new ItemDayChange { itemId = FacilityRules.SpiritStoneId, countChange = 12 } } }
        };
        GameState restored = JsonConvert.DeserializeObject<GameState>(JsonConvert.SerializeObject(source));
        Assert.AreEqual("e1", restored.activeEventEntryId);
        Assert.AreEqual(4, restored.nextInboxSequence);
        Assert.AreEqual(8, restored.eventGeneratedDay);
        Assert.AreEqual(2, restored.eventGeneratedOrdinaryCount);
        Assert.AreEqual("wounded_beast", restored.eventInbox[0].eventId);
        Assert.AreEqual(12, restored.unreadDaySettlement.itemChanges.Single().countChange);
    }

    [Test]
    public void RestoreState_DropsBlankParticipantIdsBeforeOpeningActiveEntry()
    {
        NPCManager npcs = Add<NPCManager>("NPCs");
        NPCManager.Instance = npcs;
        NPCRuntime actor = CreateRuntime(npcs, "restore-actor");
        EventManager manager = Add<EventManager>("Events");
        manager.LoadDefinitions();
        manager.RestoreState(null, null, 1, 0, new[]
        {
            new EventInboxEntry
            {
                entryId = "active",
                eventId = "old_enemy",
                createdDay = 1,
                expiresDay = -1,
                participantIds = new Dictionary<string, string>
                {
                    { string.Empty, actor.CharacterId },
                    { "actor", actor.CharacterId }
                }
            }
        }, "active", 1);

        Assert.IsNotNull(manager.GetActiveEvent());
        Assert.IsFalse(manager.GetInbox().Single().participantIds.ContainsKey(string.Empty));
    }

    [Test]
    public void AlchemyFire_WithoutRoomRejectsDirectAndRepeatableRequestsWithoutEffects()
    {
        EventManager manager = CreateFacilityScenario(out NPCRuntime actor);
        string characterBefore = JsonConvert.SerializeObject(actor.Character);
        string warehouseBefore = JsonConvert.SerializeObject(WarehouseManager.Instance.warehouseData);
        Assert.IsFalse(manager.TryEnqueueEventById("alchemy_fire", actor));
        Assert.IsFalse(manager.TryEnqueueRepeatableEventById("alchemy_fire", actor));
        Assert.IsEmpty(manager.GetInbox());
        Assert.IsEmpty(manager.GetPendingEvents());
        Assert.IsEmpty(manager.GetHistory());
        Assert.IsNull(manager.GetActiveEvent());
        Assert.AreEqual(characterBefore, JsonConvert.SerializeObject(actor.Character));
        Assert.AreEqual(warehouseBefore, JsonConvert.SerializeObject(WarehouseManager.Instance.warehouseData));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void FacilityCondition_GatesSourceAndTenDayCandidatesWithoutRandomSampling(bool sourceTrigger)
    {
        EventManager manager = CreateFacilityScenario(out NPCRuntime actor);
        EventDefinition fire = manager.GetDefinitions().Single(item => item.id == "alchemy_fire");
        EventDefinition legal = manager.GetDefinitions().Single(item => item.id == "cultivation_insight");
        if (sourceTrigger)
        {
            // 显式来源没有概率/关键事件筛选；只隔离调度，让真实设施条件决定唯一候选的资格。
            fire.sources = new List<EventSource> { EventSource.FollowUp };
            legal.sources = new List<EventSource> { EventSource.FollowUp };
        }
        SetOnlyDefinitions(manager, fire);
        TriggerCandidatePath(manager, actor, sourceTrigger, false);
        Assert.IsEmpty(manager.GetInbox(), "没有丹房时唯一失火候选必须被排除");

        SetOnlyDefinitions(manager, fire, legal);
        TriggerCandidatePath(manager, actor, sourceTrigger, true);
        Assert.AreEqual("cultivation_insight", manager.GetInbox().Single().eventId,
            "设施条件只排除不合法事件，不能阻断其他合法事件");

        manager.RestoreState(null, null, 48621, 0);
        PlayerManager.Instance.SetFacilityAvailableForStory(FacilityType.AlchemyRoom);
        SetOnlyDefinitions(manager, fire);
        TriggerCandidatePath(manager, actor, sourceTrigger, true);
        Assert.AreEqual("alchemy_fire", manager.GetInbox().Single().eventId,
            "开放丹房后真实失火配置具备正常创建资格");
    }

    [TestCase("contain")]
    [TestCase("rescue")]
    public void AlchemyFire_WithRoomPreservesOriginalOptionsAndEffects(string optionId)
    {
        EventManager manager = CreateFacilityScenario(out NPCRuntime actor);
        PlayerManager.Instance.SetFacilityAvailableForStory(FacilityType.AlchemyRoom);
        Assert.IsTrue(manager.TryEnqueueEventById("alchemy_fire", actor));
        Assert.IsTrue(manager.OpenInboxEntry(manager.GetInbox().Single().entryId));
        CollectionAssert.AreEqual(new[] { "rescue", "contain" },
            manager.GetActiveEvent().Definition.options.Select(option => option.id).ToArray());
        string warehouseBefore = JsonConvert.SerializeObject(WarehouseManager.Instance.warehouseData);
        Assert.IsTrue(manager.ChooseOption(optionId));
        Assert.AreEqual(optionId, manager.GetHistory().Single().optionId);
        if (optionId == "rescue")
        {
            Assert.AreEqual(HealthState.LightInjury, actor.Health);
            Assert.AreEqual(NPCState.Injured, actor.State);
            Assert.AreEqual(4, actor.StateRemainDays);
            Assert.IsFalse(actor.Character.HasTrait("cautious_survivor"));
        }
        else
        {
            Assert.AreEqual(HealthState.Healthy, actor.Health);
            Assert.IsTrue(actor.Character.HasTrait("cautious_survivor"));
        }
        Assert.AreEqual(warehouseBefore, JsonConvert.SerializeObject(WarehouseManager.Instance.warehouseData));
    }

    [TestCase(true, false)]
    [TestCase(false, true)]
    [TestCase(false, false)]
    public void RestoredAlchemyFire_WithClosedRoomCancelsOnceWithoutEffectsAndAllowsNextDay(
        bool wasActive, bool openInbox)
    {
        EventManager manager = CreateFacilityScenario(out NPCRuntime actor);
        TimeManager.Instance = Add<TimeManager>("Time");
        TimeManager.Instance.RestoreDay(10);
        TimeManager.Instance.RestoreWorldTime(new WorldTimeSaveData());
        PlayerManager.Instance.SetFacilityAvailableForStory(FacilityType.AlchemyRoom);
        Assert.IsTrue(manager.TryEnqueueEventById("alchemy_fire", actor));
        string entryId = manager.GetInbox().Single().entryId;
        if (wasActive) Assert.IsTrue(manager.OpenInboxEntry(entryId));
        GameState saved = JsonConvert.DeserializeObject<GameState>(JsonConvert.SerializeObject(new GameState
        {
            eventInbox = manager.GetInbox().ToList(),
            activeEventEntryId = manager.ActiveEventEntryId,
            eventHistory = manager.GetHistory().ToList(),
            pendingEvents = manager.GetPendingEvents().ToList(),
            randomSeed = manager.RandomSeed,
            randomRollCount = manager.RandomRollCount,
            nextInboxSequence = manager.NextInboxSequence
        }));
        PlayerManager.Instance.SetFacilityAvailableForStory(FacilityType.AlchemyRoom, false);
        string characterBefore = JsonConvert.SerializeObject(actor.Character);
        string warehouseBefore = JsonConvert.SerializeObject(WarehouseManager.Instance.warehouseData);
        int reputationBefore = PlayerManager.Instance.playerData.reputation;
        int cancellations = 0;
        manager.OnEventResolved += record => { if (record.optionId == "cancelled") cancellations++; };
        manager.RestoreState(saved.eventHistory, saved.pendingEvents, saved.randomSeed, saved.randomRollCount,
            saved.eventInbox, saved.activeEventEntryId, saved.nextInboxSequence);
        if (!wasActive)
        {
            Assert.AreEqual(1, manager.GetInbox().Count, "普通收件箱条目允许在实际打开或推进检查时取消");
            if (openInbox) Assert.IsFalse(manager.OpenInboxEntry(entryId));
            else Assert.IsTrue(manager.PrepareForDayAdvance(10, out _));
        }
        Assert.IsEmpty(manager.GetInbox());
        Assert.IsNull(manager.GetActiveEvent());
        Assert.IsEmpty(manager.GetPendingEvents());
        Assert.AreEqual("cancelled", manager.GetHistory().Single().optionId);
        Assert.IsFalse(manager.ChooseOption("rescue"));
        Assert.IsFalse(manager.ChooseOption("contain"));
        Assert.AreEqual(characterBefore, JsonConvert.SerializeObject(actor.Character));
        Assert.AreEqual(warehouseBefore, JsonConvert.SerializeObject(WarehouseManager.Instance.warehouseData));
        Assert.AreEqual(reputationBefore, PlayerManager.Instance.playerData.reputation);

        Assert.IsFalse(manager.OpenInboxEntry(entryId));
        Assert.IsTrue(manager.PrepareForDayAdvance(10, out _));
        Assert.IsTrue(manager.PrepareForDayAdvance(10, out _));
        TimeManager.Instance.AdvanceOneDayForTesting();
        Assert.AreEqual(11, TimeManager.Instance.CurrentDay);
        Assert.IsFalse(TimeManager.Instance.HasSettlementFailed);
        Assert.IsEmpty(manager.GetInbox());
        Assert.AreEqual(1, manager.GetHistory().Count);
        Assert.AreEqual(1, cancellations, "恢复、重复打开和推进不能重复执行取消或结果效果");
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("AlchemyRoomTypo")]
    [TestCase("999")]
    [TestCase("4")]
    [TestCase("alchemyroom")]
    [TestCase("MissionHall, AlchemyRoom")]
    public void FacilityCondition_InvalidNamesAreRejectedAtRuntimeAndIdentifyEventInValidation(string value)
    {
        EventManager manager = CreateFacilityScenario(out NPCRuntime actor);
        PlayerManager.Instance.SetFacilityAvailableForStory(FacilityType.AlchemyRoom);
        EventDefinition fire = manager.GetDefinitions().Single(item => item.id == "alchemy_fire");
        fire.conditions.Single(condition => condition.type == EventConditionType.HasFacility).value = value;
        Assert.IsFalse(manager.TryEnqueueEventById(fire.id, actor));
        Assert.IsEmpty(manager.GetInbox());
        AssertInvalidFacilityDefinition(fire);
    }

    [TestCase("participant")]
    [TestCase("option")]
    public void FacilityCondition_ValidationAlsoChecksParticipantAndOptionConditions(string location)
    {
        EventManager manager = CreateFacilityScenario(out _);
        EventDefinition fire = manager.GetDefinitions().Single(item => item.id == "alchemy_fire");
        EventCondition invalid = new EventCondition { type = EventConditionType.HasFacility, value = "UnknownRoom" };
        if (location == "participant") fire.participants[0].conditions.Add(invalid);
        else fire.options[0].conditions.Add(invalid);
        AssertInvalidFacilityDefinition(fire);
    }

    [Test]
    public void FacilityCondition_MissingPlayerRejectsEvenEventsWithoutParticipantsOrNpcManager()
    {
        EventManager manager = CreateFacilityScenario(out NPCRuntime actor);
        PlayerManager.Instance = null;
        Assert.IsFalse(manager.TryEnqueueEventById("alchemy_fire", actor));
        EventDefinition fire = manager.GetDefinitions().Single(item => item.id == "alchemy_fire");
        fire.participants.Clear();
        NPCManager.Instance = null;
        Assert.IsFalse(manager.TryEnqueueEventById("alchemy_fire", null),
            "无参与者不能绕过全局设施条件");
        Assert.IsEmpty(manager.GetInbox());
        PlayerManager.Instance = Add<PlayerManager>("RestoredPlayer");
        PlayerManager.Instance.playerData.availableFacilities = new List<FacilityType> { FacilityType.AlchemyRoom };
        Assert.IsTrue(manager.TryEnqueueEventById("alchemy_fire", null));
        Assert.AreEqual(7, (int)EventConditionType.LivingCharacterCount, "已有条件枚举数值保持稳定");
        Assert.AreEqual(8, (int)EventConditionType.HasFacility);
    }

    [Test]
    public void Injury_OnlySeriousInjuryTerminatesMission()
    {
        NPCManager npcs = Add<NPCManager>("NPCs");
        MissionManager missions = Add<MissionManager>("Missions");
        NPCManager.Instance = npcs;
        MissionManager.Instance = missions;
        NPCData template = ScriptableObject.CreateInstance<NPCData>();
        created.Add(template);
        template.npcID = "test"; template.npcName = "test";
        NPCRuntime npc = new NPCRuntime(template);
        Mission mission = new Mission(new MissionData { id = "test", name = "test", needDays = 3 });
        mission.StartMission(npc); missions.AddActiveMission(mission);

        npcs.Injured(npc, 2);
        Assert.AreEqual(MissionState.Active, mission.State);
        Assert.AreSame(mission, npc.CurrentMission);
        npcs.Injured(npc, 5);
        Assert.AreEqual(MissionState.Failed, mission.State);
        Assert.IsNull(npc.CurrentMission);
        Assert.AreEqual(NPCState.Injured, npc.State);
    }

    [Test]
    public void MissionFailure_PreservesItsLightInjury()
    {
        NPCManager npcs = Add<NPCManager>("NPCs");
        MissionManager missions = Add<MissionManager>("Missions");
        NPCManager.Instance = npcs;
        MissionManager.Instance = missions;
        NPCData template = ScriptableObject.CreateInstance<NPCData>();
        created.Add(template);
        template.npcID = "failed"; template.npcName = "failed";
        NPCRuntime npc = new NPCRuntime(template);
        Mission mission = new Mission(new MissionData { id = "failed", name = "failed", needDays = 1 });
        mission.StartMission(npc); missions.AddActiveMission(mission);
        mission.FailMission();
        Assert.AreEqual(HealthState.LightInjury, npc.Health);
        Assert.AreEqual(NPCState.Injured, npc.State);
        Assert.IsNull(npc.CurrentMission);
    }

    private T Add<T>(string name) where T : Component
    {
        GameObject item = new GameObject(name);
        created.Add(item);
        return item.AddComponent<T>();
    }

    private EventManager CreateFacilityScenario(out NPCRuntime actor)
    {
        PlayerManager.Instance = Add<PlayerManager>("Player");
        PlayerManager.Instance.playerData = new PlayerData
        {
            availableFacilities = new List<FacilityType>(),
            founding = new FoundingState
            {
                initialized = true,
                sectCreated = true,
                stage = FoundingStage.Cave
            }
        };
        WarehouseManager.Instance = Add<WarehouseManager>("Warehouse");
        NPCManager.Instance = Add<NPCManager>("NPCs");
        actor = CreateRuntime(NPCManager.Instance, "facility-actor");
        EventManager manager = Add<EventManager>("Events");
        manager.LoadDefinitions();
        return manager;
    }

    private static void SetOnlyDefinitions(EventManager manager, params EventDefinition[] entries)
    {
        Dictionary<string, EventDefinition> definitions = (Dictionary<string, EventDefinition>)typeof(EventManager)
            .GetField("definitions", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(manager);
        definitions.Clear();
        foreach (EventDefinition entry in entries) definitions.Add(entry.id, entry);
    }

    private static void TriggerCandidatePath(EventManager manager, NPCRuntime actor, bool sourceTrigger, bool expected)
    {
        if (sourceTrigger) Assert.AreEqual(expected, manager.TryTriggerSource(EventSource.FollowUp, actor));
        else
        {
            manager.ProcessDay(10);
            Assert.AreEqual(expected ? 1 : 0, manager.GetInbox().Count);
        }
    }

    private static void AssertInvalidFacilityDefinition(EventDefinition definition)
    {
        object[] arguments = { definition, null };
        bool valid = (bool)typeof(EventManager).GetMethod("Validate", BindingFlags.Static | BindingFlags.NonPublic)
            .Invoke(null, arguments);
        Assert.IsFalse(valid);
        Assert.That((string)arguments[1], Does.Contain(definition.id).And.Contain("HasFacility"));
    }

    private NPCRuntime CreateRuntime(NPCManager manager, string id)
    {
        NPCData template = ScriptableObject.CreateInstance<NPCData>();
        created.Add(template);
        template.npcID = id;
        template.npcName = id;
        NPCRuntime runtime = new NPCRuntime(template);
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        ((Dictionary<string, NPCRuntime>)typeof(NPCManager).GetField("npcById", flags).GetValue(manager))[id] = runtime;
        ((List<NPCRuntime>)typeof(NPCManager).GetField("runtimes", flags).GetValue(manager)).Add(runtime);
        return runtime;
    }
}
