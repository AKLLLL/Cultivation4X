using System;
using System.Collections.Generic;

[Serializable]
public class MissionData
{
   
    // 任务ID
    public string id;
    // 任务名称
    public string name;
    // 描述
    public string description;
    // 目标类型
    public MissionType missionType;
    /// <summary>是否允许玩家在任务面板主动派遣。旧配置缺省时默认为 true，行为不变。</summary>
    public bool isPlayerAssignable = true;
    public int missionRank = 1;
    public bool requiresFacility;
    public FacilityType requiredFacility;
    public List<ItemReward> itemCosts = new List<ItemReward>();
    public bool isFacilityAction;
    /// <summary>此配方按原开放条件可见时，替代同设施中指定的普通配方入口。</summary>
    public string replacesRecipeId;
    public bool isStoryAction;
    public bool isMajorExperience;
    public FoundingActionKind foundingAction;
    public string foundingTargetId;
    public int laborCost;
    public ThreatMissionKind threatMissionKind;
    public bool generatedByMap;

    // 完成所需天数
    public int needDays;
    public float techniqueUnderstandingReward;
    /// <summary>成功交付奖励后增加的宗门传承整理进度；零表示不提供该收益。</summary>
    public int inheritancePreparationReward;
    //物品奖励
    public List<ItemReward> itemRewards;
    // 所需力量
    public int requiredAttack;
    // 所需智力
    public int requiredIntelligence;
    public int requiredCombatPower;
    public List<string> preferredTechniqueTags = new List<string>();
    public List<string> preferredTraitIds = new List<string>();
    public int excellentScore = 130;
    // 事件节点
    // </summary>
    public List<MissionNodeData> nodes;
}
