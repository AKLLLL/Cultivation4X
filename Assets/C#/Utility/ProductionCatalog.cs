using System.Collections.Generic;
using System.Linq;

/// <summary>从既有任务定义派生生产入口，不保存独立配方、解锁或生产状态。</summary>
public static class ProductionCatalog
{
    public static bool IsRecipe(MissionData data) =>
        data != null && data.missionType == MissionType.Production && data.isFacilityAction;

    public static IReadOnlyList<MissionData> GetVisibleRecipes(FacilityType facility)
    {
        List<MissionData> visible = GetBaseVisibleRecipes(facility);
        HashSet<string> replaced = new HashSet<string>(visible
            .Where(recipe => !string.IsNullOrWhiteSpace(recipe.replacesRecipeId) && recipe.replacesRecipeId != recipe.id)
            .Select(recipe => recipe.replacesRecipeId));
        return visible.Where(recipe => !replaced.Contains(recipe.id)).OrderBy(recipe => recipe.id).ToList();
    }

    public static bool IsReplaced(MissionData recipe)
    {
        return IsRecipe(recipe) && GetBaseVisibleRecipes(recipe.requiredFacility).Any(replacement =>
            replacement.id != recipe.id && replacement.replacesRecipeId == recipe.id);
    }

    private static List<MissionData> GetBaseVisibleRecipes(FacilityType facility)
    {
        return (MissionManager.Instance?.GetMissionPool() ?? new List<MissionData>())
            .Where(recipe => IsRecipe(recipe) && recipe.requiredFacility == facility &&
                (!recipe.requiresFacility || PlayerManager.Instance?.HasFacility(recipe.requiredFacility) == true) &&
                ActionAvailabilityRules.IsPlayerVisibleBeforeRecipeReplacement(recipe)).ToList();
    }
}
