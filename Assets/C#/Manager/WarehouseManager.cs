using UnityEngine;
using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>库存的唯一写入入口，批量操作按声明顺序校验后同步提交。</summary>
public class WarehouseManager : MonoBehaviour
{
    public static WarehouseManager Instance;
    public WarehouseData warehouseData = new WarehouseData();
    public event Action OnInventoryChanged;

    private void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
            if (warehouseData == null) warehouseData = new WarehouseData();
            if (warehouseData.items.Count == 0)
                warehouseData.items.Add(new ItemStack { itemId = FacilityRules.BasicMaterialId, count = 5 });
            NormalizeItems();
            DontDestroyUtility.MarkPersistent(gameObject);
        }
        else Destroy(gameObject);
    }

    public WarehouseData GetWarehouseData()
    {
        NormalizeItems();
        return warehouseData;
    }

    public void AddItem(string itemId, int count) => TryAddItem(itemId, count);

    public bool CanAddItem(string itemId, int count) =>
        count > 0 && PreviewBatch(new[] { new InventoryOperation(itemId, count) }).Success;

    public bool CanAddRewards(IEnumerable<ItemReward> rewards)
    {
        List<InventoryOperation> operations = new List<InventoryOperation>();
        foreach (ItemReward reward in rewards ?? Enumerable.Empty<ItemReward>())
        {
            if (reward == null || reward.count <= 0) return false;
            operations.Add(new InventoryOperation(reward.itemId, reward.count));
        }
        return PreviewBatch(operations).Success;
    }

    public bool TryAddItem(string itemId, int count) =>
        count > 0 && TryApplyBatch(new[] { new InventoryOperation(itemId, count) }).Success;

    public bool RemoveItem(string itemId, int count) =>
        count > 0 && TryApplyBatch(new[] { new InventoryOperation(itemId, -count) }).Success;

    public InventoryBatchResult PreviewBatch(IEnumerable<InventoryOperation> operations) =>
        ProjectBatch(operations, out _);

    public InventoryBatchResult TryApplyBatch(IEnumerable<InventoryOperation> operations)
    {
        return ApplyBatch(operations, true);
    }

    // 即时物品命令在人物效果完成前不发布库存通知；仍复用同一校验、写入与日账入口。
    internal InventoryBatchResult TryApplyBatchSilently(IEnumerable<InventoryOperation> operations)
    {
        return ApplyBatch(operations, false);
    }

    internal void PublishInventoryChanged() => NotifyInventoryChanged();

    private InventoryBatchResult ApplyBatch(IEnumerable<InventoryOperation> operations, bool publish)
    {
        InventoryBatchResult result = ProjectBatch(operations, out Dictionary<string, int> projected);
        if (!result.Success || result.ActualChanges.Count == 0) return result;

        List<ItemStack> committed = projected.Select(item =>
            new ItemStack { itemId = item.Key, count = item.Value }).ToList();
        if (warehouseData == null) warehouseData = new WarehouseData();
        warehouseData.items = committed;
        // 整段库存与待结算差额都完成后，订阅者才能观察或请求保存。
        foreach (ItemDayChange change in result.ActualChanges)
            TimeManager.Instance?.RecordPreAdvanceItemChange(change.itemId, change.countChange);
        if (publish) NotifyInventoryChanged();
        return result;
    }

    private InventoryBatchResult ProjectBatch(IEnumerable<InventoryOperation> operations,
        out Dictionary<string, int> projected)
    {
        if (!TryReadCounts(out Dictionary<string, int> before, out string reason))
        {
            projected = null;
            return new InventoryBatchResult(false, reason);
        }
        projected = new Dictionary<string, int>(before, StringComparer.Ordinal);
        int usedSlots = projected.Keys.Count(id => !IsCapacityExemptItem(id));
        foreach (InventoryOperation operation in operations ?? Enumerable.Empty<InventoryOperation>())
        {
            if (operation == null || string.IsNullOrWhiteSpace(operation.ItemId) || operation.CountChange == 0)
                return new InventoryBatchResult(false, "物品变化无效");
            ItemData definition = ItemDatabase.FindDefinition(operation.ItemId);
            if (definition == null) return new InventoryBatchResult(false, "物品不存在：" + operation.ItemId);
            projected.TryGetValue(operation.ItemId, out int current);
            long next = (long)current + operation.CountChange;
            if (next < 0) return new InventoryBatchResult(false, "物品数量不足：" + (string.IsNullOrWhiteSpace(definition.itemName) ? operation.ItemId : definition.itemName));
            if (operation.CountChange < 0 && operation.ItemId == NingluStock.ItemId && next < NingluStock.Reserved)
                return new InventoryBatchResult(false, "凝露草已安排修炼或移栽");
            if (next > int.MaxValue) return new InventoryBatchResult(false, "物品数量超出范围：" + operation.ItemId);
            bool exempt = IsCapacityExemptDefinition(operation.ItemId, definition);
            if (current == 0 && next > 0 && !exempt)
            {
                if (usedSlots >= GetCapacity()) return new InventoryBatchResult(false, "仓库容量不足");
                usedSlots++;
            }
            if (current > 0 && next == 0 && !exempt) usedSlots--;
            if (next == 0) projected.Remove(operation.ItemId);
            else projected[operation.ItemId] = (int)next;
        }
        Dictionary<string, int> finalCounts = projected;
        List<ItemDayChange> changes = before.Keys.Concat(finalCounts.Keys).Distinct(StringComparer.Ordinal)
            .OrderBy(id => id, StringComparer.Ordinal).Select(id => new ItemDayChange
            {
                itemId = id,
                countChange = (finalCounts.TryGetValue(id, out int after) ? after : 0) -
                    (before.TryGetValue(id, out int prior) ? prior : 0)
            }).Where(change => change.countChange != 0).ToList();
        return new InventoryBatchResult(true, null, changes);
    }

    private bool TryReadCounts(out Dictionary<string, int> counts, out string reason)
    {
        counts = new Dictionary<string, int>(StringComparer.Ordinal);
        reason = null;
        foreach (ItemStack item in warehouseData?.items ?? Enumerable.Empty<ItemStack>())
        {
            // 沿用旧规范化规则，但预览与失败提交不修改原列表。
            if (item == null || string.IsNullOrWhiteSpace(item.itemId) || item.count <= 0) continue;
            counts.TryGetValue(item.itemId, out int previous);
            long total = (long)previous + item.count;
            if (total > int.MaxValue)
            {
                reason = "库存数量超出范围：" + item.itemId;
                return false;
            }
            counts[item.itemId] = (int)total;
        }
        return true;
    }

    private void NotifyInventoryChanged()
    {
        Action listeners = OnInventoryChanged;
        if (listeners == null) return;
        foreach (Action listener in listeners.GetInvocationList())
        {
            try { listener(); }
            catch (Exception exception)
            {
                Debug.LogWarning("库存界面刷新失败，库存变更已保留: " + exception.Message);
            }
        }
    }

    public int GetItemCount(string itemId)
    {
        NormalizeItems();
        return warehouseData.items.FirstOrDefault(item => item.itemId == itemId)?.count ?? 0;
    }

    public bool HasItem(string itemId, int count = 1) => count >= 0 && GetItemCount(itemId) >= count;

    /// <summary>仍按物品种类占槽；不启用 ItemData.maxStack 作为全仓数量上限。</summary>
    public int GetCapacity() => FacilityRules.WarehouseSlots;

    public int GetUsedSlotCount()
    {
        NormalizeItems();
        return warehouseData.items.Count(item => !IsCapacityExemptItem(item.itemId));
    }

    public int GetFreeSlotCount() => Mathf.Max(0, GetCapacity() - GetUsedSlotCount());

    public void NormalizeItems()
    {
        if (!TryReadCounts(out Dictionary<string, int> counts, out string reason))
            throw new InvalidOperationException(reason);
        if (warehouseData == null) warehouseData = new WarehouseData();
        if (warehouseData.items != null && warehouseData.items.Count == counts.Count &&
            warehouseData.items.All(item => item != null && !string.IsNullOrWhiteSpace(item.itemId) &&
                item.count > 0 && counts[item.itemId] == item.count)) return;
        warehouseData.items = counts.Select(item => new ItemStack { itemId = item.Key, count = item.Value }).ToList();
    }

    public static bool IsCapacityExemptItem(string itemId) =>
        IsCapacityExemptDefinition(itemId, ItemDatabase.FindDefinition(itemId));

    private static bool IsCapacityExemptDefinition(string itemId, ItemData definition) =>
        itemId == FacilityRules.SpiritStoneId || definition?.tags?.Contains("warehouse_capacity_exempt") == true;
}
