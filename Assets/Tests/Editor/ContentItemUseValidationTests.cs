using System.Linq;
using Newtonsoft.Json;
using NUnit.Framework;
using UnityEngine;

public sealed class ContentItemUseValidationTests
{
    [Test]
    public void RealItemsProvideTwoSupportedEffectsAndZhujiRemainsProductionOnly()
    {
        ItemData[] items = Resources.LoadAll<TextAsset>("Configs/Items")
            .Select(file => JsonConvert.DeserializeObject<ItemData>(file.text)).ToArray();
        ItemData[] usable = items.Where(item => item.use != null).ToArray();
        CollectionAssert.AreEquivalent(new[] { "healing_pill_001", "herb_002" }, usable.Select(item => item.itemId));
        Assert.That(usable.All(item => item.use.IsValid()), Is.True);
        CollectionAssert.AreEquivalent(new[] { "ReduceRecoveryDays", "RestoreAura" },
            usable.Select(item => item.use.effectType.ToString()));
        Assert.IsNull(items.Single(item => item.itemId == "pill_001").use,
            "筑基丹仅新增配方，不能未经定义就获得突破或其它物品效果");
        Assert.IsNull(JsonConvert.DeserializeObject<ItemData>("{\"itemId\":\"plain_item\"}").use);
    }

    [TestCase("{}")]
    [TestCase("{\"effectType\":\"RestoreAura\",\"amount\":20}")]
    [TestCase("{\"targetScope\":\"OwnDisciple\",\"amount\":20}")]
    [TestCase("{\"targetScope\":\"OwnDisciple\",\"effectType\":\"RestoreAura\"}")]
    [TestCase("{\"targetScope\":99,\"effectType\":\"RestoreAura\",\"amount\":20}")]
    [TestCase("{\"targetScope\":\"OwnDisciple\",\"effectType\":99,\"amount\":20}")]
    [TestCase("{\"targetScope\":\"OwnDisciple\",\"effectType\":\"ReduceRecoveryDays\",\"amount\":-2}")]
    public void IncompleteOrUnsupportedUseDefinitionIsRejected(string definition)
    {
        ItemData item = JsonConvert.DeserializeObject<ItemData>("{\"itemId\":\"invalid_use\",\"use\":" + definition + "}");
        Assert.IsNotNull(item.use);
        Assert.IsFalse(item.use.IsValid());
    }

    [Test]
    public void UnknownNamedEffectCannotSilentlyBecomeAValidDefault()
    {
        Assert.Throws<JsonSerializationException>(() => JsonConvert.DeserializeObject<ItemData>(
            "{\"itemId\":\"invalid_use\",\"use\":{\"targetScope\":\"OwnDisciple\",\"effectType\":\"UnknownEffect\",\"amount\":2}}"));
    }
}
