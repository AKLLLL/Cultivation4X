using System.Collections.Generic;

/// <summary>一条有序库存操作；正数加入，负数消耗。不是新的库存或交易历史。</summary>
public sealed class InventoryOperation
{
    public string ItemId { get; }
    public int CountChange { get; }

    public InventoryOperation(string itemId, int countChange)
    {
        ItemId = itemId;
        CountChange = countChange;
    }
}

public sealed class InventoryBatchResult
{
    public bool Success { get; }
    public string Reason { get; }
    public IReadOnlyList<ItemDayChange> ActualChanges { get; }

    internal InventoryBatchResult(bool success, string reason, List<ItemDayChange> actualChanges = null)
    {
        Success = success;
        Reason = reason;
        ActualChanges = (actualChanges ?? new List<ItemDayChange>()).AsReadOnly();
    }
}
