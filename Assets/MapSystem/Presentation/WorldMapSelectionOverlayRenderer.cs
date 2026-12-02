using System.Collections.Generic;
using UnityEngine;

namespace Cultivation4X.WorldMap
{
    /// <summary>
    /// 3D 选址/选中覆盖层：
    /// - WorldSelection 阶段高亮所有“山地台地”可建格（LandformType.Mountain && isBuildable）；
    /// - 任意阶段给当前选中格画白色六边环。
    /// 几何完全来自 HexGeometryService；高度按每个角点采样连续地表，
    /// 避免环的某条边低于山体网格而被裁剪。
    /// </summary>
    public sealed class WorldMapSelectionOverlayRenderer : MonoBehaviour
    {
        [SerializeField] private Color plateauFillColor = new Color(1f, 0.82f, 0.36f, 0.30f);
        [SerializeField] private Color plateauOutlineColor = new Color(1f, 0.88f, 0.50f, 0.95f);
        [SerializeField] private Color selectedRingColor = Color.white;
        [SerializeField] private float plateauOutlineWidth = 0.08f;
        [SerializeField] private float selectedRingWidth = 0.13f;
        [SerializeField] private float hexRadiusScale = 0.92f;

        private GameObject plateauObject;
        private Mesh plateauMesh;
        private GameObject ringObject;
        private Mesh ringMesh;
        private Material plateauMaterial;
        private Material ringMaterial;
        private Material routeMaterial;
        private GameObject routeObject;
        private Mesh routeMesh;
        private WorldMap routeMap;
        private readonly List<int> routeCells = new List<int>();
        private WorldMap lastMap;
        private WorldMap ringMap;
        private bool lastSiteSelectionMode;
        private int lastSelectedCellIndex = -1;
        private TerrainRenderer.MapDetailLevel builtPlateauDetailLevel;
        private bool builtPlateauContinuousSurface;
        private bool plateauVisible = true;
        private bool ringVisible = true;

        public int PlateauCount { get; private set; }
        public int SelectedCellIndex => lastSelectedCellIndex;

        public void Render(WorldMap map, int selectedCellIndex, bool siteSelectionMode)
        {
            Render(map, selectedCellIndex, siteSelectionMode, null);
        }

        internal void Render(WorldMap map, int selectedCellIndex, bool siteSelectionMode,
            WorldMapProgressState progress)
        {
            if (map == null || map.cells == null || map.cells.Length == 0)
            {
                Clear();
                return;
            }

            TerrainRenderer.MapDetailLevel detailLevel = TerrainRenderer.ActiveDetailLevel;
            bool continuousSurface = TerrainRenderer.ActiveContinuousSurface;
            bool plateauDirty = plateauObject == null || lastMap != map ||
                                lastSiteSelectionMode != siteSelectionMode ||
                                builtPlateauDetailLevel != detailLevel ||
                                builtPlateauContinuousSurface != continuousSurface;
            if (plateauDirty)
            {
                RebuildPlateauOverlay(map, siteSelectionMode, progress);
                builtPlateauDetailLevel = detailLevel;
                builtPlateauContinuousSurface = continuousSurface;
            }
            lastMap = map;
            lastSiteSelectionMode = siteSelectionMode;

            if (ringObject == null || ringMap != map || plateauDirty ||
                lastSelectedCellIndex != selectedCellIndex)
                RebuildRing(map, selectedCellIndex);
            ringMap = map;
            lastSelectedCellIndex = selectedCellIndex;
            ApplyVisibility();
        }

        private void RebuildPlateauOverlay(WorldMap map, bool siteSelectionMode, WorldMapProgressState progress)
        {
            DestroyPlateau();
            PlateauCount = 0;
            if (!siteSelectionMode) return;

            var vertices = new List<Vector3>();
            var colors = new List<Color32>();
            var triangles = new List<int>();
            foreach (WorldCell cell in map.cells)
            {
                bool selectable = map.generationSettings?.singleMountain == true
                    ? cell != null && progress?.mapSites != null && MountainOrders.CanFound(map, progress, cell.index)
                    : map.generationSettings?.IsSectOpening == true
                        ? cell != null && WorldLocationRules.CanFoundFlatSect(map, progress, cell.index)
                        : IsSelectablePlateau(cell);
                if (!selectable)
                    continue;
                MapOverlayMeshBuilder.AppendHexOverlay(map, cell, hexRadiusScale,
                    plateauFillColor, plateauOutlineColor, plateauOutlineWidth,
                    vertices, colors, triangles);
                PlateauCount++;
            }

            plateauMesh = WorldMapHexOverlayGeometry.CreateMesh("WorldMapSiteSelectionPlateau",
                vertices, colors, triangles);
            if (plateauMesh == null) return;
            if (plateauMaterial == null)
                plateauMaterial = WorldMapHexOverlayGeometry.CreateVertexColorMaterial(
                    "WorldMapSiteSelectionPlateau", true);
            plateauObject = WorldMapHexOverlayGeometry.CreateObject("SiteSelectionPlateau",
                transform, plateauMesh, plateauMaterial);
        }

        private void RebuildRing(WorldMap map, int selectedCellIndex)
        {
            DestroyRing();
            if (selectedCellIndex < 0 || selectedCellIndex >= map.cells.Length ||
                map.cells[selectedCellIndex] == null) return;

            WorldCell cell = map.cells[selectedCellIndex];
            var vertices = new List<Vector3>();
            var colors = new List<Color32>();
            var triangles = new List<int>();
            MapOverlayMeshBuilder.AppendHexRing(map, cell, hexRadiusScale,
                selectedRingWidth, selectedRingColor, vertices, colors, triangles);
            ringMesh = WorldMapHexOverlayGeometry.CreateMesh("WorldMapSelectionRing",
                vertices, colors, triangles);
            if (ringMesh == null) return;
            if (ringMaterial == null)
                ringMaterial = WorldMapHexOverlayGeometry.CreateVertexColorMaterial(
                    "WorldMapSelectionRing", true);
            ringObject = WorldMapHexOverlayGeometry.CreateObject("SelectedCellRing",
                transform, ringMesh, ringMaterial);
        }

        public void SetPlateauVisible(bool active)
        {
            plateauVisible = active;
            ApplyVisibility();
        }

        internal void RenderVillageRoute(WorldMap map, IReadOnlyList<int> route)
        {
            if (route == null || route.Count < 2 || map?.generationSettings?.singleMountain != true)
            {
                ClearRoute();
                return;
            }
            if (routeMap == map && route.Count == routeCells.Count)
            {
                int i = 0;
                while (i < route.Count && route[i] == routeCells[i]) i++;
                if (i == route.Count) return;
            }
            ClearRoute();
            var vertices = new List<Vector3>();
            var colors = new List<Color32>();
            var triangles = new List<int>();
            Color32 ink = new Color32(245, 203, 92, 245);
            for (int i = 0; i < route.Count; i++)
            {
                int index = route[i];
                if (!WorldMapProgressRules.IsValidCell(map, index)) return;
                if (i == 0) continue;
                WorldCell from = map.cells[route[i - 1]], to = map.cells[index];
                if (HexCoord.Distance(from.coord, to.coord) != 1) return;
                Vector2 a = HexGeometry.GetCenter(from), b = HexGeometry.GetCenter(to);
                float height = MapPresentationLayer.GetHeight(map, to) + 0.03f;
                WorldMapHexOverlayGeometry.AppendSegment(vertices, colors, triangles,
                    new Vector3(a.x, height, a.y), new Vector3(b.x, height, b.y), 0.075f, ink);
                WorldMapHexOverlayGeometry.AppendHexCap(vertices, colors, triangles, b,
                    i == route.Count - 1 ? 0.20f : 0.09f, height, ink);
            }
            routeMesh = WorldMapHexOverlayGeometry.CreateMesh("VillageRoute", vertices, colors, triangles);
            if (routeMaterial == null)
            {
                routeMaterial = WorldMapHexOverlayGeometry.CreateVertexColorMaterial("VillageRoute", true);
                routeMaterial.renderQueue = 3070;
            }
            routeObject = WorldMapHexOverlayGeometry.CreateObject("VillageRoute", transform, routeMesh, routeMaterial);
            routeCells.AddRange(route);
            routeMap = map;
        }

        private void ClearRoute()
        {
            if (routeObject != null) DestroyOwned(routeObject);
            if (routeMesh != null) DestroyOwned(routeMesh);
            routeObject = null;
            routeMesh = null;
            routeMap = null;
            routeCells.Clear();
        }

        public void SetRingVisible(bool active)
        {
            ringVisible = active;
            ApplyVisibility();
        }

        private void ApplyVisibility()
        {
            if (plateauObject != null) plateauObject.SetActive(plateauVisible);
            if (ringObject != null) ringObject.SetActive(ringVisible);
        }

        public void Clear()
        {
            DestroyPlateau();
            DestroyRing();
            lastMap = null;
            ClearRoute();
            ringMap = null;
            lastSiteSelectionMode = false;
            lastSelectedCellIndex = -1;
            builtPlateauDetailLevel = TerrainRenderer.ActiveDetailLevel;
            builtPlateauContinuousSurface = TerrainRenderer.ActiveContinuousSurface;
            PlateauCount = 0;
        }

        private void DestroyPlateau()
        {
            if (plateauObject != null) DestroyOwned(plateauObject);
            if (plateauMesh != null) DestroyOwned(plateauMesh);
            plateauObject = null;
            plateauMesh = null;
        }

        private void DestroyRing()
        {
            if (ringObject != null) DestroyOwned(ringObject);
            if (ringMesh != null) DestroyOwned(ringMesh);
            ringObject = null;
            ringMesh = null;
        }

        private static bool IsSelectablePlateau(WorldCell cell) =>
            cell != null && cell.landform == LandformType.Mountain && cell.isBuildable;

        private void OnDestroy()
        {
            Clear();
            if (plateauMaterial != null) DestroyOwned(plateauMaterial);
            if (ringMaterial != null) DestroyOwned(ringMaterial);
            if (routeMaterial != null) DestroyOwned(routeMaterial);
            plateauMaterial = null;
            ringMaterial = null;
        }

        private static void DestroyOwned(Object value)
        {
            if (value == null) return;
            if (Application.isPlaying) Destroy(value);
            else DestroyImmediate(value);
        }
    }
}
