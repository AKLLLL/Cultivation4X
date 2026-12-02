using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Cultivation4X.WorldMap;
using Newtonsoft.Json;
using NUnit.Framework;
using UnityEngine;

public sealed class ContentFunctionalZoneReferenceTests
{
    [Test]
    public void EveryConfiguredCropReferencesActualItemsAndDutyActions()
    {
        CollectionAssert.IsSubsetOf(new[] { "herb_qingling_zone", "herb_guiyuan_zone", "herb_ninglu_zone" },
            SectFunctionalZoneCatalog.All.Select(definition => definition.id).ToArray());
        foreach (SectFunctionalZoneDefinition definition in SectFunctionalZoneCatalog.All)
            Assert.That(Errors(definition), Is.Empty, definition.id);
    }

    [TestCase("item")]
    [TestCase("effect")]
    public void InvalidCropReferenceIsReportedWithDefinitionId(string invalid)
    {
        SectFunctionalZoneDefinition definition = JsonConvert.DeserializeObject<SectFunctionalZoneDefinition>(
            JsonConvert.SerializeObject(SectFunctionalZoneCatalog.Get(SectFunctionalZoneCatalog.DefaultDefinitionId)));
        if (invalid == "item") definition.outputItemId = "missing_crop_item";
        else definition.careEffectId = "missing_duty_effect";
        Assert.That(Errors(definition), Has.Some.Contains(definition.id));
    }

    private static List<string> Errors(SectFunctionalZoneDefinition definition)
    {
        HashSet<string> items = new HashSet<string>(Resources.LoadAll<TextAsset>("Configs/Items")
            .Select(file => JsonConvert.DeserializeObject<ItemData>(file.text).itemId));
        HashSet<string> effects = new HashSet<string>(DiscipleAIConfigLoader.Load().Actions
            .Where(action => action.executionKind == ActionExecutionKind.SectDuty).Select(action => action.sectDutyEffectId));
        return (List<string>)typeof(ConfigValidator).GetMethod("FunctionalZoneReferenceErrors",
            BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { definition, items, effects });
    }
}
