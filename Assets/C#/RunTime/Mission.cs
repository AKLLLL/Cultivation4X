using System.Linq;
using UnityEngine;

/// <summary>
/// 单个任务运行时实例
/// 保存运行时状态
/// </summary>
public class Mission
{

    public NPCRuntime AssignedNPC { get; private set; }

    // 静态配置
    public MissionData Data { get; private set; }

    // 当前状态
    public MissionState State { get; private set; }
    // 剩余天数
    public int RemainingDays { get; private set; }
    // 已经过天数
    public int ElapsedDays { get; private set; }
    internal MountainOrderState MountainOrder { get; set; }
    // 当前节点索引
    public int CurrentNodeIndex { get; private set; }
    public MissionNodeData CurrentNode { get; private set; }
    // 当前任务最终奖励。
    // 任务运行过程中可以不断修改。
    private Reward reward;
    public int CapabilityScore { get; private set; } = 100;
    public int CultivationCombatPowerContribution { get; private set; }
    public MissionResultTier ResultTier { get; private set; } = MissionResultTier.Qualified;
    private bool hasCapabilitySnapshot;
    public Cultivation4X.WorldMap.MapMissionContext MapContext { get; private set; }
    /// <summary>
    /// 节点选项效果执行失败的提示（例如物品不足）；失败时任务停留在 WaitingNode 并重新弹出面板。
    /// </summary>
    public string NodeFailureReason { get; private set; }

   
    public Mission(MissionData data)
    {
        Data = data;
        // 创建奖励
        reward = CreateReward(data);
        State = MissionState.NotStarted;
        CurrentNodeIndex = 0;
        ElapsedDays = 0;
    }
 
    // 获取奖励对象。
    // 用于任务节点修改奖励。
    public Reward Reward
    {
        get
        {
            return reward;
        }
    }
    // 根据 MissionData 创建奖励对象。
    private Reward CreateReward(MissionData data)
    {
        Reward reward = new Reward();

        reward.Items.AddRange(ActionAvailabilityRules.GetActualItemRewards(data));
        
        return reward;
    }
    /// <summary>
    /// 开始任务
    /// </summary>
    public void StartMission(NPCRuntime npc)
    {
        if (State != MissionState.NotStarted)
            return;
        AssignedNPC = npc;
        CaptureCapabilitySnapshot();
        State = MissionState.Active;
        // 从配置读取耗时
        RemainingDays = ActionAvailabilityRules.GetActualDuration(Data);
        // NPC进入任务状态
        NPCManager.Instance.StartMission(npc, this);
        Debug.Log($"NPC {npc.Data.npcName} 已经进入忙碌状态！");
        Debug.Log($"任务开始：{Data.name}，需要 {RemainingDays} 天");
    }
    /// <summary>
    /// 推进一天
    /// </summary>
    public void StartLaborMission()
    {
        if (State != MissionState.NotStarted)
            return;
        AssignedNPC = null;
        State = MissionState.Active;
        RemainingDays = Data.needDays;
        Debug.Log($"Labor mission started: {Data.name}, days {RemainingDays}");
    }

    public void PassOneDay()
    {
        
        if (State != MissionState.Active)
            return;
        //经过一天

        ElapsedDays++;

        CheckNode();
        RemainingDays--;
        // Debug.Log($"{Data.name} 剩余 {RemainingDays} 天");

        if (RemainingDays <= 0)
        {
            if (State == MissionState.Active)
            {
                MissionManager.Instance.EvaluateMission(this);
            }
        }
        
    }
    /// <summary>
    /// 检查任务节点
    /// </summary>
    private void CheckNode()
    {
        if (Data.nodes == null)
            return;

        if (CurrentNodeIndex >= Data.nodes.Count)
            return;

        MissionNodeData node =
            Data.nodes[CurrentNodeIndex];
        //目前只做按天触发
        if (node.triggerType == "Day")
        {
            if (ElapsedDays >= node.triggerValue)
            {
                TriggerNode(node);
            }
        }
    }
    /// <summary>
     /// 触发节点
     /// </summary>
    private void TriggerNode(MissionNodeData node){
        CurrentNode = node;

        Debug.Log($"任务节点：{Data.name} / {node.title} / 执行弟子：{AssignedNPC?.Data.npcName ?? "未知"}");
        Debug.Log(node.description);

        //暂停任务流程

        //等待玩家选择

        State = MissionState.WaitingNode;
        //通知任务管理器
        MissionManager.Instance.OnMissionNodeTriggered(this);
        EventManager.Instance?.TryTriggerSource(EventSource.MissionNode, AssignedNPC);


    }
    /// <summary>
    /// 玩家选择任务节点选项
    /// </summary>
    private bool resolvingOption;

    public void SelectOption(int index)
    {
        if (resolvingOption || State != MissionState.WaitingNode || CurrentNode?.options == null ||
            index < 0 || index >= CurrentNode.options.Count) return;
        MissionManager manager = MissionManager.Instance;
        if (manager != null && !manager.TryBeginNodeResolution(this)) return;
        resolvingOption = true;
        bool changed = false;
        bool appliedAny = false;
        bool refreshNode = false;
        try
        {
            MissionOptionData option = CurrentNode.options[index];
            if (option == null) { NodeFailureReason = "节点选项配置无效"; refreshNode = true; return; }
            if (!CheckRequirement(option))
            {
                changed = true;
                FailMission();
                return;
            }
            if (!PreflightEffects(option)) { refreshNode = true; return; }
            if (!ApplyEffects(option, out appliedAny))
            {
                changed = appliedAny;
                if (appliedAny) TerminateAfterPartialEffects(NodeFailureReason);
                else refreshNode = true;
                return;
            }
            changed = true;
            if (State == MissionState.WaitingNode) ContinueMission();
        }
        catch (System.Exception)
        {
            if (appliedAny) { changed = true; TerminateAfterPartialEffects("节点执行异常，已执行结果保留"); }
            throw;
        }
        finally
        {
            resolvingOption = false;
            manager?.EndNodeResolution(this);
            if (changed) SaveManager.Instance?.AutoSave();
            if (refreshNode && State == MissionState.WaitingNode) manager?.OnMissionNodeTriggered(this);
        }
    }

    // 检查选项条件
    private bool CheckRequirement(
    MissionOptionData option)
    {

        if (option.requirementType == "None")
            return true;


        if (AssignedNPC == null)
            return false;



        switch (option.requirementType)
        {

            case "Attack":

                return AssignedNPC.Attack
                    >= option.requirementValue;


            case "Intelligence":

                return AssignedNPC.Intelligence
                    >= option.requirementValue;


        }


        return true;

    }
    // 整条选项先预检；仅资源投影由仓库负责，执行时仍保留资源段与其他效果的声明顺序。
    private bool PreflightEffects(MissionOptionData option)
    {
        if (option.effects == null) return true;
        var operations = new System.Collections.Generic.List<InventoryOperation>();
        long delayedDays = RemainingDays;
        foreach (MissionEffectData effect in option.effects)
        {
            if (effect == null) { NodeFailureReason = "节点效果配置无效"; return false; }
            if (IsResourceEffect(effect))
            {
                if (effect.count <= 0) { NodeFailureReason = "节点物品数量必须为正数"; return false; }
                operations.Add(ToInventoryOperation(effect));
                continue;
            }
            switch (effect.type)
            {
                case "None": break;
                case "Delay":
                    delayedDays += effect.value;
                    if (delayedDays < int.MinValue || delayedDays > int.MaxValue)
                    { NodeFailureReason = "任务延迟天数无效"; return false; }
                    break;
                case "Injury":
                    if (effect.value <= 0 || NPCManager.Instance == null || AssignedNPC?.Character?.IsAlive != true)
                    { NodeFailureReason = "受伤效果的目标或参数无效"; return false; }
                    break;
                case "TriggerEvent":
                    string reason = "事件系统尚未初始化";
                    if (RandomEventManager.Instance == null ||
                        !RandomEventManager.Instance.CanTriggerEvent(effect.eventId, AssignedNPC, out reason))
                    { NodeFailureReason = reason; return false; }
                    break;
                default:
                    NodeFailureReason = $"不支持的节点效果：{effect.type}";
                    return false;
            }
        }
        if (operations.Count == 0) return true;
        if (WarehouseManager.Instance == null)
        { NodeFailureReason = "仓库系统尚未初始化，无法执行节点效果"; return false; }
        InventoryBatchResult result = WarehouseManager.Instance.PreviewBatch(operations);
        if (!result.Success) NodeFailureReason = InventoryFailureReason(result.Reason);
        return result.Success;
    }

    private static bool IsResourceEffect(MissionEffectData effect) =>
        effect != null && (effect.type == "AddItem" || effect.type == "RemoveItem");

    private static InventoryOperation ToInventoryOperation(MissionEffectData effect) =>
        new InventoryOperation(effect.itemId, effect.type == "RemoveItem" ? -effect.count : effect.count);

    private static string InventoryFailureReason(string reason) =>
        reason != null && reason.StartsWith("物品数量不足", System.StringComparison.Ordinal)
            ? $"材料不足：{reason}" : reason ?? "仓库无法完成物品变更";

    private bool ApplyEffects(MissionOptionData option, out bool appliedAny)
    {
        appliedAny = false;
        if (option.effects == null) return true;
        for (int index = 0; index < option.effects.Count;)
        {
            MissionEffectData effect = option.effects[index];
            if (IsResourceEffect(effect))
            {
                var operations = new System.Collections.Generic.List<InventoryOperation>();
                while (index < option.effects.Count && IsResourceEffect(option.effects[index]))
                    operations.Add(ToInventoryOperation(option.effects[index++]));
                InventoryBatchResult result = WarehouseManager.Instance.TryApplyBatch(operations);
                if (!result.Success) { NodeFailureReason = InventoryFailureReason(result.Reason); return false; }
                appliedAny = true;
                continue;
            }
            index++;
            if (effect.type == "None" || effect.type == "Delay" && effect.value == 0) continue;
            // 标记在领域调用之前：若调用中抛错，不能重放此前已发生的效果。
            appliedAny = true;
            switch (effect.type)
            {
                case "Delay": RemainingDays += effect.value; break;
                case "Injury": NPCManager.Instance.Injured(AssignedNPC, effect.value); break;
                case "TriggerEvent":
                    string reason = "事件系统尚未初始化";
                    if (RandomEventManager.Instance == null ||
                        !RandomEventManager.Instance.TryTriggerEvent(effect.eventId, AssignedNPC, out reason))
                    { NodeFailureReason = reason; return false; }
                    break;
                default: NodeFailureReason = $"不支持的节点效果：{effect.type}"; return false;
            }
            if (State != MissionState.WaitingNode)
            { NodeFailureReason = "节点效果使任务终止"; return false; }
        }
        return true;
    }

    internal void TerminateAfterPartialEffects(string reason)
    {
        NodeFailureReason = reason;
        // 已完成/已失败的任务不能因为后续处理异常重新回到可领奖或可选择状态。
        if (State == MissionState.Completed || State == MissionState.Cancelled || State == MissionState.Failed) return;
        State = MissionState.Failed;
        CurrentNode = null;
        MissionManager.Instance?.RecordPartialEffectsFailure(this, reason);
        MissionManager.Instance?.RemoveMission(this);
    }

    //节点选择后继续任务
    private void ContinueMission()
    {

        NodeFailureReason = null;
        CurrentNodeIndex++;


        State = MissionState.Active;


        CurrentNode = null;
        CheckNode();

        if (State == MissionState.Active && RemainingDays <= 0)
        {
            MissionManager.Instance.EvaluateMissionAfterNode(this);
            return;
        }

    }
    /// <summary>
    /// 完成任务
    /// </summary>
    public void CompleteMission()
    {
        if (
        State != MissionState.Active &&
        State != MissionState.WaitingNode &&
        State != MissionState.AwaitingReward
    )
            return;
        
        State = MissionState.Completed;

        Debug.Log($"任务完成：{Data.name}");

        //RewardManager.Instance.GiveReward(AssignedNPC, reward);
        MissionManager.Instance.RemoveMission(this);

        if (AssignedNPC != null)
        {
        
            Debug.Log($"NPC {AssignedNPC.Data.npcName} 任务完成，恢复空闲！");
        }

        CurrentNode = null;
    }
    //任务失败
    public void FailMission(bool applyInjury = true)
    {
        if (
         State != MissionState.Active &&
         State != MissionState.WaitingNode
         )
            return;

        State = MissionState.Failed;

        if (AssignedNPC != null && applyInjury)
        {
            NPCManager.Instance.Injured(
                AssignedNPC,
                FacilityRules.FailureInjuryDays(
                    PlayerManager.Instance?.HasFacility(FacilityType.ProtectionArray) == true)
            );

            Debug.Log(
                $"NPC {AssignedNPC.Data.npcName} 任务失败，受伤3天！"
            );
        }

        Debug.Log($"任务失败：{Data.name}");
        MissionManager.Instance?.NotifyMissionFailed(this);
        MissionManager.Instance?.RemoveMission(this);
    }

    public void CancelForVillageThreat()
    {
        if (State != MissionState.Active && State != MissionState.WaitingNode) return;
        State = MissionState.Failed;
        CurrentNode = null;
        MissionManager.Instance?.NotifyVillageThreatCancellation(this);
        MissionManager.Instance?.RemoveMission(this);
    }

    public void WaitForReward()
    {
        if (State != MissionState.Active && State != MissionState.WaitingNode) return;
        State = MissionState.AwaitingReward;
        CurrentNode = null;
    }

    public Mission(MissionData data, MissionSaveData saved, NPCRuntime npc)
    {
        Data = data;
        reward = saved.reward ?? CreateReward(data);
        State = saved.state;
        RemainingDays = saved.remainingDays;
        ElapsedDays = saved.elapsedDays;
        CurrentNodeIndex = saved.currentNodeIndex;
        AssignedNPC = npc;
        hasCapabilitySnapshot = saved.hasCapabilitySnapshot;
        CapabilityScore = saved.capabilityScore;
        CultivationCombatPowerContribution = saved.cultivationCombatPowerContribution;
        ResultTier = saved.resultTier;
        MapContext = saved.mapContext;
        MountainOrder = saved.mountainOrder;
        if (!hasCapabilitySnapshot && npc != null) CaptureCapabilitySnapshot();
        if (Data.nodes != null && CurrentNodeIndex < Data.nodes.Count && State == MissionState.WaitingNode)
            CurrentNode = Data.nodes[CurrentNodeIndex];
        if (npc != null && (State == MissionState.Active || State == MissionState.WaitingNode))
        {
            npc.CurrentMission = this;
            npc.SetState(NPCState.Busy);
        }
    }

    public MissionSaveData ToSaveData()
    {
        return new MissionSaveData
        {
            missionId = Data.id,
            assignedCharacterId = AssignedNPC?.CharacterId,
            state = State,
            remainingDays = RemainingDays,
            elapsedDays = ElapsedDays,
            currentNodeIndex = CurrentNodeIndex,
            reward = reward,
            hasCapabilitySnapshot = hasCapabilitySnapshot,
            capabilityScore = CapabilityScore,
            cultivationCombatPowerContribution = CultivationCombatPowerContribution,
            resultTier = ResultTier
            ,mapContext = MapContext,
            mountainOrder = MountainOrder
        };
    }

    public bool CancelAwaitingReward()
    {
        if (State != MissionState.AwaitingReward) return false;
        State = MissionState.Failed;
        CurrentNode = null;
        return true;
    }

    public void ConfigureMapMission(Cultivation4X.WorldMap.MapMissionContext context, Reward mapReward)
    {
        if (State != MissionState.NotStarted || context == null) return;
        MapContext = new Cultivation4X.WorldMap.MapMissionContext
        {
            actionType = context.actionType,
            targetCellIndex = context.targetCellIndex,
            targetSiteId = context.targetSiteId
        };
        reward = mapReward ?? new Reward();
    }

    public void CaptureCapabilitySnapshot()
    {
        if (hasCapabilitySnapshot || AssignedNPC == null) return;
        MissionCapabilityEvaluation evaluation = CharacterCapabilityRules.EvaluateMission(Data, AssignedNPC);
        CapabilityScore = evaluation.score;
        CultivationCombatPowerContribution = CharacterCapabilityRules.CalculateCultivationCombatPower(AssignedNPC);
        ResultTier = evaluation.tier;
        hasCapabilitySnapshot = true;
    }

    public void ApplyExcellentRewardBonus()
    {
        if (ResultTier != MissionResultTier.Excellent) return;
        ItemReward spiritStones = reward.Items.Find(item => item != null && item.itemId == FacilityRules.SpiritStoneId);
        if (spiritStones != null) spiritStones.count += Mathf.FloorToInt(spiritStones.count * 0.5f);
    }

    public bool CancelAutonomousByPlayer()
    {
        if (State != MissionState.Active || !MissionManager.IsAutonomousMission(Data) ||
            (Data.nodes != null && Data.nodes.Count > 0)) return false;
        State = MissionState.Cancelled;
        CurrentNode = null;
        MissionManager.Instance?.RemoveMission(this);
        return true;
    }
}
