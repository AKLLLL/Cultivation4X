using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Cultivation4X.WorldMap
{
    public static class SectFunctionalZoneRules
    {
        internal const string NingluZoneId = "herb_ninglu_zone";
        internal const int ClearingLabor = 2;

        public static SectFunctionalZoneState GetZone(WorldMapProgressState progress, int cellIndex) =>
            progress?.functionalZones?.FirstOrDefault(zone => zone != null && zone.cellIndex == cellIndex);

        public static bool CanPlan(WorldMap map, WorldMapProgressState progress, int cellIndex,
            out string reason)
            => CanPlan(map, progress, cellIndex, SectFunctionalZoneCatalog.DefaultDefinitionId, out reason);

        public static bool CanPlan(WorldMap map, WorldMapProgressState progress, int cellIndex,
            string definitionId, out string reason)
        {
            if (!TryGetDefinition(definitionId, out _, out reason)) return false;
            if (definitionId == NingluZoneId)
            { reason = "须由药童留种入圃"; return false; }
            return CanUsePlot(map, progress, cellIndex, out reason) && HasClearingLabor(map, out reason);
        }

        private static bool HasClearingLabor(WorldMap map, out string reason)
        {
            reason = null;
            if (map?.generationSettings?.IsSectOpening != true) return true;
            VillageState village = PlayerManager.Instance?.playerData?.founding?.village;
            if (village != null && village.totalLabor - village.reservedLabor >= ClearingLabor) return true;
            reason = $"开田需要 {ClearingLabor} 名空闲劳力";
            return false;
        }

        internal static bool CanUsePlot(WorldMap map, WorldMapProgressState progress, int cellIndex, out string reason)
        {
            if (!WorldMapProgressRules.IsValidCell(map, cellIndex) || progress == null)
            { reason = "地图格数据无效"; return false; }
            if (GetZone(progress, cellIndex) != null)
            { reason = "该区域已经规划用途"; return false; }
            if (progress.exploredCellIndices?.Contains(cellIndex) != true)
            { reason = "必须先完成该区域探索"; return false; }
            CellInfluenceRuntimeState influence = WorldMapInfluenceRules.GetCellState(map, progress, cellIndex);
            if (influence.controllerSectId != WorldMapProgressRules.PlayerSectOwnerId ||
                influence.level < InfluenceLevel.Influence)
            { reason = "需要宗门达到稳定影响或核心控制"; return false; }
            WorldCell cell = map.cells[cellIndex];
            if (!cell.isBuildable || cell.landform == LandformType.DeepWater ||
                cell.landform == LandformType.ShallowWater)
            { reason = "该地形不适合规划灵植区"; return false; }
            if (HasConflictingContent(map, progress, cellIndex))
            { reason = "该格无法规划功能区"; return false; }
            reason = null;
            return true;
        }

        // 调用方先校验格子有效性；只读传入快照，不将功能区自身视为外部占用。
        internal static bool HasConflictingContent(WorldMap map, WorldMapProgressState progress, int cellIndex)
            => !string.IsNullOrEmpty(map.cells[cellIndex].locationId) ||
                progress.mapSites?.Any(site => site != null && site.cellIndex == cellIndex) == true ||
                progress.resourceNodes?.Any(node => node != null && node.cellIndex == cellIndex) == true;

        public static bool TryPlan(WorldMap map, WorldMapProgressState progress, int cellIndex,
            out SectFunctionalZoneState zone, out string reason)
            => TryPlan(map, progress, cellIndex, SectFunctionalZoneCatalog.DefaultDefinitionId, out zone, out reason);

        public static bool TryPlan(WorldMap map, WorldMapProgressState progress, int cellIndex,
            string definitionId, out SectFunctionalZoneState zone, out string reason)
        {
            zone = null;
            if (!CanPlan(map, progress, cellIndex, definitionId, out reason)) return false;
            SectFunctionalZoneDefinition definition = SectFunctionalZoneCatalog.Get(definitionId);
            return TryAddPlot(map, progress, cellIndex, definition, null, out zone, out reason);
        }

        private static bool TryAddPlot(WorldMap map, WorldMapProgressState progress, int cellIndex,
            SectFunctionalZoneDefinition definition, string apprenticeId, out SectFunctionalZoneState zone, out string reason)
        {
            zone = null;
            bool needsLabor = map.generationSettings?.IsSectOpening == true;
            if (needsLabor && TimeManager.Instance?.IsAdvancingDay == true)
            { reason = "请等待本日结算完成"; return false; }
            if (progress.functionalZones == null)
                progress.functionalZones = new List<SectFunctionalZoneState>();
            zone = new SectFunctionalZoneState
            {
                zoneId = ZoneId(cellIndex),
                definitionId = definition.id,
                cellIndex = cellIndex,
                type = definition.type,
                stage = needsLabor ? FunctionalZoneStage.ClearingWithLabor : FunctionalZoneStage.Planned,
                pendingTransplantDiscipleId = apprenticeId
            };
            progress.functionalZones.Add(zone);
            // TryReserveLabor 只在成功时通知。监听者同时看见工地、种株预留和劳力占用。
            if (needsLabor && !PlayerManager.Instance.TryReserveLabor(ClearingLabor, out reason))
            {
                progress.functionalZones.Remove(zone);
                zone = null;
                return false;
            }
            reason = null;
            return true;
        }

        internal static bool IsPendingTransplant(SectFunctionalZoneState zone) =>
            zone?.definitionId == NingluZoneId &&
            (zone.stage == FunctionalZoneStage.ClearingWithLabor || zone.stage == FunctionalZoneStage.Planned);

        internal static bool IsFounderApprentice(NPCRuntime actor) =>
            actor?.Character?.IsAlive == true && actor.Character.initialFeatureId == FoundingRules.HerbApprenticeFeature &&
            PlayerManager.Instance?.playerData?.founding?.selectedFounderIds?.Contains(actor.CharacterId) == true;

        internal static NPCRuntime FindApprentice() =>
            NPCManager.Instance?.GetAllNPC().FirstOrDefault(IsFounderApprentice);

        internal static bool CanArrangeTransplant(WorldMap map, WorldMapProgressState progress, int cellIndex,
            string actorId, out string reason)
        {
            if (!TryGetDefinition(NingluZoneId, out _, out reason) ||
                !CanUsePlot(map, progress, cellIndex, out reason)) return false;
            if (!IsFounderApprentice(NPCManager.Instance?.GetRuntime(actorId)))
            { reason = "需要药童出身的真传"; return false; }
            if (progress.functionalZones?.Any(zone => IsPendingTransplant(zone) &&
                    zone.pendingTransplantDiscipleId == actorId) == true)
            { reason = "这位药童已有待办移栽"; return false; }
            if (NingluStock.Available < 1)
            {
                reason = WarehouseManager.Instance?.GetItemCount(NingluStock.ItemId) > 0
                    ? "凝露草已安排使用" : "缺少凝露草种株";
                return false;
            }
            return HasClearingLabor(map, out reason);
        }

        internal static bool TryArrangeTransplant(WorldMap map, WorldMapProgressState progress, int cellIndex,
            string actorId, out string reason)
        {
            reason = ItemUseService.CommandBlockReason();
            if (reason != null) return false;
            if (!CanArrangeTransplant(map, progress, cellIndex, actorId, out reason)) return false;
            if (!TryAddPlot(map, progress, cellIndex, SectFunctionalZoneCatalog.Get(NingluZoneId), actorId,
                out _, out reason)) return false;
            WarehouseManager.Instance.PublishInventoryChanged();
            return true;
        }

        internal static void CancelTransplantsFor(WorldMapProgressState progress, string actorId)
        {
            if (string.IsNullOrEmpty(actorId) || progress?.functionalZones == null) return;
            var zone = progress.functionalZones.FirstOrDefault(item => IsPendingTransplant(item) &&
                item.pendingTransplantDiscipleId == actorId);
            if (zone != null) RemovePlot(progress, zone);
        }

        internal static bool CancelLaborClearing(WorldMapProgressState progress, SectFunctionalZoneState zone)
        {
            return zone?.stage == FunctionalZoneStage.ClearingWithLabor && RemovePlot(progress, zone);
        }

        private static bool RemovePlot(WorldMapProgressState progress, SectFunctionalZoneState zone)
        {
            if (progress?.functionalZones?.Remove(zone) != true) return false;
            if (zone.stage == FunctionalZoneStage.ClearingWithLabor)
                PlayerManager.Instance.ReleaseLabor(ClearingLabor);
            if (IsPendingTransplant(zone)) WarehouseManager.Instance?.PublishInventoryChanged();
            return true;
        }

        internal static void FinishLaborClearing(WorldMapProgressState progress)
        {
            if (progress?.functionalZones == null) return;
            int laborToRelease = 0;
            foreach (var zone in progress.functionalZones)
            {
                if (zone?.stage != FunctionalZoneStage.ClearingWithLabor) continue;
                zone.stage = zone.definitionId == NingluZoneId ? FunctionalZoneStage.Planned : FunctionalZoneStage.Developing;
                laborToRelease += ClearingLabor;
                TimeManager.Instance?.RecordDayNotice($"{DisplayName(WorldMapSession.Current, zone)}开田完成，" +
                    (zone.definitionId == NingluZoneId ? "等待药童移栽" : "等待弟子宗务试种"));
            }
            if (laborToRelease == 0) return;
            PlayerManager.Instance.ReleaseLabor(laborToRelease);
            WorldMapSession.NotifyProgressChanged();
        }

        internal static string NextDutyLabel(string actorId, bool afterClearing = false)
        {
            int firstDay = (TimeManager.Instance?.ActiveDay ?? 1) + (afterClearing ? 1 : 0);
            for (int day = firstDay; day < firstDay + MonthlyPlanRules.DaysPerMonth; day++)
                if (MonthlyPlanRules.ActivityFor(actorId, day) == MonthlyActivityType.SectDuty)
                    return $"计划第 {day} 天宗务";
            return "尚未安排宗务";
        }

        internal static bool TryCompleteTransplant(WorldMap map, WorldMapProgressState progress,
            SectFunctionalZoneState zone, NPCRuntime actor, out string reason)
        {
            if (!IsPendingTransplant(zone) || zone.stage != FunctionalZoneStage.Planned ||
                GetZone(progress, zone.cellIndex) != zone ||
                !WorldMapProgressRules.IsValidCell(map, zone.cellIndex) || !IsFounderApprentice(actor) ||
                actor.CharacterId != zone.pendingTransplantDiscipleId)
            { reason = "移栽安排或执行人已失效"; return false; }

            zone.pendingTransplantDiscipleId = null;
            if (!NingluStock.TryConsumeReleasedUnit())
            {
                zone.pendingTransplantDiscipleId = actor.CharacterId;
                reason = "移栽所需的凝露草不足";
                return false;
            }
            zone.stage = FunctionalZoneStage.Operational;
            WarehouseManager.Instance.PublishInventoryChanged();
            reason = null;
            return true;
        }

        public static bool TryCancel(WorldMapProgressState progress, int cellIndex, out string reason)
        {
            SectFunctionalZoneState zone = GetZone(progress, cellIndex);
            if (zone == null) { reason = "该区域没有功能区规划"; return false; }
            if (IsPendingTransplant(zone))
            {
                reason = ItemUseService.CommandBlockReason();
                if (reason != null) return false;
            }
            if (zone.stage == FunctionalZoneStage.ClearingWithLabor && TimeManager.Instance?.IsAdvancingDay == true)
            { reason = "请等待本日结算完成"; return false; }
            RemovePlot(progress, zone);
            reason = null;
            return true;
        }

        public static string ZoneId(int cellIndex) => $"sect_zone_cell_{cellIndex}";

        public static string DisplayName(WorldMap map, SectFunctionalZoneState zone)
        {
            if (zone == null) return "未知功能区";
            string name = TryGetDefinition(zone, out SectFunctionalZoneDefinition definition, out _)
                ? definition.displayName : "无效功能区";
            if (!WorldMapProgressRules.IsValidCell(map, zone.cellIndex)) return name;
            HexCoord coord = map.cells[zone.cellIndex].coord;
            return $"{name}（{coord.col},{coord.row}）";
        }

        public static string StageName(FunctionalZoneStage stage)
        {
            switch (stage)
            {
                case FunctionalZoneStage.ClearingWithLabor: return "劳力开田";
                case FunctionalZoneStage.Planned: return "待开垦";
                case FunctionalZoneStage.Developing: return "试种地";
                case FunctionalZoneStage.Operational: return "药圃";
                default: return stage.ToString();
            }
        }

        internal static string StageName(SectFunctionalZoneState zone) =>
            zone.stage == FunctionalZoneStage.Planned && IsPendingTransplant(zone) ? "待药童移栽" : StageName(zone.stage);

        public static float SuitabilityMultiplier(WorldCell cell)
            => SuitabilityMultiplier(cell, SectFunctionalZoneCatalog.DefaultDefinitionId);

        public static float SuitabilityMultiplier(WorldCell cell, string definitionId)
        {
            if (!TryGetDefinition(definitionId, out SectFunctionalZoneDefinition definition, out _)) return 0f;
            SectZoneSuitabilityDefinition suitability = definition.suitability;
            if (cell == null) return suitability.normalMultiplier;
            if (suitability.harshBiomes.Contains(cell.biome) || cell.moisture < suitability.dryMoistureBelow)
                return suitability.harshMultiplier;
            if (suitability.favorableBiomes.Contains(cell.biome) && cell.moisture >= suitability.favorableMoistureAtLeast)
                return suitability.favorableMultiplier;
            return suitability.normalMultiplier;
        }

        public static string SuitabilityName(WorldCell cell)
            => SuitabilityName(cell, SectFunctionalZoneCatalog.DefaultDefinitionId);

        public static string SuitabilityName(WorldCell cell, string definitionId)
        {
            if (!TryGetDefinition(definitionId, out SectFunctionalZoneDefinition definition, out _)) return "不可用";
            float multiplier = SuitabilityMultiplier(cell, definitionId);
            return multiplier > definition.suitability.normalMultiplier ? "优良" :
                multiplier < definition.suitability.normalMultiplier ? "艰难" : "一般";
        }

        public static float ProgressThreshold(SectFunctionalZoneState zone)
        {
            if (!TryGetDefinition(zone, out SectFunctionalZoneDefinition definition, out _)) return 0f;
            switch (zone.stage)
            {
                case FunctionalZoneStage.ClearingWithLabor: return 1f;
                case FunctionalZoneStage.Planned: return definition.plannedWork;
                case FunctionalZoneStage.Developing: return TrialPlantingWork(WorldMapSession.Current, definition);
                case FunctionalZoneStage.Operational: return definition.harvestWork;
                default: return 0f;
            }
        }

        private static float TrialPlantingWork(WorldMap map, SectFunctionalZoneDefinition definition) =>
            map?.generationSettings?.IsSectOpening == true ? 1f : definition.developingWork;

        internal static float WorkFraction(SectFunctionalZoneState zone)
        {
            float required = ProgressThreshold(zone);
            if (required <= 0f) return 0f;
            float work = zone.stage == FunctionalZoneStage.Operational ? zone.harvestProgress : zone.phaseProgress;
            return Mathf.Clamp01(work / required);
        }

        public static string ProgressText(SectFunctionalZoneState zone)
        {
            if (zone == null) return "无";
            if (!TryGetDefinition(zone, out _, out string reason)) return reason;
            bool clearing = zone.stage == FunctionalZoneStage.ClearingWithLabor;
            if (IsPendingTransplant(zone))
                return $"{NPCManager.Instance?.GetRuntime(zone.pendingTransplantDiscipleId)?.Character.displayName} · " +
                    NextDutyLabel(zone.pendingTransplantDiscipleId, clearing);
            if (clearing) return $"劳力 {ClearingLabor} 人 · 今日完工";
            if (WorldMapSession.Current?.generationSettings?.IsSectOpening == true &&
                zone.stage == FunctionalZoneStage.Developing) return "等待 1 个宗务人日试种";
            if (zone.stage == FunctionalZoneStage.Operational)
                return $"照料 {zone.harvestProgress:0.0}/{ProgressThreshold(zone):0.##}";
            return $"经营 {zone.phaseProgress:0.0}/{ProgressThreshold(zone):0}";
        }

        public static bool TryGetDefinition(SectFunctionalZoneState zone,
            out SectFunctionalZoneDefinition definition, out string reason)
        {
            definition = null;
            if (zone == null) { reason = "功能区不存在"; return false; }
            if (!TryGetDefinition(zone.definitionId, out definition, out reason)) return false;
            if (zone.type != definition.type)
            { reason = "功能区类型与内容定义不符"; return false; }
            return true;
        }

        private static bool TryGetDefinition(string id, out SectFunctionalZoneDefinition definition, out string reason)
        {
            definition = SectFunctionalZoneCatalog.Get(id);
            if (definition == null) { reason = "功能区内容定义缺失或不存在"; return false; }
            if (!definition.IsValid(out reason)) return false;
            if (!ItemDatabase.IsKnownItem(definition.outputItemId))
            { reason = "功能区产物不存在"; return false; }
            return true;
        }

        public static string RequiredEffect(SectFunctionalZoneState zone)
        {
            if (!TryGetDefinition(zone, out SectFunctionalZoneDefinition definition, out _)) return null;
            if (zone.stage == FunctionalZoneStage.ClearingWithLabor) return null;
            if (IsPendingTransplant(zone)) return SectDutyEffectIds.TransplantNinglu;
            switch (zone.stage)
            {
                case FunctionalZoneStage.Planned: return definition.plannedEffectId;
                case FunctionalZoneStage.Developing: return definition.developingEffectId;
                case FunctionalZoneStage.Operational: return zone.harvestProgress >= definition.harvestWork
                    ? definition.harvestEffectId : definition.careEffectId;
                default: return null;
            }
        }

        /// <summary>唯一阶段推进入口；采收结果交给宗务执行方送入既有库存。</summary>
        public static bool TryPerformWork(WorldMap map, WorldMapProgressState progress,
            SectFunctionalZoneState zone, string effectId, out SectFunctionalZoneWorkResult result, out string reason)
        {
            result = new SectFunctionalZoneWorkResult();
            if (zone == null || progress?.functionalZones?.Contains(zone) != true ||
                !WorldMapProgressRules.IsValidCell(map, zone.cellIndex))
            { reason = "目标功能区已经失效"; return false; }
            if (!TryGetDefinition(zone, out SectFunctionalZoneDefinition definition, out reason)) return false;
            if (zone.stage == FunctionalZoneStage.ClearingWithLabor)
            { reason = "村民正在开田"; return false; }
            if (IsPendingTransplant(zone))
            { reason = "留种须由点名药童执行"; return false; }
            string required = RequiredEffect(zone);
            if (required == null || effectId != required)
            { reason = "宗务行为与功能区当前阶段不符"; return false; }
            if (!SectZoneSuitabilityDefinition.IsFinite(zone.phaseProgress) ||
                !SectZoneSuitabilityDefinition.IsFinite(zone.harvestProgress) ||
                zone.phaseProgress < 0f || zone.harvestProgress < 0f)
            { reason = "功能区进度无效"; return false; }
            float contribution = SuitabilityMultiplier(map.cells[zone.cellIndex], definition.id);
            switch (zone.stage)
            {
                case FunctionalZoneStage.Planned:
                    zone.phaseProgress += contribution;
                    if (zone.phaseProgress >= definition.plannedWork)
                    {
                        zone.stage = FunctionalZoneStage.Developing;
                        zone.phaseProgress = 0f;
                        result.notice = $"{DisplayName(map, zone)}已形成试种地";
                    }
                    break;
                case FunctionalZoneStage.Developing:
                    zone.phaseProgress += map.generationSettings?.IsSectOpening == true ? 1f : contribution;
                    if (zone.phaseProgress >= TrialPlantingWork(map, definition))
                    {
                        zone.stage = FunctionalZoneStage.Operational;
                        zone.phaseProgress = 0f;
                        zone.harvestProgress = 0f;
                        result.notice = $"{DisplayName(map, zone)}已演化为药圃";
                    }
                    break;
                case FunctionalZoneStage.Operational:
                    if (effectId == definition.harvestEffectId)
                    {
                        zone.harvestProgress -= definition.harvestWork;
                        result.outputItemId = definition.outputItemId;
                        result.outputCount = definition.outputCount;
                    }
                    else zone.harvestProgress = Mathf.Min(definition.harvestWork, zone.harvestProgress + contribution);
                    break;
            }
            result.worldChanged = true;
            reason = null;
            return true;
        }
    }
}
