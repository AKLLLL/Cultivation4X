using System.Collections.Generic;
using UnityEngine;
using Newtonsoft.Json;
using System;
using System.Linq;
using Cultivation4X.WorldMap;

/// <summary>
/// 任务管理器
///
/// 职责：
/// 1. 加载任务模板 MissionData
/// 2. 根据模板创建 Mission实例
/// 3. 管理正在运行的任务
/// 4. 推进任务时间
/// 5. 判断任务结果
/// </summary>
public class MissionManager : MonoBehaviour
{

    public static MissionManager Instance;



    /// <summary>
    /// 固定任务模板库
    /// </summary>
    private Dictionary<string, MissionData> missionTemplates
        =
        new Dictionary<string, MissionData>();
    /// <summary>
    /// 根据任务类型获取任务列表
    /// 给UI入口使用
    /// </summary>
    public List<MissionData> GetMissionByType(MissionType type)
    {

        List<MissionData> result =
            new List<MissionData>();


        foreach (MissionData mission in missionTemplates.Values)
        {

            if (mission.missionType == type)
            {
                result.Add(mission);
            }

        }


        return result;

    }


    /// <summary>
    /// 当前正在进行的任务
    /// </summary>
    private List<Mission> activeMissions =
        new List<Mission>();
    private readonly List<string> dailyMissionCandidateIds = new List<string>();
    private int missionCandidateDay = -1;
    private int processingDay = -1;
    private int ActionDay => processingDay >= 0 ? processingDay : TimeManager.Instance?.SettlementDay ?? 1;
    private readonly List<MissionDayResult> dailyResults = new List<MissionDayResult>();


    public MissionNodePanel missionNodePanel;

    private void Awake()
    {

        if (Instance == null)
        {
            Instance = this;

            DontDestroyUtility.MarkPersistent(gameObject);
        }
        else
        {
            Destroy(gameObject);
        }

    }



    private void Start()
    {

        LoadMissionsFromJson();
        RefreshDailyCandidates(TimeManager.Instance == null ? 0 : TimeManager.Instance.CurrentDay);

    }




    /// <summary>
    /// 加载所有任务模板
    /// </summary>
    public void LoadMissionsFromJson()
    {

        missionTemplates.Clear();

        TextAsset[] legacyEventFiles = Resources.LoadAll<TextAsset>("Configs/Events");
        TextAsset[] jsonFiles = Resources.LoadAll<TextAsset>("Configs/Missions")
            .Concat(legacyEventFiles)
            .ToArray();

        if (jsonFiles.Length == 0)
        {
            Debug.LogError(
                "Mission Json不存在"
            );

            return;
        }

        foreach (TextAsset json in jsonFiles)
        {

            MissionData data =
                JsonConvert.DeserializeObject<MissionData>(
                    json.text
                );

            if (data == null)
            {
                Debug.LogError(
                    $"解析失败:{json.name}"
                );

                continue;
            }

            if (legacyEventFiles.Contains(json)) data.missionType = MissionType.WorldEvent;

            if (missionTemplates.ContainsKey(data.id))
            {
                Debug.LogError(
                    $"任务ID重复:{data.id}"
                );

                continue;
            }

            missionTemplates.Add(
                data.id,
                data
            );
           // Debug.Log(
           //     $"加载任务模板:{data.id} {data.name}"
           // );

        }
        Debug.Log(
            $"任务模板数量:{missionTemplates.Count}"
        );

        RegisterMapMissionTemplates();

    }


    /// <summary>
    /// 根据任务ID创建一个新的任务实例
    /// </summary>
    public Mission CreateMission(string missionId)
    {

        if (!missionTemplates.ContainsKey(missionId))
        {
            Debug.LogError(
                $"不存在任务模板:{missionId}"
            );

            return null;
        }

        MissionData data = missionTemplates[missionId];
        Mission mission = new Mission(data);


        return mission;

    }
    /// <summary>
    /// 添加运行中的任务
    ///
    /// 给随机事件、剧情事件使用
    /// 因为这些任务不是从固定任务列表直接开始
    /// </summary>
    public void AddActiveMission(Mission mission)
    {

        if (mission == null)
        {
            Debug.LogWarning(
                "尝试加入空任务"
            );

            return;
        }


        if (!activeMissions.Contains(mission))
        {
            activeMissions.Add(mission);


            Debug.Log(
                $"加入运行任务:{mission.Data.name}"
            );
        }

    }
    /// <summary>
    /// 任务节点触发
    /// 通知UI显示
    /// </summary>
    public void OnMissionNodeTriggered(Mission mission)
    {
        if (mission?.State != MissionState.WaitingNode || mission.CurrentNode == null) return;
        TryOpenWaitingNode(mission);
    }

    /// <summary>选择仍由任务状态保存；该列表仅是可随时重建的稳定顺序视图。</summary>
    public IReadOnlyList<Mission> GetWaitingNodeMissions() => activeMissions
        .Where(mission => mission != null && mission.State == MissionState.WaitingNode && mission.CurrentNode != null)
        .OrderBy(mission => mission.Data.id, StringComparer.Ordinal)
        .ThenBy(mission => mission.AssignedNPC?.CharacterId, StringComparer.Ordinal)
        .ToList();

    public bool TryOpenWaitingNode(Mission mission)
    {
        if (missionNodePanel == null || mission == null || !activeMissions.Contains(mission) ||
            mission.State != MissionState.WaitingNode || mission.CurrentNode == null) return false;
        missionNodePanel.Show(mission);
        return true;
    }

    public bool TryOpenNextPendingNode() => TryOpenWaitingNode(GetWaitingNodeMissions().FirstOrDefault());
    /// <summary>
    /// UI调用
    /// 开始任务
    /// </summary>
    public void TriggerMission(string missionId, NPCRuntime npc)
    {
        if (!TryTriggerMission(missionId, npc, out string reason)) Debug.LogWarning(reason);
    }

    public bool TryTriggerMission(string missionId, NPCRuntime npc, out string reason)
    {
        MissionData data = GetMissionData(missionId);
        if (data != null && IsLaborOnlyFoundingAction(data.foundingAction))
        { reason = "请通过劳动力任务入口安排"; return false; }
        return TrySubmitMission(data, npc, ActionDecisionContext.ForPlayer(), null, out _, out reason);
    }

    public void TriggerLaborMission(string missionId)
    {
        MissionData data = GetMissionData(missionId);
        if (data == null || !IsLaborOnlyFoundingAction(data.foundingAction))
        { Debug.LogWarning("该任务不是劳动力任务"); return; }
        if (!TrySubmitMission(data, null, ActionDecisionContext.ForPlayer(), null, out _, out string reason))
            Debug.LogWarning(reason);
    }

    public bool TryStartMapMission(MapMissionContext context, NPCRuntime npc, out string reason)
    {
        if (context == null) { reason = "地图目标无效"; return false; }
        MissionData data = GetMissionData(TemplateIdFor(context.actionType));
        return TrySubmitMission(data, npc, ActionDecisionContext.ForPlayer(), context, out _, out reason);
    }

    public Mission TryStartAutonomousMission(ActionDefinition action, NPCRuntime npc, out string reason) =>
        TryStartAutonomousMission(action, npc, TimeManager.Instance?.CurrentDay ?? 0, out reason);

    internal Mission TryStartAutonomousMission(ActionDefinition action, NPCRuntime npc, int day, out string reason)
    {
        IdentityDefinition identity = DiscipleAIConfigLoader.Load().Identities.FirstOrDefault(item => item != null && item.autonomyEnabled);
        ActionAvailability eligibility = ActionAvailabilityRules.QueryAction(npc, identity, action,
            new ActionEvaluationContext { CurrentDay = day, ExecutionKind = ActionExecutionKind.AutonomousMission });
        if (!eligibility.CanExecute) { reason = eligibility.Reason; return null; }
        return TrySubmitMission(GetMissionData(action.missionId), npc, ActionDecisionContext.ForAutonomous(day),
            null, out Mission mission, out reason) ? mission : null;
    }

    public bool TryStartStoryMission(MissionData data, NPCRuntime npc, out string reason) =>
        TrySubmitMission(data, npc, ActionDecisionContext.ForStory(), null, out _, out reason);

    private bool submittingMission;
    public bool IsSubmittingMission => submittingMission;
    private Mission resolvingOutcome;
    private Mission resolvingNode;
    private bool outcomeInventoryCommitted;
    public bool IsResolvingOutcome => resolvingOutcome != null || resolvingNode != null;

    internal bool TryBeginNodeResolution(Mission mission)
    {
        if (mission == null || IsSubmittingMission || IsResolvingOutcome) return false;
        resolvingNode = mission;
        return true;
    }

    internal void EndNodeResolution(Mission mission)
    {
        if (resolvingNode == mission) resolvingNode = null;
    }

    private bool TrySubmitMission(MissionData data, NPCRuntime npc, ActionDecisionContext context,
        MapMissionContext mapContext, out Mission submitted, out string reason)
    {
        submitted = null;
        if (submittingMission || IsResolvingOutcome) { reason = "正在处理任务，请稍后再试"; return false; }
        if (NPCManager.Instance == null && npc != null) { reason = "弟子系统未初始化"; return false; }
        ActionAvailability availability = mapContext == null
            ? ActionAvailabilityRules.QueryMission(data, npc, context)
            : ActionAvailabilityRules.QueryMap(mapContext, npc, context);
        if (!availability.CanExecute) { reason = availability.Reason; return false; }
        // 构建任务及目标奖励不改变旧行动，配置错误仍在提交段外失败。
        Mission mission = new Mission(data);
        if (mapContext != null)
            mission.ConfigureMapMission(mapContext, WorldMapContentRules.CreateReward(WorldMapSession.Current, mapContext));
        availability = mapContext == null ? ActionAvailabilityRules.QueryMission(data, npc, context)
            : ActionAvailabilityRules.QueryMap(mapContext, npc, context);
        if (!availability.CanExecute) { reason = availability.Reason; return false; }
        submittingMission = true;
        try
        {
            if (data.laborCost > 0 && !PlayerManager.Instance.TryReserveLabor(data.laborCost, out reason)) return false;
            if (!TrySpendMissionCosts(data, out reason))
            {
                if (data.laborCost > 0) PlayerManager.Instance.ReleaseLabor(data.laborCost);
                return false;
            }
            if (context.Source == ActionRequestSource.Player && npc != null &&
                !TryCancelAutonomousMissionInternal(npc, false, out reason))
            {
                RefundMissionCosts(data);
                if (data.laborCost > 0) PlayerManager.Instance.ReleaseLabor(data.laborCost);
                return false;
            }
            if (availability.RequiresActor) mission.StartMission(npc);
            else mission.StartLaborMission();
            activeMissions.Add(mission);
            submitted = mission;
            // 来源事件必须看到完整登记的任务，表现层异常不能打断本次提交的保存。
            try
            {
                if (availability.RequiresActor && context.Source == ActionRequestSource.Autonomous)
                    EventManager.Instance?.TryTriggerSource(EventSource.MissionStart, npc);
                else if (availability.RequiresActor && context.Source == ActionRequestSource.Player)
                    TriggerMissionSource(data, npc, false);
            }
            catch (Exception exception) { Debug.LogError($"任务启动通知失败: {exception}"); }
            reason = null;
        }
        finally { submittingMission = false; }
        SaveManager.Instance?.AutoSave();
        return true;
    }

    public void EvaluateMission(Mission mission)
    {
        ResolveMissionOutcome(mission, false);
    }

    internal void EvaluateMissionAfterNode(Mission mission)
    {
        ResolveMissionOutcome(mission, true);
    }

    private void ResolveMissionOutcome(Mission mission, bool continuingOwnNode)
    {
        if (mission == null || IsSubmittingMission || resolvingOutcome != null ||
            resolvingNode != null && (!continuingOwnNode || resolvingNode != mission)) return;
        resolvingOutcome = mission;
        outcomeInventoryCommitted = false;
        try { EvaluateMissionCore(mission); }
        catch (Exception)
        {
            if (outcomeInventoryCommitted) mission.TerminateAfterPartialEffects("奖励已入库，后续任务处理异常");
            throw;
        }
        finally
        {
            resolvingOutcome = null;
            outcomeInventoryCommitted = false;
            SaveManager.Instance?.AutoSave();
        }
    }

    private void EvaluateMissionCore(Mission mission)
    {
        if (mission == null || (mission.State != MissionState.Active && mission.State != MissionState.WaitingNode)) return;
        if (mission.MapContext != null)
        {
            EvaluateMapMission(mission);
            return;
        }
        if (mission.Data.threatMissionKind == ThreatMissionKind.Investigation)
        {
            EvaluateThreatInvestigation(mission);
            return;
        }
        NPCRuntime npc =
            mission.AssignedNPC;

        MissionData data =
            mission.Data;

        if (IsLaborOnlyFoundingAction(data.foundingAction))
        {
            // 工期已经结束；待领奖不再占劳力，补领也不能再次释放其他任务的劳力。
            PlayerManager.Instance.ReleaseLabor(data.laborCost);
            if (!TryDeliverLaborReward(mission))
            {
                mission.WaitForReward();
                RecordResult(mission, MissionState.AwaitingReward);
                Debug.LogWarning($"Labor mission reward is waiting for warehouse space: {data.name}");
                return;
            }
            mission.CompleteMission();
            RecordResult(mission, MissionState.Completed);
            RemoveMission(mission);
            SaveManager.Instance?.AutoSave();
            return;
        }


        if (npc == null)
        {

            Debug.LogWarning(
                "任务没有执行NPC"
            );

            return;

        }

        if (mission.ResultTier != MissionResultTier.Insufficient)
        {

            if (mission.ResultTier == MissionResultTier.Excellent) mission.ApplyExcellentRewardBonus();
            RecordMissionOutcome(npc, data, mission.ResultTier);
            RecordGrowthApplication(mission);

            if (!TryDeliverCharacterReward(mission))
            {
                mission.WaitForReward();
                NPCManager.Instance.Recover(npc);
                RecordResult(mission, MissionState.AwaitingReward);
                Debug.LogWarning($"仓库容量不足，任务奖励等待领取: {data.name}");
                return;
            }

            Debug.Log(
                $"【{npc.Data.npcName}】成功完成任务：【{data.name}】"
            );

            ApplyFoundingSuccess(data, npc);
            mission.CompleteMission();

            if (data.missionType == MissionType.Combat)
                npc.AddCombatExperience(mission.ResultTier == MissionResultTier.Excellent ? 5 : 3);

            NPCManager.Instance.Recover(npc);

            RecordResult(mission, MissionState.Completed);
            TriggerMissionSource(data, npc, true);
            RemoveMission(mission);
            SaveManager.Instance?.AutoSave();

        }
        else
        {

            if (data.missionType == MissionType.Combat)
                npc.AddCombatExperience(1);
            RecordMissionOutcome(npc, data, MissionResultTier.Insufficient);

            Debug.Log(
                $"任务失败：【{npc.Data.npcName}】能力不足"
            );


            mission.FailMission();

        }

    }

    private void EvaluateThreatInvestigation(Mission mission)
    {
        NPCRuntime npc = mission.AssignedNPC;
        if (npc == null || !npc.Character.IsAlive)
        {
            mission.FailMission(false);
            return;
        }
        ActiveThreatState threat = ExternalThreatRules.GetState();
        if (threat == null || (threat.status != ExternalThreatStatus.Scheduled &&
            threat.status != ExternalThreatStatus.Active))
        {
            ExperienceRecordRules.Add(npc.Character, ActionDay,
                ExperienceType.Mission, ExperienceImportance.Major, "mission",
                "调查青石村威胁时，威胁已被处理。", mission.Data.id);
            mission.CompleteMission();
            RecordResult(mission, MissionState.Completed);
            SaveManager.Instance?.AutoSave();
            return;
        }
        int gain = ExternalThreatRules.AddIntelligence(npc);
        ExperienceRecordRules.Add(npc.Character, ActionDay,
            ExperienceType.Mission, ExperienceImportance.Major, "mission",
            "深入调查青石村的异动后，掌握了新的威胁线索。", mission.Data.id,
            new[] { ExperienceRecordRules.Value("intelligenceGain", gain) });
        mission.CompleteMission();
        RecordResult(mission, MissionState.Completed);
        SaveManager.Instance?.AutoSave();
    }

    private void EvaluateMapMission(Mission mission)
    {
        NPCRuntime npc = mission.AssignedNPC;
        if (npc == null || !npc.Character.IsAlive || mission.ResultTier == MissionResultTier.Insufficient)
        {
            mission.FailMission(npc != null && npc.Character.IsAlive);
            return;
        }
        if (!WorldMapContentRules.CanStartAction(WorldMapSession.Current, WorldMapSession.Progress,
                mission.MapContext, out string reason))
        {
            Debug.LogWarning($"地图任务目标状态已变化：{reason}");
            mission.FailMission(false);
            return;
        }
        if (mission.ResultTier == MissionResultTier.Excellent) mission.ApplyExcellentRewardBonus();
        RecordGrowthApplication(mission);
        if (!TryDeliverCharacterReward(mission))
        {
            mission.WaitForReward();
            NPCManager.Instance?.Recover(npc);
            RecordResult(mission, MissionState.AwaitingReward);
            return;
        }
        if (!WorldMapContentRules.CompleteSuccessfulAction(WorldMapSession.Current, WorldMapSession.Progress,
            mission.MapContext, mission.ResultTier, ActionDay,
            out string completionReason))
        {
            mission.TerminateAfterPartialEffects($"奖励已入库，地图目标结算失败：{completionReason}");
            return;
        }
        RecordMissionOutcome(npc, mission.Data, mission.ResultTier);
        mission.CompleteMission();
        NPCManager.Instance?.Recover(npc);
        RecordResult(mission, MissionState.Completed);
        EventManager.Instance?.TryTriggerSource(EventSource.Exploration, npc);
        SaveManager.Instance?.AutoSave();
        WorldMapSession.NotifyProgressChanged();
    }


    /// <summary>
    /// 删除已经结束的任务
    /// </summary>
    public void RemoveMission(
        Mission mission)
    {

        if (activeMissions.Contains(mission))
        {

            activeMissions.Remove(mission);

            if (mission.AssignedNPC != null &&
                mission.AssignedNPC.CurrentMission == mission &&
                mission.AssignedNPC.Character.IsAlive &&
                mission.AssignedNPC.State != NPCState.Injured)
            {
                NPCManager.Instance.Recover(mission.AssignedNPC);
            }

            Debug.Log(
                $"移除任务:{mission.Data.name}"
            );

        }

    }

    public bool CanTriggerMission(string missionId, NPCRuntime npc, out string reason)
    {
        ActionAvailability result = ActionAvailabilityRules.QueryMission(GetMissionData(missionId), npc,
            ActionDecisionContext.ForPlayer());
        reason = result.CanExecute && !result.RequiresActor ? "请通过劳动力任务入口安排" : result.Reason;
        return result.CanExecute && result.RequiresActor;
    }

    public bool CanTriggerLaborMission(string missionId, out string reason)
    {
        MissionData data = GetMissionData(missionId);
        if (data == null || !IsLaborOnlyFoundingAction(data.foundingAction))
        { reason = "该任务不是劳动力任务"; return false; }
        ActionAvailability result = ActionAvailabilityRules.QueryMission(data, null, ActionDecisionContext.ForPlayer());
        reason = result.Reason;
        return result.CanExecute;
    }

    private bool TrySpendMissionCosts(MissionData data, out string reason)
    {
        if (!ActionAvailabilityRules.TryBuildMissionCostOperations(data, out List<InventoryOperation> operations, out reason)) return false;
        if (operations.Count == 0) return true;
        if (WarehouseManager.Instance == null) { reason = "仓库系统尚未初始化"; return false; }
        InventoryBatchResult result = WarehouseManager.Instance.TryApplyBatch(operations);
        reason = result.Reason;
        return result.Success;
    }

    private void RefundMissionCosts(MissionData data)
    {
        if (!ActionAvailabilityRules.TryBuildMissionCostOperations(data, out List<InventoryOperation> costs, out _) || costs.Count == 0) return;
        InventoryBatchResult result = WarehouseManager.Instance.TryApplyBatch(
            costs.Select(cost => new InventoryOperation(cost.ItemId, -cost.CountChange)).ToList());
        if (!result.Success) Debug.LogError($"任务提交取消后的成本退还失败：{result.Reason}");
    }

    private void ApplyFoundingSuccess(MissionData data, NPCRuntime actor)
    {
        if (data == null) return;
        // 只由实际奖励交付成功后的完成/补领路径调用，随任务终态一起保存。
        if (data.inheritancePreparationReward > 0)
            PlayerManager.Instance.AddInheritancePreparation(
                Math.Min(data.inheritancePreparationReward, FoundingRules.MaxUnderstanding), actor);
        if (data.foundingAction == FoundingActionKind.None) return;
        switch (data.foundingAction)
        {
            case FoundingActionKind.RepairFacility:
                if (Enum.TryParse(data.foundingTargetId, out FacilityType repaired))
                    PlayerManager.Instance.SetFacilityAvailableForStory(repaired);
                break;
            case FoundingActionKind.VillagePreach:
                PlayerManager.Instance.AddVillageRelation(10, actor);
                break;
            case FoundingActionKind.VillageHelp:
                PlayerManager.Instance.AddVillageRelation(20, actor);
                ExternalThreatRules.RestoreLaborAfterVillageHelp();
                break;
            case FoundingActionKind.BuildRouteFacility:
                if (Enum.TryParse(data.foundingTargetId, out FacilityType built))
                    PlayerManager.Instance.SetFacilityAvailableForStory(built);
                PlayerManager.Instance.ReleaseLabor(data.laborCost);
                PlayerManager.Instance.EvaluateFoundingCompletion();
                break;
            case FoundingActionKind.LaborGather:
            case FoundingActionKind.LaborBuild:
            case FoundingActionKind.LaborCultivate:
                break;
            case FoundingActionKind.RouteFormation:
                EventManager.Instance?.TryEnqueueEventById("founding_formation_action", actor);
                break;
        }
    }

    private static void TriggerMissionSource(MissionData data, NPCRuntime actor, bool completed)
    {
        if (EventManager.Instance == null || data == null) return;
        if (data.requiredFacility == FacilityType.SecretRealm && data.isFacilityAction)
            EventManager.Instance.TryTriggerSource(EventSource.SecretRealm, actor);
        else if (data.requiredFacility == FacilityType.AlchemyRoom && data.isFacilityAction)
            EventManager.Instance.TryTriggerSource(EventSource.Alchemy, actor);
        else
            EventManager.Instance.TryTriggerSource(completed ? EventSource.MissionComplete : EventSource.MissionStart, actor);
    }

    internal static bool IsKnownItem(string itemId) => ItemDatabase.IsKnownItem(itemId);

    public IReadOnlyList<Mission> GetActiveMissions()
    {
        return activeMissions.AsReadOnly();
    }

    public bool TryClaimReward(Mission mission, out string reason)
    {
        if (IsSubmittingMission || IsResolvingOutcome) { reason = "正在处理任务，请稍后再试"; return false; }
        if (mission == null || mission.State != MissionState.AwaitingReward || !activeMissions.Contains(mission))
        { reason = "任务没有待领取奖励"; return false; }
        resolvingOutcome = mission;
        outcomeInventoryCommitted = false;
        try
        {
            bool mapProgressChanged = mission.MapContext != null;
            if (mapProgressChanged && !WorldMapContentRules.CanStartAction(WorldMapSession.Current,
                WorldMapSession.Progress, mission.MapContext, out reason)) return false;
            bool delivered = IsLaborOnlyFoundingAction(mission.Data.foundingAction)
                ? TryDeliverLaborReward(mission) : TryDeliverCharacterReward(mission);
            if (!delivered) { reason = "奖励未能完整入库，请检查仓库"; return false; }
            if (mapProgressChanged)
            {
                if (!WorldMapContentRules.CompleteSuccessfulAction(WorldMapSession.Current, WorldMapSession.Progress,
                    mission.MapContext, mission.ResultTier, ActionDay, out reason))
                {
                    mission.TerminateAfterPartialEffects($"奖励已入库，地图目标结算失败：{reason}");
                    return false;
                }
            }
            else if (!IsLaborOnlyFoundingAction(mission.Data.foundingAction))
            {
                ApplyFoundingSuccess(mission.Data, mission.AssignedNPC);
                if (mission.Data.missionType == MissionType.Combat)
                    mission.AssignedNPC?.AddCombatExperience(mission.ResultTier == MissionResultTier.Excellent ? 5 : 3);
            }
            RecordGrowthApplication(mission);
            mission.CompleteMission();
            RecordResult(mission, MissionState.Completed);
            if (mapProgressChanged)
            {
                EventManager.Instance?.TryTriggerSource(EventSource.Exploration, mission.AssignedNPC);
                WorldMapSession.NotifyProgressChanged();
            }
            else if (!IsLaborOnlyFoundingAction(mission.Data.foundingAction))
                TriggerMissionSource(mission.Data, mission.AssignedNPC, true);
            reason = null;
            return true;
        }
        catch (Exception)
        {
            if (outcomeInventoryCommitted) mission.TerminateAfterPartialEffects("奖励已入库，后续任务处理异常");
            throw;
        }
        finally
        {
            bool changed = outcomeInventoryCommitted;
            resolvingOutcome = null;
            outcomeInventoryCommitted = false;
            if (changed) SaveManager.Instance?.AutoSave();
        }
    }

    public int CancelAwaitingMissionsForCharacter(string characterId)
    {
        if (string.IsNullOrWhiteSpace(characterId)) return 0;
        List<Mission> cancelled = activeMissions.Where(mission => mission?.AssignedNPC?.CharacterId == characterId &&
            mission.State == MissionState.AwaitingReward).ToList();
        foreach (Mission mission in cancelled)
        {
            if (!mission.CancelAwaitingReward()) continue;
            RecordResult(mission, MissionState.Failed);
            RemoveMission(mission);
        }
        return cancelled.Count;
    }

    private void RegisterMapMissionTemplates()
    {
        RegisterMapTemplate(WorldMapContentRules.ExploreMissionId, "派遣探索", 2, 8, 8, 55);
        RegisterMapTemplate(WorldMapContentRules.InvestigateSpiritSpringMissionId, "调查灵泉", 2, 6, 10, 50);
        RegisterMapTemplate(WorldMapContentRules.DevelopSpiritSpringMissionId, "开发灵泉", 3, 8, 12, 60);
        RegisterMapTemplate(WorldMapContentRules.EstablishVillageRelationMissionId, "建立村庄关系", 3, 7, 11, 55);
        RegisterMapTemplate(WorldMapContentRules.DevelopSpiritMineMissionId, "开发灵矿", 3, 8, 12, 60);
        RegisterMapTemplate(WorldMapContentRules.DevelopResourceNodeMissionId, "开发资源节点", 3, 8, 12, 60);
        RegisterMapTemplate(WorldMapContentRules.BuildCaveResidenceOutpostMissionId, "建立洞府据点规则", 3, 9, 10, 62);
        RegisterMapTemplate(WorldMapContentRules.ClearBeastLairMissionId, "清理兽巢", 2, 11, 7, 65);
        RegisterMapTemplate(WorldMapContentRules.InvestigateRuinMissionId, "调查遗迹", 2, 6, 12, 58);
    }

    private void RegisterMapTemplate(string id, string name, int days,
        int requiredAttack, int requiredIntelligence, int requiredCombatPower)
    {
        missionTemplates[id] = new MissionData
        {
            id = id, name = name, description = name, missionType = MissionType.Exploration,
            generatedByMap = true,
            isMajorExperience = true,
            needDays = days, itemRewards = new List<ItemReward>(), nodes = new List<MissionNodeData>(),
            requiredAttack = requiredAttack, requiredIntelligence = requiredIntelligence,
            requiredCombatPower = requiredCombatPower, excellentScore = 135
        };
    }

    private static string TemplateIdFor(MapActionType action)
    {
        switch (action)
        {
            case MapActionType.Explore: return WorldMapContentRules.ExploreMissionId;
            case MapActionType.InvestigateSpiritSpring: return WorldMapContentRules.InvestigateSpiritSpringMissionId;
            case MapActionType.DevelopSpiritSpring: return WorldMapContentRules.DevelopSpiritSpringMissionId;
            case MapActionType.EstablishVillageRelation: return WorldMapContentRules.EstablishVillageRelationMissionId;
            case MapActionType.DevelopSpiritMine: return WorldMapContentRules.DevelopSpiritMineMissionId;
            case MapActionType.DevelopResourceNode: return WorldMapContentRules.DevelopResourceNodeMissionId;
            case MapActionType.BuildCaveResidenceOutpost: return WorldMapContentRules.BuildCaveResidenceOutpostMissionId;
            case MapActionType.ClearBeastLair: return WorldMapContentRules.ClearBeastLairMissionId;
            case MapActionType.InvestigateRuin: return WorldMapContentRules.InvestigateRuinMissionId;
            default: return null;
        }
    }

    private void RecordMissionOutcome(NPCRuntime npc, MissionData data, MissionResultTier tier)
    {
        if (npc?.Character == null || data == null) return;
        string result = tier == MissionResultTier.Excellent ? "优秀" :
            tier == MissionResultTier.Insufficient ? "能力不足" : "达标";
        ExperienceRecordRules.Add(npc.Character, ActionDay,
            ExperienceType.Mission, data.isMajorExperience ? ExperienceImportance.Major : ExperienceImportance.Minor,
            "mission", $"{result}：{data.name}", data.id,
            new[] { ExperienceRecordRules.Value("result", result), ExperienceRecordRules.Value("name", data.name) });
        if (tier != MissionResultTier.Insufficient && data.techniqueUnderstandingReward > 0f)
            npc.AddTechniqueUnderstanding(data.techniqueUnderstandingReward);
        DiscipleMentalStateRules.ApplyMissionResult(npc, data.id, tier);
    }

    public static bool IsAutonomousMission(MissionData data)
    {
        return data != null && !data.isPlayerAssignable && !string.IsNullOrWhiteSpace(data.id) &&
            data.id.StartsWith("disciple_ai_", StringComparison.Ordinal);
    }

    public bool CanDispatchOrCancelAutonomous(NPCRuntime npc) =>
        ActionAvailabilityRules.CanArrange(npc, ActionDecisionContext.ForPlayer());

    public bool TryCancelAutonomousMission(NPCRuntime npc, out string reason)
    {
        if (submittingMission || IsResolvingOutcome) { reason = "正在处理任务，请稍后再试"; return false; }
        return TryCancelAutonomousMissionInternal(npc, true, out reason);
    }

    private bool TryCancelAutonomousMissionInternal(NPCRuntime npc, bool save, out string reason)
    {
        if (npc == null) { reason = "弟子不存在"; return false; }
        var occupation = ActionOccupancyRules.Query(npc, ActionDay,
            ActionOccupancyRules.Capture(npc, ActionDay));
        if (occupation.CanDispatch) { reason = null; return true; }
        Mission oldMission = npc.CurrentMission;
        if (!occupation.CanCancelAutonomous || oldMission == null || !oldMission.CancelAutonomousByPlayer())
        {
            reason = string.IsNullOrWhiteSpace(occupation.Reason) ? "当前行动不能无损中止" : occupation.Reason;
            return false;
        }
        npc.Character.AddLifeRecord(ActionDay, "Decision", $"玩家安排中止自由行动：{oldMission.Data.name}", oldMission.Data.id);
        if (save) SaveManager.Instance?.AutoSave();
        reason = null;
        return true;
    }

    private void RecordResult(Mission mission, MissionState state)
    {
        string tier = state == MissionState.Completed
            ? (mission.ResultTier == MissionResultTier.Excellent ? "优秀" : "达标")
            : state == MissionState.Failed ? "能力不足" : string.Empty;
        dailyResults.Add(new MissionDayResult
        {
            missionId = mission.Data.id,
            missionName = string.IsNullOrEmpty(tier) ? mission.Data.name : $"{mission.Data.name}（{tier}）",
            state = state
        });
    }

    public void NotifyMissionFailed(Mission mission)
    {
        if (mission?.Data != null && mission.Data.laborCost > 0)
            PlayerManager.Instance?.ReleaseLabor(mission.Data.laborCost);
        RecordResult(mission, MissionState.Failed);
        EventManager.Instance?.TryTriggerSource(EventSource.MissionFailed, mission.AssignedNPC);
    }

    public void NotifyVillageThreatCancellation(Mission mission)
    {
        if (mission?.Data == null) return;
        if (mission.Data.laborCost > 0) PlayerManager.Instance?.ReleaseLabor(mission.Data.laborCost);
        dailyResults.Add(new MissionDayResult
        {
            missionId = mission.Data.id,
            missionName = $"{mission.Data.name}（青石村受袭中止）",
            state = MissionState.Failed
        });
        TimeManager.Instance?.RecordThreatNotice($"青石村受袭中止任务：{mission.Data.name}");
    }

    public int CancelLaborMissionsUntilValid()
    {
        VillageState village = PlayerManager.Instance?.playerData?.founding?.village;
        if (village == null) return 0;
        int cancelled = 0;
        while (village.reservedLabor > village.totalLabor)
        {
            WorldMapProgressState progress = WorldMapSession.Progress;
            var clearing = progress?.functionalZones?.Where(zone =>
                zone?.stage == FunctionalZoneStage.ClearingWithLabor).OrderBy(zone => zone.cellIndex).FirstOrDefault();
            if (clearing != null)
            {
                string name = SectFunctionalZoneRules.DisplayName(WorldMapSession.Current, clearing);
                if (!SectFunctionalZoneRules.CancelLaborClearing(progress, clearing)) break;
                TimeManager.Instance?.RecordThreatNotice($"青石村劳力不足，已停工并撤销{name}");
                cancelled++;
                continue;
            }
            Mission target = activeMissions
                .Where(item => item?.Data != null && item.Data.laborCost > 0 &&
                    (item.State == MissionState.Active || item.State == MissionState.WaitingNode))
                .OrderByDescending(item => item.RemainingDays)
                .ThenBy(item => item.Data.id, StringComparer.Ordinal)
                .FirstOrDefault();
            if (target == null) break;
            target.CancelForVillageThreat();
            cancelled++;
        }
        return cancelled;
    }

    public List<MissionDayResult> ConsumeDailyResults()
    {
        List<MissionDayResult> result = new List<MissionDayResult>(dailyResults);
        dailyResults.Clear();
        return result;
    }

    public void RestoreMissions(IEnumerable<MissionSaveData> savedMissions)
    {
        activeMissions.Clear();
        foreach (MissionSaveData saved in savedMissions ?? Enumerable.Empty<MissionSaveData>())
        {
            if (saved == null || string.IsNullOrWhiteSpace(saved.missionId))
            {
                Debug.LogWarning("跳过缺少任务ID的存档任务");
                continue;
            }
            MissionData data = GetMissionData(saved.missionId);
            NPCRuntime npc = NPCManager.Instance?.GetRuntime(saved.assignedCharacterId);
            bool laborOnly = data != null && IsLaborOnlyFoundingAction(data.foundingAction);
            if (data == null || (!laborOnly && (npc == null || !npc.Character.IsAlive)))
            {
                Debug.LogWarning($"跳过无法恢复的任务: {saved.missionId}");
                if (npc != null && npc.State == NPCState.Busy && npc.CurrentMission == null) npc.SetState(NPCState.Idle);
                continue;
            }
            activeMissions.Add(new Mission(data, saved, npc));
        }
        if (NPCManager.Instance == null) return;
        foreach (NPCRuntime npc in NPCManager.Instance.GetLivingNPC()
            .Where(item => item.State == NPCState.Busy && item.CurrentMission == null))
        {
            Debug.LogWarning($"清理没有可恢复任务的忙碌弟子: {npc.CharacterId}");
            npc.SetState(NPCState.Idle);
        }
    }


    /// <summary>
    /// 每天推进任务
    /// </summary>
    public void ProcessDay(int currentDay)
    {
        if (processingDay >= 0) return;
        processingDay = currentDay;
        try
        {
            // 完成任务会从活动列表移除，使用副本迭代。
            foreach (Mission mission in new List<Mission>(activeMissions))
            {
                if (mission.MountainOrder != null)
                {
                    if (mission.State == MissionState.Active) MountainOrders.Advance(mission, currentDay);
                    continue;
                }
                if (mission.Data.isFacilityAction && mission.State == MissionState.Active)
                {
                    if (mission.Data.requiredFacility == FacilityType.SecretRealm)
                        EventManager.Instance?.TryTriggerSource(EventSource.SecretRealm, mission.AssignedNPC);
                    else if (mission.Data.requiredFacility == FacilityType.AlchemyRoom)
                        EventManager.Instance?.TryTriggerSource(EventSource.Alchemy, mission.AssignedNPC);
                }
                mission.PassOneDay();
            }
            if (!MountainOrders.IsMountain) RefreshDailyCandidates(currentDay);
        }
        finally { processingDay = -1; }
    }

    public IReadOnlyList<string> GetDailyMissionCandidateIds() => dailyMissionCandidateIds.AsReadOnly();

    public void RefreshDailyCandidates(int day, bool force = false)
    {
        dailyMissionCandidateIds.Clear();
        dailyMissionCandidateIds.AddRange(missionTemplates.Values
            .Where(data => !data.isStoryAction && !data.isFacilityAction && IsMissionVisible(data))
            .OrderBy(data => data.id)
            .Select(data => data.id));
        missionCandidateDay = day;
    }

    public void RestoreDailyCandidates(int day, IEnumerable<string> ids)
    {
        RefreshDailyCandidates(day, true);
    }

    public IReadOnlyList<MissionData> GetVisibleMissions()
    {
        return missionTemplates.Values.Where(IsMissionVisible).OrderBy(data => data.missionType).ThenBy(data => data.id).ToList();
    }

    public bool IsMissionVisible(MissionData data) => ActionAvailabilityRules.IsPlayerVisible(data);

    public int MissionCandidateDay => missionCandidateDay;


    /// <summary>
    /// 获取任务模板
    ///
    /// 给UI显示使用
    /// </summary>
    public MissionData GetMissionData(
        string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;

        if (
            missionTemplates.TryGetValue(
                id,
                out MissionData data
            ))
        {
            return data;
        }


        return null;

    }


    public void TestCreate()
    {
        Mission m = CreateMission("combat_001");

        Debug.Log(
            m == null ? "失败" : "成功创建"
        );
    }


    /// <summary>
    /// 获取所有任务模板
    ///
    /// 给任务列表使用
    /// </summary>
    public List<MissionData> GetMissionPool()
    {

        return new List<MissionData>(
            missionTemplates.Values
        );

    }

    internal static bool IsLaborOnlyFoundingAction(FoundingActionKind action)
    {
        return action == FoundingActionKind.LaborGather ||
               action == FoundingActionKind.LaborBuild ||
               action == FoundingActionKind.LaborCultivate;
    }

    private bool TryDeliverCharacterReward(Mission mission)
    {
        if (RewardManager.Instance == null || !RewardManager.Instance.TryGiveReward(mission.AssignedNPC, mission.Reward)) return false;
        outcomeInventoryCommitted = true;
        return true;
    }

    private bool TryDeliverLaborReward(Mission mission)
    {
        Reward reward = mission.Reward;
        WarehouseManager warehouse = WarehouseManager.Instance;
        if (reward == null || warehouse == null) return false;
        List<InventoryOperation> operations = new List<InventoryOperation>();
        foreach (ItemReward item in reward.Items ?? new List<ItemReward>())
        {
            if (item == null || item.count <= 0) return false;
            operations.Add(new InventoryOperation(item.itemId, item.count));
        }
        InventoryBatchResult result = warehouse.TryApplyBatch(operations);
        if (!result.Success) return false;
        outcomeInventoryCommitted = true;
        if (mission.Data.foundingAction == FoundingActionKind.LaborGather &&
            result.ActualChanges.Any(item => item.itemId == FacilityRules.BasicMaterialId && item.countChange > 0))
            PlayerManager.Instance?.RecordFirstLaborDelivery(ActionDay);
        return true;
    }

    internal void RecordPartialEffectsFailure(Mission mission, string reason)
    {
        dailyResults.Add(new MissionDayResult { missionId = mission.Data.id,
            missionName = $"{mission.Data.name}（效果中断）", state = MissionState.Failed });
        mission.AssignedNPC?.Character.AddLifeRecord(ActionDay, "Mission",
            $"{mission.Data.name}效果中断：{reason}；已执行结果保留，不再重试该选项。", mission.Data.id);
        Debug.LogWarning($"任务效果中断：{mission.Data.id}，{reason}");
    }

    private void RecordGrowthApplication(Mission mission)
    {
        if (mission?.AssignedNPC == null || mission.Data.requiredCombatPower <= 0 ||
            mission.ResultTier == MissionResultTier.Insufficient) return;
        PlayerManager.Instance?.RecordFirstGrowthApplied(mission.AssignedNPC.CharacterId,
            mission.CultivationCombatPowerContribution,
            ActionDay);
    }




}
