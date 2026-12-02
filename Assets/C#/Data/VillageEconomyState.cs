using System;
using System.Collections.Generic;
using System.Linq;

public enum VillageBuildingKind { House, Farm, FlowerGarden }
public enum VillageWorkKind { BuildFlowerGarden, TendFlowers, HostCeremony }

[Serializable]
public sealed class VillageBuildingState
{
    public int cellIndex;
    public VillageBuildingKind kind;
    public int plannedDay;
    public int workDays;
    public bool completed;
    public int lastWorkDay = -1;
    public int lastBuildDay = -1;
    public int flowerYear;
    public int careMask;
    public int tendedDays;
    public int harvestedYear;
}

[Serializable]
public sealed class VillageAgeCohort
{
    public int adultDay;
    public int count;
}

[Serializable]
public sealed class VillageEconomyState
{
    public string chiefId;
    public List<VillageBuildingState> buildings = new List<VillageBuildingState>();
    public List<VillageAgeCohort> children = new List<VillageAgeCohort>();
    public List<VillageAgeCohort> candidates = new List<VillageAgeCohort>();
    [Newtonsoft.Json.JsonIgnore]
    public int eligibleAdults => candidates.Sum(group => group.count);
    public int lastProcessedDay;
    public int stockYear;
    public int ceremonyYear;
    public int lastTested;
    public int lastAwakened;
}

