using System.Collections.Generic;

namespace Cultivation4X.WorldMap
{
    /// <summary>
    /// 格子交互选项类型。与 Mission/LocationAction 语义分离，
    /// 表示“当前格子本身可以做什么”，执行仍路由到既有 MapAction/Mission。
    /// </summary>
    public enum CellInteractionOptionType
    {
        None = 0,
        Explore = 1,
        PlanHerbZone = 2,
        CancelFunctionalZone = 3,
        ConfirmCancelFunctionalZone = 4,
        ArrangeTransplant = 5,
        OpenMonthlyPlan = 6
    }

    /// <summary>普通格子的交互选项（不依赖 WorldLocation）。</summary>
    public sealed class CellInteractionOption
    {
        public string id;
        public CellInteractionOptionType optionType;
        public string displayName;
        public bool available;
        public string definitionId;
        public string actorId;
    }

    /// <summary>
    /// 格子交互选项生成规则：地点、人物、行动三个数据源分离。
    /// 本类只负责“格子行动”这一来源；地点行动继续由 WorldLocation 提供。
    /// </summary>
    public static class WorldCellInteractionRules
    {
        public const string ExploreCellOptionId = "cell_explore";

        public static List<CellInteractionOption> Generate(WorldMap map,
            WorldMapProgressState progress, int cellIndex, bool confirmZoneCancellation = false)
        {
            List<CellInteractionOption> options = new List<CellInteractionOption>();
            if (map?.cells == null || progress == null ||
                cellIndex < 0 || cellIndex >= map.cells.Length) return options;

            bool explored = progress.exploredCellIndices != null &&
                            progress.exploredCellIndices.Contains(cellIndex);
            options.Add(new CellInteractionOption
            {
                id = ExploreCellOptionId,
                optionType = CellInteractionOptionType.Explore,
                displayName = explored ? "探索（已完成）" : "探索",
                available = !explored && WorldMapContentRules.CanExplore(map, progress, cellIndex, out _)
            });

            SectFunctionalZoneState zone = SectFunctionalZoneRules.GetZone(progress, cellIndex);
            if (zone != null)
            {
                if (SectFunctionalZoneRules.IsPendingTransplant(zone))
                {
                    options.Add(new CellInteractionOption
                    {
                        id = "transplant_monthly_plan",
                        optionType = CellInteractionOptionType.OpenMonthlyPlan,
                        displayName = "打开月计划 · 为药童安排宗务",
                        available = true
                    });
                }
                options.Add(new CellInteractionOption
                {
                    id = "cancel_" + zone.zoneId,
                    optionType = confirmZoneCancellation
                        ? CellInteractionOptionType.ConfirmCancelFunctionalZone
                        : CellInteractionOptionType.CancelFunctionalZone,
                    displayName = confirmZoneCancellation
                        ? "确认撤销（全部进度将永久清空）"
                        : SectFunctionalZoneRules.IsPendingTransplant(zone) ? "取消留种（凝露草留在仓库）" : "撤销功能区规划",
                    available = true
                });
            }
            else if (SectFunctionalZoneRules.CanUsePlot(map, progress, cellIndex, out _))
            {
                bool laborClearing = map.generationSettings?.IsSectOpening == true;
                foreach (SectFunctionalZoneDefinition definition in SectFunctionalZoneCatalog.All)
                {
                    if (definition.id == SectFunctionalZoneRules.NingluZoneId)
                    {
                        var actor = SectFunctionalZoneRules.FindApprentice();
                        string actorId = actor?.CharacterId;
                        bool available = SectFunctionalZoneRules.CanArrangeTransplant(map, progress,
                            cellIndex, actorId, out string reason);
                        string detail = available
                            ? $"{actor.Character.displayName}留种（{SectFunctionalZoneRules.NextDutyLabel(actorId, laborClearing)}）"
                            : reason;
                        options.Add(new CellInteractionOption
                        {
                            id = "transplant_" + (actorId ?? definition.id),
                            optionType = CellInteractionOptionType.ArrangeTransplant,
                            definitionId = definition.id,
                            actorId = actorId,
                            displayName = $"{definition.displayName}\n{detail}",
                            available = available
                        });
                        continue;
                    }
                    bool canPlan = SectFunctionalZoneRules.CanPlan(map, progress, cellIndex, definition.id, out string planReason);
                    if (!canPlan && !laborClearing) continue;
                    options.Add(new CellInteractionOption
                    {
                        id = "plan_" + definition.id,
                        optionType = CellInteractionOptionType.PlanHerbZone,
                        definitionId = definition.id,
                        displayName = !canPlan ? $"{definition.displayName}\n{planReason}" :
                            (laborClearing ? "开垦" : "规划为") + definition.displayName,
                        available = canPlan
                    });
                }
            }
            return options;
        }
    }
}
