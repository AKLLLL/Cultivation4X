using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using TMPro;
using UnityEngine.UI;

/// <summary>
/// P0 稳定性修复包的 EditMode 回归测试：
/// 1. EndDay 推进中途异常时复位 isAdvancingDay。
/// 2. 任务节点选项效果预检，失败不产生部分效果。
/// 3. 节点触发日与完成日重叠时，选择选项后当天结算。
/// </summary>
public class StabilityFixTests
{
    private readonly List<UnityEngine.Object> created = new List<UnityEngine.Object>();

    [SetUp]
    public void SetUp()
    {
        PlayerManager.Instance = null;
        WarehouseManager.Instance = null;
        MissionManager.Instance = null;
        NPCManager.Instance = null;
        RewardManager.Instance = null;
        TimeManager.Instance = null;
        typeof(EventManager).GetProperty("Instance").SetValue(null, null);
        typeof(SaveManager).GetProperty("Instance").SetValue(null, null);
        typeof(DiscipleDecisionManager).GetProperty("Instance").SetValue(null, null);
        UIManager.Instance = null;
        ItemDatabase.Instance = null;
        ExternalThreatPanel.Instance = null;
        ExternalThreatRules.ResetForTests();
        FoundingRules.ResetCatalogForTests();
        Cultivation4X.WorldMap.WorldMapContentEffects.ResetForTests();
        Cultivation4X.WorldMap.WorldMapSession.Clear();
    }

    [TearDown]
    public void TearDown()
    {
        foreach (UnityEngine.Object item in created)
            if (item != null) UnityEngine.Object.DestroyImmediate(item);
        created.Clear();
        PlayerManager.Instance = null;
        WarehouseManager.Instance = null;
        MissionManager.Instance = null;
        NPCManager.Instance = null;
        RewardManager.Instance = null;
        TimeManager.Instance = null;
        typeof(EventManager).GetProperty("Instance").SetValue(null, null);
        typeof(SaveManager).GetProperty("Instance").SetValue(null, null);
        typeof(DiscipleDecisionManager).GetProperty("Instance").SetValue(null, null);
        UIManager.Instance = null;
        ItemDatabase.Instance = null;
        ExternalThreatPanel.Instance = null;
        ExternalThreatRules.ResetForTests();
        FoundingRules.ResetCatalogForTests();
        Cultivation4X.WorldMap.WorldMapContentEffects.ResetForTests();
        Cultivation4X.WorldMap.WorldMapSession.Clear();
    }

    [Test]
    public void EndDay_ThrowingSubscriberResetsAdvancingFlagAndNextDayCanProceed()
    {
        TimeManager time = Add<TimeManager>("Time");
        TimeManager.Instance = time;
        Action<int> throwingSubscriber = _ => throw new InvalidOperationException("OnDayPassed subscriber failure");
        time.OnDayPassed += throwingSubscriber;

        LogAssert.Expect(LogType.Error, new Regex("时间通知 OnDayPassed 订阅者异常"));
        time.AdvanceOneDayForTesting();
        Assert.AreEqual(1, time.CurrentDay);

        // 若 isAdvancingDay 未复位，第二次 EndDay 会被防重入直接忽略。
        LogAssert.Expect(LogType.Error, new Regex("时间通知 OnDayPassed 订阅者异常"));
        time.AdvanceOneDayForTesting();
        Assert.AreEqual(2, time.CurrentDay, "异常后 isAdvancingDay 必须复位，否则日结会永久卡死");

        time.OnDayPassed -= throwingSubscriber;
    }

    [Test]
    public void NodeOption_EffectsArePreflightedAtomicallyAndCanBeRetried()
    {
        PlayerManager player = Add<PlayerManager>("Player");
        PlayerManager.Instance = player;
        WarehouseManager warehouse = Add<WarehouseManager>("Warehouse");
        WarehouseManager.Instance = warehouse;
        NPCManager npcs = Add<NPCManager>("NPCs");
        NPCManager.Instance = npcs;
        MissionManager missions = Add<MissionManager>("Missions");
        MissionManager.Instance = missions;

        NPCRuntime npc = CreateRuntime(npcs, "preflight-actor", true);
        const string missingItem = "healing_pill_001";
        MissionData data = new MissionData
        {
            id = "test_preflight_atomic",
            name = "预检测试",
            missionType = MissionType.Sect,
            needDays = 2,
            itemRewards = new List<ItemReward>(),
            nodes = new List<MissionNodeData>
            {
                new MissionNodeData
                {
                    triggerType = "Day",
                    triggerValue = 1,
                    title = "预检节点",
                    description = "先加金币再消耗不存在物品",
                    options = new List<MissionOptionData>
                    {
                        new MissionOptionData
                        {
                            text = "执行",
                            requirementType = "None",
                            effects = new List<MissionEffectData>
                            {
                                new MissionEffectData { type = "AddItem", itemId = FacilityRules.SpiritStoneId, count = 50 },
                                new MissionEffectData { type = "RemoveItem", itemId = missingItem, count = 1 }
                            }
                        }
                    }
                }
            }
        };

        Mission mission = new Mission(data);
        mission.StartMission(npc);
        mission.PassOneDay();
        Assert.AreEqual(MissionState.WaitingNode, mission.State);

        mission.SelectOption(0);

        Assert.AreEqual(MissionState.WaitingNode, mission.State, "预检失败后任务必须停留在 WaitingNode");
        Assert.AreEqual(100, warehouse.GetItemCount(FacilityRules.SpiritStoneId), "RemoveItem 预检失败时前面的 AddItem 不得生效");
        Assert.IsNotNull(mission.NodeFailureReason);
        StringAssert.Contains("材料不足", mission.NodeFailureReason);
        Assert.AreEqual(0, warehouse.GetItemCount(missingItem));

        warehouse.TryAddItem(missingItem, 1);
        mission.SelectOption(0);

        Assert.AreEqual(MissionState.Active, mission.State, "补齐材料后同一节点必须可以再次选择");
        Assert.AreEqual(150, warehouse.GetItemCount(FacilityRules.SpiritStoneId));
        Assert.IsNull(mission.NodeFailureReason);
        Assert.AreEqual(0, warehouse.GetItemCount(missingItem));
    }

    [Test]
    public void FinalDayNode_SettlesOnSameDayWhenOptionIsChosen()
    {
        PlayerManager player = Add<PlayerManager>("Player");
        PlayerManager.Instance = player;
        WarehouseManager warehouse = Add<WarehouseManager>("Warehouse");
        WarehouseManager.Instance = warehouse;
        RewardManager rewards = Add<RewardManager>("Rewards");
        RewardManager.Instance = rewards;
        NPCManager npcs = Add<NPCManager>("NPCs");
        NPCManager.Instance = npcs;
        MissionManager missions = Add<MissionManager>("Missions");
        MissionManager.Instance = missions;

        NPCRuntime npc = CreateRuntime(npcs, "final-day-actor", true);
        MissionData data = new MissionData
        {
            id = "test_final_day_node",
            name = "最后一天节点",
            missionType = MissionType.Sect,
            needDays = 1,
            itemRewards = new List<ItemReward>(),
            nodes = new List<MissionNodeData>
            {
                new MissionNodeData
                {
                    triggerType = "Day",
                    triggerValue = 1,
                    title = "最后一天节点",
                    description = "最后一天触发",
                    options = new List<MissionOptionData>
                    {
                        new MissionOptionData
                        {
                            text = "立即结算",
                            requirementType = "None",
                            effects = new List<MissionEffectData>()
                        }
                    }
                }
            }
        };

        Mission mission = new Mission(data);
        mission.StartMission(npc);
        missions.AddActiveMission(mission);
        mission.PassOneDay();
        Assert.AreEqual(MissionState.WaitingNode, mission.State);

        mission.SelectOption(0);

        Assert.AreEqual(MissionState.Completed, mission.State, "最后一天触发的节点应在选择选项后当天结算");
        Assert.AreEqual(0, missions.GetActiveMissions().Count, "任务结算后必须从活动列表移除");
        Assert.AreEqual(NPCState.Idle, npc.State);
    }

    [Test]
    public void WaitingNodes_RestoreAsTaskStateAndRemainActionableInStableOrder()
    {
        PlayerManager.Instance = Add<PlayerManager>("Player");
        WarehouseManager.Instance = Add<WarehouseManager>("Warehouse");
        NPCManager.Instance = Add<NPCManager>("NPCs");
        MissionManager.Instance = Add<MissionManager>("Missions");
        MissionManager manager = MissionManager.Instance;
        foreach (string id in new[] { "node_b", "node_a" })
        {
            NPCRuntime actor = CreateRuntime(NPCManager.Instance, id + "_actor", true);
            MissionData data = PendingNodeData(id);
            RegisterMission(manager, data);
            Mission mission = new Mission(data);
            mission.StartMission(actor);
            manager.AddActiveMission(mission);
        }
        manager.ProcessDay(1);
        List<MissionSaveData> saved = manager.GetActiveMissions().Select(mission => mission.ToSaveData()).ToList();
        manager.RestoreMissions(saved);
        CollectionAssert.AreEqual(new[] { "node_a", "node_b" },
            manager.GetWaitingNodeMissions().Select(mission => mission.Data.id));
        Assert.IsFalse(manager.TryOpenNextPendingNode(), "UI尚未绑定时保留任务选择，不能删除等待状态");

        MissionNodePanel panel = CreateNodePanel();
        manager.missionNodePanel = panel;
        Assert.IsTrue(manager.TryOpenNextPendingNode());
        StringAssert.StartsWith("node_a", panel.titleText.text);
        panel.SelectOption(0);
        Assert.AreEqual(1, manager.GetWaitingNodeMissions().Count);
        Assert.IsTrue(panel.gameObject.activeSelf, "仍有待选任务时显示下一项");
        StringAssert.StartsWith("node_b", panel.titleText.text);
        panel.SelectOption(0);
        Assert.AreEqual(0, manager.GetWaitingNodeMissions().Count);
        Assert.IsFalse(panel.gameObject.activeSelf);
        Assert.IsFalse(manager.TryOpenNextPendingNode());
        Assert.IsTrue(manager.GetActiveMissions().All(mission => mission.ToSaveData().currentNodeIndex == 1));
        Assert.AreEqual(102, WarehouseManager.Instance.GetItemCount(FacilityRules.SpiritStoneId));
        manager.RestoreMissions(manager.GetActiveMissions().Select(mission => mission.ToSaveData()).ToList());
        Assert.AreEqual(0, manager.GetWaitingNodeMissions().Count, "成功选项的索引恢复后不能再次等待旧节点");
    }

    [Test]
    public void NodePanel_FailedPreflightStaysOpenAndSuccessfulRetryConsumesOptionOnce()
    {
        PlayerManager.Instance = Add<PlayerManager>("Player");
        WarehouseManager.Instance = Add<WarehouseManager>("Warehouse");
        NPCManager.Instance = Add<NPCManager>("NPCs");
        MissionManager.Instance = Add<MissionManager>("Missions");
        MissionManager manager = MissionManager.Instance;
        MissionNodePanel panel = CreateNodePanel();
        manager.missionNodePanel = panel;
        MissionData data = PendingNodeData("retry-node");
        data.nodes[0].options[0].effects.Add(new MissionEffectData
            { type = "RemoveItem", itemId = "healing_pill_001", count = 1 });
        Mission mission = new Mission(data);
        mission.StartMission(CreateRuntime(NPCManager.Instance, "retry-actor", true));
        manager.AddActiveMission(mission);
        manager.ProcessDay(1);
        panel.SelectOption(0);
        Assert.AreEqual(MissionState.WaitingNode, mission.State);
        Assert.IsTrue(panel.gameObject.activeSelf);
        StringAssert.Contains("材料不足", panel.descriptionText.text);
        Assert.AreEqual(100, WarehouseManager.Instance.GetItemCount(FacilityRules.SpiritStoneId));
        WarehouseManager.Instance.TryAddItem("healing_pill_001", 1);
        panel.SelectOption(0);
        Assert.AreEqual(MissionState.Active, mission.State);
        Assert.AreEqual(1, mission.ToSaveData().currentNodeIndex);
        Assert.IsFalse(panel.gameObject.activeSelf);
        panel.SelectOption(0);
        Assert.AreEqual(101, WarehouseManager.Instance.GetItemCount(FacilityRules.SpiritStoneId));
    }

    private static MissionData PendingNodeData(string id) => new MissionData
    {
        id = id, name = id, missionType = MissionType.Sect, needDays = 2,
        itemRewards = new List<ItemReward>(),
        nodes = new List<MissionNodeData>
        {
            new MissionNodeData
            {
                triggerType = "Day", triggerValue = 1, title = "节点", description = "等待选择",
                options = new List<MissionOptionData>
                {
                    new MissionOptionData
                    {
                        text = "继续", requirementType = "None",
                        effects = new List<MissionEffectData>
                        {
                            new MissionEffectData { type = "AddItem", itemId = FacilityRules.SpiritStoneId, count = 1 }
                        }
                    }
                }
            }
        }
    };

    private static void RegisterMission(MissionManager manager, MissionData data) =>
        ((Dictionary<string, MissionData>)typeof(MissionManager)
            .GetField("missionTemplates", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(manager))[data.id] = data;

    private MissionNodePanel CreateNodePanel()
    {
        MissionNodePanel panel = Add<MissionNodePanel>("NodePanel");
        panel.titleText = AddUi<TextMeshProUGUI>("Title");
        panel.descriptionText = AddUi<TextMeshProUGUI>("Description");
        panel.option1Text = AddUi<TextMeshProUGUI>("Option1Text");
        panel.option2Text = AddUi<TextMeshProUGUI>("Option2Text");
        panel.option3Text = AddUi<TextMeshProUGUI>("Option3Text");
        panel.option1Button = AddUi<Button>("Option1");
        panel.option2Button = AddUi<Button>("Option2");
        panel.option3Button = AddUi<Button>("Option3");
        panel.gameObject.SetActive(false);
        return panel;
    }

    private T AddUi<T>(string name) where T : Component
    {
        GameObject item = new GameObject(name, typeof(RectTransform));
        created.Add(item);
        return item.AddComponent<T>();
    }

    private T Add<T>(string name) where T : Component
    {
        GameObject item = new GameObject(name);
        created.Add(item);
        return item.AddComponent<T>();
    }

    private NPCRuntime CreateRuntime(NPCManager manager, string id, bool inject)
    {
        NPCData template = ScriptableObject.CreateInstance<NPCData>();
        created.Add(template);
        template.npcID = id;
        template.npcName = id;
        NPCRuntime runtime = new NPCRuntime(template);
        if (!inject) return runtime;
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        ((Dictionary<string, NPCRuntime>)typeof(NPCManager).GetField("npcById", flags).GetValue(manager))
            [runtime.CharacterId] = runtime;
        ((List<NPCRuntime>)typeof(NPCManager).GetField("runtimes", flags).GetValue(manager)).Add(runtime);
        return runtime;
    }
}
