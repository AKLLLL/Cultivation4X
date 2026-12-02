using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public sealed class DiscipleCenterView : UIWindowView
{
    [SerializeField] private RectTransform listContent;
    [SerializeField] private DiscipleListItemView listItemPrefab;
    [SerializeField] private TMP_Text emptyText;
    [SerializeField] private TMP_Text nameText;
    [SerializeField] private TMP_Text realmText;
    [SerializeField] private TMP_Text ageText;
    [SerializeField] private TMP_Text stateText;
    [SerializeField] private TMP_Text healthText;
    [SerializeField] private Image naqiFill;
    [SerializeField] private TMP_Text naqiText;
    [SerializeField] private Image masteryFill;
    [SerializeField] private TMP_Text masteryText;
    [SerializeField] private TMP_Text mentalText;
    [SerializeField] private TMP_Text dailyAuraText;
    [SerializeField] private TMP_Text abilitiesText;
    [SerializeField] private TMP_Text relationshipsText;
    [SerializeField] private TMP_Text growthText;
    [SerializeField] private TMP_Text growthPeriodText;
    [SerializeField] private Button previousGrowthButton;
    [SerializeField] private Button nextGrowthButton;
    [SerializeField] private RectTransform historyContent;
    [SerializeField] private DiscipleHistoryItemView historyItemPrefab;
    [SerializeField] private TMP_Text historyEmptyText;
    [SerializeField] private TMP_Text currentActionText;
    [SerializeField] private TMP_Text currentPlanText;
    [SerializeField] private TMP_Text nextPlanText;
    [SerializeField] private Button[] tabButtons;
    [SerializeField] private GameObject[] tabPages;
    [SerializeField] private RectTransform itemUseContent;
    [SerializeField] private DiscipleItemUseRowView itemUseRowPrefab;
    [SerializeField] private TMP_Text itemUseEmptyText;
    [SerializeField] private TMP_Text itemUseFeedbackText;

    private readonly List<DiscipleListItemView> items = new List<DiscipleListItemView>();
    private readonly List<DiscipleHistoryItemView> historyItems = new List<DiscipleHistoryItemView>();
    private readonly List<DiscipleItemUseRowView> itemUseRows = new List<DiscipleItemUseRowView>();
    private DiscipleCenterPresenter presenter;
    private int currentTab;
    private string dosePickerCharacterId;
    private int dosePickerDay;

    public void Configure(RectTransform newListContent, DiscipleListItemView newListItemPrefab,
        TMP_Text newEmptyText, TMP_Text newNameText, TMP_Text newRealmText, TMP_Text newAgeText,
        TMP_Text newStateText, TMP_Text newHealthText, Image newNaqiFill, TMP_Text newNaqiText,
        Image newMasteryFill, TMP_Text newMasteryText, TMP_Text newMentalText,
        TMP_Text newDailyAuraText, TMP_Text newAbilitiesText, TMP_Text newRelationshipsText,
        TMP_Text newGrowthText, TMP_Text newGrowthPeriodText, Button newPreviousGrowthButton,
        Button newNextGrowthButton,
        RectTransform newHistoryContent,
        DiscipleHistoryItemView newHistoryItemPrefab, TMP_Text newHistoryEmptyText,
        TMP_Text newCurrentActionText, TMP_Text newCurrentPlanText, TMP_Text newNextPlanText,
        Button[] newTabButtons, GameObject[] newTabPages)
    {
        listContent = newListContent;
        listItemPrefab = newListItemPrefab;
        emptyText = newEmptyText;
        nameText = newNameText;
        realmText = newRealmText;
        ageText = newAgeText;
        stateText = newStateText;
        healthText = newHealthText;
        naqiFill = newNaqiFill;
        naqiText = newNaqiText;
        masteryFill = newMasteryFill;
        masteryText = newMasteryText;
        mentalText = newMentalText;
        dailyAuraText = newDailyAuraText;
        abilitiesText = newAbilitiesText;
        relationshipsText = newRelationshipsText;
        growthText = newGrowthText;
        growthPeriodText = newGrowthPeriodText;
        previousGrowthButton = newPreviousGrowthButton;
        nextGrowthButton = newNextGrowthButton;
        historyContent = newHistoryContent;
        historyItemPrefab = newHistoryItemPrefab;
        historyEmptyText = newHistoryEmptyText;
        currentActionText = newCurrentActionText;
        currentPlanText = newCurrentPlanText;
        nextPlanText = newNextPlanText;
        tabButtons = newTabButtons;
        tabPages = newTabPages;
    }

    public void ConfigureItemUse(RectTransform content, DiscipleItemUseRowView rowPrefab,
        TMP_Text empty, TMP_Text feedback)
    {
        itemUseContent = content;
        itemUseRowPrefab = rowPrefab;
        itemUseEmptyText = empty;
        itemUseFeedbackText = feedback;
    }

    private void Awake()
    {
        presenter = new DiscipleCenterPresenter(this);
        previousGrowthButton?.onClick.AddListener(() => presenter.MoveGrowthPeriod(-1));
        nextGrowthButton?.onClick.AddListener(() => presenter.MoveGrowthPeriod(1));
        for (int index = 0; index < (tabButtons?.Length ?? 0); index++)
        {
            int captured = index;
            tabButtons[index].onClick.AddListener(() => SelectTab(captured));
        }
    }

    public override void OnOpened(IUIWindowContext context)
    {
        presenter.Open((context as DiscipleCenterContext)?.CharacterId);
        SelectTab(currentTab);
    }

    public override void OnClosed()
    {
        presenter.Close();
    }

    private void OnDestroy() => presenter?.Close();

    public void Render(DiscipleCenterSnapshot snapshot)
    {
        Dictionary<ScrollRect, Vector2> scrollPositions = new Dictionary<ScrollRect, Vector2>();
        foreach (ScrollRect scroll in GetComponentsInChildren<ScrollRect>(true))
            scrollPositions[scroll] = scroll.normalizedPosition;
        ClearList();
        foreach (DiscipleListItemSnapshot item in snapshot.disciples)
        {
            DiscipleListItemView row = Instantiate(listItemPrefab, listContent);
            row.Bind(item, item.characterId == snapshot.selectedCharacterId,
                () => presenter.Select(item.characterId));
            items.Add(row);
        }

        bool hasSelection = snapshot.HasSelection;
        if (emptyText != null) emptyText.gameObject.SetActive(!hasSelection);
        ConfigureSingleLine(nameText);
        ConfigureSingleLine(realmText);
        ConfigureSingleLine(ageText);
        ConfigureSingleLine(stateText);
        ConfigureSingleLine(healthText);
        Set(nameText, hasSelection ? snapshot.name : "暂无弟子");
        Set(realmText, hasSelection ? $"境界：{snapshot.realm}" : string.Empty);
        Set(ageText, hasSelection ? $"年龄：{snapshot.age}" : string.Empty);
        SetTag(stateText, hasSelection ? snapshot.state : "无", StateColor(snapshot.state));
        SetTag(healthText, hasSelection ? snapshot.health : "无", HealthColor(snapshot.health));
        SetProgress(naqiFill, naqiText, snapshot.naqiProgress);
        SetTechniqueProgress(masteryFill, masteryText, snapshot.techniqueUnderstanding,
            hasSelection ? snapshot.techniqueStage : string.Empty);
        SetCultivationSummary(mentalText, hasSelection, snapshot);
        Set(dailyAuraText, hasSelection ? $"当前灵气：{snapshot.currentAura:0.0} / {snapshot.auraCapacity:0.0}　控制 {snapshot.auraControl:0.0}　疲劳 {snapshot.fatigue:0.0}" : string.Empty);
        Set(abilitiesText, snapshot.abilities);
        Set(relationshipsText, snapshot.relationships);
        Set(growthText, snapshot.growth);
        Set(growthPeriodText, snapshot.growthPeriodLabel);
        if (previousGrowthButton != null) previousGrowthButton.interactable = snapshot.canShowPreviousGrowth;
        if (nextGrowthButton != null) nextGrowthButton.interactable = snapshot.canShowNextGrowth;
        RenderHistory(snapshot.historyItems);
        Set(currentActionText, hasSelection ? snapshot.currentAction : "暂无当前行动");
        Set(currentPlanText, hasSelection ? snapshot.currentPlan : "暂无本月计划");
        Set(nextPlanText, hasSelection ? snapshot.nextPlan : "暂无明日安排");
        RenderUsableItems(snapshot);
        RestoreScrollPositions(scrollPositions);
    }

    private void RenderUsableItems(DiscipleCenterSnapshot snapshot)
    {
        if (dosePickerCharacterId != snapshot.selectedCharacterId)
        {
            dosePickerCharacterId = snapshot.selectedCharacterId;
            dosePickerDay = 0;
        }
        foreach (DiscipleItemUseRowView row in itemUseRows)
            if (row != null) RemoveRow(row.gameObject);
        itemUseRows.Clear();
        bool empty = snapshot.usableItems.Count == 0;
        if (itemUseEmptyText != null)
        {
            itemUseEmptyText.text = snapshot.HasSelection ? "仓库中暂无可使用物品。" : "请选择弟子。";
            itemUseEmptyText.gameObject.SetActive(empty);
        }
        if (itemUseFeedbackText != null)
        {
            itemUseFeedbackText.text = snapshot.itemUseFeedback ?? string.Empty;
            itemUseFeedbackText.gameObject.SetActive(!string.IsNullOrWhiteSpace(snapshot.itemUseFeedback));
        }
        if (itemUseContent == null || itemUseRowPrefab == null) return;
        foreach (DiscipleItemUseSnapshot item in snapshot.usableItems)
        {
            DiscipleItemUseRowView row = Instantiate(itemUseRowPrefab, itemUseContent);
            row.name = "ItemUse_" + item.itemId;
            if (item.itemId == NingluStock.ItemId)
                row.BindScheduledDose(item, dosePickerDay, day => dosePickerDay = day,
                    presenter.ScheduleDose, presenter.CancelDose);
            else row.Bind(item, () => presenter.UseItem(item.itemId));
            itemUseRows.Add(row);
        }
    }

    private void RestoreScrollPositions(Dictionary<ScrollRect, Vector2> positions)
    {
        if (positions.Count == 0) return;
        Canvas.ForceUpdateCanvases();
        if (transform is RectTransform root) LayoutRebuilder.ForceRebuildLayoutImmediate(root);
        foreach (ScrollRect scroll in positions.Keys)
            if (scroll != null && scroll.content != null && scroll.gameObject.activeInHierarchy)
                LayoutRebuilder.ForceRebuildLayoutImmediate(scroll.content);
        Canvas.ForceUpdateCanvases();
        foreach (KeyValuePair<ScrollRect, Vector2> entry in positions)
            if (entry.Key != null) entry.Key.normalizedPosition = entry.Value;
    }

    private void SelectTab(int index)
    {
        if (tabPages == null || tabPages.Length == 0) return;
        currentTab = Mathf.Clamp(index, 0, tabPages.Length - 1);
        for (int pageIndex = 0; pageIndex < tabPages.Length; pageIndex++)
        {
            if (tabPages[pageIndex] != null) tabPages[pageIndex].SetActive(pageIndex == currentTab);
            if (tabButtons != null && pageIndex < tabButtons.Length && tabButtons[pageIndex] != null)
            {
                Image image = tabButtons[pageIndex].GetComponent<Image>();
                if (image != null) image.color = pageIndex == currentTab
                    ? new Color(0.43f, 0.34f, 0.15f, 1f)
                    : new Color(0.095f, 0.14f, 0.11f, 1f);
            }
        }
    }

    private void ClearList()
    {
        foreach (DiscipleListItemView item in items)
            if (item != null) RemoveRow(item.gameObject);
        items.Clear();
    }

    private void RenderHistory(IReadOnlyList<DiscipleHistoryItemSnapshot> snapshots)
    {
        foreach (DiscipleHistoryItemView item in historyItems)
            if (item != null) RemoveRow(item.gameObject);
        historyItems.Clear();
        bool empty = snapshots == null || snapshots.Count == 0;
        if (historyEmptyText != null) historyEmptyText.gameObject.SetActive(empty);
        if (empty || historyItemPrefab == null || historyContent == null) return;
        foreach (DiscipleHistoryItemSnapshot snapshot in snapshots)
        {
            DiscipleHistoryItemView row = Instantiate(historyItemPrefab, historyContent);
            row.Bind(snapshot);
            historyItems.Add(row);
        }
    }

    private static void RemoveRow(GameObject row)
    {
        row.SetActive(false);
        if (Application.isPlaying) Destroy(row);
        else DestroyImmediate(row);
    }

    private static void SetProgress(Image fill, TMP_Text value, float progress)
    {
        float normalized = Mathf.Clamp01(progress / 100f);
        if (fill != null) fill.rectTransform.anchorMax = new Vector2(normalized, 1f);
        if (value != null) value.text = $"{progress:0.0}%";
    }

    private static void SetTechniqueProgress(Image fill, TMP_Text value, float progress, string stage)
    {
        float normalized = Mathf.Clamp01(progress / 100f);
        if (fill != null) fill.rectTransform.anchorMax = new Vector2(normalized, 1f);
        if (value == null) return;
        value.text = string.IsNullOrWhiteSpace(stage)
            ? string.Empty
            : $"{stage} · {progress:0.0}%";
        LayoutElement valueSize = value.GetComponent<LayoutElement>();
        if (valueSize != null)
        {
            valueSize.minWidth = 100f;
            valueSize.preferredWidth = 100f;
        }

        Transform row = value.transform.parent;
        if (row == null) return;
        foreach (TMP_Text text in row.GetComponentsInChildren<TMP_Text>(true))
        {
            if (text == value) continue;
            text.text = "功法理解";
            LayoutElement labelSize = text.GetComponent<LayoutElement>();
            if (labelSize != null)
            {
                labelSize.minWidth = 68f;
                labelSize.preferredWidth = 68f;
            }
            break;
        }
    }

    private static void SetCultivationSummary(TMP_Text text, bool hasSelection,
        DiscipleCenterSnapshot snapshot)
    {
        if (text == null) return;
        text.text = hasSelection
            ? $"主修功法：{snapshot.mainTechniqueName}\n心境：{snapshot.mentalState} / {DiscipleMentalStateRules.MaxMentalState}"
            : string.Empty;
        text.enableWordWrapping = false;
        LayoutElement size = text.GetComponent<LayoutElement>();
        if (size == null) return;
        size.minHeight = 54f;
        size.preferredHeight = 54f;
    }

    private static void SetTag(TMP_Text text, string value, Color background)
    {
        Set(text, value);
        Image image = text == null ? null : text.transform.parent.GetComponent<Image>();
        if (image != null) image.color = background;
    }

    private static Color StateColor(string state)
    {
        if (state == "空闲") return new Color(0.13f, 0.34f, 0.23f, 1f);
        if (state == "养伤") return new Color(0.45f, 0.16f, 0.12f, 1f);
        return new Color(0.42f, 0.32f, 0.10f, 1f);
    }

    private static Color HealthColor(string health) => health == "健康"
        ? new Color(0.12f, 0.28f, 0.20f, 1f)
        : new Color(0.42f, 0.18f, 0.13f, 1f);

    private static void Set(TMP_Text target, string value)
    {
        if (target != null) target.text = string.IsNullOrWhiteSpace(value) ? "无" : value;
    }

    private static void ConfigureSingleLine(TMP_Text text)
    {
        if (text == null) return;
        text.enableWordWrapping = false;
        text.overflowMode = TextOverflowModes.Ellipsis;
    }
}
