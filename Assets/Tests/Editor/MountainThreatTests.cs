using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Cultivation4X.WorldMap;
using Newtonsoft.Json;
using NUnit.Framework;
using UnityEngine;

public class MountainThreatTests
{
    private GameObject host;
    private PlayerManager player;
    private NPCManager roster;
    private WorldMap map;
    private WorldMapProgressState progress;
    private FoundingState Founding => player.playerData.founding;
    private MountainThreatState Threat => Founding.externalThreat.mountain;
    private const int Center = 9;

    [SetUp]
    public void SetUp()
    {
        WorldMapSession.Clear();
        host = new GameObject("MountainThreatTests");
        player = host.AddComponent<PlayerManager>();
        PlayerManager.Instance = player;
        roster = host.AddComponent<NPCManager>();
        NPCManager.Instance = roster;
        map = new WorldMap
        {
            width = 8, height = 8, cells = new WorldCell[64], generationSettings = new MapGenerationSettings { singleMountain = true }
        };
        for (int i = 0; i < 64; i++) map.cells[i] = new WorldCell
        { coord = new HexCoord(i % 8, i / 8), index = i, landform = LandformType.Plain, isBuildable = true };
        progress = new WorldMapProgressState();
        progress.mapSites.Add(new MapSiteData { siteType = MapSiteType.SectBase, cellIndex = Center, siteId = "player_sect_base" });
        progress.mapSites.Add(WorldMapContentRules.CreateCandidate(MapSiteType.BeastLair, 63));
        player.playerData.founding = new FoundingState { sectCreated = true, selectedWorldCellIndex = Center };
        Founding.village.economy = new VillageEconomyState();
        WorldMapSession.Set(map, progress);
        Assert.IsTrue(roster.CreateFounders(new[] { "chief", "aa", "bb" }.Select(id => new FounderCandidateData
        { candidateId = id, displayName = id, age = 20, attack = 200, physique = 10 })));
        foreach (var n in roster.GetLivingNPC()) n.Character.mountainCellIndex = Center;
        MountainThreatRules.Initialize(map, progress, Founding, 0);
    }

    [TearDown]
    public void TearDown()
    {
        if (roster != null) roster.ClearCharacters();
        UnityEngine.Object.DestroyImmediate(host);
        NPCManager.Instance = null;
        PlayerManager.Instance = null;
        WorldMapSession.Clear();
    }

    private List<MapSiteData> AliveLairs => progress.mapSites.Where(s => s.siteType == MapSiteType.BeastLair &&
        s.siteState == MapSiteState.None).ToList();

    private void ScoutAndClear(MapSiteData site, int day)
    {
        var chief = roster.GetRuntime("chief");
        chief.Character.mountainCellIndex = site.cellIndex;
        Assert.IsFalse(MountainThreatRules.HasGarrison(site.cellIndex), "隐藏兽巢不可通过行动列表泄露");
        Assert.IsTrue(MountainThreatRules.TryScout(chief, site.cellIndex, day, out _));
        Assert.AreEqual(MapSiteState.None, site.siteState, "探查不能自动清巢");
        Assert.IsTrue(MountainThreatRules.TryClear(chief, site.cellIndex, day, out bool keep, out _));
        Assert.IsFalse(keep);
        Assert.AreEqual(MapSiteState.Investigated, site.siteState);
    }

    [Test]
    public void AfterWarning_ClearingDelaysAndScalesRaid_OrWinsOnLastNest()
    {
        int predicted = Threat.expectedDay;
        ExternalThreatRules.ProcessDay(predicted - 1);
        Assert.AreEqual(2, Threat.warningStage);
        var first = AliveLairs.First();
        ScoutAndClear(first, predicted);
        Assert.AreEqual(predicted + 7, Threat.expectedDay);
        Assert.AreEqual(2, AliveLairs.Count);
        Assert.IsFalse(MountainThreatRules.TryClear(roster.GetRuntime("chief"), first.cellIndex, predicted, out _));
        var game = Snapshot(predicted);
        MountainThreatRules.Validate(JsonConvert.DeserializeObject<GameState>(JsonConvert.SerializeObject(game)));
        foreach (var site in AliveLairs) ScoutAndClear(site, predicted);
        Assert.IsTrue(MountainThreatRules.IsTerminal);
        Assert.AreEqual(MountainOutcome.Won, Threat.outcome);
        ExternalThreatRules.ProcessDay(Threat.expectedDay);
        Assert.IsEmpty(Threat.packs);
    }

    [Test]
    public void IncompleteClearance_ExpandsOnceIntoAdjacentLand_AndCannotWinOnUnreachableNest()
    {
        var before = AliveLairs.Select(l => l.cellIndex).ToList();
        ExternalThreatRules.ProcessDay(MountainThreatRules.ExpansionInterval);
        var after = AliveLairs.Where(l => !before.Contains(l.cellIndex)).Single();
        Assert.IsTrue(map.GetNeighborIndices(after.cellIndex).Any(before.Contains));
        ExternalThreatRules.ProcessDay(MountainThreatRules.ExpansionInterval);
        Assert.AreEqual(before.Count + 1, AliveLairs.Count);
        var snapshot = Snapshot(MountainThreatRules.ExpansionInterval);
        MountainThreatRules.Validate(snapshot);
        foreach (int neighbor in map.GetNeighborIndices(after.cellIndex)) map.cells[neighbor].landform = LandformType.DeepWater;
        Assert.Throws<InvalidDataException>(() => MountainThreatRules.Validate(snapshot));
    }

    [TestCase(0, MountainOutcome.Lost)]
    [TestCase(2, MountainOutcome.Playing)]
    public void CenterBreach_SettlesOnlyOnceWithFirstGoal(int initialKills, MountainOutcome outcome)
    {
        foreach (var npc in roster.GetLivingNPC()) npc.Character.mountainCellIndex = 63;
        Threat.phase = MountainRaidPhase.Attacking;
        Threat.endGoal = MountainThreatRules.BeastsPerLair;
        Threat.firstGoal = 2;
        Threat.killCount = initialKills;
        Threat.packs.Add(new MountainBeastPack { cellIndex = Center, count = Threat.endGoal - initialKills });
        Threat.centerIntegrity = 1;
        int population = Founding.village.population;
        ExternalThreatRules.ProcessDay(12);
        Assert.AreEqual(outcome, Threat.outcome);
        Assert.AreEqual(MountainRaidPhase.Ended, Threat.phase);
        Assert.IsEmpty(Threat.packs);
        Assert.AreEqual(0, Threat.centerIntegrity);
        int survivors = Founding.village.population;
        if (outcome == MountainOutcome.Playing)
        {
            Assert.Less(survivors, population);
            var actor = roster.GetRuntime("chief");
            actor.Character.mountainCellIndex = Center;
            Assert.IsTrue(MountainThreatRules.TryRebuildCenter(actor, Center, 13, out _));
            Assert.AreEqual(MountainThreatRules.MaxIntegrity, Threat.centerIntegrity);
        }
        ExternalThreatRules.ProcessDay(13);
        Assert.AreEqual(survivors, Founding.village.population);
    }

    [Test]
    public void AllKills_EndsSiegeAndLivingNestsRemain()
    {
        Threat.phase = MountainRaidPhase.Attacking;
        Threat.endGoal = 6;
        Threat.firstGoal = 2;
        Threat.packs.Add(new MountainBeastPack { cellIndex = Center, count = 6 });
        ExternalThreatRules.ProcessDay(10);
        Assert.AreEqual(6, Threat.killCount);
        Assert.AreEqual(MountainRaidPhase.Ended, Threat.phase);
        Assert.AreEqual(MountainOutcome.Playing, Threat.outcome);
        Assert.AreEqual(MountainThreatRules.MaxIntegrity, Threat.centerIntegrity);
    }

    [Test]
    public void ForecastDoesNotRevealNestsAndEndedRaidWaitsForNextYear()
    {
        WorldMapContentRules.RefreshHints(map, progress);
        foreach (var lair in AliveLairs)
        {
            Assert.AreEqual(MapContentRevealState.Hidden, lair.revealState);
            Assert.IsNull(map.GetLocationAt(map.cells[lair.cellIndex]), "未实地探查前不能发布地点门面");
            Assert.IsEmpty(MountainThreatRules.DescribeCell(lair.cellIndex));
        }
        Assert.IsFalse(MountainThreatRules.Summary().Contains(Threat.expectedDay.ToString()));
        int expected = Threat.expectedDay;
        // 该种子的第 240 日同时是兽巢扩张日；本例隔离预警与清巢后门槛缩减。
        ExternalThreatRules.ProcessDay(expected - 19);
        StringAssert.Contains(expected.ToString(), MountainThreatRules.Summary());
        ExternalThreatRules.ProcessDay(expected - 2);
        StringAssert.Contains("攻城预警", MountainThreatRules.Summary());
        ScoutAndClear(AliveLairs[0], expected - 1);
        ExternalThreatRules.ProcessDay(expected);
        Assert.IsEmpty(Threat.packs);
        ExternalThreatRules.ProcessDay(expected + 7);
        Assert.AreEqual(2 * MountainThreatRules.BeastsPerLair, Threat.endGoal);
        Assert.AreEqual(4, Threat.firstGoal);
        foreach (var pack in Threat.packs) pack.cellIndex = Center;
        foreach (var actor in roster.GetLivingNPC()) actor.Character.mountainCellIndex = Center;
        for (int i = 1; i <= 4 && Threat.phase == MountainRaidPhase.Attacking; i++)
            ExternalThreatRules.ProcessDay(expected + 7 + i);
        Assert.AreEqual(MountainOutcome.Playing, Threat.outcome);
        Assert.AreEqual(MountainRaidPhase.Ended, Threat.phase);
        ExternalThreatRules.ProcessDay(GameCalendarRules.DaysPerYear);
        Assert.AreEqual(MountainRaidPhase.Ended, Threat.phase);
        ExternalThreatRules.ProcessDay(GameCalendarRules.DaysPerYear + 1);
        Assert.IsEmpty(Threat.packs);
        Assert.AreEqual(MountainRaidPhase.Gathering, Threat.phase);
        Assert.AreEqual(2, Threat.raidYear);
        Assert.Greater(Threat.expectedDay, GameCalendarRules.DaysPerYear + 1);
    }

    [TestCase(MountainReaction.Ignore)]
    [TestCase(MountainReaction.Counter)]
    [TestCase(MountainReaction.Flee)]
    public void EncounterExecutesStandingOrderAndCannotRepeatOnSameDay(MountainReaction reaction)
    {
        var actor = roster.GetRuntime("chief");
        int cell = AliveLairs.First().cellIndex;
        actor.Character.mountainCellIndex = cell;
        int day = Enumerable.Range(1, 300).First(d =>
            (uint)SeedDerivation.Derive(map.effectiveSeed, $"patrol-{cell}-{d}-{actor.CharacterId}") % 100 < 45 &&
            (uint)SeedDerivation.Derive(map.effectiveSeed, $"mountain-hit-{actor.CharacterId}-{cell}-{d}") % 100 >= 50);
        int experience = actor.CombatExperience;
        bool stop = MountainThreatRules.ResolveEncounter(actor, reaction, day, out string report);
        Assert.IsNotEmpty(report);
        Assert.AreEqual(reaction == MountainReaction.Flee, stop);
        Assert.AreEqual(reaction == MountainReaction.Flee, actor.Character.mountainCellIndex != cell);
        Assert.AreEqual(reaction == MountainReaction.Counter, actor.CombatExperience > experience);
        Assert.IsFalse(MountainThreatRules.ResolveEncounter(actor, reaction, day, out report));
        Assert.IsNull(report);
        Assert.AreEqual(MapContentRevealState.Hidden, AliveLairs.First().revealState);
    }

    [Test]
    public void RescueAtSite_EndsWindowAndRepeatHasNoEffect()
    {
        var chief = roster.GetRuntime("chief");
        var wounded = roster.GetRuntime("aa");
        roster.Injured(wounded, 6, 10);
        Threat.wounded.Add(new MountainRescueWindow { characterId = wounded.CharacterId, deadline = 14 });
        chief.Character.mountainCellIndex = 12;
        Assert.IsFalse(MountainThreatRules.TryRescue(chief, Center, 14, out _));
        chief.Character.mountainCellIndex = Center;
        Assert.IsTrue(MountainThreatRules.TryRescue(chief, Center, 14, out _));
        Assert.IsFalse(MountainThreatRules.IsDown(wounded.CharacterId));
        Assert.IsFalse(MountainThreatRules.TryRescue(chief, Center, 14, out _));
        ExternalThreatRules.ProcessDay(14);
        Assert.IsTrue(wounded.Character.IsAlive);
        Assert.AreEqual(HealthState.LightInjury, wounded.Health);
    }

    [Test]
    public void MidRaidSave_HoldsPackPositionAndReplaysNoSettledDay()
    {
        int start = Threat.expectedDay;
        ExternalThreatRules.ProcessDay(start);
        Assert.AreEqual(MountainRaidPhase.Attacking, Threat.phase);
        var restored = JsonConvert.DeserializeObject<GameState>(JsonConvert.SerializeObject(Snapshot(start)));
        MountainThreatRules.Validate(restored);
        string before = JsonConvert.SerializeObject(restored.sect.founding.externalThreat.mountain);
        player.playerData = restored.sect;
        WorldMapSession.Set(restored.worldMap, restored.worldMapProgress);
        ExternalThreatRules.ProcessDay(start);
        Assert.AreEqual(before, JsonConvert.SerializeObject(Threat));
        Assert.AreEqual(Threat.packs.Select(p => p.cellIndex).Distinct().Count(), MountainThreatRules.VisibleRaiders().Count());
        ExternalThreatRules.ProcessDay(start + 1);
        Assert.AreEqual(start + 1, Threat.lastProcessedDay);
        Assert.AreEqual(Threat.endGoal, Threat.killCount + Threat.packs.Sum(p => p.count));
    }

    [TestCase(MountainReaction.Ignore)]
    [TestCase(MountainReaction.Counter)]
    [TestCase(MountainReaction.Flee)]
    public void RaiderContactOutsideCenter_RespectsStandingOrder(MountainReaction reaction)
    {
        var site = AliveLairs.First();
        var route = MountainOrders.Path(map, site.cellIndex, Center);
        Assert.Greater(route.Count, 2);
        // AdvancePacks 的同距选择由既有六角邻格顺序稳定决定。
        int guardCell = map.GetNeighborIndices(site.cellIndex)
            .First(c => MountainOrders.Path(map, c, Center).Count < route.Count);
        var chief = roster.GetRuntime("chief");
        chief.Character.mountainCellIndex = guardCell;
        chief.Character.mountainReaction = reaction;
        Threat.phase = MountainRaidPhase.Attacking;
        Threat.endGoal = MountainThreatRules.BeastsPerLair;
        Threat.firstGoal = 2;
        Threat.packs.Add(new MountainBeastPack { cellIndex = site.cellIndex, count = Threat.endGoal });
        int day = Enumerable.Range(1, 59).First(d => (uint)SeedDerivation.Derive(map.effectiveSeed,
            $"mountain-hit-chief-{guardCell}-{d}") % 100 >= 50);
        ExternalThreatRules.ProcessDay(day);
        Assert.AreEqual(reaction == MountainReaction.Counter, Threat.killCount > 0);
        Assert.AreEqual(reaction == MountainReaction.Flee, chief.Character.mountainCellIndex != guardCell);
        Assert.IsNotEmpty(chief.Character.mountainReport);
        StringAssert.Contains("攻城怪物", MountainThreatRules.DescribeCell(guardCell));
    }

    private GameState Snapshot(int day) => new GameState { worldMap = map, worldMapProgress = progress,
        sect = player.playerData, currentDay = day, characters = roster.GetLivingNPC().Select(n => n.Character).ToList() };
}
