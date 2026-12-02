using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using UnityEngine;

public static class ExternalThreatRules
{
    public const string QingshiThreatId = "qingshi_beast_assault";
    private const string ResourcePath = "Configs/ExternalThreats";
    private static Dictionary<string, ExternalThreatDefinition> definitions;

    public static IReadOnlyDictionary<string, ExternalThreatDefinition> Definitions
    {
        get
        {
            if (definitions == null) LoadDefinitions();
            return definitions;
        }
    }

    public static void ResetForTests() => definitions = null;

    public static void LoadDefinitions()
    {
        definitions = new Dictionary<string, ExternalThreatDefinition>(StringComparer.Ordinal);
        foreach (TextAsset file in Resources.LoadAll<TextAsset>(ResourcePath))
        {
            try
            {
                ExternalThreatDefinition definition = JsonConvert.DeserializeObject<ExternalThreatDefinition>(file.text);
                if (!ValidateDefinition(definition, out string reason))
                {
                    Debug.LogError($"外部威胁配置无效 {file.name}: {reason}");
                    continue;
                }
                if (definitions.ContainsKey(definition.id))
                {
                    Debug.LogError($"外部威胁 ID 重复: {definition.id}");
                    continue;
                }
                definitions.Add(definition.id, definition);
            }
            catch (Exception exception)
            {
                Debug.LogError($"外部威胁配置解析失败 {file.name}: {exception.Message}");
            }
        }
    }

    public static ExternalThreatDefinition GetDefinition(string id)
    {
        Definitions.TryGetValue(id ?? string.Empty, out ExternalThreatDefinition definition);
        return definition;
    }

    public static bool ValidateDefinition(ExternalThreatDefinition definition, out string reason)
    {
        if (definition == null || string.IsNullOrWhiteSpace(definition.id)) { reason = "缺少 ID"; return false; }
        if (definition.threatPower <= 0 || definition.activationDelayDays < 1 || definition.raidIntervalDays < 1 ||
            definition.triggerRelation < 0 || definition.triggerRelation > 100 ||
            definition.raidLaborLoss < 0 || definition.defenseMaterialCost < 0)
        { reason = "战力或日期参数无效"; return false; }
        if (string.IsNullOrWhiteSpace(definition.investigationMissionId) ||
            string.IsNullOrWhiteSpace(definition.discoveredEventId))
        { reason = "调查任务或发现事件缺失"; return false; }
        reason = null;
        return true;
    }

    public static ActiveThreatState GetState()
    {
        FoundingState founding = PlayerManager.Instance?.playerData?.founding;
        if (founding == null) return null;
        if (founding.externalThreat == null) founding.externalThreat = new ActiveThreatState();
        return founding.externalThreat;
    }

    public static bool TryScheduleFromRelation(int currentDay)
    {
        if (MountainThreatRules.OnMountain) return false;
        FoundingState founding = PlayerManager.Instance?.playerData?.founding;
        VillageState village = founding?.village;
        ActiveThreatState state = GetState();
        ExternalThreatDefinition definition = GetDefinition(QingshiThreatId);
        if (village == null || state == null || definition == null || founding.firstLaborDeliveryDay < 0 ||
            village.relation < definition.triggerRelation || state.status != ExternalThreatStatus.None)
            return false;
        state.threatId = definition.id;
        state.status = ExternalThreatStatus.Scheduled;
        state.scheduledDay = Math.Max(0, currentDay) + definition.activationDelayDays;
        TimeManager.Instance?.RecordThreatNotice($"青石村预警：预计第 {state.scheduledDay} 天兽群逼近，可提前调查并准备防御材料");
        TryEnqueueDiscoveryNotification(state, definition);
        PlayerManager.Instance.NotifyFoundingChanged();
        return true;
    }

    public static void ProcessDay(int day, List<DiscipleDayExecutionResult> executions = null)
    {
        if (MountainThreatRules.OnMountain)
        {
            MountainThreatRules.ProcessDay(day);
            return;
        }
        ActiveThreatState state = GetState();
        if (state == null || state.status == ExternalThreatStatus.None)
        {
            TryScheduleFromRelation(day);
            return;
        }
        ExternalThreatDefinition definition = GetDefinition(state.threatId);
        if (definition == null) return;

        if (state.status == ExternalThreatStatus.Scheduled)
        {
            TryEnqueueDiscoveryNotification(state, definition);
            if (day < state.scheduledDay) return;
            state.status = ExternalThreatStatus.Active;
            state.activatedDay = day;
            state.nextRaidDay = day + definition.raidIntervalDays;
            TimeManager.Instance?.RecordThreatNotice($"青石村兽群已经逼近，可安排弟子应战；下次冲击为第 {state.nextRaidDay} 天");
            PlayerManager.Instance?.NotifyFoundingChanged();
            return;
        }

        if (state.status == ExternalThreatStatus.Active)
        {
            // 当天应战优先，守住村庄后不再承受同日袭击压力。
            ProcessSubmittedResponse(state, definition, day, executions);
            if (state.status != ExternalThreatStatus.Active) return;
            if (!state.discoveryNotificationEnqueued)
                TryEnqueueDiscoveryNotification(state, definition);
            if (day < state.nextRaidDay) return;
            while (day >= state.nextRaidDay)
            {
                ApplyRaidPressure(definition);
                state.raidCount++;
                state.nextRaidDay += definition.raidIntervalDays;
            }
            MissionManager.Instance?.CancelLaborMissionsUntilValid();
            PlayerManager.Instance?.NotifyFoundingChanged();
        }
    }

    /// <summary>
    /// 清理地图兽巢后的威胁后果：尚未排程时封存对应兽潮，已排程/激活时将下一节点顺延一天。
    /// 状态直接复用现有外部威胁存档，不增加另一套抑制标记。
    /// </summary>
    public static bool ApplyBeastLairClearance(int currentDay)
    {
        if (MountainThreatRules.OnMountain) return false;
        ActiveThreatState state = GetState();
        if (state == null) return false;
        if (state.status == ExternalThreatStatus.None)
        {
            state.threatId = QingshiThreatId;
            state.status = ExternalThreatStatus.Resolved;
            state.scheduledDay = -1;
            state.activatedDay = -1;
            state.nextRaidDay = -1;
        }
        else if (state.status == ExternalThreatStatus.Scheduled)
        {
            state.scheduledDay = Math.Max(currentDay + 1, state.scheduledDay + 1);
        }
        else if (state.status == ExternalThreatStatus.Active)
        {
            state.nextRaidDay = Math.Max(currentDay + 1, state.nextRaidDay + 1);
        }
        else return false;
        PlayerManager.Instance?.EvaluateFoundingCompletion();
        PlayerManager.Instance?.NotifyFoundingChanged();
        TimeManager.Instance?.RecordThreatNotice("地图兽巢已处理，外部兽潮威胁被抑制或延后");
        return true;
    }

    private static bool TryEnqueueDiscoveryNotification(ActiveThreatState state,
        ExternalThreatDefinition definition)
    {
        if (state == null || definition == null ||
            (state.status != ExternalThreatStatus.Scheduled && state.status != ExternalThreatStatus.Active) ||
            state.discoveryNotificationEnqueued || EventManager.Instance == null)
            return false;
        if (!EventManager.Instance.TryEnqueueEventById(definition.discoveredEventId, null))
            return false;
        state.discoveryNotificationEnqueued = true;
        TimeManager.Instance?.RecordThreatNotice($"发现外部威胁：{definition.name}");
        PlayerManager.Instance?.NotifyFoundingChanged();
        return true;
    }

    public static int AddIntelligence(NPCRuntime investigator)
    {
        ActiveThreatState state = GetState();
        if (state == null || (state.status != ExternalThreatStatus.Scheduled && state.status != ExternalThreatStatus.Active) ||
            investigator == null) return 0;
        int gain = Mathf.Clamp(10 + investigator.Intelligence, 15, 30);
        int before = state.intelligence;
        state.intelligence = Mathf.Clamp(state.intelligence + gain, 0, 100);
        PlayerManager.Instance?.NotifyFoundingChanged();
        return state.intelligence - before;
    }

    public static bool IsInvestigationRunning()
    {
        return MissionManager.Instance != null && MissionManager.Instance.GetActiveMissions()
            .Any(item => item.Data != null && item.Data.threatMissionKind == ThreatMissionKind.Investigation &&
                (item.State == MissionState.Active || item.State == MissionState.WaitingNode));
    }

    public static bool CanRespond(IEnumerable<NPCRuntime> participants, CombatPlanType plan, out string reason)
    {
        ActiveThreatState state = GetState();
        if (state == null || state.status != ExternalThreatStatus.Active) { reason = "当前没有可处理的外部威胁"; return false; }
        if (state.responseDay >= 0) { reason = $"已安排第 {state.responseDay} 天应对，不能重复提交"; return false; }
        if (TimeManager.Instance?.IsAdvancingDay == true || TimeManager.Instance?.HasSettlementFailed == true)
        { reason = "当天正在结算或结算失败，暂不能安排应战"; return false; }
        if (!Enum.IsDefined(typeof(CombatPlanType), plan)) { reason = "处理方案无效"; return false; }
        ExternalThreatDefinition definition = GetDefinition(state.threatId);
        if (definition == null) { reason = "威胁配置不存在"; return false; }
        if (plan == CombatPlanType.RetreatToCave) { reason = null; return true; }
        if (!ValidateParty(participants, false, out _, out reason)) return false;
        if (!HasPreparationMaterials(definition, plan))
        { reason = "基础材料不足"; return false; }
        reason = null;
        return true;
    }

    public static bool IsReservedForResponse(string characterId, int day)
    {
        ActiveThreatState state = PlayerManager.Instance?.playerData?.founding?.externalThreat;
        return !string.IsNullOrWhiteSpace(characterId) && state?.status == ExternalThreatStatus.Active &&
            state.responseDay == day && state.selectedPlan != CombatPlanType.RetreatToCave &&
            state.selectedCharacterIds?.Contains(characterId) == true;
    }

    public static bool TrySubmitResponse(IEnumerable<NPCRuntime> participants, CombatPlanType plan, out string reason)
    {
        List<NPCRuntime> requested = participants?.ToList();
        if (!CanRespond(requested, plan, out reason)) return false;
        ActiveThreatState state = GetState();
        state.selectedPlan = plan;
        state.selectedCharacterIds = plan == CombatPlanType.RetreatToCave ? new List<string>() :
            requested.Select(item => item.CharacterId).OrderBy(id => id, StringComparer.Ordinal).ToList();
        state.responseDay = TimeManager.Instance?.SettlementDay ?? 1;
        PlayerManager.Instance?.NotifyFoundingChanged();
        SaveManager.Instance?.AutoSave();
        reason = null;
        return true;
    }

    /// <summary>旧入口只提交当日命令；返回安排信息，真实战果由 ProcessDay 生成。</summary>
    public static ThreatResolutionRecord ResolveThreat(IEnumerable<NPCRuntime> participants, CombatPlanType plan, out string reason)
    {
        if (!TrySubmitResponse(participants, plan, out reason)) return null;
        ActiveThreatState state = GetState();
        return new ThreatResolutionRecord
        {
            day = state.responseDay,
            plan = state.selectedPlan,
            participantIds = new List<string>(state.selectedCharacterIds),
            narrative = $"已安排第 {state.responseDay} 天{PlanName(plan)}，在当日日结执行。"
        };
    }

    private static void ProcessSubmittedResponse(ActiveThreatState state, ExternalThreatDefinition definition,
        int day, List<DiscipleDayExecutionResult> executions)
    {
        if (state.responseDay < 0 || day < state.responseDay) return;
        List<string> participantIds = new List<string>(state.selectedCharacterIds ?? new List<string>());
        string reason = null;
        List<NPCRuntime> party = new List<NPCRuntime>();
        if (day != state.responseDay) reason = "应战安排已过期，请重新安排";
        else if (!Enum.IsDefined(typeof(CombatPlanType), state.selectedPlan)) reason = "处理方案失效";
        else if (state.selectedPlan != CombatPlanType.RetreatToCave)
        {
            if (ValidateParty(participantIds.Select(id => NPCManager.Instance?.GetRuntime(id)), true,
                    out party, out reason))
            {
                if (executions != null)
                {
                    foreach (string id in participantIds)
                    {
                        DiscipleDayExecutionResult execution = executions.FirstOrDefault(result => result.discipleId == id);
                        if (execution?.actualActivity == DiscipleActivityKind.ThreatResponse && execution.executed) continue;
                        reason = string.IsNullOrWhiteSpace(execution?.failureReason)
                            ? "参与弟子当天无法完成应战准备" : execution.failureReason;
                        break;
                    }
                }
                if (reason == null && !HasPreparationMaterials(definition, state.selectedPlan)) reason = "防御材料不足";
            }
        }
        if (reason == null && state.selectedPlan == CombatPlanType.SimpleDefense && definition.defenseMaterialCost > 0 &&
            !WarehouseManager.Instance.RemoveItem(FacilityRules.BasicMaterialId, definition.defenseMaterialCost))
            reason = "准备资源扣除失败";
        if (reason != null)
        {
            ClearSubmittedResponse(state);
            foreach (DiscipleDayExecutionResult execution in executions ?? new List<DiscipleDayExecutionResult>())
            {
                if (!participantIds.Contains(execution.discipleId)) continue;
                execution.actionId = "threat_response_cancelled";
                execution.actionDisplayName = "应战准备取消";
                execution.executed = false;
                execution.failureReason = reason;
            }
            TimeManager.Instance?.RecordThreatNotice($"应战准备取消：{reason}；未扣除防御材料，请重新安排");
            PlayerManager.Instance?.NotifyFoundingChanged();
            SaveManager.Instance?.AutoSave();
            return;
        }

        ResolveSubmittedResponse(state, definition, party, state.selectedPlan, day);
    }

    private static void ResolveSubmittedResponse(ActiveThreatState state, ExternalThreatDefinition definition,
        List<NPCRuntime> party, CombatPlanType plan, int day)
    {
        ThreatResolutionRecord record = new ThreatResolutionRecord
        {
            day = day,
            plan = plan,
            participantIds = party.Select(item => item.CharacterId).ToList()
        };

        if (plan == CombatPlanType.RetreatToCave)
        {
            ApplyVillageChanges(-10, -20, -20, record);
            record.narrative = "宗门退守洞府，保住了弟子与库存，但青石村独自承受了野兽冲击。";
            Complete(state, record);
            MissionManager.Instance?.CancelLaborMissionsUntilValid();
            return;
        }

        List<CombatantPower> powers = party.Select(item => new CombatantPower
        {
            characterId = item.CharacterId,
            power = CharacterCapabilityRules.CalculateCombatPower(item)
        }).ToList();
        // 保存本次参战时的派生贡献，战斗后的经验、伤病和通知不改变这次证据。
        Dictionary<string, int> cultivationContributions = party.ToDictionary(
            item => item.CharacterId, CharacterCapabilityRules.CalculateCultivationCombatPower);
        float preparation = plan == CombatPlanType.SimpleDefense
            ? (PlayerManager.Instance.HasFacility(FacilityType.ProtectionArray) ? 1.25f : 1.2f)
            : 1f;
        record.combat = CombatResolver.Resolve(new CombatRequest
        {
            combatants = powers,
            threatPower = definition.threatPower,
            intelligence = state.intelligence,
            preparationModifier = preparation
        });
        record.weakestCharacterId = powers.OrderBy(item => item.power)
            .ThenBy(item => item.characterId, StringComparer.Ordinal).First().characterId;
        ApplyCombatOutcome(record, party);
        record.narrative = BuildNarrative(definition, plan, record, party);
        if (record.combat.resultTier == CombatResultTier.PerfectVictory ||
            record.combat.resultTier == CombatResultTier.Victory ||
            record.combat.resultTier == CombatResultTier.CostlyVictory)
        {
            foreach (NPCRuntime participant in party)
                if (PlayerManager.Instance?.RecordFirstGrowthApplied(participant.CharacterId,
                        cultivationContributions[participant.CharacterId], record.day) == true)
                    break;
        }
        Complete(state, record);
        MissionManager.Instance?.CancelLaborMissionsUntilValid();
    }

    public static CombatResolution Preview(IEnumerable<NPCRuntime> participants, CombatPlanType plan)
    {
        ActiveThreatState state = GetState();
        ExternalThreatDefinition definition = state == null ? null : GetDefinition(state.threatId);
        if (definition == null || plan == CombatPlanType.RetreatToCave ||
            !ValidateParty(participants, true, out List<NPCRuntime> party, out _)) return null;
        float preparation = plan == CombatPlanType.SimpleDefense
            ? (PlayerManager.Instance?.HasFacility(FacilityType.ProtectionArray) == true ? 1.25f : 1.2f)
            : 1f;
        return CombatResolver.Resolve(new CombatRequest
        {
            combatants = party.Select(item => new CombatantPower
                { characterId = item.CharacterId, power = CharacterCapabilityRules.CalculateCombatPower(item) }).ToList(),
            threatPower = definition.threatPower,
            intelligence = state.intelligence,
            preparationModifier = preparation
        });
    }

    public static void RestoreLaborAfterVillageHelp()
    {
        ActiveThreatState state = GetState();
        if (state?.status == ExternalThreatStatus.Resolved)
            PlayerManager.Instance?.ChangeVillageLabor(10, FoundingRules.VillageLabor);
    }

    private static bool ValidateParty(IEnumerable<NPCRuntime> participants, bool allowOwnReservation,
        out List<NPCRuntime> party, out string reason)
    {
        party = (participants ?? Enumerable.Empty<NPCRuntime>()).ToList();
        if (party.Count < 1 || party.Count > 3)
        { reason = "必须选择1至3名空闲且健康的弟子"; return false; }
        if (party.Any(item => item?.Character == null || string.IsNullOrWhiteSpace(item.CharacterId) ||
                !item.Character.IsAlive || item.Health != HealthState.Healthy || item.State != NPCState.Idle ||
                item.CurrentMission != null || NPCManager.Instance?.GetRuntime(item.CharacterId) != item ||
                (!allowOwnReservation && !item.CanDispatch())) ||
            party.Select(item => item.CharacterId).Distinct(StringComparer.Ordinal).Count() != party.Count)
        { reason = "参战人员失效、伤病或已有其他任务，请重新选择完整队伍"; return false; }
        party = party.OrderBy(item => item.CharacterId, StringComparer.Ordinal).ToList();
        reason = null;
        return true;
    }

    private static bool HasPreparationMaterials(ExternalThreatDefinition definition, CombatPlanType plan) =>
        plan != CombatPlanType.SimpleDefense || definition.defenseMaterialCost == 0 ||
        WarehouseManager.Instance?.GetItemCount(FacilityRules.BasicMaterialId) >= definition.defenseMaterialCost;

    private static void ClearSubmittedResponse(ActiveThreatState state)
    {
        state.responseDay = -1;
        state.selectedCharacterIds = new List<string>();
    }

    private static void ApplyRaidPressure(ExternalThreatDefinition definition)
    {
        VillageState village = PlayerManager.Instance?.playerData?.founding?.village;
        if (village == null) return;
        int available = Math.Max(0, village.totalLabor);
        int applied = Math.Min(available, definition.raidLaborLoss);
        village.totalLabor -= applied;
        int shortfall = definition.raidLaborLoss - applied;
        int populationLoss = shortfall / 2;
        if (populationLoss > 0) village.population = Math.Max(0, village.population - populationLoss);
        TimeManager.Instance?.RecordThreatNotice(
            populationLoss > 0
                ? $"青石村受袭：劳动力-{applied}，人口-{populationLoss}"
                : $"青石村受袭：劳动力-{applied}");
    }

    private static void ApplyCombatOutcome(ThreatResolutionRecord record, List<NPCRuntime> party)
    {
        NPCManager npcManager = NPCManager.Instance;
        switch (record.combat.resultTier)
        {
            case CombatResultTier.PerfectVictory:
                party.ForEach(item => item.AddCombatExperience(5));
                ApplyVillageChanges(0, 0, 10, record);
                break;
            case CombatResultTier.Victory:
                party.ForEach(item => item.AddCombatExperience(3));
                ApplyVillageChanges(0, 0, 5, record);
                npcManager?.Injured(party.First(item => item.CharacterId == record.weakestCharacterId), 2);
                break;
            case CombatResultTier.CostlyVictory:
                party.ForEach(item => { item.AddCombatExperience(3); npcManager?.Injured(item, 3); });
                ApplyVillageChanges(0, -5, 0, record);
                break;
            default:
                party.ForEach(item => item.AddCombatExperience(1));
                if (record.combat.retreatSucceeded)
                {
                    party.ForEach(item => npcManager?.Injured(item, 5));
                    ApplyVillageChanges(0, -10, -5, record);
                }
                else
                {
                    NPCRuntime weakest = party.First(item => item.CharacterId == record.weakestCharacterId);
                    npcManager?.Kill(weakest, "青石村外部威胁中撤退失败");
                    foreach (NPCRuntime survivor in party.Where(item => item.CharacterId != record.weakestCharacterId && item.Character.IsAlive))
                        npcManager?.Injured(survivor, 7);
                    ApplyVillageChanges(-5, -20, -10, record);
                }
                break;
        }
    }

    private static void ApplyVillageChanges(int population, int labor, int relation, ThreatResolutionRecord record)
    {
        PlayerManager manager = PlayerManager.Instance;
        if (manager == null) return;
        int populationBefore = manager.playerData?.founding?.village?.population ?? 0;
        int laborBefore = manager.playerData?.founding?.village?.totalLabor ?? 0;
        int relationBefore = manager.playerData?.founding?.village?.relation ?? 0;
        manager.ChangeVillagePopulation(population);
        manager.ChangeVillageLabor(labor);
        manager.AddVillageRelation(relation);
        VillageState village = manager.playerData?.founding?.village;
        record.populationChange += (village?.population ?? populationBefore) - populationBefore;
        record.laborChange += (village?.totalLabor ?? laborBefore) - laborBefore;
        record.relationChange += (village?.relation ?? relationBefore) - relationBefore;
    }

    private static void Complete(ActiveThreatState state, ThreatResolutionRecord record)
    {
        state.status = ExternalThreatStatus.Resolved;
        ClearSubmittedResponse(state);
        state.resolution = record;
        TimeManager.Instance?.RecordThreatNotice(record.narrative);
        PlayerManager.Instance?.EvaluateFoundingCompletion();
        PlayerManager.Instance?.NotifyFoundingChanged();
        SaveManager.Instance?.AutoSave();
    }

    private static string BuildNarrative(ExternalThreatDefinition definition, CombatPlanType plan,
        ThreatResolutionRecord record, List<NPCRuntime> party)
    {
        string names = string.Join("、", party.Select(item => item.Character.displayName));
        string first = (definition.firstExchangeTemplate ?? "{participants}与敌人第一次交手。")
            .Replace("{participants}", names)
            .Replace("{initiative}", InitiativeName(record.combat.initiativeModifier));
        string battle = (definition.battleTemplate ?? "宗门采取{plan}，最终取得{result}。")
            .Replace("{plan}", PlanName(plan))
            .Replace("{result}", ResultName(record.combat.resultTier));
        if (!record.combat.retreatAttempted) return first + battle;
        string retreat = (definition.retreatTemplate ?? "撤退{retreatResult}。")
            .Replace("{retreatResult}", record.combat.retreatSucceeded ? "成功" : "失败");
        return first + battle + retreat;
    }

    public static string ResultName(CombatResultTier tier)
    {
        switch (tier)
        {
            case CombatResultTier.PerfectVictory: return "完胜";
            case CombatResultTier.Victory: return "胜利";
            case CombatResultTier.CostlyVictory: return "惨胜";
            case CombatResultTier.Failure: return "失败";
            default: return "惨败";
        }
    }

    private static string PlanName(CombatPlanType plan) =>
        plan == CombatPlanType.HeadOn ? "正面迎击" : plan == CombatPlanType.SimpleDefense ? "简单防御" : "退守洞府";

    private static string InitiativeName(float modifier) =>
        modifier > 1f ? "我方取得主动" : modifier < 1f ? "敌方取得主动" : "双方同时察觉";
}
