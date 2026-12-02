using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Cultivation4X.WorldMap;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
using Object = UnityEngine.Object;

// The same village at both supported HUD resolutions. No scene or save is written.
public sealed class SingleMountainPresentationTests
{
    private const int PreviewLayer = 30;

    [TestCase(1280, 720)]
    [TestCase(1920, 1080)]
    public void FoundingRosterAndMountainRender(int width, int height)
    {
        Camera previousMain = Camera.main;
        WorldMap previousMap = WorldMapSession.Current;
        WorldMapProgressState previousProgress = WorldMapSession.Progress;
        PlayerManager previousPlayer = PlayerManager.Instance;
        NPCManager previousNpcs = NPCManager.Instance;
        var fixture = new GameObject("VillagePreviewFixture");
        var target = new RenderTexture(width, height, 24);
        try
        {
            if (previousMain != null) previousMain.tag = "Untagged";
            var cameraObject = new GameObject("VillagePreviewCamera", typeof(Camera));
            cameraObject.transform.SetParent(fixture.transform);
            Camera camera = cameraObject.GetComponent<Camera>();
            camera.tag = "MainCamera";
            camera.enabled = true;
            camera.targetTexture = target;
            Assert.AreEqual(width, camera.pixelWidth);
            Assert.AreEqual(height, camera.pixelHeight);
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.07f, 0.09f, 0.10f);
            camera.cullingMask = 1 << PreviewLayer;

            PlayerManager player = fixture.AddComponent<PlayerManager>();
            PlayerManager.Instance = player;
            player.InitializeFoundingGame(MapGenerationSettings.ForSingleMountain(48621));
            FoundingState founding = player.playerData.founding;
            WorldMap map = WorldMapSession.Current;
            WorldMapProgressState progress = WorldMapSession.Progress;

            var uiObject = new GameObject("PreviewFoundingPanel", typeof(RectTransform), typeof(FoundingPanel));
            uiObject.transform.SetParent(fixture.transform);
            FoundingPanel panel = uiObject.GetComponent<FoundingPanel>();
            if (uiObject.GetComponent<Canvas>() == null) InitializePreviewBehaviour(panel);
            Assert.IsNull(SaveManager.Instance, "离屏夹具不应连接任何真实存档管理器");
            var npcs = fixture.AddComponent<NPCManager>();
            NPCManager.Instance = npcs;
            Assert.IsTrue(player.ConfirmFounderSelection(founding.candidates.Take(3).Reverse()
                .Select(c => c.candidateId), out string reason), reason);
            Assert.IsTrue(player.SelectFoundingTechnique("qingmu", out reason), reason);
            panel.OpenFromSectLayout();
            Canvas canvas = uiObject.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = camera;
            canvas.planeDistance = 5f;
            SetLayers(uiObject);
            Canvas.ForceUpdateCanvases();
            LayoutRebuilder.ForceRebuildLayoutImmediate(canvas.GetComponent<RectTransform>());
            Canvas.ForceUpdateCanvases();

            TMP_Text[] text = uiObject.GetComponentsInChildren<TMP_Text>();
            TMP_Text summary = text.Single(t => t.text.StartsWith("落点：", StringComparison.Ordinal));
            StringAssert.Contains("村长　" + founding.candidates[2].displayName, summary.text);
            StringAssert.Contains("同行修炼者", summary.text);
            TMP_Text confirm = text.Single(t => t.text == "前往山中选址");
            Assert.IsFalse(text.Any(t => t.text.Contains("古修洞府") || t.text.Contains("确认建立宗门")));
            foreach (TMP_Text label in new[] { summary, confirm })
            {
                label.ForceMeshUpdate();
                Assert.Greater(label.rectTransform.rect.width, 100f);
                Assert.That(label.preferredHeight, Is.LessThanOrEqualTo(label.rectTransform.rect.height + 1f),
                    $"文字越界：{label.text}，布局 {label.rectTransform.rect.size}");
                var corners = new Vector3[4];
                label.rectTransform.GetWorldCorners(corners);
                Assert.That(corners.Select(camera.WorldToViewportPoint).All(v =>
                    v.x >= 0f && v.x <= 1f && v.y >= 0f && v.y <= 1f), Is.True);
            }
            WritePreview(camera, target, "founders");
            uiObject.SetActive(false);

            GameObject prefab = Resources.Load<GameObject>("Prefab/WorldMap3D");
            Assert.NotNull(prefab);
            GameObject rig = Object.Instantiate(prefab, fixture.transform);
            var pipeline = rig.GetComponentInChildren<WorldMapRenderPipeline>(true);
            int home = map.cells.Where(c => MountainOrders.CanFound(map, progress, c.index))
                .OrderBy(c => HexCoord.Distance(c.coord, new HexCoord(map.width / 2, map.height / 2))).First().index;
            Assert.IsTrue(player.ConfirmSectFounding("青溪寨", out reason), reason);
            Assert.IsTrue(player.ConfirmWorldSite(home, out reason), reason);
            progress = WorldMapSession.Progress;
            int[] neighbors = map.GetNeighborIndices(home).Where(i => map.cells[i].isBuildable &&
                !progress.mapSites.Any(site => site.cellIndex == i)).Take(3).ToArray();
            for (int i = 0; i < neighbors.Length; i++)
                founding.village.economy.buildings.Add(new VillageBuildingState
                    { cellIndex = neighbors[i], kind = (VillageBuildingKind)i, completed = true });
            var actors = npcs.GetLivingNPC().Select(npc => npc.Character).ToList();
            for (int i = 0; i < actors.Count; i++) actors[i].mountainCellIndex = neighbors[i];
            pipeline.SetPresentationsActive(true);
            pipeline.ApplyMap(map, progress, home, false);
            pipeline.RefreshVillageMarkers(founding, actors, Array.Empty<int>(), id => false);
            pipeline.RefreshSelection(home, false);
            Vector2 center = HexGeometry.GetCenter(map.cells[home]);
            Assert.AreSame(camera, Camera.main);
            Assert.IsTrue(pipeline.TerrainRenderer.RestoreCameraView(new Vector3(center.x, 0f, center.y), 12f));
            var hud = rig.GetComponentInChildren<WorldMapHudController>(true);
            if (hud.HudCanvas == null) InitializePreviewBehaviour(hud);
            hud.VillageMenu = new MountainCommandMenu();
            hud.SetVisible(true);
            hud.HudCanvas.renderMode = RenderMode.ScreenSpaceCamera;
            hud.HudCanvas.worldCamera = camera;
            hud.HudCanvas.planeDistance = 5f;
            MountainThreatState siege = founding.externalThreat.mountain;
            siege.phase = MountainRaidPhase.Attacking;
            siege.firstGoal = 4;
            siege.endGoal = 12;
            siege.killCount = 6;
            hud.Refresh(map, progress, home, false, true, false, player.playerData);
            var villageButton = hud.GetComponentsInChildren<Button>().Single(button =>
                button.GetComponentInChildren<TMP_Text>()?.text == "安排村务");
            villageButton.onClick.Invoke();
            hud.Refresh(map, progress, home, false, true, false, player.playerData);
            var scroll = hud.GetComponentsInChildren<ScrollRect>().Single();
            Assert.IsFalse(hud.transform.Find("MapControls/WorldInfoTabs").gameObject.activeSelf);
            for (int pass = 0; pass < 2; pass++)
            {
                Canvas.ForceUpdateCanvases();
                LayoutRebuilder.ForceRebuildLayoutImmediate(hud.GetComponent<RectTransform>());
                LayoutRebuilder.ForceRebuildLayoutImmediate(scroll.content);
            }
            Assert.That(scroll.viewport.rect.height, Is.GreaterThan(75f));
            Assert.That(scroll.viewport.rect.width, Is.GreaterThan(180f));
            AssertSiegeBar(scroll.content, siege);
            Assert.That(scroll.content.rect.height, Is.GreaterThan(scroll.viewport.rect.height));
            scroll.verticalNormalizedPosition = 0f;
            Canvas.ForceUpdateCanvases();
            RectTransform lastAction = scroll.content.GetComponentsInChildren<Button>().Last().GetComponent<RectTransform>();
            Bounds lastBounds = RectTransformUtility.CalculateRelativeRectTransformBounds(scroll.viewport, lastAction);
            Assert.That(lastBounds.min.y, Is.GreaterThanOrEqualTo(scroll.viewport.rect.yMin - 1f));
            Assert.That(lastBounds.max.y, Is.LessThanOrEqualTo(scroll.viewport.rect.yMax + 1f));
            scroll.verticalNormalizedPosition = 1f;
            SetLayers(rig);
            WritePreview(camera, target, "village");
            foreach (CharacterState actor in actors)
            {
                Vector2 position = HexGeometry.GetCenter(map.cells[actor.mountainCellIndex]);
                Vector3 point = camera.WorldToScreenPoint(new Vector3(position.x, 0f, position.y));
                Assert.IsTrue(pipeline.TerrainRenderer.TryPickCell(camera, point, out int picked),
                    $"格 {actor.mountainCellIndex} 世界 {position} 屏幕 {point}，相机 {camera.transform.position} 朝向 {camera.transform.forward} 地面 {pipeline.TerrainRenderer.transform.position}");
                Assert.AreEqual(actor.mountainCellIndex, picked);
            }
            siege.phase = MountainRaidPhase.Ended;
            siege.killCount = siege.endGoal;
            hud.Refresh(map, progress, home, false, true, false, player.playerData);
            Canvas.ForceUpdateCanvases();
            LayoutRebuilder.ForceRebuildLayoutImmediate(scroll.content);
            AssertSiegeBar(scroll.content, siege);
        }
        finally
        {
            Object.DestroyImmediate(fixture);
            Object.DestroyImmediate(target);
            if (previousMain != null) previousMain.tag = "MainCamera";
            PlayerManager.Instance = previousPlayer;
            NPCManager.Instance = previousNpcs;
            if (previousMap == null) WorldMapSession.Clear();
            else WorldMapSession.Set(previousMap, previousProgress);
        }
    }

    private static void InitializePreviewBehaviour(MonoBehaviour behaviour)
    {
        // EditMode does not dispatch Awake for ordinary MonoBehaviours.
        behaviour.GetType().GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(behaviour, null);
    }

    private static void AssertSiegeBar(RectTransform content, MountainThreatState siege)
    {
        RectTransform track = content.Find("村寨调度Card/SiegeProgress") as RectTransform;
        Assert.NotNull(track);
        Assert.That(track.rect.width, Is.GreaterThan(100f));
        Assert.That(track.rect.height, Is.GreaterThanOrEqualTo(10f));
        RectTransform fill = track.Find("Kills") as RectTransform;
        Assert.That(fill.rect.width, Is.EqualTo(track.rect.width * siege.killCount / siege.endGoal).Within(1f));
        RectTransform marker = track.Find("FirstGoal") as RectTransform;
        float center = track.InverseTransformPoint(marker.position).x - track.rect.xMin;
        Assert.That(center, Is.EqualTo(track.rect.width * siege.firstGoal / siege.endGoal).Within(1f));
        Assert.That(marker.rect.width, Is.GreaterThan(1f));
    }

    private static void SetLayers(GameObject root)
    {
        foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
            child.gameObject.layer = PreviewLayer;
    }

    private static void WritePreview(Camera camera, RenderTexture target, string scene)
    {
        if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) return;
        RenderTexture previous = RenderTexture.active;
        var pixels = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
        try
        {
            camera.Render();
            RenderTexture.active = target;
            pixels.ReadPixels(new Rect(0f, 0f, target.width, target.height), 0, 0);
            pixels.Apply();
            Assert.That(pixels.GetPixels32().Distinct().Take(32).Count(), Is.EqualTo(32), "预览应包含可见内容");
            var directory = Directory.CreateDirectory("Logs/single-mountain-refactor/previews");
            File.WriteAllBytes(Path.Combine(directory.FullName, $"{scene}-{target.width}x{target.height}.png"),
                pixels.EncodeToPNG());
        }
        finally
        {
            RenderTexture.active = previous;
            Object.DestroyImmediate(pixels);
        }
    }
}
