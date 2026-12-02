/// <summary>一天的占用依据；只读派生结果，不保存第二份行动状态。</summary>
public enum ActionOccupancyKind
{
    None,
    Mission,
    ThreatResponse,
    Recovery,
    Unavailable
}

/// <summary>仅在本次日结内使用。任务引用用于辨识来源，资格取捕获时的事实。</summary>
public sealed class DayOccupationSnapshot
{
    public string CharacterId { get; }
    public int Day { get; }
    public bool IsAlive { get; }
    public NPCState State { get; }
    public HealthState Health { get; }
    public Mission Mission { get; }
    public bool HasMission { get; }
    public bool CanCancelAutonomous { get; }
    public bool ReservedForResponse { get; }

    internal DayOccupationSnapshot(NPCRuntime npc, int day)
    {
        CharacterId = npc?.Character?.characterId;
        Day = day;
        IsAlive = npc?.Character?.IsAlive == true;
        State = npc?.State ?? NPCState.Idle;
        Health = npc?.Character?.health ?? HealthState.Dead;
        Mission = npc?.CurrentMission;
        HasMission = Mission != null &&
            (Mission.State == MissionState.Active || Mission.State == MissionState.WaitingNode);
        CanCancelAutonomous = IsAlive && Mission?.State == MissionState.Active &&
            MissionManager.IsAutonomousMission(Mission.Data) &&
            (Mission.Data.nodes == null || Mission.Data.nodes.Count == 0);
        ReservedForResponse = IsAlive && ExternalThreatRules.IsReservedForResponse(CharacterId, day);
    }
}

public sealed class ActionOccupancyResult
{
    public ActionOccupancyKind Kind { get; internal set; }
    public Mission Mission { get; internal set; }
    public bool OccupiesDay => Kind != ActionOccupancyKind.None;
    public bool CanDispatch => Kind == ActionOccupancyKind.None;
    // 仅表示旧自主任务可中止；新行动的完整资格仍由提交方预检。
    public bool CanCancelAutonomous { get; internal set; }
    public bool ResponseUnavailableAtDayStart { get; internal set; }
    public string Reason { get; internal set; }
}

public static class ActionOccupancyRules
{
    public static DayOccupationSnapshot Capture(NPCRuntime npc, int day) =>
        new DayOccupationSnapshot(npc, day);

    public static ActionOccupancyResult Query(NPCRuntime npc, int day, DayOccupationSnapshot snapshot = null)
    {
        if (npc?.Character == null || !npc.Character.IsAlive)
            return new ActionOccupancyResult { Kind = ActionOccupancyKind.Unavailable,
                Reason = npc?.Character == null ? "弟子不存在" : "已故" };

        if (snapshot == null || snapshot.Day != day || snapshot.CharacterId != npc.CharacterId)
            snapshot = TimeManager.Instance?.GetLockedOccupationSnapshot(npc.CharacterId, day);
        snapshot = snapshot ?? Capture(npc, day);

        ActionOccupancyResult result = new ActionOccupancyResult
        {
            Mission = snapshot.HasMission ? snapshot.Mission : null,
            CanCancelAutonomous = snapshot.CanCancelAutonomous && !snapshot.ReservedForResponse,
            ResponseUnavailableAtDayStart = snapshot.State == NPCState.Injured ||
                snapshot.Health != HealthState.Healthy
        };
        if (!snapshot.IsAlive)
        {
            result.Kind = ActionOccupancyKind.Unavailable;
            result.Reason = "已故";
        }
        else if (snapshot.ReservedForResponse)
        {
            result.Kind = ActionOccupancyKind.ThreatResponse;
            result.Reason = "已安排当日护村应战";
        }
        else if (snapshot.HasMission)
        {
            // 任务中的轻伤仍由原任务推进；不把它改成休养或取消任务。
            result.Kind = ActionOccupancyKind.Mission;
            result.Reason = snapshot.Mission.Data?.name ?? "执行任务";
        }
        else if (snapshot.State != NPCState.Idle || snapshot.Health != HealthState.Healthy)
        {
            result.Kind = ActionOccupancyKind.Recovery;
            result.Reason = RecoveryLabel(snapshot.Health);
        }
        return result;
    }

    private static string RecoveryLabel(HealthState health)
    {
        switch (health)
        {
            case HealthState.LightInjury: return "轻伤休养";
            case HealthState.HeavyInjury: return "重伤休养";
            case HealthState.SeriousInjury: return "严重受伤";
            case HealthState.PermanentTrauma: return "永久创伤";
            case HealthState.Dead: return "已故";
            default: return "休养";
        }
    }
}
