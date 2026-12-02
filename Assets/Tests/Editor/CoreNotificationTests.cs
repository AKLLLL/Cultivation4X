using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

public class CoreNotificationTests
{
    private readonly List<GameObject> objects = new List<GameObject>();

    [SetUp]
    public void SetUp()
    {
        WarehouseManager.Instance = null;
        TimeManager.Instance = null;
        PlayerManager.Instance = null;
        ItemDatabase.Instance = null;
        MissionManager.Instance = null;
        typeof(SaveManager).GetProperty("Instance").SetValue(null, null);
    }

    [TearDown]
    public void TearDown()
    {
        foreach (GameObject item in objects) UnityEngine.Object.DestroyImmediate(item);
        objects.Clear();
        WarehouseManager.Instance = null;
        TimeManager.Instance = null;
        PlayerManager.Instance = null;
        ItemDatabase.Instance = null;
        MissionManager.Instance = null;
        typeof(SaveManager).GetProperty("Instance").SetValue(null, null);
    }

    [TestCase(2)]
    [TestCase(-2)]
    public void Inventory_RecordsDeltaBeforeNotification_AndContinuesAfterSubscriberFailure(int change)
    {
        WarehouseManager warehouse = Add<WarehouseManager>();
        WarehouseManager.Instance = warehouse;
        TimeManager time = Add<TimeManager>();
        TimeManager.Instance = time;
        var deltas = (Dictionary<string, int>)typeof(TimeManager)
            .GetField("preAdvanceItemChanges", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(time);
        bool observedCommittedState = false;
        bool remainingListenerCalled = false;
        int original = warehouse.GetItemCount(FacilityRules.BasicMaterialId);
        warehouse.OnInventoryChanged += () =>
        {
            observedCommittedState = warehouse.GetItemCount(FacilityRules.BasicMaterialId) == original + change &&
                deltas.TryGetValue(FacilityRules.BasicMaterialId, out int value) && value == change;
            throw new InvalidOperationException("expected test subscriber failure");
        };
        warehouse.OnInventoryChanged += () => remainingListenerCalled = true;

        bool applied = change > 0
            ? warehouse.TryAddItem(FacilityRules.BasicMaterialId, change)
            : warehouse.RemoveItem(FacilityRules.BasicMaterialId, -change);

        Assert.IsTrue(applied);
        Assert.IsTrue(observedCommittedState);
        Assert.IsTrue(remainingListenerCalled);
        Assert.AreEqual(original + change, warehouse.GetItemCount(FacilityRules.BasicMaterialId));
    }

    [Test]
    public void LaborReservation_SubscriberFailureDoesNotInterruptReservationOrRelease()
    {
        PlayerManager player = Add<PlayerManager>();
        PlayerManager.Instance = player;
        player.playerData.founding.village.totalLabor = 5;
        player.playerData.founding.village.reservedLabor = 0;
        int refreshed = 0;
        player.OnFoundingChanged += () => throw new InvalidOperationException("expected test subscriber failure");
        player.OnFoundingChanged += () => refreshed++;
        Assert.IsTrue(player.TryReserveLabor(3, out string reason), reason);
        Assert.AreEqual(3, player.playerData.founding.village.reservedLabor);
        player.ReleaseLabor(3);
        Assert.AreEqual(0, player.playerData.founding.village.reservedLabor);
        Assert.AreEqual(2, refreshed);
    }

    [Test]
    public void MissionSubmission_DoesNotAllowIntermediateSave()
    {
        MissionManager missions = Add<MissionManager>();
        MissionManager.Instance = missions;
        SaveManager save = Add<SaveManager>();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        MethodInfo permission = typeof(SaveManager).GetMethod("IsSaveAllowed", flags);
        FieldInfo submission = typeof(MissionManager).GetField("submittingMission", flags);
        Assert.IsTrue((bool)permission.Invoke(save, new object[] { false }));
        submission.SetValue(missions, true);
        Assert.IsFalse((bool)permission.Invoke(save, new object[] { false }));
        submission.SetValue(missions, false);
        Assert.IsTrue((bool)permission.Invoke(save, new object[] { false }));
    }

    private T Add<T>() where T : Component
    {
        GameObject item = new GameObject(typeof(T).Name);
        objects.Add(item);
        return item.AddComponent<T>();
    }
}
