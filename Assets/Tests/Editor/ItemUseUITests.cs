using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Cultivation4X.WorldMap;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

public sealed class ItemUseUITests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private const string Healing = "healing_pill_001";
    private const string AuraHerb = "herb_002";
    private readonly List<Object> created = new List<Object>();
    private WarehouseManager warehouse;
    private NPCManager npcs;
    private TimeManager time;
    private DiscipleCenterView view;
    private RectTransform screen;

    [SetUp]
    public void SetUp()
    {
        ClearStatics();
        WorldMapSession.Clear();
        PlayerManager.Instance = Add<PlayerManager>();
        PlayerManager.Instance.playerData = new PlayerData
        {
            founding = new FoundingState { initialized = true, sectCreated = true, stage = FoundingStage.Cave }
        };
        NPCManager.Instance = npcs = Add<NPCManager>();
        npcs.RestoreCharacters(Enumerable.Range(1, 12).Select(index => new CharacterState
        {
            characterId = "item_ui_" + index.ToString("00"), displayName = "弟子" + index.ToString("00"),
            hasGeneratedProfile = true, realm = CultivationRealm.QiRefining,
            baseAttack = 10, baseIntelligence = 10, baseAgility = 10, basePhysique = 10,
            baseComprehension = 10, baseCombatComprehension = 10, currentAura = 10f
        }));
        foreach (NPCRuntime npc in npcs.GetAllNPC()) created.Add(npc.Data);
        WarehouseManager.Instance = warehouse = Add<WarehouseManager>();
        warehouse.warehouseData.items = new List<ItemStack>
        {
            new ItemStack { itemId = Healing, count = 2 }, new ItemStack { itemId = AuraHerb, count = 2 },
            new ItemStack { itemId = "pill_001", count = 3 }, new ItemStack { itemId = FacilityRules.BasicMaterialId, count = 5 }
        };
        MissionManager.Instance = Add<MissionManager>();
        TimeManager.Instance = time = Add<TimeManager>();
        time.RestoreDay(8);
        time.RestoreWorldTime(new WorldTimeSaveData { dayProgress = 0.37f, selectedSpeed = 4f });
        Assert.IsNull(SaveManager.Instance, "界面测试不得写入用户存档");
    }

    [TearDown]
    public void TearDown()
    {
        if (view != null) view.OnClosed();
        for (int index = created.Count - 1; index >= 0; index--)
            if (created[index] != null) Object.DestroyImmediate(created[index]);
        created.Clear();
        ClearStatics();
        WorldMapSession.Clear();
    }

    [TestCase(1920f, 1080f)]
    [TestCase(1280f, 720f)]
    public void PrefabRows_UseActualPreviewAndFitScrollableOverview(float width, float height)
    {
        NPCRuntime actor = Actor(1);
        SetRecovery(actor, 5);
        Open(actor, width, height);
        CollectionAssert.AreEquivalent(new[] { "ItemUse_" + Healing, "ItemUse_" + AuraHerb }, Rows().Select(row => row.name));
        Assert.IsFalse(Rows().Any(row => TextOf(row).Contains("筑基丹")), "无use定义的物品不能出现使用入口");
        foreach (string id in new[] { Healing, AuraHerb })
        {
            DiscipleItemUseRowView row = Row(id);
            ItemUsePreview expected = ItemUseService.Query(id, actor.CharacterId);
            Assert.AreEqual(expected.CanUse, UseButton(row).interactable);
            Assert.That(TextOf(row), Does.Contain(expected.CanUse ? expected.Summary : expected.Reason));
            AssertRowGeometry(row);
            ScrollIntoView(OverviewScroll(), UseButton(row).GetComponent<RectTransform>());
            AssertVisible(OverviewScroll(), UseButton(row).GetComponent<RectTransform>());
        }
        if (width < 1400f)
            Assert.Greater(OverviewScroll().content.rect.height, OverviewScroll().viewport.rect.height,
                "窄屏通过滚动容纳物品区，不能压缩按钮或让内容越界");
    }

    [TestCase(1920f, 1080f)]
    [TestCase(1280f, 720f)]
    public void UseClick_TargetsCurrentStableSelectionAndPreservesWindowAndTime(float width, float height)
    {
        NPCRuntime first = Actor(1);
        NPCRuntime selected = Actor(12);
        selected.Character.currentAura = DailyCultivationSimulator.AuraCapacity(selected) - 5f;
        Open(first, width, height);
        DiscipleListItemView selectedRow = view.GetComponentsInChildren<DiscipleListItemView>()
            .Single(row => Field<TMP_Text>(row, "nameText").text == selected.Character.displayName);
        Button select = Field<Button>(selectedRow, "button");
        ScrollIntoView(ListScroll(), select.GetComponent<RectTransform>());
        select.onClick.Invoke();
        Rebuild();
        Assert.AreEqual(selected.Character.displayName, Field<TMP_Text>(view, "nameText").text);
        ScrollIntoView(OverviewScroll(), UseButton(Row(AuraHerb)).GetComponent<RectTransform>());
        ListScroll().verticalNormalizedPosition = 0.35f;
        Vector2 overviewPosition = OverviewScroll().normalizedPosition;
        Vector2 listPosition = ListScroll().normalizedPosition;
        PauseReason pause = time.PauseReasons;
        ItemUsePreview expected = ItemUseService.Query(AuraHerb, selected.CharacterId);

        UseButton(Row(AuraHerb)).onClick.Invoke();
        Rebuild();

        Assert.AreEqual(expected.AuraAfter, selected.CurrentAura);
        Assert.AreEqual(10f, first.CurrentAura, "切换选择后使用不能落到先前角色");
        Assert.AreEqual(1, warehouse.GetItemCount(AuraHerb));
        Assert.AreEqual(selected.Character.displayName, Field<TMP_Text>(view, "nameText").text);
        Assert.That(Field<TMP_Text>(view, "itemUseFeedbackText").text, Does.Contain(expected.Summary));
        Assert.IsFalse(UseButton(Row(AuraHerb)).interactable);
        Assert.That(TextOf(Row(AuraHerb)), Does.Contain(ItemUseService.Query(AuraHerb, selected.CharacterId).Reason));
        Assert.That(OverviewScroll().normalizedPosition.y, Is.EqualTo(overviewPosition.y).Within(0.01f));
        Assert.That(ListScroll().normalizedPosition.y, Is.EqualTo(listPosition.y).Within(0.01f));
        Assert.AreEqual(0, Field<int>(view, "currentTab"));
        Assert.AreEqual(8, time.CurrentDay);
        Assert.AreEqual(0.37f, time.DayProgress);
        Assert.AreEqual(4f, time.SelectedSpeed);
        Assert.AreEqual(pause, time.PauseReasons);

        Field<Button[]>(view, "tabButtons")[1].onClick.Invoke();
        Assert.IsTrue(warehouse.TryAddItem(FacilityRules.BasicMaterialId, 1));
        Assert.AreEqual(1, Field<int>(view, "currentTab"));
        Assert.IsTrue(Field<GameObject[]>(view, "tabPages")[1].activeSelf);
        Assert.IsFalse(Field<GameObject[]>(view, "tabPages")[0].activeSelf);
        Assert.AreEqual(selected.Character.displayName, Field<TMP_Text>(view, "nameText").text);
    }

    [TestCase(1920f, 1080f)]
    [TestCase(1280f, 720f)]
    public void HealingLeavesTodayForRecoveryAndFinalDayRefusalDoesNotConsume(float width, float height)
    {
        NPCRuntime actor = Actor(1);
        SetRecovery(actor, 3);
        Open(actor, width, height);
        ItemUsePreview expected = ItemUseService.Query(Healing, actor.CharacterId);
        ScrollIntoView(OverviewScroll(), UseButton(Row(Healing)).GetComponent<RectTransform>());
        UseButton(Row(Healing)).onClick.Invoke();
        Rebuild();
        Assert.AreEqual(1, actor.StateRemainDays);
        Assert.AreEqual(1, actor.Character.stateRemainDays);
        Assert.AreEqual(NPCState.Injured, actor.State);
        Assert.AreEqual(HealthState.HeavyInjury, actor.Health);
        Assert.AreEqual(1, warehouse.GetItemCount(Healing));
        Assert.That(Field<TMP_Text>(view, "itemUseFeedbackText").text, Does.Contain(expected.Summary));
        string reason = ItemUseService.Query(Healing, actor.CharacterId).Reason;
        Assert.IsFalse(UseButton(Row(Healing)).interactable);
        Assert.That(TextOf(Row(Healing)), Does.Contain(reason));
        // 模拟预览后状态变化/迟到点击，仍必须走同一提交复验。
        UseButton(Row(Healing)).onClick.Invoke();
        Assert.AreEqual(1, warehouse.GetItemCount(Healing));
        Assert.AreEqual(1, actor.StateRemainDays);
        Assert.That(Field<TMP_Text>(view, "itemUseFeedbackText").text, Does.Contain(reason));
        Assert.AreEqual(8, time.CurrentDay);
    }

    [TestCase(1920f, 1080f)]
    [TestCase(1280f, 720f)]
    public void InventoryNotificationsRemoveDepletedRowsAndOnlySubscribeWhileOpen(float width, float height)
    {
        warehouse.warehouseData.items.Single(item => item.itemId == AuraHerb).count = 1;
        Open(Actor(1), width, height);
        UseButton(Row(AuraHerb)).onClick.Invoke();
        Rebuild();
        Assert.AreEqual(0, warehouse.GetItemCount(AuraHerb));
        Assert.IsFalse(Rows().Any(row => row.name == "ItemUse_" + AuraHerb));
        Assert.AreEqual(1, Rows().Length);
        Assert.IsTrue(warehouse.TryAddItem(AuraHerb, 1));
        Assert.IsTrue(UseButton(Row(AuraHerb)).interactable);
        DiscipleCenterPresenter presenter = Field<DiscipleCenterPresenter>(view, "presenter");
        Delegate handlers = (Delegate)typeof(WarehouseManager).GetField("OnInventoryChanged", Private).GetValue(warehouse);
        Assert.IsTrue(handlers.GetInvocationList().Any(handler => ReferenceEquals(handler.Target, presenter)));
        view.OnClosed();
        handlers = (Delegate)typeof(WarehouseManager).GetField("OnInventoryChanged", Private).GetValue(warehouse);
        Assert.IsFalse(handlers?.GetInvocationList().Any(handler => ReferenceEquals(handler.Target, presenter)) == true);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void OccupiedDisciple_RowAndLateClickUseTheSameRefusal(bool responding)
    {
        NPCRuntime actor = Actor(1);
        Mission current = null;
        if (responding)
            PlayerManager.Instance.playerData.founding.externalThreat = new ActiveThreatState
            {
                status = ExternalThreatStatus.Active, responseDay = time.SettlementDay,
                selectedCharacterIds = new List<string> { actor.CharacterId }
            };
        else
        {
            current = new Mission(new MissionData { id = "ui_occupied", name = "正在执行的任务", needDays = 3 });
            current.StartMission(actor);
            MissionManager.Instance.AddActiveMission(current);
        }
        Open(actor, 1280f, 720f);
        ItemUsePreview expected = ItemUseService.Query(AuraHerb, actor.CharacterId);
        Assert.IsFalse(expected.CanUse);
        Assert.IsFalse(UseButton(Row(AuraHerb)).interactable);
        Assert.That(TextOf(Row(AuraHerb)), Does.Contain(expected.Reason));
        UseButton(Row(AuraHerb)).onClick.Invoke();
        Assert.AreEqual(2, warehouse.GetItemCount(AuraHerb));
        Assert.AreEqual(10f, actor.CurrentAura);
        Assert.AreSame(current, actor.CurrentMission);
        Assert.That(Field<TMP_Text>(view, "itemUseFeedbackText").text, Does.Contain(expected.Reason));
    }

    private void Open(NPCRuntime selected, float width, float height)
    {
        GameObject shell = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/Prefab/UI/UIRoot.prefab"));
        created.Add(shell);
        Canvas canvas = shell.GetComponentsInChildren<Canvas>(true).Single(item => item.name == "ScreenCanvas");
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.GetComponent<RectTransform>().sizeDelta = new Vector2(width, height);
        screen = Find(canvas.transform, "ScreenLayer").GetComponent<RectTransform>();
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/UI/Prefabs/Disciple/DiscipleCenter.prefab");
        GameObject instance = Object.Instantiate(prefab, screen, false);
        view = instance.GetComponent<DiscipleCenterView>();
        Assert.NotNull(Field<DiscipleItemUseRowView>(view, "itemUseRowPrefab"), "先运行定向物品区迁移，再验证正式Prefab");
        Assert.NotNull(Field<RectTransform>(view, "itemUseContent"));
        if (Field<DiscipleCenterPresenter>(view, "presenter") == null)
            typeof(DiscipleCenterView).GetMethod("Awake", Private).Invoke(view, null);
        view.OnOpened(new DiscipleCenterContext(selected.CharacterId));
        Rebuild();
    }

    [TestCase(1280f, 720f)]
    [TestCase(1920f, 1080f)]
    public void NingluDates_SelectIndividualTrainingDayAndCancelFromSameRow(float width, float height)
    {
        NPCRuntime actor = Actor(1);
        MonthlyPlanTemplate shared = MonthlyPlanRules.CreateTemplate("共用修炼日");
        MonthlyPlanRules.TrySetDay(shared, 9, MonthlyActivityType.Training, out _);
        MonthlyPlanRules.TrySetDay(shared, 12, MonthlyActivityType.Training, out _);
        MonthlyPlanRules.BindDisciple(shared.id, actor.CharacterId);
        MonthlyPlanRules.BindDisciple(shared.id, Actor(2).CharacterId);
        warehouse.TryAddItem(NingluStock.ItemId, 1);
        Open(actor, width, height);
        DiscipleItemUseRowView row = Row(NingluStock.ItemId);
        AssertRowGeometry(row);
        Button later = row.GetComponentsInChildren<Button>().Single(b => b.name == "下一日");
        ScrollIntoView(OverviewScroll(), later.GetComponent<RectTransform>());
        AssertVisible(OverviewScroll(), later.GetComponent<RectTransform>());
        later.onClick.Invoke();
        Assert.That(UseButton(row).GetComponentInChildren<TMP_Text>().text, Does.Contain("12日"));
        UseButton(row).onClick.Invoke();
        Assert.AreEqual(12, actor.Character.ningluTrainingDay);
        Assert.AreEqual(0, Actor(2).Character.ningluTrainingDay);
        Assert.AreEqual(0, NingluStock.Available);
        Assert.IsFalse(NingluTrainingRules.TrySchedule(Actor(2).CharacterId, 12, out _));
        row = Row(NingluStock.ItemId);
        Assert.That(TextOf(row), Does.Contain("取消用药"));
        UseButton(row).onClick.Invoke();
        Assert.AreEqual(0, actor.Character.ningluTrainingDay);
        Assert.AreEqual(1, NingluStock.Available);
    }

    private void Rebuild()
    {
        Canvas.ForceUpdateCanvases();
        LayoutRebuilder.ForceRebuildLayoutImmediate(screen);
        LayoutRebuilder.ForceRebuildLayoutImmediate(view.GetComponent<RectTransform>());
        foreach (ScrollRect scroll in view.GetComponentsInChildren<ScrollRect>())
            LayoutRebuilder.ForceRebuildLayoutImmediate(scroll.content);
        Canvas.ForceUpdateCanvases();
        LayoutRebuilder.ForceRebuildLayoutImmediate(screen);
        Canvas.ForceUpdateCanvases();
    }

    private void AssertRowGeometry(DiscipleItemUseRowView row)
    {
        RectTransform rect = row.GetComponent<RectTransform>();
        RectTransform button = UseButton(row).GetComponent<RectTransform>();
        Assert.That(button.rect.height, Is.EqualTo(40f).Within(0.5f));
        Assert.That(button.rect.width, Is.GreaterThan(120f));
        Bounds control = BoundsIn(rect, button);
        Assert.That(control.min.x, Is.GreaterThanOrEqualTo(rect.rect.xMin));
        Assert.That(control.max.x, Is.LessThanOrEqualTo(rect.rect.xMax));
        Assert.That(control.min.y, Is.GreaterThanOrEqualTo(rect.rect.yMin - 1f));
        foreach (TMP_Text text in row.GetComponentsInChildren<TMP_Text>())
        {
            if (text.GetComponentInParent<Button>() != null) continue;
            float needed = text.GetPreferredValues(text.text, text.rectTransform.rect.width, float.PositiveInfinity).y;
            Assert.That(text.rectTransform.rect.height, Is.GreaterThanOrEqualTo(needed - 1f), "实际文本不能被固定高度裁切：" + text.text);
            Bounds textBounds = BoundsIn(rect, text.rectTransform);
            Assert.That(textBounds.min.y, Is.GreaterThanOrEqualTo(control.max.y - 1f));
        }
    }

    private static void ScrollIntoView(ScrollRect scroll, RectTransform target)
    {
        Bounds bounds = BoundsIn(scroll.content, target);
        float range = scroll.content.rect.height - scroll.viewport.rect.height;
        float offset = scroll.content.rect.yMax - bounds.center.y - scroll.viewport.rect.height / 2f;
        scroll.verticalNormalizedPosition = range <= 0f ? 1f : 1f - Mathf.Clamp01(offset / range);
        Canvas.ForceUpdateCanvases();
    }

    private static void AssertVisible(ScrollRect scroll, RectTransform target)
    {
        Bounds bounds = BoundsIn(scroll.viewport, target);
        Assert.That(bounds.min.y, Is.GreaterThanOrEqualTo(scroll.viewport.rect.yMin - 1f));
        Assert.That(bounds.max.y, Is.LessThanOrEqualTo(scroll.viewport.rect.yMax + 1f));
        Assert.That(bounds.min.x, Is.GreaterThanOrEqualTo(scroll.viewport.rect.xMin - 1f));
        Assert.That(bounds.max.x, Is.LessThanOrEqualTo(scroll.viewport.rect.xMax + 1f));
    }

    private static Bounds BoundsIn(RectTransform relativeTo, RectTransform target)
    {
        Vector3[] corners = new Vector3[4]; target.GetWorldCorners(corners);
        Bounds bounds = new Bounds(relativeTo.InverseTransformPoint(corners[0]), Vector3.zero);
        for (int index = 1; index < corners.Length; index++) bounds.Encapsulate(relativeTo.InverseTransformPoint(corners[index]));
        return bounds;
    }

    private NPCRuntime Actor(int index) => npcs.GetRuntime("item_ui_" + index.ToString("00"));
    private DiscipleItemUseRowView[] Rows() => view.GetComponentsInChildren<DiscipleItemUseRowView>();
    private DiscipleItemUseRowView Row(string id) => Rows().Single(row => row.name == "ItemUse_" + id);
    private static Button UseButton(DiscipleItemUseRowView row) => Field<Button>(row, "useButton");
    private ScrollRect OverviewScroll() => Field<RectTransform>(view, "itemUseContent").GetComponentInParent<ScrollRect>();
    private ScrollRect ListScroll() => Field<RectTransform>(view, "listContent").GetComponentInParent<ScrollRect>();
    private static string TextOf(Component component) => string.Join("\n", component.GetComponentsInChildren<TMP_Text>().Select(text => text.text));
    private static T Field<T>(object owner, string name) => (T)owner.GetType().GetField(name, Private).GetValue(owner);
    private static Transform Find(Transform root, string name) => root.GetComponentsInChildren<Transform>(true).First(item => item.name == name);
    private static void SetRecovery(NPCRuntime npc, int days) { npc.Character.health = HealthState.HeavyInjury; npc.SetState(NPCState.Injured, days); }
    private T Add<T>() where T : Component { GameObject root = new GameObject("ItemUseUI_" + typeof(T).Name); created.Add(root); return root.AddComponent<T>(); }

    private static void ClearStatics()
    {
        UIManager.Instance = null; NPCManager.Instance = null; PlayerManager.Instance = null;
        WarehouseManager.Instance = null; MissionManager.Instance = null; RewardManager.Instance = null;
        TimeManager.Instance = null; ItemDatabase.Instance = null;
        typeof(EventManager).GetProperty("Instance").SetValue(null, null);
        typeof(SaveManager).GetProperty("Instance").SetValue(null, null);
        ExternalThreatRules.ResetForTests();
    }
}
