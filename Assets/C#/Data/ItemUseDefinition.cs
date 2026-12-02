using System;

public enum ItemUseTargetScope
{
    None = 0,
    OwnDisciple = 1
}

public enum ItemUseEffectType
{
    None = 0,
    ReduceRecoveryDays = 1,
    RestoreAura = 2
}

/// <summary>只描述当前支持的单次效果；没有通用效果链或待重放状态。</summary>
[Serializable]
public sealed class ItemUseDefinition
{
    public ItemUseTargetScope targetScope;
    public ItemUseEffectType effectType;
    public int amount;

    public bool IsValid() => targetScope == ItemUseTargetScope.OwnDisciple &&
        (effectType == ItemUseEffectType.ReduceRecoveryDays || effectType == ItemUseEffectType.RestoreAura) &&
        amount > 0;
}
