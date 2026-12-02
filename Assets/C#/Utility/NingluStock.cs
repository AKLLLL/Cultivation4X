using System.Linq;
using Cultivation4X.WorldMap;

/// <summary>库存中已指定修炼日或移栽弟子的凝露草仍占原仓位，安排本身是唯一的预留记录。</summary>
internal static class NingluStock
{
    internal const string ItemId = "herb_ninglu";

    internal static int Reserved
    {
        get
        {
            int doses = NPCManager.Instance?.GetAllNPC().Count(npc => npc?.Character?.ningluTrainingDay > 0) ?? 0;
            int cuttings = WorldMapSession.Progress?.functionalZones?.Count(zone =>
                !string.IsNullOrEmpty(zone?.pendingTransplantDiscipleId)) ?? 0;
            return doses + cuttings;
        }
    }

    internal static int Available => (WarehouseManager.Instance?.GetItemCount(ItemId) ?? 0) - Reserved;

    // 调用者先释放自己的预留，在一次同步结算中扣物并写入效果，再对外通知。
    internal static bool TryConsumeReleasedUnit() =>
        WarehouseManager.Instance?.TryApplyBatchSilently(new[] { new InventoryOperation(ItemId, -1) }).Success == true;
}
