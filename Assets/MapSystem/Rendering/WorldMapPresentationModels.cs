using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;

namespace Cultivation4X.WorldMap
{
    public enum WorldMapTerrainIconKind { Water, Plain, Hill, Mountain, Forest, Snow }
    public enum WorldMapMarkerKind
    {
        FactionSeat, Village, Cave, CaveResidence, PointOfInterest, ContentHint,
        SpiritSpring, SpiritMine, BeastLair, Ruin,
        HerbZonePlanned, HerbZoneDeveloping, HerbZoneOperational,
        EnvironmentHint,
        EnvironmentMoisture, EnvironmentMineralVein, EnvironmentBeastTracks,
        EnvironmentRuinedWalls, EnvironmentSettlementSigns, EnvironmentCaveSigns
    }
    public enum WorldMapIconDensityTier { Hidden, Sparse, Medium, Dense, Full }

    public static class WorldMapInfluencePresentation
    {
        public static bool TryGetOverlayStyle(InfluenceLevel level, out Color color, out float width)
        {
            switch (level)
            {
                case InfluenceLevel.Outer:
                    color = new Color(0.45f, 0.70f, 0.88f, 0.34f); width = 0.035f; return true;
                case InfluenceLevel.Influence:
                    color = new Color(0.30f, 0.66f, 1f, 0.62f); width = 0.065f; return true;
                case InfluenceLevel.Core:
                    color = new Color(1f, 0.74f, 0.18f, 0.95f); width = 0.11f; return true;
                default:
                    color = default(Color); width = 0f; return false;
            }
        }
    }

    [Serializable]
    public sealed class WorldMapPresentationMarker
    {
        public string id;
        public string label;
        public WorldMapMarkerKind kind;
        public WorldMapEnvironmentHintKind environmentHintKind;
        public int cellIndex = -1;
        public bool isDemo;
    }

    public struct WorldMapTerrainIconPlacement
    {
        public int cellIndex;
        public WorldMapTerrainIconKind kind;

        public WorldMapTerrainIconPlacement(int cellIndex, WorldMapTerrainIconKind kind)
        {
            this.cellIndex = cellIndex;
            this.kind = kind;
        }
    }

    public static class WorldMapPresentationPolicy
    {
        public static WorldMapIconDensityTier GetDensityTier(float projectedHexDiameter)
        {
            if (projectedHexDiameter < 18f) return WorldMapIconDensityTier.Hidden;
            if (projectedHexDiameter < 28f) return WorldMapIconDensityTier.Sparse;
            if (projectedHexDiameter < 44f) return WorldMapIconDensityTier.Medium;
            if (projectedHexDiameter < 70f) return WorldMapIconDensityTier.Dense;
            return WorldMapIconDensityTier.Full;
        }

        public static bool TerrainIconsVisible(WorldMapViewMode mode, WorldMapIconDensityTier tier)
        {
            if (mode == WorldMapViewMode.AuraConcentration ||
                mode == WorldMapViewMode.DominantElement ||
                mode == WorldMapViewMode.SpiritVeinPaths)
                return false;
            if (mode == WorldMapViewMode.Height ||
                mode == WorldMapViewMode.Temperature ||
                mode == WorldMapViewMode.Moisture)
                return tier >= WorldMapIconDensityTier.Dense;
            return true;
        }

        public static int GetStride(WorldMapIconDensityTier tier)
        {
            switch (tier)
            {
                case WorldMapIconDensityTier.Sparse: return 8;
                case WorldMapIconDensityTier.Medium: return 4;
                case WorldMapIconDensityTier.Dense: return 2;
                case WorldMapIconDensityTier.Full: return 1;
                // 全图缩放时保留一个低密度符号，避免地形完全变成无差异色块。
                default: return 8;
            }
        }

        public static float MarkerAlpha(WorldMapViewMode mode)
        {
            return mode == WorldMapViewMode.AuraConcentration ||
                   mode == WorldMapViewMode.DominantElement ? 0.52f : 1f;
        }

        public static bool MarkerVisible(WorldMapPresentationMarker marker, WorldMapViewMode mode,
            WorldMapIconDensityTier tier, int seed)
        {
            if (marker == null) return false;
            if (mode == WorldMapViewMode.SpiritVeinPaths)
                return marker.kind == WorldMapMarkerKind.Cave;
            if (!string.IsNullOrEmpty(marker.id) && marker.id.StartsWith("map_site_", StringComparison.Ordinal))
                return true;
            if (tier != WorldMapIconDensityTier.Hidden || marker.kind != WorldMapMarkerKind.Village)
                return true;
            return (StableUnsigned(seed, "overview-village-" + marker.id) % 3u) == 0u;
        }

        public static WorldMapTerrainIconKind GetTerrainIconKind(WorldCell cell)
        {
            if (cell.biome == BiomeType.Snowfield) return WorldMapTerrainIconKind.Snow;
            if (cell.biome == BiomeType.TemperateForest || cell.biome == BiomeType.Rainforest)
                return WorldMapTerrainIconKind.Forest;
            switch (cell.landform)
            {
                case LandformType.DeepWater:
                case LandformType.ShallowWater: return WorldMapTerrainIconKind.Water;
                case LandformType.Hill: return WorldMapTerrainIconKind.Hill;
                case LandformType.Mountain: return WorldMapTerrainIconKind.Mountain;
                default: return WorldMapTerrainIconKind.Plain;
            }
        }

        public static List<WorldMapTerrainIconPlacement> BuildTerrainIconPlacements(WorldMap map,
            WorldMapViewMode mode, float projectedHexDiameter, IEnumerable<WorldMapPresentationMarker> markers)
        {
            var result = new List<WorldMapTerrainIconPlacement>();
            if (map?.cells == null) return result;
            WorldMapIconDensityTier tier = GetDensityTier(projectedHexDiameter);
            if (!TerrainIconsVisible(mode, tier)) return result;

            int stride = GetStride(tier);
            var protectedCells = new HashSet<int>();
            foreach (WorldMapPresentationMarker marker in markers ?? Enumerable.Empty<WorldMapPresentationMarker>())
            {
                if (marker == null || marker.cellIndex < 0 || marker.cellIndex >= map.cells.Length) continue;
                int radius = marker.kind == WorldMapMarkerKind.FactionSeat ||
                             marker.kind == WorldMapMarkerKind.Cave ||
                             marker.kind == WorldMapMarkerKind.CaveResidence ? 2 : 1;
                foreach (WorldCell cell in map.cells)
                    if (HexCoord.Distance(map.cells[marker.cellIndex].coord, cell.coord) <= radius)
                        protectedCells.Add(cell.index);
            }

            foreach (IGrouping<string, WorldCell> block in map.cells
                         .Where(cell => !protectedCells.Contains(cell.index))
                         .GroupBy(cell => BlockCoordinate(cell.coord.col, stride) + ":" +
                                          BlockCoordinate(cell.coord.row, stride)))
            {
                WorldCell selected = block
                    .OrderByDescending(cell => TerrainPriority(GetTerrainIconKind(cell)))
                    .ThenBy(cell => StableUnsigned(map.effectiveSeed, $"terrain-icon-{tier}-{cell.index}"))
                    .First();
                result.Add(new WorldMapTerrainIconPlacement(selected.index, GetTerrainIconKind(selected)));
            }
            return result.OrderBy(item => item.cellIndex).ToList();
        }

        private static int TerrainPriority(WorldMapTerrainIconKind kind)
        {
            switch (kind)
            {
                case WorldMapTerrainIconKind.Snow: return 6;
                case WorldMapTerrainIconKind.Mountain: return 5;
                case WorldMapTerrainIconKind.Forest: return 4;
                case WorldMapTerrainIconKind.Hill: return 3;
                case WorldMapTerrainIconKind.Water: return 2;
                default: return 1;
            }
        }

        private static int BlockCoordinate(int coordinate, int stride)
        {
            if (coordinate >= 0) return coordinate / stride;
            return -(((-coordinate) + stride - 1) / stride);
        }

        internal static uint StableUnsigned(int seed, string label) => unchecked((uint)SeedDerivation.Derive(seed, label));
    }

    public static class WorldMapPresentationMarkerFactory
    {
        public static List<WorldMapPresentationMarker> CreatePointOfInterestMarkers(WorldMap map)
        {
            var result = new List<WorldMapPresentationMarker>();
            if (map?.pointsOfInterest == null) return result;
            foreach (WorldPointOfInterest point in map.pointsOfInterest.Where(point => point != null))
            {
                result.Add(new WorldMapPresentationMarker
                {
                    id = point.id,
                    label = PointLabel(point.id),
                    kind = WorldMapMarkerKind.PointOfInterest,
                    cellIndex = point.cellIndex
                });
            }
            return result;
        }

        public static List<WorldMapPresentationMarker> CreateContentMarkers(WorldMap map,
            WorldMapProgressState progress)
        {
            var result = new List<WorldMapPresentationMarker>();
            if (map?.cells == null || progress?.mapSites == null) return result;
            WorldMapContentRules.RefreshHints(map, progress);
            foreach (MapSiteData site in progress.mapSites.Where(site => site != null &&
                         site.siteType != MapSiteType.SectBase &&
                         site.revealState != MapContentRevealState.Hidden))
            {
                result.Add(new WorldMapPresentationMarker
                {
                    id = site.revealState == MapContentRevealState.Hinted
                        ? "content_hint_" + site.cellIndex
                        : site.siteId,
                    label = site.revealState == MapContentRevealState.Hinted ? "未知线索" : site.siteName,
                    kind = site.revealState == MapContentRevealState.Hinted
                        ? WorldMapMarkerKind.ContentHint : ContentMarkerKind(site.siteType),
                    cellIndex = site.cellIndex
                });
            }
            return result;
        }

        public static List<WorldMapPresentationMarker> CreateEnvironmentHintMarkers(WorldMap map,
            WorldMapProgressState progress)
        {
            return WorldMapContentEnvironmentRules.BuildHints(map, progress)
                .Select(hint => new WorldMapPresentationMarker
                {
                    id = hint.id,
                    label = hint.label,
                    kind = EnvironmentMarkerKind(hint.kind),
                    environmentHintKind = hint.kind,
                    cellIndex = hint.cellIndex
                }).ToList();
        }

        /// <summary>
        /// 3D HUD 使用的完整标记集合：内容地点 + 环境暗示 + 兴趣点 + 宗门/洞府标记。
        /// 只做表现数据组装，不修改进度；认知过滤由调用方按已知格集合执行。
        /// </summary>
        public static List<WorldMapPresentationMarker> CreateMapPresentationMarkers(
            WorldMap map, WorldMapProgressState progress, PlayerData sect)
        {
            var result = new List<WorldMapPresentationMarker>();
            List<WorldMapPresentationMarker> contentMarkers =
                CreateContentMarkers(map, progress);
            result.AddRange(contentMarkers);
            result.AddRange(CreateEnvironmentHintMarkers(map, progress));
            HashSet<int> contentCells = new HashSet<int>(
                contentMarkers.Select(item => item.cellIndex));
            result.AddRange(CreatePointOfInterestMarkers(map)
                .Where(item => !contentCells.Contains(item.cellIndex)));
            if (progress?.functionalZones != null)
            {
                foreach (SectFunctionalZoneState zone in progress.functionalZones
                             .Where(item => item != null))
                {
                    result.Add(new WorldMapPresentationMarker
                    {
                        id = zone.zoneId,
                        label = (SectFunctionalZoneCatalog.Get(zone.definitionId)?.displayName ?? "未知功能区") +
                            "·" + SectFunctionalZoneRules.StageName(zone),
                        kind = zone.stage == FunctionalZoneStage.Operational
                            ? WorldMapMarkerKind.HerbZoneOperational
                            : zone.stage == FunctionalZoneStage.Developing
                                ? WorldMapMarkerKind.HerbZoneDeveloping
                                : WorldMapMarkerKind.HerbZonePlanned,
                        cellIndex = zone.cellIndex
                    });
                }
            }

            int caveIndex = sect?.founding?.selectedWorldCellIndex ?? -1;
            if (map?.cells != null && caveIndex >= 0 && caveIndex < map.cells.Length)
            {
                MapSiteData sectBase = WorldMapProgressRules.GetSectBase(progress);
                result.Add(new WorldMapPresentationMarker
                {
                    id = sectBase?.siteId ?? "player_cave",
                    label = sectBase?.siteName ?? "待建洞府",
                    kind = sectBase == null ? WorldMapMarkerKind.Cave : WorldMapMarkerKind.FactionSeat,
                    cellIndex = caveIndex
                });
            }
            return result;
        }

        private static WorldMapMarkerKind ContentMarkerKind(MapSiteType type)
        {
            switch (type)
            {
                case MapSiteType.Village: return WorldMapMarkerKind.Village;
                case MapSiteType.SpiritSpring: return WorldMapMarkerKind.SpiritSpring;
                case MapSiteType.SpiritMine: return WorldMapMarkerKind.SpiritMine;
                case MapSiteType.ResourceNode: return WorldMapMarkerKind.PointOfInterest;
                case MapSiteType.CaveResidence: return WorldMapMarkerKind.CaveResidence;
                case MapSiteType.BeastLair: return WorldMapMarkerKind.BeastLair;
                case MapSiteType.Ruin: return WorldMapMarkerKind.Ruin;
                default: return WorldMapMarkerKind.PointOfInterest;
            }
        }

        private static WorldMapMarkerKind EnvironmentMarkerKind(WorldMapEnvironmentHintKind kind)
        {
            switch (kind)
            {
                case WorldMapEnvironmentHintKind.Moisture: return WorldMapMarkerKind.EnvironmentMoisture;
                case WorldMapEnvironmentHintKind.MineralVein: return WorldMapMarkerKind.EnvironmentMineralVein;
                case WorldMapEnvironmentHintKind.BeastTracks: return WorldMapMarkerKind.EnvironmentBeastTracks;
                case WorldMapEnvironmentHintKind.RuinedWalls: return WorldMapMarkerKind.EnvironmentRuinedWalls;
                case WorldMapEnvironmentHintKind.SettlementSigns: return WorldMapMarkerKind.EnvironmentSettlementSigns;
                case WorldMapEnvironmentHintKind.CaveSigns: return WorldMapMarkerKind.EnvironmentCaveSigns;
                default: return WorldMapMarkerKind.EnvironmentHint;
            }
        }

        private static string PointLabel(string id)
        {
            switch (id)
            {
                case "qingyun_outskirts": return "青云外围";
                case "mistwood": return "迷雾林";
                case "chixia_ridge": return "赤霞岭";
                default: return string.IsNullOrEmpty(id) ? "地点" : id;
            }
        }
    }

    public static class WorldMapCellDetailsFormatter
    {
        public static string Format(WorldMap map, int cellIndex, WorldMapViewMode mode, bool siteSelectionMode,
            IEnumerable<WorldMapPresentationMarker> markers, WorldMapProgressState progress, PlayerData sect)
        {
            if (siteSelectionMode)
            {
                if (map?.cells == null || cellIndex < 0 || cellIndex >= map.cells.Length)
                    return "点击地图格查看详情。";
                WorldCell siteCell = map.cells[cellIndex];
                CellInfluenceRuntimeState siteInfluence =
                    WorldMapInfluenceRules.GetCellState(map, progress, cellIndex);
                if (siteInfluence.knowledge == KnowledgeState.Unknown)
                    return $"坐标 {siteCell.coord.col},{siteCell.coord.row}\n认知：未知\n" +
                           RegionSummary(map, siteCell, false);
                return Format(map, cellIndex, mode, true, markers);
            }
            if (sect?.founding == null ||
                !FoundingRules.HasReachedCave(sect.founding))
                return Format(map, cellIndex, mode, siteSelectionMode, markers);
            if (map?.cells == null || cellIndex < 0 || cellIndex >= map.cells.Length)
                return "点击地图格查看详情。";

            CellInfluenceRuntimeState influence = WorldMapInfluenceRules.GetCellState(map, progress, cellIndex);
            WorldCell cell = map.cells[cellIndex];
            string regionSummary = RegionSummary(map, cell, influence.knowledge == KnowledgeState.Known);
            if (influence.knowledge == KnowledgeState.Unknown)
                return $"坐标 {cell.coord.col},{cell.coord.row}\n认知：未知\n{regionSummary}";

            string terrain = $"{CellLandformLabel(cell)}/{BiomeLabel(cell.biome)}";
            string markerText = string.Join("、", (markers ?? Enumerable.Empty<WorldMapPresentationMarker>())
                .Where(marker => marker != null && marker.cellIndex == cellIndex).Select(marker => marker.label));
            if (string.IsNullOrEmpty(markerText)) markerText = "无";
            string veinSummary = map.spiritVeins?.Any(vein =>
                vein?.pathCellIndices?.Contains(cellIndex) == true) == true ? "有" : "无";
            string danger = DangerLabel(WorldMapProgressRules.GetDanger(cell));
            string contentSummary = ContentSummary(progress, cellIndex);
            string environmentSummary = string.Join("、", WorldMapContentEnvironmentRules.BuildHints(map, progress)
                .Where(item => item.cellIndex == cellIndex).Select(item => item.label).Distinct());
            if (!string.IsNullOrEmpty(environmentSummary))
                contentSummary += $"\n环境暗示：{environmentSummary}（可作为探索价值参考）";

            string influenceSummary = $"认知：已知｜影响值：{influence.value}｜等级：{InfluenceLabel(influence.level)}｜" +
                                      $"控制宗门：{influence.controllerSectId ?? "无"}｜来源：" +
                                      (influence.sourceIds.Count == 0 ? "无" : string.Join("、", influence.sourceIds));
            if (influence.level != InfluenceLevel.Core)
                return $"坐标 {cell.coord.col},{cell.coord.row}｜{terrain}\n{regionSummary}\n" +
                       $"灵气：{AuraBand(cell.totalAura)}｜灵脉：{veinSummary}\n" +
                       $"危险：{danger}｜地点：{markerText}\n{influenceSummary}{contentSummary}";

            string veins = string.Join("、", (map.spiritVeins ?? new List<SpiritVein>())
                .Where(vein => vein?.pathCellIndices?.Contains(cellIndex) == true)
                .Select(vein => $"{vein.id}({vein.primaryElement}/{vein.size})"));
            if (string.IsNullOrEmpty(veins)) veins = "无";
            return $"坐标 {cell.coord.col},{cell.coord.row}｜{terrain}\n{regionSummary}\n{influenceSummary}\n" +
                   $"高度 {cell.height:0.000}｜温度 {cell.temperature:0.000}｜湿度 {cell.moisture:0.000}\n" +
                   $"基础灵气 {cell.baseAura:0.000}｜总灵气 {cell.totalAura:0.000}\n" +
                   $"金 {cell.elementalAura.metal:0.000} 木 {cell.elementalAura.wood:0.000} 水 {cell.elementalAura.water:0.000} 火 {cell.elementalAura.fire:0.000} 土 {cell.elementalAura.earth:0.000}\n" +
                   $"危险：{danger}｜地点：{markerText}｜灵脉：{veins}{contentSummary}";
        }

        private static string RegionSummary(WorldMap map, WorldCell cell, bool includePosition)
        {
            MapRegionData region = map?.regions?.FirstOrDefault(item => item != null &&
                string.Equals(item.regionId, cell?.regionId, StringComparison.Ordinal));
            string regionName = string.IsNullOrWhiteSpace(region?.regionName) ? "未划分区域" : region.regionName;
            string regionType = region == null ? "未知" : WorldMapRegionRules.RegionTypeLabel(region.regionType);
            if (!includePosition || cell == null)
                return $"区域：{regionName}｜类型：{regionType}";
            return $"区域：{regionName}｜类型：{regionType}｜位置：" +
                   WorldMapRegionRules.PositionLabel(cell.internalPositionTag);
        }

        private static string ContentSummary(WorldMapProgressState progress, int cellIndex)
        {
            MapSiteData site = progress?.mapSites?.FirstOrDefault(item => item != null &&
                item.cellIndex == cellIndex && item.siteType != MapSiteType.SectBase &&
                item.revealState != MapContentRevealState.Hidden);
            if (site == null)
                return progress?.exploredCellIndices?.Contains(cellIndex) == true
                    ? "\n地图内容：该格已探索" : "\n地图行动：可派遣探索";
            if (site.revealState == MapContentRevealState.Hinted)
                return "\n地图内容：发现可疑线索，可派遣探索确认";
            string actions = site.availableActionIds == null || site.availableActionIds.Count == 0
                ? "无" : string.Join("、", site.availableActionIds.Select(action =>
                    action == WorldMapContentRules.InvestigateActionId ? "调查" :
                    action == WorldMapContentRules.DevelopActionId ? "开发灵泉" :
                    action == WorldMapContentRules.EstablishVillageRelationActionId ? "建立村庄关系" :
                    action == WorldMapContentRules.DevelopSpiritMineActionId ? "开发灵矿" :
                    action == WorldMapContentRules.DevelopResourceNodeActionId ? "开发资源节点" :
                    action == WorldMapContentRules.BuildCaveResidenceOutpostActionId ? "建立洞府据点规则" :
                    action == WorldMapContentRules.ClearBeastLairActionId ? "清理兽巢" :
                    action == WorldMapContentRules.InvestigateRuinActionId ? "调查遗迹" : action));
            string state = site.siteState == MapSiteState.Investigated ?
                (site.siteType == MapSiteType.BeastLair ? "已清理" : "已调查") :
                site.siteState == MapSiteState.Developed ? "已完成" : "未处理";
            string consequence = WorldMapContentEffects.EffectSummary(site.siteType);
            return $"\n地图内容：{site.siteName}｜状态：{state}｜可用行动：{actions}" +
                   (string.IsNullOrEmpty(consequence) ? string.Empty : $"\n后果：{consequence}");
        }

        private static string InfluenceLabel(InfluenceLevel level)
        {
            switch (level)
            {
                case InfluenceLevel.Outer: return "外缘";
                case InfluenceLevel.Influence: return "影响";
                case InfluenceLevel.Core: return "核心";
                default: return "无";
            }
        }

        public static string Format(WorldMap map, int cellIndex, WorldMapViewMode mode, bool siteSelectionMode,
            IEnumerable<WorldMapPresentationMarker> markers)
        {
            if (map?.cells == null || cellIndex < 0 || cellIndex >= map.cells.Length)
                return "点击地图格查看详情。";
            WorldCell cell = map.cells[cellIndex];
            string terrain = $"{CellLandformLabel(cell)}/{BiomeLabel(cell.biome)}";
            if (siteSelectionMode)
            {
                return $"格 {cell.coord.col},{cell.coord.row}｜{terrain}\n灵气：{AuraBand(cell.totalAura)}｜可建设：{(cell.isBuildable ? "是" : "否")}";
            }

            int incoming = map.rivers?.Count(segment => segment.toCellIndex == cellIndex) ?? 0;
            RiverSegment outgoing = map.rivers?.FirstOrDefault(segment => segment.fromCellIndex == cellIndex);
            string river = incoming == 0 && outgoing == null ? "无" :
                $"入流{incoming}，出流{(outgoing == null ? "无" : outgoing.flow.ToString("0.0"))}";
            string markerText = string.Join("、", (markers ?? Enumerable.Empty<WorldMapPresentationMarker>())
                .Where(marker => marker != null && marker.cellIndex == cellIndex).Select(marker => marker.label));
            if (string.IsNullOrEmpty(markerText)) markerText = "无";

            var text = new StringBuilder();
            text.AppendLine($"索引 {cell.index}｜坐标 {cell.coord.col},{cell.coord.row}｜{terrain}｜可建设：{(cell.isBuildable ? "是" : "否")}");
            text.AppendLine($"高度 {cell.height:0.000}｜温度 {cell.temperature:0.000}｜湿度 {cell.moisture:0.000}");
            text.AppendLine($"基础灵气 {cell.baseAura:0.000}｜总灵气 {cell.totalAura:0.000}");
            text.AppendLine($"金 {cell.elementalAura.metal:0.000} 木 {cell.elementalAura.wood:0.000} 水 {cell.elementalAura.water:0.000} 火 {cell.elementalAura.fire:0.000} 土 {cell.elementalAura.earth:0.000}");
            text.AppendLine($"河流：{river}｜标记：{markerText}");
            if (mode == WorldMapViewMode.SpiritVeinPaths)
            {
                string veins = string.Join("、", (map.spiritVeins ?? new List<SpiritVein>())
                    .Where(vein => vein.pathCellIndices.Contains(cellIndex))
                    .Select(vein => $"{vein.id}({vein.primaryElement}/{vein.size})"));
                text.Append("灵脉：" + (string.IsNullOrEmpty(veins) ? "无" : veins));
            }
            return text.ToString().TrimEnd();
        }

        public static string LandformLabel(LandformType landform)
        {
            switch (landform)
            {
                case LandformType.DeepWater: return "深水";
                case LandformType.ShallowWater: return "浅水";
                case LandformType.Coast: return "海岸";
                case LandformType.Plain: return "平原";
                case LandformType.Hill: return "丘陵";
                case LandformType.Mountain: return "山地";
                default: return landform.ToString();
            }
        }

        private static string CellLandformLabel(WorldCell cell) =>
            cell != null && cell.landform == LandformType.Mountain && cell.isBuildable
                ? "山地台地"
                : LandformLabel(cell?.landform ?? LandformType.Plain);

        public static string BiomeLabel(BiomeType biome)
        {
            switch (biome)
            {
                case BiomeType.Ocean: return "海洋";
                case BiomeType.Coast: return "海岸";
                case BiomeType.Grassland: return "草原";
                case BiomeType.TemperateForest: return "温带森林";
                case BiomeType.Rainforest: return "雨林";
                case BiomeType.Wetland: return "湿地";
                case BiomeType.Desert: return "荒漠";
                case BiomeType.Tundra: return "冻原";
                case BiomeType.Snowfield: return "雪原";
                case BiomeType.Alpine: return "高山";
                default: return biome.ToString();
            }
        }

        public static string AuraBand(float aura) =>
            aura < 0.25f ? "低" : aura < 0.5f ? "普通" : aura < 0.75f ? "浓郁" : "极高";

        public static string DominantElementLabel(WorldCell cell)
        {
            if (cell == null) return "无";
            string label = "金";
            float maximum = cell.elementalAura.metal;
            if (cell.elementalAura.wood > maximum) { label = "木"; maximum = cell.elementalAura.wood; }
            if (cell.elementalAura.water > maximum) { label = "水"; maximum = cell.elementalAura.water; }
            if (cell.elementalAura.fire > maximum) { label = "火"; maximum = cell.elementalAura.fire; }
            if (cell.elementalAura.earth > maximum) label = "土";
            return label;
        }

        public static string DangerLabel(WorldDangerLevel level)
        {
            switch (level)
            {
                case WorldDangerLevel.High: return "高";
                case WorldDangerLevel.Medium: return "中";
                default: return "低";
            }
        }
    }
}
