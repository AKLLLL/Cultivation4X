using System.Linq;

public sealed class DiscipleCenterPresenter
{
    private readonly DiscipleCenterView view;
    private string selectedCharacterId;
    private string renderedActivityLabel;
    private int? selectedGrowthMonthIndex;
    private bool subscribed;
    private WarehouseManager subscribedWarehouse;
    private string itemUseFeedback;

    public DiscipleCenterPresenter(DiscipleCenterView view)
    {
        this.view = view;
    }

    public void Open(string characterId)
    {
        itemUseFeedback = null;
        if (!string.IsNullOrWhiteSpace(characterId)) selectedCharacterId = characterId;
        Subscribe();
        Refresh();
    }

    public void Select(string characterId)
    {
        selectedCharacterId = characterId;
        itemUseFeedback = null;
        Refresh();
    }

    public void UseItem(string itemId)
    {
        ItemUseService.TryUse(itemId, selectedCharacterId, out ItemUseResult result);
        itemUseFeedback = result.Success
            ? result.Preview.Summary + (string.IsNullOrWhiteSpace(result.Reason) ? string.Empty : "\n" + result.Reason)
            : result.Reason;
        Refresh();
    }

    public void MoveGrowthPeriod(int offset)
    {
        PlayerData player = PlayerManager.Instance?.playerData;
        int current = player?.growthFeedback?.activeMonthIndex ?? 1;
        System.Collections.Generic.List<int> available = (player?.growthFeedback?.reports ??
                new System.Collections.Generic.List<SectMonthlyReport>())
            .ConvertAll(item => item.monthIndex);
        available.Add(current);
        available.Sort();
        int selected = selectedGrowthMonthIndex ?? current;
        int index = available.IndexOf(selected);
        int next = UnityEngine.Mathf.Clamp(index + offset, 0, available.Count - 1);
        selectedGrowthMonthIndex = available[next];
        Refresh();
    }

    internal void ScheduleDose(int day)
    {
        itemUseFeedback = NingluTrainingRules.TrySchedule(selectedCharacterId, day, out string reason)
            ? $"已安排在{GameCalendarRules.FromActiveDay(day, 0f).DateLabel}服用凝露草" : reason;
        Refresh();
    }

    internal void CancelDose()
    {
        itemUseFeedback = NingluTrainingRules.TryCancel(selectedCharacterId, out string reason)
            ? "已取消用药，凝露草可重新安排" : reason;
        Refresh();
    }

    public void Close()
    {
        if (!subscribed) return;
        if (NPCManager.Instance != null) NPCManager.Instance.OnRosterChanged -= Refresh;
        if (TimeManager.Instance != null) TimeManager.Instance.OnDayPassed -= HandleDayPassed;
        if (TimeManager.Instance != null) TimeManager.Instance.OnDayStarted -= HandleDayStarted;
        if (TimeManager.Instance != null) TimeManager.Instance.OnTimeChanged -= HandleTimeChanged;
        MonthlyPlanRules.OnPlansChanged -= Refresh;
        if (subscribedWarehouse != null) subscribedWarehouse.OnInventoryChanged -= Refresh;
        subscribedWarehouse = null;
        subscribed = false;
    }

    private void Subscribe()
    {
        if (subscribed) return;
        if (NPCManager.Instance != null) NPCManager.Instance.OnRosterChanged += Refresh;
        if (TimeManager.Instance != null) TimeManager.Instance.OnDayPassed += HandleDayPassed;
        if (TimeManager.Instance != null) TimeManager.Instance.OnDayStarted += HandleDayStarted;
        if (TimeManager.Instance != null) TimeManager.Instance.OnTimeChanged += HandleTimeChanged;
        MonthlyPlanRules.OnPlansChanged += Refresh;
        subscribedWarehouse = WarehouseManager.Instance;
        if (subscribedWarehouse != null) subscribedWarehouse.OnInventoryChanged += Refresh;
        subscribed = true;
    }

    private void HandleDayPassed(int _) => Refresh();

    private void HandleDayStarted(GameDateTime _) => Refresh();

    private void HandleTimeChanged(GameDateTime _)
    {
        string currentActivityLabel = CurrentActivityLabel();
        if (!string.Equals(currentActivityLabel, renderedActivityLabel, System.StringComparison.Ordinal)) Refresh();
    }

    private string CurrentActivityLabel() => string.Join("|",
        (NPCManager.Instance?.GetLivingNPC() ?? Enumerable.Empty<NPCRuntime>())
        .Select(npc => $"{npc.CharacterId}:{TimeManager.Instance?.GetCurrentActivityLabel(npc.CharacterId)}"));

    private void Refresh()
    {
        DiscipleCenterSnapshot snapshot = DiscipleCenterSnapshotBuilder.Build(selectedCharacterId, selectedGrowthMonthIndex);
        selectedCharacterId = snapshot.selectedCharacterId;
        selectedGrowthMonthIndex = snapshot.growthMonthIndex;
        renderedActivityLabel = CurrentActivityLabel();
        snapshot.itemUseFeedback = itemUseFeedback;
        view.Render(snapshot);
    }
}
