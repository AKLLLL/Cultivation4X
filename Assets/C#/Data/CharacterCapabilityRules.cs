using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public enum MissionResultTier
{
    Insufficient,
    Qualified,
    Excellent
}

[Serializable]
public class MissionCapabilityEvaluation
{
    public int score;
    public MissionResultTier tier;
    public bool techniqueMatched;
    public bool traitMatched;
}

public static class CharacterCapabilityRules
{
    public static int CalculateCombatPower(NPCRuntime npc, int equipmentBonus = 0)
    {
        if (npc == null) return 0;
        int basePower = CombatPowerCalculator.Calculate(new CombatPowerInput
        {
            attack = npc.Attack,
            agility = npc.Agility,
            physique = npc.Physique,
            combatComprehension = npc.CombatComprehension,
            combatExperience = npc.CombatExperience,
            realm = npc.Realm,
            techniqueBonus = 0,
            artifactBonus = equipmentBonus
        });
        return (int)Math.Min(int.MaxValue, (long)basePower + CalculateCultivationCombatPower(npc));
    }

    /// <summary>炼气成长的派生贡献；不写回基础属性，跨层进度保持连续。</summary>
    public static int CalculateCultivationCombatPower(NPCRuntime npc)
    {
        if (npc?.Character == null || npc.Realm != CultivationRealm.QiRefining) return 0;
        int layer = Mathf.Clamp(npc.RealmLayer, 1, 3);
        float progress = npc.Character.naqiProgress;
        if (float.IsNaN(progress) || float.IsInfinity(progress)) progress = 0f;
        progress = Mathf.Clamp(progress, 0f, 100f);
        return Mathf.FloorToInt(20f * (layer - 1 + progress / 100f));
    }

    public static int CalculateCandidateCombatPower(FounderCandidateData candidate)
    {
        if (candidate == null) return 0;
        return Mathf.Max(0,
            candidate.attack * 2 +
            candidate.agility +
            candidate.physique * 2 +
            candidate.combatComprehension +
            20);
    }

    public static MissionCapabilityEvaluation EvaluateMission(MissionData data, NPCRuntime npc)
    {
        MissionCapabilityEvaluation result = new MissionCapabilityEvaluation { score = 100, tier = MissionResultTier.Qualified };
        if (data == null || npc == null)
        {
            result.score = 0;
            result.tier = MissionResultTier.Insufficient;
            return result;
        }

        List<float> ratios = new List<float>();
        bool requirementsPass = AddRatio(ratios, npc.Attack, data.requiredAttack);
        requirementsPass &= AddRatio(ratios, npc.Intelligence, data.requiredIntelligence);
        requirementsPass &= AddRatio(ratios, npc.CombatPower, data.requiredCombatPower);
        result.score = ratios.Count == 0 ? 100 : Mathf.FloorToInt(ratios.Average());

        result.techniqueMatched = TechniqueRules.HasAnyTag(npc.Character, data.preferredTechniqueTags);
        result.traitMatched = (data.preferredTraitIds ?? new List<string>()).Any(npc.Character.HasTrait);
        if (result.techniqueMatched) result.score += 10;
        if (result.traitMatched) result.score += 10;

        if (!requirementsPass)
        {
            result.tier = MissionResultTier.Insufficient;
            return result;
        }

        int excellentScore = data.excellentScore <= 0 ? 130 : data.excellentScore;
        result.tier = result.score >= excellentScore ? MissionResultTier.Excellent : MissionResultTier.Qualified;
        return result;
    }

    private static bool AddRatio(List<float> ratios, int actual, int required)
    {
        if (required <= 0) return true;
        ratios.Add(Mathf.Min(200f, Mathf.Max(0, actual) * 100f / required));
        return actual >= required;
    }
}
