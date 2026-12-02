using System;
using System.Collections.Generic;
using System.Linq;
using Cultivation4X.WorldMap;
using UnityEngine;

public static class SectDutyEffectIds
{
    public const string OpenHerbLand = "open_herb_land";
    public const string PlantHerbs = "plant_herbs";
    public const string TransplantNinglu = "transplant_ninglu";
    public const string CareHerbs = "care_herbs";
    public const string HarvestHerbs = "harvest_herbs";
    public const string GeneralMaintenance = "general_sect_maintenance";
}

public sealed class SectDutyDecision
{
    internal NPCRuntime TransplantActor;
    public ActionDefinition Action;
    public ActionScoreResult Score;
    public SectFunctionalZoneState Zone;
    public SectDepartmentState Department;
}

public sealed class SectDutyExecutionOutcome
{
    public bool executed;
    public bool worldChanged;
    public string failureReason;
    public string actionId;
    public string actionDisplayName;
    public string targetId;
    public string targetDisplayName;
    public string departmentId;
}

public static class SectDutyResolver
{
    public static SectDutyDecision Resolve(NPCRuntime npc, int day, DiscipleAIConfig config,
        IdentityDefinition identity, PlayerData player, WorldMap map, WorldMapProgressState progress)
    {
        if (npc == null || config == null || identity == null) return null;
        List<GoalInstance> goals = DiscipleAIEvaluator.GenerateGoals(npc, config.Goals, null);
        SectDepartmentState department = SectOrganizationRules.DepartmentFor(player, npc.CharacterId);
        List<SectDutyDecision> candidates = new List<SectDutyDecision>();

        foreach (SectFunctionalZoneState zone in (progress?.functionalZones ??
                     new List<SectFunctionalZoneState>()).Where(item => item != null)
                 .OrderBy(item => item.zoneId, StringComparer.Ordinal))
        {
            string effectId = RequiredEffect(zone);
            if (string.IsNullOrWhiteSpace(effectId)) continue;
            ActionDefinition action = config.Actions.FirstOrDefault(item => item != null &&
                item.executionKind == ActionExecutionKind.SectDuty && item.sectDutyEffectId == effectId);
            if (action == null || !WorldMapProgressRules.IsValidCell(map, zone.cellIndex)) continue;
            if (effectId == SectDutyEffectIds.TransplantNinglu)
            {
                if (zone.pendingTransplantDiscipleId == npc.CharacterId && SectFunctionalZoneRules.IsFounderApprentice(npc))
                    return new SectDutyDecision { Action = action, Zone = zone, Department = department, TransplantActor = npc };
                continue;
            }
            string displayName = SectFunctionalZoneRules.DisplayName(map, zone);
            float suitability = SectFunctionalZoneRules.SuitabilityMultiplier(map.cells[zone.cellIndex], zone.definitionId);
            float bonus = 30f;
            if (department != null && zone.assignedDepartmentId == department.departmentId) bonus += 20f;
            ActionEvaluationContext context = new ActionEvaluationContext
            {
                ExecutionKind = ActionExecutionKind.SectDuty,
                CurrentDay = day,
                TargetId = zone.zoneId,
                TargetDisplayName = displayName,
                ContextBonus = bonus,
                ZoneSuitability = suitability,
                DepartmentId = department?.departmentId
            };
            ActionScoreResult score = DiscipleAIEvaluator.EvaluateActions(
                npc, identity, goals, new[] { action }, context).FirstOrDefault(item => item?.Eligible == true);
            if (score != null)
                candidates.Add(new SectDutyDecision { Action = action, Score = score, Zone = zone, Department = department });
        }

        if (candidates.Count == 0)
        {
            ActionDefinition fallback = config.Actions.FirstOrDefault(item => item != null &&
                item.executionKind == ActionExecutionKind.SectDuty &&
                item.sectDutyEffectId == SectDutyEffectIds.GeneralMaintenance);
            if (fallback == null) return null;
            ActionEvaluationContext context = new ActionEvaluationContext
            {
                ExecutionKind = ActionExecutionKind.SectDuty,
                CurrentDay = day,
                DepartmentId = department?.departmentId
            };
            ActionScoreResult score = DiscipleAIEvaluator.EvaluateActions(
                npc, identity, goals, new[] { fallback }, context).FirstOrDefault(item => item?.Eligible == true);
            return score == null ? null : new SectDutyDecision
                { Action = fallback, Score = score, Department = department };
        }

        return candidates.OrderByDescending(item => item.Score.Score)
            .ThenBy(item => item.Action.id, StringComparer.Ordinal)
            .ThenBy(item => item.Zone?.zoneId, StringComparer.Ordinal)
            .First();
    }

    public static string RequiredEffect(SectFunctionalZoneState zone)
    {
        return SectFunctionalZoneRules.RequiredEffect(zone);
    }
}

public static class SectDutyExecutor
{
    public static SectDutyExecutionOutcome Execute(SectDutyDecision decision, WorldMap map,
        WorldMapProgressState progress)
    {
        SectDutyExecutionOutcome outcome = new SectDutyExecutionOutcome
        {
            actionId = decision?.Action?.id,
            actionDisplayName = decision?.Action?.displayName,
            targetId = decision?.Zone?.zoneId,
            targetDisplayName = SectFunctionalZoneRules.DisplayName(map, decision?.Zone),
            departmentId = decision?.Department?.departmentId
        };
        if (decision?.Action == null)
        { outcome.failureReason = "没有可执行的宗务行为"; return outcome; }
        if (decision.Action.sectDutyEffectId == SectDutyEffectIds.TransplantNinglu)
        {
            outcome.executed = SectFunctionalZoneRules.TryCompleteTransplant(map, progress, decision.Zone,
                decision.TransplantActor, out outcome.failureReason);
            outcome.worldChanged = outcome.executed;
            if (outcome.executed)
                TimeManager.Instance?.RecordDayNotice($"{decision.TransplantActor.Character.displayName}将凝露草移栽成活，可由同门宗务照料");
            return outcome;
        }
        if (decision.Action.sectDutyEffectId == SectDutyEffectIds.GeneralMaintenance)
        {
            outcome.executed = true;
            outcome.targetId = null;
            outcome.targetDisplayName = null;
            return outcome;
        }
        if (!SectFunctionalZoneRules.TryPerformWork(map, progress, decision.Zone, decision.Action.sectDutyEffectId,
                out SectFunctionalZoneWorkResult work, out string reason))
        {
            outcome.failureReason = reason;
            return outcome;
        }
        if (!string.IsNullOrWhiteSpace(work.notice)) TimeManager.Instance?.RecordDayNotice(work.notice);
        if (work.outputCount > 0)
        {
            // 沿用既有采收政策：成熟轮次已经消耗，入库失败则记录当次损失，不建立第二份待领奖状态。
            WarehouseManager warehouse = WarehouseManager.Instance;
            InventoryBatchResult delivery = warehouse?.TryApplyBatch(
                new[] { new InventoryOperation(work.outputItemId, work.outputCount) });
            if (delivery == null || !delivery.Success)
            {
                string itemName = ItemDatabase.FindDefinition(work.outputItemId)?.itemName ?? work.outputItemId;
                TimeManager.Instance?.RecordDayNotice($"{outcome.targetDisplayName}采收的{itemName}因{delivery?.Reason ?? "仓库尚未初始化"}而损失");
            }
        }
        outcome.executed = true;
        outcome.worldChanged = work.worldChanged;
        return outcome;
    }
}
