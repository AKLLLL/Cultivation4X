using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using NUnit.Framework;
using UnityEngine;

public partial class FirstStageIntegrationTests
{
    private const string PreparationMissionId = "founding_inheritance_study";

    [Test]
    public void InheritanceStudy_RealNewGameReachesMilestoneAndCapOnlyThroughCompletedMissions()
    {
        NPCRuntime actor = InitializeScenario("qingmu", 1f, false)[0];
        FoundingState founding = player.playerData.founding;
        Assert.AreEqual(0, founding.inheritancePreparationProgress);
        Assert.IsTrue(ActionAvailabilityRules.IsPlayerVisible(missions.GetMissionData(PreparationMissionId)));
        for (int number = 1; number <= 5; number++)
        {
            Mission study = StartMission(PreparationMissionId, actor);
            Assert.AreEqual(3, study.RemainingDays);
            FinishMission(study);
            Assert.AreEqual(number * 10, founding.inheritancePreparationProgress);
            Assert.IsFalse(missions.TryClaimReward(study, out _));
            Assert.AreEqual(number * 10, founding.inheritancePreparationProgress);
        }
        Assert.AreEqual(50, founding.inheritancePreparationProgress);
        Assert.IsTrue(events.GetInbox().Any(entry => entry.eventId == "founding_qingmu_milestone"));
        ResolvePendingEvents();
        Assert.AreEqual(60, founding.inheritancePreparationProgress);
        for (int number = 0; number < 4; number++) FinishMission(StartMission(PreparationMissionId, actor));
        Assert.AreEqual(100, founding.inheritancePreparationProgress);
        Assert.AreEqual(1, events.GetHistory().Count(item => item.eventId == "founding_qingmu_milestone"));
        Assert.IsFalse(ActionAvailabilityRules.IsPlayerVisible(missions.GetMissionData(PreparationMissionId)));
        Assert.IsFalse(missions.TryTriggerMission(PreparationMissionId, actor, out _));
        AdvanceDay();
        Assert.AreEqual(100, founding.inheritancePreparationProgress);
        Assert.IsNull(actor.CurrentMission);
    }

    [Test]
    public void InheritanceStudy_InProgressJsonRestoreCompletesOnceWithoutReplayingReward()
    {
        NPCRuntime actor = InitializeScenario("qingmu", 1f, false)[0];
        string actorId = actor.CharacterId;
        StartMission(PreparationMissionId, actor);
        AdvanceDay();
        GameState partial = CaptureStateInMemory();
        Assert.AreEqual(0, partial.sect.founding.inheritancePreparationProgress);
        Assert.AreEqual(2, partial.activeMissions.Single().remainingDays);
        RestoreScenario(partial);
        actor = npcs.GetRuntime(actorId);
        FinishMission(actor.CurrentMission);
        Assert.AreEqual(10, player.playerData.founding.inheritancePreparationProgress);
        GameState completed = CaptureStateInMemory();
        RestoreScenario(completed);
        Assert.IsEmpty(missions.GetActiveMissions());
        AdvanceDay();
        Assert.AreEqual(10, player.playerData.founding.inheritancePreparationProgress);
    }

    [Test]
    public void InheritanceStudy_FullRewardDeliveryAppliesPreparationOnlyAfterSuccessfulClaim()
    {
        NPCRuntime actor = InitializeScenario("qingmu", 1f, false)[0];
        // 正式整理任务没有物品奖励；仅本领域用例复制定义并加物品，以走真实满仓待领分支。
        MissionData study = JsonConvert.DeserializeObject<MissionData>(
            JsonConvert.SerializeObject(missions.GetMissionData(PreparationMissionId)));
        study.id = "test_inheritance_with_delivery";
        study.itemRewards = new List<ItemReward> { new ItemReward { itemId = "healing_pill_001", count = 1 } };
        ((Dictionary<string, MissionData>)typeof(MissionManager).GetField("missionTemplates",
            BindingFlags.Instance | BindingFlags.NonPublic).GetValue(missions)).Add(study.id, study);
        ItemDatabase database = Add<ItemDatabase>("InheritanceCapacityDefinitions");
        ItemDatabase.Instance = database;
        Assert.NotNull(database.GetItem(FacilityRules.BasicMaterialId));
        var definitions = (Dictionary<string, ItemData>)typeof(ItemDatabase).GetField("items",
            BindingFlags.Instance | BindingFlags.NonPublic).GetValue(database);
        definitions.Add("inheritance_capacity_test", new ItemData { itemId = "inheritance_capacity_test" });
        string freeable = null;
        foreach (string id in definitions.Keys.OrderBy(id => id))
        {
            if (warehouse.GetFreeSlotCount() == 0) break;
            if (id == "healing_pill_001" || WarehouseManager.IsCapacityExemptItem(id) || warehouse.GetItemCount(id) > 0) continue;
            Assert.IsTrue(warehouse.TryAddItem(id, 1));
            freeable = id;
        }
        Assert.AreEqual(0, warehouse.GetFreeSlotCount());
        Mission mission = StartMission(study.id, actor);
        for (int day = 0; day < 3; day++) AdvanceDay();
        Assert.AreEqual(MissionState.AwaitingReward, mission.State);
        Assert.AreEqual(0, player.playerData.founding.inheritancePreparationProgress);
        Assert.IsFalse(missions.TryClaimReward(mission, out _));
        Assert.AreEqual(0, player.playerData.founding.inheritancePreparationProgress);
        Assert.IsTrue(warehouse.RemoveItem(freeable, warehouse.GetItemCount(freeable)));
        Assert.IsTrue(missions.TryClaimReward(mission, out string reason), reason);
        Assert.AreEqual(10, player.playerData.founding.inheritancePreparationProgress);
        Assert.AreEqual(1, warehouse.GetItemCount("healing_pill_001"));
        Assert.IsFalse(missions.TryClaimReward(mission, out _));
        AdvanceDay();
        Assert.AreEqual(10, player.playerData.founding.inheritancePreparationProgress);
        Assert.AreEqual(1, warehouse.GetItemCount("healing_pill_001"));
        ItemDatabase.Instance = null;
    }

    [Test]
    public void InheritanceStudy_ConfigIsAReachableThreeDayStoryAndNegativeRewardIsInvalid()
    {
        InitializeScenario("qingmu", 1f, false);
        MissionData data = missions.GetMissionData(PreparationMissionId);
        Assert.NotNull(data);
        Assert.AreEqual(3, data.needDays);
        Assert.AreEqual(10, data.inheritancePreparationReward);
        Assert.IsTrue(data.isStoryAction && data.isPlayerAssignable);
        Assert.IsFalse(data.isMajorExperience, "可重复整理沿用常规任务经历，不把每三日工作标为重大事件");
        Assert.AreEqual(FoundingActionKind.None, data.foundingAction);
        Assert.AreEqual("inheritance_preparation", data.foundingTargetId);
        Assert.IsEmpty(data.itemCosts);
        Assert.IsEmpty(data.itemRewards);
        Assert.IsFalse(data.requiresFacility);
        Assert.AreEqual(0, data.laborCost);
        var itemIds = new HashSet<string>(Resources.LoadAll<TextAsset>("Configs/Items")
            .Select(asset => JsonConvert.DeserializeObject<ItemData>(asset.text).itemId));
        MethodInfo validate = typeof(ConfigValidator).GetMethod("MissionResourceErrors",
            BindingFlags.Static | BindingFlags.NonPublic);
        Assert.IsEmpty((List<string>)validate.Invoke(null, new object[] { data, itemIds, new HashSet<string>() }));
        data = JsonConvert.DeserializeObject<MissionData>(JsonConvert.SerializeObject(data));
        data.inheritancePreparationReward = -1;
        Assert.IsTrue(((List<string>)validate.Invoke(null, new object[] { data, itemIds, new HashSet<string>() }))
            .Any(reason => reason.Contains("传承整理")));
        player.playerData.founding.stage = FoundingStage.WorldSelection;
        Assert.IsFalse(ActionAvailabilityRules.IsPlayerVisible(missions.GetMissionData(PreparationMissionId)));
        Assert.IsFalse(missions.CanTriggerMission(PreparationMissionId, npcs.GetAllNPC()[0], out _));
    }

    [Test]
    public void InheritanceStudy_LargeConfiguredRewardCapsAtOneHundredWithoutIntegerOverflow()
    {
        NPCRuntime actor = InitializeScenario("qingmu", 1f, false)[0];
        MissionData definition = JsonConvert.DeserializeObject<MissionData>(
            JsonConvert.SerializeObject(missions.GetMissionData(PreparationMissionId)));
        definition.id = "test_inheritance_large_reward";
        definition.inheritancePreparationReward = int.MaxValue;
        ((Dictionary<string, MissionData>)typeof(MissionManager).GetField("missionTemplates",
            BindingFlags.Instance | BindingFlags.NonPublic).GetValue(missions)).Add(definition.id, definition);
        Mission mission = StartMission(definition.id, actor);
        FinishMission(mission);
        Assert.AreEqual(100, player.playerData.founding.inheritancePreparationProgress);
        ResolvePendingEvents();
        Assert.AreEqual(100, player.playerData.founding.inheritancePreparationProgress);
        Assert.IsFalse(missions.TryClaimReward(mission, out _));
        Assert.IsFalse(missions.TryTriggerMission(definition.id, actor, out _));
    }
}
