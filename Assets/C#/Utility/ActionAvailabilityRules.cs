using System;
using System.Collections.Generic;
using System.Linq;
using Cultivation4X.WorldMap;

public enum ActionRequestSource { Player, Autonomous, Story }
public enum ActionBlockReason
{
    None, MissingDefinition, UnavailableSystem, Hidden, InvalidDefinition, ActorRequired,
    ActorUnavailable, FacilityUnavailable, FacilityOccupied, DuplicateTarget, InsufficientItems,
    InsufficientLabor, SourceNotAllowed, IdentityMismatch, Cooldown, ScheduleConflict, InvalidTarget
}

/// <summary>日期由命令来源确定；界面只选择内容与人员，不指定执行日期。</summary>
public sealed class ActionDecisionContext
{
    public ActionRequestSource Source { get; private set; }
    public int DecisionDay { get; private set; }
    public int FirstExecutionDay { get; private set; }

    private ActionDecisionContext(ActionRequestSource source, int decisionDay, int firstDay)
    { Source = source; DecisionDay = decisionDay; FirstExecutionDay = firstDay; }

    public static ActionDecisionContext ForPlayer() => new ActionDecisionContext(ActionRequestSource.Player,
        TimeManager.Instance?.SettlementDay ?? 1, TimeManager.Instance?.SettlementDay ?? 1);
    public static ActionDecisionContext ForAutonomous(int settledDay) => new ActionDecisionContext(
        ActionRequestSource.Autonomous, Math.Max(0, settledDay), Math.Max(0, settledDay) + 1);
    public static ActionDecisionContext ForStory() => new ActionDecisionContext(ActionRequestSource.Story,
        TimeManager.Instance?.SettlementDay ?? 1, TimeManager.Instance?.SettlementDay ?? 1);
    internal static ActionDecisionContext ForDailyExecution(int day) =>
        new ActionDecisionContext(ActionRequestSource.Autonomous, day, day);
}

/// <summary>只读派生结果，不保管任务、库存或人员运行状态。</summary>
public sealed class ActionAvailability
{
    public bool Visible { get; internal set; } = true;
    public bool CanExecute => ReasonCode == ActionBlockReason.None;
    public bool CanSelect => Visible && (CanExecute || ReasonCode == ActionBlockReason.ActorRequired);
    public ActionBlockReason ReasonCode { get; internal set; }
    public string Reason { get; internal set; }
    public int Duration { get; internal set; }
    public int FirstExecutionDay { get; internal set; }
    public bool RequiresActor { get; internal set; }
    public ActionOccupancyResult Occupation { get; internal set; }
    public IReadOnlyDictionary<string, long> Costs { get; internal set; } = new Dictionary<string, long>();
}

public static class ActionAvailabilityRules
{
    public static int GetActualDuration(MissionData data) => data == null ? 0 :
        data.isFacilityAction && !data.isStoryAction && FacilityRules.UsesFixedFacilityAction(data.requiredFacility)
            ? FacilityRules.ActionDays(data.requiredFacility) : data.needDays;

    public static IReadOnlyList<ItemReward> GetActualItemRewards(MissionData data)
    {
        List<ItemReward> rewards = (data?.itemRewards ?? new List<ItemReward>())
            .Select(item => item == null ? null : new ItemReward { itemId = item.itemId, count = item.count }).ToList();
        if (data != null && data.isFacilityAction && !data.isStoryAction &&
            FacilityRules.UsesFixedFacilityAction(data.requiredFacility) && rewards.Count == 1 &&
            rewards[0] != null && rewards[0].count > 0)
            rewards[0].count = FacilityRules.ActionOutput(data.requiredFacility);
        return rewards;
    }

    public static bool IsWorking(Mission mission) => mission != null &&
        (mission.State == MissionState.Active || mission.State == MissionState.WaitingNode);

    public static Mission GetFacilityOccupant(FacilityType facility) =>
        MissionManager.Instance?.GetActiveMissions().FirstOrDefault(mission => IsWorking(mission) &&
            mission.Data?.isFacilityAction == true && mission.Data.requiredFacility == facility);

    public static bool IsPlayerVisible(MissionData data)
    {
        return IsPlayerVisibleBeforeRecipeReplacement(data) && !ProductionCatalog.IsReplaced(data);
    }

    internal static bool IsPlayerVisibleBeforeRecipeReplacement(MissionData data)
    {
        if (data == null || !data.isPlayerAssignable || data.missionType == MissionType.WorldEvent || data.generatedByMap)
            return false;
        if (data.inheritancePreparationReward < 0 || InheritancePreparationLockReason(data) != null)
            return false;
        if (data.threatMissionKind == ThreatMissionKind.Investigation)
        {
            ActiveThreatState threat = ExternalThreatRules.GetState();
            return threat != null && (threat.status == ExternalThreatStatus.Scheduled ||
                threat.status == ExternalThreatStatus.Active) && threat.intelligence < 100;
        }
        FoundingState founding = PlayerManager.Instance?.playerData?.founding;
        if (data.isStoryAction)
        {
            if (!GameFlowPermission.HasReachedCave(founding)) return false;
            if (data.foundingAction == FoundingActionKind.RepairFacility &&
                Enum.TryParse(data.foundingTargetId, out FacilityType repaired) &&
                PlayerManager.Instance.HasFacility(repaired)) return false;
            if (data.foundingAction == FoundingActionKind.BuildRouteFacility ||
                data.foundingAction == FoundingActionKind.RouteAlchemy || data.foundingAction == FoundingActionKind.RouteForge ||
                data.foundingAction == FoundingActionKind.RouteFormation)
            {
                FoundingTechniqueOption option = FoundingRules.GetTechniqueOption(founding.selectedTechniqueId);
                return option != null && (option.buildMissionId == data.id || option.actionMissionId == data.id);
            }
            return true;
        }
        return GameFlowPermission.IsSectEstablished(founding) &&
            data.missionRank <= FacilityRules.MaxMissionRankForReputation(PlayerManager.Instance.playerData.reputation) &&
            (!data.requiresFacility || PlayerManager.Instance.HasFacility(data.requiredFacility));
    }

    public static ActionAvailability QueryMission(MissionData data, NPCRuntime actor, ActionDecisionContext context)
    {
        context = context ?? ActionDecisionContext.ForPlayer();
        ActionAvailability result = NewResult(data, context);
        if (data == null) return Block(result, ActionBlockReason.MissingDefinition, "任务不存在", false);
        if (GetActualDuration(data) <= 0 || data.laborCost < 0 || data.inheritancePreparationReward < 0)
            return Block(result, ActionBlockReason.InvalidDefinition, "任务工期、劳力或传承整理奖励配置无效");
        if (MissionManager.Instance == null)
            return Block(result, ActionBlockReason.UnavailableSystem, "任务系统未初始化");
        string inheritanceLock = InheritancePreparationLockReason(data);
        if (inheritanceLock != null)
            return Block(result, ActionBlockReason.Hidden, inheritanceLock, false);
        if (context.Source == ActionRequestSource.Player)
        {
            if (PlayerManager.Instance == null || WarehouseManager.Instance == null)
                return Block(result, ActionBlockReason.UnavailableSystem, "资源系统尚未初始化");
            if (!IsPlayerVisible(data)) return Block(result, ActionBlockReason.Hidden, "当前宗门状态未开放该任务", false);
        }
        if (context.Source == ActionRequestSource.Autonomous)
        {
            if (data.nodes != null && data.nodes.Count > 0)
                return Block(result, ActionBlockReason.SourceNotAllowed, "任务包含节点");
            if (data.itemCosts != null && data.itemCosts.Count > 0 || data.laborCost > 0)
                return Block(result, ActionBlockReason.SourceNotAllowed, "需要消耗资源");
            if (data.missionType == MissionType.WorldEvent || data.generatedByMap || data.isStoryAction ||
                data.inheritancePreparationReward > 0 ||
                data.foundingAction != FoundingActionKind.None || data.threatMissionKind != ThreatMissionKind.None)
                return Block(result, ActionBlockReason.SourceNotAllowed, "不属于自主任务");
        }
        if (data.requiresFacility && PlayerManager.Instance?.HasFacility(data.requiredFacility) != true)
            return Block(result, ActionBlockReason.FacilityUnavailable, "对应宗门功能尚未开放");
        if (data.threatMissionKind == ThreatMissionKind.Investigation && ExternalThreatRules.IsInvestigationRunning())
            return Block(result, ActionBlockReason.DuplicateTarget, "已有弟子正在调查该威胁");
        if (data.isFacilityAction && GetFacilityOccupant(data.requiredFacility) != null)
            return Block(result, ActionBlockReason.FacilityOccupied, "该设施正在使用");
        if (data.isStoryAction && !data.isFacilityAction && !string.IsNullOrEmpty(data.foundingTargetId) &&
            MissionManager.Instance.GetActiveMissions().Any(mission => IsWorking(mission) &&
                mission.Data?.isStoryAction == true && mission.Data.foundingTargetId == data.foundingTargetId))
            return Block(result, ActionBlockReason.DuplicateTarget, "该剧情行动已经在进行");
        if (!result.RequiresActor && MissionManager.Instance.GetActiveMissions().Any(mission => IsWorking(mission) &&
            mission.Data?.foundingAction == data.foundingAction))
            return Block(result, ActionBlockReason.DuplicateTarget, "同类劳动力任务已在进行");
        if (!CheckFounding(data, actor, result)) return result;
        if (data.laborCost > 0)
        {
            VillageState village = PlayerManager.Instance?.playerData?.founding?.village;
            if (village == null || village.totalLabor - village.reservedLabor < data.laborCost)
                return Block(result, ActionBlockReason.InsufficientLabor, "可用劳动力不足");
        }
        if (!TryBuildMissionCostOperations(data, out List<InventoryOperation> operations, out string reason))
            return Block(result, ActionBlockReason.InvalidDefinition, reason);
        TryGetMissionCosts(data, out Dictionary<string, long> costs, out _);
        result.Costs = costs;
        if (operations.Count > 0)
        {
            if (WarehouseManager.Instance == null)
                return Block(result, ActionBlockReason.UnavailableSystem, "仓库系统尚未初始化");
            InventoryBatchResult inventory = WarehouseManager.Instance.PreviewBatch(operations);
            if (!inventory.Success) return Block(result, ActionBlockReason.InsufficientItems, inventory.Reason);
        }
        if (!result.RequiresActor) return result;
        if (actor == null) return Block(result, ActionBlockReason.ActorRequired, "请选择弟子");
        result.Occupation = ActionOccupancyRules.Query(actor, context.FirstExecutionDay);
        if (!CanArrange(actor, context)) return Block(result, ActionBlockReason.ActorUnavailable, "弟子当前无法执行任务");
        if (context.Source == ActionRequestSource.Autonomous &&
            !MonthlyPlanRules.CanStartAutonomousMission(actor, result.Duration, context.DecisionDay, out reason))
            return Block(result, ActionBlockReason.ScheduleConflict, reason);
        return result;
    }

    public static ActionAvailability QueryMap(MapMissionContext mapContext, NPCRuntime actor, ActionDecisionContext context)
    {
        context = context ?? ActionDecisionContext.ForPlayer();
        MissionData data = mapContext == null ? null : MissionManager.Instance?.GetMissionData(
            WorldMapContentRules.MissionIdFor(mapContext.actionType));
        ActionAvailability result = NewResult(data, context);
        result.RequiresActor = true;
        if (context.Source != ActionRequestSource.Player)
            return Block(result, ActionBlockReason.SourceNotAllowed, "地图行动需要玩家安排");
        if (mapContext == null) return Block(result, ActionBlockReason.InvalidTarget, "地图目标无效");
        if (!WorldMapContentRules.CanStartAction(WorldMapSession.Current,
            WorldMapSession.Progress, mapContext, out string reason))
            return Block(result, ActionBlockReason.InvalidTarget, reason);
        if (data == null) return Block(result, ActionBlockReason.MissingDefinition, "地图任务模板不存在");
        if (result.Duration <= 0) return Block(result, ActionBlockReason.InvalidDefinition, "任务工期配置无效");
        if (data.laborCost != 0 || data.requiresFacility || data.isFacilityAction || data.itemCosts?.Count > 0)
            return Block(result, ActionBlockReason.InvalidDefinition, "地图模板不支持额外资源或设施成本");
        if (MissionManager.Instance.GetActiveMissions().Any(item => item?.MapContext != null &&
            (IsWorking(item) || item.State == MissionState.AwaitingReward) &&
            item.MapContext.actionType == mapContext.actionType && item.MapContext.targetCellIndex == mapContext.targetCellIndex &&
            string.Equals(item.MapContext.targetSiteId, mapContext.targetSiteId, StringComparison.Ordinal)))
            return Block(result, ActionBlockReason.DuplicateTarget, "该地图行动已经在进行");
        if (actor == null) return Block(result, ActionBlockReason.ActorRequired, "请选择弟子");
        result.Occupation = ActionOccupancyRules.Query(actor, context.FirstExecutionDay);
        if (!CanArrange(actor, context)) return Block(result, ActionBlockReason.ActorUnavailable, "弟子当前无法执行地图任务");
        return result;
    }

    public static ActionAvailability QueryAction(NPCRuntime actor, IdentityDefinition identity,
        ActionDefinition action, ActionEvaluationContext evaluation)
    {
        int day = evaluation?.CurrentDay >= 0 ? evaluation.CurrentDay : TimeManager.Instance?.CurrentDay ?? 0;
        ActionDecisionContext context = evaluation?.ExecutionKind == ActionExecutionKind.SectDuty
            ? ActionDecisionContext.ForDailyExecution(day) : ActionDecisionContext.ForAutonomous(day);
        ActionAvailability result = NewResult(null, context);
        if (action == null) return Block(result, ActionBlockReason.MissingDefinition, "行动配置为空");
        if (actor == null || !CanArrange(actor, context))
            return Block(result, ActionBlockReason.ActorUnavailable, "弟子当前无法自主行动");
        if (identity == null || action.identityIds == null || !action.identityIds.Contains(identity.id))
            return Block(result, ActionBlockReason.IdentityMismatch, "身份不符");
        if (evaluation == null || action.executionKind != evaluation.ExecutionKind)
            return Block(result, ActionBlockReason.SourceNotAllowed, "执行方式不符");
        if (action.executionKind == ActionExecutionKind.SectDuty)
            return string.IsNullOrWhiteSpace(action.sectDutyEffectId)
                ? Block(result, ActionBlockReason.MissingDefinition, "宗务效果不存在") : result;
        if (DiscipleMentalStateRules.IsAutonomyCoolingDown(actor, day))
            return Block(result, ActionBlockReason.Cooldown, "自主研读后冷却中");
        if (action.minIntervalDays > 0)
        {
            int lastEnd = DiscipleMissionBridge.GetMostRecentMissionEndDay(actor, action.missionId);
            if (lastEnd >= 0 && day <= lastEnd + action.minIntervalDays)
                return Block(result, ActionBlockReason.Cooldown, "冷却中");
        }
        if (MissionManager.Instance == null) return Block(result, ActionBlockReason.UnavailableSystem, "任务系统未初始化");
        return QueryMission(MissionManager.Instance.GetMissionData(action.missionId), actor, context);
    }

    public static bool CanArrange(NPCRuntime actor, ActionDecisionContext context)
    {
        if (actor?.Character == null || string.IsNullOrWhiteSpace(actor.CharacterId)) return false;
        var occupation = ActionOccupancyRules.Query(actor, context.FirstExecutionDay);
        return occupation.CanDispatch || context.Source == ActionRequestSource.Player &&
            occupation.CanCancelAutonomous && actor.Health == HealthState.Healthy;
    }

    // 来源只解释配置里的消耗方向；库存、有效物品、范围和容量由仓库批次判断。
    public static bool TryBuildMissionCostOperations(MissionData data, out List<InventoryOperation> operations, out string reason)
    {
        operations = new List<InventoryOperation>();
        foreach (ItemReward cost in data?.itemCosts ?? new List<ItemReward>())
        {
            if (cost == null || string.IsNullOrWhiteSpace(cost.itemId) || cost.count <= 0)
            { reason = "任务物品成本无效"; return false; }
            operations.Add(new InventoryOperation(cost.itemId, -cost.count));
        }
        reason = null;
        return true;
    }

    // 仅供展示所需数量；不读取库存，也不决定操作能否提交。
    public static bool TryGetMissionCosts(MissionData data, out Dictionary<string, long> costs, out string reason)
    {
        costs = new Dictionary<string, long>();
        if (!TryBuildMissionCostOperations(data, out List<InventoryOperation> operations, out reason)) return false;
        foreach (InventoryOperation operation in operations)
        {
            costs.TryGetValue(operation.ItemId, out long total);
            costs[operation.ItemId] = total - operation.CountChange;
        }
        return true;
    }
    private static ActionAvailability NewResult(MissionData data, ActionDecisionContext context) => new ActionAvailability
    {
        Duration = GetActualDuration(data), FirstExecutionDay = context.FirstExecutionDay,
        RequiresActor = data == null || !MissionManager.IsLaborOnlyFoundingAction(data.foundingAction)
    };

    private static ActionAvailability Block(ActionAvailability result, ActionBlockReason code, string reason, bool visible = true)
    { result.ReasonCode = code; result.Reason = reason; result.Visible = visible; return result; }

    private static string InheritancePreparationLockReason(MissionData data)
    {
        if (data.inheritancePreparationReward <= 0) return null;
        FoundingState state = PlayerManager.Instance?.playerData?.founding;
        if (!GameFlowPermission.HasReachedCave(state)) return "入门洞府建立后才能整理传承";
        return state.inheritancePreparationProgress >= FoundingRules.MaxUnderstanding
            ? $"传承整理已达到{FoundingRules.MaxUnderstanding}%" : null;
    }

    private static bool CheckFounding(MissionData data, NPCRuntime actor, ActionAvailability result)
    {
        if (data.foundingAction == FoundingActionKind.None) return true;
        FoundingState state = PlayerManager.Instance?.playerData?.founding;
        if (!FoundingRules.HasReachedCave(state))
        { Block(result, ActionBlockReason.Hidden, "立宗剧情尚未进入该阶段"); return false; }
        if (actor != null && (data.foundingAction == FoundingActionKind.RepairFacility ||
            data.foundingAction == FoundingActionKind.BuildRouteFacility) && actor.Realm < CultivationRealm.QiRefining)
        { Block(result, ActionBlockReason.ActorUnavailable, "只有修士可以执行该行动"); return false; }
        if (data.foundingAction == FoundingActionKind.RepairFacility)
        {
            if (!Enum.TryParse(data.foundingTargetId, out FacilityType facility))
            { Block(result, ActionBlockReason.InvalidDefinition, "修复目标配置无效"); return false; }
            if (PlayerManager.Instance.HasFacility(facility))
            { Block(result, ActionBlockReason.Hidden, "该遗迹已经修复"); return false; }
        }
        if (data.foundingAction == FoundingActionKind.BuildRouteFacility)
        {
            FoundingTechniqueOption option = FoundingRules.GetTechniqueOption(state.selectedTechniqueId);
            if (option == null || option.buildMissionId != data.id)
            { Block(result, ActionBlockReason.Hidden, "该设施不属于当前传承路线"); return false; }
            if (state.inheritancePreparationProgress < FoundingRules.MaxUnderstanding)
            { Block(result, ActionBlockReason.Hidden, "传承整理尚未达到100%"); return false; }
            if (PlayerManager.Instance.HasFacility(option.unlockFacility))
            { Block(result, ActionBlockReason.Hidden, "路线设施已经建成"); return false; }
        }
        return true;
    }
}
