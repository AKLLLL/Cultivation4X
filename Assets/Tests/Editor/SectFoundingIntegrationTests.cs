using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Cultivation4X.WorldMap;
using Newtonsoft.Json;
using NUnit.Framework;
using UnityEngine;

public class SectFoundingIntegrationTests
{
    private readonly List<Object> objects = new List<Object>();

    [SetUp]
    public void SetUp()
    {
        PlayerManager.Instance = null;
        NPCManager.Instance = null;
        WorldMapSession.Clear();
        FoundingRules.ResetCatalogForTests();
    }

    [TearDown]
    public void TearDown()
    {
        foreach (Object item in objects)
            if (item != null) Object.DestroyImmediate(item);
        objects.Clear();
        PlayerManager.Instance = null;
        NPCManager.Instance = null;
        WorldMapSession.Clear();
        FoundingRules.ResetCatalogForTests();
    }

    [Test]
    public void FoundingFlow_CreatesExactlyOneSectBaseAfterPlacementConfirmation()
    {
        PlayerManager player = Add<PlayerManager>("Player");
        NPCManager npcs = Add<NPCManager>("NPCs");
        PlayerManager.Instance = player;
        NPCManager.Instance = npcs;
        player.InitializeNewFoundingGame(801);
        Assert.AreEqual(FoundingStage.CandidateSelection, player.playerData.founding.stage);
        WorldMap map = WorldMapSession.Current;
        int buildable = map.cells.First(cell => cell.isBuildable).index;

        List<string> founders = player.playerData.founding.candidates.Take(3)
            .Select(candidate => candidate.candidateId).ToList();
        Assert.IsTrue(player.ConfirmFounderSelection(founders, out string founderReason), founderReason);
        Assert.AreEqual(3, npcs.GetAllNPC().Count);
        Assert.IsTrue(player.SelectFoundingTechnique("qingmu", out string techniqueReason), techniqueReason);
        Assert.AreEqual(FoundingStage.SectConfirmation, player.playerData.founding.stage);
        Assert.IsNull(WorldMapProgressRules.GetSectBase(WorldMapSession.Progress));

        Assert.IsTrue(player.ConfirmSectFounding("  青云宗  ", out string reason), reason);
        Assert.AreEqual(FoundingStage.WorldSelection, player.playerData.founding.stage,
            "确认宗门身份后应进入 SectPlacement，而不是直接创建驻地");
        Assert.AreEqual("青云宗", player.playerData.founding.pendingSectName);
        Assert.IsNull(player.playerData.sectId);
        Assert.IsNull(WorldMapProgressRules.GetSectBase(WorldMapSession.Progress));

        Assert.IsTrue(player.ConfirmWorldSite(buildable, out string siteReason), siteReason);
        Assert.AreEqual(FoundingStage.Cave, player.playerData.founding.stage);
        Assert.IsTrue(player.playerData.founding.sectCreated,
            "选址完成即宗门成立，sectCreated 应立即为 true");
        Assert.IsFalse(player.playerData.founding.completed,
            "completed 只代表初创发展完成，选址时不得提前置真");
        Assert.AreEqual("青云宗", player.playerData.sectName);
        Assert.AreEqual(2, player.playerData.influenceRadius);
        MapSiteData sectBase = WorldMapProgressRules.GetSectBase(WorldMapSession.Progress);
        Assert.NotNull(sectBase);
        Assert.AreEqual(buildable, sectBase.cellIndex);
        Assert.AreEqual(KnowledgeState.Known,
            WorldMapInfluenceRules.GetCellState(map, WorldMapSession.Progress, sectBase.cellIndex).knowledge);
        Assert.IsFalse(WorldMapSession.Progress.revealedCellIndices.Contains(sectBase.cellIndex));
        Assert.AreEqual("青云宗", sectBase.siteName);
        Assert.AreEqual(1, WorldMapSession.Progress.influenceSources.Count);
        Assert.AreEqual(sectBase.siteId, WorldMapSession.Progress.influenceSources.Single().sourceId);
        InfluenceSourceData source = WorldMapSession.Progress.influenceSources.Single();
        Assert.AreEqual(WorldMapInfluenceRules.SectBaseStrength, source.baseStrength);
        Assert.AreEqual(WorldMapInfluenceRules.SectBaseRadius, source.radius);
        Assert.IsTrue(source.isActive);
        Assert.AreEqual(19, WorldMapSession.Progress.cellInfluences.Count);
        Assert.IsFalse(WorldMapSession.Progress.isInfluenceDirty);
        Assert.IsFalse(player.ConfirmSectFounding("第二宗门", out _));
        Assert.IsFalse(player.ConfirmWorldSite(buildable, out _));
        Assert.AreEqual(1, WorldMapSession.Progress.mapSites.Count(site =>
            site.siteType == MapSiteType.SectBase));
    }

    [Test]
    public void InvalidSectName_LeavesConfirmationStateUnchanged()
    {
        PlayerManager player = Add<PlayerManager>("Player");
        NPCManager npcs = Add<NPCManager>("NPCs");
        PlayerManager.Instance = player;
        NPCManager.Instance = npcs;
        AdvanceToConfirmation(player, 802);
        FoundingState founding = player.playerData.founding;
        GameState confirmationState = new GameState
        {
            worldMap = WorldMapSession.Current,
            worldMapProgress = WorldMapSession.Progress,
            sect = player.playerData,
            characters = NPCManager.Instance.GetAllNPC()
                .Select(npc => npc.Character).ToList()
        };
        Assert.DoesNotThrow(() => SaveManager.ValidateWorldMapState(confirmationState));
        GameState partialSect = JsonConvert.DeserializeObject<GameState>(
            JsonConvert.SerializeObject(confirmationState));
        partialSect.sect.foundedDay = 3;
        Assert.Throws<InvalidDataException>(() =>
            SaveManager.ValidateWorldMapState(partialSect));

        Assert.IsFalse(player.ConfirmSectFounding("A", out string reason));
        StringAssert.Contains("2–12", reason);
        Assert.AreEqual(FoundingStage.SectConfirmation, founding.stage);
        Assert.IsNull(player.playerData.sectId);
        Assert.IsNull(WorldMapProgressRules.GetSectBase(WorldMapSession.Progress));

        Assert.IsFalse(player.ConfirmSectFounding("宗门\n坏名", out _));
        Assert.AreEqual(FoundingStage.SectConfirmation, founding.stage);
        Assert.IsFalse(WorldMapSession.Progress.mapSites.Any(site => site.siteType == MapSiteType.SectBase));
    }

    [Test]
    public void VersionElevenSnapshot_RoundTripsSectProgressAndRejectsInconsistentBase()
    {
        PlayerManager player = Add<PlayerManager>("Player");
        NPCManager npcs = Add<NPCManager>("NPCs");
        PlayerManager.Instance = player;
        NPCManager.Instance = npcs;
        AdvanceToConfirmation(player, 803);
        Assert.IsTrue(player.ConfirmSectFounding("玄霄宗", out string reason), reason);
        int buildable = WorldMapSession.Current.cells.First(cell => cell.isBuildable).index;
        Assert.IsTrue(player.ConfirmWorldSite(buildable, out string siteReason), siteReason);
        GameState state = new GameState
        {
            worldMap = WorldMapSession.Current,
            worldMapProgress = WorldMapSession.Progress,
            sect = player.playerData,
            characters = NPCManager.Instance.GetAllNPC()
                .Select(npc => npc.Character).ToList()
        };

        Assert.AreEqual(SaveDataVersion.Current, state.version);
        Assert.DoesNotThrow(() => SaveManager.ValidateWorldMapState(state));
        GameState restored = JsonConvert.DeserializeObject<GameState>(
            JsonConvert.SerializeObject(state));
        Assert.DoesNotThrow(() => SaveManager.ValidateWorldMapState(restored));
        Assert.AreEqual("玄霄宗", restored.sect.sectName);
        Assert.AreEqual("玄霄宗", restored.sect.founding.pendingSectName);
        GameState invalidCapability = JsonConvert.DeserializeObject<GameState>(JsonConvert.SerializeObject(state));
        invalidCapability.activeMissions.Add(new MissionSaveData
        {
            missionId = "founding_village_help", hasCapabilitySnapshot = true,
            cultivationCombatPowerContribution = 61
        });
        Assert.Throws<InvalidDataException>(() => SaveManager.ValidateWorldMapState(invalidCapability));
        invalidCapability.activeMissions[0].cultivationCombatPowerContribution = 1;
        invalidCapability.activeMissions[0].hasCapabilitySnapshot = false;
        Assert.Throws<InvalidDataException>(() => SaveManager.ValidateWorldMapState(invalidCapability));
        GameState invalidNode = JsonConvert.DeserializeObject<GameState>(JsonConvert.SerializeObject(state));
        invalidNode.activeMissions.Add(new MissionSaveData
        {
            missionId = "founding_village_help", state = MissionState.WaitingNode,
            assignedCharacterId = state.characters[0].characterId, currentNodeIndex = 0
        });
        Assert.Throws<InvalidDataException>(() => SaveManager.ValidateWorldMapState(invalidNode),
            "无节点的任务不能恢复为WaitingNode，否则全局暂停将无法解除");
        GameState pendingDefense = JsonConvert.DeserializeObject<GameState>(JsonConvert.SerializeObject(state));
        pendingDefense.sect.founding.externalThreat = new ActiveThreatState
        {
            threatId = ExternalThreatRules.QingshiThreatId, status = ExternalThreatStatus.Active,
            responseDay = 1, selectedPlan = CombatPlanType.HeadOn,
            selectedCharacterIds = new List<string> { state.characters[0].characterId }
        };
        Assert.DoesNotThrow(() => SaveManager.ValidateWorldMapState(pendingDefense));
        pendingDefense = JsonConvert.DeserializeObject<GameState>(JsonConvert.SerializeObject(pendingDefense));
        Assert.DoesNotThrow(() => SaveManager.ValidateWorldMapState(pendingDefense));
        pendingDefense.sect.founding.externalThreat.responseDay = 0;
        Assert.Throws<InvalidDataException>(() => SaveManager.ValidateWorldMapState(pendingDefense));
        pendingDefense.sect.founding.externalThreat.responseDay = 1;
        pendingDefense.sect.founding.externalThreat.selectedCharacterIds.Add(state.characters[0].characterId);
        Assert.Throws<InvalidDataException>(() => SaveManager.ValidateWorldMapState(pendingDefense));
        Assert.AreEqual(player.playerData.founding.selectedWorldCellIndex,
            restored.worldMapProgress.mapSites.Single(site => site.siteType == MapSiteType.SectBase).cellIndex);
        Assert.AreEqual(state.worldMap.pointsOfInterest.Select(point => point.cellIndex),
            restored.worldMap.pointsOfInterest.Select(point => point.cellIndex));

        GameState milestones = JsonConvert.DeserializeObject<GameState>(JsonConvert.SerializeObject(state));
        milestones.sect.founding.firstLaborDeliveryDay = 1;
        milestones.sect.founding.firstGrowthAppliedDay = 1;
        milestones.sect.founding.firstGrowthAppliedCharacterId = milestones.sect.founding.selectedFounderIds[0];
        Assert.DoesNotThrow(() => SaveManager.ValidateWorldMapState(milestones));
        GameState milestoneCopy = JsonConvert.DeserializeObject<GameState>(JsonConvert.SerializeObject(milestones));
        Assert.That(milestoneCopy.sect.founding.firstLaborDeliveryDay, Is.EqualTo(1));
        Assert.That(milestoneCopy.sect.founding.firstGrowthAppliedCharacterId,
            Is.EqualTo(milestones.sect.founding.firstGrowthAppliedCharacterId));
        GameState completed = JsonConvert.DeserializeObject<GameState>(JsonConvert.SerializeObject(milestones));
        completed.sect.founding.completed = true;
        completed.sect.founding.stage = FoundingStage.Completed;
        completed.sect.founding.village.relation = 0;
        completed.sect.founding.village.totalLabor = 0;
        completed.sect.availableFacilities.Clear();
        Assert.DoesNotThrow(() => SaveManager.ValidateWorldMapState(completed), "完成后当前困难不能否定历史成果");
        completed.sect.founding.firstLaborDeliveryDay = -1;
        Assert.Throws<InvalidDataException>(() => SaveManager.ValidateWorldMapState(completed));
        completed.sect.founding.firstLaborDeliveryDay = 1;
        completed.sect.founding.firstGrowthAppliedDay = -1;
        completed.sect.founding.firstGrowthAppliedCharacterId = null;
        Assert.Throws<InvalidDataException>(() => SaveManager.ValidateWorldMapState(completed));
        milestoneCopy.sect.founding.firstLaborDeliveryDay = 2;
        Assert.Throws<InvalidDataException>(() => SaveManager.ValidateWorldMapState(milestoneCopy));
        milestoneCopy.sect.founding.firstLaborDeliveryDay = 1;
        milestoneCopy.sect.founding.firstGrowthAppliedCharacterId = "not_a_founder";
        Assert.Throws<InvalidDataException>(() => SaveManager.ValidateWorldMapState(milestoneCopy));

        GameState missingFounding = JsonConvert.DeserializeObject<GameState>(
            JsonConvert.SerializeObject(state));
        missingFounding.sect.founding = null;
        Assert.Throws<InvalidDataException>(() =>
            SaveManager.ValidateWorldMapState(missingFounding));

        GameState missingCharacters = JsonConvert.DeserializeObject<GameState>(
            JsonConvert.SerializeObject(state));
        missingCharacters.characters.Clear();
        Assert.Throws<InvalidDataException>(() =>
            SaveManager.ValidateWorldMapState(missingCharacters));

        GameState invalidStage = JsonConvert.DeserializeObject<GameState>(
            JsonConvert.SerializeObject(state));
        invalidStage.sect.founding.stage = (FoundingStage)99;
        Assert.Throws<InvalidDataException>(() =>
            SaveManager.ValidateWorldMapState(invalidStage));

        GameState missingTechnique = JsonConvert.DeserializeObject<GameState>(
            JsonConvert.SerializeObject(state));
        missingTechnique.sect.founding.stage = FoundingStage.SectConfirmation;
        missingTechnique.sect.founding.selectedTechniqueId = null;
        missingTechnique.sect.founding.pendingSectName = null;
        missingTechnique.sect.founding.selectedWorldCellIndex = -1;
        missingTechnique.sect.sectId = null;
        missingTechnique.sect.sectName = null;
        missingTechnique.sect.influenceRadius = 0;
        missingTechnique.worldMapProgress.mapSites.Clear();
        missingTechnique.worldMapProgress.influenceSources.Clear();
        missingTechnique.worldMapProgress.cellInfluences.Clear();
        Assert.Throws<InvalidDataException>(() =>
            SaveManager.ValidateWorldMapState(missingTechnique));

        restored.worldMapProgress.mapSites.Single(site => site.siteType == MapSiteType.SectBase).cellIndex =
            restored.worldMap.cells.Length - 1;
        Assert.Throws<InvalidDataException>(() =>
            SaveManager.ValidateWorldMapState(restored));

        GameState invalidSource = JsonConvert.DeserializeObject<GameState>(
            JsonConvert.SerializeObject(state));
        invalidSource.worldMapProgress.influenceSources.Single().cellIndex = -1;
        Assert.Throws<InvalidDataException>(() => SaveManager.ValidateWorldMapState(invalidSource));

        GameState invalidCache = JsonConvert.DeserializeObject<GameState>(
            JsonConvert.SerializeObject(state));
        invalidCache.worldMapProgress.cellInfluences.Single(item => item.level == InfluenceLevel.Core).value = 99;
        Assert.Throws<InvalidDataException>(() => SaveManager.ValidateWorldMapState(invalidCache));

        foreach (System.Action<InfluenceSourceData> invalidate in new System.Action<InfluenceSourceData>[]
                 {
                     source => source.baseStrength = 99,
                     source => source.radius = 1,
                     source => source.isActive = false
                 })
        {
            GameState invalidSchema = JsonConvert.DeserializeObject<GameState>(
                JsonConvert.SerializeObject(state));
            invalidate(invalidSchema.worldMapProgress.influenceSources.Single());
            Assert.Throws<InvalidDataException>(() => SaveManager.ValidateWorldMapState(invalidSchema));
        }
    }

    [Test]
    public void InfluenceLoadPreparation_DoesNotRepairMissingProgressOrSourceTruth()
    {
        PlayerManager player = Add<PlayerManager>("Player");
        PlayerManager.Instance = player;
        player.InitializeNewFoundingGame(804);
        GameState valid = new GameState
        {
            worldMap = WorldMapSession.Current,
            worldMapProgress = WorldMapSession.Progress,
            sect = player.playerData
        };
        Assert.DoesNotThrow(() => SaveManager.ValidateWorldMapState(valid));

        GameState missingProgress = JsonConvert.DeserializeObject<GameState>(
            JsonConvert.SerializeObject(valid));
        missingProgress.worldMapProgress = null;

        InvokeInfluencePreparation(missingProgress);

        Assert.IsNull(missingProgress.worldMapProgress);
        Assert.Throws<InvalidDataException>(() => SaveManager.ValidateWorldMapState(missingProgress));

        GameState missingSources = JsonConvert.DeserializeObject<GameState>(
            JsonConvert.SerializeObject(valid));
        missingSources.worldMapProgress.influenceSources = null;

        InvokeInfluencePreparation(missingSources);

        Assert.IsNull(missingSources.worldMapProgress.influenceSources);
        Assert.Throws<InvalidDataException>(() => SaveManager.ValidateWorldMapState(missingSources));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void InfluenceLoadPreparation_RecoversEmptyOrDirtyCache(bool dirty)
    {
        PlayerManager player = Add<PlayerManager>("Player");
        NPCManager npcs = Add<NPCManager>("NPCs");
        PlayerManager.Instance = player;
        NPCManager.Instance = npcs;
        AdvanceToConfirmation(player, dirty ? 805 : 806);
        Assert.IsTrue(player.ConfirmSectFounding("归元宗", out string reason), reason);
        int buildable = WorldMapSession.Current.cells.First(cell => cell.isBuildable).index;
        Assert.IsTrue(player.ConfirmWorldSite(buildable, out string siteReason), siteReason);
        GameState state = new GameState
        {
            worldMap = WorldMapSession.Current,
            worldMapProgress = WorldMapSession.Progress,
            sect = player.playerData,
            characters = npcs.GetAllNPC().Select(npc => npc.Character).ToList()
        };
        state = JsonConvert.DeserializeObject<GameState>(JsonConvert.SerializeObject(state));
        int expectedInfluenceCount = state.worldMapProgress.cellInfluences.Count;
        if (!dirty) state.worldMapProgress.cellInfluences.Clear();
        state.worldMapProgress.isInfluenceDirty = dirty;

        InvokeInfluencePreparation(state);

        Assert.IsFalse(state.worldMapProgress.isInfluenceDirty);
        Assert.AreEqual(expectedInfluenceCount, state.worldMapProgress.cellInfluences.Count);
        Assert.DoesNotThrow(() => SaveManager.ValidateWorldMapState(state));
    }

    [Test]
    public void SectConfirmationStage_DoesNotCountAsCaveForMissionRules()
    {
        FoundingState state = new FoundingState { stage = FoundingStage.SectConfirmation };
        Assert.IsFalse(FoundingRules.HasReachedCave(state));
        state.stage = FoundingStage.Cave;
        Assert.IsTrue(FoundingRules.HasReachedCave(state));
        state.stage = FoundingStage.Completed;
        Assert.IsTrue(FoundingRules.HasReachedCave(state));
    }

    private void AdvanceToConfirmation(PlayerManager player, int seed)
    {
        player.InitializeNewFoundingGame(seed);
        List<string> founders = player.playerData.founding.candidates.Take(3)
            .Select(candidate => candidate.candidateId).ToList();
        Assert.IsTrue(player.ConfirmFounderSelection(founders, out string founderReason), founderReason);
        Assert.IsTrue(player.SelectFoundingTechnique("qingmu", out string techniqueReason), techniqueReason);
    }

    private static void InvokeInfluencePreparation(GameState state)
    {
        MethodInfo method = typeof(SaveManager).GetMethod("PrepareInfluenceStateForValidation",
            BindingFlags.Static | BindingFlags.NonPublic);
        Assert.NotNull(method);
        method.Invoke(null, new object[] { state });
    }

    private T Add<T>(string name) where T : Component
    {
        GameObject obj = new GameObject(name);
        objects.Add(obj);
        return obj.AddComponent<T>();
    }
}
