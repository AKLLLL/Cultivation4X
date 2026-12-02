using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Cultivation4X.WorldMap
{
    // Per-HUD draft only. Commit commands to the owning gameplay modules.
    internal sealed class MountainCommandMenu
    {
        private WorldMap session;
        private string actorId;
        private readonly List<int> waypoints = new List<int>();
        private MountainReaction reaction;
        private VillageBuildingKind? placing;
        private bool villageOpen;
        private bool confirmingNewGame;
        private string feedback;
        private int replaceSlot = -1;

        internal IReadOnlyList<int> PreviewRoute(WorldMap map, int target)
        {
            var actor = string.IsNullOrEmpty(actorId) ? null : NPCManager.Instance?.GetRuntime(actorId);
            if (session != map || actor == null || !MountainOrders.Walkable(map, target)) return Array.Empty<int>();
            int from = actor.Character.mountainCellIndex;
            var cells = new List<int> { from };
            foreach (int point in waypoints.Concat(new[] { target }))
            {
                var segment = MountainOrders.Path(map, from, point);
                if (segment == null) break;
                cells.AddRange(segment);
                from = point;
            }
            return cells;
        }

        internal void Show(WorldMap map, WorldMapProgressState progress, FoundingState founding, int cell,
            Action<string> text, Action<string, Action> button, bool siegeBarVisible = false)
        {
            if (session != map)
            {
                session = map;
                ResetDraft();
                feedback = null;
            }
            var village = founding.village;
            int center = founding.selectedWorldCellIndex;
            int day = TimeManager.Instance?.CurrentDay ?? 0;
            var people = NPCManager.Instance?.GetLivingNPC().ToList() ?? new List<NPCRuntime>();
            text(MountainThreatRules.Summary(showGoals: !siegeBarVisible));
            if (!string.IsNullOrWhiteSpace(feedback)) text(feedback);
            if (MountainThreatRules.IsTerminal)
            {
                if (!confirmingNewGame) button("另开一局", () => confirmingNewGame = true);
                else
                {
                    text("新一局将替换本局存档。");
                    button("确认开始新局", () =>
                    {
                        if (SaveManager.Instance?.StartNewGame() != true) feedback = "新局创建失败，请检查存档。";
                    });
                    button("保留本局", () => confirmingNewGame = false);
                }
                return;
            }
            var building = village.economy?.buildings.FirstOrDefault(b => b.cellIndex == cell);
            var location = map.GetLocationAt(map.cells[cell]);
            text(cell == center ? village.displayName + " · 村中心灵泉" :
                building != null ? BuildingName(building.kind) + (building.completed ? " · 已建成" : " · 施工中") :
                location?.name ?? $"山野（{map.cells[cell].coord.col}, {map.cells[cell].coord.row}）");
            if (cell != center && building == null)
            {
                var tile = map.cells[cell];
                string survey = progress.exploredCellIndices.Contains(cell) ? "曾到场探查" : "尚未到场探查";
                string access = MountainOrders.Walkable(map, cell)
                    ? (tile.isBuildable ? "可步行，可建设地表" : "可步行，不可建设地表") : "水域，无法步行";
                text($"{WorldMapCellDetailsFormatter.BiomeLabel(tile.biome)} · {access} · {survey}");
            }
            string encounter = MountainThreatRules.DescribeCell(cell);
            if (!string.IsNullOrWhiteSpace(encounter)) text(encounter);
            if (building != null && !building.completed)
                text($"施工 {building.workDays}/{VillageEconomyRules.RequiredBuildingDays(building.kind)} 天");
            if (building?.kind == VillageBuildingKind.FlowerGarden && building.completed)
                text($"本季照料 {building.tendedDays} 天　关键照料 {(building.careMask & 1) + ((building.careMask >> 1) & 1)}/2");

            if (placing.HasValue)
            {
                text("在地图上选择村中心或已建建筑旁的一格。");
                button("在选中格规划" + BuildingName(placing.Value), () =>
                {
                    if (VillageEconomyRules.TryStartBuilding(founding, map, progress, cell, placing.Value, day, out feedback))
                    {
                        feedback = "已规划" + BuildingName(placing.Value);
                        placing = null;
                        SaveManager.Instance?.AutoSave();
                    }
                });
                button("取消规划", ResetDraft);
                return;
            }

            var selected = people.FirstOrDefault(n => n.CharacterId == actorId);
            if (selected != null)
            {
                text($"{selected.Character.displayName} · 已选途经点 {waypoints.Count}");
                if (!string.IsNullOrWhiteSpace(selected.Character.mountainReport)) text(selected.Character.mountainReport);
                button("把选中格加入路线", () =>
                {
                    int start = waypoints.Count > 0 ? waypoints.Last() : selected.Character.mountainCellIndex;
                    if (MountainOrders.Path(map, start, cell) == null) feedback = "此处无法步行到达";
                    else if (start != cell) { waypoints.Add(cell); feedback = "已加入途经点"; }
                });
                button("遇袭：" + ReactionName(reaction) + "（切换）", () => reaction = (MountainReaction)(((int)reaction + 1) % 3));
                Order(button, selected, cell, MountainOrderKind.Move);
                Order(button, selected, cell, MountainOrderKind.Scout);
                if (progress.mapSites.Any(s => s.cellIndex == cell && s.siteType == MapSiteType.BeastLair &&
                    s.revealState == MapContentRevealState.Discovered && MountainThreatRules.HasGarrison(cell)))
                    Order(button, selected, cell, MountainOrderKind.Clear);
                if (people.Any(n => n.Character.mountainCellIndex == cell && MountainThreatRules.IsDown(n.CharacterId)))
                    Order(button, selected, cell, MountainOrderKind.Rescue);
                if (building?.kind == VillageBuildingKind.FlowerGarden)
                {
                    if (!building.completed) Order(button, selected, cell, MountainOrderKind.BuildFlowerGarden);
                    else
                    {
                        Order(button, selected, cell, MountainOrderKind.TendFlowers);
                        Order(button, selected, cell, MountainOrderKind.Station);
                    }
                }
                if (cell == center)
                {
                    if (selected.CharacterId == village.economy.chiefId)
                        Order(button, selected, cell, MountainOrderKind.HostCeremony);
                    if (founding.externalThreat.mountain.centerIntegrity < MountainThreatRules.MaxIntegrity &&
                        founding.externalThreat.mountain.phase != MountainRaidPhase.Attacking)
                        Order(button, selected, cell, MountainOrderKind.RebuildCenter);
                    ShowGu(selected.Character, text, button);
                }
                button("结束点名", ResetDraft);
                return;
            }

            if (location?.availableActions?.Any(a => a.available && a.actionType == LocationActionType.ManageVillage) == true)
                button(villageOpen ? "收起村务" : "安排村务", () => villageOpen = !villageOpen);
            if (villageOpen && cell == center)
            {
                var economy = village.economy;
                int flowers = WarehouseManager.Instance?.GetItemCount(VillageEconomyRules.FlowerId) ?? 0;
                int grain = WarehouseManager.Instance?.GetItemCount(VillageEconomyRules.GrainId) ?? 0;
                text($"普通村民 {village.population}　可用劳力 {VillageEconomyRules.AvailableBuilders(village)}　粮食 {grain}\n待开窍 {economy.eligibleAdults}　开窍花 {flowers}");
                text($"最近大典：参典 {economy.lastTested} 人，开窍 {economy.lastAwakened} 人");
                text("开窍花每年成熟一次。照料期为年内第30–34、60–64天，第90天成熟。");
                foreach (VillageBuildingKind kind in Enum.GetValues(typeof(VillageBuildingKind)))
                    button("规划" + BuildingName(kind), () => placing = kind);
            }
            var roster = cell == center ? people : people.Where(p => p.Character.mountainCellIndex == cell);
            foreach (var person in roster)
            {
                string title = person.CharacterId == village.economy.chiefId ? "村长 " : string.Empty;
                var order = person.CurrentMission?.MountainOrder;
                string activity = MountainThreatRules.IsDown(person.CharacterId) ? "等待救援" :
                    order == null ? "待命" : MountainOrders.Label(order.kind);
                text($"{title}{person.Character.displayName} · {activity}");
                if (!string.IsNullOrEmpty(person.Character.mountainReport)) text(person.Character.mountainReport);
                if (!MountainThreatRules.IsDown(person.CharacterId))
                    button("点名 " + person.Character.displayName, () =>
                    {
                        ResetDraft();
                        actorId = person.CharacterId;
                        feedback = "请点地图上的目的地，可先添加途经点。";
                    });
            }
        }

        private void Order(Action<string, Action> button, NPCRuntime actor, int cell, MountainOrderKind kind)
        {
            button(MountainOrders.Label(kind), () =>
            {
                var path = new List<int>(waypoints);
                if (path.Count == 0 || path.Last() != cell) path.Add(cell);
                if (MountainOrders.TryDispatch(actor, path, kind, reaction, out feedback)) ResetDraft();
            });
        }

        private void ShowGu(CharacterState actor, Action<string> text, Action<string, Action> button)
        {
            text($"天赋 {VillageEconomyRules.TalentTier(actor)} 档　战斗等级 {VillageEconomyRules.BattleLevel(actor)}\n攻击加成 {VillageEconomyRules.AttackBonus(actor)}　防御加成 {VillageEconomyRules.DefenseBonus(actor)}　蛊 {actor.bondedGu.Count}/{VillageEconomyRules.GuLimit(actor)}");
            var traits = actor.traitIds.Where(id => id.StartsWith("village_", StringComparison.Ordinal))
                .Select(id => TraitDatabase.Instance?.Get(id)?.displayName ?? id).ToList();
            text($"战斗特性 {traits.Count}/{VillageEconomyRules.TraitLimit(actor)}　" +
                (traits.Count == 0 ? "尚未获得" : string.Join("、", traits)));
            for (int i = 0; i < actor.bondedGu.Count; i++)
            {
                int slot = i;
                string gu = GuName(actor.bondedGu[i]);
                button(replaceSlot == i ? "确认毁掉" + gu : "毁掉" + gu, () =>
                {
                    if (replaceSlot != slot) { replaceSlot = slot; return; }
                    if (VillageEconomyRules.TryDestroyGu(actor, slot, out feedback)) SaveManager.Instance?.AutoSave();
                    replaceSlot = -1;
                });
            }
            foreach (string gu in new[] { VillageEconomyRules.AttackGuId, VillageEconomyRules.DefenseGuId })
            {
                var warehouse = WarehouseManager.Instance;
                if (warehouse == null || warehouse.GetItemCount(gu) == 0) continue;
                button("绑定" + GuName(gu), () =>
                {
                    if (VillageEconomyRules.TryBindGu(actor, warehouse, gu, -1, out feedback)) SaveManager.Instance?.AutoSave();
                });
            }
        }

        private void ResetDraft()
        {
            actorId = null;
            waypoints.Clear();
            reaction = MountainReaction.Flee;
            placing = null;
            villageOpen = false;
            confirmingNewGame = false;
            replaceSlot = -1;
        }

        private static string BuildingName(VillageBuildingKind kind) =>
            kind == VillageBuildingKind.House ? "住房" : kind == VillageBuildingKind.Farm ? "农田" : "开窍花圃";

        private static string ReactionName(MountainReaction value) =>
            value == MountainReaction.Ignore ? "无视" : value == MountainReaction.Counter ? "反击" : "逃跑";

        private static string GuName(string id) => ItemDatabase.Instance?.GetItem(id)?.itemName ??
            (id == VillageEconomyRules.AttackGuId ? "锋刃蛊" : "护甲蛊");
    }
}
