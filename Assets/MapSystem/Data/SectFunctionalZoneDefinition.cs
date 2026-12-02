using System;
using System.Collections.Generic;
using System.Linq;

namespace Cultivation4X.WorldMap
{
    [Serializable]
    public sealed class SectZoneSuitabilityDefinition
    {
        public List<BiomeType> favorableBiomes;
        public List<BiomeType> harshBiomes;
        public float dryMoistureBelow;
        public float favorableMoistureAtLeast;
        public float harshMultiplier;
        public float normalMultiplier;
        public float favorableMultiplier;

        internal bool IsValid()
        {
            return favorableBiomes != null && harshBiomes != null &&
                favorableBiomes.Concat(harshBiomes).All(biome => Enum.IsDefined(typeof(BiomeType), biome)) &&
                IsFinite(dryMoistureBelow) && IsFinite(favorableMoistureAtLeast) &&
                dryMoistureBelow >= 0f && favorableMoistureAtLeast <= 1f &&
                dryMoistureBelow <= favorableMoistureAtLeast &&
                IsPositive(harshMultiplier) && IsPositive(normalMultiplier) && IsPositive(favorableMultiplier) &&
                harshMultiplier <= normalMultiplier && normalMultiplier <= favorableMultiplier;
        }

        internal static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        internal static bool IsPositive(float value) => IsFinite(value) && value > 0f;
    }

    /// <summary>现有开垦、建立、照料、采收循环的内容参数，不定义任意流程或新增区域状态。</summary>
    [Serializable]
    public sealed class SectFunctionalZoneDefinition
    {
        public string id;
        public string displayName;
        public FunctionalZoneType type;
        public float plannedWork;
        public float developingWork;
        public float harvestWork;
        public string plannedEffectId;
        public string developingEffectId;
        public string careEffectId;
        public string harvestEffectId;
        public string outputItemId;
        public int outputCount;
        public SectZoneSuitabilityDefinition suitability;

        public bool IsValid(out string reason)
        {
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(displayName))
            { reason = "功能区定义缺少ID或名称"; return false; }
            if (type != FunctionalZoneType.HerbCultivation)
            { reason = "功能区类型尚不支持"; return false; }
            if (!SectZoneSuitabilityDefinition.IsPositive(plannedWork) ||
                !SectZoneSuitabilityDefinition.IsPositive(developingWork) ||
                !SectZoneSuitabilityDefinition.IsPositive(harvestWork))
            { reason = "功能区阶段工作量必须是有限正数"; return false; }
            if (plannedEffectId != SectDutyEffectIds.OpenHerbLand || developingEffectId != SectDutyEffectIds.PlantHerbs ||
                careEffectId != SectDutyEffectIds.CareHerbs || harvestEffectId != SectDutyEffectIds.HarvestHerbs)
            { reason = "功能区宗务效果不属于支持的经营循环"; return false; }
            if (string.IsNullOrWhiteSpace(outputItemId) || outputCount <= 0)
            { reason = "功能区产出配置无效"; return false; }
            if (suitability == null || !suitability.IsValid())
            { reason = "功能区适宜度参数无效"; return false; }
            reason = null;
            return true;
        }
    }

    public sealed class SectFunctionalZoneWorkResult
    {
        public bool worldChanged;
        public string outputItemId;
        public int outputCount;
        public string notice;
    }
}
