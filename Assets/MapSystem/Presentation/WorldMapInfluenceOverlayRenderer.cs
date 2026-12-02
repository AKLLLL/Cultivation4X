using System.Collections.Generic;
using UnityEngine;

namespace Cultivation4X.WorldMap
{
    /// <summary>
    /// 3D 宗门影响覆盖层：Core / Influence / Outer 三级填充与描边。
    /// 读取 WorldMapProgressState.cellInfluences 的显式缓存；重算仍由
    /// WorldMapInfluenceRules 承担，本组件不自行推导。
    /// </summary>
    public sealed class WorldMapInfluenceOverlayRenderer : MonoBehaviour
    {
        [SerializeField] private float hexRadiusScale = 0.94f;

        [SerializeField] private Texture2D territoryBackdrop;
        [SerializeField] private Shader territoryArtShader;
        private GameObject groundObject;
        private Mesh groundMesh;
        private Material groundMaterial;
        private GameObject overlayObject;
        private Mesh ownedMesh;
        private Material ownedMaterial;
        private bool visible = true;

        public int OverlayCellCount { get; private set; }

        public void Render(WorldMap map, WorldMapProgressState progress)
        {
            Clear();
            if (map?.cells == null || progress?.cellInfluences == null) return;

            var vertices = new List<Vector3>();
            var colors = new List<Color32>();
            var triangles = new List<int>();
            var groundVertices = new List<Vector3>();
            var groundColors = new List<Color32>();
            var groundTriangles = new List<int>();
            int rendered = 0;
            foreach (CellInfluenceState influence in progress.cellInfluences)
            {
                if (influence == null || influence.level == InfluenceLevel.None ||
                    influence.cellIndex < 0 || influence.cellIndex >= map.cells.Length) continue;
                if (!WorldMapInfluencePresentation.TryGetOverlayStyle(influence.level,
                        out Color color, out float width)) continue;
                WorldCell cell = map.cells[influence.cellIndex];
                if (cell == null) continue;

                Color fillColor = color;
                fillColor.a *= InfluenceFillAlpha(influence.level);
                if (territoryBackdrop != null && territoryArtShader != null && IsPlayerTerritory(influence)
                    && cell.landform != LandformType.DeepWater && cell.landform != LandformType.ShallowWater)
                {
                    // Retain some biome colour and the existing influence-level border.
                    float opacity = cell.biome == BiomeType.Grassland || cell.biome == BiomeType.TemperateForest ? 0.88f : 0.60f;
                    MapOverlayMeshBuilder.AppendHexOverlay(map, cell, 1f, new Color(1, 1, 1, opacity),
                        Color.clear, 0f, groundVertices, groundColors, groundTriangles);
                    fillColor.a *= 0.25f;
                    width *= 0.48f;
                    color.a *= 0.60f;
                }
                MapOverlayMeshBuilder.AppendHexOverlay(map, cell, hexRadiusScale,
                    fillColor, color, width, vertices, colors, triangles);
                rendered++;
            }

            groundMesh = WorldMapHexOverlayGeometry.CreateMesh("SectTerritoryGround", groundVertices, groundColors, groundTriangles);
            if (groundMesh != null)
            {
                groundMaterial = new Material(territoryArtShader) { mainTexture = territoryBackdrop, renderQueue = 2499 };
                groundMaterial.SetFloat("_Ground", 1f);
                groundMaterial.SetInt("_ZTest", (int)UnityEngine.Rendering.CompareFunction.LessEqual);
                groundObject = WorldMapHexOverlayGeometry.CreateObject("SectTerritoryGround", transform, groundMesh, groundMaterial);
                groundObject.SetActive(visible);
            }

            OverlayCellCount = rendered;
            ownedMesh = WorldMapHexOverlayGeometry.CreateMesh("WorldMapInfluenceOverlay", vertices, colors, triangles);
            if (ownedMesh == null) return;

            ownedMaterial = WorldMapHexOverlayGeometry.CreateVertexColorMaterial("WorldMapInfluenceOverlay", true);
            if (groundMesh != null) ownedMaterial.renderQueue = 3050; // Between the grid and painted landmarks.
            overlayObject = WorldMapHexOverlayGeometry.CreateObject("InfluenceOverlay", transform, ownedMesh, ownedMaterial);
            overlayObject.SetActive(visible);
        }

        public void SetVisible(bool active)
        {
            visible = active;
            if (groundObject != null) groundObject.SetActive(active);
            if (overlayObject != null) overlayObject.SetActive(active);
        }

        public void Clear()
        {
            if (groundObject != null) DestroyOwned(groundObject);
            if (groundMesh != null) DestroyOwned(groundMesh);
            if (groundMaterial != null) DestroyOwned(groundMaterial);
            groundObject = null;
            groundMesh = null;
            groundMaterial = null;
            if (overlayObject != null) DestroyOwned(overlayObject);
            if (ownedMesh != null) DestroyOwned(ownedMesh);
            if (ownedMaterial != null) DestroyOwned(ownedMaterial);
            overlayObject = null;
            ownedMesh = null;
            ownedMaterial = null;
            OverlayCellCount = 0;
        }

        internal static bool IsPlayerTerritory(CellInfluenceState influence) =>
            influence != null && influence.level != InfluenceLevel.None &&
            influence.controllerSectId == WorldMapProgressRules.PlayerSectOwnerId;

        private static float InfluenceFillAlpha(InfluenceLevel level)
        {
            switch (level)
            {
                case InfluenceLevel.Outer: return 0.18f;
                case InfluenceLevel.Influence: return 0.24f;
                case InfluenceLevel.Core: return 0.30f;
                default: return 0f;
            }
        }

        private void OnDestroy() => Clear();

        private static void DestroyOwned(Object value)
        {
            if (value == null) return;
            if (Application.isPlaying) Destroy(value);
            else DestroyImmediate(value);
        }
    }
}
