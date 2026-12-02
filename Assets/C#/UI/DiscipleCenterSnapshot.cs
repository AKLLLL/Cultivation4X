using System;
using System.Collections.Generic;
using System.Linq;

public sealed class DiscipleCenterContext : IUIWindowContext
{
    public string CharacterId { get; }

    public DiscipleCenterContext(string characterId)
    {
        CharacterId = characterId;
    }
}

public sealed class DiscipleListItemSnapshot
{
    public string characterId;
    public string name;
    public string realm;
    public string state;
    public string activity;
    public float naqiProgress;
}

public sealed class DiscipleHistoryItemSnapshot
{
    public string type;
    public string heading;
    public string body;
    public bool isMajor;
}

public sealed class DiscipleItemUseSnapshot
{
    public string itemId;
    public string name;
    public int count;
    public string preview;
    public string reason;
    public bool canUse;
    internal List<int> trainingDates;
    internal int bookedTrainingDay;
}

public sealed class DiscipleCenterSnapshot
{
    public readonly List<DiscipleListItemSnapshot> disciples = new List<DiscipleListItemSnapshot>();
    public string selectedCharacterId;
    public string name;
    public string realm;
    public string state;
    public string health;
    public int age;
    public int mentalState;
    public float currentAura;
    public float auraCapacity;
    public float auraControl;
    public float fatigue;
    public float naqiProgress;
    public float techniqueUnderstanding;
    public string mainTechniqueName;
    public string techniqueStage;
    public string overview;
    public string abilities;
    public string relationships;
    public string history;
    public string growth;
    public string growthPeriodLabel;
    public int growthMonthIndex;
    public bool canShowPreviousGrowth;
    public bool canShowNextGrowth;
    public string observation;
    public string currentAction;
    public string currentPlan;
    public string nextPlan;
    public readonly List<DiscipleHistoryItemSnapshot> historyItems = new List<DiscipleHistoryItemSnapshot>();
    public readonly List<DiscipleItemUseSnapshot> usableItems = new List<DiscipleItemUseSnapshot>();
    public string itemUseFeedback;

    public bool HasSelection => !string.IsNullOrWhiteSpace(selectedCharacterId);
}

public static class DiscipleCenterSnapshotBuilder
{
    public static DiscipleCenterSnapshot Build(string selectedCharacterId = null, int? growthMonthIndex = null)
    {
        IReadOnlyList<NPCRuntime> roster = NPCManager.Instance?.GetAllNPC();
        int day = TimeManager.Instance?.ActiveDay ?? 1;
        return Build(roster, selectedCharacterId, day, growthMonthIndex);
    }

    public static DiscipleCenterSnapshot Build(IReadOnlyList<NPCRuntime> roster,
        string selectedCharacterId, int day, int? growthMonthIndex = null)
    {
        DiscipleCenterSnapshot snapshot = new DiscipleCenterSnapshot();
        List<NPCRuntime> living = (roster ?? Array.Empty<NPCRuntime>())
            .Where(item => item?.Character?.IsAlive == true)
            .OrderBy(item => DisplayName(item), StringComparer.Ordinal)
            .ToList();

        foreach (NPCRuntime npc in living)
        {
            DiscipleCurrentState current = DiscipleCurrentStateBuilder.Build(npc);
            snapshot.disciples.Add(new DiscipleListItemSnapshot
            {
                characterId = npc.CharacterId,
                name = DisplayName(npc),
                realm = $"{Realm(npc)} · 战力 {npc.CombatPower}（修炼+{CharacterCapabilityRules.CalculateCultivationCombatPower(npc)}）",
                state = State(npc.State),
                activity = current == null ? "自由 · 自由活动" :
                    $"{DiscipleCurrentStateBuilder.ActivityName(current.actualActivity)} · {current.currentActionDisplayName}",
                naqiProgress = npc.Character.naqiProgress
            });
        }

        NPCRuntime selected = living.FirstOrDefault(item => item.CharacterId == selectedCharacterId)
                              ?? living.FirstOrDefault();
        if (selected == null) return snapshot;

        CharacterState character = selected.Character;
        snapshot.selectedCharacterId = selected.CharacterId;
        snapshot.name = DisplayName(selected);
        snapshot.realm = Realm(selected);
        snapshot.state = State(selected.State);
        snapshot.health = Health(selected.Health);
        snapshot.age = character.age;
        snapshot.mentalState = character.mentalState;
        snapshot.currentAura = character.currentAura;
        snapshot.auraCapacity = DailyCultivationSimulator.AuraCapacity(selected);
        snapshot.auraControl = character.auraControl;
        snapshot.fatigue = character.fatigue;
        snapshot.naqiProgress = character.naqiProgress;
        snapshot.techniqueUnderstanding = TechniqueRules.MainUnderstanding(character);
        TechniqueDefinition mainTechnique = TechniqueRules.MainTechnique(character);
        snapshot.mainTechniqueName = mainTechnique?.name ?? "未修习";
        snapshot.techniqueStage = mainTechnique == null
            ? "未修习"
            : TechniqueRules.PersonalStageName(TechniqueRules.PersonalStage(snapshot.techniqueUnderstanding));
        snapshot.overview = BuildOverview(selected);
        snapshot.abilities = BuildAbilities(selected);
        snapshot.relationships = BuildRelationships(character.relationships);
        snapshot.historyItems.AddRange(BuildHistory(character.lifeRecords));
        snapshot.history = snapshot.historyItems.Count == 0 ? "暂无关键经历。" :
            string.Join("\n\n", snapshot.historyItems.Select(item => $"{item.heading}\n{item.body}"));
        BuildGrowth(snapshot, character, growthMonthIndex);
        BuildObservation(selected, day, out snapshot.currentAction, out snapshot.currentPlan,
            out snapshot.nextPlan);
        snapshot.observation = $"{snapshot.currentAction}\n\n{snapshot.currentPlan}\n\n{snapshot.nextPlan}";
        BuildUsableItems(snapshot, character, day);
        return snapshot;
    }

    private static void BuildUsableItems(DiscipleCenterSnapshot snapshot, CharacterState character, int day)
    {
        WarehouseData warehouse = WarehouseManager.Instance?.GetWarehouseData();
        foreach (ItemStack stack in (warehouse?.items ?? new List<ItemStack>()).OrderBy(item => item.itemId, StringComparer.Ordinal))
        {
            ItemData item = ItemDatabase.FindDefinition(stack.itemId);
            if (stack.itemId == NingluStock.ItemId && stack.count > 0)
            {
                var dates = NingluTrainingRules.TrainingDates(character.characterId, day);
                int booked = character.ningluTrainingDay;
                int available = NingluStock.Available;
                string reason = null;
                if (booked == 0 && available <= 0) reason = "库存已安排给其他弟子或药圃";
                else if (booked == 0 && dates.Count == 0) reason = "请先在月计划给这名弟子排一个修炼日";
                snapshot.usableItems.Add(new DiscipleItemUseSnapshot
                {
                    itemId = stack.itemId, name = item?.itemName ?? "凝露草", count = stack.count,
                    preview = booked > 0 ? $"已安排于{GameCalendarRules.FromActiveDay(booked, 0f).DateLabel}服用 1 株" :
                        $"可安排 {available} 株 · 在选定修炼日服用，当次纳气 +50%",
                    reason = reason, canUse = reason == null, trainingDates = dates, bookedTrainingDay = booked
                });
                continue;
            }
            if (stack.count <= 0 || item?.use == null) continue;
            ItemUsePreview preview = ItemUseService.Query(stack.itemId, snapshot.selectedCharacterId);
            snapshot.usableItems.Add(new DiscipleItemUseSnapshot
            {
                itemId = stack.itemId, name = item.itemName, count = stack.count,
                preview = preview.Summary, reason = preview.Reason, canUse = preview.CanUse
            });
        }
    }

    private static void BuildGrowth(DiscipleCenterSnapshot snapshot, CharacterState character,
        int? requestedMonthIndex)
    {
        PlayerData player = PlayerManager.Instance?.playerData;
        GrowthFeedbackRules.Normalize(player);
        SectGrowthFeedbackState feedback = player?.growthFeedback;
        int currentMonth = feedback?.activeMonthIndex ?? MonthlyPlanRules.MonthIndex(TimeManager.Instance?.ActiveDay ?? 1);
        List<int> available = (feedback?.reports ?? new List<SectMonthlyReport>())
            .Select(item => item.monthIndex).Append(currentMonth).Distinct().OrderBy(item => item).ToList();
        int month = requestedMonthIndex.HasValue && available.Contains(requestedMonthIndex.Value)
            ? requestedMonthIndex.Value : currentMonth;
        DiscipleMonthlyStats stats = month == currentMonth
            ? feedback?.currentStats?.FirstOrDefault(item => item.discipleId == character.characterId)
            : feedback?.reports?.FirstOrDefault(item => item.monthIndex == month)?.disciples?
                .FirstOrDefault(item => item.discipleId == character.characterId);
        snapshot.growthMonthIndex = month;
        int availableIndex = available.IndexOf(month);
        snapshot.canShowPreviousGrowth = availableIndex > 0;
        snapshot.canShowNextGrowth = availableIndex >= 0 && availableIndex < available.Count - 1;
        GameDateTime date = GameCalendarRules.FromActiveDay((month - 1) * GameCalendarRules.DaysPerMonth + 1, 0f);
        snapshot.growthPeriodLabel = month == currentMonth
            ? $"第{date.year}年·第{date.month}月（本月已结算）"
            : $"第{date.year}年·第{date.month}月";
        snapshot.growth = GrowthText(stats);
    }

    private static string GrowthText(DiscipleMonthlyStats stats)
    {
        if (stats == null || stats.settledDays <= 0) return "本月尚无已结算成长记录。";
        string actions = stats.actionCounts == null || stats.actionCounts.Count == 0 ? "无" :
            string.Join("\n", stats.actionCounts.OrderByDescending(item => item.count)
                .ThenBy(item => item.actionId, StringComparer.Ordinal).Take(5)
                .Select(item => $"{item.displayName ?? item.actionId} ×{item.count}"));
        int occupied = stats.missionDays + stats.recoveryDays + stats.threatResponseDays;
        string evidence = $"安排修炼 {stats.plannedTrainingDays} 日，实际完成 {stats.actualTrainingDays} 日" +
            (occupied > 0 ? $"；任务、应战或休养占用 {occupied} 日" : "；未记录任务、应战或休养占用") + "。";
        return $"计划日数\n修炼 {stats.plannedTrainingDays}　宗务 {stats.plannedSectDutyDays}　自由 {stats.plannedFreeDays}\n\n" +
               $"实际日数\n修炼 {stats.actualTrainingDays}　宗务 {stats.actualSectDutyDays}　自由 {stats.actualFreeDays}　" +
               $"任务 {stats.missionDays}　应战 {stats.threatResponseDays}　休养 {stats.recoveryDays}\n\n" +
               $"累计成长\n纳气 +{stats.naqiGain:0.0}%　灵气控制 +{stats.auraControlGain:0.0}　" +
               $"功法理解 +{stats.techniqueProgressGain:0.0}　疲劳峰值 {stats.maxFatigue:0.0}\n\n" +
               $"主要行动\n{actions}\n\n结算证据\n{evidence}";
    }

    private static string BuildOverview(NPCRuntime npc)
    {
        CharacterState state = npc.Character;
        TechniqueDefinition technique = TechniqueRules.MainTechnique(state);
        float understanding = TechniqueRules.MainUnderstanding(state);
        return $"身份：宗门弟子\n年龄：{state.age}\n健康：{Health(state.health)}\n" +
               $"心境：{state.mentalState} / {DiscipleMentalStateRules.MaxMentalState}\n" +
               $"当前灵气：{state.currentAura:0.0} / {DailyCultivationSimulator.AuraCapacity(npc):0.0}\n" +
               $"纳气进度：{state.naqiProgress:0.0}%\n灵气控制：{state.auraControl:0.0}\n疲劳：{state.fatigue:0.0}\n" +
               $"灵根：{FoundingRules.SpiritRootName(state.spiritRoot?.quality ?? SpiritRootQuality.Medium)}\n" +
               $"五行：金{state.spiritRoot.gold:P0} 木{state.spiritRoot.wood:P0} 水{state.spiritRoot.water:P0} 火{state.spiritRoot.fire:P0} 土{state.spiritRoot.earth:P0}\n" +
               $"当前主修：{technique?.name ?? "未选择"}\n个人理解：{understanding:0.0}%（{TechniqueRules.PersonalStageName(TechniqueRules.PersonalStage(understanding))}）";
    }

    private static string BuildAbilities(NPCRuntime npc)
    {
        SplitTraits(npc.Character.traitIds, out string personality, out string experiences);
        FoundingFeatureDefinition feature = FoundingRules.GetFeature(npc.Character.initialFeatureId);
        string featureText = feature == null ? "无" : $"{feature.name}：{feature.description}";
        return $"力量：{npc.Attack}\n敏捷：{npc.Agility}\n根骨：{npc.Physique}\n悟性：{npc.Comprehension}\n" +
               $"战斗悟性：{npc.CombatComprehension}\n战斗经验：{npc.CombatExperience}\n总战力：{npc.CombatPower}\n" +
               $"其中修炼贡献：{CharacterCapabilityRules.CalculateCultivationCombatPower(npc)}\n" +
               $"灵根：{FoundingRules.SpiritRootName(npc.SpiritRootQuality)}\n\n性格：{personality}\n初始特点：{featureText}\n经历特质：{experiences}";
    }

    private static string BuildRelationships(IEnumerable<RelationshipRecord> relationships)
    {
        List<string> rows = new List<string>();
        foreach (RelationshipRecord relationship in relationships ?? Enumerable.Empty<RelationshipRecord>())
        {
            if (relationship == null) continue;
            NPCRuntime target = NPCManager.Instance?.GetRuntime(relationship.targetCharacterId);
            string targetName = target == null ? relationship.targetCharacterId : DisplayName(target);
            if (string.IsNullOrWhiteSpace(targetName)) targetName = "失效角色";
            rows.Add($"{Relationship(relationship.tag)}：{targetName}（第 {relationship.createdDay} 天）");
        }
        return rows.Count == 0 ? "暂无人际关系。" : string.Join("\n", rows);
    }

    private static List<DiscipleHistoryItemSnapshot> BuildHistory(IEnumerable<LifeRecord> records)
    {
        return (records ?? Enumerable.Empty<LifeRecord>())
            .Where(item => item != null && item.importance != ExperienceImportance.Internal)
            .Select((item, index) => new { item, index })
            .OrderByDescending(pair => pair.item.day)
            .ThenByDescending(pair => pair.index)
            .Select(pair => new DiscipleHistoryItemSnapshot
            {
                type = LifeCategory(pair.item.category),
                heading = $"{ExperienceDate(pair.item.day)} · {(pair.item.importance == ExperienceImportance.Major ? "重要" : "经历")}" +
                          $" · {LifeCategory(pair.item.category)}",
                body = string.IsNullOrWhiteSpace(ExperienceRecordRules.Format(pair.item))
                    ? "无详细记录" : ExperienceRecordRules.Format(pair.item),
                isMajor = pair.item.importance == ExperienceImportance.Major
            })
            .ToList();
    }

    private static string ExperienceDate(int worldDay)
    {
        if (worldDay <= 0) return "立宗前";
        GameDateTime date = GameCalendarRules.FromActiveDay(worldDay, 0f);
        return $"第{date.year}年·第{date.month}月·{ChineseDay(date.day)}";
    }

    private static string ChineseDay(int day)
    {
        string[] digits = { "零", "一", "二", "三", "四", "五", "六", "七", "八", "九" };
        if (day <= 0) return "月初";
        if (day < 10) return $"初{digits[day]}";
        if (day == 10) return "初十";
        if (day < 20) return $"十{digits[day - 10]}";
        if (day == 20) return "二十";
        if (day < 30) return $"二十{digits[day - 20]}";
        return "三十";
    }

    private static void BuildObservation(NPCRuntime npc, int day, out string currentAction,
        out string currentPlan, out string nextPlan)
    {
        DiscipleCurrentState current = DiscipleCurrentStateBuilder.Build(npc);
        currentAction = current == null ? "暂无当前行动" :
            $"今日计划：{ActivityName(current.scheduledActivity)}\n" +
            $"当前实际行动：{DiscipleCurrentStateBuilder.ActivityName(current.actualActivity)} · {current.currentActionDisplayName}";
        MonthlyPlanTemplate template = MonthlyPlanRules.GetTemplateFor(npc.CharacterId);
        currentPlan = template == null ? "未绑定计划（全部自由）" : $"{template.name}\n{Plan(template)}";
        nextPlan = $"明日安排\n{ActivityName(MonthlyPlanRules.ActivityFor(npc, day + 1))}";
    }

    private static string Plan(MonthlyPlanTemplate plan)
    {
        if (plan == null) return "尚未制定（全部自由）";
        MonthlyPlanRules.Normalize(plan);
        return $"修炼 {plan.days.Count(item => item == MonthlyActivityType.Training)}日 / " +
               $"宗务 {plan.days.Count(item => item == MonthlyActivityType.SectDuty)}日 / " +
               $"自由 {plan.days.Count(item => item == MonthlyActivityType.Free)}日";
    }

    private static string ActivityName(MonthlyActivityType activity)
    {
        switch (activity)
        {
            case MonthlyActivityType.Training: return "修炼";
            case MonthlyActivityType.SectDuty: return "宗门事务";
            default: return "自由活动";
        }
    }

    private static void SplitTraits(IEnumerable<string> traitIds, out string personality, out string experiences)
    {
        List<string> personalityNames = new List<string>();
        List<string> experienceNames = new List<string>();
        foreach (string id in traitIds ?? Enumerable.Empty<string>())
        {
            TraitDefinition definition = TraitDatabase.Instance?.Get(id);
            string name = definition == null || string.IsNullOrWhiteSpace(definition.displayName)
                ? id : definition.displayName;
            if (definition != null && definition.isExperience) experienceNames.Add(name);
            else personalityNames.Add(name);
        }
        personality = personalityNames.Count == 0 ? "无" : string.Join("、", personalityNames);
        experiences = experienceNames.Count == 0 ? "无" : string.Join("、", experienceNames);
    }

    private static string DisplayName(NPCRuntime npc) =>
        string.IsNullOrWhiteSpace(npc?.Character?.displayName) ? npc?.Data?.npcName ?? "无名弟子" : npc.Character.displayName;

    private static string Realm(NPCRuntime npc)
    {
        switch (npc.Realm)
        {
            case CultivationRealm.Mortal: return "凡人";
            case CultivationRealm.QiRefining: return $"炼气{npc.RealmLayer}层";
            case CultivationRealm.Foundation: return "筑基";
            case CultivationRealm.GoldenCore: return "金丹";
            default: return npc.Realm.ToString();
        }
    }

    private static string State(NPCState state)
    {
        switch (state)
        {
            case NPCState.Idle: return "空闲";
            case NPCState.Busy: return "忙碌";
            case NPCState.Injured: return "养伤";
            case NPCState.ClosedDoor: return "闭关";
            case NPCState.Traveling: return "外出";
            default: return state.ToString();
        }
    }

    private static string Health(HealthState health)
    {
        switch (health)
        {
            case HealthState.Healthy: return "健康";
            case HealthState.LightInjury: return "轻伤";
            case HealthState.HeavyInjury: return "重伤";
            case HealthState.SeriousInjury: return "重度伤势";
            case HealthState.PermanentTrauma: return "永久创伤";
            case HealthState.Dead: return "死亡";
            default: return health.ToString();
        }
    }

    private static string Relationship(RelationshipTag tag)
    {
        switch (tag)
        {
            case RelationshipTag.MasterApprentice: return "师徒";
            case RelationshipTag.Friend: return "好友";
            case RelationshipTag.Rival: return "仇敌";
            case RelationshipTag.LifeSaver: return "救命恩人";
            default: return tag.ToString();
        }
    }

    private static string LifeCategory(string category)
    {
        switch (category)
        {
            case "Mission": return "任务";
            case "Decision": return "决策";
            case "Event": return "事件";
            case "Relationship": return "关系";
            case "Technique": return "功法";
            case "Cultivation": return "修炼";
            case "Plan": return "计划";
            case "Fatigue": return "状态";
            case "Department": return "部门";
            case "Breakthrough": return "突破";
            case "Injury": return "受伤";
            case "Death": return "生死";
            case "Recruit": return "入门";
            default: return string.IsNullOrWhiteSpace(category) ? "经历" : category;
        }
    }
}
