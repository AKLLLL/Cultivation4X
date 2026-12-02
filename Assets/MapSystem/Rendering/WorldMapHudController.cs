using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Cultivation4X.WorldMap
{
    /// <summary>
    /// 3D 世界地图 HUD：WorldMapInfoPanel（环境/地点/行动分页）、选址确认、
    /// 地图行动与宗门简报入口。只组装展示数据并转发按钮回调，不修改玩法状态。
    /// </summary>
    public sealed class WorldMapHudController : MonoBehaviour
    {
        public Action OnConfirmSite;
        public event Action<WorldLocation, LocationAction> LocationActionRequested;
        public event Action<WorldLocation> LocationMissionsRequested;
        public event Action<CellInteractionOption> CellInteractionRequested;

        private Canvas hudCanvas;
        private RectTransform hudControls;
        private GameObject selectionBlocker;
        private TMP_Text title;
        private RectTransform infoTabs;
        private readonly List<Button> infoTabButtons = new List<Button>();
        private RectTransform infoContent;
        private readonly List<GameObject> infoDynamicItems = new List<GameObject>();
        private GameObject foundingTransition;
        private Button confirmButton;
        internal bool FoundingTransitionVisible => foundingTransition != null && foundingTransition.activeSelf;
        private int selectedInfoTab;
        private int lastSelectedCellIndex = int.MinValue;
        private int pendingZoneCancellationCell = -1;
        private bool shouldShowMapControls;
        internal MountainCommandMenu VillageMenu { get; set; }

        internal Canvas HudCanvas => hudCanvas;
        internal string HudCanvasName => hudCanvas != null ? hudCanvas.gameObject.name : "null";

        private void Awake()
        {
            CreateHud();
            SetVisible(false);
            if (UIManager.Instance != null)
                UIManager.Instance.WindowStateChanged += HandleWindowStateChanged;
        }

        public void SetVisible(bool visible)
        {
            GameDebugConfig.LogWorldMap($"[GameFlowDiag] WorldMapHudController.SetVisible({visible}) " +
                      $"hudGameObject={gameObject.name} canvas={HudCanvasName} " +
                      $"canvasActiveBefore={(hudCanvas != null && hudCanvas.gameObject.activeSelf)}");
            if (hudCanvas != null) hudCanvas.gameObject.SetActive(visible);
            GameDebugConfig.LogWorldMap($"[GameFlowDiag] WorldMapHudController.SetVisible({visible}) " +
                      $"canvasActiveAfter={(hudCanvas != null && hudCanvas.gameObject.activeSelf)}");
        }

        private void CreateHud()
        {
            hudCanvas = RuntimeUIFactory.Canvas(gameObject, 100);
            selectionBlocker = new GameObject("WorldSelectionBlocker", typeof(RectTransform), typeof(Image));
            selectionBlocker.transform.SetParent(hudCanvas.transform, false);
            RectTransform blockerRect = selectionBlocker.GetComponent<RectTransform>();
            blockerRect.anchorMin = Vector2.zero;
            blockerRect.anchorMax = Vector2.one;
            blockerRect.offsetMin = blockerRect.offsetMax = Vector2.zero;
            selectionBlocker.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.001f);
            selectionBlocker.SetActive(false);

            hudControls = RuntimeUIFactory.Panel(hudCanvas.transform, "MapControls",
                new Vector2(1f, 0.30f), new Vector2(1f, 0.93f));
            hudControls.GetComponent<Image>().color = new Color(0.022f, 0.047f, 0.038f, 0.90f);
            hudControls.offsetMin = new Vector2(-390f, 8f);
            hudControls.offsetMax = new Vector2(-14f, -8f);
            VerticalLayoutGroup controlsLayout = hudControls.GetComponent<VerticalLayoutGroup>();
            controlsLayout.padding = new RectOffset(12, 12, 8, 8);
            controlsLayout.spacing = 4f;
            controlsLayout.childControlWidth = controlsLayout.childControlHeight = true;
            controlsLayout.childForceExpandWidth = true;

            title = RuntimeUIFactory.Text(hudControls, "世界地图", 25, 38);
            infoTabs = RuntimeUIFactory.CompactTabBar(hudControls, "WorldInfoTabs");
            infoTabButtons.Add(RuntimeUIFactory.CompactTabButton(infoTabs, "环境", true));
            infoTabButtons.Add(RuntimeUIFactory.CompactTabButton(infoTabs, "地点", false));
            infoTabButtons.Add(RuntimeUIFactory.CompactTabButton(infoTabs, "行动", false));
            for (int index = 0; index < infoTabButtons.Count; index++)
            {
                int captured = index;
                infoTabButtons[index].onClick.AddListener(() => SelectInfoTab(captured));
            }

            RectTransform detailsContent = RuntimeUIFactory.ScrollContent(hudControls, "MapInfoContent");
            infoContent = detailsContent;
            VerticalLayoutGroup contentLayout = infoContent.GetComponent<VerticalLayoutGroup>();
            contentLayout.childControlWidth = true;
            contentLayout.childForceExpandWidth = true;
            RectTransform detailsScrollRoot = detailsContent.parent.parent as RectTransform;
            LayoutElement detailsAreaLayout = detailsScrollRoot.GetComponent<LayoutElement>();
            detailsAreaLayout.minHeight = 32f;
            detailsAreaLayout.preferredHeight = 190f;
            detailsAreaLayout.flexibleHeight = 1f;

            confirmButton = RuntimeUIFactory.Button(hudControls, "建立宗门", 42);
            confirmButton.onClick.AddListener(() => OnConfirmSite?.Invoke());
            confirmButton.gameObject.SetActive(false);

            CreateFoundingTransitionOverlay();
        }

        private void CreateFoundingTransitionOverlay()
        {
            foundingTransition = new GameObject("FoundingTransitionOverlay",
                typeof(RectTransform), typeof(Image));
            foundingTransition.transform.SetParent(hudCanvas.transform, false);
            RectTransform rect = foundingTransition.GetComponent<RectTransform>();
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            foundingTransition.GetComponent<Image>().color = new Color(0.03f, 0.03f, 0.02f, 0.94f);
            TMP_Text message = RuntimeUIFactory.Text(foundingTransition.transform,
                "三名少年来到此处。\n\n他们发现一处废弃洞府。\n\n整理洞府，布下聚灵阵。\n\n宗门初立。",
                26, 260);
            message.alignment = TextAlignmentOptions.Center;
            message.rectTransform.anchorMin = new Vector2(0.12f, 0.15f);
            message.rectTransform.anchorMax = new Vector2(0.88f, 0.85f);
            message.rectTransform.offsetMin = message.rectTransform.offsetMax = Vector2.zero;
            foundingTransition.AddComponent<Button>().onClick.AddListener(() => foundingTransition.SetActive(false));
            foundingTransition.SetActive(false);
        }

        public void ShowFoundingTransition(bool visible)
        {
            if (foundingTransition == null) return;
            if (visible && MountainOrders.IsMountain)
            {
                var player = PlayerManager.Instance?.playerData;
                string chiefId = player?.founding?.village?.economy?.chiefId;
                string chief = chiefId == null ? null : NPCManager.Instance?.GetRuntime(chiefId)?.Character.displayName;
                string leader = string.IsNullOrEmpty(chief) ? "村长" : "村长" + chief;
                foundingTransition.GetComponentInChildren<TMP_Text>(true).text =
                    $"{player?.sectName ?? "村寨"}建成\n\n{leader}带领村民在灵泉旁落寨。";
            }
            else if (visible && WorldMapSession.Current?.generationSettings?.IsSectOpening == true)
            {
                var map = WorldMapSession.Current;
                int plot = WorldMapSession.Progress.exploredCellIndices.First();
                var coord = map.cells[plot].coord;
                foundingTransition.GetComponentInChildren<TMP_Text>(true).text =
                    $"宗门初立\n\n从青石村带来的凝露草已入库，可留给一名真传择日修炼。\n" +
                    $"山门旁（{coord.col}，{coord.row}）已踏勘。随行的两名劳力可用一天开出药田，有药童即可留种。\n\n点击返回地图";
            }
            foundingTransition.SetActive(visible);
        }

        public bool IsPointerOverHudControl()
        {
            if (EventSystem.current != null && hudCanvas != null)
            {
                PointerEventData pointer = new PointerEventData(EventSystem.current)
                {
                    position = Input.mousePosition
                };
                List<RaycastResult> results = new List<RaycastResult>();
                EventSystem.current.RaycastAll(pointer, results);
                foreach (RaycastResult result in results)
                {
                    if (result.gameObject == null ||
                        !result.gameObject.transform.IsChildOf(hudCanvas.transform)) continue;
                    if (result.gameObject == selectionBlocker) continue;
                    return true;
                }
            }
            return hudControls != null && hudControls.gameObject.activeInHierarchy &&
                   RectTransformUtility.RectangleContainsScreenPoint(hudControls, Input.mousePosition);
        }

        internal void Refresh(WorldMap map, WorldMapProgressState progress, int selectedCellIndex,
            bool siteSelectionMode, bool hasSectBase, bool revealAll, PlayerData sect)
        {
            bool selecting = siteSelectionMode;
            bool mountain = map?.generationSettings?.singleMountain == true;
            bool hintedSelection = !selecting && selectedCellIndex >= 0 &&
                progress?.mapSites?.Any(site => site != null && site.siteType != MapSiteType.SectBase &&
                    site.cellIndex == selectedCellIndex &&
                    site.revealState == MapContentRevealState.Hinted) == true;
            if (hudCanvas != null) hudCanvas.sortingOrder = selecting ? 1000 : 100;
            WorldCell cell = map?.cells != null && selectedCellIndex >= 0 && selectedCellIndex < map.cells.Length
                ? map.cells[selectedCellIndex] : null;
            WorldLocation location = cell == null ? null : map.GetLocationAt(cell);
            bool discovered = !hintedSelection && WorldLocationRules.IsLocationRevealed(location, progress);
            var zone = cell == null || progress == null ? null : SectFunctionalZoneRules.GetZone(progress, selectedCellIndex);
            if (title != null) title.text = mountain ? (selecting ? "选择村寨位置" : "村寨与山野") : selecting ? "选择山门位置" : hintedSelection ? "未知线索" :
                discovered ? location.name : zone != null ? SectFunctionalZoneRules.DisplayName(map, zone) :
                cell != null ? WorldMapCellDetailsFormatter.LandformLabel(cell.landform) : string.Empty;
            if (!selecting && (cell == null || lastSelectedCellIndex != selectedCellIndex))
            {
                lastSelectedCellIndex = cell == null ? -1 : selectedCellIndex;
                pendingZoneCancellationCell = -1;
                bool canPlan = cell != null && !hintedSelection && zone == null && !discovered &&
                    SectFunctionalZoneRules.CanUsePlot(map, progress, selectedCellIndex, out _);
                selectedInfoTab = discovered || zone != null || canPlan ? 2 : 0;
                RefreshInfoTabVisuals();
                if (infoContent != null)
                    infoContent.GetComponentInParent<ScrollRect>(true).verticalNormalizedPosition = 1f;
            }
            if (selectionBlocker != null) selectionBlocker.SetActive(selecting);
            shouldShowMapControls = selecting || (hasSectBase && cell != null);
            if (hudControls != null) hudControls.gameObject.SetActive(
                shouldShowMapControls && (UIManager.Instance == null || !UIManager.Instance.HasOpenScreens));
            if (infoTabs != null) infoTabs.gameObject.SetActive(!mountain && !selecting && selectedCellIndex >= 0 && !hintedSelection);
            if (confirmButton != null)
            {
                confirmButton.gameObject.SetActive(selecting);
                confirmButton.interactable = selecting && map?.cells != null &&
                                             selectedCellIndex >= 0 && selectedCellIndex < map.cells.Length &&
                                             (mountain ? MountainOrders.CanFound(map, progress, selectedCellIndex) :
                                                 map.generationSettings?.IsSectOpening == true
                                                 ? WorldLocationRules.CanFoundFlatSect(map, progress, selectedCellIndex)
                                                 : map.cells[selectedCellIndex].isBuildable);
                confirmButton.GetComponentInChildren<TMP_Text>(true).text = mountain ? "在此建寨" : "建立宗门";
            }

            RefreshInfoContent(map, progress, selectedCellIndex, selecting, revealAll, sect);
            if (hudControls != null)
            {
                bool actionList = !selecting && !hintedSelection && selectedInfoTab == 2 && cell != null;
                hudControls.anchorMin = new Vector2(1f, actionList ? 0.93f : 0.30f);
                float bottom = 8f;
                if (actionList)
                {
                    LayoutRebuilder.ForceRebuildLayoutImmediate(infoContent);
                    float chrome = hudControls.GetComponent<VerticalLayoutGroup>().padding.vertical +
                        LayoutUtility.GetPreferredHeight(title.rectTransform) +
                        UIComponentStyles.CompactTabBarHeight + 8f;
                    bottom = -8f - Mathf.Clamp(chrome + LayoutUtility.GetPreferredHeight(infoContent), 288f, 436f);
                }
                hudControls.offsetMin = new Vector2(-390f, bottom);
            }
        }

        private void RefreshInfoContent(WorldMap map, WorldMapProgressState progress,
            int selectedCellIndex, bool selecting, bool revealAll, PlayerData sect)
        {
            ClearInfoDynamicItems();
            if (map?.generationSettings?.singleMountain == true)
            {
                if (selecting)
                    AddInfoText("选择一片能连到山野的陆地，村中心周围需有三个可经营的邻格。", 16);
                else if (VillageMenu != null && selectedCellIndex >= 0)
                {
                    var card = AddInfoCard("村寨调度");
                    bool siegeBarVisible = ShowSiegeProgress(card, sect.founding.externalThreat?.mountain);
                    VillageMenu.Show(map, progress, sect.founding, selectedCellIndex,
                        value => AddInfoText(value, 16, card),
                        (label, command) => MapActionButton(card, label).onClick.AddListener(() =>
                        {
                            command();
                            WorldMapSession.NotifyProgressChanged();
                        }), siegeBarVisible);
                }
                return;
            }
            if (selecting)
            {
                AddInfoText(selectedCellIndex < 0
                    ? "请观察山川地势，点击六角格选择宗门落点。"
                    : PlacementLocationText(map, selectedCellIndex), 16);
                return;
            }
            if (selectedCellIndex < 0 || map?.cells == null ||
                selectedCellIndex >= map.cells.Length)
            {
                return;
            }

            MapSiteData hintedSite = progress?.mapSites?.FirstOrDefault(site => site != null &&
                site.siteType != MapSiteType.SectBase && site.cellIndex == selectedCellIndex &&
                site.revealState == MapContentRevealState.Hinted);
            if (hintedSite != null)
            {
                ShowHintedSite(map, progress, selectedCellIndex);
                return;
            }

            if (selectedInfoTab == 0)
                ShowEnvironmentTab(map, progress, selectedCellIndex, revealAll, sect);
            else if (selectedInfoTab == 1)
                ShowLocationTab(map, progress, selectedCellIndex, sect);
            else
                ShowActionTab(map, progress, selectedCellIndex);
        }

        private void ShowHintedSite(WorldMap map, WorldMapProgressState progress, int selectedCellIndex)
        {
            RectTransform card = AddInfoCard("调查");
            AddInfoRow(card, "地点", "尚未发现");
            AddInfoRow(card, "预计耗时", "2 天");
            CellInteractionOption option = WorldCellInteractionRules.Generate(map, progress, selectedCellIndex)
                .FirstOrDefault(item => item != null && item.optionType == CellInteractionOptionType.Explore);
            if (option != null) AddCellInteractionButton(option, card);
            else AddInfoText("该线索当前无法探索。", 15, card);
        }

        private void ShowEnvironmentTab(WorldMap map, WorldMapProgressState progress,
            int selectedCellIndex, bool revealAll, PlayerData sect)
        {
            WorldCell cell = map.cells[selectedCellIndex];
            MapRegionData region = map.regions?.FirstOrDefault(item => item != null &&
                string.Equals(item.regionId, cell.regionId, StringComparison.Ordinal));
            CellInfluenceRuntimeState influence = WorldMapInfluenceRules.GetCellState(
                map, progress, selectedCellIndex);
            string regionName = region == null || string.IsNullOrWhiteSpace(region.regionName)
                ? "未划分区域"
                : region.regionName;
            string regionType = region == null
                ? "未知"
                : WorldMapRegionRules.RegionTypeLabel(region.regionType);
            string markers = string.Join("、",
                (WorldMapPresentationMarkerFactory.CreateMapPresentationMarkers(
                    map, progress, sect) ?? Enumerable.Empty<WorldMapPresentationMarker>())
                .Where(marker => marker != null && marker.cellIndex == selectedCellIndex)
                .Select(marker => marker.label));
            if (string.IsNullOrEmpty(markers)) markers = "无";
            bool known = influence.knowledge == KnowledgeState.Known;
            string control = influence.controllerSectId ?? "无";
            string veins = map.spiritVeins != null &&
                           map.spiritVeins.Any(vein => vein?.pathCellIndices?.Contains(selectedCellIndex) == true)
                ? "有"
                : "无";

            RectTransform terrainCard = AddInfoCard("地形与气候");
            AddInfoRow(terrainCard, "坐标",
                $"{cell.coord.col},{cell.coord.row} | {WorldMapCellDetailsFormatter.LandformLabel(cell.landform)}/" +
                $"{WorldMapCellDetailsFormatter.BiomeLabel(cell.biome)}");
            AddInfoRow(terrainCard, "区域", $"{regionName} | 类型：{regionType}");
            AddInfoRow(terrainCard, "位置", WorldMapRegionRules.PositionLabel(cell.internalPositionTag));
            AddInfoRow(terrainCard, "气候", ClimateLabel(cell));
            RectTransform strategyCard = AddInfoCard("战略信息");
            AddInfoRow(strategyCard, "灵气", $"{WorldMapCellDetailsFormatter.AuraBand(cell.totalAura)} | 灵脉：{veins}");
            AddInfoRow(strategyCard, "危险", $"{DangerLabel(WorldMapProgressRules.GetDanger(cell))} | 地点：{markers}");
            AddInfoRow(strategyCard, "认知", known ? "已知" : "未知");
            AddInfoRow(strategyCard, "控制关系", control);

            RectTransform zoneCard = AddInfoCard("功能区规划");
            SectFunctionalZoneState zone = SectFunctionalZoneRules.GetZone(progress, selectedCellIndex);
            AddInfoRow(zoneCard, "探索状态", progress?.exploredCellIndices?.Contains(selectedCellIndex) == true ? "已完成探索" : "尚未完成探索");
            AddInfoRow(zoneCard, "影响等级", InfluenceSummary(map, progress, selectedCellIndex));
            AddInfoRow(zoneCard, "当前用途", zone == null ? "普通地块" :
                SectFunctionalZoneRules.DisplayName(map, zone));
            if (zone == null)
            {
                foreach (SectFunctionalZoneDefinition definition in SectFunctionalZoneCatalog.All)
                {
                    bool transplant = definition.id == SectFunctionalZoneRules.NingluZoneId;
                    string reason;
                    bool canPlan = transplant
                        ? SectFunctionalZoneRules.CanArrangeTransplant(map, progress, selectedCellIndex,
                            SectFunctionalZoneRules.FindApprentice()?.CharacterId, out reason)
                        : SectFunctionalZoneRules.CanPlan(map, progress, selectedCellIndex, definition.id, out reason);
                    AddInfoRow(zoneCard, definition.displayName, canPlan ? (transplant ? "可留种入圃" : "可规划") : reason);
                    AddInfoRow(zoneCard, "采收产物", ZoneOutputText(definition));
                    AddInfoRow(zoneCard, "环境适宜度",
                        $"{SectFunctionalZoneRules.SuitabilityMultiplier(cell, definition.id):0.0} 倍");
                }
            }
            else
            {
                AddInfoRow(zoneCard, "阶段", SectFunctionalZoneRules.StageName(zone));
                AddInfoRow(zoneCard, "进度", SectFunctionalZoneRules.ProgressText(zone));
                AddInfoRow(zoneCard, "环境适宜度",
                    $"{SectFunctionalZoneRules.SuitabilityMultiplier(cell, zone.definitionId):0.0} 倍");
                if (SectFunctionalZoneRules.TryGetDefinition(zone, out SectFunctionalZoneDefinition definition, out _))
                    AddInfoRow(zoneCard, "采收产物", ZoneOutputText(definition));
                SectDepartmentState department = SectOrganizationRules.Get(
                    PlayerManager.Instance?.playerData, zone.assignedDepartmentId);
                AddInfoRow(zoneCard, "负责部门", department?.name ?? "未绑定");
            }
        }

        private static string ZoneOutputText(SectFunctionalZoneDefinition definition) =>
            $"{ItemDatabase.FindDefinition(definition.outputItemId)?.itemName ?? definition.outputItemId} ×{definition.outputCount}";

        private void ShowLocationTab(WorldMap map, WorldMapProgressState progress,
            int selectedCellIndex, PlayerData sect)
        {
            WorldCell cell = map.cells[selectedCellIndex];
            WorldLocation location = map.GetLocationAt(cell);
            if (location == null || !WorldLocationRules.IsLocationRevealed(location, progress))
            {
                RectTransform emptyCard = AddInfoCard("地点");
                AddInfoRow(emptyCard, "状态", "暂无已发现地点");
                return;
            }

            RectTransform identityCard = AddInfoCard("地点概况");
            AddInfoRow(identityCard, "类型", location.type == LocationType.Sect
                ? "玩家宗门"
                : LocationTypeLabel(location.type));
            AddInfoRow(identityCard, "状态", LocationStateLabel(location.state));
            MapSiteData sourceSite = progress?.mapSites?.FirstOrDefault(site => site != null &&
                string.Equals(site.siteId, location.sourceMapSiteId, StringComparison.Ordinal));
            if (sourceSite != null && sourceSite.revealState == MapContentRevealState.Discovered)
            {
                AddInfoRow(identityCard, "开发", MapSiteStateLabel(sourceSite.siteState));
                if (sourceSite.discoveredDay >= 0)
                    AddInfoRow(identityCard, "发现时间", $"第 {sourceSite.discoveredDay} 天");
                if (!string.IsNullOrWhiteSpace(sourceSite.ownerSectId))
                    AddInfoRow(identityCard, "归属", sourceSite.ownerSectId == WorldMapProgressRules.PlayerSectOwnerId
                        ? "本宗门" : sourceSite.ownerSectId);
            }

            RectTransform detailCard = AddInfoCard("经营信息");
            if (location.type == LocationType.Village)
            {
                VillageState village = sect?.founding?.village ?? new VillageState();
                AddInfoRow(detailCard, "人口", village.population.ToString());
                AddInfoRow(detailCard, "关系", VillageRelationLabel(village.relation));
                AddInfoRow(detailCard, "劳动力",
                    $"{village.totalLabor - village.reservedLabor}/{village.totalLabor}");
                string threatText = ThreatSummary(sect?.founding?.externalThreat);
                if (!string.IsNullOrEmpty(threatText))
                    AddInfoRow(detailCard, "威胁", threatText);
            }
            else if (location.type == LocationType.Sect)
            {
                int disciples = NPCManager.Instance == null
                    ? 0
                    : NPCManager.Instance.GetAllNPC().Count;
                int materials = WarehouseManager.Instance == null
                    ? 0
                    : WarehouseManager.Instance.GetItemCount(FacilityRules.BasicMaterialId);
                AddInfoRow(detailCard, "弟子", disciples.ToString());
                AddInfoRow(detailCard, "灵气", $"{cell.totalAura:0.000}");
                AddInfoRow(detailCard, "灵石", (WarehouseManager.Instance?.GetItemCount(FacilityRules.SpiritStoneId) ?? 0).ToString());
                AddInfoRow(detailCard, "基础材料", materials.ToString());
                AddInfoRow(detailCard, "影响范围", InfluenceSummary(map, progress, selectedCellIndex));
            }
            else if (sourceSite != null)
            {
                ResourceStatusRow resource = ResourceStatusService.BuildDiscoveredNodeRows(map, progress)
                    .FirstOrDefault(row => row.siteId == sourceSite.siteId);
                if (resource != null)
                {
                    AddInfoRow(detailCard, "资源", resource.resourceName);
                    AddInfoRow(detailCard, "产出", $"基础 {resource.baseOutput} / 预计 {resource.expectedOutput}");
                    AddInfoRow(detailCard, "库存", resource.warehouseCount.ToString());
                    AddInfoRow(detailCard, "最近结算", resource.lastSettledMonth < 0
                        ? "尚未结算"
                        : $"第 {resource.lastSettledMonth} 月 / 损失 {resource.lastSettledLost}");
                }
                else
                {
                    AddInfoRow(detailCard, "可用行动", (sourceSite.availableActionIds?.Count ?? 0).ToString());
                }
            }
            if (location.availableMissionIds != null)
                AddInfoRow(detailCard, "地点任务", location.availableMissionIds.Count.ToString());
        }

        private void ShowActionTab(WorldMap map, WorldMapProgressState progress, int selectedCellIndex)
        {
            WorldCell cell = map.cells[selectedCellIndex];
            bool hasContent = false;
            RectTransform actionCard = RuntimeUIFactory.InfoCard(infoContent, "LocationActions");
            infoDynamicItems.Add(actionCard.gameObject);

            var plot = SectFunctionalZoneRules.GetZone(progress, selectedCellIndex);
            if (plot != null) HerbPlotWorkView.Show(actionCard, plot);
            else if (map.generationSettings?.IsSectOpening == true &&
                     SectFunctionalZoneRules.CanUsePlot(map, progress, selectedCellIndex, out _))
            {
                var village = PlayerManager.Instance?.playerData?.founding?.village;
                int availableLabor = village == null ? 0 : village.totalLabor - village.reservedLabor;
                AddInfoText($"开垦需 {SectFunctionalZoneRules.ClearingLabor} 名劳力，工期 1 天。当前空闲 {availableLabor} 人。", 15, actionCard);
            }

            // 地点行动：由 WorldLocation 提供。
            WorldLocation location = map.GetLocationAt(cell);
            if (location != null && WorldLocationRules.IsLocationRevealed(location, progress))
            {
                if (location.availableActions != null && location.availableActions.Count > 0)
                {
                    hasContent = true;
                    foreach (LocationAction action in location.availableActions)
                    {
                        if (action == null) continue;
                        AddActionButton(location, action, actionCard);
                    }
                }

                if (location.availableMissionIds != null && location.availableMissionIds.Count > 0)
                {
                    hasContent = true;
                    AddLocationMissionsButton(location, location.availableMissionIds.Count, actionCard);
                }
            }

            // 格子行动独立于地点；普通格始终由这一来源生成探索选项。
            foreach (CellInteractionOption option in
                     WorldCellInteractionRules.Generate(map, progress, selectedCellIndex,
                         pendingZoneCancellationCell == selectedCellIndex))
            {
                if (option == null || (plot != null && option.optionType == CellInteractionOptionType.Explore &&
                    !option.available)) continue;
                hasContent = true;
                AddCellInteractionButton(option, actionCard);
            }

            if (!hasContent)
                AddInfoText("该格暂无可执行行动。", 15, actionCard);
        }

        private void AddCellInteractionButton(CellInteractionOption option, Transform parent = null)
        {
            float height = option.displayName.Contains("\n") ? 60f : UIComponentStyles.CompactControlHeight;
            Button button = MapActionButton(parent ?? infoContent, option.displayName, height);
            button.gameObject.name = "CellInteraction_" + option.id;
            button.interactable = option.available;
            CellInteractionOption captured = option;
            button.onClick.AddListener(() => CellInteractionRequested?.Invoke(captured));
            if (parent == null) infoDynamicItems.Add(button.gameObject);
        }

        private void AddLocationMissionsButton(WorldLocation location, int missionCount, Transform parent = null)
        {
            Button button = MapActionButton(parent ?? infoContent, $"地点任务（{missionCount}）");
            WorldLocation captured = location;
            button.onClick.AddListener(() => LocationMissionsRequested?.Invoke(captured));
            if (parent == null) infoDynamicItems.Add(button.gameObject);
        }

        private void AddActionButton(WorldLocation location, LocationAction action, Transform parent = null)
        {
            string label = action.cost > 0 ? $"{action.displayName}　消耗：{action.cost}" : action.displayName;
            Button button = MapActionButton(parent ?? infoContent, label);
            button.interactable = action.available;
            WorldLocation capturedLocation = location;
            LocationAction capturedAction = action;
            button.onClick.AddListener(() =>
                LocationActionRequested?.Invoke(capturedLocation, capturedAction));
            if (parent == null) infoDynamicItems.Add(button.gameObject);
        }

        private static Button MapActionButton(Transform parent, string label, float height = UIComponentStyles.CompactControlHeight)
        {
            Button button = RuntimeUIFactory.Button(parent, label, height);
            button.GetComponent<Image>().color = new Color(0.12f, 0.19f, 0.15f, 1f);
            var text = button.GetComponentInChildren<TMP_Text>();
            text.alignment = TextAlignmentOptions.MidlineLeft;
            text.margin = new Vector4(12f, 0f, 8f, 0f);
            return button;
        }

        private static void AddInfoRow(Transform parent, string titleValue, string contentValue)
        {
            WorldMapInfoRow.Create(parent, titleValue, contentValue);
        }

        private static bool ShowSiegeProgress(RectTransform card, MountainThreatState siege)
        {
            if (siege == null || siege.endGoal <= 0 || siege.phase == MountainRaidPhase.Gathering) return false;
            string heading = siege.phase == MountainRaidPhase.Attacking ? "守城进度" : "本次守城";
            RuntimeUIFactory.Text(card,
                $"{heading}　{siege.killCount}/{siege.endGoal}　存续线 {siege.firstGoal}", 16, 24);
            var track = new GameObject("SiegeProgress", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            track.transform.SetParent(card, false);
            Image background = track.GetComponent<Image>();
            background.color = new Color(0.16f, 0.18f, 0.15f, 1f);
            background.raycastTarget = false;
            LayoutElement height = track.GetComponent<LayoutElement>();
            height.minHeight = height.preferredHeight = 12f;
            float progress = Mathf.Clamp01((float)siege.killCount / siege.endGoal);
            float firstGoal = Mathf.Clamp01((float)siege.firstGoal / siege.endGoal);
            BarSegment(track.transform, "Kills", 0f, progress, new Color(0.29f, 0.55f, 0.39f), 0f);
            BarSegment(track.transform, "FirstGoal", firstGoal, firstGoal, new Color(1f, 0.86f, 0.46f), 3f);
            return true;
        }

        private static void BarSegment(Transform parent, string name, float start, float end, Color color, float width)
        {
            var part = new GameObject(name, typeof(RectTransform), typeof(Image));
            part.transform.SetParent(parent, false);
            Image image = part.GetComponent<Image>();
            image.raycastTarget = false;
            image.color = color;
            RectTransform rect = image.rectTransform;
            rect.anchorMin = new Vector2(start, 0f);
            rect.anchorMax = new Vector2(end, 1f);
            rect.sizeDelta = new Vector2(width, 0f);
            rect.anchoredPosition = Vector2.zero;
        }

        private RectTransform AddInfoCard(string heading)
        {
            RectTransform card = RuntimeUIFactory.InfoCard(infoContent, heading + "Card");
            TMP_Text headingText = RuntimeUIFactory.Text(card, heading, 16, 26);
            headingText.fontStyle = FontStyles.Bold;
            headingText.color = new Color(0.78f, 0.67f, 0.38f, 1f);
            infoDynamicItems.Add(card.gameObject);
            return card;
        }

        private void AddInfoText(string textValue, int fontSize, Transform parent = null)
        {
            Transform target = parent ?? infoContent;
            GameObject textObject = new GameObject("InfoText",
                typeof(RectTransform), typeof(TextMeshProUGUI), typeof(LayoutElement));
            textObject.transform.SetParent(target, false);
            TMP_Text text = textObject.GetComponent<TMP_Text>();
            text.text = textValue;
            text.fontSize = fontSize;
            text.color = Color.white;
            text.alignment = TextAlignmentOptions.TopLeft;
            text.enableWordWrapping = true;
            LayoutElement layout = textObject.GetComponent<LayoutElement>();
            layout.minHeight = 28f;
            layout.preferredHeight = 56f;
            layout.flexibleHeight = 0f;
            if (parent == null) infoDynamicItems.Add(textObject);
        }

        private void ClearInfoDynamicItems()
        {
            foreach (GameObject item in infoDynamicItems)
            {
                if (item == null) continue;
                item.SetActive(false);
                if (Application.isPlaying) Destroy(item);
                else DestroyImmediate(item);
            }
            infoDynamicItems.Clear();
        }

        private void SelectInfoTab(int index)
        {
            if (index < 0 || index >= infoTabButtons.Count || index == selectedInfoTab) return;
            selectedInfoTab = index;
            RefreshInfoTabVisuals();
            RefreshPresentationWithCurrentSelection();
        }

        private void RefreshInfoTabVisuals()
        {
            for (int index = 0; index < infoTabButtons.Count; index++)
                infoTabButtons[index].GetComponent<Image>().color = index == selectedInfoTab
                    ? UIComponentStyles.TabSelected
                    : UIComponentStyles.TabNormal;
        }

        private void RefreshPresentationWithCurrentSelection()
        {
            if (WorldMapSession.Current == null || lastSelectedCellIndex < 0) return;
            Refresh(WorldMapSession.Current, WorldMapSession.Progress, lastSelectedCellIndex,
                false, WorldMapProgressRules.GetSectBase(WorldMapSession.Progress) != null,
                true, PlayerManager.Instance?.playerData);
        }

        internal void RequestZoneCancellationConfirmation(int cellIndex)
        {
            pendingZoneCancellationCell = cellIndex;
            selectedInfoTab = 2;
            RefreshInfoTabVisuals();
            RefreshPresentationWithCurrentSelection();
        }

        internal void ClearZoneCancellationConfirmation()
        {
            pendingZoneCancellationCell = -1;
        }

        private static string PlacementLocationText(WorldMap map, int cellIndex)
        {
            if (map?.cells == null || cellIndex < 0 || cellIndex >= map.cells.Length)
                return "请观察山川地势，点击六角格选择宗门落点。";
            WorldCell cell = map.cells[cellIndex];
            MapRegionData region = map.regions?.FirstOrDefault(item => item != null &&
                string.Equals(item.regionId, cell.regionId, StringComparison.Ordinal));
            string placeName = region != null && !string.IsNullOrWhiteSpace(region.regionName)
                ? region.regionName
                : "无名之地";
            if (cell.internalPositionTag != MapInternalPositionTag.None)
                placeName += "·" + WorldMapRegionRules.PositionLabel(cell.internalPositionTag);
            string terrain = cell.landform == LandformType.Mountain && cell.isBuildable
                ? "山地台地"
                : WorldMapCellDetailsFormatter.LandformLabel(cell.landform);
            string environment = PlacementEnvironmentText(cell);
            return $"地点：{placeName}\n地貌：{terrain}/{WorldMapCellDetailsFormatter.BiomeLabel(cell.biome)}\n" +
                   $"环境：{environment}\n是否建立宗门：\n[确认]";
        }

        private static string PlacementEnvironmentText(WorldCell cell)
        {
            if (cell == null) return "荒无人烟";
            switch (cell.biome)
            {
                case BiomeType.TemperateForest: return "林木幽深";
                case BiomeType.Rainforest: return "雨林茂密";
                case BiomeType.Wetland: return "水泽弥漫";
                case BiomeType.Desert: return "黄沙千里";
                case BiomeType.Tundra: return "寒风凛冽";
                case BiomeType.Snowfield: return "冰雪覆盖";
                case BiomeType.Alpine: return "高山苍茫";
                case BiomeType.Coast: return "水岸相接";
                default:
                    if (cell.landform == LandformType.DeepWater ||
                        cell.landform == LandformType.ShallowWater)
                        return "水域辽阔";
                    if (cell.landform == LandformType.Mountain) return "山势险峻";
                    if (cell.landform == LandformType.Hill) return "丘陵起伏";
                    return "地势开阔";
            }
        }

        private static string LocationTypeLabel(LocationType type)
        {
            switch (type)
            {
                case LocationType.Village: return "村庄";
                case LocationType.Sect: return "宗门";
                case LocationType.ResourceNode: return "资源点";
                case LocationType.Ruins: return "遗迹";
                case LocationType.MonsterNest: return "妖兽巢穴";
                default: return "未知";
            }
        }

        private static string LocationStateLabel(LocationState state)
        {
            switch (state)
            {
                case LocationState.Active: return "正常";
                case LocationState.Inactive: return "关闭";
                case LocationState.Locked: return "封锁";
                default: return "未知";
            }
        }

        private static string MapSiteStateLabel(MapSiteState state)
        {
            switch (state)
            {
                case MapSiteState.Investigated: return "已调查";
                case MapSiteState.Developed: return "已开发";
                default: return "待处理";
            }
        }

        private static string InfluenceSummary(WorldMap map, WorldMapProgressState progress,
            int cellIndex)
        {
            if (progress == null) return "未知";
            WorldMapInfluenceRules.EnsureCurrent(map, progress);
            CellInfluenceRuntimeState state = WorldMapInfluenceRules.GetCellState(map, progress, cellIndex);
            return state.level == InfluenceLevel.Core ? "核心区域" :
                state.level == InfluenceLevel.Influence ? "影响区域" :
                state.level == InfluenceLevel.Outer ? "外缘区域" : "无影响";
        }

        private static string ClimateLabel(WorldCell cell)
        {
            if (cell == null) return "未知";
            if (cell.temperature < 0.32f) return "寒冷";
            if (cell.temperature < 0.45f) return "温凉";
            if (cell.temperature < 0.60f) return "温暖";
            if (cell.temperature < 0.75f) return "炎热";
            return "酷热";
        }

        private static string DangerLabel(WorldDangerLevel level)
        {
            switch (level)
            {
                case WorldDangerLevel.Low: return "低";
                case WorldDangerLevel.Medium: return "中";
                case WorldDangerLevel.High: return "高";
                default: return "低";
            }
        }

        private static string ThreatSummary(ActiveThreatState threat)
        {
            if (threat == null || string.IsNullOrEmpty(threat.threatId) ||
                threat.status == ExternalThreatStatus.None) return null;
            switch (threat.status)
            {
                case ExternalThreatStatus.Scheduled:
                    return $"青石兽潮（第 {threat.scheduledDay} 天来袭）";
                case ExternalThreatStatus.Active:
                    return $"青石兽潮（活跃，下次袭击第 {threat.nextRaidDay} 天）";
                case ExternalThreatStatus.Resolved:
                    return "青石兽潮（已平息）";
                default:
                    return "外部威胁";
            }
        }

        private static string VillageRelationLabel(int relation)
        {
            if (relation >= FoundingRules.VillageSupportRelation) return "信赖";
            if (relation >= FoundingRules.VillageFamiliarRelation) return "熟悉";
            return "陌生";
        }

        private void OnDestroy()
        {
            if (UIManager.Instance != null)
                UIManager.Instance.WindowStateChanged -= HandleWindowStateChanged;
            if (hudCanvas != null)
            {
                if (Application.isPlaying) Destroy(hudCanvas.gameObject);
                else DestroyImmediate(hudCanvas.gameObject);
            }
            hudCanvas = null;
            hudControls = null;
            selectionBlocker = null;
            ClearInfoDynamicItems();
        }

        private void HandleWindowStateChanged()
        {
            if (hudControls == null) return;
            bool returningToMap = !hudControls.gameObject.activeSelf && shouldShowMapControls && !UIManager.Instance.HasOpenScreens;
            hudControls.gameObject.SetActive(shouldShowMapControls && !UIManager.Instance.HasOpenScreens);
            if (returningToMap && !MountainOrders.IsMountain && lastSelectedCellIndex >= 0 &&
                WorldMapProgressRules.GetSectBase(WorldMapSession.Progress) != null)
                RefreshPresentationWithCurrentSelection();
        }
    }
}
