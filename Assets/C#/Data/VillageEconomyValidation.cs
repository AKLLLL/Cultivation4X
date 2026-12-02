using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Cultivation4X.WorldMap;

public static partial class VillageEconomyRules
{
    public static void Validate(GameState state)
    {
        if (state?.worldMap?.generationSettings?.singleMountain != true) return;
        FoundingState founding = state.sect?.founding;
        VillageState village = founding?.village;
        VillageEconomyState economy = village?.economy;
        if (founding?.sectCreated != true)
        {
            if (economy != null) throw new InvalidDataException("选址前不能有村务状态");
            return;
        }
        int day = state.currentDay;
        if (economy == null || economy.lastProcessedDay != day ||
            economy.stockYear != Year(day) || economy.ceremonyYear < 0 || economy.ceremonyYear > Year(day) ||
            economy.lastTested < 0 || economy.lastAwakened < 0 || economy.lastAwakened > economy.lastTested ||
            (economy.ceremonyYear > 0) != (economy.lastTested > 0))
            throw new InvalidDataException("村务日期或开窍大典记录无效");
        if (economy.children == null || economy.candidates == null ||
            economy.children.Any(g => g == null || g.count <= 0 || g.adultDay <= day) ||
            economy.candidates.Any(g => g == null || g.count <= 0 || g.adultDay > day) ||
            economy.children.Sum(g => (long)g.count) + economy.candidates.Sum(g => (long)g.count) > village.population ||
            village.totalLabor != village.population - economy.children.Sum(g => (long)g.count))
            throw new InvalidDataException("普通人口与参典资格记录不一致");
        if (state.characters == null || !state.characters.Any(c => c != null && c.IsAlive &&
            c.realm != CultivationRealm.Mortal && c.characterId == economy.chiefId))
            throw new InvalidDataException("当前村长须引用本寨一名在世修炼者");
        if (economy.buildings == null) throw new InvalidDataException("缺少村寨建筑记录");
        var cells = new HashSet<int>();
        foreach (VillageBuildingState b in economy.buildings)
        {
            if (b == null || !Enum.IsDefined(typeof(VillageBuildingKind), b.kind) ||
                !WorldMapProgressRules.IsValidCell(state.worldMap, b.cellIndex) ||
                !state.worldMap.cells[b.cellIndex].isBuildable || !cells.Add(b.cellIndex) ||
                b.cellIndex == founding.selectedWorldCellIndex ||
                SectFunctionalZoneRules.GetZone(state.worldMapProgress, b.cellIndex) != null ||
                SectFunctionalZoneRules.HasConflictingContent(state.worldMap, state.worldMapProgress, b.cellIndex) ||
                b.plannedDay < 0 || b.plannedDay > day + 1 || b.workDays < 0 ||
                b.workDays > RequiredBuildingDays(b.kind) || b.completed != (b.workDays == RequiredBuildingDays(b.kind)) ||
                b.lastWorkDay < -1 || b.lastWorkDay > day || b.lastBuildDay < -1 || b.lastBuildDay > b.lastWorkDay ||
                b.harvestedYear < 0 || b.harvestedYear > Year(day) || b.flowerYear < 0 ||
                b.flowerYear > Year(day) + 1 || b.careMask < 0 || b.careMask > 3 ||
                b.tendedDays < 0 || b.tendedDays > HarvestDay)
                throw new InvalidDataException("村寨建筑格或生产进度无效");
            if (b.kind == VillageBuildingKind.FlowerGarden &&
                !state.worldMap.GetNeighborIndices(founding.selectedWorldCellIndex).Contains(b.cellIndex))
                throw new InvalidDataException("花圃与村中心灵泉不相邻");
        }
        foreach (CharacterState person in state.characters)
        {
            if (person?.bondedGu == null || person.bondedGu.Count > GuLimit(person) || (!person.IsAlive && person.bondedGu.Count > 0) ||
                person.bondedGu.Any(id => id != AttackGuId && id != DefenseGuId) ||
                person.traitIds == null || BattleTraits.Count(person.HasTrait) > TraitLimit(person))
                throw new InvalidDataException("人物蛊位或战斗特性无效");
        }
    }
}

