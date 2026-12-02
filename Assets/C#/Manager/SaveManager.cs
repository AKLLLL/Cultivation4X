using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Cultivation4X.WorldMap;
using Newtonsoft.Json;
using UnityEngine;

internal sealed class SaveVersionMismatchException : Exception
{
    public SaveVersionMismatchException(string message) : base(message)
    {
    }
}

public class SaveManager : MonoBehaviour
{
    public static SaveManager Instance { get; private set; }
    private bool lastLoadFailedWithVersionMismatch;
    private bool isRestoringState;
    public bool IsRestoringState => isRestoringState;
    public bool IsInitializationComplete { get; private set; }
    public bool LoadedExistingSave { get; private set; }
    public bool InitializationFailed { get; private set; }
    public bool HasGameSession { get; private set; }
    public event Action<bool> OnInitializationCompleted;
    private const string SaveFileName = "cultivation4x-save.json";
    private string SavePath => Path.Combine(SaveDirectory, SaveFileName);
#if UNITY_EDITOR
    internal string EditorSaveDirectory { private get; set; }
#endif
    private string SaveDirectory
    {
        get
        {
#if UNITY_EDITOR
            if (!string.IsNullOrEmpty(EditorSaveDirectory)) return EditorSaveDirectory;
            if (Application.isBatchMode)
            {
                string isolated = Environment.GetEnvironmentVariable("CULTIVATION4X_TEST_SAVE_DIR");
                if (!string.IsNullOrWhiteSpace(isolated) && Path.IsPathRooted(isolated)) return isolated;
            }
#endif
            return Application.persistentDataPath;
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (Instance == null) new GameObject("SaveManager").AddComponent<SaveManager>();
    }

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        DontDestroyUtility.MarkPersistent(gameObject);
    }

    private IEnumerator Start()
    {
        yield return null;
        if (MapTestBootstrap.IsTestScene)
        {
            IsInitializationComplete = true;
            HasGameSession = false;
            yield break;
        }
        lastLoadFailedWithVersionMismatch = false;
        if (File.Exists(SavePath))
        {
            if (Load())
            {
                LoadedExistingSave = true;
                InitializationFailed = false;
                HasGameSession = true;
            }
            else if (lastLoadFailedWithVersionMismatch)
            {
                Debug.LogWarning("旧版存档不能载入，请从主菜单建立新档。");
                LoadedExistingSave = false;
                InitializationFailed = false;
                HasGameSession = false;
            }
            else
            {
                LoadedExistingSave = false;
                InitializationFailed = true;
                HasGameSession = false;
            }
        }
        else
        {
            // 无存档停在主菜单，等待 MainMenuPanel 调用 StartNewGame。
            LoadedExistingSave = false;
            InitializationFailed = false;
            HasGameSession = false;
        }
        IsInitializationComplete = true;
        OnInitializationCompleted?.Invoke(LoadedExistingSave);
    }

    /// <summary>主菜单开始新游戏：创建新档并让 GameFlowState 进入角色创建。</summary>
    public bool StartNewGame()
    {
        if (!IsInitializationComplete || InitializationFailed) return false;
        LoadedExistingSave = false;
        InitializationFailed = !InitializeNewGame();
        OnInitializationCompleted?.Invoke(LoadedExistingSave);
        return !InitializationFailed;
    }

    private bool InitializeNewGame()
    {
        try
        {
            int seed = unchecked(Environment.TickCount ^ DateTime.UtcNow.Millisecond);
            TimeManager.Instance?.ResetForNewGame();
            PlayerManager.Instance?.InitializeFoundingGame(MapGenerationSettings.ForSectOpening(seed));
            NPCManager.Instance?.ClearCharacters();
            if (WarehouseManager.Instance != null) WarehouseManager.Instance.warehouseData = new WarehouseData();
            MissionManager.Instance?.RestoreMissions(null);
            EventManager.Instance?.RestoreState(null, null, seed, 0);
            MissionManager.Instance?.RestoreDailyCandidates(TimeManager.Instance == null ? 0 : TimeManager.Instance.CurrentDay,
                new System.Collections.Generic.List<string>());
            if (!TrySave(false)) throw new IOException("无法保存新游戏的初始完整状态");
            HasGameSession = true;
            return true;
        }
        catch (Exception exception)
        {
            HasGameSession = false;
            Debug.LogError($"初始化新存档失败: {exception}");
            return false;
        }
    }

    public GameState CaptureState()
    {
        WorldMapContentRules.EnsureCandidates(WorldMapSession.Current, WorldMapSession.Progress);
        WorldMapInfluenceRules.EnsureCurrent(WorldMapSession.Current, WorldMapSession.Progress);
        WorldMapContentRules.RefreshHints(WorldMapSession.Current, WorldMapSession.Progress);
        return new GameState
        {
            currentDay = TimeManager.Instance == null ? 0 : TimeManager.Instance.CurrentDay,
            worldTime = TimeManager.Instance == null ? new WorldTimeSaveData() : TimeManager.Instance.CaptureWorldTime(),
            randomSeed = EventManager.Instance == null ? 48621 : EventManager.Instance.RandomSeed,
            randomRollCount = EventManager.Instance == null ? 0 : EventManager.Instance.RandomRollCount,
            sect = PlayerManager.Instance == null ? new PlayerData() : PlayerManager.Instance.playerData,
            worldMap = WorldMapSession.Current,
            worldMapProgress = WorldMapSession.Progress ?? new WorldMapProgressState(),
            warehouse = WarehouseManager.Instance == null ? new WarehouseData() : WarehouseManager.Instance.warehouseData,
            characters = NPCManager.Instance == null
                ? new System.Collections.Generic.List<CharacterState>()
                : NPCManager.Instance.GetAllNPC().Select(npc => npc.Character).ToList(),
            activeMissions = MissionManager.Instance == null
                ? new System.Collections.Generic.List<MissionSaveData>()
                : MissionManager.Instance.GetActiveMissions().Select(mission => mission.ToSaveData()).ToList(),
            eventHistory = EventManager.Instance == null
                ? new System.Collections.Generic.List<EventHistoryRecord>()
                : EventManager.Instance.GetHistory().ToList(),
            pendingEvents = EventManager.Instance == null
                ? new System.Collections.Generic.List<PendingEvent>()
                : EventManager.Instance.GetPendingEvents().ToList(),
            missionCandidateDay = MissionManager.Instance == null ? -1 : MissionManager.Instance.MissionCandidateDay,
            dailyMissionCandidateIds = MissionManager.Instance == null
                ? new System.Collections.Generic.List<string>()
                : MissionManager.Instance.GetDailyMissionCandidateIds().ToList(),
            eventInbox = EventManager.Instance == null ? new System.Collections.Generic.List<EventInboxEntry>() : EventManager.Instance.GetInbox().ToList(),
            activeEventEntryId = EventManager.Instance?.ActiveEventEntryId,
            nextInboxSequence = EventManager.Instance == null ? 0 : EventManager.Instance.NextInboxSequence,
            eventGeneratedDay = EventManager.Instance == null ? -1 : EventManager.Instance.GeneratedDay,
            eventGeneratedOrdinaryCount = EventManager.Instance == null ? 0 : EventManager.Instance.GeneratedOrdinaryCount,
            unreadDaySettlement = TimeManager.Instance?.UnreadDaySettlement
        };
    }

    public void Save() => TrySave(false);

    /// <summary>只允许日结编排在整轮成功后的最终保存窗口调用。</summary>
    public bool SaveAfterSettlement() => TrySave(true);

    private bool IsSaveAllowed(bool completedSettlement)
    {
        TimeManager time = TimeManager.Instance;
        if (InitializationFailed || isRestoringState || time?.HasSettlementFailed == true ||
            ItemUseService.IsCommittingItemUse ||
            MissionManager.Instance?.IsSubmittingMission == true ||
            MissionManager.Instance?.IsResolvingOutcome == true ||
            EventManager.Instance?.IsResolvingEffects == true) return false;
        if (completedSettlement && time?.IsSavingCompletedDay != true) return false;
        return time?.IsAdvancingDay != true || (completedSettlement && time.IsSavingCompletedDay);
    }

    private bool TrySave(bool completedSettlement)
    {
        if (InitializationFailed)
        {
            Debug.LogWarning("存档初始化失败，已阻止覆盖存档");
            return false;
        }
        // 中途保存请求由该日最后一次完整保存覆盖；不把半轮状态写到磁盘。
        if (!IsSaveAllowed(completedSettlement)) return false;
        try
        {
            string json = JsonConvert.SerializeObject(CaptureState(), Formatting.Indented);
            string temporaryPath = SavePath + ".tmp";
            string backupPath = SavePath + ".bak";
            File.WriteAllText(temporaryPath, json);
            if (File.Exists(backupPath)) File.Delete(backupPath);
            if (File.Exists(SavePath)) File.Move(SavePath, backupPath);
            File.Move(temporaryPath, SavePath);
            if (File.Exists(backupPath)) File.Delete(backupPath);
            return true;
        }
        catch (Exception exception)
        {
            Debug.LogError($"保存失败: {exception.Message}");
            // 正式档被替换失败时，尝试从备份恢复，避免丢失旧档。
            try
            {
                if (!File.Exists(SavePath) && File.Exists(SavePath + ".bak"))
                    File.Move(SavePath + ".bak", SavePath);
            }
            catch (Exception restoreException)
            {
                Debug.LogError($"恢复旧档失败: {restoreException.Message}");
            }
            return false;
        }
    }

    public bool Load()
    {
        if (!File.Exists(SavePath)) return false;
        bool restorationStarted = false;
        try
        {
            GameState state = DeserializeCurrentVersion(File.ReadAllText(SavePath));

            NormalizeCurrentVersionCollections(state);
            PrepareInfluenceStateForValidation(state);
            ValidateWorldMapState(state);
            MigrateState(state);
            restorationStarted = true;
            isRestoringState = true;
            HasGameSession = false;
            TimeManager.Instance?.RestoreDay(state.currentDay);
            if (PlayerManager.Instance != null) PlayerManager.Instance.playerData = state.sect ?? new PlayerData();
            WorldMapSession.Set(state.worldMap, state.worldMapProgress);
            if (WarehouseManager.Instance != null)
            {
                WarehouseManager.Instance.warehouseData = state.warehouse ?? new WarehouseData();
                WarehouseManager.Instance.NormalizeItems();
            }
            NPCManager.Instance?.RestoreCharacters(state.characters);
            MissionManager.Instance?.RestoreMissions(state.activeMissions);
            PlayerManager.Instance?.ReconcileReservedLabor(MissionManager.Instance?.GetActiveMissions());
            int candidateDay = state.missionCandidateDay < 0 ? state.currentDay : state.missionCandidateDay;
            MissionManager.Instance?.RestoreDailyCandidates(candidateDay, state.dailyMissionCandidateIds);
            EventManager.Instance?.RestoreState(state.eventHistory, state.pendingEvents, state.randomSeed, state.randomRollCount,
                state.eventInbox, state.activeEventEntryId, state.nextInboxSequence, state.eventGeneratedDay, state.eventGeneratedOrdinaryCount);
            // 全部玩法状态恢复后才解除失败锁；读档始终先暂停。
            TimeManager.Instance?.RestoreWorldTime(state.worldTime);
            TimeManager.Instance?.RestoreUnreadSettlement(state.unreadDaySettlement);
            InitializationFailed = false;
            HasGameSession = true;
            return true;
        }
        catch (SaveVersionMismatchException exception)
        {
            lastLoadFailedWithVersionMismatch = true;
            Debug.LogWarning($"旧版本存档不兼容，将自动舍弃并创建新档: {exception.Message}");
            return false;
        }
        catch (Exception exception)
        {
            lastLoadFailedWithVersionMismatch = false;
            if (restorationStarted)
            {
                HasGameSession = false;
                TimeManager.Instance?.MarkSettlementFailed();
            }
            Debug.LogError($"读取存档失败: {exception}");
            return false;
        }
        finally { isRestoringState = false; }
    }

    public void AutoSave() => Save();
    public string GetSavePath() => SavePath;

    private static GameState DeserializeCurrentVersion(string json)
    {
        GameState state = JsonConvert.DeserializeObject<GameState>(json);
        int version = state?.version ?? -1;
        if (version > SaveDataVersion.Current)
            throw new InvalidDataException("存档版本高于当前游戏版本，拒绝读取");
        if (version < SaveDataVersion.Current)
            throw new SaveVersionMismatchException("存档版本低于当前游戏版本");
        return state;
    }

    public static void MigrateState(GameState state)
    {
        int sourceVersion = state.version;
        state.sect = state.sect ?? new PlayerData();
        state.worldTime = state.worldTime ?? new WorldTimeSaveData();
        state.worldMapProgress = state.worldMapProgress ?? new WorldMapProgressState();
        state.worldMapProgress.revealedCellIndices =
            state.worldMapProgress.revealedCellIndices ?? new System.Collections.Generic.List<int>();
        state.worldMapProgress.exploredCellIndices =
            state.worldMapProgress.exploredCellIndices ?? new System.Collections.Generic.List<int>();
        state.worldMapProgress.mapSites =
            state.worldMapProgress.mapSites ?? new System.Collections.Generic.List<MapSiteData>();
        state.worldMapProgress.influenceSources =
            state.worldMapProgress.influenceSources ?? new System.Collections.Generic.List<InfluenceSourceData>();
        state.worldMapProgress.cellInfluences =
            state.worldMapProgress.cellInfluences ?? new System.Collections.Generic.List<CellInfluenceState>();
        state.worldMapProgress.resourceNodes =
            state.worldMapProgress.resourceNodes ?? new System.Collections.Generic.List<ResourceNodeRuntime>();
        state.worldMapProgress.spiritualVeins =
            state.worldMapProgress.spiritualVeins ?? new System.Collections.Generic.List<SpiritualVeinRuntime>();
        state.worldMapProgress.functionalZones =
            state.worldMapProgress.functionalZones ?? new System.Collections.Generic.List<SectFunctionalZoneState>();
        state.sect.availableFacilities = state.sect.availableFacilities ??
            new System.Collections.Generic.List<FacilityType>();
        state.sect.departments = state.sect.departments ??
            new System.Collections.Generic.List<SectDepartmentState>();
        if (state.sect.nextDepartmentSequence < 1) state.sect.nextDepartmentSequence = 1;
        if (sourceVersion < 4)
        {
            state.sect.founding = new FoundingState
            {
                initialized = true,
                sectCreated = true,
                completed = true,
                stage = FoundingStage.Completed,
                candidates = new System.Collections.Generic.List<FounderCandidateData>(),
                selectedFounderIds = new System.Collections.Generic.List<string>(),
                village = new VillageState(),
                externalThreat = new ActiveThreatState()
            };
        }
        else
        {
            state.sect.founding = state.sect.founding ?? new FoundingState();
            state.sect.founding.candidates = state.sect.founding.candidates ?? new System.Collections.Generic.List<FounderCandidateData>();
            state.sect.founding.selectedFounderIds = state.sect.founding.selectedFounderIds ?? new System.Collections.Generic.List<string>();
            state.sect.founding.village = state.sect.founding.village ?? new VillageState();
            state.sect.founding.externalThreat = NormalizeThreatState(state.sect.founding.externalThreat);
            state.sect.founding.inheritancePreparationProgress = Mathf.Clamp(state.sect.founding.inheritancePreparationProgress, 0, FoundingRules.MaxUnderstanding);
            state.sect.founding.village.relation = Mathf.Clamp(state.sect.founding.village.relation, 0, 100);
            state.sect.founding.village.reservedLabor = Mathf.Clamp(state.sect.founding.village.reservedLabor, 0,
                Mathf.Max(0, state.sect.founding.village.totalLabor));
            foreach (FounderCandidateData candidate in state.sect.founding.candidates.Where(item => item != null))
                if (candidate.combatComprehension <= 0)
                    candidate.combatComprehension = Mathf.Max(0, candidate.comprehension);
        }
        state.sect.founding.externalThreat = NormalizeThreatState(state.sect.founding.externalThreat);
        state.activeMissions = (state.activeMissions ?? new System.Collections.Generic.List<MissionSaveData>())
            .Where(item => item != null && !string.IsNullOrWhiteSpace(item.missionId))
            .ToList();
        state.pendingEvents = (state.pendingEvents ?? new System.Collections.Generic.List<PendingEvent>())
            .Where(item => item != null && !string.IsNullOrWhiteSpace(item.eventId))
            .ToList();
        foreach (PendingEvent item in state.pendingEvents)
            item.participantIds = CleanParticipantIds(item.participantIds);
        state.eventHistory = (state.eventHistory ?? new System.Collections.Generic.List<EventHistoryRecord>())
            .Where(item => item != null && !string.IsNullOrWhiteSpace(item.eventId))
            .ToList();
        foreach (EventHistoryRecord item in state.eventHistory)
            item.participantIds = CleanParticipantIds(item.participantIds);
        state.dailyMissionCandidateIds = state.dailyMissionCandidateIds ?? new System.Collections.Generic.List<string>();
        state.eventInbox = (state.eventInbox ?? new System.Collections.Generic.List<EventInboxEntry>())
            .Where(item => item != null && !string.IsNullOrWhiteSpace(item.entryId) && !string.IsNullOrWhiteSpace(item.eventId))
            .ToList();
        foreach (EventInboxEntry item in state.eventInbox)
            item.participantIds = CleanParticipantIds(item.participantIds);
        state.characters = state.characters ?? new System.Collections.Generic.List<CharacterState>();
        foreach (CharacterState character in state.characters.Where(item => item != null))
        {
            character.traitIds = character.traitIds ?? new System.Collections.Generic.List<string>();
            character.relationships = character.relationships ?? new System.Collections.Generic.List<RelationshipRecord>();
            character.lifeRecords = character.lifeRecords ?? new System.Collections.Generic.List<LifeRecord>();
            character.spiritRoot = character.spiritRoot ?? new SpiritRootData();
            SpiritRootRules.Normalize(character.spiritRoot);
            character.realmLayer = Mathf.Clamp(character.realmLayer, 1, 3);
            character.currentAura = Mathf.Max(0f, character.currentAura);
            character.auraControl = Mathf.Clamp(character.auraControl, 0f, 100f);
            character.fatigue = Mathf.Clamp(character.fatigue, 0f, 100f);
            character.combatExperience = Mathf.Max(0, character.combatExperience);
            character.activeAuxiliaryTechniqueIds = character.activeAuxiliaryTechniqueIds ?? new System.Collections.Generic.List<string>();
            character.techniqueProgresses = character.techniqueProgresses ?? new System.Collections.Generic.List<PersonalTechniqueProgress>();
            foreach (PersonalTechniqueProgress progress in character.techniqueProgresses.Where(item => item != null))
                progress.understanding = Mathf.Clamp(progress.understanding, 0f, 100f);
            if (character.hasGeneratedProfile && character.baseCombatComprehension <= 0)
                character.baseCombatComprehension = Mathf.Max(0, character.baseComprehension);
        }
        if (state.sect != null)
        {
            state.sect.monthlyPlanTemplates = state.sect.monthlyPlanTemplates ?? new System.Collections.Generic.List<MonthlyPlanTemplate>();
            foreach (MonthlyPlanTemplate plan in state.sect.monthlyPlanTemplates.Where(item => item != null)) MonthlyPlanRules.Normalize(plan);
            NormalizeTechniqueLibrary(state.sect);
        }
        state.version = SaveDataVersion.Current;
    }

    private static void NormalizeCurrentVersionCollections(GameState state)
    {
        if (state == null) return;
        state.characters = state.characters ?? new System.Collections.Generic.List<CharacterState>();
        foreach (CharacterState character in state.characters.Where(item => item != null))
        {
            character.lifeRecords = (character.lifeRecords ?? new System.Collections.Generic.List<LifeRecord>())
                .Where(item => item != null).ToList();
            foreach (LifeRecord record in character.lifeRecords)
            {
                record.values = record.values ?? new System.Collections.Generic.List<ExperienceValue>();
                if (record.type == ExperienceType.Other && !string.IsNullOrWhiteSpace(record.category))
                    record.type = ExperienceRecordRules.TypeForCategory(record.category);
                if (record.type == ExperienceType.InternalDecision) record.importance = ExperienceImportance.Internal;
                if (record.importance == ExperienceImportance.Major)
                    record.retention = ExperienceRetention.Chronicle;
                if (record.importance == ExperienceImportance.Internal)
                    record.retention = ExperienceRetention.Recent;
                if (string.IsNullOrWhiteSpace(record.category))
                    record.category = ExperienceRecordRules.CategoryForType(record.type);
                if (string.IsNullOrWhiteSpace(record.id))
                    record.id = ExperienceRecordRules.BuildId(character.characterId, record.day, record.type,
                        record.sourceId, record.descriptionKey, record.text, record.values);
            }
        }
        state.worldTime = state.worldTime ?? new WorldTimeSaveData();
        if (state.sect != null)
        {
            state.sect.monthlyPlanTemplates = state.sect.monthlyPlanTemplates ?? new System.Collections.Generic.List<MonthlyPlanTemplate>();
            foreach (MonthlyPlanTemplate plan in state.sect.monthlyPlanTemplates.Where(item => item != null))
                MonthlyPlanRules.Normalize(plan);
            NormalizeTechniqueLibrary(state.sect);
            GrowthFeedbackRules.Normalize(state.sect);
        }
        if (state.worldMap != null)
        {
            state.worldMap.regions = state.worldMap.regions ?? new System.Collections.Generic.List<MapRegionData>();
            state.worldMap.locations = state.worldMap.locations ??
                new System.Collections.Generic.Dictionary<string, WorldLocation>();
            foreach (WorldLocation location in state.worldMap.locations.Values)
            {
                location.availableActions = location.availableActions ??
                    new System.Collections.Generic.List<LocationAction>();
                location.availableMissionIds = location.availableMissionIds ??
                    new System.Collections.Generic.List<string>();
            }
            foreach (MapRegionData region in state.worldMap.regions.Where(item => item != null))
                region.cellIndices = region.cellIndices ?? new System.Collections.Generic.List<int>();
        }
        if (state.worldMapProgress != null)
        {
            state.worldMapProgress.revealedCellIndices = state.worldMapProgress.revealedCellIndices ??
                new System.Collections.Generic.List<int>();
            state.worldMapProgress.exploredCellIndices = state.worldMapProgress.exploredCellIndices ??
                new System.Collections.Generic.List<int>();
            state.worldMapProgress.mapSites = state.worldMapProgress.mapSites ??
                new System.Collections.Generic.List<MapSiteData>();
            state.worldMapProgress.influenceSources = state.worldMapProgress.influenceSources ??
                new System.Collections.Generic.List<InfluenceSourceData>();
            state.worldMapProgress.cellInfluences = state.worldMapProgress.cellInfluences ??
                new System.Collections.Generic.List<CellInfluenceState>();
            state.worldMapProgress.resourceNodes = state.worldMapProgress.resourceNodes ??
                new System.Collections.Generic.List<ResourceNodeRuntime>();
            state.worldMapProgress.spiritualVeins = state.worldMapProgress.spiritualVeins ??
                new System.Collections.Generic.List<SpiritualVeinRuntime>();
            foreach (MapSiteData site in state.worldMapProgress.mapSites.Where(item => item != null))
            {
                site.tags = site.tags ?? new System.Collections.Generic.List<string>();
                site.availableActionIds = site.availableActionIds ?? new System.Collections.Generic.List<string>();
            }
        }
        state.activeMissions = state.activeMissions ?? new System.Collections.Generic.List<MissionSaveData>();
        if (state.unreadDaySettlement != null)
        {
            state.unreadDaySettlement.itemChanges = state.unreadDaySettlement.itemChanges ??
                new System.Collections.Generic.List<ItemDayChange>();
            state.unreadDaySettlement.resourceProduction = state.unreadDaySettlement.resourceProduction ??
                new System.Collections.Generic.List<ResourceProductionRecord>();
            state.unreadDaySettlement.discipleResults = state.unreadDaySettlement.discipleResults ??
                new System.Collections.Generic.List<DiscipleDayResult>();
        }
    }

    public static void ValidateWorldMapState(GameState state)
    {
        if (state?.worldMap == null)
            throw new InvalidDataException("存档缺少世界地图快照");
        ValidateWorldTimeState(state);
        if (state.activeMissions != null && state.activeMissions.Any(mission => mission == null ||
                mission.cultivationCombatPowerContribution < 0 || mission.cultivationCombatPowerContribution > 60 ||
                (!mission.hasCapabilitySnapshot && mission.cultivationCombatPowerContribution != 0)))
            throw new InvalidDataException("任务修炼战力快照无效");
        ValidateWaitingMissionNodes(state);
        ValidateTechniqueState(state);
        ValidateGrowthFeedbackState(state);
        if (state.characters == null || state.characters.Any(character => character == null ||
            character.mentalState < DiscipleMentalStateRules.MinMentalState ||
            character.mentalState > DiscipleMentalStateRules.MaxMentalState ||
            character.realmLayer < 1 || character.realmLayer > 3 ||
            character.currentAura < 0f || character.auraControl < 0f || character.auraControl > 100f ||
            character.fatigue < 0f || character.fatigue > 100f || character.spiritRoot == null ||
            !Enum.IsDefined(typeof(SpiritRootQuality), character.spiritRoot.quality) ||
            Mathf.Abs(character.spiritRoot.gold + character.spiritRoot.wood + character.spiritRoot.water +
                character.spiritRoot.fire + character.spiritRoot.earth - 1f) > 0.001f ||
            character.naqiProgress < 0f || character.naqiProgress > 100f))
            throw new InvalidDataException("弟子练气、灵根或心境数据无效");
        if (state.sect == null || state.sect.availableFacilities == null ||
            state.sect.availableFacilities.Any(facility => !Enum.IsDefined(typeof(FacilityType), facility)) ||
            state.sect.availableFacilities.Distinct().Count() != state.sect.availableFacilities.Count ||
            state.sect.monthlyPlanTemplates == null ||
            state.sect.monthlyPlanTemplates.Any(plan => plan == null || string.IsNullOrWhiteSpace(plan.id) ||
                string.IsNullOrWhiteSpace(plan.name) || plan.days == null ||
                plan.days.Count != MonthlyPlanRules.DaysPerMonth || plan.discipleIds == null ||
                plan.discipleIds.Any(string.IsNullOrWhiteSpace) ||
                plan.discipleIds.Distinct().Count() != plan.discipleIds.Count ||
                plan.days.Any(activity => !Enum.IsDefined(typeof(MonthlyActivityType), activity))) ||
            state.sect.monthlyPlanTemplates.GroupBy(plan => plan.id).Any(group => group.Count() > 1) ||
            state.sect.monthlyPlanTemplates.SelectMany(plan => plan.discipleIds)
                .GroupBy(id => id).Any(group => group.Count() > 1) ||
            state.sect.monthlyPlanTemplates.Any(plan => plan.discipleIds.Any(id =>
                state.characters.All(character => character.characterId != id))))
            throw new InvalidDataException("循环月计划模板数据无效");
        if (state.activeMissions == null || state.activeMissions.Any(mission => mission == null ||
            mission.state == MissionState.Cancelled || mission.remainingDays < 0 || mission.elapsedDays < 0))
            throw new InvalidDataException("活动任务状态无效");
        if (state.eventInbox == null || state.pendingEvents == null ||
            state.eventInbox.GroupBy(item => RepeatableEventKey(item?.eventId, item?.participantIds)).Any(group =>
                !string.IsNullOrEmpty(group.Key) && group.Count() > 1) ||
            state.pendingEvents.GroupBy(item => RepeatableEventKey(item?.eventId, item?.participantIds)).Any(group =>
                !string.IsNullOrEmpty(group.Key) && group.Count() > 1))
            throw new InvalidDataException("可重复事件键无效");

        WorldMap map = state.worldMap;
        long expectedCellCount = (long)map.width * map.height;
        if (map.width < 8 || map.height < 8 || expectedCellCount > int.MaxValue ||
            map.cells == null || map.cells.Length != expectedCellCount)
            throw new InvalidDataException("世界地图尺寸或格子数量无效");
        if (map.generationVersion < WorldMapGenerationVersion.Current)
            throw new SaveVersionMismatchException("世界地图生成版本低于当前游戏版本");
        if (map.generationVersion != WorldMapGenerationVersion.Current ||
            map.generationSettings == null)
            throw new InvalidDataException("世界地图生成版本与当前游戏不兼容");
        if (MapGenerationSettingsValidator.Validate(map.generationSettings).Count > 0 ||
            (map.generationSettings.sectOpening && map.generationSettings.singleMountain) ||
            map.generationSettings.width != map.width ||
            map.generationSettings.height != map.height ||
            map.generationSettings.seed != map.userSeed ||
            map.generationSettings.generationVersion != map.generationVersion)
            throw new InvalidDataException("世界地图生成参数快照不一致");

        for (int index = 0; index < map.cells.Length; index++)
        {
            WorldCell cell = map.cells[index];
            if (cell == null || cell.index != index ||
                cell.coord.col != index % map.width || cell.coord.row != index / map.width)
                throw new InvalidDataException($"世界地图格子 {index} 无效");
        }

        ValidateWorldLocations(map, state.worldMapProgress);
        ValidateStaticMapInputs(map);
        ValidateMapRegions(map);

        if (map.rivers == null || map.spiritVeins == null || map.pointsOfInterest == null)
            throw new InvalidDataException("世界地图覆盖层数据缺失");
        if (map.rivers.Any(segment => segment == null ||
            segment.fromCellIndex < 0 || segment.fromCellIndex >= map.cells.Length ||
            segment.toCellIndex < 0 || segment.toCellIndex >= map.cells.Length ||
            map.GetDirection(segment.fromCellIndex, segment.toCellIndex) < 0))
            throw new InvalidDataException("世界地图河流索引无效");
        if (map.spiritVeins.Any(vein => vein == null || vein.pathCellIndices == null ||
            vein.pathCellIndices.Any(index => index < 0 || index >= map.cells.Length)))
            throw new InvalidDataException("世界地图灵脉索引无效");

        string[] requiredPointIds = { "qingyun_outskirts", "mistwood", "chixia_ridge" };
        if (map.pointsOfInterest.Any(point => point == null || string.IsNullOrWhiteSpace(point.id) ||
            point.cellIndex < 0 || point.cellIndex >= map.cells.Length) ||
            map.pointsOfInterest.GroupBy(point => point.id).Any(group => group.Count() != 1) ||
            requiredPointIds.Any(id => map.pointsOfInterest.All(point => point.id != id)))
            throw new InvalidDataException("世界地图探索地点映射无效");

        WorldMapProgressState progress = state.worldMapProgress;
        if (progress?.revealedCellIndices == null || progress.exploredCellIndices == null || progress.mapSites == null ||
            progress.influenceSources == null || progress.cellInfluences == null ||
            progress.resourceNodes == null || progress.spiritualVeins == null || progress.functionalZones == null)
            throw new InvalidDataException("世界地图进度数据缺失");
        if (progress.revealedCellIndices.Any(index => index < 0 || index >= map.cells.Length) ||
            progress.revealedCellIndices.Distinct().Count() != progress.revealedCellIndices.Count)
            throw new InvalidDataException("世界地图认知索引无效");
        if (progress.exploredCellIndices.Any(index => index < 0 || index >= map.cells.Length) ||
            progress.exploredCellIndices.Distinct().Count() != progress.exploredCellIndices.Count ||
            progress.exploredCellIndices.Any(index => !progress.revealedCellIndices.Contains(index)))
            throw new InvalidDataException("世界地图探索索引无效");
        if (progress.mapSites.Any(site => site == null || string.IsNullOrWhiteSpace(site.siteId) ||
            site.cellIndex < 0 || site.cellIndex >= map.cells.Length ||
            !Enum.IsDefined(typeof(MapSiteType), site.siteType) ||
            !Enum.IsDefined(typeof(MapContentRevealState), site.revealState) ||
            !Enum.IsDefined(typeof(MapSiteState), site.siteState) ||
            site.tags == null || site.availableActionIds == null ||
            site.tags.Any(string.IsNullOrWhiteSpace) || site.availableActionIds.Any(string.IsNullOrWhiteSpace) ||
            site.tags.Distinct(StringComparer.Ordinal).Count() != site.tags.Count ||
            site.availableActionIds.Distinct(StringComparer.Ordinal).Count() != site.availableActionIds.Count ||
            site.isRevealed != (site.siteType == MapSiteType.SectBase || site.revealState == MapContentRevealState.Discovered)) ||
            progress.mapSites.GroupBy(site => site.siteId).Any(group => group.Count() != 1) ||
            progress.mapSites.GroupBy(site => site.cellIndex).Any(group => group.Count() != 1))
            throw new InvalidDataException("世界地图地点数据无效");
        ValidateResourceEcology(map, progress, state.currentDay);
        MapSiteType[] candidateTypes = { MapSiteType.Village, MapSiteType.SpiritSpring, MapSiteType.SpiritMine,
            MapSiteType.CaveResidence, MapSiteType.BeastLair, MapSiteType.Ruin, MapSiteType.ResourceNode };
        bool mountain = map.generationSettings.singleMountain;
        if (candidateTypes.Any(type => mountain && type == MapSiteType.BeastLair
                ? progress.mapSites.All(site => site.siteType != type)
                : progress.mapSites.Count(site => site.siteType == type) != 1) ||
            progress.mapSites.Where(site => site.siteType != MapSiteType.SectBase)
                .Any(site => IsInvalidContentSite(map, state.currentDay, site)))
            throw new InvalidDataException("世界地图候选内容无效");
        ValidateMapSiteLocationBindings(map, progress);
        ValidateMapMissionContexts(state, map, progress);
        ValidateInfluenceCache(map, progress);
        ValidateSectOrganization(state, map, progress);
        ValidateNingluArrangements(state, progress);
        if (map.generationSettings.IsSectOpening) ValidateOpeningLabor(state, progress);

        FoundingState founding = state.sect?.founding;
        if (founding == null || !founding.initialized)
            throw new InvalidDataException("存档缺少有效的立宗状态");
        if (!Enum.IsDefined(typeof(FoundingStage), founding.stage))
            throw new InvalidDataException("立宗阶段无效");
        if (founding.candidates == null || founding.candidates.Count < 3 ||
            founding.candidates.Any(candidate => candidate == null ||
                string.IsNullOrWhiteSpace(candidate.candidateId)) ||
            founding.candidates.GroupBy(candidate => candidate.candidateId)
                .Any(group => group.Count() != 1) ||
            founding.selectedFounderIds == null)
            throw new InvalidDataException("开局候选弟子数据无效");

        bool foundersSelected = founding.stage == FoundingStage.TechniqueSelection ||
                                founding.stage == FoundingStage.SectConfirmation ||
                                founding.stage == FoundingStage.WorldSelection ||
                                founding.stage == FoundingStage.Cave ||
                                founding.stage == FoundingStage.Completed;
        if (!foundersSelected)
        {
            if (founding.selectedFounderIds.Count != 0 ||
                !string.IsNullOrEmpty(founding.selectedTechniqueId) ||
                (state.characters?.Count ?? 0) != 0)
                throw new InvalidDataException("弟子选择前存在残留的立宗载荷");
        }
        else
        {
            if (founding.selectedFounderIds.Count != 3 ||
                founding.selectedFounderIds.Any(string.IsNullOrWhiteSpace) ||
                founding.selectedFounderIds.Distinct().Count() != 3 ||
                founding.selectedFounderIds.Any(id =>
                    founding.candidates.All(candidate => candidate.candidateId != id)) ||
                state.characters == null ||
                founding.selectedFounderIds.Any(id =>
                    state.characters.Count(character => character?.characterId == id) != 1))
                throw new InvalidDataException("已选弟子与角色快照不一致");
        }

        bool techniqueSelected = founding.stage == FoundingStage.SectConfirmation ||
                                 founding.stage == FoundingStage.WorldSelection ||
                                 founding.stage == FoundingStage.Cave ||
                                 founding.stage == FoundingStage.Completed;
        if (techniqueSelected)
        {
            if (FoundingRules.GetTechnique(founding.selectedTechniqueId) == null)
                throw new InvalidDataException("存档缺少有效的初始功法");
        }
        else if (!string.IsNullOrEmpty(founding.selectedTechniqueId))
            throw new InvalidDataException("功法选择前存在残留的初始功法");

        int selected = founding.selectedWorldCellIndex;
        if (selected < -1 || selected >= map.cells.Length)
            throw new InvalidDataException("洞府选址索引无效");
        bool siteChosen = founding.stage == FoundingStage.Cave ||
                          founding.stage == FoundingStage.Completed;
        if (!siteChosen && selected != -1)
            throw new InvalidDataException("选址完成前不应已有洞府落点");
        if (siteChosen && (selected < 0 || !map.cells[selected].isBuildable))
            throw new InvalidDataException("存档缺少有效的洞府选址");

        bool identityConfirmed = founding.stage == FoundingStage.WorldSelection ||
                                 founding.stage == FoundingStage.Cave ||
                                 founding.stage == FoundingStage.Completed;
        if (identityConfirmed)
        {
            if (string.IsNullOrWhiteSpace(founding.pendingSectName) ||
                founding.pendingSectName.Length < 2 ||
                founding.pendingSectName.Length > 12 ||
                founding.pendingSectName.Any(char.IsControl))
                throw new InvalidDataException("存档缺少有效的待确认宗门名称");
        }
        else if (!string.IsNullOrEmpty(founding.pendingSectName))
        {
            throw new InvalidDataException("确认宗门名称前存在残留的宗门名称");
        }

        System.Collections.Generic.List<MapSiteData> sectBases = progress.mapSites
            .Where(site => site.siteType == MapSiteType.SectBase).ToList();
        bool hasEstablishedBase = founding.stage == FoundingStage.Cave ||
                                  founding.stage == FoundingStage.Completed;
        if (mountain)
        {
            MountainOrders.Validate(state);
            VillageEconomyRules.Validate(state);
            MountainThreatRules.Validate(state);
            if (hasEstablishedBase)
            {
                if (map.GetLocation(WorldLocationRules.StarterVillageId) != null ||
                    map.GetLocationAt(map.cells[selected])?.id != WorldLocationRules.PlayerSectId)
                    throw new InvalidDataException("村寨中心地点绑定无效");
            }
        }
        if (founding.completed != (founding.stage == FoundingStage.Completed))
            throw new InvalidDataException("立宗完成标记与阶段不一致");
        // 完成是历史成果。后续设施或合作下降不能使旧成果失效。
        if (founding.completed && (!founding.sectCreated || founding.firstLaborDeliveryDay < 0 ||
                                  founding.firstGrowthAppliedDay < 0))
            throw new InvalidDataException("首阶段完成缺少宗门成立、物资交付或成长应用证据");
        if (founding.firstLaborDeliveryDay < -1 || founding.firstLaborDeliveryDay > state.currentDay + 1 ||
            founding.firstGrowthAppliedDay < -1 || founding.firstGrowthAppliedDay > state.currentDay + 1 ||
            (founding.firstGrowthAppliedDay >= 0) != !string.IsNullOrWhiteSpace(founding.firstGrowthAppliedCharacterId) ||
            (founding.firstGrowthAppliedDay >= 0 &&
             !founding.selectedFounderIds.Contains(founding.firstGrowthAppliedCharacterId)))
            throw new InvalidDataException("首阶段里程碑日期或创始弟子引用无效");
        ActiveThreatState threat = founding.externalThreat;
        if (threat == null || threat.responseDay < -1 || !Enum.IsDefined(typeof(ExternalThreatStatus), threat.status) ||
            !Enum.IsDefined(typeof(CombatPlanType), threat.selectedPlan) || threat.selectedCharacterIds == null ||
            threat.selectedCharacterIds.Any(string.IsNullOrWhiteSpace) ||
            threat.selectedCharacterIds.Distinct(StringComparer.Ordinal).Count() != threat.selectedCharacterIds.Count ||
            (threat.responseDay >= 0 && (threat.responseDay != state.currentDay + 1 ||
                threat.status != ExternalThreatStatus.Active ||
                ExternalThreatRules.GetDefinition(threat.threatId) == null ||
                (threat.selectedPlan == CombatPlanType.RetreatToCave
                    ? threat.selectedCharacterIds.Count != 0
                    : threat.selectedCharacterIds.Count < 1 || threat.selectedCharacterIds.Count > 3))))
            throw new InvalidDataException("待执行护村命令的日期、方案或人员列表无效");
        if (!hasEstablishedBase)
        {
            if (sectBases.Count != 0 ||
                progress.influenceSources.Count != 0 ||
                progress.cellInfluences.Count != 0 ||
                !string.IsNullOrEmpty(state.sect.sectId) ||
                !string.IsNullOrEmpty(state.sect.sectName) ||
                state.sect.influenceRadius != 0 ||
                state.sect.foundedDay != 0)
                throw new InvalidDataException("立宗确认前不应存在宗门驻地");
            return;
        }

        MapSiteData sectBase = sectBases.Count == 1 ? sectBases[0] : null;
        InfluenceSourceData sectBaseSource = progress.influenceSources.Count == 1
            ? progress.influenceSources[0]
            : null;
        if (sectBase == null ||
            sectBase.siteId != WorldMapProgressRules.PlayerSectBaseId ||
            sectBase.cellIndex != selected ||
            !sectBase.isRevealed || !sectBase.canInteract ||
            sectBase.revealState != MapContentRevealState.Discovered ||
            sectBase.siteState != MapSiteState.Developed ||
            sectBase.ownerSectId != WorldMapProgressRules.PlayerSectOwnerId ||
            state.sect.sectId != WorldMapProgressRules.PlayerSectOwnerId ||
            string.IsNullOrWhiteSpace(state.sect.sectName) ||
            state.sect.sectName.Length < 2 || state.sect.sectName.Length > 12 ||
            state.sect.sectName.Any(char.IsControl) ||
            state.sect.sectName != founding.pendingSectName ||
            state.sect.sectName != sectBase.siteName ||
            state.sect.influenceRadius != 2 ||
            state.sect.foundedDay < 0 ||
            sectBaseSource == null ||
            sectBaseSource.sourceId != sectBase.siteId ||
            sectBaseSource.sourceType != InfluenceSourceType.SectBase ||
            sectBaseSource.cellIndex != sectBase.cellIndex ||
            sectBaseSource.controllerSectId != state.sect.sectId ||
            sectBaseSource.baseStrength != WorldMapInfluenceRules.SectBaseStrength ||
            sectBaseSource.radius != WorldMapInfluenceRules.SectBaseRadius ||
            !sectBaseSource.isActive)
            throw new InvalidDataException("宗门驻地与宗门数据不一致");
    }

    private static void ValidateWorldLocations(WorldMap map, WorldMapProgressState progress = null)
    {
        if (map.locations == null)
            throw new InvalidDataException("世界地点表缺失");
        foreach (System.Collections.Generic.KeyValuePair<string, WorldLocation> pair in map.locations)
        {
            WorldLocation location = pair.Value;
            if (location == null || string.IsNullOrWhiteSpace(location.id) ||
                !string.Equals(pair.Key, location.id, StringComparison.Ordinal) ||
                !Enum.IsDefined(typeof(LocationType), location.type) ||
                !Enum.IsDefined(typeof(LocationState), location.state) ||
                string.IsNullOrWhiteSpace(location.name) ||
                location.availableActions == null ||
                location.availableActions.Any(action => action == null ||
                    string.IsNullOrWhiteSpace(action.id) ||
                    string.IsNullOrWhiteSpace(action.displayName)) ||
                location.availableMissionIds == null ||
                location.availableMissionIds.Any(string.IsNullOrWhiteSpace) ||
                location.availableMissionIds.Distinct(StringComparer.Ordinal).Count() !=
                    location.availableMissionIds.Count ||
                location.position.x < 0 || location.position.x >= map.width ||
                location.position.y < 0 || location.position.y >= map.height ||
                (!string.IsNullOrEmpty(location.sourceMapSiteId) &&
                 (progress?.mapSites == null ||
                   progress.mapSites.All(site => site == null || site.siteId != location.sourceMapSiteId))))
                throw new InvalidDataException("世界地点实体无效");
            int locationCellIndex = map.GetIndex(new HexCoord(location.position.x, location.position.y));
            if (locationCellIndex < 0 || locationCellIndex >= map.cells.Length ||
                map.cells[locationCellIndex].locationId != location.id)
                throw new InvalidDataException("世界地点缺少对应格子绑定");
        }

        foreach (WorldCell cell in map.cells)
        {
            if (string.IsNullOrEmpty(cell.locationId)) continue;
            WorldLocation location = map.GetLocation(cell.locationId);
            if (location == null || map.GetIndex(new HexCoord(location.position.x, location.position.y)) != cell.index)
                throw new InvalidDataException("格子地点引用与地点位置不一致");
        }
    }

    private static void ValidateMapSiteLocationBindings(WorldMap map, WorldMapProgressState progress)
    {
        foreach (WorldLocation location in map.locations.Values.Where(item => item != null &&
                     !string.IsNullOrEmpty(item.sourceMapSiteId)))
        {
            MapSiteData source = progress.mapSites.SingleOrDefault(site => site != null &&
                site.siteId == location.sourceMapSiteId);
            if (source == null || source.siteType == MapSiteType.SectBase ||
                source.revealState != MapContentRevealState.Discovered ||
                location.id != "world_location_" + source.siteId)
                throw new InvalidDataException("世界地点门面泄露了未发现内容");
        }

        foreach (MapSiteData site in progress.mapSites.Where(item => item != null &&
                     item.siteType != MapSiteType.SectBase))
        {
            string expectedId = "world_location_" + site.siteId;
            WorldLocation location = map.GetLocation(expectedId);
            WorldCell cell = map.cells[site.cellIndex];
            if (site.revealState != MapContentRevealState.Discovered)
            {
                if (location != null || !string.IsNullOrEmpty(cell.locationId) ||
                    progress.exploredCellIndices.Contains(site.cellIndex))
                    throw new InvalidDataException("未发现地图内容存在门面、格子绑定或探索完成标记");
                continue;
            }

            if (location == null || location.sourceMapSiteId != site.siteId ||
                map.GetIndex(new HexCoord(location.position.x, location.position.y)) != site.cellIndex ||
                cell.locationId != expectedId ||
                map.locations.Values.Count(item => item != null && item.sourceMapSiteId == site.siteId) != 1)
                throw new InvalidDataException("已发现地图内容与世界地点门面不一致");
        }
    }

    private static void ValidateStaticMapInputs(WorldMap map)
    {
        if (map.rivers == null || map.spiritVeins == null || map.pointsOfInterest == null)
            throw new InvalidDataException("世界地图静态图层数据缺失");
        foreach (WorldCell cell in map.cells)
        {
            if (!Enum.IsDefined(typeof(LandformType), cell.landform) ||
                !Enum.IsDefined(typeof(BiomeType), cell.biome) || cell.elementalAura == null ||
                !FiniteUnit(cell.height) || !FiniteUnit(cell.temperature) || !FiniteUnit(cell.moisture) ||
                !FiniteUnit(cell.baseAura) || !FiniteUnit(cell.totalAura) ||
                !FiniteNonNegative(cell.elementalAura.metal) || !FiniteNonNegative(cell.elementalAura.wood) ||
                !FiniteNonNegative(cell.elementalAura.water) || !FiniteNonNegative(cell.elementalAura.fire) ||
                !FiniteNonNegative(cell.elementalAura.earth) ||
                Math.Abs(cell.totalAura - cell.elementalAura.Total) > 0.0001f)
                throw new InvalidDataException($"世界地图格子 {cell.index} 的静态环境数据无效");
        }
        if (map.rivers.Any(segment => segment == null ||
                segment.fromCellIndex < 0 || segment.fromCellIndex >= map.cells.Length ||
                segment.toCellIndex < 0 || segment.toCellIndex >= map.cells.Length ||
                segment.edgeDirection < 0 || segment.edgeDirection >= 6 ||
                map.GetDirection(segment.fromCellIndex, segment.toCellIndex) != segment.edgeDirection ||
                !FiniteNonNegative(segment.flow)))
            throw new InvalidDataException("世界地图河流数据无效");
        if (map.spiritVeins.Any(vein => vein == null || string.IsNullOrWhiteSpace(vein.id) ||
                !Enum.IsDefined(typeof(SpiritVeinSize), vein.size) ||
                !Enum.IsDefined(typeof(SpiritElement), vein.primaryElement) ||
                vein.pathCellIndices == null || vein.pathCellIndices.Count == 0 ||
                vein.pathCellIndices.Any(index => index < 0 || index >= map.cells.Length) ||
                vein.pathCellIndices.Zip(vein.pathCellIndices.Skip(1), (left, right) => map.GetDirection(left, right))
                    .Any(direction => direction < 0) || !FiniteNonNegative(vein.strength) || vein.influenceRadius < 0) ||
            map.spiritVeins.GroupBy(vein => vein.id, StringComparer.Ordinal).Any(group => group.Count() != 1))
            throw new InvalidDataException("世界地图灵脉数据无效");
    }

    private static bool FiniteUnit(float value) => !float.IsNaN(value) && !float.IsInfinity(value) && value >= 0f && value <= 1f;
    private static bool FiniteNonNegative(float value) => !float.IsNaN(value) && !float.IsInfinity(value) && value >= 0f;

    private static void ValidateMapRegions(WorldMap map)
    {
        if (map.regions == null || map.regions.Count == 0)
            throw new InvalidDataException("世界地图区域数据缺失");
        if (map.regions.Any(region => region == null || string.IsNullOrWhiteSpace(region.regionId) ||
                string.IsNullOrWhiteSpace(region.regionName) || region.regionName.Any(char.IsDigit) || region.regionName.Any(char.IsControl) ||
                region.cellIndices == null || region.cellIndices.Count == 0 ||
                !Enum.IsDefined(typeof(MapRegionType), region.regionType) ||
                !Enum.IsDefined(typeof(LandformType), region.dominantLandform) ||
                !Enum.IsDefined(typeof(BiomeType), region.dominantBiome) ||
                !Enum.IsDefined(typeof(SpiritElement), region.hiddenElementBias) ||
                !Enum.IsDefined(typeof(MapRegionTrend), region.auraTrend) ||
                !Enum.IsDefined(typeof(MapRegionTrend), region.dangerTrend) ||
                float.IsNaN(region.averageAura) || float.IsInfinity(region.averageAura) || region.averageAura < 0f || region.averageAura > 1f ||
                float.IsNaN(region.averageDanger) || float.IsInfinity(region.averageDanger) || region.averageDanger < 0f ||
                region.averageDanger > (float)WorldDangerLevel.High || region.displayPriority < 0 || region.displayPriority > 100 ||
                region.centerCellIndex < 0 || region.centerCellIndex >= map.cells.Length ||
                !region.cellIndices.Contains(region.centerCellIndex) ||
                region.cellIndices.Any(index => index < 0 || index >= map.cells.Length) ||
                region.cellIndices.Distinct().Count() != region.cellIndices.Count ||
                !region.cellIndices.SequenceEqual(region.cellIndices.OrderBy(index => index)) ||
                !IsConnectedRegion(map, region.cellIndices)) ||
            map.regions.GroupBy(region => region.regionId, StringComparer.Ordinal).Any(group => group.Count() != 1) ||
            map.regions.GroupBy(region => region.regionName, StringComparer.Ordinal).Any(group => group.Count() != 1))
            throw new InvalidDataException("世界地图区域数据无效");

        int[] assigned = new int[map.cells.Length];
        foreach (MapRegionData region in map.regions)
            foreach (int index in region.cellIndices)
            {
                assigned[index]++;
                WorldCell cell = map.cells[index];
                if (cell.regionId != region.regionId || !Enum.IsDefined(typeof(MapInternalPositionTag), cell.internalPositionTag))
                    throw new InvalidDataException("世界地图格子区域引用无效");
            }
        if (assigned.Any(count => count != 1))
            throw new InvalidDataException("世界地图区域未唯一覆盖全部格子");

        MapRegionBuildResult expected = WorldMapRegionRules.Build(map);
        if (expected.regions.Count != map.regions.Count || expected.regionIds.Length != map.cells.Length)
            throw new InvalidDataException("世界地图区域与确定性生成结果不一致");
        for (int index = 0; index < map.cells.Length; index++)
            if (expected.regionIds[index] != map.cells[index].regionId ||
                expected.internalPositionTags[index] != map.cells[index].internalPositionTag)
                throw new InvalidDataException("世界地图区域格子快照遭到篡改");
        for (int index = 0; index < expected.regions.Count; index++)
            if (!RegionsEqual(expected.regions[index], map.regions[index]))
                throw new InvalidDataException("世界地图区域快照遭到篡改");
    }

    private static bool IsConnectedRegion(WorldMap map, System.Collections.Generic.List<int> indices)
    {
        var allowed = new System.Collections.Generic.HashSet<int>(indices);
        var visited = new System.Collections.Generic.HashSet<int>();
        var queue = new System.Collections.Generic.Queue<int>();
        queue.Enqueue(indices[0]); visited.Add(indices[0]);
        while (queue.Count > 0)
        {
            int current = queue.Dequeue();
            foreach (int neighbor in map.GetNeighborIndices(current))
                if (allowed.Contains(neighbor) && visited.Add(neighbor)) queue.Enqueue(neighbor);
        }
        return visited.Count == allowed.Count;
    }

    private static bool RegionsEqual(MapRegionData left, MapRegionData right)
    {
        return left.regionId == right.regionId && left.regionName == right.regionName &&
            left.regionType == right.regionType && left.centerCellIndex == right.centerCellIndex &&
            left.dominantLandform == right.dominantLandform && left.dominantBiome == right.dominantBiome &&
            left.hiddenElementBias == right.hiddenElementBias && left.auraTrend == right.auraTrend &&
            left.dangerTrend == right.dangerTrend && Math.Abs(left.averageAura - right.averageAura) < 0.00001f &&
            Math.Abs(left.averageDanger - right.averageDanger) < 0.00001f &&
            left.displayPriority == right.displayPriority &&
            left.cellIndices.SequenceEqual(right.cellIndices);
    }

    private static bool IsInvalidContentSite(WorldMap map, int currentDay, MapSiteData site)
    {
        if ((map.generationSettings.singleMountain && site.siteType == MapSiteType.BeastLair
            ? !MountainThreatRules.IsValidLairId(site)
            : site.siteId != WorldMapContentRules.CandidateId(site.siteType)) ||
            site.siteName != WorldMapContentRules.SiteTypeLabel(site.siteType) ||
            !site.tags.SequenceEqual(WorldMapContentRules.CandidateTags(site.siteType), StringComparer.Ordinal)) return true;
        if (site.revealState != MapContentRevealState.Discovered &&
            (site.siteState != MapSiteState.None || site.discoveredDay != -1 || site.lastUpdatedDay != -1 ||
             !string.IsNullOrEmpty(site.ownerSectId))) return true;
        if (site.revealState == MapContentRevealState.Discovered &&
            (site.discoveredDay < 0 || site.discoveredDay > currentDay ||
             site.lastUpdatedDay < site.discoveredDay || site.lastUpdatedDay > currentDay)) return true;
        bool validState = site.siteState == MapSiteState.None ||
            (site.siteType == MapSiteType.SpiritSpring &&
             (site.siteState == MapSiteState.Investigated || site.siteState == MapSiteState.Developed)) ||
            ((site.siteType == MapSiteType.Village || site.siteType == MapSiteType.SpiritMine ||
              site.siteType == MapSiteType.ResourceNode ||
              site.siteType == MapSiteType.CaveResidence) && site.siteState == MapSiteState.Developed) ||
            ((site.siteType == MapSiteType.BeastLair || site.siteType == MapSiteType.Ruin) &&
             site.siteState == MapSiteState.Investigated);
        if (!validState) return true;
        if ((site.siteState == MapSiteState.None || site.siteState == MapSiteState.Investigated) &&
            !string.IsNullOrEmpty(site.ownerSectId)) return true;
        if (site.siteState == MapSiteState.Developed &&
            site.ownerSectId != WorldMapProgressRules.PlayerSectOwnerId) return true;
        string expectedAction = site.revealState == MapContentRevealState.Discovered && site.siteState == MapSiteState.None
            ? WorldMapContentRules.ActionIdFor(WorldMapContentRules.ActionForSite(site)) :
            site.revealState == MapContentRevealState.Discovered && site.siteType == MapSiteType.SpiritSpring &&
              site.siteState == MapSiteState.Investigated ? WorldMapContentRules.DevelopActionId : null;
        string[] expected = string.IsNullOrEmpty(expectedAction) ? Array.Empty<string>() : new[] { expectedAction };
        if (!(site.availableActionIds ?? new System.Collections.Generic.List<string>()).SequenceEqual(expected, StringComparer.Ordinal) ||
            site.canInteract != (expected.Length > 0)) return true;
        return false;
    }

    private static void ValidateMapMissionContexts(GameState state, WorldMap map, WorldMapProgressState progress)
    {
        System.Collections.Generic.List<MissionSaveData> missions = state.activeMissions ??
            new System.Collections.Generic.List<MissionSaveData>();
        string[] mapMissionIds = { WorldMapContentRules.ExploreMissionId,
            WorldMapContentRules.InvestigateSpiritSpringMissionId,
            WorldMapContentRules.DevelopSpiritSpringMissionId,
            WorldMapContentRules.EstablishVillageRelationMissionId,
            WorldMapContentRules.DevelopSpiritMineMissionId,
            WorldMapContentRules.DevelopResourceNodeMissionId,
            WorldMapContentRules.BuildCaveResidenceOutpostMissionId,
            WorldMapContentRules.ClearBeastLairMissionId,
            WorldMapContentRules.InvestigateRuinMissionId };
        if (missions.Any(mission => mission == null ||
                (mapMissionIds.Contains(mission.missionId) != (mission.mapContext != null))))
            throw new InvalidDataException("地图任务与上下文缺失或错配");
        foreach (MissionSaveData mission in missions.Where(item => item.mapContext != null))
        {
            MapMissionContext context = mission.mapContext;
            if (!Enum.IsDefined(typeof(MapActionType), context.actionType) || context.actionType == MapActionType.None ||
                context.targetCellIndex < 0 || context.targetCellIndex >= map.cells.Length ||
                !Enum.IsDefined(typeof(MissionState), mission.state) ||
                (mission.state != MissionState.Active && mission.state != MissionState.AwaitingReward) ||
                string.IsNullOrWhiteSpace(mission.assignedCharacterId) ||
                state.characters == null || state.characters.Count(character => character != null &&
                    character.characterId == mission.assignedCharacterId && character.IsAlive) != 1 ||
                mission.reward == null || !mission.hasCapabilitySnapshot || mission.capabilityScore < 0 ||
                !Enum.IsDefined(typeof(MissionResultTier), mission.resultTier) ||
                mission.remainingDays < 0 || mission.elapsedDays < 0 || mission.currentNodeIndex != 0 ||
                (mission.state == MissionState.AwaitingReward && mission.resultTier == MissionResultTier.Insufficient))
                throw new InvalidDataException("地图任务上下文无效");
            if ((context.actionType == MapActionType.Explore && !string.IsNullOrEmpty(context.targetSiteId)) ||
                (context.actionType != MapActionType.Explore && string.IsNullOrWhiteSpace(context.targetSiteId)))
                throw new InvalidDataException("地图任务目标引用无效");
            string expectedMissionId = WorldMapContentRules.MissionIdFor(context.actionType);
            if (context.actionType != MapActionType.Explore)
            {
                MapSiteData targetSite = WorldMapContentRules.FindSite(progress, context.targetSiteId);
                if (targetSite == null || !WorldMapContentRules.ActionMatchesSite(context.actionType, targetSite.siteType))
                    throw new InvalidDataException("地图任务目标类型无效");
            }
            if (mission.missionId != expectedMissionId ||
                !WorldMapContentRules.CanStartAction(map, progress, context, out _))
                throw new InvalidDataException("地图任务目标与行动不一致");
            Reward expectedReward = WorldMapContentRules.CreateReward(map, context);
            if (mission.state == MissionState.AwaitingReward && mission.resultTier == MissionResultTier.Excellent)
            {
                ItemReward spiritStones = expectedReward.Items.FirstOrDefault(item =>
                    item != null && item.itemId == FacilityRules.SpiritStoneId);
                if (spiritStones != null)
                    spiritStones.count += Mathf.FloorToInt(spiritStones.count * 0.5f);
            }
            if (!RewardsEqual(expectedReward, mission.reward))
                throw new InvalidDataException("地图任务奖励快照无效");
        }
        if (missions.Where(item => item?.mapContext != null)
            .GroupBy(item => $"{item.mapContext.actionType}:{item.mapContext.targetCellIndex}")
            .Any(group => group.Count() != 1))
            throw new InvalidDataException("地图任务重复");
    }

    private static bool RewardsEqual(Reward left, Reward right)
    {
        if (left == null || right == null ||
            left.Items == null || right.Items == null || left.Items.Count != right.Items.Count) return false;
        for (int index = 0; index < left.Items.Count; index++)
        {
            ItemReward expected = left.Items[index];
            ItemReward actual = right.Items[index];
            if (expected == null || actual == null || expected.itemId != actual.itemId || expected.count != actual.count)
                return false;
        }
        return true;
    }

    private static void ValidateResourceEcology(WorldMap map, WorldMapProgressState progress, int currentDay)
    {
        if (progress.resourceNodes.Any(node => node == null || string.IsNullOrWhiteSpace(node.nodeId) ||
                string.IsNullOrWhiteSpace(node.definitionId) || string.IsNullOrWhiteSpace(node.siteId) ||
                string.IsNullOrWhiteSpace(node.regionId) || node.cellIndex < 0 || node.cellIndex >= map.cells.Length ||
                map.cells[node.cellIndex].regionId != node.regionId || ResourceDefinitionDatabase.GetNode(node.definitionId) == null ||
                float.IsNaN(node.productionRemainder) || float.IsInfinity(node.productionRemainder) ||
                node.productionRemainder < 0f || node.productionRemainder >= 1f || node.lastCalculatedOutput < 0 ||
                node.lastSettledLost < 0 || node.lastSettledLost > node.lastCalculatedOutput ||
                node.lastSettledMonth < 0 || node.lastSettledMonth > currentDay / ResourceManager.DaysPerMonth ||
                progress.mapSites.All(site => site?.siteId != node.siteId)) ||
            progress.resourceNodes.GroupBy(node => node.nodeId, StringComparer.Ordinal).Any(group => group.Count() != 1) ||
            progress.resourceNodes.GroupBy(node => node.siteId, StringComparer.Ordinal).Any(group => group.Count() != 1))
            throw new InvalidDataException("资源节点运行时数据无效");

        WorldMapProgressState expected = new WorldMapProgressState
        {
            mapSites = progress.mapSites,
            resourceNodes = new System.Collections.Generic.List<ResourceNodeRuntime>(),
            spiritualVeins = new System.Collections.Generic.List<SpiritualVeinRuntime>()
        };
        ResourceEcologyRules.EnsureRuntime(map, expected);
        if (expected.resourceNodes.Count != progress.resourceNodes.Count ||
            expected.resourceNodes.Any(node => !progress.resourceNodes.Any(actual =>
                actual.nodeId == node.nodeId && actual.definitionId == node.definitionId && actual.siteId == node.siteId &&
                actual.regionId == node.regionId && actual.cellIndex == node.cellIndex)))
            throw new InvalidDataException("资源节点与地图地点不一致");
        if (expected.spiritualVeins.Count != progress.spiritualVeins.Count ||
            expected.spiritualVeins.Any(vein => !progress.spiritualVeins.Any(actual =>
                actual != null && actual.veinId == vein.veinId && actual.sourceVeinId == vein.sourceVeinId &&
                actual.definitionId == vein.definitionId && actual.regionId == vein.regionId &&
                actual.element == vein.element && actual.grade == vein.grade && actual.origin == vein.origin)))
            throw new InvalidDataException("区域灵脉派生数据无效");
    }

    private static void PrepareInfluenceStateForValidation(GameState state)
    {
        if (state == null) return;
        WorldMapProgressState progress = state.worldMapProgress;
        if (progress == null) return;
        if (progress.influenceSources == null) return;
        progress.cellInfluences = progress.cellInfluences ??
            new System.Collections.Generic.List<CellInfluenceState>();
        bool sourcesSafe = state.worldMap?.cells != null &&
                           progress.influenceSources.All(source =>
                               WorldMapInfluenceRules.IsUsableSource(state.worldMap, source) &&
                               source.baseStrength == WorldMapInfluenceRules.SectBaseStrength &&
                               source.radius == WorldMapInfluenceRules.SectBaseRadius) &&
                           progress.influenceSources.Select(source => source.sourceId)
                               .Distinct(StringComparer.Ordinal).Count() == progress.influenceSources.Count;
        if (sourcesSafe && (progress.isInfluenceDirty ||
                            (progress.influenceSources.Count > 0 && progress.cellInfluences.Count == 0)))
            WorldMapInfluenceRules.Recalculate(state.worldMap, progress);
    }

    private static void ValidateInfluenceCache(WorldMap map, WorldMapProgressState progress)
    {
        if (progress.isInfluenceDirty)
            throw new InvalidDataException("世界地图影响力缓存未完成计算");
        if (progress.influenceSources.Any(source =>
                !WorldMapInfluenceRules.IsUsableSource(map, source) ||
                !Enum.IsDefined(typeof(InfluenceSourceType), source.sourceType)) ||
            progress.influenceSources.GroupBy(source => source.sourceId).Any(group => group.Count() != 1))
            throw new InvalidDataException("世界地图影响力来源无效");
        if (progress.cellInfluences.Any(cell => IsInvalidInfluenceCell(map, progress, cell)) ||
            progress.cellInfluences.GroupBy(cell => cell.cellIndex).Any(group => group.Count() != 1) ||
            !progress.cellInfluences.Select(cell => cell.cellIndex)
                .SequenceEqual(progress.cellInfluences.Select(cell => cell.cellIndex).OrderBy(index => index)))
            throw new InvalidDataException("世界地图影响力格缓存无效");

        WorldMapProgressState expected = new WorldMapProgressState
        {
            influenceSources = progress.influenceSources,
            isInfluenceDirty = true
        };
        WorldMapInfluenceRules.Recalculate(map, expected);
        if (expected.cellInfluences.Count != progress.cellInfluences.Count)
            throw new InvalidDataException("世界地图影响力缓存与来源不一致");
        for (int index = 0; index < expected.cellInfluences.Count; index++)
        {
            CellInfluenceState left = expected.cellInfluences[index];
            CellInfluenceState right = progress.cellInfluences[index];
            if (left.cellIndex != right.cellIndex || left.value != right.value || left.level != right.level ||
                left.controllerSectId != right.controllerSectId ||
                !left.sourceIds.SequenceEqual(right.sourceIds, StringComparer.Ordinal))
                throw new InvalidDataException("世界地图影响力缓存与来源不一致");
        }
    }

    private static bool IsInvalidInfluenceCell(WorldMap map, WorldMapProgressState progress,
        CellInfluenceState cell)
    {
        if (cell == null || cell.cellIndex < 0 || cell.cellIndex >= map.cells.Length ||
            cell.value < 1 || cell.value > 100 ||
            !Enum.IsDefined(typeof(InfluenceLevel), cell.level) ||
            cell.level != WorldMapInfluenceRules.LevelForValue(cell.value) ||
            string.IsNullOrWhiteSpace(cell.controllerSectId) ||
            cell.sourceIds == null || cell.sourceIds.Count == 0 ||
            cell.sourceIds.Any(string.IsNullOrWhiteSpace) ||
            cell.sourceIds.Distinct(StringComparer.Ordinal).Count() != cell.sourceIds.Count ||
            !cell.sourceIds.SequenceEqual(cell.sourceIds.OrderBy(id => id, StringComparer.Ordinal)))
            return true;
        foreach (string sourceId in cell.sourceIds)
        {
            InfluenceSourceData source = progress.influenceSources.FirstOrDefault(item => item.sourceId == sourceId);
            if (source == null || source.controllerSectId != cell.controllerSectId) return true;
        }
        return false;
    }

    private static ActiveThreatState NormalizeThreatState(ActiveThreatState state)
    {
        if (state == null) state = new ActiveThreatState();
        state.threatId = string.IsNullOrWhiteSpace(state.threatId) ? null : state.threatId;
        if (state.status == ExternalThreatStatus.None)
        {
            state.scheduledDay = -1;
            state.activatedDay = -1;
            state.nextRaidDay = -1;
            state.discoveryNotificationEnqueued = false;
        }
        state.intelligence = Mathf.Clamp(state.intelligence, 0, 100);
        state.raidCount = Mathf.Max(0, state.raidCount);
        state.selectedCharacterIds = (state.selectedCharacterIds ?? new System.Collections.Generic.List<string>())
            .Where(item => !string.IsNullOrWhiteSpace(item))
            .Distinct()
            .ToList();
        if (state.resolution != null)
        {
            state.resolution.participantIds = (state.resolution.participantIds ?? new System.Collections.Generic.List<string>())
                .Where(item => !string.IsNullOrWhiteSpace(item))
                .Distinct()
                .ToList();
        }
        return state;
    }

    private static System.Collections.Generic.Dictionary<string, string> CleanParticipantIds(
        System.Collections.Generic.Dictionary<string, string> participantIds)
    {
        if (participantIds == null) return new System.Collections.Generic.Dictionary<string, string>();
        return participantIds
            .Where(pair => !string.IsNullOrWhiteSpace(pair.Key) && !string.IsNullOrWhiteSpace(pair.Value))
            .GroupBy(pair => pair.Key)
            .ToDictionary(group => group.Key, group => group.First().Value);
    }

    private static void ValidateWaitingMissionNodes(GameState state)
    {
        List<MissionSaveData> waiting = state.activeMissions?
            .Where(mission => mission.state == MissionState.WaitingNode).ToList() ?? new List<MissionSaveData>();
        if (waiting.Count == 0) return;
        List<MissionData> templates = Resources.LoadAll<TextAsset>("Configs/Missions")
            .Select(file => JsonConvert.DeserializeObject<MissionData>(file.text)).ToList();
        foreach (MissionSaveData mission in waiting)
        {
            MissionData template = templates.FirstOrDefault(item => item?.id == mission.missionId);
            if (template?.nodes == null || mission.currentNodeIndex < 0 ||
                mission.currentNodeIndex >= template.nodes.Count ||
                template.nodes[mission.currentNodeIndex]?.options == null ||
                template.nodes[mission.currentNodeIndex].options.Count == 0 ||
                template.nodes[mission.currentNodeIndex].options.Any(option => option == null) ||
                string.IsNullOrWhiteSpace(mission.assignedCharacterId) ||
                state.characters?.Any(character => character?.characterId == mission.assignedCharacterId && character.IsAlive) != true)
                throw new InvalidDataException("待选择任务缺少可处理的节点或执行弟子");
        }
    }

    private static void ValidateWorldTimeState(GameState state)
    {
        WorldTimeSaveData time = state?.worldTime;
        WorldTimeConfig config = WorldTimeConfigLoader.Load();
        if (state.currentDay < 0 || time == null || float.IsNaN(time.dayProgress) || float.IsInfinity(time.dayProgress) ||
            time.dayProgress < 0f || time.dayProgress >= 1f ||
            !config.speedMultipliers.Any(value => Mathf.Approximately(value, time.selectedSpeed)))
            throw new InvalidDataException("世界时间状态无效");
        if (time.pendingItemChanges == null || time.pendingItemChanges.Any(change => change == null ||
            string.IsNullOrWhiteSpace(change.itemId) || change.countChange == 0 ||
            !ItemDatabase.IsKnownItem(change.itemId)) ||
            time.pendingItemChanges.GroupBy(change => change.itemId, StringComparer.Ordinal).Any(group => group.Count() > 1))
            throw new InvalidDataException("未结算库存差额无效");
        foreach (ItemDayChange change in time.pendingItemChanges)
        {
            if (state.warehouse?.items == null) throw new InvalidDataException("未结算差额缺少对应库存");
            long current = state.warehouse.items.Where(item => item?.itemId == change.itemId)
                .Sum(item => (long)item.count);
            long dayStart = current - change.countChange;
            if (current < 0 || current > int.MaxValue || dayStart < 0 || dayStart > int.MaxValue)
                throw new InvalidDataException("未结算库存差额与当前库存不一致");
        }
    }

    private static void ValidateGrowthFeedbackState(GameState state)
    {
        SectGrowthFeedbackState feedback = state?.sect?.growthFeedback;
        if (feedback == null || feedback.activeMonthIndex != MonthlyPlanRules.MonthIndex(state.currentDay + 1) ||
            feedback.lastProcessedDay != state.currentDay ||
            feedback.lastFinalizedMonthIndex != state.currentDay / GameCalendarRules.DaysPerMonth ||
            feedback.currentStats == null || feedback.currentItemChanges == null || feedback.reports == null ||
            feedback.reports.Count > GrowthFeedbackRules.ReportRetentionCount)
            throw new InvalidDataException("成长反馈状态无效");
        if (feedback.currentStats.Any(item => !ValidMonthlyStats(item, feedback.activeMonthIndex)) ||
            feedback.currentStats.GroupBy(item => item.discipleId).Any(group => group.Count() > 1) ||
            feedback.currentItemChanges.Any(item => item == null || string.IsNullOrWhiteSpace(item.itemId)) ||
            feedback.currentItemChanges.GroupBy(item => item.itemId).Any(group => group.Count() > 1) ||
            feedback.reports.Any(report => report == null || string.IsNullOrWhiteSpace(report.id) ||
                report.monthIndex <= 0 || report.monthIndex > feedback.lastFinalizedMonthIndex ||
                report.disciples == null || report.itemChanges == null || report.resourceProduction == null ||
                report.highlightDiscipleIds == null || report.highlightExperienceIds == null ||
                report.highlightDiscipleIds.Count > 8 ||
                report.highlightDiscipleIds.Distinct().Count() != report.highlightDiscipleIds.Count ||
                report.disciples.Any(item => !ValidMonthlyStats(item, report.monthIndex)) ||
                report.disciples.GroupBy(item => item.discipleId).Any(group => group.Count() > 1)) ||
            feedback.reports.GroupBy(report => report.id).Any(group => group.Count() > 1) ||
            feedback.reports.GroupBy(report => report.monthIndex).Any(group => group.Count() > 1))
            throw new InvalidDataException("成长月统计或月报无效");
        foreach (CharacterState character in state.characters)
        {
            if (character.lifeRecords == null || character.lifeRecords.Any(record => record == null ||
                    string.IsNullOrWhiteSpace(record.id) || record.day < 0 ||
                    !Enum.IsDefined(typeof(ExperienceType), record.type) ||
                    !Enum.IsDefined(typeof(ExperienceImportance), record.importance) ||
                    !Enum.IsDefined(typeof(ExperienceRetention), record.retention) || record.values == null ||
                    record.values.Any(value => value == null || string.IsNullOrWhiteSpace(value.key))) ||
                character.lifeRecords.GroupBy(record => record.id).Any(group => group.Count() > 1))
                throw new InvalidDataException("弟子结构化经历无效");
        }
    }

    private static bool ValidMonthlyStats(DiscipleMonthlyStats item, int monthIndex)
    {
        if (item == null || string.IsNullOrWhiteSpace(item.discipleId) || item.monthIndex != monthIndex ||
            item.settledDays < 0 || item.plannedTrainingDays < 0 || item.plannedSectDutyDays < 0 ||
            item.plannedFreeDays < 0 || item.actualTrainingDays < 0 || item.actualSectDutyDays < 0 ||
            item.actualFreeDays < 0 || item.missionDays < 0 || item.recoveryDays < 0 || item.threatResponseDays < 0 ||
            item.actionCounts == null || item.experienceIds == null || item.narrative == null ||
            item.narrative.repeatedPatternActivities == null || item.narrative.fatigueStageRecorded < 0 ||
            item.narrative.fatigueStageRecorded > 2 || item.maxFatigue < 0f || item.maxFatigue > 100f)
            return false;
        return item.plannedTrainingDays + item.plannedSectDutyDays + item.plannedFreeDays == item.settledDays &&
            item.actualTrainingDays + item.actualSectDutyDays + item.actualFreeDays + item.missionDays + item.recoveryDays + item.threatResponseDays == item.settledDays &&
            item.actionCounts.All(action => action != null && !string.IsNullOrWhiteSpace(action.actionId) && action.count > 0) &&
            item.actionCounts.GroupBy(action => action.actionId).All(group => group.Count() == 1) &&
            item.narrative.repeatedPatternActivities.All(activity =>
                activity == "training" || activity == "sect_duty") &&
            item.narrative.repeatedPatternActivities.Distinct().Count() ==
                item.narrative.repeatedPatternActivities.Count &&
            item.experienceIds.All(id => !string.IsNullOrWhiteSpace(id)) &&
            item.experienceIds.Distinct().Count() == item.experienceIds.Count;
    }

    private static void ValidateSectOrganization(GameState state, WorldMap map, WorldMapProgressState progress)
    {
        PlayerData player = state?.sect;
        if (player?.departments == null || player.nextDepartmentSequence < 1)
            throw new InvalidDataException("宗门部门数据缺失");
        if (player.departments.Any(department => department == null ||
                string.IsNullOrWhiteSpace(department.departmentId) ||
                string.IsNullOrWhiteSpace(department.name) || department.name != department.name.Trim() ||
                department.name.Length < 2 || department.name.Length > 12 || department.name.Any(char.IsControl) ||
                !Enum.IsDefined(typeof(DepartmentType), department.type) ||
                department.memberDiscipleIds == null || department.memberDiscipleIds.Any(string.IsNullOrWhiteSpace) ||
                department.memberDiscipleIds.Distinct(StringComparer.Ordinal).Count() != department.memberDiscipleIds.Count ||
                (!string.IsNullOrWhiteSpace(department.leaderDiscipleId) &&
                 !department.memberDiscipleIds.Contains(department.leaderDiscipleId))) ||
            player.departments.GroupBy(item => item.departmentId).Any(group => group.Count() > 1) ||
            player.departments.GroupBy(item => item.name, StringComparer.Ordinal).Any(group => group.Count() > 1) ||
            player.departments.SelectMany(item => item.memberDiscipleIds)
                .GroupBy(id => id, StringComparer.Ordinal).Any(group => group.Count() > 1))
            throw new InvalidDataException("宗门部门结构无效");

        HashSet<string> livingIds = new HashSet<string>((state.characters ?? new List<CharacterState>())
            .Where(character => character?.IsAlive == true).Select(character => character.characterId),
            StringComparer.Ordinal);
        if (player.departments.SelectMany(item => item.memberDiscipleIds).Any(id => !livingIds.Contains(id)))
            throw new InvalidDataException("宗门部门引用了非存活弟子");

        HashSet<string> departmentIds = new HashSet<string>(
            player.departments.Select(item => item.departmentId), StringComparer.Ordinal);
        if (progress.functionalZones.Any(zone => zone == null) ||
            progress.functionalZones.GroupBy(zone => zone.zoneId).Any(group => group.Count() > 1) ||
            progress.functionalZones.GroupBy(zone => zone.cellIndex).Any(group => group.Count() > 1))
            throw new InvalidDataException("宗门功能区结构无效");

        foreach (SectFunctionalZoneState zone in progress.functionalZones)
        {
            if (!SectFunctionalZoneRules.TryGetDefinition(zone, out SectFunctionalZoneDefinition definition,
                    out string definitionReason))
                throw new InvalidDataException($"宗门功能区定义无效：{definitionReason}");
            if (zone.zoneId != SectFunctionalZoneRules.ZoneId(zone.cellIndex) ||
                !WorldMapProgressRules.IsValidCell(map, zone.cellIndex) ||
                !Enum.IsDefined(typeof(FunctionalZoneStage), zone.stage) ||
                float.IsNaN(zone.phaseProgress) || float.IsInfinity(zone.phaseProgress) ||
                float.IsNaN(zone.harvestProgress) || float.IsInfinity(zone.harvestProgress) ||
                zone.phaseProgress < 0f || zone.harvestProgress < 0f ||
                (zone.stage == FunctionalZoneStage.ClearingWithLabor &&
                 (map.generationSettings?.IsSectOpening != true || zone.phaseProgress != 0f)) ||
                (map.generationSettings.IsSectOpening && zone.definitionId != SectFunctionalZoneRules.NingluZoneId &&
                 (zone.stage == FunctionalZoneStage.Planned ||
                  (zone.stage == FunctionalZoneStage.Developing && zone.phaseProgress != 0f))) ||
                (zone.stage == FunctionalZoneStage.Planned && zone.phaseProgress >= definition.plannedWork) ||
                (zone.stage == FunctionalZoneStage.Developing && zone.phaseProgress >= definition.developingWork) ||
                (zone.stage != FunctionalZoneStage.Operational && zone.harvestProgress != 0f) ||
                (zone.stage == FunctionalZoneStage.Operational &&
                 (zone.phaseProgress != 0f || zone.harvestProgress > definition.harvestWork)) ||
                (!string.IsNullOrWhiteSpace(zone.assignedDepartmentId) &&
                 !departmentIds.Contains(zone.assignedDepartmentId)))
                throw new InvalidDataException("宗门功能区结构无效");
            WorldCell cell = map.cells[zone.cellIndex];
            CellInfluenceRuntimeState influence = WorldMapInfluenceRules.GetCellState(map, progress, zone.cellIndex);
            if (progress.exploredCellIndices?.Contains(zone.cellIndex) != true || !cell.isBuildable ||
                cell.landform == LandformType.DeepWater || cell.landform == LandformType.ShallowWater ||
                influence.controllerSectId != WorldMapProgressRules.PlayerSectOwnerId ||
                influence.level < InfluenceLevel.Influence ||
                SectFunctionalZoneRules.HasConflictingContent(map, progress, zone.cellIndex))
                throw new InvalidDataException("宗门功能区所在地图格无效");
        }
    }

    private static void ValidateOpeningLabor(GameState state, WorldMapProgressState progress)
    {
        VillageState village = state.sect?.founding?.village;
        if (village == null || village.totalLabor < 0 || village.reservedLabor < 0 ||
            village.reservedLabor > village.totalLabor)
            throw new InvalidDataException("宗门开局劳力总额或预留无效");
        long expected = progress.functionalZones.LongCount(zone =>
            zone.stage == FunctionalZoneStage.ClearingWithLabor) * SectFunctionalZoneRules.ClearingLabor;
        var jobs = state.activeMissions.Where(mission => mission.mapContext == null &&
            (mission.state == MissionState.Active || mission.state == MissionState.WaitingNode)).ToList();
        if (jobs.Count > 0)
        {
            // 地图 Mission 固定不占劳力；其他活动任务从实际模板读取，待领取任务已交还工人。
            var costs = Resources.LoadAll<TextAsset>("Configs/Missions").Concat(Resources.LoadAll<TextAsset>("Configs/Events"))
                .Select(file => JsonConvert.DeserializeObject<MissionData>(file.text))
                .Where(template => template != null && template.laborCost > 0)
                .ToDictionary(template => template.id, template => template.laborCost, StringComparer.Ordinal);
            foreach (var job in jobs)
                if (job.missionId != null && costs.TryGetValue(job.missionId, out int cost)) expected += cost;
        }
        if (expected != village.reservedLabor)
            throw new InvalidDataException("药田施工和活动任务的劳力与预留记录不一致");
    }

    private static void ValidateNingluArrangements(GameState state, WorldMapProgressState progress)
    {
        int reserved = 0;
        foreach (CharacterState character in state.characters)
        {
            int day = character.ningluTrainingDay;
            if (day == 0) continue;
            if (!character.IsAlive || day <= state.currentDay ||
                (long)day > (long)state.currentDay + MonthlyPlanRules.DaysPerMonth)
                throw new InvalidDataException("凝露草修炼安排的弟子或日期无效");
            reserved++;
        }

        var gardeners = new HashSet<string>(StringComparer.Ordinal);
        foreach (SectFunctionalZoneState zone in progress.functionalZones)
        {
            string actorId = zone.pendingTransplantDiscipleId;
            if (zone.definitionId != SectFunctionalZoneRules.NingluZoneId ||
                zone.stage == FunctionalZoneStage.Operational)
            {
                if (!string.IsNullOrEmpty(actorId)) throw new InvalidDataException("非待移栽地块残留药童指派");
                continue;
            }
            if ((zone.stage != FunctionalZoneStage.Planned && zone.stage != FunctionalZoneStage.ClearingWithLabor) ||
                zone.phaseProgress != 0f ||
                string.IsNullOrEmpty(actorId) || !gardeners.Add(actorId) ||
                state.sect.founding?.selectedFounderIds?.Contains(actorId) != true ||
                !state.characters.Any(person => person.characterId == actorId && person.IsAlive &&
                    person.initialFeatureId == FoundingRules.HerbApprenticeFeature))
                throw new InvalidDataException("待移栽药圃的状态或药童引用无效");
            reserved++;
        }
        long stock = state.warehouse?.items?.Where(stack => stack?.itemId == NingluStock.ItemId)
            .Sum(stack => (long)stack.count) ?? 0;
        if (reserved > stock) throw new InvalidDataException("已安排的凝露草超过实际库存");
    }

    private static void NormalizeTechniqueLibrary(PlayerData player)
    {
        if (player == null) return;
        player.techniqueLibrary = player.techniqueLibrary ?? new System.Collections.Generic.List<SectTechniqueState>();
        foreach (SectTechniqueState technique in player.techniqueLibrary.Where(item => item != null))
        {
            technique.masteryProgress = Mathf.Clamp(technique.masteryProgress, 0f, 100f);
            technique.annotationIds = technique.annotationIds ?? new System.Collections.Generic.List<string>();
        }
    }

    private static void ValidateTechniqueState(GameState state)
    {
        if (state?.sect?.techniqueLibrary == null || state.characters == null)
            throw new InvalidDataException("功法状态缺失");
        if (state.sect.techniqueLibrary.Any(item => item == null || TechniqueRules.Get(item.techniqueId) == null ||
                item.masteryProgress < 0f || item.masteryProgress > 100f || item.annotationIds == null ||
                item.annotationIds.Any(id => id != TechniqueRules.BeginnerAnnotationId && id != TechniqueRules.AdaptiveAnnotationId) ||
                item.annotationIds.Distinct().Count() != item.annotationIds.Count) ||
            state.sect.techniqueLibrary.GroupBy(item => item.techniqueId).Any(group => group.Count() > 1))
            throw new InvalidDataException("宗门功法库数据无效");
        HashSet<string> owned = new HashSet<string>(state.sect.techniqueLibrary.Select(item => item.techniqueId));
        foreach (CharacterState character in state.characters)
        {
            if (character.techniqueProgresses == null || character.activeAuxiliaryTechniqueIds == null ||
                character.techniqueProgresses.Any(item => item == null || TechniqueRules.Get(item.techniqueId) == null ||
                    !owned.Contains(item.techniqueId) || item.understanding < 0f || item.understanding > 100f) ||
                character.techniqueProgresses.GroupBy(item => item.techniqueId).Any(group => group.Count() > 1) ||
                character.activeAuxiliaryTechniqueIds.Distinct().Count() != character.activeAuxiliaryTechniqueIds.Count ||
                character.activeAuxiliaryTechniqueIds.Any(id => TechniqueRules.Get(id)?.category != TechniqueCategory.Auxiliary ||
                    TechniqueRules.Progress(character, id) == null) ||
                (!string.IsNullOrWhiteSpace(character.mainTechniqueId) &&
                 (TechniqueRules.Get(character.mainTechniqueId)?.category != TechniqueCategory.Main ||
                  TechniqueRules.Progress(character, character.mainTechniqueId) == null)))
                throw new InvalidDataException("弟子功法状态无效");
        }
    }

    private static string RepeatableEventKey(string eventId,
        System.Collections.Generic.Dictionary<string, string> participantIds)
    {
        if (string.IsNullOrWhiteSpace(eventId) || participantIds == null ||
            !participantIds.TryGetValue("actor", out string actorId) || string.IsNullOrWhiteSpace(actorId)) return null;
        return eventId + "|" + actorId;
    }
}
