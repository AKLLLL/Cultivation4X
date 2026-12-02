using System;
using System.Linq;
using UnityEngine;

public sealed class ItemUsePreview
{
    public bool CanUse { get; internal set; }
    public string Reason { get; internal set; }
    public string ItemId { get; internal set; }
    public string CharacterId { get; internal set; }
    public string ItemName { get; internal set; }
    public string CharacterName { get; internal set; }
    public ItemUseEffectType EffectType { get; internal set; }
    public float ActualAmount { get; internal set; }
    public int RecoveryDaysBefore { get; internal set; }
    public int RecoveryDaysAfter { get; internal set; }
    public float AuraBefore { get; internal set; }
    public float AuraAfter { get; internal set; }
    public string Summary { get; internal set; }
}

public sealed class ItemUseResult
{
    public bool Success { get; internal set; }
    public string Reason { get; internal set; }
    public float ActualAmount { get; internal set; }
    public ItemUsePreview Preview { get; internal set; }
}

/// <summary>即时用物命令。库存与人物仍由既有系统持有，不保存药效或第二份角色状态。</summary>
public static class ItemUseService
{
    public static bool IsUsingItem { get; private set; }
    internal static bool IsCommittingItemUse { get; private set; }

    public static ItemUsePreview Query(string itemId, string stableCharacterId)
    {
        ItemUsePreview preview = new ItemUsePreview { ItemId = itemId, CharacterId = stableCharacterId };
        string unavailable = CommandBlockReason();
        if (unavailable != null) return Reject(preview, unavailable);
        ItemData item = ItemDatabase.FindDefinition(itemId);
        if (item == null) return Reject(preview, "物品不存在");
        preview.ItemName = string.IsNullOrWhiteSpace(item.itemName) ? itemId : item.itemName;
        if (item.use == null) return Reject(preview, "该物品不能直接使用");
        if (!item.use.IsValid()) return Reject(preview, "物品使用配置无效");
        preview.EffectType = item.use.effectType;
        NPCRuntime npc = NPCManager.Instance.GetRuntime(stableCharacterId);
        if (npc?.Character == null || npc.Data == null ||
            !NPCManager.Instance.GetAllNPC().Contains(npc)) return Reject(preview, "请选择本宗弟子");
        preview.CharacterName = npc.Character.displayName;
        if (!npc.Character.IsAlive) return Reject(preview, "已故弟子不能使用物品");
        InventoryBatchResult inventory = WarehouseManager.Instance.PreviewBatch(
            new[] { new InventoryOperation(itemId, -1) });
        if (!inventory.Success) return Reject(preview, inventory.Reason);
        int day = TimeManager.Instance?.SettlementDay ?? 1;
        ActionOccupancyResult occupation = ActionOccupancyRules.Query(npc, day);
        if (occupation.Kind == ActionOccupancyKind.ThreatResponse)
            return Reject(preview, occupation.Reason);

        switch (item.use.effectType)
        {
            case ItemUseEffectType.ReduceRecoveryDays:
                if (!NPCManager.Instance.PreviewRecoveryReduction(npc, item.use.amount,
                        out int actualDays, out string reason)) return Reject(preview, reason);
                preview.RecoveryDaysBefore = npc.StateRemainDays;
                preview.RecoveryDaysAfter = npc.StateRemainDays - actualDays;
                preview.ActualAmount = actualDays;
                preview.Summary = $"休养剩余 {preview.RecoveryDaysBefore} → {preview.RecoveryDaysAfter} 天（缩短 {actualDays} 天，保留当天休养）";
                break;
            case ItemUseEffectType.RestoreAura:
                if (npc.CurrentMission != null) return Reject(preview, "执行任务期间不能使用");
                if (npc.Health != HealthState.Healthy || !occupation.CanDispatch)
                    return Reject(preview, "需要健康且空闲的弟子");
                float before = npc.CurrentAura;
                float capacity = DailyCultivationSimulator.AuraCapacity(npc);
                if (float.IsNaN(before) || float.IsInfinity(before) || before < 0f ||
                    float.IsNaN(capacity) || float.IsInfinity(capacity) || capacity <= 0f)
                    return Reject(preview, "当前灵气状态无效");
                float actual = Mathf.Min(item.use.amount, capacity - before);
                if (actual <= 0f) return Reject(preview, "当前灵气已满，使用不会产生效果");
                preview.AuraBefore = before;
                preview.AuraAfter = before + actual;
                preview.ActualAmount = actual;
                preview.Summary = $"当前灵气 {before:0.##} → {preview.AuraAfter:0.##}（恢复 {actual:0.##}）";
                break;
            default: return Reject(preview, "不支持的物品效果");
        }
        preview.CanUse = true;
        return preview;
    }

    public static bool TryUse(string itemId, string stableCharacterId, out ItemUseResult result)
    {
        result = new ItemUseResult();
        if (IsUsingItem) { result.Reason = "物品正在使用中"; return false; }
        IsUsingItem = true;
        bool inventoryCommitted = false;
        bool complete = false;
        NPCRuntime npc = null;
        WarehouseManager warehouse = null;
        ItemUsePreview preview = null;
        int previousRuntimeDays = 0;
        int previousCharacterDays = 0;
        float previousAura = 0f;
        try
        {
            // 不依赖界面留存的预览；始终按稳定ID重取当前目标并复验。
            preview = Query(itemId, stableCharacterId);
            result.Preview = preview;
            if (!preview.CanUse) { result.Reason = preview.Reason; return false; }
            npc = NPCManager.Instance.GetRuntime(stableCharacterId);
            ItemUseDefinition use = ItemDatabase.FindDefinition(itemId).use;
            warehouse = WarehouseManager.Instance;
            previousRuntimeDays = npc.StateRemainDays;
            previousCharacterDays = npc.Character.stateRemainDays;
            previousAura = npc.CurrentAura;
            IsCommittingItemUse = true;
            InventoryBatchResult inventory = warehouse.TryApplyBatchSilently(
                new[] { new InventoryOperation(itemId, -1) });
            if (!inventory.Success) { result.Reason = inventory.Reason; return false; }
            inventoryCommitted = true;
            float actual = use.effectType == ItemUseEffectType.ReduceRecoveryDays
                ? NPCManager.Instance.ApplyRecoveryReduction(npc, use.amount)
                : npc.AddAura(use.amount);
            if (float.IsNaN(actual) || float.IsInfinity(actual) || actual <= 0f)
                throw new InvalidOperationException("物品没有产生有效变化");
            result.ActualAmount = actual;
            ExperienceRecordRules.Add(npc.Character, TimeManager.Instance?.SettlementDay ?? 1,
                ExperienceType.Other, ExperienceImportance.Minor, "item_use",
                $"使用{preview.ItemName}：{preview.Summary}。", itemId,
                new[] { ExperienceRecordRules.Value("effect", use.effectType.ToString()),
                    ExperienceRecordRules.Value("actual", actual),
                    ExperienceRecordRules.Value("before", use.effectType == ItemUseEffectType.ReduceRecoveryDays
                        ? preview.RecoveryDaysBefore : preview.AuraBefore),
                    ExperienceRecordRules.Value("after", use.effectType == ItemUseEffectType.ReduceRecoveryDays
                        ? preview.RecoveryDaysAfter : preview.AuraAfter) });
            complete = true;
            result.Success = true;
            // 保存只覆盖完整状态；发布期间仍阻止第二次用物，Query则读取已经完成的新状态。
            IsCommittingItemUse = false;
            SaveManager.Instance?.AutoSave();
            warehouse.PublishInventoryChanged();
            return true;
        }
        catch (Exception exception)
        {
            if (complete)
            {
                result.Success = true;
                result.Reason = "物品已生效，后续保存或界面刷新异常";
                Debug.LogWarning(result.Reason + ": " + exception.Message);
                return true;
            }
            // 仅补偿尚未发布、尚未记成功经历的两种确定性即时效果，不回滚其他系统。
            if (inventoryCommitted)
            {
                if (preview.EffectType == ItemUseEffectType.ReduceRecoveryDays)
                {
                    npc.StateRemainDays = previousRuntimeDays;
                    npc.Character.stateRemainDays = previousCharacterDays;
                }
                else npc.Character.currentAura = previousAura;
                InventoryBatchResult refund = warehouse.TryApplyBatchSilently(
                    new[] { new InventoryOperation(itemId, 1) });
                if (!refund.Success)
                    Debug.LogError("用物异常后物品返还失败：" + refund.Reason);
            }
            result.ActualAmount = 0f;
            result.Reason = "物品使用未完成：" + exception.Message;
            Debug.LogWarning(result.Reason);
            return false;
        }
        finally
        {
            IsCommittingItemUse = false;
            IsUsingItem = false;
        }
    }

    internal static string CommandBlockReason()
    {
        if (NPCManager.Instance == null || WarehouseManager.Instance == null) return "物品或弟子系统尚未初始化";
        SaveManager save = SaveManager.Instance;
        if (save?.IsRestoringState == true) return "正在恢复存档，请稍后再试";
        if (save?.InitializationFailed == true) return "存档初始化失败，当前不能使用物品";
        if (TimeManager.Instance?.IsAdvancingDay == true) return "日结处理中不能使用物品";
        if (TimeManager.Instance?.HasSettlementFailed == true) return "日结异常，当前不能使用物品";
        if (MissionManager.Instance?.IsSubmittingMission == true ||
            MissionManager.Instance?.IsResolvingOutcome == true || EventManager.Instance?.IsResolvingEffects == true)
            return "其他行动正在处理中，请稍后再试";
        return null;
    }

    private static ItemUsePreview Reject(ItemUsePreview preview, string reason)
    {
        preview.Reason = reason;
        return preview;
    }
}
