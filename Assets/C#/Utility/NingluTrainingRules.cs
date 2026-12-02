using System.Collections.Generic;
using UnityEngine;

/// <summary>凝露草只预约到一名弟子的某个绝对修炼日，药仍由仓库保管。</summary>
internal static class NingluTrainingRules
{
    internal static List<int> TrainingDates(string characterId, int firstDay)
    {
        List<int> dates = new List<int>();
        MonthlyPlanTemplate plan = MonthlyPlanRules.GetTemplateFor(characterId);
        if (plan?.days == null || firstDay < 1) return dates;
        for (int offset = 0; offset < MonthlyPlanRules.DaysPerMonth; offset++)
        {
            int day = firstDay + offset;
            if (day < firstDay) break;
            int slot = MonthlyPlanRules.DayOfMonth(day) - 1;
            if (slot < plan.days.Count && plan.days[slot] == MonthlyActivityType.Training)
                dates.Add(day);
        }
        return dates;
    }

    internal static bool TrySchedule(string characterId, int absoluteDay, out string reason)
    {
        CharacterState actor = NPCManager.Instance?.GetRuntime(characterId)?.Character;
        reason = ItemUseService.CommandBlockReason();
        if (reason != null) return false;
        if (actor?.IsAlive != true) reason = "请选择在世的本宗弟子";
        else if (actor.ningluTrainingDay > 0) reason = "请先取消该弟子的已有用药安排";
        else if (!TrainingDates(characterId, TimeManager.Instance?.ActiveDay ?? 1).Contains(absoluteDay))
            reason = "请选择未来 30 天内尚未结算的修炼日";
        else if (NingluStock.Available <= 0) reason = "没有可安排的凝露草";
        if (reason != null) return false;
        actor.ningluTrainingDay = absoluteDay;
        SaveManager.Instance?.AutoSave();
        WarehouseManager.Instance.PublishInventoryChanged();
        return true;
    }

    internal static bool TryCancel(string characterId, out string reason)
    {
        reason = ItemUseService.CommandBlockReason();
        if (reason != null) return false;
        CharacterState actor = NPCManager.Instance?.GetRuntime(characterId)?.Character;
        if (actor == null || actor.ningluTrainingDay <= 0)
        {
            reason = "该弟子没有用药安排";
            return false;
        }
        actor.ningluTrainingDay = 0;
        SaveManager.Instance?.AutoSave();
        WarehouseManager.Instance.PublishInventoryChanged();
        return true;
    }

    internal static void Release(CharacterState actor, string reason)
    {
        if (actor.ningluTrainingDay == 0) return;
        actor.ningluTrainingDay = 0;
        TimeManager.Instance?.RecordDayNotice($"{actor.displayName} 的凝露草留在仓库：{reason}");
    }

    internal static float TakeScheduledDose(NPCRuntime npc, int day, float normalGain)
    {
        CharacterState actor = npc.Character;
        if (actor.ningluTrainingDay <= 0 || actor.ningluTrainingDay != day) return 0f;
        // 跨层时仍按剩余总容量计算。普通修炼本身已能圆满时不浪费药。
        float room = (3 - actor.realmLayer) * 100f + (100f - actor.naqiProgress);
        float bonus = Mathf.Min(normalGain * 0.5f, room - normalGain);
        if (bonus <= 0f)
        {
            Release(actor, "本次修炼没有可增加的纳气");
            return 0f;
        }
        actor.ningluTrainingDay = 0;
        if (NingluStock.TryConsumeReleasedUnit()) return bonus;
        TimeManager.Instance?.RecordDayNotice($"{actor.displayName} 未能服用凝露草：仓库缺药");
        return 0f;
    }
}
