using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Cultivation4X.WorldMap;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using TMPro;

public sealed class GlobalUICoreTests
{
    private GameObject managerObject;
    private UIManager manager;

    [SetUp]
    public void SetUp()
    {
        UIManager.Instance = null;
        PlayerManager.Instance = null;
        NPCManager.Instance = null;
        MissionManager.Instance = null;
        TimeManager.Instance = null;
        WarehouseManager.Instance = null;
        typeof(EventManager).GetProperty("Instance").SetValue(null, null);
        typeof(SaveManager).GetProperty("Instance").SetValue(null, null);
        Cultivation4X.WorldMap.WorldMapSession.Clear();
        managerObject = new GameObject("UIManagerTest");
        manager = managerObject.AddComponent<UIManager>();
        UIManager.Instance = manager;
        manager.Configure(managerObject.transform, managerObject.transform, managerObject.transform,
            null, null, Array.Empty<UIWindowRegistration>());
    }

    [TearDown]
    public void TearDown()
    {
        if (managerObject != null) UnityEngine.Object.DestroyImmediate(managerObject);
        foreach (GameObject item in Resources.FindObjectsOfTypeAll<GameObject>()
                     .Where(item => item != null && item.name.StartsWith("UITest_", StringComparison.Ordinal)))
            UnityEngine.Object.DestroyImmediate(item);
        UIManager.Instance = null;
        PlayerManager.Instance = null;
        NPCManager.Instance = null;
        MissionManager.Instance = null;
        typeof(EventManager).GetProperty("Instance").SetValue(null, null);
    }

    [Test]
    public void ScreenStack_HidesAndRestoresPreviousScreen()
    {
        GameObject first = new GameObject("UITest_宗门管理", typeof(RectTransform));
        GameObject second = new GameObject("UITest_弟子中心", typeof(RectTransform));

        manager.OpenScreen(first);
        manager.OpenScreen(second);

        Assert.That(first.activeSelf, Is.False);
        Assert.That(second.activeSelf, Is.True);
        Assert.That(manager.HasOpenScreens, Is.True);

        manager.CloseTopWindow();
        Assert.That(first.activeSelf, Is.True);
        Assert.That(second.activeSelf, Is.False);

        manager.ReturnToWorldMap();
        Assert.That(first.activeSelf, Is.False);
        Assert.That(manager.HasOpenScreens, Is.False);
    }

    [Test]
    public void BlockedModal_IgnoresEscapeClose_ButForceCloseWorks()
    {
        GameObject modal = new GameObject("UITest_关键事件", typeof(RectTransform));
        manager.OpenPanel(modal, null, UIEscapePolicy.Blocked);

        manager.CloseTopWindow();
        Assert.That(modal.activeSelf, Is.True);
        Assert.That(manager.HasOpenModals, Is.True);

        manager.CloseAllPanels();
        Assert.That(modal.activeSelf, Is.False);
        Assert.That(manager.HasOpenModals, Is.False);
    }

    [Test]
    public void CloseCallback_IsInvokedExactlyOnce()
    {
        GameObject modal = new GameObject("UITest_日结", typeof(RectTransform));
        int count = 0;
        manager.OpenPanel(modal, () => count++);

        manager.ClosePanel(modal);
        manager.ClosePanel(modal);

        Assert.That(count, Is.EqualTo(1));
    }

    [Test]
    public void GlobalHud_InitialCharacterSetup_DoesNotCloseMandatoryFoundingPanel()
    {
        GameObject modal = new GameObject("UITest_立宗面板", typeof(RectTransform));
        manager.OpenPanel(modal);
        GameObject viewObject = new GameObject("UITest_GlobalHud");
        GlobalHudView view = viewObject.AddComponent<GlobalHudView>();
        typeof(GlobalHudView).GetField("manager",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            ?.SetValue(view, manager);
        System.Reflection.MethodInfo apply = typeof(GlobalHudView).GetMethod("ApplyFlowState",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

        apply?.Invoke(view, new object[] { GameFlowState.CharacterSetup });
        Assert.That(modal.activeSelf, Is.True, "首次角色创建路由不能关闭刚打开的强制立宗面板");

        apply?.Invoke(view, new object[] { GameFlowState.WorldMap });
        apply?.Invoke(view, new object[] { GameFlowState.CharacterSetup });
        Assert.That(modal.activeSelf, Is.False, "从世界地图离开时仍应清理旧窗口");
    }

    [Test]
    public void Overlay_DoesNotBlockOrEnterEscapeStack()
    {
        GameObject overlayPrefab = new GameObject("UITest_OverlayPrefab", typeof(RectTransform));
        manager.Configure(managerObject.transform, managerObject.transform, managerObject.transform,
            null, null, new[]
            {
                new UIWindowRegistration
                {
                    id = UIWindowId.DiscipleCenter,
                    title = "提示",
                    layer = UIWindowLayer.Overlay,
                    escapePolicy = UIEscapePolicy.Allowed,
                    blocksWorldInput = false,
                    cacheInstance = true,
                    prefab = overlayPrefab
                }
            });

        manager.OpenWindow(UIWindowId.DiscipleCenter);
        GameObject instance = managerObject.transform.Cast<Transform>()
            .Select(child => child.gameObject)
            .First(item => item.name == overlayPrefab.name && item != overlayPrefab);

        Assert.That(manager.HasBlockingWindow, Is.False);
        manager.CloseTopWindow();
        Assert.That(instance.activeSelf, Is.True);
        manager.CloseAllPanels();
        Assert.That(instance.activeSelf, Is.False);
    }

    [Test]
    public void UIRootPrefab_HasOneManagerAndValidThemeAndWindowPrefab()
    {
        GameObject root = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/Prefab/UI/UIRoot.prefab");
        Assert.That(root, Is.Not.Null);
        Assert.That(root.GetComponentsInChildren<UIManager>(true).Length, Is.EqualTo(1));

        SerializedObject serialized = new SerializedObject(root.GetComponent<UIManager>());
        Assert.That(serialized.FindProperty("theme").objectReferenceValue, Is.Not.Null);
        SerializedProperty registrations = serialized.FindProperty("windowRegistrations");
        Assert.That(registrations.arraySize, Is.EqualTo(3));
        for (int index = 0; index < registrations.arraySize; index++)
            Assert.That(registrations.GetArrayElementAtIndex(index).FindPropertyRelative("prefab").objectReferenceValue,
                Is.Not.Null);
        Assert.That(Enumerable.Range(0, registrations.arraySize)
            .Select(index => registrations.GetArrayElementAtIndex(index).FindPropertyRelative("id").enumValueIndex)
            .Distinct().Count(), Is.EqualTo(registrations.arraySize));

        SerializedObject hud = new SerializedObject(root.GetComponentInChildren<GlobalHudView>(true));
        Assert.That(hud.FindProperty("settlementButton").objectReferenceValue, Is.Not.Null);
        Assert.That(hud.FindProperty("endDayButton").objectReferenceValue, Is.Not.Null);
        Assert.That(hud.FindProperty("speed1Button").objectReferenceValue, Is.Not.Null);
        Assert.That(hud.FindProperty("speed2Button").objectReferenceValue, Is.Not.Null);
        Assert.That(hud.FindProperty("speed4Button").objectReferenceValue, Is.Not.Null);
    }

    [TestCase(1920f, 1080f)]
    [TestCase(1280f, 720f)]
    public void SectOrganizationBodyPrefab_UsesFullSizeScrollableContent(float width, float height)
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
            "Assets/Resources/Prefab/UI/SectOrganizationBody.prefab");
        Assert.That(prefab, Is.Not.Null);
        SectOrganizationBodyView prefabView = prefab.GetComponent<SectOrganizationBodyView>();
        Assert.That(prefabView, Is.Not.Null);
        Assert.That(prefabView.Content, Is.Not.Null);

        GameObject host = new GameObject("UITest_SectOrganizationHost", typeof(RectTransform));
        RectTransform hostRect = host.GetComponent<RectTransform>();
        hostRect.sizeDelta = new Vector2(width, height);
        GameObject instance = UnityEngine.Object.Instantiate(prefab, host.transform, false);
        instance.name = "UITest_SectOrganizationBody";
        Canvas.ForceUpdateCanvases();
        hostRect.ForceUpdateRectTransforms();

        RectTransform root = instance.GetComponent<RectTransform>();
        ScrollRect scroll = instance.GetComponentInChildren<ScrollRect>(true);
        Assert.That(scroll, Is.Not.Null);
        Assert.That(scroll.content, Is.SameAs(instance.GetComponent<SectOrganizationBodyView>().Content));
        Assert.That(root.rect.width, Is.EqualTo(width).Within(0.5f));
        Assert.That(root.rect.height, Is.EqualTo(height).Within(0.5f));
        Assert.That(scroll.GetComponent<RectTransform>().rect.width, Is.EqualTo(width).Within(0.5f));
        Assert.That(scroll.GetComponent<RectTransform>().rect.height, Is.EqualTo(height).Within(0.5f));
        Assert.That(instance.GetComponent<LayoutElement>().flexibleWidth, Is.EqualTo(1f));
        Assert.That(instance.GetComponent<LayoutElement>().flexibleHeight, Is.EqualTo(1f));
    }

    [Test]
    public void SectManagerUsesSixCompactPublicTabs()
    {
        foreach (SectWorldInterface existing in Resources.FindObjectsOfTypeAll<SectWorldInterface>())
            UnityEngine.Object.DestroyImmediate(existing.gameObject);

        GameObject playerObject = new GameObject("UITest_SectPlayer", typeof(PlayerManager));
        PlayerManager player = playerObject.GetComponent<PlayerManager>();
        PlayerManager.Instance = player;
        player.playerData.sectName = "测试宗";
        player.playerData.founding = new FoundingState
        {
            initialized = true,
            sectCreated = true,
            completed = true,
            stage = FoundingStage.Completed
        };
        GameObject interfaceObject = new GameObject("UITest_SectWorldInterface", typeof(SectWorldInterface));
        SectWorldInterface sectInterface = interfaceObject.GetComponent<SectWorldInterface>();
        InvokePrivateAwake(sectInterface);
        sectInterface.OpenSectLayout();

        RectTransform tabs = FindChild(interfaceObject.transform, "SectManagerTabs").GetComponent<RectTransform>();
        HorizontalLayoutGroup layout = tabs.GetComponent<HorizontalLayoutGroup>();
        Assert.That(tabs.childCount, Is.EqualTo(6));
        Assert.That(layout.childForceExpandWidth, Is.False);
        Assert.That(layout.childControlWidth, Is.True);
        foreach (Transform child in tabs)
        {
            LayoutElement size = child.GetComponent<LayoutElement>();
            Assert.That(size.preferredWidth, Is.EqualTo(UIComponentStyles.CompactTabButtonWidth).Within(0.5f));
            Assert.That(size.preferredHeight, Is.EqualTo(UIComponentStyles.CompactTabBarHeight).Within(0.5f));
        }
    }

    [TestCase(1920f, 1080f)]
    [TestCase(1280f, 720f)]
    public void DevelopmentGoals_RenderActualResultsAndAllEntrancesRemainReachable(float width, float height)
    {
        foreach (SectWorldInterface existing in Resources.FindObjectsOfTypeAll<SectWorldInterface>())
            UnityEngine.Object.DestroyImmediate(existing.gameObject);
        PlayerManager player = new GameObject("UITest_GoalsPlayer", typeof(PlayerManager)).GetComponent<PlayerManager>();
        PlayerManager.Instance = player;
        NPCManager npcs = new GameObject("UITest_GoalsNpcs", typeof(NPCManager)).GetComponent<NPCManager>();
        NPCManager.Instance = npcs;
        player.InitializeNewFoundingGame(832);
        Assert.IsTrue(player.ConfirmFounderSelection(player.playerData.founding.candidates.Take(3).Select(item => item.candidateId), out string reason), reason);
        Assert.IsTrue(player.SelectFoundingTechnique("qingmu", out reason), reason);
        Assert.IsTrue(player.ConfirmSectFounding("目标宗", out reason), reason);
        Assert.IsTrue(player.ConfirmWorldSite(Cultivation4X.WorldMap.WorldMapSession.Current.cells.First(cell => cell.isBuildable).index, out reason), reason);
        player.playerData.availableFacilities.Clear();
        GameObject obj = new GameObject("UITest_DevelopmentGoals", typeof(SectWorldInterface));
        SectWorldInterface view = obj.GetComponent<SectWorldInterface>();
        InvokePrivateAwake(view);
        Canvas canvas = obj.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        RectTransform root = obj.GetComponent<RectTransform>();
        root.sizeDelta = new Vector2(width, height);
        view.OpenSectLayout();
        RectTransform panel = FindChild(root, "SectLayout").GetComponent<RectTransform>();
        LayoutRebuilder.ForceRebuildLayoutImmediate(panel);
        Canvas.ForceUpdateCanvases();
        LayoutRebuilder.ForceRebuildLayoutImmediate(panel);
        ScrollRect scroll = panel.GetComponentInChildren<ScrollRect>();
        Assert.That(scroll, Is.Not.Null);
        Assert.That(scroll.viewport.rect.height, Is.GreaterThan(200));
        Button[] actions = scroll.content.GetComponentsInChildren<Button>().Take(6).ToArray();
        Assert.That(actions.Length, Is.EqualTo(6));
        Assert.That(actions.All(button => button.gameObject.activeInHierarchy && button.interactable), Is.True);
        foreach (Button button in actions)
        {
            RectTransform rect = button.GetComponent<RectTransform>();
            Bounds bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(scroll.content, rect);
            Assert.That(rect.rect.height, Is.EqualTo(40f).Within(0.5f));
            Assert.That(bounds.min.x, Is.GreaterThanOrEqualTo(scroll.content.rect.xMin - 0.5f));
            Assert.That(bounds.max.x, Is.LessThanOrEqualTo(scroll.content.rect.xMax + 0.5f));
        }
        Bounds targetInContent = RectTransformUtility.CalculateRelativeRectTransformBounds(scroll.content, actions.Last().transform);
        float targetOffset = scroll.content.rect.yMax - targetInContent.center.y - scroll.viewport.rect.height / 2f;
        float scrollRange = scroll.content.rect.height - scroll.viewport.rect.height;
        scroll.verticalNormalizedPosition = 1f - Mathf.Clamp01(targetOffset / scrollRange);
        Canvas.ForceUpdateCanvases();
        Bounds last = RectTransformUtility.CalculateRelativeRectTransformBounds(scroll.viewport, actions.Last().transform);
        Assert.That(last.min.y, Is.GreaterThanOrEqualTo(scroll.viewport.rect.yMin - 1f), "目标入口可以滚动至完整可见");
        Assert.That(last.max.y, Is.LessThanOrEqualTo(scroll.viewport.rect.yMax + 1f));
        string pending = string.Join("\n", scroll.content.GetComponentsInChildren<TMP_Text>().Select(text => text.text));
        Assert.That(pending, Does.Contain("材料入库后完成").And.Contain("培养用于行动").And.Contain("村庄威胁"));
        WarehouseManager.Instance = new GameObject("UITest_GoalWarehouse", typeof(WarehouseManager)).GetComponent<WarehouseManager>();
        MissionManager missions = new GameObject("UITest_GoalMissions", typeof(MissionManager)).GetComponent<MissionManager>();
        MissionManager.Instance = missions;
        missions.LoadMissionsFromJson();
        GameObject missionObject = new GameObject("UITest_GoalMissionPanel", typeof(RectTransform));
        missionObject.SetActive(false);
        MissionPanel missionView = missionObject.AddComponent<MissionPanel>();
        missionView.npcNameText = RuntimeUIFactory.Text(missionObject.transform, "", 16, 30);
        SerializedObject missionSerialized = new SerializedObject(missionView);
        missionSerialized.FindProperty("missionPanel").objectReferenceValue = missionObject;
        missionSerialized.ApplyModifiedPropertiesWithoutUndo();
        actions[2].onClick.Invoke();
        Assert.That(missionObject.activeInHierarchy, Is.True);
        string repairPage = string.Join("\n", missionObject.GetComponentsInChildren<TMP_Text>().Select(text => text.text));
        Assert.That(repairPage, Does.Contain(missions.GetMissionData("founding_repair_spirit_array").name),
            "修复目标必须实际进入已有修复列表，不能进入没有Mission引用的宗门门面空列表");
        Assert.IsTrue(missionView.OpenLocationMissions(Cultivation4X.WorldMap.WorldMapSession.Current
            .GetLocation(Cultivation4X.WorldMap.WorldLocationRules.StarterVillageId)));
        Assert.That(FindChild(missionObject.transform, "AwaitingRewards").gameObject.activeInHierarchy, Is.True,
            "地点任务模式也必须显示待领奖和待选择入口");
        manager.ClosePanel(missionObject);

        player.playerData.founding.completed = true;
        player.playerData.founding.stage = FoundingStage.Completed;
        player.playerData.founding.firstLaborDeliveryDay = 18;
        player.playerData.founding.firstGrowthAppliedDay = 23;
        player.playerData.founding.externalThreat.status = ExternalThreatStatus.Resolved;
        typeof(SectWorldInterface).GetMethod("MarkOverviewDirty", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(view, null);
        typeof(SectWorldInterface).GetMethod("LateUpdate", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(view, null);
        string completed = string.Join("\n", panel.GetComponentsInChildren<TMP_Text>().Select(text => text.text));
        Assert.That(completed, Does.Contain("在青石村立足 · 已完成").And.Contain("第18日").And.Contain("第23日").And.Contain("已提前预防"));
        MissionManager.Instance = null;
    }

    [TestCase(1920f, 1080f)]
    [TestCase(1280f, 720f)]
    public void FunctionalZonePage_RefreshesAfterRealDailyDutyCrossesAStage(float width, float height)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        foreach (SectWorldInterface existing in Resources.FindObjectsOfTypeAll<SectWorldInterface>())
            UnityEngine.Object.DestroyImmediate(existing.gameObject);
        ItemDatabase.Instance = null;
        typeof(DiscipleDecisionManager).GetProperty("Instance").SetValue(null, null);
        Assert.IsNull(SaveManager.Instance, "界面回归不得写入玩家存档");

        PlayerManager player = new GameObject("UITest_ZonePlayer").AddComponent<PlayerManager>();
        PlayerManager.Instance = player;
        player.playerData = new PlayerData { sectName = "宗务刷新测试宗" };
        TimeManager time = new GameObject("UITest_ZoneTime").AddComponent<TimeManager>();
        TimeManager.Instance = time;
        time.ResetForNewGame();
        WarehouseManager warehouse = new GameObject("UITest_ZoneWarehouse").AddComponent<WarehouseManager>();
        WarehouseManager.Instance = warehouse;
        warehouse.warehouseData = new WarehouseData { items = new List<ItemStack>() };
        NPCManager npcs = new GameObject("UITest_ZoneNpcs").AddComponent<NPCManager>();
        NPCManager.Instance = npcs;
        npcs.RestoreCharacters(new[]
        {
            new CharacterState
            {
                characterId = "ui_zone_worker", displayName = "药圃弟子", hasGeneratedProfile = true,
                health = HealthState.Healthy, realm = CultivationRealm.QiRefining, realmLayer = 1,
                spiritRoot = new SpiritRootData(), basePhysique = 12
            }
        });
        NPCData generatedData = npcs.GetAllNPC().Single().Data;
        SectWorldInterface view = null;
        try
        {
            var map = new WorldMap
            {
                width = 1, height = 1,
                cells = new[]
                {
                    new WorldCell
                    {
                        index = 0, coord = new HexCoord(0, 0), isBuildable = true,
                        landform = LandformType.Plain, biome = BiomeType.TemperateForest, moisture = 0.4f
                    }
                },
                locations = new Dictionary<string, WorldLocation>()
            };
            var progress = new WorldMapProgressState { isInfluenceDirty = false };
            progress.exploredCellIndices.Add(0);
            progress.cellInfluences.Add(new CellInfluenceState
            {
                cellIndex = 0, value = 60, level = InfluenceLevel.Influence,
                controllerSectId = WorldMapProgressRules.PlayerSectOwnerId
            });
            WorldMapSession.Set(map, progress);
            Assert.IsTrue(SectFunctionalZoneRules.TryPlan(map, progress, 0, "herb_qingling_zone",
                out SectFunctionalZoneState zone, out string reason), reason);
            MonthlyPlanTemplate plan = MonthlyPlanRules.CreateTemplate("真实宗务");
            Assert.IsNotNull(plan);
            MonthlyPlanRules.Fill(plan, MonthlyActivityType.SectDuty);
            Assert.IsTrue(MonthlyPlanRules.BindDisciple(plan.id, "ui_zone_worker"));

            for (int day = 0; day < 7; day++) time.AdvanceOneDayForTesting();
            Assert.That(time.CurrentDay, Is.EqualTo(7));
            Assert.That(time.HasSettlementFailed, Is.False);
            Assert.That(zone.stage, Is.EqualTo(FunctionalZoneStage.Planned));
            Assert.That(zone.phaseProgress, Is.EqualTo(7f));

            view = new GameObject("UITest_ZoneInterface").AddComponent<SectWorldInterface>();
            if (view.GetComponent<Canvas>() == null) InvokePrivateAwake(view);
            // EditMode 显式执行生命周期；通知仍由真实日结发出。
            typeof(SectWorldInterface).GetMethod("OnEnable", flags)?.Invoke(view, null);
            typeof(SectWorldInterface).GetMethod("Start", flags)?.Invoke(view, null);
            view.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
            RectTransform root = view.GetComponent<RectTransform>();
            root.sizeDelta = new Vector2(width, height);
            view.OpenSectLayout();
            ((List<Button>)typeof(SectWorldInterface).GetField("sectManagerTabButtons", flags)
                .GetValue(view))[2].onClick.Invoke();
            RectTransform panel = FindChild(root, "SectLayout").GetComponent<RectTransform>();
            LayoutRebuilder.ForceRebuildLayoutImmediate(panel);
            Canvas.ForceUpdateCanvases();
            string before = string.Join("\n", panel.GetComponentsInChildren<TMP_Text>().Select(text => text.text));
            Assert.That(before, Does.Contain("待开垦").And.Contain("经营 7.0/8"));

            Assert.IsNull(SaveManager.Instance);
            time.AdvanceOneDayForTesting();
            Assert.That(time.CurrentDay, Is.EqualTo(8));
            Assert.That(time.HasSettlementFailed, Is.False);
            Assert.That(zone.stage, Is.EqualTo(FunctionalZoneStage.Developing));
            Assert.That(zone.phaseProgress, Is.Zero);
            DiscipleDayResult execution = time.UnreadDaySettlement.discipleResults.Single();
            Assert.That(execution.actualActivity, Is.EqualTo(DiscipleActivityKind.SectDuty));
            Assert.That(execution.executed, Is.True);
            Assert.That(execution.targetId, Is.EqualTo(zone.zoneId));

            typeof(SectWorldInterface).GetMethod("LateUpdate", flags).Invoke(view, null);
            LayoutRebuilder.ForceRebuildLayoutImmediate(panel);
            Canvas.ForceUpdateCanvases();
            string after = string.Join("\n", panel.GetComponentsInChildren<TMP_Text>().Select(text => text.text));
            Assert.That(after, Does.Contain("试种地").And.Contain("经营 0.0/10"),
                "持续打开的功能区页应在真实日结完成后的帧调度中显示新阶段");
            Assert.That(after, Does.Not.Contain("经营 7.0/8"));
            Assert.That(zone.phaseProgress, Is.Zero, "界面刷新不能额外执行宗务");
            Assert.That(warehouse.GetItemCount("herb_qingling"), Is.Zero);

            for (int day = 0; day < 10; day++) time.AdvanceOneDayForTesting();
            typeof(SectWorldInterface).GetMethod("LateUpdate", flags).Invoke(view, null);
            Assert.That(zone.stage, Is.EqualTo(FunctionalZoneStage.Operational));
            Assert.That(string.Join("\n", panel.GetComponentsInChildren<TMP_Text>().Select(text => text.text)),
                Does.Contain("照料 0.0/4"));
            for (int day = 0; day < 4; day++) time.AdvanceOneDayForTesting();
            typeof(SectWorldInterface).GetMethod("LateUpdate", flags).Invoke(view, null);
            Assert.That(string.Join("\n", panel.GetComponentsInChildren<TMP_Text>().Select(text => text.text)),
                Does.Contain("照料 4.0/4"));
            Assert.That(warehouse.GetItemCount("herb_qingling"), Is.Zero);
            time.AdvanceOneDayForTesting();
            typeof(SectWorldInterface).GetMethod("LateUpdate", flags).Invoke(view, null);
            Assert.That(time.CurrentDay, Is.EqualTo(23));
            Assert.That(time.UnreadDaySettlement.discipleResults.Single().actionId, Is.EqualTo("sect_harvest_herbs"));
            Assert.That(time.UnreadDaySettlement.itemChanges.Single(change => change.itemId == "herb_qingling").countChange,
                Is.EqualTo(1));
            Assert.That(string.Join("\n", panel.GetComponentsInChildren<TMP_Text>().Select(text => text.text)),
                Does.Contain("照料 0.0/4"));
            typeof(SectWorldInterface).GetMethod("LateUpdate", flags).Invoke(view, null);
            Assert.That(zone.harvestProgress, Is.Zero);
            Assert.That(warehouse.GetItemCount("herb_qingling"), Is.EqualTo(1), "空闲帧不能重复采收");
        }
        finally
        {
            if (view != null) UnityEngine.Object.DestroyImmediate(view.gameObject);
            if (generatedData != null) UnityEngine.Object.DestroyImmediate(generatedData);
            TimeManager.Instance = null;
            WarehouseManager.Instance = null;
            ItemDatabase.Instance = null;
            WorldMapSession.Clear();
        }
    }

    [Test]
    public void SectRefresh_CoalescesBusinessNotificationsAndWaitsForTheDayLock()
    {
        using (var scene = new SectRefreshScenario(1280f, 720f))
        {
            SectFunctionalZoneState zone = scene.Plan(0);
            scene.Show(2);
            RectTransform previous = scene.Scroll.content;
            bool locked = false;
            bool unchangedInCallback = false;
            int notifications = 0;
            Action<int> observe = _ =>
            {
                notifications++;
                locked = scene.Time.IsAdvancingDay;
                SectInvoke(scene.View, "LateUpdate");
                unchangedInCallback = ReferenceEquals(previous, scene.Scroll.content);
            };
            scene.Time.OnDayPassed += observe;
            try { scene.Advance(); }
            finally { scene.Time.OnDayPassed -= observe; }
            // 通知逐订阅者隔离异常，因此所有断言都在回调外执行。
            Assert.That(notifications, Is.EqualTo(1));
            Assert.That(locked, Is.True);
            Assert.That(unchangedInCallback, Is.True, "日结通知仍在锁内，不能重建界面");
            Assert.IsTrue(scene.Warehouse.TryAddItem(FacilityRules.BasicMaterialId, 1));
            scene.Player.SetFacilityAvailableForStory(FacilityType.AlchemyRoom, false);
            Assert.That(scene.Scroll.content, Is.SameAs(previous), "多个真实通知只安排刷新");
            scene.Frame();
            RectTransform refreshed = scene.Scroll.content;
            Assert.That(refreshed, Is.Not.SameAs(previous));
            Assert.That(scene.Text, Does.Contain("经营 1.0/8"));
            Assert.That(scene.Button("炼丹房（炼制丹药）").interactable, Is.False);
            scene.Frame();
            Assert.That(scene.Scroll.content, Is.SameAs(refreshed), "处理后的空闲帧不应持续重建");
            Assert.That(zone.phaseProgress, Is.EqualTo(1f));
            Assert.That(scene.Warehouse.GetItemCount(FacilityRules.BasicMaterialId), Is.EqualTo(1));
        }
    }

    [TestCase(1920f, 1080f)]
    [TestCase(1280f, 720f)]
    public void FunctionalZonePage_MapCommandsPreservePixelPositionAndLongListWheelReachability(float width, float height)
    {
        using (var scene = new SectRefreshScenario(width, height))
        {
            for (int cell = 0; cell < 20; cell++) scene.Plan(cell);
            Assert.IsTrue(SectOrganizationRules.TryCreate(scene.Player.playerData, "归元堂",
                out SectDepartmentState department, out string reason), reason);
            Assert.IsTrue(SectOrganizationRules.TryAssignZone(scene.Player.playerData, scene.Progress,
                department.departmentId, scene.Progress.functionalZones[1].zoneId, out reason), reason);
            scene.Show(2);
            Assert.That(scene.Text, Does.Contain("负责：归元堂"));
            Assert.That(scene.Scroll.content.rect.height - scene.Scroll.viewport.rect.height, Is.GreaterThan(500f));
            float beforeWheel = SectScrollOffset(scene.Scroll);
            scene.Scroll.OnScroll(new PointerEventData(scene.Events) { scrollDelta = new Vector2(0f, -1f) });
            Canvas.ForceUpdateCanvases();
            Assert.That(SectScrollOffset(scene.Scroll) - beforeWheel, Is.EqualTo(30f).Within(1f),
                "真实滚轮事件应产生可用位移，不能只有约1像素");
            SectWheelToBottom(scene.Scroll, scene.Events);
            SectAssertReachable(scene.Scroll, scene.Scroll.content.GetComponentsInChildren<Button>().Last());
            float oldOffset = SectScrollOffset(scene.Scroll);
            RectTransform oldContent = scene.Scroll.content;

            scene.PlanFromMap(20, "herb_guiyuan_zone");
            Assert.That(scene.Progress.functionalZones, Has.Count.EqualTo(21));
            Assert.That(scene.Scroll.content, Is.SameAs(oldContent));
            Assert.That(SectField<bool>(scene.View, "overviewDirty"), Is.True,
                "真实地图提交必须通知仍订阅中的宗门窗口，不能仅靠恢复可见时刷新");
            scene.RestoreSectScreen();
            scene.Frame();
            Assert.That(scene.Text, Does.Contain("归元青芽药圃（20,0）"));
            Assert.That(SectScrollOffset(scene.Scroll), Is.EqualTo(oldOffset).Within(1f),
                "内容增长时保留顶部像素偏移，不按旧百分比跳动");
            SectWheelToBottom(scene.Scroll, scene.Events);
            SectAssertReachable(scene.Scroll, scene.Scroll.content.GetComponentsInChildren<Button>().Last());

            oldContent = scene.Scroll.content;
            scene.BeginMapCancellation(20);
            Assert.That(scene.Progress.functionalZones, Has.Count.EqualTo(21));
            Assert.That(SectField<bool>(scene.View, "overviewDirty"), Is.False);
            scene.Frame();
            Assert.That(scene.Scroll.content, Is.SameAs(oldContent), "第一次撤销仅打开地图确认");
            scene.ConfirmMapCancellation(20);
            Assert.That(scene.Progress.functionalZones, Has.Count.EqualTo(20));
            Assert.That(SectField<bool>(scene.View, "overviewDirty"), Is.True);
            scene.RestoreSectScreen();
            scene.Frame();
            Assert.That(scene.Text, Does.Not.Contain("归元青芽药圃（20,0）"));
            float maximumOffset = scene.Scroll.content.rect.height - scene.Scroll.viewport.rect.height;
            Assert.That(SectScrollOffset(scene.Scroll), Is.EqualTo(maximumOffset).Within(1f),
                "内容缩短后位置应限制在有效底部");
            SectAssertReachable(scene.Scroll, scene.Scroll.content.GetComponentsInChildren<Button>().Last());
            Assert.That(scene.Progress.functionalZones.All(zone => zone.phaseProgress == 0f), Is.True);
            Assert.That(scene.Warehouse.GetItemCount("herb_qingling"), Is.Zero);
        }
    }

    [TestCase(1920f, 1080f)]
    [TestCase(1280f, 720f)]
    public void DepartmentPage_DailyNotificationsKeepDraftFocusDeletionConfirmationAndScroll(float width, float height)
    {
        using (var scene = new SectRefreshScenario(width, height))
        {
            for (int cell = 0; cell < 12; cell++) scene.Plan(cell);
            Assert.IsTrue(SectOrganizationRules.TryCreate(scene.Player.playerData, "百草堂", out _, out string reason), reason);
            Assert.IsTrue(SectOrganizationRules.TryCreate(scene.Player.playerData, "归元堂", out SectDepartmentState second, out reason), reason);
            scene.Show(3);
            scene.Scroll.content.GetComponentsInChildren<Button>()
                .Last(button => SectLabel(button) == "删除部门").onClick.Invoke();
            scene.Rebuild();
            Button confirm = scene.Button("确认删除部门（区域将解除绑定）");
            TMP_InputField input = scene.Scroll.content.GetComponentsInChildren<TMP_InputField>().Last();
            input.text = "未保存的归元堂";
            input.caretBlinkRate = 0f;
            scene.Events.SetSelectedGameObject(input.gameObject);
            input.ActivateInputField();
            SectInvoke(input, "LateUpdate");
            Assert.That(input.isFocused, Is.True, "夹具必须实际激活输入焦点");
            input.selectionStringAnchorPosition = 2;
            input.selectionStringFocusPosition = 5;
            int anchor = input.selectionStringAnchorPosition;
            int focus = input.selectionStringFocusPosition;
            SectWheelToBottom(scene.Scroll, scene.Events);
            SectAssertReachable(scene.Scroll, confirm);
            SectAssertReachable(scene.Scroll, scene.Scroll.content.GetComponentsInChildren<Button>().Last());
            float offset = SectScrollOffset(scene.Scroll);
            RectTransform content = scene.Scroll.content;

            scene.Advance();
            Assert.IsTrue(scene.Warehouse.TryAddItem(FacilityRules.BasicMaterialId, 1));
            scene.Player.SetFacilityAvailableForStory(FacilityType.AlchemyRoom, false);
            scene.Frame();
            scene.Frame();
            Assert.That(scene.Scroll.content, Is.SameAs(content));
            Assert.That(scene.Scroll.content.GetComponentsInChildren<TMP_InputField>().Last(), Is.SameAs(input));
            Assert.That(input.text, Is.EqualTo("未保存的归元堂"));
            Assert.That(second.name, Is.EqualTo("归元堂"), "后台通知不能提交草稿");
            Assert.That(scene.Events.currentSelectedGameObject, Is.SameAs(input.gameObject));
            Assert.That(input.isFocused, Is.True);
            Assert.That(input.selectionStringAnchorPosition, Is.EqualTo(anchor));
            Assert.That(input.selectionStringFocusPosition, Is.EqualTo(focus));
            Assert.That(scene.Button("确认删除部门（区域将解除绑定）"), Is.SameAs(confirm));
            Assert.That(SectScrollOffset(scene.Scroll), Is.EqualTo(offset).Within(0.5f));
            Assert.That(scene.Player.playerData.departments, Has.Count.EqualTo(2));
        }
    }

    [TestCase(0)]
    [TestCase(2)]
    public void SectPage_HiddenByAnotherScreenRestoresLatestStateWithoutResettingPosition(int tab)
    {
        using (var scene = new SectRefreshScenario(1280f, 720f))
        {
            for (int cell = 0; cell < 12; cell++) scene.Plan(cell);
            scene.Show(tab);
            float range = scene.Scroll.content.rect.height - scene.Scroll.viewport.rect.height;
            Assert.That(range, Is.GreaterThan(100f));
            scene.Scroll.verticalNormalizedPosition = 1f - 100f / range;
            Canvas.ForceUpdateCanvases();
            RectTransform content = scene.Scroll.content;
            GameObject cover = scene.NewObject("Cover", typeof(RectTransform));
            manager.OpenScreen(cover);
            Assert.That(scene.Panel.gameObject.activeInHierarchy, Is.False);
            Assert.That(scene.View.isActiveAndEnabled, Is.True, "隐藏子面板不会重新触发宿主OnEnable");
            scene.Frame();
            scene.Advance();
            Assert.IsTrue(scene.Warehouse.TryAddItem(FacilityRules.BasicMaterialId, 3));
            scene.Frame();
            Assert.That(scene.Scroll.content, Is.SameAs(content), "隐藏内容不应重建");
            manager.CloseTopWindow();
            Assert.That(scene.Panel.gameObject.activeInHierarchy, Is.True);
            scene.Frame();
            Assert.That(scene.Scroll.content, Is.Not.SameAs(content));
            Assert.That(SectField<int>(scene.View, "sectManagerTabIndex"), Is.EqualTo(tab));
            Assert.That(SectScrollOffset(scene.Scroll), Is.EqualTo(100f).Within(1f));
            Assert.That(scene.Text, Does.Contain(tab == 0 ? "基础材料：3" : "经营 1.0/8"));
            content = scene.Scroll.content;
            scene.Frame();
            Assert.That(scene.Scroll.content, Is.SameAs(content));
        }
    }

    [Test]
    public void SectPage_LifecycleRebindsActualSourcesOnceAndRemovesDestroyedListeners()
    {
        using (var scene = new SectRefreshScenario(1280f, 720f))
        {
            scene.Plan(0);
            scene.Show(2);
            for (int open = 0; open < 3; open++)
            {
                manager.ReturnToWorldMap();
                scene.Frame();
                scene.Show(2);
            }
            scene.AssertSubscriptions(1);
            TimeManager previousTime = scene.Time;
            WarehouseManager previousWarehouse = scene.Warehouse;
            PlayerManager previousPlayer = scene.Player;
            RectTransform content = scene.Scroll.content;
            scene.View.enabled = false;
            SectInvoke(scene.View, "OnDisable");
            scene.AssertSubscriptions(0);
            Assert.IsTrue(previousWarehouse.TryAddItem(FacilityRules.BasicMaterialId, 1));
            Assert.That(scene.Scroll.content, Is.SameAs(content));

            // 新来源尚未准备时先启用，随后由正常帧调度绑定实际新实例。
            TimeManager.Instance = null;
            WarehouseManager.Instance = null;
            PlayerManager.Instance = null;
            scene.View.enabled = true;
            SectInvoke(scene.View, "OnEnable");
            scene.Time = scene.Add<TimeManager>("ReplacementTime");
            TimeManager.Instance = scene.Time;
            scene.Time.ResetForNewGame();
            scene.Warehouse = scene.Add<WarehouseManager>("ReplacementWarehouse");
            WarehouseManager.Instance = scene.Warehouse;
            scene.Warehouse.warehouseData = new WarehouseData { items = new List<ItemStack>() };
            scene.Player = scene.Add<PlayerManager>("ReplacementPlayer");
            PlayerManager.Instance = scene.Player;
            scene.Player.playerData = previousPlayer.playerData;
            scene.Player.SetFacilityAvailableForStory(FacilityType.AlchemyRoom, false);
            scene.Frame();
            scene.AssertSubscriptions(1);
            Assert.That(SectHandlerCount(previousTime, "OnDayPassed", scene.View), Is.Zero);
            Assert.That(SectHandlerCount(previousWarehouse, "OnInventoryChanged", scene.View), Is.Zero);
            Assert.That(SectHandlerCount(previousPlayer, "OnFoundingChanged", scene.View), Is.Zero);
            Assert.That(scene.Button("炼丹房（炼制丹药）").interactable, Is.False);
            content = scene.Scroll.content;
            Assert.IsTrue(previousWarehouse.TryAddItem(FacilityRules.BasicMaterialId, 1));
            scene.Frame();
            Assert.That(scene.Scroll.content, Is.SameAs(content), "旧来源不得继续通知已切换的界面");
            scene.Player.SetFacilityAvailableForStory(FacilityType.AlchemyRoom);
            scene.Frame();
            Assert.That(scene.Button("炼丹房（炼制丹药）").interactable, Is.True);

            SectWorldInterface destroyed = scene.View;
            scene.DestroyView();
            Assert.That(SectHandlerCount(scene.Time, "OnDayPassed", destroyed), Is.Zero);
            Assert.That(SectHandlerCount(scene.Warehouse, "OnInventoryChanged", destroyed), Is.Zero);
            Assert.That(SectHandlerCount(scene.Player, "OnFoundingChanged", destroyed), Is.Zero);
            Assert.That(SectHandlerCount(typeof(WorldMapSession), "ProgressChanged", destroyed), Is.Zero);
            Assert.DoesNotThrow(() =>
            {
                scene.Warehouse.TryAddItem(FacilityRules.BasicMaterialId, 1);
                scene.Player.SetFacilityAvailableForStory(FacilityType.AlchemyRoom, false);
                scene.Time.AdvanceOneDayForTesting();
            });
            Assert.That(scene.Time.CurrentDay, Is.EqualTo(1));
        }
    }

    [TestCase(1920f, 1080f)]
    [TestCase(1280f, 720f)]
    public void WorldTimeHud_ControlsFitAtReferenceSizes(float width, float height)
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/Prefab/UI/UIRoot.prefab");
        GameObject instance = UnityEngine.Object.Instantiate(prefab);
        instance.name = $"UITest_WorldTimeHud_{width}x{height}";
        RectTransform canvas = FindChild(instance.transform, "GlobalHudCanvas").GetComponent<RectTransform>();
        canvas.anchorMin = canvas.anchorMax = new Vector2(0.5f, 0.5f);
        canvas.sizeDelta = new Vector2(width, height);
        RectTransform top = FindChild(instance.transform, "TopBar").GetComponent<RectTransform>();

        Canvas.ForceUpdateCanvases();
        LayoutRebuilder.ForceRebuildLayoutImmediate(top);
        Canvas.ForceUpdateCanvases();
        LayoutRebuilder.ForceRebuildLayoutImmediate(top);

        RectTransform action = FindChild(top, "ActionGroup").GetComponent<RectTransform>();
        Button[] controls = action.GetComponentsInChildren<Button>(true);
        Assert.That(controls.Length, Is.EqualTo(5));
        foreach (Button control in controls)
        {
            Assert.That(control.GetComponent<RectTransform>().rect.width, Is.GreaterThanOrEqualTo(47.5f));
            Assert.That(control.GetComponentInChildren<TMP_Text>(true).text, Is.Not.Empty);
        }
        Bounds actionBounds = RectTransformUtility.CalculateRelativeRectTransformBounds(top, action);
        Assert.That(actionBounds.max.x, Is.LessThanOrEqualTo(top.rect.xMax + 0.5f));
        Assert.That(actionBounds.min.x, Is.GreaterThanOrEqualTo(top.rect.xMin - 0.5f));
        TMP_Text day = FindChild(top, "ProgressGroup").GetComponentsInChildren<TMP_Text>(true)
            .First(text => text.text.Contains("年"));
        Assert.That(day.rectTransform.rect.width, Is.GreaterThanOrEqualTo(157.5f));
    }

    [Test]
    public void DiscipleCenterPrefab_HasListItemReferenceAndRendersThreeRows()
    {
        GameObject centerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(
            "Assets/UI/Prefabs/Disciple/DiscipleCenter.prefab");
        GameObject listPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(
            "Assets/UI/Prefabs/Disciple/DiscipleListItem.prefab");
        Assert.That(centerPrefab, Is.Not.Null);
        Assert.That(listPrefab, Is.Not.Null);
        Assert.That(listPrefab.GetComponent<DiscipleListItemView>(), Is.Not.Null);

        DiscipleCenterView prefabView = centerPrefab.GetComponent<DiscipleCenterView>();
        SerializedObject prefabSerialized = new SerializedObject(prefabView);
        Assert.That(prefabSerialized.FindProperty("listItemPrefab").objectReferenceValue, Is.Not.Null);

        GameObject instance = UnityEngine.Object.Instantiate(centerPrefab);
        instance.name = "UITest_DiscipleCenter";
        DiscipleCenterView view = instance.GetComponent<DiscipleCenterView>();
        SerializedObject serialized = new SerializedObject(view);
        RectTransform content = serialized.FindProperty("listContent").objectReferenceValue as RectTransform;
        DiscipleCenterSnapshot snapshot = new DiscipleCenterSnapshot { selectedCharacterId = "disciple_2" };
        snapshot.mainTechniqueName = "青木长生诀";
        snapshot.techniqueStage = "初学";
        snapshot.techniqueUnderstanding = 14f;
        for (int index = 1; index <= 3; index++)
        {
            snapshot.disciples.Add(new DiscipleListItemSnapshot
            {
                characterId = $"disciple_{index}",
                name = $"弟子{index}",
                realm = "炼气1层",
                state = "空闲",
                naqiProgress = index * 10f
            });
        }

        view.Render(snapshot);

        Assert.That(content, Is.Not.Null);
        Assert.That(content.childCount, Is.EqualTo(3));
        TMP_Text masteryText = serialized.FindProperty("masteryText").objectReferenceValue as TMP_Text;
        Assert.That(masteryText.text, Is.EqualTo("初学 · 14.0%"));
        Assert.That(masteryText.GetComponent<LayoutElement>().preferredWidth, Is.EqualTo(100f));
        TMP_Text mentalText = serialized.FindProperty("mentalText").objectReferenceValue as TMP_Text;
        Assert.That(mentalText.text, Does.Contain("主修功法：青木长生诀"));
        Assert.That(mentalText.GetComponent<LayoutElement>().preferredHeight, Is.EqualTo(54f));
    }

    [Test]
    public void DiscipleCenterPresenter_SubscribesTimeRefreshOnlyWhileOpen()
    {
        TimeManager previousTime = TimeManager.Instance;
        GameObject timeObject = new GameObject("UITest_DiscipleCenterTime");
        GameObject viewObject = new GameObject("UITest_DiscipleCenterPresenter");
        DiscipleCenterPresenter presenter = null;
        try
        {
            TimeManager.Instance = null;
            TimeManager time = timeObject.AddComponent<TimeManager>();
            TimeManager.Instance = time;
            DiscipleCenterView view = viewObject.AddComponent<DiscipleCenterView>();
            presenter = new DiscipleCenterPresenter(view);

            presenter.Open(null);

            Assert.That(HasPresenterHandler(time, "OnDayPassed", presenter), Is.True);
            Assert.That(HasPresenterHandler(time, "OnDayStarted", presenter), Is.True);
            Assert.That(HasPresenterHandler(time, "OnTimeChanged", presenter), Is.True);
            Assert.That(HasPresenterHandler(time, "OnHourChanged", presenter), Is.False);
            presenter.Close();
            Assert.That(HasPresenterHandler(time, "OnDayPassed", presenter), Is.False);
            Assert.That(HasPresenterHandler(time, "OnDayStarted", presenter), Is.False);
            Assert.That(HasPresenterHandler(time, "OnTimeChanged", presenter), Is.False);
        }
        finally
        {
            presenter?.Close();
            TimeManager.Instance = previousTime;
            UnityEngine.Object.DestroyImmediate(viewObject);
            UnityEngine.Object.DestroyImmediate(timeObject);
        }
    }

    [TestCase(1920f, 1080f)]
    [TestCase(1280f, 720f)]
    public void DiscipleNames_StayVisibleThroughBindingSelectionAndScrolling(float width, float height)
    {
        string[] targetNames = { "林青", "沈云舟", "司徒清月", "东方青云长生太上玄门真传弟子" };
        string[] names = { targetNames[0], "安平", "白云", "陈山", "杜明", "方远", targetNames[1],
            "顾松", "何川", "江雨", "柳岩", "周星", targetNames[2], targetNames[3] };
        DiscipleCenterSnapshot snapshot = new DiscipleCenterSnapshot
        {
            selectedCharacterId = "ui_name_0", name = targetNames[0]
        };
        snapshot.disciples.AddRange(names.Select((name, index) => new DiscipleListItemSnapshot
        {
            characterId = $"ui_name_{index}", name = name, realm = "炼气1层 · 战力100", state = "空闲",
            activity = "自由 · 自由活动"
        }));
        GameObject shell = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(
            "Assets/Resources/Prefab/UI/UIRoot.prefab"));
        shell.name = "UITest_NameShell";
        Canvas canvas = FindChild(shell.transform, "ScreenCanvas").GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        RectTransform canvasRect = canvas.GetComponent<RectTransform>();
        canvasRect.sizeDelta = new Vector2(width, height);
        RectTransform screen = FindChild(shell.transform, "ScreenLayer").GetComponent<RectTransform>();
        GameObject instance = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(
            "Assets/UI/Prefabs/Disciple/DiscipleCenter.prefab"), screen, false);
        instance.name = "UITest_NameCenter";
        DiscipleCenterView view = instance.GetComponent<DiscipleCenterView>();
        view.Render(snapshot);
        RebuildNameScreen(screen);
        Assert.That(instance.GetComponent<RectTransform>().rect.width, Is.EqualTo(width * 0.94f).Within(0.5f));
        Assert.That(instance.GetComponent<RectTransform>().rect.height, Is.EqualTo(height * 0.93f).Within(0.5f));
        RectTransform content = new SerializedObject(view).FindProperty("listContent").objectReferenceValue as RectTransform;
        ScrollRect scroll = content.GetComponentInParent<ScrollRect>();
        Assert.That(scroll.viewport.rect.height, Is.GreaterThan(200f));
        Assert.That(content.rect.height, Is.GreaterThan(scroll.viewport.rect.height), "实际列表必须足够长以验证滚动");
        DiscipleListItemView[] rows = content.GetComponentsInChildren<DiscipleListItemView>();
        Assert.That(rows.Length, Is.EqualTo(names.Length));
        string selectedId = snapshot.selectedCharacterId;
        Action<string> select = null;
        // 复用真实卡片 Bind 与按钮回调检查身份/选中切换；整页 Presenter 重建留给实机验收。
        select = id =>
        {
            selectedId = id;
            for (int index = 0; index < rows.Length; index++)
            {
                DiscipleListItemSnapshot item = snapshot.disciples[index];
                rows[index].Bind(item, item.characterId == id, () => select(item.characterId));
            }
        };
        select(selectedId);
        float lowestScrollPosition = 1f;
        foreach (string expected in targetNames.Concat(new[] { targetNames[0] }))
        {
            DiscipleListItemView row = FindDiscipleNameRow(content, expected);
            ScrollNameIntoView(scroll, row);
            lowestScrollPosition = Mathf.Min(lowestScrollPosition, scroll.verticalNormalizedPosition);
            AssertDiscipleNameGeometry(row, expected, scroll.viewport);
            row.GetComponent<Button>().onClick.Invoke();
            RebuildNameScreen(screen);
            Assert.That(selectedId, Is.EqualTo(snapshot.disciples.Single(item => item.name == expected).characterId));
            ScrollNameIntoView(scroll, row);
            AssertDiscipleNameGeometry(row, expected, scroll.viewport);
            DiscipleListItemView other = rows.First(item => item != row);
            Assert.That(row.GetComponent<Image>().color, Is.Not.EqualTo(other.GetComponent<Image>().color), "切换后仍有选中标记");
        }
        Assert.That(lowestScrollPosition, Is.LessThan(0.5f), "至少滚到列表后半部分再返回，不能只检查初始可见项");
    }

    private static void RebuildNameScreen(RectTransform screen)
    {
        Canvas.ForceUpdateCanvases();
        LayoutRebuilder.ForceRebuildLayoutImmediate(screen);
        Canvas.ForceUpdateCanvases();
        LayoutRebuilder.ForceRebuildLayoutImmediate(screen);
    }

    private static TMP_Text DiscipleNameText(DiscipleListItemView row) =>
        new SerializedObject(row).FindProperty("nameText").objectReferenceValue as TMP_Text;

    private static DiscipleListItemView FindDiscipleNameRow(RectTransform content, string expected) =>
        content.GetComponentsInChildren<DiscipleListItemView>().Single(row => DiscipleNameText(row).text == expected);

    private static void ScrollNameIntoView(ScrollRect scroll, DiscipleListItemView row)
    {
        Bounds bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(scroll.content, row.transform);
        float offset = scroll.content.rect.yMax - bounds.center.y - scroll.viewport.rect.height * 0.5f;
        float range = scroll.content.rect.height - scroll.viewport.rect.height;
        scroll.velocity = Vector2.zero;
        scroll.verticalNormalizedPosition = 1f - Mathf.Clamp01(offset / range);
        Canvas.ForceUpdateCanvases();
    }

    private static void AssertDiscipleNameGeometry(DiscipleListItemView row, string expected, RectTransform viewport)
    {
        TMP_Text name = DiscipleNameText(row);
        TMP_Text state = new SerializedObject(row).FindProperty("stateText").objectReferenceValue as TMP_Text;
        Assert.That(name.font, Is.SameAs(AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(
            "Assets/Resources/SourceHanSansHWSC-Bold SDF.asset")), "使用游戏实际中文字体");
        Assert.That(name.fontSize, Is.EqualTo(20f), "不通过缩小字号隐藏行高问题");
        Assert.That(name.overflowMode, Is.EqualTo(TextOverflowModes.Ellipsis));
        name.ForceMeshUpdate();
        TMP_CharacterInfo[] visible = name.textInfo.characterInfo.Take(name.textInfo.characterCount)
            .Where(character => character.isVisible).ToArray();
        Assert.That(visible.Any(character => character.character != '\u2026'), Is.True, $"{expected} 不能整行消失");
        if (expected.Length <= 4)
            Assert.That(new string(visible.Select(character => character.character).ToArray()), Is.EqualTo(expected), "常规姓名应完整显示");
        else
            Assert.That(visible.Length, Is.LessThan(expected.Length), "超长文本在有限宽度内省略");
        float lineHeight = (name.font.faceInfo.ascentLine - name.font.faceInfo.descentLine) *
                           name.fontSize / name.font.faceInfo.pointSize * name.font.faceInfo.scale;
        Assert.That(name.rectTransform.rect.height, Is.GreaterThanOrEqualTo(lineHeight - 0.01f), "最终姓名行应容纳字体行高");
        Assert.That(name.rectTransform.rect.width, Is.GreaterThan(80f));
        RectTransform card = row.GetComponent<RectTransform>();
        Bounds nameBounds = RectTransformUtility.CalculateRelativeRectTransformBounds(card, name.rectTransform);
        Bounds tagBounds = RectTransformUtility.CalculateRelativeRectTransformBounds(card, state.transform.parent);
        Assert.That(nameBounds.max.x, Is.LessThanOrEqualTo(tagBounds.min.x), "姓名与状态标签不能重叠");
        Assert.That(nameBounds.min.x, Is.GreaterThanOrEqualTo(card.rect.xMin));
        Assert.That(nameBounds.min.y, Is.GreaterThanOrEqualTo(card.rect.yMin));
        Assert.That(nameBounds.max.y, Is.LessThanOrEqualTo(card.rect.yMax));
        Vector3 textMin = card.InverseTransformPoint(name.transform.TransformPoint(name.textBounds.min));
        Vector3 textMax = card.InverseTransformPoint(name.transform.TransformPoint(name.textBounds.max));
        Assert.That(textMin.x, Is.GreaterThanOrEqualTo(card.rect.xMin - 0.5f));
        Assert.That(textMax.x, Is.LessThanOrEqualTo(tagBounds.min.x), "实际文字边界不能进入状态标签");
        Assert.That(textMin.y, Is.GreaterThanOrEqualTo(card.rect.yMin - 0.5f));
        Assert.That(textMax.y, Is.LessThanOrEqualTo(card.rect.yMax + 0.5f));
        Bounds inViewport = RectTransformUtility.CalculateRelativeRectTransformBounds(viewport, card);
        Assert.That(inViewport.min.y, Is.GreaterThanOrEqualTo(viewport.rect.yMin - 0.5f));
        Assert.That(inViewport.max.y, Is.LessThanOrEqualTo(viewport.rect.yMax + 0.5f));
    }

    [TestCase(-1)]
    [TestCase(0)]
    [TestCase(-2)]
    [TestCase(int.MaxValue)]
    public void FoundingConfirmation_DistinguishesUnselectedValidAndInvalidLocations(int index)
    {
        PlayerManager player = new GameObject("UITest_ConfirmationPlayer", typeof(PlayerManager)).GetComponent<PlayerManager>();
        PlayerManager.Instance = player;
        NPCManager.Instance = new GameObject("UITest_ConfirmationNpcs", typeof(NPCManager)).GetComponent<NPCManager>();
        player.InitializeNewFoundingGame(713);
        Assert.IsTrue(player.ConfirmFounderSelection(player.playerData.founding.candidates.Take(3).Select(candidate => candidate.candidateId), out string reason), reason);
        Assert.IsTrue(player.SelectFoundingTechnique("qingmu", out reason), reason);
        FoundingState state = player.playerData.founding;
        state.selectedWorldCellIndex = index;
        FoundingPanel panel = new GameObject("UITest_Confirmation", typeof(FoundingPanel)).GetComponent<FoundingPanel>();
        InvokePrivateAwake(panel);
        panel.OpenFromSectLayout();
        string summary = panel.GetComponentsInChildren<TMP_Text>().Single(text => text.text.StartsWith("落点：", StringComparison.Ordinal)).text;
        if (index == -1)
        {
            Assert.That(summary, Does.Contain("尚未选址，确认后前往世界地图选择").And.Not.Contain("无效"));
            panel.GetComponentInChildren<TMP_InputField>().text = "清岚宗";
            panel.GetComponentsInChildren<Button>().Single(button => button.GetComponentInChildren<TMP_Text>().text == "确认建立宗门")
                .onClick.Invoke();
            Assert.That(state.stage, Is.EqualTo(FoundingStage.WorldSelection));
            Assert.That(state.sectCreated, Is.False);
            Assert.IsTrue(player.ConfirmWorldSite(Cultivation4X.WorldMap.WorldMapSession.Current.cells.First(cell => cell.isBuildable).index, out reason), reason);
            Assert.That(state.sectCreated, Is.True, "文案修复后仍通过原有选址入口成立宗门");
        }
        else if (index == 0)
        {
            Cultivation4X.WorldMap.WorldCell cell = Cultivation4X.WorldMap.WorldMapSession.Current.cells[index];
            Assert.That(summary, Does.Contain($"落点：{cell.coord.col},{cell.coord.row}").And.Not.Contain("无效").And.Not.Contain("尚未选址"));
        }
        else Assert.That(summary, Does.Contain("无效（位置数据异常）").And.Not.Contain("尚未选址"));
    }

    [Test]
    public void DisciplePrefabs_ReserveTextColumnsAndContainObservationText()
    {
        GameObject center = AssetDatabase.LoadAssetAtPath<GameObject>(
            "Assets/UI/Prefabs/Disciple/DiscipleCenter.prefab");
        GameObject listItem = AssetDatabase.LoadAssetAtPath<GameObject>(
            "Assets/UI/Prefabs/Disciple/DiscipleListItem.prefab");

        Transform topRow = FindChild(listItem.transform, "TopRow");
        HorizontalLayoutGroup topLayout = topRow.GetComponent<HorizontalLayoutGroup>();
        TMP_Text realm = listItem.GetComponentsInChildren<TMP_Text>(true)
            .First(text => text.text.Contains("炼气"));
        TMP_Text state = FindChild(topRow, "空闲Tag").GetComponentInChildren<TMP_Text>(true);
        Assert.That(topLayout.childForceExpandWidth, Is.False);
        Assert.That(realm.enableWordWrapping, Is.False);
        Assert.That(realm.GetComponent<LayoutElement>().minWidth, Is.GreaterThanOrEqualTo(100f));
        Assert.That(state.enableWordWrapping, Is.False);
        Assert.That(state.transform.parent.GetComponent<LayoutElement>().minWidth, Is.GreaterThan(0f));

        Transform characterCenter = FindChild(center.transform, "CharacterCenter");
        Transform tabs = FindChild(center.transform, "Tabs");
        Assert.That(characterCenter.GetChild(0), Is.EqualTo(tabs));
        Assert.That(FindChild(center.transform, "IdentityCard"), Is.Null);
        Assert.That(FindChild(center.transform, "PortraitSlot"), Is.Null);
        Assert.That(FindChild(center.transform, "IdentityRow"), Is.Not.Null);
        Assert.That(FindChild(center.transform, "AgeRow"), Is.Not.Null);
        SerializedObject centerView = new SerializedObject(center.GetComponent<DiscipleCenterView>());
        TMP_Text overviewName = centerView.FindProperty("nameText").objectReferenceValue as TMP_Text;
        SerializedProperty pages = centerView.FindProperty("tabPages");
        Assert.That(pages.arraySize, Is.EqualTo(5));
        GameObject overviewPage = pages.GetArrayElementAtIndex(0).objectReferenceValue as GameObject;
        Assert.That(overviewName.transform.IsChildOf(overviewPage.transform), Is.True);
        for (int index = 1; index < pages.arraySize; index++)
        {
            GameObject otherPage = pages.GetArrayElementAtIndex(index).objectReferenceValue as GameObject;
            Assert.That(overviewName.transform.IsChildOf(otherPage.transform), Is.False);
        }
        HorizontalLayoutGroup tabLayout = tabs.GetComponent<HorizontalLayoutGroup>();
        LayoutElement tabBarSize = tabs.GetComponent<LayoutElement>();
        Assert.That(tabLayout.childForceExpandWidth, Is.False);
        Assert.That(tabLayout.childForceExpandHeight, Is.False);
        Assert.That(tabBarSize.flexibleHeight, Is.EqualTo(0f));
        foreach (Transform child in tabs)
        {
            LayoutElement buttonSize = child.GetComponent<LayoutElement>();
            Assert.That(buttonSize.preferredWidth, Is.InRange(88f, 96f));
            Assert.That(buttonSize.flexibleWidth, Is.EqualTo(0f));
            Assert.That(buttonSize.flexibleHeight, Is.EqualTo(0f));
        }

        Transform currentPlan = FindChild(center.transform, "循环计划Card");
        TMP_Text planText = currentPlan.GetComponentsInChildren<TMP_Text>(true).Last();
        Assert.That(currentPlan.GetComponent<LayoutElement>().preferredHeight, Is.GreaterThanOrEqualTo(180f));
        Assert.That(planText.overflowMode, Is.EqualTo(TextOverflowModes.Ellipsis));
    }

    [TestCase(1920f, 1080f)]
    [TestCase(1280f, 720f)]
    public void MonthlyReportPrefab_HasRequiredReferencesAndFitsReferenceSizes(float width, float height)
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
            "Assets/UI/Prefabs/MonthlyReport/MonthlyReport.prefab");
        Assert.That(prefab, Is.Not.Null);
        MonthlyReportView prefabView = prefab.GetComponent<MonthlyReportView>();
        Assert.That(prefabView, Is.Not.Null);
        SerializedObject serialized = new SerializedObject(prefabView);
        Assert.That(serialized.FindProperty("contentText").objectReferenceValue, Is.Not.Null);
        Assert.That(serialized.FindProperty("toggleAllButton").objectReferenceValue, Is.Not.Null);

        GameObject instance = UnityEngine.Object.Instantiate(prefab);
        RectTransform rect = instance.GetComponent<RectTransform>();
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.zero;
        rect.sizeDelta = new Vector2(width * 0.94f, height * 0.93f);
        InvokePrivateAwake(instance.GetComponent<MonthlyReportView>());
        LayoutRebuilder.ForceRebuildLayoutImmediate(rect);
        Canvas.ForceUpdateCanvases();
        LayoutRebuilder.ForceRebuildLayoutImmediate(rect);
        Assert.That(rect.rect.width, Is.GreaterThan(1000f));

        RectTransform header = FindChild(instance.transform, "Header").GetComponent<RectTransform>();
        RectTransform controls = FindChild(instance.transform, "PeriodControls").GetComponent<RectTransform>();
        RectTransform scroll = FindChild(instance.transform, "MonthlyReportScroll").GetComponent<RectTransform>();
        Assert.That(header.rect.height, Is.InRange(47.5f, 48.5f));
        Assert.That(controls.rect.height, Is.InRange(39.5f, 40.5f));
        Assert.That(header.GetComponent<HorizontalLayoutGroup>().childForceExpandHeight, Is.False);
        Assert.That(controls.GetComponent<HorizontalLayoutGroup>().childForceExpandHeight, Is.False);
        Assert.That(header.GetComponent<LayoutElement>().flexibleHeight, Is.EqualTo(0f));
        Assert.That(controls.GetComponent<LayoutElement>().flexibleHeight, Is.EqualTo(0f));
        Assert.That(scroll.rect.height, Is.GreaterThan(rect.rect.height * 0.65f));
        foreach (Button button in instance.GetComponentsInChildren<Button>(true))
            Assert.That(button.GetComponent<RectTransform>().rect.height, Is.InRange(39.5f, 40.5f));
        Assert.That(FindChild(instance.transform, "DiscipleGrowthCard"), Is.Not.Null);
        Assert.That(FindChild(instance.transform, "ExperienceHighlightsCard"), Is.Not.Null);
        Assert.That(FindChild(instance.transform, "SectResourcesCard"), Is.Not.Null);
        UnityEngine.Object.DestroyImmediate(instance);
    }

    [Test]
    public void MonthlyPlanPrefab_HasReferencesAndRendersThirtyDayCells()
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
            "Assets/UI/Prefabs/MonthlyPlan/MonthlyPlan.prefab");
        Assert.That(prefab, Is.Not.Null);
        MonthlyPlanPanel prefabView = prefab.GetComponent<MonthlyPlanPanel>();
        Assert.That(prefabView, Is.Not.Null);
        SerializedObject prefabSerialized = new SerializedObject(prefabView);
        Assert.That(prefabSerialized.FindProperty("templateList").objectReferenceValue, Is.Not.Null);
        Assert.That(prefabSerialized.FindProperty("calendarGrid").objectReferenceValue, Is.Not.Null);
        Assert.That(prefabSerialized.FindProperty("discipleList").objectReferenceValue, Is.Not.Null);
        Assert.That(prefabSerialized.FindProperty("disciplePickerRoot").objectReferenceValue, Is.Not.Null);
        Assert.That(prefabSerialized.FindProperty("disciplePickerList").objectReferenceValue, Is.Not.Null);
        Assert.That(prefabSerialized.FindProperty("trainingBrushButton").objectReferenceValue, Is.Not.Null);
        Assert.That(prefabSerialized.FindProperty("dutyBrushButton").objectReferenceValue, Is.Not.Null);
        Assert.That(prefabSerialized.FindProperty("freeBrushButton").objectReferenceValue, Is.Not.Null);
        Assert.That(prefabSerialized.FindProperty("addDiscipleButton").objectReferenceValue, Is.Not.Null);
        Assert.That(FindChild(prefab.transform, "BulkActions"), Is.Null);
        Assert.That(FindChild(prefab.transform, "DisciplePicker").gameObject.activeSelf, Is.False);

        RectTransform nameRow = FindChild(prefab.transform, "NameRow").GetComponent<RectTransform>();
        TMP_InputField input = FindChild(nameRow, "TemplateNameInput").GetComponent<TMP_InputField>();
        LayoutElement nameRowSize = nameRow.GetComponent<LayoutElement>();
        LayoutElement inputSize = input.GetComponent<LayoutElement>();
        Assert.That(nameRowSize.preferredHeight, Is.EqualTo(UIComponentStyles.CompactControlHeight));
        Assert.That(nameRowSize.flexibleHeight, Is.EqualTo(0f));
        Assert.That(inputSize.preferredWidth, Is.EqualTo(UIComponentStyles.CompactInputWidth));
        Assert.That(inputSize.flexibleWidth, Is.EqualTo(0f));

        GameObject playerObject = new GameObject("UITest_Player");
        PlayerManager player = playerObject.AddComponent<PlayerManager>();
        PlayerManager.Instance = player;
        MonthlyPlanTemplate template = MonthlyPlanRules.CreateTemplate("标准循环");
        Assert.That(template, Is.Not.Null);

        GameObject instance = UnityEngine.Object.Instantiate(prefab);
        instance.name = "UITest_MonthlyPlan";
        MonthlyPlanPanel view = instance.GetComponent<MonthlyPlanPanel>();
        view.OnOpened(null);
        SerializedObject serialized = new SerializedObject(view);
        RectTransform calendar = serialized.FindProperty("calendarGrid").objectReferenceValue as RectTransform;
        Assert.That(calendar, Is.Not.Null);
        Assert.That(calendar.childCount, Is.EqualTo(MonthlyPlanRules.DaysPerMonth));
    }

    [Test]
    public void MonthlyPlanBrush_PaintsClickAndDragWithoutCycling()
    {
        GameObject playerObject = new GameObject("UITest_Player");
        PlayerManager player = playerObject.AddComponent<PlayerManager>();
        PlayerManager.Instance = player;
        MonthlyPlanTemplate template = MonthlyPlanRules.CreateTemplate("画笔计划");
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
            "Assets/UI/Prefabs/MonthlyPlan/MonthlyPlan.prefab");
        GameObject instance = UnityEngine.Object.Instantiate(prefab);
        instance.name = "UITest_MonthlyPlanBrush";
        MonthlyPlanPanel view = instance.GetComponent<MonthlyPlanPanel>();
        InvokePrivateAwake(view);
        view.OnOpened(null);
        SerializedObject serialized = new SerializedObject(view);
        Button dutyBrush = serialized.FindProperty("dutyBrushButton").objectReferenceValue as Button;
        dutyBrush.onClick.Invoke();

        MonthlyPlanDayCell day1 = FindChild(instance.transform, "Day01").GetComponent<MonthlyPlanDayCell>();
        MonthlyPlanDayCell day2 = FindChild(instance.transform, "Day02").GetComponent<MonthlyPlanDayCell>();
        GameObject eventObject = new GameObject("UITest_EventSystem", typeof(EventSystem));
        PointerEventData pointer = new PointerEventData(eventObject.GetComponent<EventSystem>())
            { button = PointerEventData.InputButton.Left };
        day1.OnPointerDown(pointer);
        day2.OnPointerEnter(pointer);
        MonthlyPlanDayCell.CancelDrag();

        Assert.That(template.days[0], Is.EqualTo(MonthlyActivityType.SectDuty));
        Assert.That(template.days[1], Is.EqualTo(MonthlyActivityType.SectDuty));
        Assert.That(template.days[2], Is.EqualTo(MonthlyActivityType.Free));
    }

    [Test]
    public void BalancedPreset_CreatesSeparatePlanWithoutChangingExistingBindings()
    {
        PlayerManager player = new GameObject("UITest_PresetPlayer", typeof(PlayerManager)).GetComponent<PlayerManager>();
        PlayerManager.Instance = player;
        MonthlyPlanTemplate original = MonthlyPlanRules.CreateTemplate("原计划");
        MonthlyPlanRules.Fill(original, MonthlyActivityType.SectDuty);
        MonthlyPlanRules.BindDisciple(original.id, "existing-disciple");
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/UI/Prefabs/MonthlyPlan/MonthlyPlan.prefab");
        GameObject instance = UnityEngine.Object.Instantiate(prefab);
        instance.name = "UITest_BalancedPreset";
        MonthlyPlanPanel view = instance.GetComponent<MonthlyPlanPanel>();
        InvokePrivateAwake(view);
        view.OnOpened(null);
        Assert.That(MonthlyPlanRules.GetTemplates().Count, Is.EqualTo(1), "打开计划界面不自动创建或绑定");
        Button preset = new SerializedObject(view).FindProperty("balancedPresetButton").objectReferenceValue as Button;
        Assert.That(preset, Is.Not.Null);
        preset.onClick.Invoke();
        MonthlyPlanTemplate created = MonthlyPlanRules.GetTemplates().Single(item => item.id != original.id);
        Assert.That(created.days.Count(item => item == MonthlyActivityType.Training), Is.EqualTo(21));
        Assert.That(created.days.Count(item => item == MonthlyActivityType.SectDuty), Is.EqualTo(4));
        Assert.That(created.days.Count(item => item == MonthlyActivityType.Free), Is.EqualTo(5));
        Assert.That(created.discipleIds, Is.Empty);
        Assert.That(original.days.All(item => item == MonthlyActivityType.SectDuty), Is.True);
        CollectionAssert.AreEqual(new[] { "existing-disciple" }, original.discipleIds);
        Assert.That(FindChild(instance.transform, "DisciplePicker").gameObject.activeSelf, Is.True);
    }

    [Test]
    public void MonthlyPlanBinding_ShowsCandidatesOnlyAfterAddAndMovesSelectionToBoundList()
    {
        GameObject playerObject = new GameObject("UITest_Player");
        PlayerManager player = playerObject.AddComponent<PlayerManager>();
        PlayerManager.Instance = player;
        MonthlyPlanTemplate template = MonthlyPlanRules.CreateTemplate("绑定计划");
        GameObject npcObject = new GameObject("UITest_NPCManager");
        NPCManager npcs = npcObject.AddComponent<NPCManager>();
        NPCManager.Instance = npcs;
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance |
                                                     System.Reflection.BindingFlags.NonPublic;
        var runtimes = (System.Collections.Generic.List<NPCRuntime>)typeof(NPCManager)
            .GetField("runtimes", flags).GetValue(npcs);
        NPCData firstData = ScriptableObject.CreateInstance<NPCData>();
        firstData.npcID = "binding_1";
        firstData.npcName = "楚星";
        NPCData secondData = ScriptableObject.CreateInstance<NPCData>();
        secondData.npcID = "binding_2";
        secondData.npcName = "白宁";
        runtimes.Add(new NPCRuntime(firstData, new CharacterState
        {
            characterId = "binding_1", templateId = "binding_1", displayName = "楚星", health = HealthState.Healthy
        }));
        runtimes.Add(new NPCRuntime(secondData, new CharacterState
        {
            characterId = "binding_2", templateId = "binding_2", displayName = "白宁", health = HealthState.Healthy
        }));

        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
            "Assets/UI/Prefabs/MonthlyPlan/MonthlyPlan.prefab");
        GameObject instance = UnityEngine.Object.Instantiate(prefab);
        instance.name = "UITest_MonthlyPlanBinding";
        MonthlyPlanPanel view = instance.GetComponent<MonthlyPlanPanel>();
        InvokePrivateAwake(view);
        view.OnOpened(null);
        SerializedObject serialized = new SerializedObject(view);
        RectTransform boundList = serialized.FindProperty("discipleList").objectReferenceValue as RectTransform;
        GameObject picker = serialized.FindProperty("disciplePickerRoot").objectReferenceValue as GameObject;
        RectTransform candidates = serialized.FindProperty("disciplePickerList").objectReferenceValue as RectTransform;
        Button add = serialized.FindProperty("addDiscipleButton").objectReferenceValue as Button;
        Assert.That(boundList.childCount, Is.EqualTo(0));
        Assert.That(picker.activeSelf, Is.False);

        add.onClick.Invoke();
        Assert.That(picker.activeSelf, Is.True);
        Assert.That(candidates.childCount, Is.EqualTo(2));
        candidates.GetChild(0).GetComponent<Button>().onClick.Invoke();
        Assert.That(picker.activeSelf, Is.False);
        Assert.That(boundList.childCount, Is.EqualTo(1));
        Assert.That(template.discipleIds.Count, Is.EqualTo(1));

        UnityEngine.Object.DestroyImmediate(firstData);
        UnityEngine.Object.DestroyImmediate(secondData);
    }

    [TestCase(1920f, 1080f)]
    [TestCase(1280f, 720f)]
    public void MonthlyPlanCalendar_FitsThirtyCellsAtReferenceSizes(float width, float height)
    {
        GameObject playerObject = new GameObject("UITest_Player");
        PlayerManager player = playerObject.AddComponent<PlayerManager>();
        PlayerManager.Instance = player;
        Assert.That(MonthlyPlanRules.CreateTemplate("布局计划"), Is.Not.Null);
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
            "Assets/UI/Prefabs/MonthlyPlan/MonthlyPlan.prefab");
        GameObject instance = UnityEngine.Object.Instantiate(prefab);
        instance.name = $"UITest_MonthlyPlan_{width}x{height}";
        RectTransform root = instance.GetComponent<RectTransform>();
        root.anchorMin = root.anchorMax = new Vector2(0.5f, 0.5f);
        root.sizeDelta = new Vector2(width, height);
        instance.GetComponent<MonthlyPlanPanel>().OnOpened(null);

        LayoutRebuilder.ForceRebuildLayoutImmediate(root);
        Canvas.ForceUpdateCanvases();
        LayoutRebuilder.ForceRebuildLayoutImmediate(root);
        RectTransform calendar = FindChild(root, "CalendarGrid").GetComponent<RectTransform>();
        RectTransform lastCell = FindChild(calendar, "Day30").GetComponent<RectTransform>();
        Bounds bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(calendar, lastCell);
        Assert.That(bounds.max.x, Is.LessThanOrEqualTo(calendar.rect.xMax + 0.5f));
        Assert.That(bounds.min.y, Is.GreaterThanOrEqualTo(calendar.rect.yMin - 0.5f));
        RectTransform nameRow = FindChild(root, "NameRow").GetComponent<RectTransform>();
        RectTransform input = FindChild(nameRow, "TemplateNameInput").GetComponent<RectTransform>();
        Assert.That(nameRow.rect.height, Is.InRange(39.5f, 40.5f));
        Assert.That(input.rect.width, Is.InRange(UIComponentStyles.CompactInputWidth - 0.5f,
            UIComponentStyles.CompactInputWidth + 0.5f));
        RectTransform brushes = FindChild(root, "Brushes").GetComponent<RectTransform>();
        Assert.That(brushes.rect.height, Is.InRange(39.5f, 40.5f));
        foreach (Button brush in brushes.GetComponentsInChildren<Button>(true))
            Assert.That(brush.GetComponent<RectTransform>().rect.width,
                Is.InRange(UIComponentStyles.CompactTabButtonWidth - 0.5f,
                    UIComponentStyles.CompactTabButtonWidth + 0.5f));
        RectTransform advanced = FindChild(root, "AdvancedCultivationPlaceholder").GetComponent<RectTransform>();
        Assert.That(advanced.rect.height, Is.InRange(55.5f, 56.5f));
        Button balanced = new SerializedObject(instance.GetComponent<MonthlyPlanPanel>())
            .FindProperty("balancedPresetButton").objectReferenceValue as Button;
        Assert.That(balanced.gameObject.activeInHierarchy, Is.True);
        RectTransform library = FindChild(root, "TemplateLibrary").GetComponent<RectTransform>();
        Bounds presetBounds = RectTransformUtility.CalculateRelativeRectTransformBounds(library, balanced.transform);
        Assert.That(balanced.GetComponent<RectTransform>().rect.height, Is.GreaterThanOrEqualTo(39.5f));
        Assert.That(presetBounds.min.y, Is.GreaterThanOrEqualTo(library.rect.yMin - 0.5f));
        Assert.That(presetBounds.max.y, Is.LessThanOrEqualTo(library.rect.yMax + 0.5f));
    }

    [TestCase(1920f, 1080f)]
    [TestCase(1280f, 720f)]
    public void DiscipleCenterTabs_KeepCompactRuntimeGeometry(float width, float height)
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
            "Assets/UI/Prefabs/Disciple/DiscipleCenter.prefab");
        GameObject instance = UnityEngine.Object.Instantiate(prefab);
        instance.name = $"UITest_DiscipleCenter_{width}x{height}";
        RectTransform root = instance.GetComponent<RectTransform>();
        root.anchorMin = root.anchorMax = new Vector2(0.5f, 0.5f);
        root.sizeDelta = new Vector2(width, height);

        LayoutRebuilder.ForceRebuildLayoutImmediate(root);
        Canvas.ForceUpdateCanvases();
        LayoutRebuilder.ForceRebuildLayoutImmediate(root);

        RectTransform tabs = FindChild(root, "Tabs").GetComponent<RectTransform>();
        RectTransform pages = FindChild(root, "Pages").GetComponent<RectTransform>();
        Assert.That(tabs.rect.height, Is.InRange(39.5f, 40.5f));
        Assert.That(pages.rect.height, Is.GreaterThan(tabs.rect.height * 5f));
        foreach (Transform child in tabs)
            Assert.That(((RectTransform)child).rect.width, Is.InRange(91.5f, 92.5f));
    }

    [Test]
    public void UIRootCanvasAndShellAnchors_MatchReferenceLayout()
    {
        GameObject root = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/Prefab/UI/UIRoot.prefab");
        foreach (CanvasScaler scaler in root.GetComponentsInChildren<CanvasScaler>(true))
        {
            Assert.That(scaler.uiScaleMode, Is.EqualTo(CanvasScaler.ScaleMode.ScaleWithScreenSize));
            Assert.That(scaler.referenceResolution, Is.EqualTo(new Vector2(1920f, 1080f)));
            Assert.That(scaler.matchWidthOrHeight, Is.EqualTo(0.5f));
        }

        RectTransform top = FindChild(root.transform, "TopBar").GetComponent<RectTransform>();
        RectTransform rail = FindChild(root.transform, "NavigationRail").GetComponent<RectTransform>();
        RectTransform screen = FindChild(root.transform, "ScreenLayer").GetComponent<RectTransform>();
        Assert.That(top.anchorMin, Is.EqualTo(new Vector2(0f, 0.93f)));
        Assert.That(top.anchorMax, Is.EqualTo(Vector2.one));
        Assert.That(rail.anchorMin, Is.EqualTo(new Vector2(0f, 0.93f)));
        var entries = rail.GetComponentsInChildren<Button>(true);
        Assert.That(entries.Select(b => b.GetComponentInChildren<TMP_Text>().text),
            Is.EqualTo(new[] { "地图", "宗门", "弟子", "计划", "任务", "资源" }));
        var layout = rail.GetComponent<VerticalLayoutGroup>();
        float rowsHeight = entries.Sum(b => b.GetComponent<LayoutElement>().preferredHeight);
        Assert.That(rail.rect.height, Is.EqualTo(rowsHeight + layout.padding.vertical +
            (entries.Length - 1) * layout.spacing).Within(0.5f));
        Assert.That(rail.anchorMax, Is.EqualTo(new Vector2(0.06f, 0.93f)));
        Assert.That(screen.anchorMin, Is.EqualTo(new Vector2(0.06f, 0f)));
        Assert.That(screen.anchorMax, Is.EqualTo(new Vector2(1f, 0.93f)));
    }

    [Test]
    public void LegacyEventShortcut_CanBeHiddenWithoutClosingEventUi()
    {
        GameObject owner = new GameObject("UITest_EventPanel");
        CharacterEventPanel panel = owner.AddComponent<CharacterEventPanel>();
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance |
                                                     System.Reflection.BindingFlags.NonPublic;
        typeof(CharacterEventPanel).GetMethod("Awake", flags).Invoke(panel, null);
        Button shortcut = (Button)typeof(CharacterEventPanel).GetField("inboxButton", flags).GetValue(panel);

        panel.SetLegacyInboxShortcutVisible(false);
        Assert.That(shortcut.gameObject.activeSelf, Is.False);
        panel.SetLegacyInboxShortcutVisible(true);
        Assert.That(shortcut.gameObject.activeSelf, Is.True);
    }

    [Test]
    public void EventInbox_CancelledEntryRefreshesVisibleListWithoutOpeningDetailsOrRepeatingEffects()
    {
        PlayerManager player = new GameObject("UITest_CancelledEventPlayer", typeof(PlayerManager)).GetComponent<PlayerManager>();
        PlayerManager.Instance = player;
        NPCManager npcs = new GameObject("UITest_CancelledEventNpcs", typeof(NPCManager)).GetComponent<NPCManager>();
        NPCManager.Instance = npcs;
        npcs.RestoreCharacters(new[] { new CharacterState
        {
            characterId = "ui_cancelled_fire_actor", displayName = "林青", hasGeneratedProfile = true
        } });
        NPCRuntime actor = npcs.GetAllNPC().Single();
        EventManager events = new GameObject("UITest_CancelledEvents", typeof(EventManager)).GetComponent<EventManager>();
        events.LoadDefinitions();
        player.SetFacilityAvailableForStory(FacilityType.AlchemyRoom);
        Assert.IsTrue(events.TryEnqueueEventById("alchemy_fire", actor));
        CharacterEventPanel view = new GameObject("UITest_CancelledEventPanel", typeof(CharacterEventPanel)).GetComponent<CharacterEventPanel>();
        try
        {
            InvokePrivateAwake(view);
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance |
                                                         System.Reflection.BindingFlags.NonPublic;
            typeof(CharacterEventPanel).GetMethod("Start", flags).Invoke(view, null);
            view.OpenInbox();
            Transform inbox = FindChild(view.transform, "Inbox");
            Transform details = FindChild(view.transform, "Panel");
            Button shortcut = (Button)typeof(CharacterEventPanel).GetField("inboxButton", flags).GetValue(view);
            Button entry = inbox.GetComponentsInChildren<Button>().Single(button =>
                button.GetComponentInChildren<TMP_Text>().text.StartsWith("丹房失火", StringComparison.Ordinal));
            Button.ButtonClickedEvent clickEntry = entry.onClick;
            player.SetFacilityAvailableForStory(FacilityType.AlchemyRoom, false);
            string characterBefore = JsonUtility.ToJson(actor.Character);
            int reputationBefore = player.playerData.reputation;

            clickEntry.Invoke();

            Assert.That(events.GetInbox(), Is.Empty);
            Assert.That(events.GetActiveEvent(), Is.Null);
            Assert.That(details.gameObject.activeSelf, Is.False, "失效条目不打开详情");
            Assert.That(inbox.gameObject.activeInHierarchy, Is.True, "刷新内容不关闭收件箱");
            Assert.That(inbox.GetComponentsInChildren<Button>().Select(button => button.GetComponentInChildren<TMP_Text>().text),
                Is.EqualTo(new[] { "关闭" }), "取消后的旧条目必须立即退出可见列表");
            Assert.That(inbox.GetComponentsInChildren<TMP_Text>().Any(text => text.text == "暂无待处理事件"), Is.True);
            Assert.That(shortcut.GetComponentInChildren<TMP_Text>().text, Does.Contain("(0/"));

            // 即使旧点击已排队，重放它并重新打开空箱也不能重复取消或执行选项效果。
            clickEntry.Invoke();
            view.OpenInbox();
            Assert.That(events.GetHistory().Count, Is.EqualTo(1));
            Assert.That(events.GetHistory().Single().optionId, Is.EqualTo("cancelled"));
            Assert.That(JsonUtility.ToJson(actor.Character), Is.EqualTo(characterBefore));
            Assert.That(player.playerData.reputation, Is.EqualTo(reputationBefore));
            Assert.That(details.gameObject.activeSelf, Is.False);
            Assert.That(inbox.GetComponentsInChildren<Button>().Length, Is.EqualTo(1));
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(view.gameObject);
            UnityEngine.Object.DestroyImmediate(actor.Data);
        }
    }

    [Test]
    public void SampleScene_ContainsLegacyRegistryButNoSceneUIManager()
    {
        Scene scene = EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity", OpenSceneMode.Single);
        Assert.That(Resources.FindObjectsOfTypeAll<UIManager>().Any(item => item.gameObject.scene == scene), Is.False);
        Assert.That(Resources.FindObjectsOfTypeAll<LegacySceneUiRegistry>()
            .Count(item => item.gameObject.scene == scene), Is.EqualTo(1));
        Assert.That(Resources.FindObjectsOfTypeAll<UnityEngine.UI.Button>()
            .Where(item => item.gameObject.scene == scene)
            .Select(item => new SerializedObject(item).FindProperty("m_OnClick.m_PersistentCalls.m_Calls"))
            .SelectMany(calls => Enumerable.Range(0, calls.arraySize)
                .Select(index => calls.GetArrayElementAtIndex(index)))
            .Any(call => call.FindPropertyRelative("m_Target").objectReferenceValue == null &&
                         call.FindPropertyRelative("m_TargetAssemblyTypeName").stringValue ==
                         "UIManager, Assembly-CSharp"), Is.False);
    }

    [Test]
    public void SnapshotBuilder_DoesNotMutateCharacterState()
    {
        NPCData data = ScriptableObject.CreateInstance<NPCData>();
        data.npcID = "snapshot_test";
        data.npcName = "测试弟子";
        data.attack = 7;
        data.intelligence = 8;
        data.agility = 9;
        data.comprehension = 10;
        data.physique = 11;
        NPCRuntime npc = new NPCRuntime(data);
        npc.Character.naqiProgress = 32.5f;
        npc.Character.mainTechniqueId = "qingmu";
        npc.Character.techniqueProgresses.Add(new PersonalTechniqueProgress { techniqueId = "qingmu", understanding = 14f });
        npc.Character.AddLifeRecord(2, "Recruit", "加入宗门");
        string before = JsonUtility.ToJson(npc.Character);

        DiscipleCenterSnapshot snapshot = DiscipleCenterSnapshotBuilder.Build(
            new[] { npc }, npc.CharacterId, 3);

        Assert.That(snapshot.selectedCharacterId, Is.EqualTo(npc.CharacterId));
        Assert.That(snapshot.overview, Does.Contain("32.5%"));
        Assert.That(snapshot.mainTechniqueName, Is.EqualTo("青木长生诀"));
        Assert.That(snapshot.techniqueStage, Is.EqualTo("初学"));
        Assert.That(snapshot.techniqueUnderstanding, Is.EqualTo(14f));
        Assert.That(snapshot.realm, Is.Not.Empty);
        Assert.That(snapshot.abilities, Does.Contain($"总战力：{npc.CombatPower}"));
        Assert.That(snapshot.abilities, Does.Contain(
            $"其中修炼贡献：{CharacterCapabilityRules.CalculateCultivationCombatPower(npc)}"));
        Assert.That(snapshot.age, Is.EqualTo(npc.Character.age));
        Assert.That(JsonUtility.ToJson(npc.Character), Is.EqualTo(before));
        UnityEngine.Object.DestroyImmediate(data);
    }

    [Test]
    public void SnapshotBuilder_EmptyRosterHasStableEmptyState()
    {
        DiscipleCenterSnapshot snapshot = DiscipleCenterSnapshotBuilder.Build(
            Array.Empty<NPCRuntime>(), "missing", 1);

        Assert.That(snapshot.disciples, Is.Empty);
        Assert.That(snapshot.HasSelection, Is.False);
    }

    [Test]
    public void SnapshotBuilder_DiscipleWithoutTechniqueHasExplicitEmptyState()
    {
        NPCData data = ScriptableObject.CreateInstance<NPCData>();
        data.npcID = "snapshot_no_technique";
        data.npcName = "无功法弟子";
        NPCRuntime npc = new NPCRuntime(data);

        DiscipleCenterSnapshot snapshot = DiscipleCenterSnapshotBuilder.Build(
            new[] { npc }, npc.CharacterId, 1);

        Assert.That(snapshot.mainTechniqueName, Is.EqualTo("未修习"));
        Assert.That(snapshot.techniqueStage, Is.EqualTo("未修习"));
        Assert.That(snapshot.techniqueUnderstanding, Is.Zero);
        UnityEngine.Object.DestroyImmediate(data);
    }

    private const BindingFlags SectPrivate = BindingFlags.Instance | BindingFlags.NonPublic;

    private static T SectField<T>(object target, string name) =>
        (T)target.GetType().GetField(name, SectPrivate).GetValue(target);

    private static void SectInvoke(object target, string name) =>
        target.GetType().GetMethod(name, SectPrivate)?.Invoke(target, null);

    private static string SectLabel(Button button) => button.GetComponentInChildren<TMP_Text>().text;

    private static float SectScrollOffset(ScrollRect scroll) =>
        Mathf.Max(0f, scroll.content.rect.height - scroll.viewport.rect.height) *
        (1f - Mathf.Clamp01(scroll.verticalNormalizedPosition));

    private static int SectHandlerCount(object source, string field, SectWorldInterface target)
    {
        Type type = source as Type ?? source.GetType();
        Delegate handlers = type.GetField(field, SectPrivate | BindingFlags.Static)
            .GetValue(source is Type ? null : source) as Delegate;
        return handlers?.GetInvocationList().Count(handler => ReferenceEquals(handler.Target, target)) ?? 0;
    }

    private static void SectWheelToBottom(ScrollRect scroll, EventSystem events)
    {
        Assert.That(scroll.scrollSensitivity, Is.GreaterThan(1f));
        float range = Mathf.Max(0f, scroll.content.rect.height - scroll.viewport.rect.height);
        for (int step = 0; step < 200 && range - SectScrollOffset(scroll) > 0.1f; step++)
        {
            float delta = Mathf.Min(1f, (range - SectScrollOffset(scroll)) / scroll.scrollSensitivity);
            scroll.OnScroll(new PointerEventData(events) { scrollDelta = new Vector2(0f, -delta) });
            Canvas.ForceUpdateCanvases();
        }
        Assert.That(SectScrollOffset(scroll), Is.EqualTo(range).Within(0.5f), "滚轮应能到达列表底部");
    }

    private static void SectAssertReachable(ScrollRect scroll, Button button)
    {
        RectTransform rect = button.GetComponent<RectTransform>();
        Assert.That(button.gameObject.activeInHierarchy, Is.True);
        Assert.That(rect.rect.width, Is.GreaterThan(180f));
        Assert.That(rect.rect.height, Is.GreaterThanOrEqualTo(39.5f));
        Vector3[] corners = new Vector3[4];
        rect.GetWorldCorners(corners);
        foreach (Vector3 corner in corners)
        {
            Vector3 local = scroll.viewport.InverseTransformPoint(corner);
            Assert.That(local.x, Is.InRange(scroll.viewport.rect.xMin - 1f, scroll.viewport.rect.xMax + 1f));
            Assert.That(local.y, Is.InRange(scroll.viewport.rect.yMin - 1f, scroll.viewport.rect.yMax + 1f));
        }
    }

    // 本组界面测试的日制/地图夹具；不创建SaveManager，不触及真实存档。
    private sealed class SectRefreshScenario : IDisposable
    {
        private readonly List<UnityEngine.Object> created = new List<UnityEngine.Object>();
        private readonly float width;
        private readonly float height;
        private WorldMapHudController mapHud;
        private WorldMap3DController mapController;
        public PlayerManager Player;
        public TimeManager Time;
        public WarehouseManager Warehouse;
        public SectWorldInterface View;
        public readonly WorldMap Map;
        public readonly WorldMapProgressState Progress;
        public readonly EventSystem Events;
        public RectTransform Panel => SectField<RectTransform>(View, "layoutPanel");
        public ScrollRect Scroll => SectField<RectTransform>(View, "sectManagerContent")
            .GetComponentInChildren<ScrollRect>(true);
        public string Text => string.Join("\n", Panel.GetComponentsInChildren<TMP_Text>().Select(text => text.text));

        public SectRefreshScenario(float width, float height)
        {
            this.width = width;
            this.height = height;
            foreach (SectWorldInterface existing in Resources.FindObjectsOfTypeAll<SectWorldInterface>())
                UnityEngine.Object.DestroyImmediate(existing.gameObject);
            ItemDatabase.Instance = null;
            typeof(DiscipleDecisionManager).GetProperty("Instance").SetValue(null, null);
            Assert.IsNull(SaveManager.Instance);
            Player = Add<PlayerManager>("Player");
            PlayerManager.Instance = Player;
            Player.playerData = new PlayerData { sectName = "界面刷新测试宗" };
            Time = Add<TimeManager>("Time");
            TimeManager.Instance = Time;
            Time.ResetForNewGame();
            Warehouse = Add<WarehouseManager>("Warehouse");
            WarehouseManager.Instance = Warehouse;
            Warehouse.warehouseData = new WarehouseData { items = new List<ItemStack>() };
            NPCManager npcs = Add<NPCManager>("Npcs");
            NPCManager.Instance = npcs;
            npcs.RestoreCharacters(new[]
            {
                new CharacterState
                {
                    characterId = "ui_zone_worker", displayName = "药圃弟子", hasGeneratedProfile = true,
                    health = HealthState.Healthy, realm = CultivationRealm.QiRefining, realmLayer = 1,
                    spiritRoot = new SpiritRootData(), basePhysique = 12
                }
            });
            created.Add(npcs.GetAllNPC().Single().Data);
            Map = new WorldMap
            {
                width = 32, height = 1,
                cells = Enumerable.Range(0, 32).Select(index => new WorldCell
                {
                    index = index, coord = new HexCoord(index, 0), isBuildable = true,
                    landform = LandformType.Plain, biome = BiomeType.TemperateForest, moisture = 0.4f
                }).ToArray(),
                locations = new Dictionary<string, WorldLocation>()
            };
            Progress = new WorldMapProgressState { isInfluenceDirty = false };
            foreach (WorldCell cell in Map.cells)
            {
                Progress.exploredCellIndices.Add(cell.index);
                Progress.cellInfluences.Add(new CellInfluenceState
                {
                    cellIndex = cell.index, value = 60, level = InfluenceLevel.Influence,
                    controllerSectId = WorldMapProgressRules.PlayerSectOwnerId
                });
            }
            Progress.mapSites.Add(new MapSiteData
            {
                siteId = "ui_refresh_sect", siteName = "测试宗门", siteType = MapSiteType.SectBase,
                cellIndex = 31, revealState = MapContentRevealState.Discovered
            });
            WorldMapSession.Set(Map, Progress);
            MonthlyPlanTemplate plan = MonthlyPlanRules.CreateTemplate("宗务刷新计划");
            Assert.IsNotNull(plan);
            MonthlyPlanRules.Fill(plan, MonthlyActivityType.SectDuty);
            Assert.IsTrue(MonthlyPlanRules.BindDisciple(plan.id, "ui_zone_worker"));
            Events = Add<EventSystem>("Events");
            // EditMode 不保证自动执行该生命周期；current 只接受已注册的实例。
            var registeredEvents = (List<EventSystem>)typeof(EventSystem)
                .GetField("m_EventSystems", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
            if (!registeredEvents.Contains(Events)) SectInvoke(Events, "OnEnable");
            EventSystem.current = Events;
            Assert.That(EventSystem.current, Is.SameAs(Events));
        }

        public GameObject NewObject(string name, params Type[] components)
        {
            var result = new GameObject("UITest_SectRefresh_" + name, components);
            created.Add(result);
            return result;
        }

        public T Add<T>(string name) where T : Component => NewObject(name).AddComponent<T>();

        public SectFunctionalZoneState Plan(int cell)
        {
            Assert.IsTrue(SectFunctionalZoneRules.TryPlan(Map, Progress, cell,
                cell % 2 == 0 ? "herb_qingling_zone" : "herb_guiyuan_zone", out SectFunctionalZoneState zone,
                out string reason), reason);
            return zone;
        }

        public void Show(int tab)
        {
            if (View == null)
            {
                View = Add<SectWorldInterface>("View");
                if (View.GetComponent<Canvas>() == null) InvokePrivateAwake(View);
                SectInvoke(View, "OnEnable");
                SectInvoke(View, "Start");
                View.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
                View.GetComponent<RectTransform>().sizeDelta = new Vector2(width, height);
            }
            View.OpenSectLayout();
            if (tab != 0) SectField<List<Button>>(View, "sectManagerTabButtons")[tab].onClick.Invoke();
            Rebuild();
            Frame();
        }

        public Button Button(string label) => Scroll.content.GetComponentsInChildren<Button>()
            .Single(button => SectLabel(button) == label);

        public void Advance()
        {
            Assert.IsNull(SaveManager.Instance);
            int before = Time.CurrentDay;
            Time.AdvanceOneDayForTesting();
            Assert.That(Time.HasSettlementFailed, Is.False);
            Assert.That(Time.CurrentDay, Is.EqualTo(before + 1));
        }

        public void Frame()
        {
            SectInvoke(View, "LateUpdate");
            Rebuild();
        }

        public void Rebuild()
        {
            for (int pass = 0; pass < 2; pass++)
            {
                Canvas.ForceUpdateCanvases();
                LayoutRebuilder.ForceRebuildLayoutImmediate(View.GetComponent<RectTransform>());
                foreach (ScrollRect scroll in View.GetComponentsInChildren<ScrollRect>())
                    LayoutRebuilder.ForceRebuildLayoutImmediate(scroll.content);
            }
            Canvas.ForceUpdateCanvases();
        }

        private void SelectMapCell(int cell)
        {
            Assert.IsNull(SaveManager.Instance);
            // 正式路由有经营屏幕打开时会隐藏地图HUD；先正常返回地图再点击可见按钮。
            UIManager.Instance.ClosePanel(Panel.gameObject);
            Frame();
            Assert.That(UIManager.Instance.HasOpenScreens, Is.False);
            Assert.That(SectField<bool>(View, "overviewDirty"), Is.False);
            if (mapController == null)
            {
                GameObject root = NewObject("Map");
                GameObject hudObject = NewObject("MapHud");
                hudObject.transform.SetParent(root.transform, false);
                mapHud = hudObject.AddComponent<WorldMapHudController>();
                if (SectField<Canvas>(mapHud, "hudCanvas") == null) SectInvoke(mapHud, "Awake");
                Canvas canvas = SectField<Canvas>(mapHud, "hudCanvas");
                canvas.renderMode = RenderMode.WorldSpace;
                canvas.GetComponent<RectTransform>().sizeDelta = new Vector2(width, height);
                GameObject interaction = NewObject("MapInteraction");
                interaction.transform.SetParent(root.transform, false);
                interaction.AddComponent<WorldMapInteractionController>();
                mapController = root.AddComponent<WorldMap3DController>();
                if (SectField<WorldMapHudController>(mapController, "hud") == null) SectInvoke(mapController, "Awake");
            }
            mapController.SelectCellFromUi(cell);
            mapHud.SetVisible(true);
            // 仅设置地图夹具当前格；宗门窗口始终由实际业务通知更新。
            mapHud.Refresh(Map, Progress, cell, false, true, true, Player.playerData);
            SectField<List<Button>>(mapHud, "infoTabButtons")[2].onClick.Invoke();
        }

        private Button MapButton(string suffix)
        {
            Button button = mapHud.GetComponentsInChildren<Button>()
                .SingleOrDefault(item => item.name == "CellInteraction_" + suffix);
            Assert.IsNotNull(button, "地图可见行动中应存在 " + suffix);
            Assert.That(button.gameObject.activeInHierarchy && button.interactable, Is.True);
            return button;
        }

        public void RestoreSectScreen() => UIManager.Instance.OpenScreen(Panel.gameObject);

        public void PlanFromMap(int cell, string definition)
        {
            SelectMapCell(cell);
            MapButton("plan_" + definition).onClick.Invoke();
        }

        public void BeginMapCancellation(int cell)
        {
            SelectMapCell(cell);
            MapButton("cancel_" + SectFunctionalZoneRules.ZoneId(cell)).onClick.Invoke();
        }

        public void ConfirmMapCancellation(int cell) =>
            MapButton("cancel_" + SectFunctionalZoneRules.ZoneId(cell)).onClick.Invoke();

        public void AssertSubscriptions(int expected)
        {
            Assert.That(SectHandlerCount(Time, "OnDayPassed", View), Is.EqualTo(expected));
            Assert.That(SectHandlerCount(Warehouse, "OnInventoryChanged", View), Is.EqualTo(expected));
            Assert.That(SectHandlerCount(Player, "OnFoundingChanged", View), Is.EqualTo(expected));
            Assert.That(SectHandlerCount(typeof(WorldMapSession), "ProgressChanged", View), Is.EqualTo(expected));
        }

        public void DestroyView()
        {
            if (View == null) return;
            SectInvoke(View, "OnDisable");
            SectInvoke(View, "OnDestroy");
            UnityEngine.Object.DestroyImmediate(View.gameObject);
            View = null;
        }

        public void Dispose()
        {
            if (Events != null) Events.SetSelectedGameObject(null);
            DestroyView();
            if (Events != null) SectInvoke(Events, "OnDisable");
            for (int index = created.Count - 1; index >= 0; index--)
                if (created[index] != null) UnityEngine.Object.DestroyImmediate(created[index]);
            PlayerManager.Instance = null;
            TimeManager.Instance = null;
            WarehouseManager.Instance = null;
            NPCManager.Instance = null;
            ItemDatabase.Instance = null;
            WorldMapSession.Clear();
        }
    }

    private static Transform FindChild(Transform parent, string name)
    {
        foreach (Transform child in parent)
        {
            if (child.name == name) return child;
            Transform nested = FindChild(child, name);
            if (nested != null) return nested;
        }
        return null;
    }

    private static bool HasPresenterHandler(TimeManager time, string eventFieldName,
        DiscipleCenterPresenter presenter)
    {
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance |
                                                     System.Reflection.BindingFlags.NonPublic;
        Delegate handlers = typeof(TimeManager).GetField(eventFieldName, flags)?.GetValue(time) as Delegate;
        return handlers?.GetInvocationList().Any(handler => ReferenceEquals(handler.Target, presenter)) == true;
    }

    private static void InvokePrivateAwake(MonoBehaviour view)
    {
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance |
                                                     System.Reflection.BindingFlags.NonPublic;
        view.GetType().GetMethod("Awake", flags).Invoke(view, null);
    }
}
