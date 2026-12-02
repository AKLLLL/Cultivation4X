using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using UnityEngine;
using Cultivation4X.WorldMap;

public static class ConfigValidator
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void ValidateAtStartup()
    {
        ValidateItems();
        ValidateResources();
        ValidateMissions();
        ValidateResourceEffectReferences();
        ValidateWorldTime();
        ValidateDiscipleActions();
        ValidateFunctionalZones();
        ValidateTechniques();
        ValidateFounding();
        ValidateExternalThreats();
    }

    private static void ValidateWorldTime()
    {
        TextAsset file = Resources.Load<TextAsset>(WorldTimeConfigLoader.ResourcePath);
        if (file == null) { Debug.LogError("世界时间配置不存在"); return; }
        try
        {
            WorldTimeConfig config = JsonConvert.DeserializeObject<WorldTimeConfig>(file.text);
            if (config == null || !config.IsValid()) Debug.LogError("世界时间配置无效");
        }
        catch (Exception exception)
        {
            Debug.LogError($"世界时间配置解析失败: {exception.Message}");
        }
    }

    private static void ValidateResources()
    {
        HashSet<string> itemIds = new HashSet<string>();
        foreach (TextAsset file in Resources.LoadAll<TextAsset>("Configs/Items"))
        {
            try
            {
                ItemData item = JsonConvert.DeserializeObject<ItemData>(file.text);
                if (!string.IsNullOrWhiteSpace(item?.itemId)) itemIds.Add(item.itemId);
            }
            catch (Exception) { }
        }
        HashSet<string> nodeIds = new HashSet<string>();
        foreach (ResourceNodeDefinition node in ResourceDefinitionDatabase.Nodes)
        {
            if (node == null || string.IsNullOrWhiteSpace(node.id) || !nodeIds.Add(node.id) ||
                !itemIds.Contains(node.resourceId) || node.baseOutput <= 0 || node.biomeRequirements == null)
                Debug.LogError($"资源节点配置无效: {node?.id}");
        }
        HashSet<string> veinIds = new HashSet<string>();
        foreach (SpiritualVeinDefinition vein in ResourceDefinitionDatabase.Veins)
        {
            if (vein == null || string.IsNullOrWhiteSpace(vein.id) || !veinIds.Add(vein.id) ||
                vein.grade <= 0 || vein.outputMultiplier < 1f || vein.origin != SpiritualVeinOrigin.Natural)
                Debug.LogError($"灵脉配置无效: {vein?.id}");
        }
    }

    private static void ValidateItems()
    {
        HashSet<string> ids = new HashSet<string>();
        foreach (TextAsset file in Resources.LoadAll<TextAsset>("Configs/Items"))
        {
            try
            {
                ItemData item = JsonConvert.DeserializeObject<ItemData>(file.text);
                if (item == null || string.IsNullOrWhiteSpace(item.itemId))
                    Debug.LogError($"物品配置缺少 ID: {file.name}");
                else if (!ids.Add(item.itemId))
                    Debug.LogError($"物品 ID 重复: {item.itemId}");
                else if (item.maxStack <= 0)
                    Debug.LogError($"物品堆叠上限无效: {item.itemId}");
                if (item?.use != null && !item.use.IsValid())
                    Debug.LogError($"物品使用定义无效: {item.itemId}");
            }
            catch (Exception exception) { Debug.LogError($"物品配置解析失败 {file.name}: {exception.Message}"); }
        }
    }

    private static void ValidateMissions()
    {
        HashSet<string> ids = new HashSet<string>();
        foreach (TextAsset file in Resources.LoadAll<TextAsset>("Configs/Missions"))
        {
            try
            {
                MissionData mission = JsonConvert.DeserializeObject<MissionData>(file.text);
                if (mission == null || string.IsNullOrWhiteSpace(mission.id))
                    Debug.LogError($"任务配置缺少 ID: {file.name}");
                else if (!ids.Add(mission.id))
                    Debug.LogError($"任务 ID 重复: {mission.id}");
                else if (mission.needDays <= 0)
                    Debug.LogError($"任务天数无效: {mission.id}");
                else if (mission.requiredCombatPower < 0 || mission.excellentScore < 0)
                    Debug.LogError($"任务能力阈值无效: {mission.id}");
                else if (mission.isFacilityAction != mission.requiresFacility)
                    Debug.LogError($"设施行动必须显式要求已开放功能: {mission.id}");
                else if (((mission.isStoryAction && !(mission.foundingAction == FoundingActionKind.None &&
                           mission.inheritancePreparationReward > 0)) || mission.missionType == MissionType.WorldEvent ||
                          mission.threatMissionKind != ThreatMissionKind.None) &&
                         !mission.isMajorExperience)
                    Debug.LogError($"剧情或外部威胁任务必须标记重大经历: {mission.id}");
            }
            catch (Exception exception) { Debug.LogError($"任务配置解析失败 {file.name}: {exception.Message}"); }
        }
    }

    private static void ValidateResourceEffectReferences()
    {
        try { ValidateResourceEffectReferencesCore(); }
        catch (Exception exception)
        {
            Debug.LogError($"资源效果引用校验无法完成: {exception.Message}");
        }
    }

    private static void ValidateResourceEffectReferencesCore()
    {
        HashSet<string> itemIds = new HashSet<string>(Resources.LoadAll<TextAsset>("Configs/Items")
            .Select(file => JsonConvert.DeserializeObject<ItemData>(file.text)?.itemId)
            .Where(id => !string.IsNullOrWhiteSpace(id)), StringComparer.Ordinal);
        List<MissionData> legacy = Resources.LoadAll<TextAsset>("Configs/Events")
            .Select(file => JsonConvert.DeserializeObject<MissionData>(file.text)).ToList();
        HashSet<string> legacyIds = new HashSet<string>(legacy.Where(data => data != null)
            .Select(data => data.id), StringComparer.Ordinal);
        List<MissionData> missions = Resources.LoadAll<TextAsset>("Configs/Missions")
            .Select(file => JsonConvert.DeserializeObject<MissionData>(file.text)).ToList();
        foreach (string error in ProductionRecipeErrors(missions)) Debug.LogError(error);
        foreach (MissionData mission in missions.Concat(legacy))
            foreach (string error in MissionResourceErrors(mission, itemIds, legacyIds))
                Debug.LogError(error);

        List<EventDefinition> events = new List<EventDefinition>();
        foreach (TextAsset file in Resources.LoadAll<TextAsset>("Configs/CharacterEvents"))
            events.AddRange(file.text.TrimStart().StartsWith("[")
                ? JsonConvert.DeserializeObject<List<EventDefinition>>(file.text) ?? new List<EventDefinition>()
                : new List<EventDefinition> { JsonConvert.DeserializeObject<EventDefinition>(file.text) });
        HashSet<string> eventIds = new HashSet<string>(events.Where(data => data != null).Select(data => data.id));
        foreach (EventDefinition definition in events.Where(data => data != null))
            foreach (EventOptionDefinition option in definition.options ?? new List<EventOptionDefinition>())
                foreach (EventOutcomeDefinition outcome in option.outcomes ?? new List<EventOutcomeDefinition>())
                    foreach (EventEffect effect in outcome.effects ?? new List<EventEffect>())
                    {
                        if (effect == null || !Enum.IsDefined(typeof(EventEffectType), effect.type))
                            Debug.LogError($"事件效果类型无效: {definition.id}/{option.id}");
                        else if ((effect.type == EventEffectType.AddItem || effect.type == EventEffectType.RemoveItem) &&
                            (effect.amount <= 0 || !itemIds.Contains(effect.value)))
                            Debug.LogError($"事件物品效果引用或数量无效: {definition.id}/{option.id}/{effect.value}");
                        else if (effect.type == EventEffectType.ScheduleEvent && !eventIds.Contains(effect.value))
                            Debug.LogError($"后续事件引用不存在: {definition.id}/{effect.value}");
                    }
    }

    private static List<string> ProductionRecipeErrors(IEnumerable<MissionData> missions)
    {
        List<string> errors = new List<string>();
        Dictionary<string, MissionData> definitions = new Dictionary<string, MissionData>(StringComparer.Ordinal);
        foreach (MissionData mission in missions ?? Enumerable.Empty<MissionData>())
            if (!string.IsNullOrWhiteSpace(mission?.id) && !definitions.ContainsKey(mission.id))
                definitions.Add(mission.id, mission);
        foreach (MissionData recipe in definitions.Values)
        {
            if (string.IsNullOrWhiteSpace(recipe.replacesRecipeId)) continue;
            if (recipe.id == recipe.replacesRecipeId)
            { errors.Add($"配方不能替代自身: {recipe.id}"); continue; }
            if (!definitions.TryGetValue(recipe.replacesRecipeId, out MissionData replaced))
            { errors.Add($"被替代配方不存在: {recipe.id}/{recipe.replacesRecipeId}"); continue; }
            if (!ProductionCatalog.IsRecipe(recipe) || !ProductionCatalog.IsRecipe(replaced) ||
                recipe.requiredFacility != replaced.requiredFacility)
                errors.Add($"配方替代必须属于同一生产设施: {recipe.id}/{replaced.id}");
            HashSet<string> outputs = new HashSet<string>((recipe.itemRewards ?? new List<ItemReward>())
                .Where(item => item != null).Select(item => item.itemId), StringComparer.Ordinal);
            if (!outputs.SetEquals((replaced.itemRewards ?? new List<ItemReward>())
                    .Where(item => item != null).Select(item => item.itemId)))
                errors.Add($"配方替代产物用途不一致: {recipe.id}/{replaced.id}");
            HashSet<string> visited = new HashSet<string>(StringComparer.Ordinal) { recipe.id };
            MissionData current = recipe;
            while (!string.IsNullOrWhiteSpace(current.replacesRecipeId) &&
                definitions.TryGetValue(current.replacesRecipeId, out current))
                if (!visited.Add(current.id))
                { errors.Add($"配方替代存在循环: {recipe.id}"); break; }
        }
        return errors;
    }

    private static List<string> MissionResourceErrors(MissionData mission,
        HashSet<string> itemIds, HashSet<string> legacyEventIds)
    {
        List<string> errors = new List<string>();
        if (mission == null) { errors.Add("任务配置为空"); return errors; }
        if (mission.inheritancePreparationReward < 0)
            errors.Add($"任务传承整理奖励不能为负数: {mission.id}");
        foreach (List<ItemReward> batch in new[] { mission.itemCosts, mission.itemRewards })
        {
            Dictionary<string, long> totals = new Dictionary<string, long>();
            foreach (ItemReward item in batch ?? new List<ItemReward>())
            {
                if (item == null || item.count <= 0 || !itemIds.Contains(item.itemId))
                { errors.Add($"任务物品引用或数量无效: {mission.id}/{item?.itemId}"); continue; }
                totals.TryGetValue(item.itemId, out long current);
                totals[item.itemId] = current + item.count;
                if (totals[item.itemId] > int.MaxValue)
                    errors.Add($"任务物品数量合计溢出: {mission.id}/{item.itemId}");
            }
        }
        foreach (MissionNodeData node in mission.nodes ?? new List<MissionNodeData>())
            foreach (MissionOptionData option in node?.options ?? new List<MissionOptionData>())
                foreach (MissionEffectData effect in option?.effects ?? new List<MissionEffectData>())
                {
                    if (effect == null) { errors.Add($"任务节点效果为空: {mission.id}"); continue; }
                    switch (effect.type)
                    {
                        case "None": break;
                        case "AddItem":
                        case "RemoveItem":
                            if (effect.count <= 0 || !itemIds.Contains(effect.itemId))
                                errors.Add($"任务节点物品引用或数量无效: {mission.id}/{effect.itemId}");
                            break;
                        case "Delay": break; // 既有节点使用有符号工期变化；0表示不改变工期。
                        case "Injury":
                            if (effect.value <= 0) errors.Add($"任务节点天数无效: {mission.id}");
                            break;
                        case "TriggerEvent":
                            if (!legacyEventIds.Contains(effect.eventId))
                                errors.Add($"任务节点事件引用不存在: {mission.id}/{effect.eventId}");
                            break;
                        default: errors.Add($"任务节点效果不支持: {mission.id}/{effect.type}"); break;
                    }
                }
        return errors;
    }

    private static void ValidateFounding()
    {
        TextAsset catalogFile = Resources.Load<TextAsset>(FoundingRules.CatalogResourcePath);
        if (catalogFile == null) { Debug.LogError("立宗目录配置不存在"); return; }
        try
        {
            FoundingCatalogData catalog = JsonConvert.DeserializeObject<FoundingCatalogData>(catalogFile.text);
            if (catalog == null || catalog.techniqueOptions == null || catalog.techniqueOptions.Count != 3)
            { Debug.LogError("立宗配置必须包含三种传承"); return; }
            if (catalog.surnames == null || catalog.givenNames == null || catalog.surnames.Count * catalog.givenNames.Count < 10)
                Debug.LogError("立宗候选姓名组合不足10个");
            if (catalog.features?.Count(feature => feature?.id == FoundingRules.HerbApprenticeFeature) != 1)
                Debug.LogError("立宗配置须包含一个药童出身定义");

            HashSet<string> missionIds = new HashSet<string>();
            foreach (TextAsset file in Resources.LoadAll<TextAsset>("Configs/Missions"))
            {
                MissionData mission = JsonConvert.DeserializeObject<MissionData>(file.text);
                if (!string.IsNullOrWhiteSpace(mission?.id)) missionIds.Add(mission.id);
            }
            HashSet<string> eventIds = new HashSet<string>();
            foreach (TextAsset file in Resources.LoadAll<TextAsset>("Configs/CharacterEvents"))
            {
                List<EventDefinition> definitions = file.text.TrimStart().StartsWith("[")
                    ? JsonConvert.DeserializeObject<List<EventDefinition>>(file.text)
                    : new List<EventDefinition> { JsonConvert.DeserializeObject<EventDefinition>(file.text) };
                foreach (EventDefinition definition in definitions ?? new List<EventDefinition>())
                    if (!string.IsNullOrWhiteSpace(definition?.id)) eventIds.Add(definition.id);
            }
            foreach (FoundingTechniqueOption option in catalog.techniqueOptions)
            {
                if (option == null || TechniqueRules.Get(option.techniqueId) == null)
                { Debug.LogError("立宗传承引用无效"); continue; }
                if (!missionIds.Contains(option.buildMissionId)) Debug.LogError($"路线建设任务不存在: {option.buildMissionId}");
                if (!missionIds.Contains(option.actionMissionId)) Debug.LogError($"路线行动不存在: {option.actionMissionId}");
                if (!eventIds.Contains(option.milestoneEventId)) Debug.LogError($"传承事件不存在: {option.milestoneEventId}");
            }
        }
        catch (Exception exception)
        {
            Debug.LogError($"立宗配置解析失败: {exception.Message}");
        }
    }

    private static void ValidateDiscipleActions()
    {
        DiscipleAIConfig config = DiscipleAIConfigLoader.Load();
        HashSet<string> supported = new HashSet<string>
        {
            SectDutyEffectIds.OpenHerbLand,
            SectDutyEffectIds.PlantHerbs,
            SectDutyEffectIds.TransplantNinglu,
            SectDutyEffectIds.CareHerbs,
            SectDutyEffectIds.HarvestHerbs,
            SectDutyEffectIds.GeneralMaintenance
        };
        List<ActionDefinition> duties = config.Actions.Where(action =>
            action?.executionKind == ActionExecutionKind.SectDuty).ToList();
        if (duties.Count != supported.Count || duties.Any(action =>
                string.IsNullOrWhiteSpace(action.sectDutyEffectId) ||
                !supported.Contains(action.sectDutyEffectId)) ||
            duties.GroupBy(action => action.sectDutyEffectId).Any(group => group.Count() != 1))
            Debug.LogError("宗务行为配置必须完整且每种效果只有一个定义");
    }

    private static void ValidateFunctionalZones()
    {
        try
        {
            HashSet<string> ids = new HashSet<string>(StringComparer.Ordinal);
            HashSet<string> items = new HashSet<string>(Resources.LoadAll<TextAsset>("Configs/Items")
                .Select(file => JsonConvert.DeserializeObject<ItemData>(file.text)?.itemId)
                .Where(id => !string.IsNullOrWhiteSpace(id)), StringComparer.Ordinal);
            HashSet<string> effects = new HashSet<string>(DiscipleAIConfigLoader.Load().Actions
                .Where(action => action?.executionKind == ActionExecutionKind.SectDuty)
                .Select(action => action.sectDutyEffectId), StringComparer.Ordinal);
            foreach (TextAsset file in Resources.LoadAll<TextAsset>(SectFunctionalZoneCatalog.ResourcePath))
            {
                SectFunctionalZoneDefinition definition = JsonConvert.DeserializeObject<SectFunctionalZoneDefinition>(file.text);
                if (definition == null) { Debug.LogError($"功能区定义为空: {file.name}"); continue; }
                if (!definition.IsValid(out string reason))
                    Debug.LogError($"功能区定义无效: {file.name}/{reason}");
                if (!ids.Add(definition.id ?? string.Empty)) Debug.LogError($"功能区定义ID重复: {definition.id}");
                foreach (string error in FunctionalZoneReferenceErrors(definition, items, effects)) Debug.LogError(error);
            }
            if (!ids.Contains(SectFunctionalZoneCatalog.DefaultDefinitionId)) Debug.LogError("缺少默认青灵草功能区定义");
            if (!ids.Contains(SectFunctionalZoneRules.NingluZoneId)) Debug.LogError("缺少开局凝露草药圃定义");
        }
        catch (Exception exception) { Debug.LogError($"功能区定义校验失败: {exception.Message}"); }
    }

    private static List<string> FunctionalZoneReferenceErrors(SectFunctionalZoneDefinition definition,
        HashSet<string> itemIds, HashSet<string> effectIds)
    {
        List<string> errors = new List<string>();
        if (definition == null) { errors.Add("功能区定义为空"); return errors; }
        if (!itemIds.Contains(definition.outputItemId)) errors.Add($"功能区产物不存在: {definition.id}/{definition.outputItemId}");
        if (definition.id == SectFunctionalZoneRules.NingluZoneId && definition.outputItemId != NingluStock.ItemId)
            errors.Add("凝露草药圃的产物必须与开局用药一致");
        foreach (string effect in new[] { definition.plannedEffectId, definition.developingEffectId,
                     definition.careEffectId, definition.harvestEffectId })
            if (!effectIds.Contains(effect)) errors.Add($"功能区宗务行为不存在: {definition.id}/{effect}");
        return errors;
    }

    private static void ValidateTechniques()
    {
        HashSet<string> ids = new HashSet<string>();
        foreach (TechniqueDefinition technique in TechniqueRules.Catalog.techniques ?? new List<TechniqueDefinition>())
        {
            if (technique == null || string.IsNullOrWhiteSpace(technique.id) || !ids.Add(technique.id) ||
                technique.tags == null || technique.tags.Count == 0 || technique.elements == null)
            { Debug.LogError($"功法配置无效: {technique?.id}"); continue; }
            float total = technique.elements.metal + technique.elements.wood + technique.elements.water +
                technique.elements.fire + technique.elements.earth;
            if (Math.Abs(total - 1f) > 0.0001f || technique.absorptionMultiplier < 0.9f ||
                technique.absorptionMultiplier > 1.1f || technique.refiningMultiplier < 0.9f ||
                technique.refiningMultiplier > 1.1f || Math.Abs(technique.stabilityModifier) > 0.05f)
                Debug.LogError($"功法倍率或五行画像无效: {technique.id}");
        }
    }

    private static void ValidateExternalThreats()
    {
        Dictionary<string, MissionData> missions = new Dictionary<string, MissionData>();
        foreach (TextAsset file in Resources.LoadAll<TextAsset>("Configs/Missions"))
        {
            try
            {
                MissionData mission = JsonConvert.DeserializeObject<MissionData>(file.text);
                if (!string.IsNullOrWhiteSpace(mission?.id)) missions[mission.id] = mission;
            }
            catch (Exception) { }
        }

        HashSet<string> eventIds = new HashSet<string>();
        foreach (TextAsset file in Resources.LoadAll<TextAsset>("Configs/CharacterEvents"))
        {
            try
            {
                List<EventDefinition> loaded = file.text.TrimStart().StartsWith("[")
                    ? JsonConvert.DeserializeObject<List<EventDefinition>>(file.text)
                    : new List<EventDefinition> { JsonConvert.DeserializeObject<EventDefinition>(file.text) };
                foreach (EventDefinition definition in loaded ?? new List<EventDefinition>())
                    if (!string.IsNullOrWhiteSpace(definition?.id)) eventIds.Add(definition.id);
            }
            catch (Exception) { }
        }

        HashSet<string> threatIds = new HashSet<string>();
        foreach (TextAsset file in Resources.LoadAll<TextAsset>("Configs/ExternalThreats"))
        {
            try
            {
                ExternalThreatDefinition threat = JsonConvert.DeserializeObject<ExternalThreatDefinition>(file.text);
                if (!ExternalThreatRules.ValidateDefinition(threat, out string reason))
                { Debug.LogError($"外部威胁配置无效 {file.name}: {reason}"); continue; }
                if (!threatIds.Add(threat.id)) Debug.LogError($"外部威胁 ID 重复: {threat.id}");
                if (!missions.TryGetValue(threat.investigationMissionId, out MissionData mission) ||
                    mission.threatMissionKind != ThreatMissionKind.Investigation || mission.needDays != 2)
                    Debug.LogError($"外部威胁调查任务配置不匹配: {threat.id} / {threat.investigationMissionId}");
                if (!eventIds.Contains(threat.discoveredEventId))
                    Debug.LogError($"外部威胁发现事件不存在: {threat.id} / {threat.discoveredEventId}");
                if (threat.targetVillageId != "qingshi_village")
                    Debug.LogError($"外部威胁目标村庄无效: {threat.id} / {threat.targetVillageId}");
                if (threat.defenseMaterialCost != 3)
                    Debug.LogError($"外部威胁防御成本必须为3: {threat.id}");
            }
            catch (Exception exception)
            {
                Debug.LogError($"外部威胁配置解析失败 {file.name}: {exception.Message}");
            }
        }
        if (!threatIds.Contains(ExternalThreatRules.QingshiThreatId))
            Debug.LogError($"首次青石村威胁配置不存在: {ExternalThreatRules.QingshiThreatId}");
    }
}
