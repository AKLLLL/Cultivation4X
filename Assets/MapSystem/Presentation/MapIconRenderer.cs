using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Cultivation4X.WorldMap
{
    /// <summary>
    /// 地点图标渲染器：根据进度数据中的地点（村庄/洞府/灵矿等）在 3D 地形上方
    /// 生成悬浮图标与地点名标签。图标逻辑与 TerrainRenderer 分离；
    /// 灵脉表现属于更高地图层级，本层不处理。
    /// </summary>
    public sealed class MapIconRenderer : MonoBehaviour
    {
        private static Mesh quadMesh;
        private readonly List<GameObject> iconObjects = new List<GameObject>();
        private readonly HashSet<GameObject> farViewPersistentIcons = new HashSet<GameObject>();
        private readonly List<Vector3> flatIconPositions = new List<Vector3>();
        private readonly Dictionary<int, WorldLocationMarkerView> locationMarkers =
            new Dictionary<int, WorldLocationMarkerView>();
        [SerializeField] private TerrainRenderer terrainRenderer;
        // 默认 false 保持 TerrainTest 演示模式不变；正式游戏预制体设为 true，
        // 真实图标只画在已知格上；Hidden 不画，Hinted 可越过遮罩显示匿名问号。
        [SerializeField] private bool respectKnowledgeMask;
        [SerializeField] private Shader territoryArtShader;
        private Material artMaterial;
        [SerializeField] private Sprite sectGate;
        [SerializeField] private Sprite villageBuildings;
        [SerializeField] private Sprite pineOutcrop;
        [SerializeField] private Sprite plannedPlot;
        [SerializeField] private Sprite developingPlot;
        [SerializeField] private Sprite operationalPlot;
        private readonly List<Transform> paintedIcons = new List<Transform>();
        private bool hasMap;
        private bool flatMap;
        private readonly Dictionary<string, TextMesh> villageMarkers = new Dictionary<string, TextMesh>();
        private Font villageFont;
        private bool politicalMapEnabled = true;
        private int selectedCellIndex = -1;
        private int lastCurveRevision = -1;

        public int IconCount => iconObjects.Count;
        public bool RespectKnowledgeMask => respectKnowledgeMask;

        /// <summary>政治地图模式开关：关闭时地点图标在所有缩放下保持可见。</summary>
        public void SetPoliticalMapEnabled(bool enabled)
        {
            politicalMapEnabled = enabled;
            if (!enabled) SetFarViewVisible(false);
        }

        public void Render(WorldMap map, WorldMapProgressState progress)
        {
            ClearSiteIcons();
            if (map?.generationSettings?.singleMountain != true) ClearVillageMarkers();
            if (map?.cells == null || progress?.mapSites == null) return;
            if (terrainRenderer == null) terrainRenderer = FindObjectOfType<TerrainRenderer>();
            hasMap = true;
            bool village = map.generationSettings?.singleMountain == true;
            flatMap = map.generationSettings?.UsesFlatTerrain == true;

            HashSet<int> knownCells = respectKnowledgeMask && !village
                ? WorldMapInfluenceRules.CollectKnownCellIndices(map, progress, false)
                : null;
            HashSet<int> visibleLocationCells = CollectVisibleLocationCells(
                map, progress, knownCells, respectKnowledgeMask);
            var playerLand = new HashSet<int>();
            if (progress.cellInfluences != null)
                foreach (var influence in progress.cellInfluences)
                    if (WorldMapInfluenceOverlayRenderer.IsPlayerTerritory(influence))
                        playerLand.Add(influence.cellIndex);
            var occupied = new HashSet<int>(visibleLocationCells);
            foreach (MapSiteData site in progress.mapSites)
            {
                if (site == null || site.cellIndex < 0 || site.cellIndex >= map.cells.Length) continue;
                bool isSectBase = site.siteType == MapSiteType.SectBase;
                bool hinted = !isSectBase &&
                              site.revealState == MapContentRevealState.Hinted;
                if (flatMap && hinted) continue;
                if (knownCells != null && !isSectBase && !hinted && !knownCells.Contains(site.cellIndex)) continue;
                if (!isSectBase && site.revealState == MapContentRevealState.Hidden) continue;
                if (visibleLocationCells.Contains(site.cellIndex)) continue;
                WorldCell cell = map.cells[site.cellIndex];
                if (cell == null) continue;

                occupied.Add(site.cellIndex);
                Vector2 center = HexGeometry.GetCenter(cell);
                float top = MapPresentationLayer.GetIconHeight(map, cell);
                GameObject root = new GameObject(hinted ? "SiteHint_" + site.cellIndex : "SiteIcon_" + site.siteType);
                root.transform.SetParent(transform, false);
                Vector3 flatPosition = transform.TransformPoint(new Vector3(center.x, top, center.y));
                root.transform.position = terrainRenderer != null
                    ? terrainRenderer.CurveWorldPosition(flatPosition)
                    : flatPosition;
                iconObjects.Add(root);
                if (hinted) farViewPersistentIcons.Add(root);
                flatIconPositions.Add(flatPosition);

                GameObject quad = new GameObject("Icon", typeof(MeshFilter), typeof(MeshRenderer));
                quad.transform.SetParent(root.transform, false);
                quad.transform.localPosition = new Vector3(0f, 1.0f, 0f);
                quad.transform.localScale = Vector3.one * (hinted ? 0.72f : 0.9f);
                quad.GetComponent<MeshFilter>().sharedMesh = SharedQuad();
                quad.GetComponent<MeshRenderer>().sharedMaterial = MaterialFor(site.siteType, hinted);

                TerrainLabel label = root.AddComponent<TerrainLabel>();
                Color labelColor = hinted
                    ? new Color(0.72f, 0.86f, 1f, 0.86f)
                    : TerrainPresentationModels.ColorForSite(site.siteType);
                label.Set(hinted ? "？" : SiteSymbol(site.siteType), labelColor);
                label.SetCharacterSize(hinted ? 0.18f : 0.16f);
                label.SetYAxisBillboard(true);
            }

            if (map.locations != null)
            {
                foreach (WorldLocation location in map.locations.Values)
                {
                    if (location == null || location.position.x < 0 ||
                        location.position.x >= map.width ||
                        location.position.y < 0 || location.position.y >= map.height) continue;
                    int locationCell = map.GetIndex(
                        new HexCoord(location.position.x, location.position.y));
                    if (locationCell < 0 || locationCell >= map.cells.Length) continue;
                    if (!visibleLocationCells.Contains(locationCell)) continue;
                    Sprite art = null;
                    if (playerLand.Contains(locationCell))
                    {
                        if (location.id == WorldLocationRules.PlayerSectId)
                            art = village ? villageBuildings : sectGate;
                        if (location.id == WorldLocationRules.StarterVillageId) art = villageBuildings;
                    }
                    bool clearedNest = village && location.type == LocationType.MonsterNest &&
                        progress.mapSites.Any(site => site.siteId == location.sourceMapSiteId &&
                            site.siteState == MapSiteState.Investigated);
                    AddWorldLocationIcon(map, location, locationCell, art, clearedNest);
                }
            }
            foreach (SectFunctionalZoneState zone in progress.functionalZones ??
                         new List<SectFunctionalZoneState>())
            {
                if (zone == null || zone.cellIndex < 0 || zone.cellIndex >= map.cells.Length) continue;
                if (knownCells != null && !knownCells.Contains(zone.cellIndex)) continue;
                occupied.Add(zone.cellIndex);
                Sprite art = playerLand.Contains(zone.cellIndex) ? PlotSprite(zone.stage) : null;
                AddFunctionalZoneIcon(map, zone, art);
            }
            if (!flatMap && pineOutcrop != null)
                foreach (int index in playerLand)
                {
                    if (index < 0 || index >= map.cells.Length || occupied.Contains(index)) continue;
                    var cell = map.cells[index];
                    if (cell == null || (cell.landform != LandformType.Hill &&
                        cell.landform != LandformType.Mountain) || (index % 3 != 0)) continue;
                    var pine = new GameObject("TerritoryPine");
                    PlaceArt(pine, map, cell, pineOutcrop);
                }
            SetSelectedCell(selectedCellIndex);
        }

        private Sprite PlotSprite(FunctionalZoneStage stage)
        {
            switch (stage)
            {
                case FunctionalZoneStage.ClearingWithLabor:
                case FunctionalZoneStage.Planned: return plannedPlot;
                case FunctionalZoneStage.Developing: return developingPlot;
                case FunctionalZoneStage.Operational: return operationalPlot;
                default: return null;
            }
        }

        private void PlaceArt(GameObject root, WorldMap map, WorldCell cell, Sprite sprite)
        {
            Vector2 center = HexGeometry.GetCenter(cell);
            root.transform.SetParent(transform, false);
            var flat = transform.TransformPoint(new Vector3(center.x,
                MapPresentationLayer.GetHeight(map, cell), center.y));
            root.transform.position = terrainRenderer != null ? terrainRenderer.CurveWorldPosition(flat) : flat;
            var art = root.AddComponent<SpriteRenderer>();
            art.sprite = sprite;
            if (territoryArtShader != null)
            {
                if (artMaterial == null) artMaterial = new Material(territoryArtShader) { renderQueue = 3100 };
                art.sharedMaterial = artMaterial;
            }
            iconObjects.Add(root);
            flatIconPositions.Add(flat);
            paintedIcons.Add(root.transform);
            Camera camera = Camera.main;
            if (camera != null) root.transform.rotation = camera.transform.rotation;
        }

        private void AddFunctionalZoneIcon(WorldMap map, SectFunctionalZoneState zone, Sprite art)
        {
            WorldCell cell = map.cells[zone.cellIndex];
            if (cell == null) return;
            if (art != null)
            {
                var plot = new GameObject("FunctionalZone_" + zone.zoneId);
                PlaceArt(plot, map, cell, art);
                if (zone.stage == FunctionalZoneStage.Operational && developingPlot != null &&
                    territoryArtShader != null && SectFunctionalZoneRules.ProgressThreshold(zone) > 0f)
                {
                    var renderer = plot.GetComponent<SpriteRenderer>();
                    var cycle = new MaterialPropertyBlock();
                    renderer.GetPropertyBlock(cycle);
                    cycle.SetTexture("_SeedlingTex", developingPlot.texture);
                    cycle.SetFloat("_CropMaturity", SectFunctionalZoneRules.WorkFraction(zone));
                    renderer.SetPropertyBlock(cycle);
                }
                farViewPersistentIcons.Add(plot);
                return;
            }
            Vector2 center = HexGeometry.GetCenter(cell);
            float top = MapPresentationLayer.GetIconHeight(map, cell);
            GameObject root = new GameObject("FunctionalZone_" + zone.zoneId, typeof(TerrainLabel));
            root.transform.SetParent(transform, false);
            Vector3 flatPosition = transform.TransformPoint(new Vector3(center.x, top, center.y));
            root.transform.position = terrainRenderer != null
                ? terrainRenderer.CurveWorldPosition(flatPosition)
                : flatPosition;
            iconObjects.Add(root);
            farViewPersistentIcons.Add(root);
            flatIconPositions.Add(flatPosition);
            TerrainLabel label = root.GetComponent<TerrainLabel>();
            string symbol = zone.stage == FunctionalZoneStage.Operational ? "圃" :
                zone.stage == FunctionalZoneStage.Developing ? "芽" : "植";
            Color color = zone.stage == FunctionalZoneStage.Operational
                ? new Color(0.22f, 0.94f, 0.34f, 1f)
                : zone.stage == FunctionalZoneStage.Developing
                    ? new Color(0.34f, 0.84f, 0.38f, 0.88f)
                    : new Color(0.46f, 0.72f, 0.43f, 0.72f);
            label.Set(symbol, color);
            label.SetCharacterSize(0.17f);
            label.SetYAxisBillboard(true);
        }

        private static HashSet<int> CollectVisibleLocationCells(WorldMap map,
            WorldMapProgressState progress, HashSet<int> knownCells, bool respectKnowledgeMask)
        {
            HashSet<int> result = new HashSet<int>();
            if (map?.locations == null || map.cells == null) return result;
            foreach (WorldLocation location in map.locations.Values)
            {
                if (location == null) continue;
                bool revealed = WorldLocationRules.IsLocationRevealed(location, progress);
                if (!revealed) continue;
                int cellIndex = map.GetIndex(new HexCoord(location.position.x, location.position.y));
                if (cellIndex < 0 || cellIndex >= map.cells.Length) continue;
                if (respectKnowledgeMask && knownCells != null && !knownCells.Contains(cellIndex))
                    continue;
                result.Add(cellIndex);
            }
            return result;
        }

        private void AddWorldLocationIcon(WorldMap map, WorldLocation location, int cellIndex, Sprite art, bool clearedNest)
        {
            WorldCell cell = map.cells[map.GetIndex(
                new HexCoord(location.position.x, location.position.y))];
            if (cell == null) return;
            Vector2 center = HexGeometry.GetCenter(cell);
            float top = MapPresentationLayer.GetIconHeight(map, cell);
            if (art != null)
            {
                var landmark = new GameObject("LocationMarker_" + location.type);
                PlaceArt(landmark, map, cell, art);
                locationMarkers[cellIndex] = LocationMarkerRenderer.AddSelectedName(landmark,
                    location.name, Vector3.up * (art.bounds.max.y + 0.2f));
                return;
            }
            GameObject root = LocationMarkerRenderer.CreateRoot(center, top,
                location.type, location.name);
            if (clearedNest)
                root.GetComponent<TerrainLabel>().Set("迹", new Color(0.72f, 0.78f, 0.68f));
            root.transform.SetParent(transform, false);
            Vector3 flatPosition = transform.TransformPoint(new Vector3(center.x, top, center.y));
            root.transform.position = terrainRenderer != null
                ? terrainRenderer.CurveWorldPosition(flatPosition)
                : flatPosition;
            iconObjects.Add(root);
            flatIconPositions.Add(flatPosition);
            WorldLocationMarkerView marker = root.GetComponent<WorldLocationMarkerView>();
            if (marker != null) locationMarkers[cellIndex] = marker;
        }

        public void SetSelectedCell(int cellIndex)
        {
            selectedCellIndex = cellIndex;
            foreach (KeyValuePair<int, WorldLocationMarkerView> pair in locationMarkers)
                if (pair.Value != null) pair.Value.SetSelected(pair.Key == cellIndex);
        }

        internal void RefreshVillageMarkers(WorldMap map, FoundingState founding,
            IEnumerable<CharacterState> actors, IEnumerable<int> raiderCells, System.Func<string, bool> isDown)
        {
            var keep = new HashSet<string>();
            if (map?.cells != null && founding?.sectCreated == true)
            {
                AddVillageMarker(map, keep, "spring", founding.selectedWorldCellIndex, "泉",
                    new Color(0.47f, 1f, 1f), new Vector2(-0.34f, 0.30f));
                var buildings = founding.village?.economy?.buildings;
                if (buildings != null)
                    foreach (var building in buildings)
                    {
                        if (building == null) continue;
                        string symbol = building.kind == VillageBuildingKind.House ? "屋" :
                            building.kind == VillageBuildingKind.Farm ? "田" : "花";
                        AddVillageMarker(map, keep, "building-" + building.cellIndex, building.cellIndex,
                            symbol, building.completed ? new Color(1f, 0.89f, 0.58f) : Color.gray, Vector2.zero);
                    }
                if (actors != null)
                {
                    string chief = founding.village?.economy?.chiefId;
                    foreach (var group in actors.Where(actor => actor != null && actor.IsAlive)
                        .GroupBy(actor => actor.mountainCellIndex))
                    {
                        int slot = 0;
                        int count = group.Count();
                        foreach (var actor in group.OrderBy(actor => actor.characterId, System.StringComparer.Ordinal))
                        {
                            bool fallen = isDown != null && isDown(actor.characterId);
                            string glyph = fallen ? "伤" : actor.characterId == chief ? "长" :
                                string.IsNullOrEmpty(actor.displayName) ? "修" : actor.displayName.Substring(0, 1);
                            Color color = fallen ? new Color(1f, 0.55f, 0.26f) : new Color(0.66f, 1f, 0.93f);
                            float angle = Mathf.PI * (1.5f + 2f * slot++ / count);
                            Vector2 offset = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * 0.55f;
                            AddVillageMarker(map, keep, "actor-" + actor.characterId, group.Key, glyph, color, offset);
                        }
                    }
                }
                if (raiderCells != null)
                    foreach (var group in raiderCells.GroupBy(index => index))
                        AddVillageMarker(map, keep, "raider-" + group.Key, group.Key,
                            group.Count() > 1 ? "兽" + group.Count() : "兽", new Color(1f, 0.41f, 0.30f),
                            new Vector2(0.35f, 0.32f));
            }
            foreach (string id in villageMarkers.Keys.Where(id => !keep.Contains(id)).ToArray())
            {
                DestroyOwned(villageMarkers[id].transform.parent.gameObject);
                villageMarkers.Remove(id);
            }
        }

        private Material villageBadgeMaterial;
        private Material villageGlyphMaterial;
        private void AddVillageMarker(WorldMap map, HashSet<string> keep, string id, int cellIndex,
            string glyph, Color color, Vector2 offset)
        {
            if (!WorldMapProgressRules.IsValidCell(map, cellIndex)) return;
            keep.Add(id);
            if (!villageMarkers.TryGetValue(id, out TextMesh text))
            {
                GameObject badge = new GameObject("VillageMarker-" + id, typeof(MeshFilter), typeof(MeshRenderer));
                badge.transform.SetParent(transform, false);
                badge.GetComponent<MeshFilter>().sharedMesh = SharedQuad();
                if (villageBadgeMaterial == null)
                    villageBadgeMaterial = new Material(Shader.Find("Unlit/Color"))
                    {
                        color = new Color(0.10f, 0.15f, 0.15f), renderQueue = 3110
                    };
                badge.GetComponent<MeshRenderer>().sharedMaterial = villageBadgeMaterial;
                badge.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                badge.transform.localScale = Vector3.one * 0.48f;
                text = new GameObject("Glyph", typeof(TextMesh)).GetComponent<TextMesh>();
                text.transform.SetParent(badge.transform, false);
                text.transform.localPosition = Vector3.back * 0.02f;
                if (villageFont == null) villageFont = Resources.Load<Font>("SourceHanSansHWSC-Bold");
                if (villageFont != null)
                {
                    text.font = villageFont;
                    if (villageGlyphMaterial == null)
                        villageGlyphMaterial = new Material(villageFont.material) { renderQueue = 3120 };
                    text.GetComponent<MeshRenderer>().sharedMaterial = villageGlyphMaterial;
                }
                text.anchor = TextAnchor.MiddleCenter;
                text.alignment = TextAlignment.Center;
                text.fontSize = 48;
                villageMarkers.Add(id, text);
            }
            Vector2 center = HexGeometry.GetCenter(map.cells[cellIndex]) + offset;
            text.transform.parent.localPosition = new Vector3(center.x,
                MapPresentationLayer.GetIconHeight(map, map.cells[cellIndex]) + 0.02f, center.y);
            text.characterSize = glyph.Length > 1 ? 0.12f : 0.17f;
            text.color = color;
            text.text = glyph;
        }

        /// <summary>远景模式：隐藏普通地点图标；匿名线索保留，便于玩家寻找探索目标。</summary>
        public void SetFarViewVisible(bool visible)
        {
            foreach (GameObject iconObject in iconObjects)
            {
                if (iconObject != null)
                    iconObject.SetActive(!visible || farViewPersistentIcons.Contains(iconObject));
            }
        }

        private void Update()
        {
            if (!hasMap) return;
            RefreshCurvePositions();
            Camera camera = Camera.main;
            if (camera != null)
                foreach (var art in paintedIcons) art.rotation = camera.transform.rotation;
            if (flatMap || !politicalMapEnabled)
            {
                SetFarViewVisible(false);
                return;
            }
            float hexes = TerrainPresentationModels.VisibleHexesAcross(Camera.main);
            SetFarViewVisible(!WorldMap3DPresentationPolicy.ShowSiteIcons(
                WorldMap3DPresentationPolicy.GetZoomTier(hexes)));
        }

        public void Clear()
        {
            ClearSiteIcons();
            ClearVillageMarkers();
        }

        private void ClearVillageMarkers()
        {
            foreach (TextMesh marker in villageMarkers.Values)
                if (marker != null) DestroyOwned(marker.transform.parent.gameObject);
            villageMarkers.Clear();
        }

        private void ClearSiteIcons()
        {
            foreach (GameObject iconObject in iconObjects)
            {
                if (iconObject != null) DestroyOwned(iconObject);
            }
            iconObjects.Clear();
            farViewPersistentIcons.Clear();
            flatIconPositions.Clear();
            locationMarkers.Clear();
            paintedIcons.Clear();
            hasMap = false;
            lastCurveRevision = -1;
        }

        private void RefreshCurvePositions()
        {
            if (terrainRenderer == null || lastCurveRevision == terrainRenderer.CurveRevision) return;
            int count = Mathf.Min(iconObjects.Count, flatIconPositions.Count);
            for (int index = 0; index < count; index++)
            {
                if (iconObjects[index] != null)
                    iconObjects[index].transform.position =
                        terrainRenderer.CurveWorldPosition(flatIconPositions[index]);
            }
            lastCurveRevision = terrainRenderer.CurveRevision;
        }

        private static Mesh SharedQuad()
        {
            if (quadMesh != null) return quadMesh;
            quadMesh = new Mesh { name = "MapIconQuad" };
            quadMesh.vertices = new[]
            {
                new Vector3(-0.5f, -0.5f, 0f),
                new Vector3(0.5f, -0.5f, 0f),
                new Vector3(-0.5f, 0.5f, 0f),
                new Vector3(0.5f, 0.5f, 0f)
            };
            quadMesh.triangles = new[] { 0, 2, 1, 1, 2, 3 };
            quadMesh.uv = new[]
            {
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(0f, 1f),
                new Vector2(1f, 1f)
            };
            quadMesh.RecalculateNormals();
            return quadMesh;
        }

        private static string SiteSymbol(MapSiteType siteType)
        {
            switch (siteType)
            {
                case MapSiteType.SectBase: return "宗";
                case MapSiteType.Village: return "村";
                case MapSiteType.SpiritSpring: return "泉";
                case MapSiteType.SpiritMine: return "矿";
                case MapSiteType.ResourceNode: return "材";
                case MapSiteType.CaveResidence: return "府";
                case MapSiteType.BeastLair: return "危";
                case MapSiteType.Ruin: return "墟";
                default: return "点";
            }
        }

        private static Material MaterialFor(MapSiteType siteType, bool hinted)
        {
            // 地点图标同样属于统一地图表现层：ZTest Always，不被地形裁剪。
            Shader overlayShader = Shader.Find("Unlit/VertexColorOverlay");
            Shader fallback = hinted
                ? Shader.Find("Unlit/VertexColorTransparent") ?? Shader.Find("Unlit/VertexColor") ?? Shader.Find("Sprites/Default")
                : Shader.Find("Unlit/VertexColor") ?? Shader.Find("Sprites/Default");
            Shader shader = overlayShader != null ? overlayShader : fallback;
            Material material = new Material(shader);
            material.renderQueue = 4000;
            material.color = hinted
                ? new Color(0.72f, 0.86f, 1f, 0.65f)
                : TerrainPresentationModels.ColorForSite(siteType);
            return material;
        }

        private void OnDestroy()
        {
            Clear();
            if (artMaterial != null) DestroyOwned(artMaterial);
            if (villageBadgeMaterial != null) DestroyOwned(villageBadgeMaterial);
            if (villageGlyphMaterial != null) DestroyOwned(villageGlyphMaterial);
        }

        private static void DestroyOwned(Object value)
        {
            if (value == null) return;
            if (Application.isPlaying) Destroy(value);
            else DestroyImmediate(value);
        }
    }
}
