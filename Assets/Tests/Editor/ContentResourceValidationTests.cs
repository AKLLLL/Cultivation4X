using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;

public class ContentResourceValidationTests
{
    [TestCase("missing")]
    [TestCase("self")]
    [TestCase("cycle")]
    [TestCase("other-facility")]
    [TestCase("other-output")]
    public void RecipeReplacementRejectsInvalidReferenceOrPurpose(string problem)
    {
        MissionData ordinary = Recipe("ordinary");
        MissionData story = Recipe("story");
        story.replacesRecipeId = ordinary.id;
        switch (problem)
        {
            case "missing": story.replacesRecipeId = "absent"; break;
            case "self": story.replacesRecipeId = story.id; break;
            case "cycle": ordinary.replacesRecipeId = story.id; break;
            case "other-facility": story.requiredFacility = FacilityType.SecretRealm; break;
            case "other-output": story.itemRewards[0].itemId = "pill_001"; break;
        }
        Assert.That(RecipeErrors(ordinary, story), Is.Not.Empty);
    }

    [Test]
    public void RecipeReplacementAcceptsMatchingPurposeWithoutAffectingIndependentRecipe()
    {
        MissionData ordinary = Recipe("ordinary");
        MissionData story = Recipe("story"); story.replacesRecipeId = ordinary.id;
        MissionData independent = Recipe("independent"); independent.itemRewards[0].itemId = "pill_001";
        Assert.That(RecipeErrors(ordinary, story, independent), Is.Empty);
    }

    private static MissionData Recipe(string id) => new MissionData
    {
        id = id, missionType = MissionType.Production, requiresFacility = true,
        isFacilityAction = true, requiredFacility = FacilityType.AlchemyRoom,
        itemRewards = new List<ItemReward> { new ItemReward { itemId = "healing_pill_001", count = 1 } }
    };

    private static List<string> RecipeErrors(params MissionData[] recipes) => (List<string>)typeof(ConfigValidator)
        .GetMethod("ProductionRecipeErrors", BindingFlags.Static | BindingFlags.NonPublic)
        .Invoke(null, new object[] { recipes });

    [TestCase("unknown", 1)]
    [TestCase("material_001", 0)]
    [TestCase("material_001", -1)]
    public void MissionContentRejectsInvalidItemReferenceOrQuantity(string id, int count)
    {
        var mission = new MissionData { id = "invalid-cost", itemCosts = new List<ItemReward>
            { new ItemReward { itemId = id, count = count } } };
        Assert.That(Errors(mission), Is.Not.Empty);
    }

    [Test]
    public void DuplicateRewardOverflowIsRejectedBeforeExecution()
    {
        var mission = new MissionData { id = "invalid-reward", itemRewards = new List<ItemReward>
        {
            new ItemReward { itemId = FacilityRules.BasicMaterialId, count = int.MaxValue },
            new ItemReward { itemId = FacilityRules.BasicMaterialId, count = 1 }
        } };
        Assert.That(Errors(mission), Has.Some.Contains("溢出"));
    }

    [TestCase("TriggerEvent", "missing-event")]
    [TestCase("UnsupportedEffect", "")]
    public void NodeUnknownExecutionOrEventReferenceIsRejected(string type, string eventId)
    {
        MissionData mission = NodeMission(new MissionEffectData { type = type, eventId = eventId });
        Assert.That(Errors(mission), Is.Not.Empty);
    }

    [Test]
    public void ExistingNoOpAndValidResourceAndLegacyReferenceAreAccepted()
    {
        MissionData mission = NodeMission(new MissionEffectData { type = "None" },
            new MissionEffectData { type = "RemoveItem", itemId = FacilityRules.BasicMaterialId, count = 1 },
            new MissionEffectData { type = "TriggerEvent", eventId = "known-event" });
        Assert.That(Errors(mission), Is.Empty);
    }

    [TestCase(0)]
    [TestCase(-1)]
    public void ExistingSignedDelayKeepsItsMeaning(int days)
    {
        Assert.That(Errors(NodeMission(new MissionEffectData { type = "Delay", value = days })), Is.Empty);
    }

    private static MissionData NodeMission(params MissionEffectData[] effects) => new MissionData
    {
        id = "node", nodes = new List<MissionNodeData> { new MissionNodeData
        { options = new List<MissionOptionData> { new MissionOptionData
        { effects = new List<MissionEffectData>(effects) } } } }
    };

    private static List<string> Errors(MissionData mission) => (List<string>)typeof(ConfigValidator)
        .GetMethod("MissionResourceErrors", BindingFlags.Static | BindingFlags.NonPublic)
        .Invoke(null, new object[] { mission, new HashSet<string> { FacilityRules.BasicMaterialId },
            new HashSet<string> { "known-event" } });
}
