using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Cultivation4X.WorldMap;

internal static partial class MountainThreatRules
{
    internal static void Validate(GameState game)
    {
        if (game?.worldMap?.generationSettings?.singleMountain != true) return;
        var founding = game.sect?.founding;
        var s = founding?.externalThreat?.mountain;
        var map = game.worldMap;
        var progress = game.worldMapProgress;
        if (founding == null || progress?.mapSites == null) throw new InvalidDataException("单山威胁缺少开局数据");
        if (!founding.sectCreated)
        {
            var candidates = progress.mapSites.Where(l => l.siteType == MapSiteType.BeastLair).ToList();
            if (s != null || candidates.Count != 1 ||
                candidates[0].siteId != WorldMapContentRules.CandidateId(MapSiteType.BeastLair) ||
                candidates[0].mountainGuardCount != 0 || candidates[0].mountainGuAwaitingDelivery ||
                candidates[0].revealState != MapContentRevealState.Hidden || candidates[0].siteState != MapSiteState.None)
                throw new InvalidDataException("选址前已出现年度兽群");
            return;
        }
        if (s == null || s.packs == null || s.wounded == null || !Enum.IsDefined(typeof(MountainOutcome), s.outcome) ||
            !Enum.IsDefined(typeof(MountainRaidPhase), s.phase) || s.raidYear < 1 || s.expectedDay < 1 ||
            s.lastProcessedDay < 0 || s.lastProcessedDay > game.currentDay || s.warningStage < 0 || s.warningStage > 2 ||
            s.centerIntegrity < 0 || s.centerIntegrity > MaxIntegrity || s.firstGoal < 0 || s.endGoal < s.firstGoal ||
            s.killCount < 0 || s.killCount > s.endGoal)
            throw new InvalidDataException("年度兽群、村中心或进度目标无效");
        var center = WorldMapProgressRules.GetSectBase(progress);
        if (center == null) throw new InvalidDataException("攻城目标村中心缺失");
        var walkable = WalkingDistances(map, center.cellIndex);
        var lairs = progress.mapSites.Where(m => m.siteType == MapSiteType.BeastLair).ToList();
        if (lairs.Count == 0 || lairs.Count(l => l.siteId == WorldMapContentRules.CandidateId(MapSiteType.BeastLair)) != 1 ||
            lairs.Any(l => !IsValidLairId(l) || !walkable.ContainsKey(l.cellIndex) || l.revealState == MapContentRevealState.Hinted ||
                l.mountainGuardCount < 0 || l.mountainGuardCount > StartingGuards ||
                (l.siteState == MapSiteState.None) != (l.mountainGuardCount > 0) ||
                l.mountainGuAwaitingDelivery && l.siteState != MapSiteState.Investigated) ||
            progress.mapSites.Any(l => l.siteType != MapSiteType.BeastLair &&
                (l.mountainGuardCount != 0 || l.mountainGuAwaitingDelivery)))
            throw new InvalidDataException("兽巢未绑定合法格或守兽数量无效");
        if ((s.outcome == MountainOutcome.Won) != lairs.All(l => l.siteState == MapSiteState.Investigated))
            throw new InvalidDataException("清山胜利与地图活巢不一致");
        if (s.outcome == MountainOutcome.Lost &&
            (s.phase != MountainRaidPhase.Ended || s.centerIntegrity != 0 || s.killCount >= s.firstGoal))
            throw new InvalidDataException("村寨失败与城破进度不一致");
        if (s.outcome == MountainOutcome.Playing &&
            (s.phase == MountainRaidPhase.Ended && s.killCount < s.firstGoal ||
             s.phase == MountainRaidPhase.Gathering && s.expectedDay <= s.lastProcessedDay))
            throw new InvalidDataException("年度攻城状态与结算日期或存续目标不一致");
        if (s.phase == MountainRaidPhase.Gathering && (s.killCount != 0 || s.endGoal != 0 || s.firstGoal != 0) ||
            s.phase != MountainRaidPhase.Gathering && (s.endGoal < BeastsPerLair || s.endGoal % BeastsPerLair != 0 ||
                s.firstGoal != 2 * (s.endGoal / BeastsPerLair)))
            throw new InvalidDataException("兽群规模与两级击杀目标不一致");
        if (s.packs.Any(pack => pack == null || !walkable.ContainsKey(pack.cellIndex) ||
            pack.count < 1 || pack.count > BeastsPerLair))
            throw new InvalidDataException("兽群位置或数量无效");
        bool attacking = s.phase == MountainRaidPhase.Attacking && s.outcome == MountainOutcome.Playing;
        if (attacking ? s.packs.Count == 0 || s.packs.Sum(pack => (long)pack.count) + s.killCount != s.endGoal
                      : s.packs.Count != 0)
            throw new InvalidDataException("剩余兽群与攻城进度不一致");
        var rescueIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var window in s.wounded)
        {
            if (window == null || string.IsNullOrEmpty(window.characterId) || !rescueIds.Add(window.characterId) ||
                window.deadline <= s.lastProcessedDay || window.deadline > (long)s.lastProcessedDay + RescueDays + 1 ||
                game.characters?.Any(n => n?.characterId == window.characterId && n.IsAlive) != true)
                throw new InvalidDataException("倒地救援时间或人物引用无效");
        }
    }
}
