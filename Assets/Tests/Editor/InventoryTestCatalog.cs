using System.Collections.Generic;
using System.Reflection;

// 容量测试需要超过正式目录的物品种类；只给显式测试数据库注入定义，不绕过运行时校验。
internal static class InventoryTestCatalog
{
    public static void Register(ItemDatabase database, params string[] ids)
    {
        database.GetItem(FacilityRules.BasicMaterialId);
        var items = (Dictionary<string, ItemData>)typeof(ItemDatabase)
            .GetField("items", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(database);
        foreach (string id in ids)
            items[id] = new ItemData { itemId = id, itemName = id, maxStack = int.MaxValue };
    }
}
