using System;
using System.Collections.Generic;

public enum MountainOutcome { Playing, Won, Lost }
public enum MountainReaction { Ignore, Counter, Flee }
public enum MountainRaidPhase { Gathering, Attacking, Ended }

[Serializable]
public sealed class MountainBeastPack
{
    public int cellIndex;
    public int count;
}

[Serializable]
public sealed class MountainRescueWindow
{
    public string characterId;
    public int deadline;
}

[Serializable]
public sealed class MountainThreatState
{
    public MountainOutcome outcome;
    public MountainRaidPhase phase;
    public int raidYear;
    public int expectedDay;
    public int lastProcessedDay;
    public int warningStage;
    public int centerIntegrity;
    public int killCount;
    public int firstGoal;
    public int endGoal;
    public string latestNotice;
    public List<MountainBeastPack> packs = new List<MountainBeastPack>();
    public List<MountainRescueWindow> wounded = new List<MountainRescueWindow>();
}
