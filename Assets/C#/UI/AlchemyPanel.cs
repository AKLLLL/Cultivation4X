using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class AlchemyPanel : MonoBehaviour
{
    private RectTransform panel;
    private RectTransform recipeContent;
    private string pendingMissionId;
    private TimeManager observedTime;
    private WarehouseManager observedWarehouse;
    private PlayerManager observedPlayer;
    private NPCManager observedNPCs;
    private bool refreshPending;
    private bool wasPanelVisible;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (MapTestBootstrap.IsTestScene) return;
        if (FindObjectOfType<AlchemyPanel>() == null)
            new GameObject("AlchemyPanel").AddComponent<AlchemyPanel>();
    }

    private void Awake()
    {
        RuntimeUIFactory.Canvas(gameObject, 845);
        panel = RuntimeUIFactory.Panel(transform, "AlchemyRoom", new Vector2(0.22f, 0.16f), new Vector2(0.78f, 0.84f));
        VerticalLayoutGroup panelLayout = panel.GetComponent<VerticalLayoutGroup>();
        panelLayout.childControlWidth = true;
        panelLayout.childControlHeight = true;
        panelLayout.childForceExpandWidth = true;
        RuntimeUIFactory.Text(panel, "炼丹房", 30, 46);
        recipeContent = RuntimeUIFactory.ScrollContent(panel, "RecipeScroll");
        VerticalLayoutGroup contentLayout = recipeContent.GetComponent<VerticalLayoutGroup>();
        contentLayout.childControlWidth = true;
        contentLayout.childForceExpandWidth = true;
        LayoutElement scrollLayout = recipeContent.GetComponentInParent<ScrollRect>().GetComponent<LayoutElement>();
        scrollLayout.minHeight = 0;
        scrollLayout.preferredHeight = 0;
        AddCloseButton();
        panel.gameObject.SetActive(false);
        BindSceneButton();
    }

    private void Start()
    {
        BindSceneButton();
        BindNotifications();
    }

    private void OnEnable()
    {
        wasPanelVisible = false;
        MarkRefreshPending();
        BindNotifications();
    }

    private void OnDisable()
    {
        UnbindNotifications();
        wasPanelVisible = false;
        MarkRefreshPending();
    }

    private void OnDestroy() => UnbindNotifications();

    private void BindNotifications()
    {
        if (!isActiveAndEnabled) return;
        if (!ReferenceEquals(observedTime, TimeManager.Instance))
        {
            if (!ReferenceEquals(observedTime, null)) observedTime.OnDayPassed -= OnDayPassed;
            observedTime = TimeManager.Instance;
            if (observedTime != null) observedTime.OnDayPassed += OnDayPassed;
            MarkRefreshPending();
        }
        if (!ReferenceEquals(observedWarehouse, WarehouseManager.Instance))
        {
            if (!ReferenceEquals(observedWarehouse, null)) observedWarehouse.OnInventoryChanged -= MarkRefreshPending;
            observedWarehouse = WarehouseManager.Instance;
            if (observedWarehouse != null) observedWarehouse.OnInventoryChanged += MarkRefreshPending;
            MarkRefreshPending();
        }
        if (!ReferenceEquals(observedPlayer, PlayerManager.Instance))
        {
            if (!ReferenceEquals(observedPlayer, null)) observedPlayer.OnFoundingChanged -= MarkRefreshPending;
            observedPlayer = PlayerManager.Instance;
            if (observedPlayer != null) observedPlayer.OnFoundingChanged += MarkRefreshPending;
            MarkRefreshPending();
        }
        if (!ReferenceEquals(observedNPCs, NPCManager.Instance))
        {
            if (!ReferenceEquals(observedNPCs, null)) observedNPCs.OnRosterChanged -= MarkRefreshPending;
            observedNPCs = NPCManager.Instance;
            if (observedNPCs != null) observedNPCs.OnRosterChanged += MarkRefreshPending;
            MarkRefreshPending();
        }
    }

    private void UnbindNotifications()
    {
        if (!ReferenceEquals(observedTime, null)) observedTime.OnDayPassed -= OnDayPassed;
        if (!ReferenceEquals(observedWarehouse, null)) observedWarehouse.OnInventoryChanged -= MarkRefreshPending;
        if (!ReferenceEquals(observedPlayer, null)) observedPlayer.OnFoundingChanged -= MarkRefreshPending;
        if (!ReferenceEquals(observedNPCs, null)) observedNPCs.OnRosterChanged -= MarkRefreshPending;
        observedTime = null;
        observedWarehouse = null;
        observedPlayer = null;
        observedNPCs = null;
    }

    private void MarkRefreshPending() => refreshPending = true;
    private void OnDayPassed(int _) => MarkRefreshPending();

    private void LateUpdate()
    {
        if (!isActiveAndEnabled) return;
        BindNotifications();
        bool visible = panel != null && panel.gameObject.activeInHierarchy;
        if (visible && !wasPanelVisible) MarkRefreshPending();
        wasPanelVisible = visible;
        RefreshIfReady(true);
    }

    private void RefreshAfterInteraction()
    {
        MarkRefreshPending();
        RefreshIfReady(false);
    }

    private void RefreshIfReady(bool preservePosition)
    {
        if (!refreshPending || panel == null || !panel.gameObject.activeInHierarchy ||
            TimeManager.Instance?.IsAdvancingDay == true) return;
        ScrollRect scroll = recipeContent.GetComponentInParent<ScrollRect>();
        float oldExcess = Mathf.Max(0f, scroll.content.rect.height - scroll.viewport.rect.height);
        float offset = oldExcess * (1f - Mathf.Clamp01(scroll.verticalNormalizedPosition));
        refreshPending = false;
        Refresh();
        if (!preservePosition) return;
        Canvas.ForceUpdateCanvases();
        LayoutRebuilder.ForceRebuildLayoutImmediate(panel);
        Canvas.ForceUpdateCanvases();
        float newExcess = Mathf.Max(0f, scroll.content.rect.height - scroll.viewport.rect.height);
        scroll.StopMovement();
        scroll.verticalNormalizedPosition = newExcess <= 0f ? 1f : 1f - Mathf.Clamp01(offset / newExcess);
    }

    private void BindSceneButton()
    {
        GameObject buttonObject = GameObject.Find("Button_AlchemyRoom");
        Button button = buttonObject == null ? null : buttonObject.GetComponent<Button>();
        if (button == null) return;
        button.onClick.RemoveListener(Open);
        button.onClick.AddListener(Open);
    }

    private void Open()
    {
        BindNotifications();
        pendingMissionId = null;
        if (UIManager.Instance != null) UIManager.Instance.OpenPanel(panel.gameObject);
        else panel.gameObject.SetActive(true);
        wasPanelVisible = panel.gameObject.activeInHierarchy;
        RefreshAfterInteraction();
        recipeContent.GetComponentInParent<ScrollRect>().verticalNormalizedPosition = 1f;
    }

    public void OpenFromSectLayout() => Open();

    private void Refresh()
    {
        if (panel == null) return;
        for (int i = recipeContent.childCount - 1; i >= 0; i--)
        {
            GameObject child = recipeContent.GetChild(i).gameObject;
            child.SetActive(false);
            if (Application.isPlaying) Destroy(child);
            else DestroyImmediate(child);
        }
        if (MissionManager.Instance == null || NPCManager.Instance == null || PlayerManager.Instance == null || WarehouseManager.Instance == null)
        {
            RuntimeUIFactory.Text(recipeContent, "炼丹系统尚未初始化。", 18, 42);
            return;
        }
        IReadOnlyList<MissionData> recipes = ProductionCatalog.GetVisibleRecipes(FacilityType.AlchemyRoom);
        if (!recipes.Any(recipe => recipe.id == pendingMissionId)) pendingMissionId = null;
        if (recipes.Count == 0)
        {
            RuntimeUIFactory.Text(recipeContent, "当前暂无已开放的炼丹配方。", 18, 42);
            return;
        }

        Mission running = ActionAvailabilityRules.GetFacilityOccupant(FacilityType.AlchemyRoom);
        if (running != null)
        {
            pendingMissionId = null;
            RuntimeUIFactory.Text(recipeContent,
                $"当前炼丹：{running.Data.name}（{running.AssignedNPC?.Character.displayName}）\n剩余 {running.RemainingDays} 天",
                18, 68);
        }
        foreach (MissionData data in recipes)
        {
            RectTransform card = RuntimeUIFactory.InfoCard(recipeContent, "RecipeCard_" + data.id);
            ActionAvailability availability = ActionAvailabilityRules.QueryMission(data, null, ActionDecisionContext.ForPlayer());
            RuntimeUIFactory.Text(card,
                $"{data.name}\n耗时 {availability.Duration} 天｜消耗 {FormatCosts(data)}\n产出 {FormatOutputs(data)}",
                18, 82);
            Button start = RuntimeUIFactory.Button(card, availability.CanSelect
                ? $"派遣弟子：{data.name}" : availability.Reason, 42);
            start.name = "Recipe_" + data.id;
            start.interactable = availability.CanSelect;
            string missionId = data.id;
            start.onClick.AddListener(() => { pendingMissionId = missionId; RefreshAfterInteraction(); });
            if (pendingMissionId == data.id) AddNpcChoices(card, data.id);
        }
    }

    private void AddNpcChoices(Transform parent, string missionId)
    {
        RuntimeUIFactory.Text(parent, "选择炼丹弟子：", 18, 34);
        List<NPCRuntime> living = NPCManager.Instance.GetLivingNPC();
        bool added = false;
        foreach (NPCRuntime npc in living)
        {
            if (!MissionManager.Instance.CanDispatchOrCancelAutonomous(npc)) continue;
            added = true;
            bool canStart = MissionManager.Instance.CanTriggerMission(missionId, npc, out string reason);
            Button button = RuntimeUIFactory.Button(parent, canStart ? npc.Character.displayName : $"{npc.Character.displayName}（{reason}）", 38);
            button.name = "Actor_" + npc.CharacterId;
            button.interactable = canStart;
            button.onClick.AddListener(() =>
            {
                if (!MissionManager.Instance.TryTriggerMission(missionId, npc, out string submitReason))
                { Debug.LogWarning(submitReason); RefreshAfterInteraction(); return; }
                pendingMissionId = null;
                RefreshAfterInteraction();
            });
        }
        if (!added) RuntimeUIFactory.Text(parent, "暂无可派遣弟子。", 18, 34);
    }

    private static string FormatCosts(MissionData data)
    {
        if (!ActionAvailabilityRules.TryGetMissionCosts(data, out Dictionary<string, long> costs, out string reason))
            return reason;
        if (costs.Count == 0) return "无材料";
        return string.Join("、", costs.Select(item => $"{ItemName(item.Key)} x{item.Value}"));
    }

    private static string FormatOutputs(MissionData data)
    {
        IEnumerable<string> outputs = ActionAvailabilityRules.GetActualItemRewards(data)
            .Where(item => item != null && item.count > 0 && !string.IsNullOrWhiteSpace(item.itemId))
            .GroupBy(item => item.itemId)
            .Select(group => $"{ItemName(group.Key)} x{group.Sum(item => (long)item.count)}");
        string text = string.Join("、", outputs);
        return string.IsNullOrEmpty(text) ? "无" : text;
    }

    private static string ItemName(string itemId) => ItemDatabase.FindDefinition(itemId)?.itemName ?? itemId;

    private void AddCloseButton()
    {
        Button close = RuntimeUIFactory.Button(panel, "关闭", 40);
        close.name = "CloseButton";
        close.onClick.AddListener(() =>
        {
            if (UIManager.Instance != null) UIManager.Instance.ClosePanel(panel.gameObject);
            else panel.gameObject.SetActive(false);
        });
    }
}
