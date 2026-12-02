using System.IO;
using System.Linq;
using Cultivation4X.WorldMap;
using NUnit.Framework;

public partial class FirstStageIntegrationTests
{
    [TestCase(false)]
    [TestCase(true)]
    public void NingluOpening_FirstDoseChangesActualTrainingAfterRestore(bool plant)
    {
        speed = 1f;
        CreateRuntimeManagers();
        time.ResetForNewGame();
        player.InitializeFoundingGame(MapGenerationSettings.ForSectOpening(48621));
        FoundingState founding = player.playerData.founding;
        var ordinary = founding.candidates.Where(candidate =>
            candidate.initialFeatureId != FoundingRules.HerbApprenticeFeature).ToArray();
        var apprentice = founding.candidates.Single(candidate =>
            candidate.initialFeatureId == FoundingRules.HerbApprenticeFeature);
        string trainee = ordinary[0].candidateId;
        string helper = ordinary[1].candidateId;
        string third = (plant ? apprentice : ordinary[2]).candidateId;
        Assert.IsTrue(player.ConfirmFounderSelection(new[] { trainee, helper, third }, out string reason), reason);
        foreach (var npc in npcs.GetAllNPC()) created.Add(npc.Data);
        Assert.IsTrue(player.SelectFoundingTechnique("qingmu", out reason), reason);
        Assert.IsTrue(player.ConfirmSectFounding("凝露宗", out reason), reason);
        var map = WorldMapSession.Current;
        int center = map.cells.First(cell =>
            WorldLocationRules.CanFoundFlatSect(map, WorldMapSession.Progress, cell.index)).index;
        Assert.IsTrue(player.ConfirmWorldSite(center, out reason), reason);
        var progress = WorldMapSession.Progress;
        int plot = progress.exploredCellIndices.First(cell => SectFunctionalZoneRules.CanPlan(map, progress, cell, out _));
        missions.LoadMissionsFromJson();
        Assert.AreEqual(1, NingluStock.Available);
        Assert.AreEqual(2, founding.village.totalLabor);
        Assert.Zero(founding.village.reservedLabor);

        MonthlyPlanTemplate normal = MonthlyPlanRules.CreateTemplate("修行");
        MonthlyPlanRules.Fill(normal, MonthlyActivityType.Training);
        foreach (string id in founding.selectedFounderIds)
            Assert.IsTrue(MonthlyPlanRules.BindDisciple(normal.id, id));
        if (plant)
        {
            var transplant = MonthlyPlanRules.CopyTemplate(normal.id);
            Assert.IsTrue(MonthlyPlanRules.BindDisciple(transplant.id, third));
            Assert.IsTrue(MonthlyPlanRules.TrySetDay(transplant, 2, MonthlyActivityType.SectDuty, out reason), reason);
            var care = MonthlyPlanRules.CopyTemplate(normal.id);
            Assert.IsTrue(MonthlyPlanRules.BindDisciple(care.id, helper));
            for (int day = 3; day <= 5; day++)
                Assert.IsTrue(MonthlyPlanRules.TrySetDay(care, day, MonthlyActivityType.SectDuty, out reason), reason);
            Assert.IsTrue(SectFunctionalZoneRules.TryArrangeTransplant(map, progress, plot, third, out reason), reason);
            Assert.AreEqual(FunctionalZoneStage.ClearingWithLabor, SectFunctionalZoneRules.GetZone(progress, plot).stage);
            Assert.AreEqual(2, founding.village.reservedLabor);
            Assert.IsFalse(NingluTrainingRules.TrySchedule(trainee, 1, out _));
            Assert.IsFalse(warehouse.RemoveItem(NingluStock.ItemId, 1));
            var pending = CaptureStateInMemory();
            pending.sect.founding.village.reservedLabor = 0;
            Assert.Throws<InvalidDataException>(() => SaveManager.ValidateWorldMapState(pending),
                "开田已开工但缺少两名预留劳力的存档应被拒绝");
            pending.sect.founding.village.reservedLabor = 2;
            var bad = pending.characters.Single(person => person.characterId == trainee);
            bad.ningluTrainingDay = 1;
            Assert.Throws<InvalidDataException>(() => SaveManager.ValidateWorldMapState(pending));
            bad.ningluTrainingDay = 0;
            RestoreScenario(pending);
            Assert.AreEqual(2, player.playerData.founding.village.reservedLabor);
            Assert.AreEqual(1, warehouse.GetItemCount(NingluStock.ItemId));
            Assert.Zero(NingluStock.Available);
            AdvanceDay();
            Assert.Zero(player.playerData.founding.village.reservedLabor, "D1 劳力开垦完毕即释放");
            Assert.AreEqual(1, warehouse.GetItemCount(NingluStock.ItemId), "劳力开垦不消耗种株");
            Assert.Zero(NingluStock.Available, "劳力释放后种株继续留给药童");
            Assert.IsTrue(SectFunctionalZoneRules.IsPendingTransplant(
                SectFunctionalZoneRules.GetZone(WorldMapSession.Progress, plot)));
            Assert.AreEqual(FunctionalZoneStage.Planned,
                SectFunctionalZoneRules.GetZone(WorldMapSession.Progress, plot).stage);
            RestoreScenario(CaptureStateInMemory());
            AdvanceDay();
            Assert.AreEqual(FunctionalZoneStage.Operational,
                SectFunctionalZoneRules.GetZone(WorldMapSession.Progress, plot).stage);
            Assert.AreEqual(0, warehouse.GetItemCount(NingluStock.ItemId));
            Assert.AreEqual("sect_transplant_ninglu", time.UnreadDaySettlement.discipleResults
                .Single(result => result.discipleId == third).actionId);
            Assert.Zero(player.playerData.founding.village.reservedLabor);
            RestoreScenario(CaptureStateInMemory());
            AdvanceDay();
            AdvanceDay();
            Assert.AreEqual(0, warehouse.GetItemCount(NingluStock.ItemId));
            AdvanceDay();
            Assert.AreEqual(1, warehouse.GetItemCount(NingluStock.ItemId));
            Assert.AreEqual("sect_harvest_herbs", time.UnreadDaySettlement.discipleResults
                .Single(result => result.discipleId == helper).actionId);
        }
        else
        {
            Assert.IsFalse(SectFunctionalZoneRules.TryArrangeTransplant(map, progress, plot, third, out _));
            Assert.IsTrue(SectFunctionalZoneRules.CanPlan(map, progress, plot, "herb_guiyuan_zone", out reason), reason);
        }

        int doseDay = plant ? 6 : 1;
        Assert.AreEqual(doseDay, time.ActiveDay);
        var beforeDose = CaptureStateInMemory();
        AdvanceDay();
        float untreated = npcs.GetRuntime(trainee).Character.latestCultivationResult.naqiGain;
        RestoreScenario(beforeDose);
        Assert.IsTrue(NingluTrainingRules.TrySchedule(trainee, doseDay, out reason), reason);
        Assert.IsFalse(NingluTrainingRules.TrySchedule(helper, doseDay, out _));
        RestoreScenario(CaptureStateInMemory());
        Assert.AreEqual(0, NingluStock.Available);
        AdvanceDay();
        var result = npcs.GetRuntime(trainee).Character.latestCultivationResult;
        Assert.Greater(untreated, 0f);
        Assert.AreEqual(untreated * 1.5f, result.naqiGain, 0.0001f);
        Assert.AreEqual(result.naqiGain - untreated, result.ningluBonus, 0.0001f);
        Assert.AreEqual(0, warehouse.GetItemCount(NingluStock.ItemId));
        TestContext.WriteLine($"D{doseDay} {trainee}, baseline={untreated:0.000}, with herb={result.naqiGain:0.000}");
        RestoreScenario(CaptureStateInMemory());
        AdvanceDay();
        Assert.AreEqual(0f, npcs.GetRuntime(trainee).Character.latestCultivationResult.ningluBonus);
        Assert.AreEqual(0, warehouse.GetItemCount(NingluStock.ItemId));
    }
}
