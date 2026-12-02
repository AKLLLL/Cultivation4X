using System;
using System.Collections.Generic;
using System.Linq;
using Cultivation4X.WorldMap;
using UnityEngine;

/// <summary>
/// 游戏时间管理器。
/// 负责现实秒到当日进度的换算、日历节点与唯一日结编排。
/// </summary>
public class TimeManager : MonoBehaviour
{
    public static TimeManager Instance;

    /// <summary>
    /// 当前是第几天。
    /// </summary>
    public int CurrentDay { get; private set; } = 0;
    public int ActiveDay => CurrentDay + 1;
    public float DayProgress { get; private set; }
    // 只供旧表现调用方换算；小时不再决定行动、派遣或结算。
    public float CurrentHour => DayProgress * 24f;
    public bool IsAdvancingDay => isAdvancingDay;
    public bool IsSavingCompletedDay { get; private set; }
    public bool HasSettlementFailed => (PauseReasons & PauseReason.SettlementFailure) != 0;
    public int SettlementDay => isAdvancingDay && !publishingCompletedDay ? settlingDay : ActiveDay;
    public float SelectedSpeed { get; private set; } = 1f;
    public PauseReason PauseReasons { get; private set; } = PauseReason.Player | PauseReason.FlowState;
    public bool IsPaused => PauseReasons != PauseReason.None;
    public GameDateTime CurrentDateTime => GameCalendarRules.FromActiveDay(ActiveDay, CurrentHour);

    /// <summary>
    /// 每经过一天触发一次。
    /// 参数：当前天数。
    /// </summary>
    public event Action<int> OnDayPassed;
    public event Action<DaySettlementSummary> OnDaySettlementReady;
    public event Action<GameDateTime> OnTimeChanged;
    public event Action<GameDateTime> OnHourChanged;
    public event Action<GameDateTime> OnDayStarted;
    public event Action<GameDateTime> OnDayEnding;
    public event Action<DaySettlementSummary> OnDayEnded;
    public event Action<GameDateTime> OnMonthStarted;
    public event Action<DaySettlementSummary> OnMonthEnded;
    private readonly System.Collections.Generic.Dictionary<string, int> preAdvanceItemChanges =
        new System.Collections.Generic.Dictionary<string, int>(StringComparer.Ordinal);
    private readonly System.Collections.Generic.List<string> threatNotices = new System.Collections.Generic.List<string>();
    private bool isAdvancingDay;
    private int settlingDay;
    private bool publishingCompletedDay;
    private DailyScheduleState dailySchedule;
    private readonly Dictionary<string, DayOccupationSnapshot> dayOccupations =
        new Dictionary<string, DayOccupationSnapshot>(StringComparer.Ordinal);
    private WorldTimeConfig config;
    public DaySettlementSummary UnreadDaySettlement { get; private set; }
    public bool IsSettlementOpen { get; private set; }

    private void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
            config = WorldTimeConfigLoader.Load();
        }
        else
        {
            Destroy(gameObject);
        }
    }

    private void Update() => AdvanceRealtimeSeconds(Time.unscaledDeltaTime);

    /// <summary>兼容旧场景按钮；与正式日制相同，不能绕过任何暂停条件。</summary>
    public void EndDay() => AdvanceDays(1);

    public void PauseByPlayer()
    {
        PauseReasons |= PauseReason.Player;
        NotifyTimeChanged();
    }

    public bool TrySetSpeed(float multiplier, out string reason)
    {
        config = config ?? WorldTimeConfigLoader.Load();
        if (!config.speedMultipliers.Any(value => Mathf.Approximately(value, multiplier)))
        {
            reason = "时间倍率无效";
            return false;
        }
        SynchronizePauseReasons();
        PauseReason blocking = PauseReasons & ~PauseReason.Player;
        if (blocking != PauseReason.None || isAdvancingDay)
        {
            reason = isAdvancingDay ? "正在结算当天" : PauseReasonLabel(blocking);
            return false;
        }
        SelectedSpeed = multiplier;
        PauseReasons &= ~PauseReason.Player;
        reason = null;
        NotifyTimeChanged();
        return true;
    }

    public void AcknowledgeMonthEnd()
    {
        PauseReasons &= ~PauseReason.MonthEnd;
        PauseReasons |= PauseReason.Player;
        NotifyTimeChanged();
    }

    public string PauseReasonText() => PauseReasonLabel(PauseReasons);
    public void AdvanceRealtimeSeconds(float seconds) => AdvanceElapsedSeconds(seconds, false);

    // 测试入口只豁免玩家主动暂停和未创建正式会话；选择、月末与失败仍然阻止推进。
    public void AdvanceRealtimeSecondsForTesting(float seconds) => AdvanceElapsedSeconds(seconds, true);
    public void AdvanceOneHourForTesting() => AdvanceProgressInternal(1f / 24f, true);
    public void AdvanceOneDayForTesting() => AdvanceProgressInternal(1f - DayProgress, true);
    public int AdvanceDaysForTesting(int days) => AdvanceDaysInternal(days, true);
    public int AdvanceDays(int days) => AdvanceDaysInternal(days, false);
    public int AdvanceMonthsForTesting(int months) =>
        AdvanceDaysForTesting(Mathf.Max(0, months) * GameCalendarRules.DaysPerMonth);

    private int AdvanceDaysInternal(int days, bool testing)
    {
        int before = CurrentDay;
        for (int index = 0; index < Mathf.Max(0, days); index++)
        {
            int previous = CurrentDay;
            AdvanceProgressInternal(1f - DayProgress, testing);
            if (CurrentDay == previous || HasSettlementFailed) break;
        }
        return CurrentDay - before;
    }

    public DailyScheduleState GetDailySchedule() =>
        isAdvancingDay && !publishingCompletedDay ? dailySchedule : BuildDailySchedule(ActiveDay);

    public DiscipleDailySchedule GetSchedule(string characterId)
    {
        if (isAdvancingDay && !publishingCompletedDay) return dailySchedule?.Get(characterId);
        NPCRuntime npc = NPCManager.Instance?.GetRuntime(characterId);
        return npc == null ? null : BuildScheduleEntry(npc, ActiveDay);
    }

    public string GetCurrentActivityLabel(string characterId) =>
        DiscipleCurrentStateBuilder.Build(NPCManager.Instance?.GetRuntime(characterId))?.currentActionDisplayName ?? "自由活动";

    public bool TryGetLockedActivity(string characterId, int day, out MonthlyActivityType activity,
        out string cultivationActionId)
    {
        DiscipleDailySchedule entry = isAdvancingDay && dailySchedule?.day == day
            ? dailySchedule.Get(characterId) : null;
        if (entry == null)
        {
            activity = default;
            cultivationActionId = null;
            return false;
        }
        activity = entry.activity;
        cultivationActionId = entry.cultivationActionId;
        return true;
    }

    public DayOccupationSnapshot GetLockedOccupationSnapshot(string characterId, int day)
    {
        if (!isAdvancingDay || publishingCompletedDay || day != settlingDay ||
            string.IsNullOrWhiteSpace(characterId)) return null;
        return dayOccupations.TryGetValue(characterId, out DayOccupationSnapshot snapshot) ? snapshot : null;
    }

    public WorldTimeSaveData CaptureWorldTime() => new WorldTimeSaveData
    {
        dayProgress = DayProgress,
        selectedSpeed = SelectedSpeed,
        pendingItemChanges = preAdvanceItemChanges.OrderBy(item => item.Key, StringComparer.Ordinal)
            .Where(item => item.Value != 0).Select(item => new ItemDayChange
            { itemId = item.Key, countChange = item.Value }).ToList()
    };

    public void RestoreWorldTime(WorldTimeSaveData state)
    {
        Dictionary<string, int> restoredChanges = (state?.pendingItemChanges ?? new List<ItemDayChange>())
            .ToDictionary(item => item.itemId, item => item.countChange, StringComparer.Ordinal);
        dayOccupations.Clear();
        config = config ?? WorldTimeConfigLoader.Load();
        DayProgress = Mathf.Clamp(state?.dayProgress ?? 0f, 0f, 0.999999f);
        float requestedSpeed = state?.selectedSpeed ?? 1f;
        SelectedSpeed = config.speedMultipliers.Any(value => Mathf.Approximately(value, requestedSpeed))
            ? requestedSpeed : 1f;
        dailySchedule = null;
        isAdvancingDay = false;
        publishingCompletedDay = false;
        IsSavingCompletedDay = false;
        preAdvanceItemChanges.Clear();
        foreach (var change in restoredChanges) preAdvanceItemChanges.Add(change.Key, change.Value);
        threatNotices.Clear();
        PauseReasons = PauseReason.Player | PauseReason.FlowState;
        NotifyTimeChanged();
    }

    public void ResetForNewGame()
    {
        dayOccupations.Clear();
        config = config ?? WorldTimeConfigLoader.Load();
        CurrentDay = 0;
        DayProgress = 0f;
        SelectedSpeed = 1f;
        dailySchedule = null;
        isAdvancingDay = false;
        publishingCompletedDay = false;
        IsSavingCompletedDay = false;
        preAdvanceItemChanges.Clear();
        threatNotices.Clear();
        UnreadDaySettlement = null;
        IsSettlementOpen = false;
        PauseReasons = PauseReason.Player | PauseReason.FlowState;
        NotifyTimeChanged();
    }

    public void MarkSettlementFailed()
    {
        IsSavingCompletedDay = false;
        PauseReasons |= PauseReason.SettlementFailure | PauseReason.Player;
        NotifyTimeChanged();
    }

    private void AdvanceElapsedSeconds(float seconds, bool testing)
    {
        if (seconds <= 0f || float.IsNaN(seconds) || float.IsInfinity(seconds)) return;
        config = config ?? WorldTimeConfigLoader.Load();
        AdvanceProgressInternal(seconds * SelectedSpeed / config.secondsPerDay, testing);
    }

    private void AdvanceProgressInternal(float progress, bool testing)
    {
        if (progress <= 0f || float.IsNaN(progress) || float.IsInfinity(progress) ||
            isAdvancingDay || HasSettlementFailed) return;
        float remaining = progress;
        int guard = 0;
        while (remaining > 0.000001f && guard++ < 10000)
        {
            SynchronizePauseReasons();
            PauseReason blocking = testing
                ? PauseReasons & ~(PauseReason.Player | PauseReason.FlowState) : PauseReasons;
            if (blocking != PauseReason.None || (!testing && !CanWorldClockRun())) break;
            float distance = 1f - DayProgress;
            if (remaining + 0.000001f < distance)
            {
                int oldHour = Mathf.FloorToInt(CurrentHour);
                DayProgress += remaining;
                // 旧小时通知仅由日进度派生；不再承担锁定或收益职责。
                if (Mathf.FloorToInt(CurrentHour) != oldHour)
                    SafeInvoke(OnHourChanged, CurrentDateTime, "OnHourChanged");
                NotifyTimeChanged();
                break;
            }
            remaining -= distance;
            if (!SettleActiveDay()) break;
        }
    }

    private bool SettleActiveDay()
    {
        if (isAdvancingDay || HasSettlementFailed || HasPendingChoices() ||
            MountainOrders.IsMountain && MountainThreatRules.IsTerminal) return false;
        int day = ActiveDay;
        try
        {
            isAdvancingDay = true;
            settlingDay = day;
            // 到期事件清理可能产生效果及自动保存，必须先进入整轮保存保护。
            if (EventManager.Instance != null &&
                !EventManager.Instance.PrepareForDayAdvance(CurrentDay, out string reason))
            {
                AutoPause(PauseReason.CriticalEvent, reason);
                return false;
            }
            dayOccupations.Clear();
            foreach (NPCRuntime npc in NPCManager.Instance?.GetLivingNPC() ?? Enumerable.Empty<NPCRuntime>())
                dayOccupations[npc.CharacterId] = ActionOccupancyRules.Capture(npc, day);
            dailySchedule = BuildDailySchedule(day);
            DayStartSnapshot before = CaptureDayStart();
            CurrentDay = day;
            SafeInvoke(OnDayEnding, GameCalendarRules.FromActiveDay(day, 0f), "OnDayEnding");

            List<DiscipleDayExecutionResult> executions = NPCManager.Instance?.ProcessDayWithResults(day) ??
                new List<DiscipleDayExecutionResult>();
            bool mountain = MountainOrders.IsMountain;
            if (!mountain) Cultivation4X.WorldMap.WorldMapContentEffects.ApplyDaily(day);
            MissionManager.Instance?.ProcessDay(day);
            if (WorldMapSession.Current?.generationSettings?.IsSectOpening == true)
                SectFunctionalZoneRules.FinishLaborClearing(WorldMapSession.Progress);
            if (mountain)
                VillageEconomyRules.ProcessDay(PlayerManager.Instance.playerData.founding, WarehouseManager.Instance, day);
            ExternalThreatRules.ProcessDay(day, executions);
            if (!mountain) EventManager.Instance?.ProcessDay(day);
            NPCManager.Instance?.ApplyNightlyCultivationSettlement();
            bool monthEnd = day > 0 && day % GameCalendarRules.DaysPerMonth == 0;
            List<ResourceProductionRecord> monthlyProduction = monthEnd && !mountain
                ? ResourceManager.MonthUpdate(day, day / GameCalendarRules.DaysPerMonth)
                : new List<ResourceProductionRecord>();
            UnreadDaySettlement = BuildSettlement(before, monthlyProduction, executions);
            UnreadDaySettlement.isMonthEnd = monthEnd;
            UnreadDaySettlement.monthIndex = MonthlyPlanRules.MonthIndex(day);
            if (!mountain) DiscipleDecisionManager.Instance?.ProcessSettledDay(day);
            GrowthFeedbackRules.ProcessSettledDay(PlayerManager.Instance?.playerData, day, UnreadDaySettlement);
            PlayerManager.Instance?.EvaluateFoundingCompletion();
            DayProgress = 0f;
            dailySchedule = null;
            IsSavingCompletedDay = true;
            try
            {
                if (SaveManager.Instance != null && !SaveManager.Instance.SaveAfterSettlement())
                    throw new InvalidOperationException("完整日结保存失败");
            }
            finally { IsSavingCompletedDay = false; }

            // 保存后的通知展示次日计划，但整轮仍保持防重入与禁止中途写盘。
            publishingCompletedDay = true;
            SafeInvoke(OnDayPassed, day, "OnDayPassed");
            SafeInvoke(OnDayEnded, UnreadDaySettlement, "OnDayEnded");
            SafeInvoke(OnDaySettlementReady, UnreadDaySettlement, "OnDaySettlementReady");
            if (monthEnd)
            {
                AutoPause(PauseReason.MonthEnd, "月结待确认");
                SafeInvoke(OnMonthEnded, UnreadDaySettlement, "OnMonthEnded");
            }
            if (HasPendingChoices()) AutoPause(PauseReason.CriticalEvent, "请先处理事件或任务选择");
            SafeInvoke(OnDayStarted, CurrentDateTime, "OnDayStarted");
            if (CurrentDateTime.day == 1) SafeInvoke(OnMonthStarted, CurrentDateTime, "OnMonthStarted");
            SafeInvoke(OnHourChanged, CurrentDateTime, "OnHourChanged");
            NotifyTimeChanged();
            Debug.Log($"完成第 {day} 天结算");
            return true;
        }
        catch (Exception exception)
        {
            MarkSettlementFailed();
            Debug.LogError($"日结失败，世界时间已暂停，请读取上一份完整存档: {exception}");
            return false;
        }
        finally
        {
            dayOccupations.Clear();
            dailySchedule = null;
            IsSavingCompletedDay = false;
            publishingCompletedDay = false;
            isAdvancingDay = false;
        }
    }

    private static bool HasPendingChoices() =>
        EventManager.Instance?.GetInbox().Count > 0 || EventManager.Instance?.GetActiveEvent() != null ||
        MissionManager.Instance?.GetActiveMissions().Any(mission => mission?.State == MissionState.WaitingNode) == true;

    private DailyScheduleState BuildDailySchedule(int day)
    {
        DailyScheduleState state = new DailyScheduleState { day = day };
        foreach (NPCRuntime npc in NPCManager.Instance?.GetLivingNPC() ?? Enumerable.Empty<NPCRuntime>())
        {
            DiscipleDailySchedule entry = BuildScheduleEntry(npc, day);
            if (entry != null) state.disciples.Add(entry);
        }
        return state;
    }

    private static DiscipleDailySchedule BuildScheduleEntry(NPCRuntime npc, int day)
    {
        if (npc?.Character == null || string.IsNullOrWhiteSpace(npc.CharacterId)) return null;
        MonthlyActivityType activity = MountainOrders.IsMountain ? MonthlyActivityType.Free : MonthlyPlanRules.ActivityFor(npc, day);
        ActionOccupancyResult occupation = ActionOccupancyRules.Query(npc, day);
        Mission mission = occupation.Mission;
        DiscipleDailySchedule entry = new DiscipleDailySchedule
        {
            characterId = npc.CharacterId,
            activity = activity,
            missionOccupied = occupation.Kind == ActionOccupancyKind.Mission
        };
        string actionId;
        string label;
        if (occupation.Kind == ActionOccupancyKind.ThreatResponse)
        {
            actionId = "threat_response";
            label = "应战";
        }
        else if (entry.missionOccupied)
        {
            actionId = mission.Data?.id;
            label = mission.Data?.name ?? "执行任务";
        }
        else if (occupation.OccupiesDay)
        {
            actionId = "recovery";
            label = occupation.Reason;
        }
        else if (activity == MonthlyActivityType.Training)
        {
            actionId = entry.cultivationActionId = DailyCultivationSimulator.SelectActionId(npc, day);
            label = DailyCultivationSimulator.ActionName(actionId);
        }
        else if (activity == MonthlyActivityType.SectDuty)
        {
            DiscipleAIConfig aiConfig = DiscipleAIConfigLoader.Load();
            IdentityDefinition identity = aiConfig.Identities.FirstOrDefault(item => item != null && item.autonomyEnabled);
            SectDutyDecision preview = SectDutyResolver.Resolve(npc, day, aiConfig, identity,
                PlayerManager.Instance?.playerData, WorldMapSession.Current, WorldMapSession.Progress);
            actionId = preview?.Action?.id ?? "sect_general_maintenance";
            string targetName = preview?.Zone == null ? null :
                SectFunctionalZoneRules.DisplayName(WorldMapSession.Current, preview.Zone);
            string actionName = preview?.Action?.displayName ?? "日常宗门维护";
            label = string.IsNullOrWhiteSpace(targetName) ? actionName : $"{actionName} · {targetName}";
        }
        else
        {
            actionId = "free_day";
            label = "自由活动";
        }
        entry.segments.Add(new DailyScheduleSegment
            { startHour = 0f, endHour = 24f, actionId = actionId, label = label });
        return entry;
    }

    private bool CanWorldClockRun()
    {
        if (MountainOrders.IsMountain && MountainThreatRules.IsTerminal) return false;
        if (SaveManager.Instance == null || !SaveManager.Instance.IsInitializationComplete ||
            !SaveManager.Instance.HasGameSession) return false;
        if (GameFlowStateManager.Instance == null || GameFlowStateManager.Instance.Current != GameFlowState.WorldMap)
            return false;
        return GameFlowPermission.IsSectEstablished(PlayerManager.Instance?.playerData?.founding);
    }

    private void SynchronizePauseReasons()
    {
        PauseReason previous = PauseReasons;
        if (CanWorldClockRun()) PauseReasons &= ~PauseReason.FlowState;
        else PauseReasons |= PauseReason.FlowState;
        if (HasPendingChoices())
        {
            if ((PauseReasons & PauseReason.CriticalEvent) == 0)
                PauseReasons |= PauseReason.Player;
            PauseReasons |= PauseReason.CriticalEvent;
        }
        else PauseReasons &= ~PauseReason.CriticalEvent;
        if (previous != PauseReasons) NotifyTimeChanged();
    }

    private void AutoPause(PauseReason reason, string message)
    {
        PauseReasons |= reason | PauseReason.Player;
        if (!string.IsNullOrWhiteSpace(message)) Debug.Log($"世界时间暂停: {message}");
        NotifyTimeChanged();
    }

    private static string PauseReasonLabel(PauseReason reasons)
    {
        if ((reasons & PauseReason.SettlementFailure) != 0) return "日结失败，请读档";
        if ((reasons & PauseReason.CriticalEvent) != 0) return "请先处理事件或任务选择";
        if ((reasons & PauseReason.MonthEnd) != 0) return "请先查看月结";
        if ((reasons & PauseReason.FlowState) != 0) return "当前流程不运行世界时间";
        return (reasons & PauseReason.Player) != 0 ? "已暂停" : null;
    }

    private void NotifyTimeChanged() => SafeInvoke(OnTimeChanged, CurrentDateTime, "OnTimeChanged");

    private static void SafeInvoke<T>(Action<T> handlers, T value, string eventName)
    {
        if (handlers == null) return;
        foreach (Action<T> handler in handlers.GetInvocationList())
        {
            try { handler(value); }
            catch (Exception exception) { Debug.LogError($"时间通知 {eventName} 订阅者异常: {exception}"); }
        }
    }

    public void RecordPreAdvanceItemChange(string itemId, int countChange)
    {
        if (isAdvancingDay || string.IsNullOrWhiteSpace(itemId) || countChange == 0) return;
        preAdvanceItemChanges.TryGetValue(itemId, out int current);
        int next = checked(current + countChange);
        if (next == 0) preAdvanceItemChanges.Remove(itemId);
        else preAdvanceItemChanges[itemId] = next;
    }

    public void RecordThreatNotice(string notice)
    {
        RecordDayNotice(notice);
    }

    public void RecordDayNotice(string notice)
    {
        if (!string.IsNullOrWhiteSpace(notice)) threatNotices.Add(notice);
    }

    public void RestoreUnreadSettlement(DaySettlementSummary summary)
    {
        UnreadDaySettlement = summary;
        if (summary?.isMonthEnd == true) PauseReasons |= PauseReason.MonthEnd | PauseReason.Player;
    }
    public void MarkSettlementRead()
    {
        bool wasMonthEnd = UnreadDaySettlement?.isMonthEnd == true;
        UnreadDaySettlement = null;
        if (wasMonthEnd) AcknowledgeMonthEnd();
        else NotifyTimeChanged();
    }
    public void SetSettlementOpen(bool open) => IsSettlementOpen = open;

    private DayStartSnapshot CaptureDayStart()
    {
        DayStartSnapshot result = new DayStartSnapshot
        {
            reputation = PlayerManager.Instance == null ? 0 : PlayerManager.Instance.playerData.reputation,
            items = CaptureWarehouseCounts()
        };
        if (NPCManager.Instance != null)
            foreach (NPCRuntime npc in NPCManager.Instance.GetAllNPC())
            {
                if (string.IsNullOrWhiteSpace(npc.CharacterId)) continue;
                result.characters[npc.CharacterId] = new CharacterSnapshot
                { currentAura = npc.CurrentAura, naqiProgress = npc.Character.naqiProgress,
                    techniqueUnderstanding = TechniqueRules.MainUnderstanding(npc.Character), auraControl = npc.Character.auraControl,
                    fatigue = npc.Character.fatigue, realmLayer = npc.RealmLayer, realm = npc.Realm, health = npc.Health,
                    techniqueId = npc.Character.mainTechniqueId };
            }
        return result;
    }

    private DaySettlementSummary BuildSettlement(DayStartSnapshot before,
        System.Collections.Generic.List<ResourceProductionRecord> monthlyProduction,
        System.Collections.Generic.List<DiscipleDayExecutionResult> executions)
    {
        System.Collections.Generic.Dictionary<string, int> after = CaptureWarehouseCounts();
        DaySettlementSummary result = new DaySettlementSummary
        {
            day = CurrentDay,
            reputationChange = (PlayerManager.Instance == null ? 0 : PlayerManager.Instance.playerData.reputation) - before.reputation,
            itemChanges = before.items.Keys.Concat(after.Keys).Concat(preAdvanceItemChanges.Keys)
                .Distinct(StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal)
                .Select(id => new ItemDayChange
                {
                    itemId = id,
                    countChange = (after.TryGetValue(id, out int current) ? current : 0) -
                                  (before.items.TryGetValue(id, out int previous) ? previous : 0) +
                                  (preAdvanceItemChanges.TryGetValue(id, out int prior) ? prior : 0)
                }).Where(change => change.countChange != 0).ToList(),
            resourceProduction = monthlyProduction ?? new System.Collections.Generic.List<ResourceProductionRecord>(),
            missionResults = MissionManager.Instance == null ? new System.Collections.Generic.List<MissionDayResult>() : MissionManager.Instance.ConsumeDailyResults(),
            newEventTitles = (EventManager.Instance == null ? new System.Collections.Generic.List<string>() : EventManager.Instance.ConsumeNewEventTitles())
                .Concat(threatNotices).ToList()
        };
        threatNotices.Clear();
        preAdvanceItemChanges.Clear();
        Dictionary<string, DiscipleDayExecutionResult> executionById = (executions ??
                new System.Collections.Generic.List<DiscipleDayExecutionResult>())
            .Where(item => item != null && !string.IsNullOrWhiteSpace(item.discipleId))
            .GroupBy(item => item.discipleId).ToDictionary(group => group.Key, group => group.First());
        if (NPCManager.Instance != null)
            foreach (NPCRuntime npc in NPCManager.Instance.GetAllNPC())
            {
                if (string.IsNullOrWhiteSpace(npc.CharacterId)) continue;
                before.characters.TryGetValue(npc.CharacterId, out CharacterSnapshot old);
                old = old ?? new CharacterSnapshot { realm = npc.Realm, health = npc.Health };
                float auraChange = npc.CurrentAura - old.currentAura;
                float naqiChange = npc.Character.naqiProgress - old.naqiProgress;
                float understandingChange = TechniqueRules.MainUnderstanding(npc.Character) - old.techniqueUnderstanding;
                float controlChange = npc.Character.auraControl - old.auraControl;
                float fatigueChange = npc.Character.fatigue - old.fatigue;
                if (auraChange != 0f || naqiChange != 0f || understandingChange != 0f || controlChange != 0f || fatigueChange != 0f ||
                    old.realmLayer != npc.RealmLayer || old.realm != npc.Realm || old.health != npc.Health)
                    result.characterChanges.Add(new CharacterDayChange { characterId = npc.CharacterId, displayName = npc.Character.displayName,
                        currentAuraChange = auraChange, currentAura = npc.CurrentAura,
                        naqiProgressChange = naqiChange, techniqueUnderstandingChange = understandingChange,
                        auraControlChange = controlChange, fatigueChange = fatigueChange,
                        realmLayerBefore = old.realmLayer, realmLayerAfter = npc.RealmLayer,
                        cultivationResult = npc.Character.latestCultivationResult?.date == CurrentDay ? npc.Character.latestCultivationResult : null,
                        realmBefore = old.realm, realmAfter = npc.Realm,
                        healthBefore = old.health, healthAfter = npc.Health });
                if (!executionById.TryGetValue(npc.CharacterId, out DiscipleDayExecutionResult execution)) continue;
                string techniqueId = string.IsNullOrWhiteSpace(npc.Character.mainTechniqueId)
                    ? old.techniqueId : npc.Character.mainTechniqueId;
                float understandingAfter = TechniqueRules.MainUnderstanding(npc.Character);
                float understandingBefore = old.techniqueId == techniqueId ? old.techniqueUnderstanding : 0f;
                float positiveNaqi = execution.cultivationResult?.naqiGain ?? Mathf.Max(0f,
                    (npc.RealmLayer - old.realmLayer) * 100f + npc.Character.naqiProgress - old.naqiProgress);
                result.discipleResults.Add(new DiscipleDayResult
                {
                    discipleId = npc.CharacterId,
                    displayName = npc.Character.displayName,
                    worldDay = CurrentDay,
                    scheduledActivity = execution.scheduledActivity,
                    actualActivity = execution.actualActivity,
                    actionId = execution.actionId,
                    actionDisplayName = execution.actionDisplayName,
                    targetId = execution.targetId,
                    targetDisplayName = execution.targetDisplayName,
                    departmentId = execution.departmentId,
                    executed = execution.executed,
                    failureReason = execution.failureReason,
                    naqiGain = Mathf.Max(0f, positiveNaqi),
                    auraControlGain = npc.Character.auraControl - old.auraControl,
                    techniqueProgressGain = understandingAfter - understandingBefore,
                    fatigueChange = npc.Character.fatigue - old.fatigue,
                    fatiguePeak = Mathf.Max(old.fatigue, npc.Character.fatigue),
                    fatigueBefore = old.fatigue,
                    fatigueAfter = npc.Character.fatigue,
                    naqiBefore = old.naqiProgress,
                    naqiAfter = npc.Character.naqiProgress,
                    auraControlBefore = old.auraControl,
                    auraControlAfter = npc.Character.auraControl,
                    realmLayerBefore = old.realmLayer,
                    realmLayerAfter = npc.RealmLayer,
                    techniqueId = techniqueId,
                    techniqueUnderstandingBefore = understandingBefore,
                    techniqueUnderstandingAfter = understandingAfter,
                    techniqueStageBefore = TechniqueRules.PersonalStage(understandingBefore),
                    techniqueStageAfter = TechniqueRules.PersonalStage(understandingAfter),
                    cultivationResult = execution.cultivationResult
                });
            }
        return result;
    }

    private class DayStartSnapshot
    {
        public int reputation;
        public System.Collections.Generic.Dictionary<string, int> items =
            new System.Collections.Generic.Dictionary<string, int>(StringComparer.Ordinal);
        public System.Collections.Generic.Dictionary<string, CharacterSnapshot> characters = new System.Collections.Generic.Dictionary<string, CharacterSnapshot>();
    }

    private static System.Collections.Generic.Dictionary<string, int> CaptureWarehouseCounts()
    {
        var result = new System.Collections.Generic.Dictionary<string, int>(StringComparer.Ordinal);
        foreach (ItemStack item in WarehouseManager.Instance?.GetWarehouseData()?.items ??
                 new System.Collections.Generic.List<ItemStack>())
        {
            if (item == null || string.IsNullOrWhiteSpace(item.itemId) || item.count <= 0) continue;
            result.TryGetValue(item.itemId, out int current);
            result[item.itemId] = current + item.count;
        }
        return result;
    }

    private class CharacterSnapshot
    {
        public float currentAura;
        public float naqiProgress;
        public float techniqueUnderstanding;
        public float auraControl;
        public float fatigue;
        public string techniqueId;
        public int realmLayer;
        public CultivationRealm realm;
        public HealthState health;
    }

    public void RestoreDay(int day)
    {
        dayOccupations.Clear();
        CurrentDay = Mathf.Max(0, day);
        dailySchedule = null;
    }
}
