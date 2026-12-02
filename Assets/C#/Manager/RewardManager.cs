using System.Collections.Generic;
using UnityEngine;


/// <summary>
/// 奖励管理器
/// </summary>
public class RewardManager : MonoBehaviour
{
    public static RewardManager Instance;

    private void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
        }
        else
        {
            Destroy(gameObject);
        }
    }
    /// <summary>
    /// 发放任务奖励
    /// </summary>
    /// <param name="npc">执行任务的NPC</param>
    /// <param name="reward">任务最终奖励</param>
    public void GiveReward(NPCRuntime npc, Reward reward)
    {
        TryGiveReward(npc, reward);
    }

    /// <summary>只提交完整物品奖励；任务终态与保存由调用方负责。</summary>
    public bool TryGiveReward(NPCRuntime npc, Reward reward)
    {
        if (npc == null || WarehouseManager.Instance == null ||
            !TryBuildOperations(reward, out List<InventoryOperation> operations)) return false;
        return WarehouseManager.Instance.TryApplyBatch(operations).Success;
    }

    public bool CanGiveReward(Reward reward)
    {
        return WarehouseManager.Instance != null &&
            TryBuildOperations(reward, out List<InventoryOperation> operations) &&
            WarehouseManager.Instance.PreviewBatch(operations).Success;
    }

    private static bool TryBuildOperations(Reward reward, out List<InventoryOperation> operations)
    {
        operations = new List<InventoryOperation>();
        if (reward == null) return false;
        foreach (ItemReward item in reward.Items ?? new List<ItemReward>())
        {
            if (item == null || item.count <= 0) return false;
            operations.Add(new InventoryOperation(item.itemId, item.count));
        }
        return true;
    }
}
