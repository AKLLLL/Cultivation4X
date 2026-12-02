using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

public class InventoryBatchTests
{
    private readonly List<GameObject> objects = new List<GameObject>();
    private WarehouseManager warehouse;
    private TimeManager time;
    private Dictionary<string, ItemData> definitions;

    [SetUp]
    public void SetUp()
    {
        WarehouseManager.Instance = null;
        TimeManager.Instance = null;
        ItemDatabase.Instance = null;
        warehouse = Add<WarehouseManager>();
        WarehouseManager.Instance = warehouse;
        warehouse.warehouseData.items = new List<ItemStack>();
        time = Add<TimeManager>();
        TimeManager.Instance = time;
        ItemDatabase database = Add<ItemDatabase>();
        ItemDatabase.Instance = database;
        definitions = Enumerable.Range(0, warehouse.GetCapacity() + 1).ToDictionary(index => "slot_" + index,
            index => new ItemData { itemId = "slot_" + index });
        definitions["a"] = new ItemData { itemId = "a", maxStack = 1 };
        definitions["b"] = new ItemData { itemId = "b" };
        definitions["currency"] = new ItemData { itemId = "currency", tags = new List<string> { "warehouse_capacity_exempt" } };
        typeof(ItemDatabase).GetField("items", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(database, definitions);
        typeof(ItemDatabase).GetField("isLoaded", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(database, true);
    }

    [TearDown]
    public void TearDown()
    {
        foreach (GameObject item in objects) if (item != null) Object.DestroyImmediate(item);
        objects.Clear();
        WarehouseManager.Instance = null;
        TimeManager.Instance = null;
        ItemDatabase.Instance = null;
    }

    [Test]
    public void FullWarehouseUsesDeclaredOrderAndCommitsWholeSegment()
    {
        FillSlots();
        var reverse = new[] { new InventoryOperation("b", 2), new InventoryOperation("slot_0", -1) };
        string before = JsonConvert.SerializeObject(warehouse.warehouseData);
        int notifications = 0;
        warehouse.OnInventoryChanged += () => notifications++;
        Assert.IsFalse(warehouse.PreviewBatch(reverse).Success);
        Assert.IsFalse(warehouse.TryApplyBatch(reverse).Success);
        Assert.AreEqual(before, JsonConvert.SerializeObject(warehouse.warehouseData));
        Assert.IsEmpty(time.CaptureWorldTime().pendingItemChanges);
        Assert.AreEqual(0, notifications);

        var forward = reverse.Reverse().ToArray();
        Assert.IsTrue(warehouse.PreviewBatch(forward).Success);
        Assert.AreEqual(before, JsonConvert.SerializeObject(warehouse.warehouseData), "预览不能改库存");
        InventoryBatchResult result = warehouse.TryApplyBatch(forward);
        Assert.IsTrue(result.Success, result.Reason);
        Assert.AreEqual(0, warehouse.GetItemCount("slot_0"));
        Assert.AreEqual(2, warehouse.GetItemCount("b"));
        Assert.AreEqual(warehouse.GetCapacity(), warehouse.GetUsedSlotCount());
        Assert.AreEqual(1, notifications);
        Assert.AreEqual(-1, result.ActualChanges.Single(change => change.itemId == "slot_0").countChange);
        Assert.AreEqual(2, result.ActualChanges.Single(change => change.itemId == "b").countChange);
    }

    [TestCase("unknown")]
    [TestCase("insufficient")]
    [TestCase("overflow")]
    public void LaterInvalidOperationLeavesAllInventoryAndLedgerUntouched(string failure)
    {
        warehouse.warehouseData.items.Add(new ItemStack { itemId = "a", count = failure == "overflow" ? int.MaxValue : 3 });
        var operations = new[]
        {
            new InventoryOperation("b", 1),
            new InventoryOperation(failure == "unknown" ? "not_defined" : "a", failure == "insufficient" ? -4 : 1)
        };
        string before = JsonConvert.SerializeObject(warehouse.warehouseData);
        int notifications = 0;
        warehouse.OnInventoryChanged += () => notifications++;
        InventoryBatchResult result = warehouse.TryApplyBatch(operations);
        Assert.IsFalse(result.Success);
        Assert.IsNotEmpty(result.Reason);
        Assert.IsEmpty(result.ActualChanges);
        Assert.AreEqual(before, JsonConvert.SerializeObject(warehouse.warehouseData));
        Assert.IsEmpty(time.CaptureWorldTime().pendingItemChanges);
        Assert.AreEqual(0, notifications);
    }

    [Test]
    public void CommitRechecksInventoryAfterSuccessfulPreview()
    {
        warehouse.warehouseData.items.Add(new ItemStack { itemId = "a", count = 3 });
        var operations = new[] { new InventoryOperation("a", -3), new InventoryOperation("b", 1) };
        Assert.IsTrue(warehouse.PreviewBatch(operations).Success);
        Assert.IsTrue(warehouse.RemoveItem("a", 1));
        string before = JsonConvert.SerializeObject(warehouse.warehouseData);
        Assert.IsFalse(warehouse.TryApplyBatch(operations).Success);
        Assert.AreEqual(before, JsonConvert.SerializeObject(warehouse.warehouseData));
        Assert.AreEqual(-1, time.CaptureWorldTime().pendingItemChanges.Single().countChange);
    }

    [Test]
    public void RepeatedItemOperationsKeepOrderInsteadOfOnlyCheckingTheirNet()
    {
        warehouse.warehouseData.items.Add(new ItemStack { itemId = "a", count = 3 });
        Assert.IsFalse(warehouse.TryApplyBatch(new[]
            { new InventoryOperation("a", -4), new InventoryOperation("a", 4) }).Success);
        InventoryBatchResult result = warehouse.TryApplyBatch(new[]
            { new InventoryOperation("a", 1), new InventoryOperation("a", -4) });
        Assert.IsTrue(result.Success, result.Reason);
        Assert.AreEqual(0, warehouse.GetItemCount("a"));
        Assert.AreEqual(-3, result.ActualChanges.Single().countChange);
        Assert.AreEqual(-3, time.CaptureWorldTime().pendingItemChanges.Single().countChange);
    }

    [Test]
    public void LedgerAndAllStockAreCommittedBeforeOneSafeNotification()
    {
        warehouse.warehouseData.items.Add(new ItemStack { itemId = "a", count = 3 });
        int first = 0;
        int second = 0;
        bool observed = false;
        warehouse.OnInventoryChanged += () =>
        {
            first++;
            List<ItemDayChange> ledger = time.CaptureWorldTime().pendingItemChanges;
            observed = warehouse.GetItemCount("a") == 1 && warehouse.GetItemCount("b") == 4 &&
                ledger.Single(change => change.itemId == "a").countChange == -2 &&
                ledger.Single(change => change.itemId == "b").countChange == 4;
            throw new InvalidOperationException("expected batch subscriber failure");
        };
        warehouse.OnInventoryChanged += () => second++;
        Assert.IsTrue(warehouse.TryApplyBatch(new[]
            { new InventoryOperation("a", -2), new InventoryOperation("b", 4) }).Success);
        Assert.IsTrue(observed);
        Assert.AreEqual(1, first);
        Assert.AreEqual(1, second);
    }

    [Test]
    public void EmptyOrNetZeroBatchDoesNotPublishChangeButInvalidOperationIsRejected()
    {
        int notifications = 0;
        warehouse.OnInventoryChanged += () => notifications++;
        Assert.IsTrue(warehouse.TryApplyBatch(new InventoryOperation[0]).Success);
        InventoryBatchResult result = warehouse.TryApplyBatch(new[]
            { new InventoryOperation("a", 1), new InventoryOperation("a", -1) });
        Assert.IsTrue(result.Success);
        Assert.IsEmpty(result.ActualChanges);
        Assert.IsEmpty(time.CaptureWorldTime().pendingItemChanges);
        Assert.AreEqual(0, notifications);
        Assert.IsFalse(warehouse.TryApplyBatch(new[] { new InventoryOperation("a", 0) }).Success);
        Assert.IsFalse(warehouse.TryApplyBatch(new InventoryOperation[] { null }).Success);
        Assert.IsFalse(warehouse.TryApplyBatch(new[] { new InventoryOperation("", 1) }).Success);
    }

    [Test]
    public void CapacityExemptionAndLegacySingleItemCallsUseTheSameRules()
    {
        FillSlots();
        Assert.IsTrue(warehouse.CanAddItem("currency", 5));
        Assert.IsTrue(warehouse.TryAddItem("currency", 5));
        Assert.AreEqual(warehouse.GetCapacity(), warehouse.GetUsedSlotCount());
        Assert.IsFalse(warehouse.CanAddRewards(new[] { new ItemReward { itemId = "b", count = 1 } }));
        Assert.IsFalse(warehouse.TryAddItem("b", 1));
        Assert.IsFalse(warehouse.TryAddItem("a", 0));
        Assert.IsFalse(warehouse.RemoveItem("currency", -1));
        Assert.IsFalse(warehouse.CanAddRewards(new[] { new ItemReward { itemId = "currency", count = -1 } }));
        Assert.IsFalse(warehouse.CanAddRewards(new[] { new ItemReward { itemId = "not_defined", count = 0 } }));
        Assert.IsTrue(warehouse.RemoveItem("slot_0", 1));
        Assert.IsTrue(warehouse.TryAddItem("a", 20), "maxStack尚未作为全仓数量上限，不能在抽取时改变玩法");
    }

    [Test]
    public void DefinitionLookupUsesTheSameResourcesWithoutAnInstance()
    {
        ItemDatabase.Instance = null;
        Assert.IsTrue(ItemDatabase.IsKnownItem(FacilityRules.BasicMaterialId));
        Assert.IsTrue(warehouse.TryAddItem(FacilityRules.BasicMaterialId, 2));
        Assert.IsFalse(ItemDatabase.IsKnownItem("not_a_real_definition"));
        Assert.IsFalse(warehouse.CanAddItem("not_a_real_definition", 1));
        Assert.IsFalse(warehouse.TryAddItem("not_a_real_definition", 1));
        warehouse.warehouseData.items.Add(new ItemStack { itemId = "not_a_real_definition", count = 1 });
        Assert.IsFalse(warehouse.RemoveItem("not_a_real_definition", 1));
    }

    [Test]
    public void DuplicateStoredCountsCannotOverflowDuringProjectionOrNormalization()
    {
        warehouse.warehouseData.items = new List<ItemStack>
        {
            new ItemStack { itemId = "a", count = int.MaxValue }, new ItemStack { itemId = "a", count = 1 }
        };
        string before = JsonConvert.SerializeObject(warehouse.warehouseData);
        Assert.IsFalse(warehouse.PreviewBatch(new[] { new InventoryOperation("b", 1) }).Success);
        Assert.IsFalse(warehouse.TryApplyBatch(new[] { new InventoryOperation("b", 1) }).Success);
        Assert.Throws<InvalidOperationException>(() => warehouse.NormalizeItems());
        Assert.AreEqual(before, JsonConvert.SerializeObject(warehouse.warehouseData));
    }

    private void FillSlots() => warehouse.warehouseData.items = Enumerable.Range(0, warehouse.GetCapacity())
        .Select(index => new ItemStack { itemId = "slot_" + index, count = 1 }).ToList();

    private T Add<T>() where T : Component
    {
        GameObject root = new GameObject(typeof(T).Name);
        objects.Add(root);
        return root.AddComponent<T>();
    }
}
