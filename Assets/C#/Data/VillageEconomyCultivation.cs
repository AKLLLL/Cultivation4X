using System;
using System.Collections.Generic;
using System.Linq;

public static partial class VillageEconomyRules
{
    public const string AttackGuId = "gu_edge";
    public const string DefenseGuId = "gu_shell";
    private static readonly string[] BattleTraits =
        { "village_bold", "village_steady", "village_striker", "village_sentinel", "village_hunter", "village_bulwark" };

    public static int TalentTier(CharacterState actor) => 1 + (int)(actor?.spiritRoot?.quality ?? SpiritRootQuality.Mixed);
    public static int TraitLimit(CharacterState actor) => TalentTier(actor);
    public static int GuLimit(CharacterState actor) => TalentTier(actor);
    public static int BattleLevel(CharacterState actor) => 1 + Math.Max(0, actor.combatExperience) / 12;
    public static int AttackBonus(CharacterState actor) =>
        CountBattleTraits(actor, 0) * 2 + (actor?.bondedGu?.Count(id => id == AttackGuId) ?? 0) * 3;
    public static int DefenseBonus(CharacterState actor) =>
        CountBattleTraits(actor, 1) * 2 + (actor?.bondedGu?.Count(id => id == DefenseGuId) ?? 0) * 3;

    private static int CountBattleTraits(CharacterState actor, int parity) =>
        actor?.traitIds?.Count(id => Array.IndexOf(BattleTraits, id) >= 0 &&
            Array.IndexOf(BattleTraits, id) % 2 == parity) ?? 0;

    public static void GainBattleExperience(CharacterState actor, int baseXp, int seed)
    {
        if (actor == null || !actor.IsAlive || actor.realm == CultivationRealm.Mortal || baseXp <= 0) return;
        int oldLevel = BattleLevel(actor);
        long gain = ((long)baseXp * (100 + 25 * (TalentTier(actor) - 1)) + 99) / 100;
        actor.combatExperience = (int)Math.Min(int.MaxValue, actor.combatExperience + gain);
        int earnedLevels = BattleLevel(actor) - oldLevel;
        var available = BattleTraits.Where(id => !actor.HasTrait(id)).ToList();
        int capacity = TraitLimit(actor) - (BattleTraits.Length - available.Count);
        var random = new Random(unchecked(seed * 397 ^ StableIdHash(actor.characterId) ^ oldLevel));
        for (int i = 0; i < Math.Min(earnedLevels, capacity) && available.Count > 0; i++)
        {
            int chosen = random.Next(available.Count);
            actor.AddTrait(available[chosen]);
            available.RemoveAt(chosen);
        }
    }

    private static int StableIdHash(string text)
    {
        int hash = 17;
        foreach (char c in text ?? "") hash = unchecked(hash * 31 + c);
        return hash;
    }

    public static bool TryBindGu(CharacterState actor, WarehouseManager warehouse, string itemId,
        int replaceSlot, out string reason)
    {
        if (actor == null || !actor.IsAlive || actor.realm == CultivationRealm.Mortal || warehouse == null ||
            (itemId != AttackGuId && itemId != DefenseGuId))
            return Fail("需要存活的修炼者和有效的蛊虫", out reason);
        if (replaceSlot < -1 || replaceSlot >= actor.bondedGu.Count)
            return Fail("指定的旧蛊不存在", out reason);
        if (replaceSlot == -1 && actor.bondedGu.Count >= GuLimit(actor))
            return Fail("蛊位已满，请先确认要毁去的旧蛊", out reason);
        InventoryBatchResult change = warehouse.TryApplyBatchSilently(new[] { new InventoryOperation(itemId, -1) });
        if (!change.Success) return Fail(change.Reason, out reason);
        if (replaceSlot == -1) actor.bondedGu.Add(itemId);
        else actor.bondedGu[replaceSlot] = itemId;
        warehouse.PublishInventoryChanged();
        reason = null;
        return true;
    }

    public static bool TryDestroyGu(CharacterState actor, int slot, out string reason)
    {
        if (actor == null || !actor.IsAlive || slot < 0 || slot >= actor.bondedGu.Count)
            return Fail("未找到可毁去的蛊虫", out reason);
        actor.bondedGu.RemoveAt(slot);
        reason = null;
        return true;
    }

    internal static void OnVillagerDeath(FoundingState founding, NPCManager roster, CharacterState actor)
    {
        VillageEconomyState economy = founding?.village?.economy;
        if (economy == null || actor == null || actor.IsAlive) return;
        actor.bondedGu.Clear();
        if (actor.characterId != economy.chiefId) return;
        // 创始名册保留历史顺序；若只剩后辈，选年长者，同龄时按稳定 ID。
        var living = roster.GetLivingNPC().Select(person => person.Character)
            .Where(person => person.realm != CultivationRealm.Mortal).ToList();
        economy.chiefId = founding.selectedFounderIds.FirstOrDefault(id => living.Any(person => person.characterId == id))
            ?? living.OrderByDescending(person => person.age).ThenBy(person => person.characterId, StringComparer.Ordinal)
                .Select(person => person.characterId).FirstOrDefault();
    }

    private static bool TryHostCeremony(FoundingState founding, NPCManager roster, WarehouseManager warehouse,
        int day, out string reason)
    {
        VillageState village = founding.village;
        VillageEconomyState economy = village.economy;
        int year = Year(day);
        if (roster == null || warehouse == null) return Fail("花圃与人物名册尚未就绪", out reason);
        if (economy.ceremonyYear == year) return Fail("本年已经举办过开窍大典", out reason);
        if (economy.stockYear != year || SeasonDay(day) < HarvestDay)
            return Fail("本年的开窍花尚未成熟", out reason);
        // 当日任务先于村务日结执行。今天刚达龄的人也有本次参典资格。
        var groups = economy.candidates.Concat(economy.children.Where(group => group.adultDay <= day))
            .OrderBy(group => group.adultDay).ToList();
        int seats = Math.Min(warehouse.GetItemCount(FlowerId), groups.Sum(group => group.count));
        if (seats <= 0) return Fail("需要成熟的开窍花和已达龄的未测村民", out reason);

        var random = new Random(unchecked(founding.worldSeed * 19349663 ^ year * 73856093));
        var recruits = new List<CharacterState>();
        int tested = 0;
        foreach (VillageAgeCohort group in groups)
        {
            int count = Math.Min(group.count, seats - tested);
            for (int i = 0; i < count; i++, tested++)
            {
                if (random.Next(100) >= 40) continue;
                CharacterState actor = CreateAwakenedVillager(founding, year, tested,
                    AdultAge + (day - group.adultDay) / GameCalendarRules.DaysPerYear, random);
                if (roster.GetRuntime(actor.characterId) != null)
                    return Fail("参典人物编号已经存在，未重复结算", out reason);
                recruits.Add(actor);
            }
            if (tested == seats) break;
        }
        InventoryBatchResult cost = warehouse.TryApplyBatchSilently(new[] { new InventoryOperation(FlowerId, -seats) });
        if (!cost.Success) return Fail(cost.Reason, out reason);
        MatureCohorts(village, day);
        int remaining = seats;
        foreach (VillageAgeCohort group in groups)
        {
            int selected = Math.Min(remaining, group.count);
            group.count -= selected;
            remaining -= selected;
            if (group.count == 0) economy.candidates.Remove(group);
            if (remaining == 0) break;
        }
        village.population -= recruits.Count;
        RecountLabor(village);
        economy.ceremonyYear = year;
        economy.lastTested = seats;
        economy.lastAwakened = recruits.Count;
        roster.AddAwakenedVillagers(recruits);
        warehouse.PublishInventoryChanged();
        if (recruits.Count > 0) roster.NotifyVillageRosterChanged();
        reason = null;
        return true;
    }

    private static CharacterState CreateAwakenedVillager(FoundingState founding, int year, int index,
        int age, Random random)
    {
        FoundingCatalogData names = FoundingRules.Catalog;
        string displayName = names.surnames.Count > 0 && names.givenNames.Count > 0
            ? names.surnames[random.Next(names.surnames.Count)] + names.givenNames[random.Next(names.givenNames.Count)]
            : $"寨中修士{year}-{index + 1}";
        return new CharacterState
        {
            characterId = $"awakened_{founding.worldSeed:x8}_{year}_{index}", displayName = displayName,
            realm = CultivationRealm.QiRefining, realmLayer = 1, hasGeneratedProfile = true,
            mountainCellIndex = founding.selectedWorldCellIndex, age = age,
            spiritRoot = FoundingRules.GenerateSpiritRoot(random), baseAttack = 10, basePhysique = 10,
            baseAgility = 10, baseIntelligence = 10, baseComprehension = 10, baseCombatComprehension = 10
        };
    }
}

