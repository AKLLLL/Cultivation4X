using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Cultivation4X.WorldMap;
using NUnit.Framework;

public partial class FirstStageIntegrationTests
{
    private FoundingState StartVillage()
    {
        speed = 1f;
        CreateRuntimeManagers();
        time.ResetForNewGame();
        player.InitializeFoundingGame(MapGenerationSettings.ForSingleMountain(48621));
        var founding = player.playerData.founding;
        Assert.IsTrue(player.ConfirmFounderSelection(founding.candidates.Take(3).Select(c => c.candidateId), out string reason), reason);
        foreach (var npc in npcs.GetAllNPC()) created.Add(npc.Data);
        Assert.IsTrue(player.SelectFoundingTechnique("qingmu", out reason), reason);
        Assert.IsTrue(player.ConfirmSectFounding("青石寨", out reason), reason);
        var map = WorldMapSession.Current;
        int center = map.cells.Where(c => MountainOrders.CanFound(map, WorldMapSession.Progress, c.index))
            .OrderByDescending(c => map.GetNeighborIndices(c.index).Count(i => map.cells[i].isBuildable &&
                !SectFunctionalZoneRules.HasConflictingContent(map, WorldMapSession.Progress, i))).First().index;
        Assert.IsTrue(player.ConfirmWorldSite(center, out reason), reason);
        missions.LoadMissionsFromJson();
        Assert.AreEqual(center, founding.selectedWorldCellIndex);
        Assert.IsNull(map.GetLocation(WorldLocationRules.StarterVillageId));
        Assert.AreEqual("青石寨", map.GetLocationAt(map.cells[center]).name);
        Assert.IsTrue(npcs.GetAllNPC().All(n => n.Character.mountainCellIndex == center));
        return founding;
    }

    private void VillageDay()
    {
        if ((time.PauseReasons & PauseReason.MonthEnd) != 0) time.MarkSettlementRead();
        int start = time.CurrentDay;
        time.AdvanceOneDayForTesting();
        Assert.IsFalse(time.HasSettlementFailed);
        Assert.AreEqual(start + 1, time.CurrentDay, $"第{start + 1}天推进失败");
    }

    private void Issue(NPCRuntime actor, MountainOrderKind kind, int target)
    {
        Assert.IsTrue(MountainOrders.TryDispatch(actor, new[] { target }, kind, MountainReaction.Counter, out string reason), reason);
    }

    [Test]
    public void SingleMountain_NewVillageThroughHarvestCeremonyAndReload()
    {
        var founding = StartVillage();
        var map = WorldMapSession.Current;
        var progress = WorldMapSession.Progress;
        int center = founding.selectedWorldCellIndex;
        var available = map.GetNeighborIndices(center).Where(i => map.cells[i].isBuildable &&
            !SectFunctionalZoneRules.HasConflictingContent(map, progress, i)).ToList();
        Assert.GreaterOrEqual(available.Count, 3);
        var garden = available[0];
        foreach (var kind in new[] { VillageBuildingKind.FlowerGarden, VillageBuildingKind.House, VillageBuildingKind.Farm })
        {
            int cell = available[kind == VillageBuildingKind.FlowerGarden ? 0 : kind == VillageBuildingKind.House ? 1 : 2];
            Assert.IsTrue(VillageEconomyRules.TryStartBuilding(founding, map, progress, cell, kind, 0, out string reason), reason);
        }
        var worker = npcs.GetRuntime(founding.selectedFounderIds[1]);
        Issue(worker, MountainOrderKind.BuildFlowerGarden, garden);
        for (int i = 0; i < 12 && !founding.village.economy.buildings.All(b => b.completed); i++) VillageDay();
        Assert.IsTrue(founding.village.economy.buildings.All(b => b.completed));
        Issue(worker, MountainOrderKind.Station, garden);
        while (time.CurrentDay < VillageEconomyRules.HarvestDay) VillageDay();
        Assert.IsNull(worker.CurrentMission, "成熟日结束驻守");
        int flowers = warehouse.GetItemCount(VillageEconomyRules.FlowerId);
        Assert.Greater(flowers, 0);
        int eligible = founding.village.economy.eligibleAdults;
        int originalRoster = npcs.GetAllNPC().Count;
        var chief = npcs.GetRuntime(founding.village.economy.chiefId);
        Issue(chief, MountainOrderKind.HostCeremony, center);
        VillageDay();
        int tested = founding.village.economy.lastTested;
        Assert.AreEqual(Math.Min(eligible, flowers), tested);
        Assert.AreEqual(originalRoster + founding.village.economy.lastAwakened, npcs.GetAllNPC().Count);
        var snapshot = CaptureStateInMemory();
        RestoreScenario(snapshot);
        VillageDay();
        Assert.AreEqual(tested, player.playerData.founding.village.economy.lastTested);
        Assert.AreEqual(snapshot.characters.Count, npcs.GetAllNPC().Count);
        CaptureStateInMemory();
    }

    [Test]
    public void SingleMountain_MarchRestoreDiscoverAndClearToVictory()
    {
        var founding = StartVillage();
        var chiefId = founding.village.economy.chiefId;
        int initialCenter = founding.selectedWorldCellIndex;
        int first = WorldMapSession.Progress.mapSites.First(s => s.siteType == MapSiteType.BeastLair).cellIndex;
        var chief = npcs.GetRuntime(chiefId);
        Issue(chief, MountainOrderKind.Scout, first);
        VillageDay();
        var saved = CaptureStateInMemory();
        var oldPosition = chief.Character.mountainCellIndex;
        Assert.AreNotEqual(initialCenter, oldPosition);
        RestoreScenario(saved);
        Assert.AreEqual(oldPosition, npcs.GetRuntime(chiefId).Character.mountainCellIndex);
        // Test chooses targets from the fixture; the player-facing command can only clear after on-site scouting.
        for (int tries = 0; tries < 32 && !MountainThreatRules.IsTerminal; tries++)
        {
            var sites = WorldMapSession.Progress.mapSites.Where(s => s.siteType == MapSiteType.BeastLair &&
                s.siteState != MapSiteState.Investigated).ToList();
            if (sites.Count == 0) break;
            var actor = npcs.GetLivingNPC().Where(n => !MountainThreatRules.IsDown(n.CharacterId) &&
                n.Health == HealthState.Healthy).OrderByDescending(n => n.CombatPower).First();
            var lair = sites.OrderBy(s => MountainOrders.Path(WorldMapSession.Current, actor.Character.mountainCellIndex, s.cellIndex).Count).First();
            var kind = lair.revealState == MapContentRevealState.Discovered ? MountainOrderKind.Clear : MountainOrderKind.Scout;
            Issue(actor, kind, lair.cellIndex);
            for (int d = 0; d < 48 && actor.CurrentMission != null && !MountainThreatRules.IsTerminal; d++) VillageDay();
        }
        Assert.AreEqual(MountainOutcome.Won, player.playerData.founding.externalThreat.mountain.outcome);
        saved = CaptureStateInMemory();
        RestoreScenario(saved);
        Assert.IsTrue(MountainThreatRules.IsTerminal);
        Assert.AreEqual(0, time.AdvanceDaysForTesting(1));
        var menu = new MountainCommandMenu();
        var actions = new Dictionary<string, Action>();
        void ShowEnding()
        {
            actions.Clear();
            var village = player.playerData.founding;
            menu.Show(WorldMapSession.Current, WorldMapSession.Progress, village, village.selectedWorldCellIndex,
                _ => { }, (label, act) => actions.Add(label, act));
        }
        ShowEnding();
        Assert.IsFalse(actions.ContainsKey("确认开始新局"));
        actions["另开一局"]();
        ShowEnding();
        Assert.IsTrue(actions.ContainsKey("确认开始新局"));
        actions["保留本局"]();
        ShowEnding();
        Assert.IsTrue(actions.ContainsKey("另开一局"));
    }

    [Test]
    public void SingleMountain_InvalidReplacementPreservesRouteAndRepeatDayDoesNotMoveAgain()
    {
        var founding = StartVillage();
        var chief = npcs.GetRuntime(founding.village.economy.chiefId);
        int target = WorldMapSession.Progress.mapSites.First(s => s.siteType == MapSiteType.BeastLair).cellIndex;
        Issue(chief, MountainOrderKind.Scout, target);
        var original = chief.CurrentMission;
        Assert.IsFalse(MountainOrders.TryDispatch(chief, new[] { target }, MountainOrderKind.Rescue,
            MountainReaction.Counter, out _));
        Assert.AreSame(original, chief.CurrentMission);
        VillageDay();
        Assert.AreSame(original, chief.CurrentMission);
        int position = chief.Character.mountainCellIndex;
        missions.ProcessDay(time.CurrentDay);
        Assert.AreEqual(position, chief.Character.mountainCellIndex);
        Assert.IsFalse(events.TryTriggerSource(EventSource.Injury, chief));
    }

    [TestCase(48621)]
    [TestCase(int.MinValue)]
    [TestCase(int.MaxValue)]
    public void SectOpening_PlacementDeliversOneHerbAndOneLegalSurveyedPlot(int seed)
    {
        CreateRuntimeManagers();
        time.ResetForNewGame();
        player.InitializeFoundingGame(MapGenerationSettings.ForSectOpening(seed));
        var founding = player.playerData.founding;
        var map = WorldMapSession.Current;
        Assert.IsTrue(map.generationSettings.UsesFlatTerrain);
        Assert.IsFalse(MountainOrders.IsMountain);
        Assert.IsTrue(player.ConfirmFounderSelection(founding.candidates.Take(3).Select(c => c.candidateId), out string reason), reason);
        foreach (var npc in npcs.GetAllNPC()) created.Add(npc.Data);
        Assert.IsTrue(player.SelectFoundingTechnique("qingmu", out reason), reason);
        Assert.IsTrue(player.ConfirmSectFounding("云麓宗", out reason), reason);
        var home = map.cells.First(c => WorldLocationRules.CanFoundFlatSect(map, WorldMapSession.Progress, c.index));
        Assert.AreEqual(0, warehouse.GetItemCount(NingluStock.ItemId));
        Assert.IsTrue(player.ConfirmWorldSite(home.index, out reason), reason);
        var progress = WorldMapSession.Progress;
        int plot = progress.exploredCellIndices.Single();
        CollectionAssert.Contains(progress.revealedCellIndices, plot);
        CollectionAssert.Contains(map.GetNeighborIndices(home.index).ToArray(), plot);
        Assert.IsTrue(SectFunctionalZoneRules.CanPlan(map, progress, plot, out reason), reason);
        Assert.NotNull(map.GetLocation(WorldLocationRules.StarterVillageId));
        Assert.IsTrue(map.GetLocationAt(home).availableActions.Any(a => a.actionType == LocationActionType.ManageSect));
        Assert.IsFalse(player.ConfirmWorldSite(home.index, out _));
        Assert.AreEqual(1, warehouse.GetItemCount(NingluStock.ItemId));
        Assert.IsTrue(time.IsPaused);
        RestoreScenario(CaptureStateInMemory());
        Assert.AreEqual(1, warehouse.GetItemCount(NingluStock.ItemId));
        Assert.IsTrue(WorldMapSession.Current.generationSettings.IsSectOpening);
        Assert.IsTrue(SectFunctionalZoneRules.CanPlan(WorldMapSession.Current, WorldMapSession.Progress, plot, out reason), reason);
    }

    [Test]
    public void SingleMountain_ProductionSaveAndLoadWhileMarching()
    {
        var founding = StartVillage();
        var chief = npcs.GetRuntime(founding.village.economy.chiefId);
        int target = WorldMapSession.Progress.mapSites.First(s => s.siteType == MapSiteType.BeastLair).cellIndex;
        Issue(chief, MountainOrderKind.Scout, target);
        VillageDay();
        string dir = Path.Combine(Path.GetTempPath(), "cultivation4x-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var save = Add<SaveManager>("VillageTestPersistence");
        save.EditorSaveDirectory = dir;
        try
        {
            save.Save();
            int recorded = chief.Character.mountainCellIndex;
            Assert.IsTrue(File.Exists(save.GetSavePath()));
            Assert.AreEqual(Path.GetFullPath(dir), Path.GetFullPath(Path.GetDirectoryName(save.GetSavePath())));
            Assert.IsTrue(save.Load());
            var restored = npcs.GetRuntime(chief.CharacterId);
            Assert.AreEqual(recorded, restored.Character.mountainCellIndex);
            Assert.AreEqual(target, restored.CurrentMission.MountainOrder.target);

            var start = typeof(SaveManager).GetMethod("Start",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var startup = (System.Collections.IEnumerator)start.Invoke(save, null);
            while (startup.MoveNext()) { }
            Assert.IsTrue(save.StartNewGame(), "另开一局须经正式新档入口落盘");
            var replacement = save.CaptureState();
            Assert.IsTrue(WorldMapSession.Current.generationSettings.IsSectOpening);
            Assert.AreEqual(20, WorldMapSession.Current.width);
            Assert.AreEqual(16, WorldMapSession.Current.height);
            Assert.AreEqual(FoundingStage.CandidateSelection, replacement.sect.founding.stage);
            Assert.AreEqual(0, replacement.currentDay);
            Assert.IsEmpty(replacement.activeMissions);
            Assert.IsEmpty(replacement.characters);
            Assert.IsTrue(save.Load(), "重新启动的新档可以正常读取");
        }
        finally
        {
            foreach (string name in new[] { "cultivation4x-save.json", "cultivation4x-save.json.tmp", "cultivation4x-save.json.bak" })
                File.Delete(Path.Combine(dir, name));
            Directory.Delete(dir, false);
        }
    }
}
