using System;
using System.Collections.Generic;
using System.Globalization;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Theater.Domain;

/// <summary>
/// The whole state of the ground war: towns, roads, fronts, battle groups, generals, offensives, pools, contracts; the host
/// changes it, clients rebuild it from snapshots and deltas.
/// </summary>
internal sealed class WarModel
{
    private readonly Dictionary<int, Zone> zoneById = new Dictionary<int, Zone>(32);
    private readonly List<Zone> zones = new List<Zone>(32);
    private readonly Dictionary<int, Link> linkById = new Dictionary<int, Link>(64);
    private readonly List<Link> links = new List<Link>(64);
    private readonly List<WarObjective> objectives = new List<WarObjective>(32);
    private readonly Dictionary<int, WarObjective> objectiveByKey = new Dictionary<int, WarObjective>(32);
    private readonly List<BattleGroup> groups = new List<BattleGroup>(32);
    private readonly Dictionary<BattleGroup, int> postTowns = new Dictionary<BattleGroup, int>(16);
    private readonly List<WarAirPackage> airPackages = new List<WarAirPackage>(16);
    private readonly List<WarAirDoctrineState> airDoctrines = new List<WarAirDoctrineState>(4);
    private readonly List<WarGeneral> generals = new List<WarGeneral>(16);
    private readonly List<WarReconZone> reconZones = new List<WarReconZone>(64);
    private readonly List<Offensive> offensives = new List<Offensive>(8);
    private readonly Dictionary<byte, Pool> pools = new Dictionary<byte, Pool>(4);
    private readonly List<Effect> effects = new List<Effect>(16);
    private readonly Dictionary<byte, WarSideState> sideStates = new Dictionary<byte, WarSideState>(4);
    private readonly List<WarContract> contracts = new List<WarContract>(16);
    private readonly List<WarBattleFlare> flares = new List<WarBattleFlare>(16);
    private WarWorldEvent activeWorldEvent = new WarWorldEvent();
    private WarTheaterAssetsIntelView assetsIntel;
    private readonly Dictionary<byte, WarTheaterAssetsIntelView> assetsIntelBySide = new Dictionary<byte, WarTheaterAssetsIntelView>(4);
    private readonly Dictionary<byte, WarAirDoctrineSnapshot> airDoctrineTelemetryBySide = new Dictionary<byte, WarAirDoctrineSnapshot>(4);
    private byte localViewerSide;

    // Pre-allocated Core.State view caches so WarState.Snapshot reads allocate minimal garbage.
    private readonly List<WarZoneView> zoneViews = new List<WarZoneView>(32);
    private readonly List<WarLinkView> linkViews = new List<WarLinkView>(64);
    private readonly List<WarObjectiveView> objectiveViews = new List<WarObjectiveView>(32);
    private readonly List<WarOffensiveView> offensiveViews = new List<WarOffensiveView>(8);
    private readonly List<WarEffectView> effectViews = new List<WarEffectView>(16);
    private readonly List<WarContractView> contractViews = new List<WarContractView>(16);
    private readonly List<WarBattleFlareView> flareViews = new List<WarBattleFlareView>(16);
    private readonly List<WarSpottedGeneralView> spottedGeneralScratch = new List<WarSpottedGeneralView>(8);
    private readonly List<WarReconZoneView> reconZoneScratch = new List<WarReconZoneView>(32);
    private readonly List<WarObjectiveView> viewerObjectiveViews = new List<WarObjectiveView>(32);
    private readonly List<WarOffensiveView> viewerOffensiveViews = new List<WarOffensiveView>(8);
    private readonly List<WarContractView> viewerContractViews = new List<WarContractView>(16);
    private readonly List<WarGroupView> viewerGroupScratch = new List<WarGroupView>(32);
    private readonly List<WarAirPackageView> viewerAirScratch = new List<WarAirPackageView>(16);
    private int cachedViewRevision = -1;
    private byte cachedViewSide;
    private WarSnapshotView cachedView = WarSnapshotView.Empty;
    private int cachedViewerRevision = -1;
    private byte cachedViewerSide;
    private WarSnapshotView cachedViewerView = WarSnapshotView.Empty;
    private int nextGroupId = 1;
    private int nextAirPackageId = 1;
    private int nextContractId = 1;
    private int nextInternalEffectId = 500000;
    private int batchDepth;
    private bool batchDirty;
    private bool batchTopologyDirty;
    private bool batchCountersDirty;
    internal float WorldEventCooldownUntil = -1f;
    internal int WorldEventSequence;
    internal WarEventDirectorConfig EventConfig = WarEventDirectorConfig.Default;
    internal readonly List<string> RecentEventIds = new List<string>(8);

    public int GraphId { get; private set; }
    public int Revision { get; private set; }
    public int TopologyRevision { get; private set; }
    public int CountersRevision { get; private set; }
    public float GameTime { get; private set; }
    public bool HasGraph => zones.Count > 0;
    public byte LocalViewerSide
    {
        get => localViewerSide;
        set
        {
            if (localViewerSide == value) return;
            localViewerSide = value;
            cachedViewRevision = -1;
            cachedViewerRevision = -1;
        }
    }

    public IReadOnlyList<Zone> Zones => zones;
    public IReadOnlyList<Link> Links => links;
    /// <summary>What each side has to hold or may take, by side and town.</summary>
    public IReadOnlyList<WarObjective> Objectives => objectives;
    public IReadOnlyList<BattleGroup> Groups => groups;
    public IReadOnlyList<WarAirPackage> AirPackages => airPackages;
    public IReadOnlyList<WarAirDoctrineState> AirDoctrines => airDoctrines;
    public IReadOnlyList<WarGeneral> Generals => generals;
    public IReadOnlyList<WarReconZone> ReconZones => reconZones;
    public WarTheaterAssetsIntelView AssetsIntel => assetsIntel;
    public IReadOnlyList<Offensive> Offensives => offensives;
    public IReadOnlyDictionary<byte, Pool> Pools => pools;
    public IReadOnlyList<Effect> Effects => effects;
    public IReadOnlyDictionary<byte, WarSideState> SideStates => sideStates;
    public IReadOnlyList<WarContract> Contracts => contracts;
    /// <summary>Host only: accepted contracts whose time ran out, until the war service has settled them.</summary>
    public readonly List<WarContract> LapsedContracts = new List<WarContract>(2);
    public IReadOnlyList<WarBattleFlare> Flares => flares;
    public WarWorldEvent ActiveWorldEvent => activeWorldEvent;

    public void Reset()
    {
        zoneById.Clear();
        zones.Clear();
        linkById.Clear();
        links.Clear();
        ClearObjectives();
        groups.Clear();
        postTowns.Clear();
        airPackages.Clear();
        airDoctrines.Clear();
        generals.Clear();
        reconZones.Clear();
        offensives.Clear();
        pools.Clear();
        effects.Clear();
        sideStates.Clear();
        contracts.Clear();
        LapsedContracts.Clear();
        flares.Clear();
        activeWorldEvent = new WarWorldEvent();
        assetsIntel = default;
        assetsIntelBySide.Clear();
        airDoctrineTelemetryBySide.Clear();
        nextGroupId = 1;
        nextAirPackageId = 1;
        nextContractId = 1;
        nextInternalEffectId = 500000;
        batchDepth = 0;
        batchDirty = batchTopologyDirty = batchCountersDirty = false;
        WorldEventCooldownUntil = -1f;
        WorldEventSequence = 0;
        RecentEventIds.Clear();
        GameTime = 0f;
        TopologyRevision++;
        CountersRevision++;
        Revision++;
        cachedViewRevision = -1;
        cachedViewerRevision = -1;
    }

    public void SetGraph(IReadOnlyList<Zone> newZones, IReadOnlyList<Link> newLinks, float gameTime = 0f)
    {
        zoneById.Clear();
        zones.Clear();
        linkById.Clear();
        links.Clear();
        ClearObjectives();

        if (newZones != null)
        {
            for (int i = 0; i < newZones.Count; i++)
            {
                Zone z = newZones[i];
                if (z == null || zoneById.ContainsKey(z.Id)) continue;
                zoneById.Add(z.Id, z);
                zones.Add(z);
            }
            zones.Sort((a, b) => a.Id.CompareTo(b.Id));
        }

        if (newLinks != null)
        {
            for (int i = 0; i < newLinks.Count; i++)
            {
                Link l = newLinks[i];
                if (l == null || linkById.ContainsKey(l.Id)) continue;
                if (!zoneById.TryGetValue(l.ZoneA, out Zone za) || !zoneById.TryGetValue(l.ZoneB, out Zone zb)) continue;
                if (l.LengthM <= 0f)
                    l.LengthM = RoadGeometry.ComputePathLength(l.RoadPath, za.X, za.Z, zb.X, zb.Z);
                linkById.Add(l.Id, l);
                links.Add(l);
            }
            links.Sort((a, b) => a.Id.CompareTo(b.Id));
        }

        PopulateZoneLinkIds();
        GraphId++;
        GameTime = gameTime;
        EnsureOwnedSideStates();
        RefreshObjectives();
        TopologyRevision++;
        CountersRevision++;
        Revision++;
        cachedViewRevision = -1;
        cachedViewerRevision = -1;
    }

    private void EnsureOwnedSideStates()
    {
        for (int i = 0; i < zones.Count; i++)
        {
            byte owner = zones[i].Owner;
            if (owner != 0)
            {
                WarEconomyModel.EnsureSideInitialized(this, owner);
                WarCategoryProduction.RecomputeDerivedMetrics(this, owner);
            }
        }
    }

    public bool TryGetZone(int zoneId, out Zone zone) => zoneById.TryGetValue(zoneId, out zone);
    public bool TryGetLink(int linkId, out Link link) => linkById.TryGetValue(linkId, out link);
    public bool TryGetPool(byte side, out Pool pool) => pools.TryGetValue(side, out pool);

    public void SetPool(byte side, Pool pool)
    {
        if (pools.TryGetValue(side, out Pool e) && MathF.Abs(e.Balance - pool.Balance) <= 1e-4f &&
            MathF.Abs(e.IncomePerMin - pool.IncomePerMin) <= 1e-4f && MathF.Abs(e.SpentTotal - pool.SpentTotal) <= 1e-4f) return;
        pools[side] = pool; BumpRevision();
    }

    public bool SetZoneOwner(int zoneId, byte newOwner)
    {
        if (!zoneById.TryGetValue(zoneId, out Zone zone)) return false;
        bool changed = zone.Owner != newOwner;
        zone.CandidateOwner = 0; zone.CaptureHoldSeconds = 0f;
        if (!changed) return false;
        byte lostBy = zone.Owner;
        zone.Owner = newOwner;
        OnOwnerChanged(zone, lostBy);
        return true;
    }

    public bool UpdateZoneMetrics(int zoneId, float strength, float supply)
    {
        if (!zoneById.TryGetValue(zoneId, out Zone zone)) return false;
        float cs = Zone.Clamp01(strength), cp = Zone.Clamp01(supply);
        bool sc = MathF.Abs(zone.Strength - cs) > WarRules.StrengthChangeEpsilon;
        bool pc = MathF.Abs(zone.Supply - cp) > WarRules.StrengthChangeEpsilon;
        if (!sc && !pc) return false;
        zone.Strength = cs; zone.Supply = cp;
        BumpRevision();
        return true;
    }

    public bool StepZoneCapture(int zoneId, byte contenderOwner, float contenderStrength, float ownerStrength, float dtSeconds)
    {
        if (!zoneById.TryGetValue(zoneId, out Zone zone)) return false;
        byte prevCand = zone.CandidateOwner, holder = zone.Owner;
        bool wasContested = prevCand != zone.Owner && zone.CaptureHoldSeconds > 0f;
        bool flipped = ZoneCaptureRules.StepCapture(zone, contenderOwner, contenderStrength, ownerStrength, dtSeconds);
        if (flipped)
        {
            OnOwnerChanged(zone, holder);
        }
        else
        {
            bool nowContested = zone.CandidateOwner != zone.Owner && zone.CaptureHoldSeconds > 0f;
            if (nowContested != wasContested || (nowContested && zone.CandidateOwner != prevCand))
            {
                RefreshObjectives();
                BumpRevision(topology: true);
            }
        }
        return flipped;
    }

    public bool UpdateLinkSupplyFlow(int linkId, float supplyFlow)
    {
        if (!linkById.TryGetValue(linkId, out Link link)) return false;
        float clamped = Zone.Clamp01(supplyFlow);
        if (MathF.Abs(link.SupplyFlow - clamped) <= WarRules.StrengthChangeEpsilon) return false;
        float prev = link.SupplyFlow;
        link.SupplyFlow = clamped;
        bool visualBucketChanged = (int)MathF.Floor(prev * 20f) != (int)MathF.Floor(clamped * 20f) || prev <= 0f || clamped <= 0f;
        BumpRevision(topology: visualBucketChanged);
        return true;
    }

    private void ClearObjectives()
    {
        objectives.Clear();
        objectiveByKey.Clear();
    }

    public WarObjective FindObjective(byte side, int zoneId) =>
        objectiveByKey.TryGetValue(WarObjectiveKey.Of(side, zoneId), out WarObjective found) ? found : null;

    /// <summary>For an order about a town: the side's objective there, made if it had no business with it yet.</summary>
    public WarObjective RequireObjective(byte side, int zoneId)
    {
        WarObjective objective = FindObjective(side, zoneId);
        if (objective != null) return objective;
        objective = new WarObjective(side, zoneId);
        objectiveByKey.Add(objective.Key, objective);
        objectives.Add(objective);
        objectives.Sort((a, b) => a.Side != b.Side ? a.Side.CompareTo(b.Side) : a.ZoneId.CompareTo(b.ZoneId));
        return objective;
    }

    /// <summary>
    /// Host only. A side holds its towns that an enemy can drive to or that are under threat, and may take those its own
    /// roads lead to. An order keeps an objective without either.
    /// </summary>
    public void RefreshObjectives()
    {
        bool changed = false;
        List<byte> sides = CollectOwners();
        for (int i = objectives.Count - 1; i >= 0; i--)
        {
            WarObjective o = objectives[i];
            if (zoneById.ContainsKey(o.ZoneId) && sides.Contains(o.Side)) continue;
            objectiveByKey.Remove(o.Key);
            objectives.RemoveAt(i);
            changed = true;
        }
        for (int s = 0; s < sides.Count; s++)
            for (int i = 0; i < zones.Count; i++)
            {
                WarObjective o = FindObjective(sides[s], zones[i].Id);
                WarObjectiveTask task = TaskAt(zones[i], sides[s], o);
                if (task == WarObjectiveTask.None && o is not { HasOrders: true })
                {
                    if (o == null) continue;
                    objectiveByKey.Remove(o.Key);
                    objectives.Remove(o);
                    changed = true;
                    continue;
                }
                o ??= RequireObjective(sides[s], zones[i].Id);
                if (o.Task == task) continue;
                o.Task = task;
                changed = true;
            }
        if (changed) BumpRevision(topology: true);
    }

    private WarObjectiveTask TaskAt(Zone town, byte side, WarObjective known)
    {
        bool ours = town.Owner == side;
        WarObjectiveTask task = ours ? WarObjectiveTask.Hold : WarObjectiveTask.Seize;
        if (ours ? town.IsBeingTaken || known is { Pressed: true } : known is { Directive: { Intent: WarIntent.Secure } }) return task;
        for (int i = 0; i < town.LinkIds.Length; i++)
        {
            if (!linkById.TryGetValue(town.LinkIds[i], out Link road) || road.IsSeaOrAirFallback) continue;
            byte neighbour = zoneById[road.ZoneA == town.Id ? road.ZoneB : road.ZoneA].Owner;
            if (ours ? neighbour != 0 && neighbour != side : neighbour == side) return task;
        }
        return WarObjectiveTask.None;
    }

    /// <summary>Every side that has a town, in order.</summary>
    public List<byte> CollectOwners()
    {
        var sides = new List<byte>(3);
        for (int i = 0; i < zones.Count; i++)
            if (zones[i].Owner != 0 && !sides.Contains(zones[i].Owner)) sides.Add(zones[i].Owner);
        sides.Sort();
        return sides;
    }

    /// <summary>
    /// A town changed hands. Orders about it no longer mean what they said for the two sides concerned, and only the
    /// groups at that town and on its roads have to move: nobody else notices.
    /// </summary>
    private void OnOwnerChanged(Zone town, byte lostBy)
    {
        for (int i = 0; i < objectives.Count; i++)
        {
            WarObjective o = objectives[i];
            if (o.ZoneId != town.Id || (o.Side != lostBy && o.Side != town.Owner)) continue;
            o.Directive = default;
            o.Aggressiveness = WarAggressiveness.Balanced;
            o.PlanSentence = string.Empty;
            o.Pressed = false;
        }
        for (int i = 0; i < groups.Count; i++)
        {
            BattleGroup g = groups[i];
            if (g.Side == lostBy && g.TargetZoneId == town.Id)
            {
                Zone next = NearestOwnTown(lostBy, g.X, g.Z);
                bool fights = g.Mission == WarGroupMission.Objective && next != null;
                Assign(g, fights ? WarGroupMission.Objective : WarGroupMission.Reserve, next?.Id ?? 0,
                    fights ? RoadBetween(next.Id, town.Id) : 0);
            }
            else if (g.RoadId != 0 && !LeadsAcross(g.RoadId, g.Side))
            {
                // Who has gone in stays: in the town that is taken now, or at the next one though the way back is cut. Who
                // was still on the way there turns to the nearest town of ours.
                bool ours = zoneById[g.TargetZoneId].Owner == g.Side, goesIn = g.GoesIn;
                bool stays = goesIn || (ours && g.TargetZoneId != town.Id);
                Assign(g, g.Mission, stays ? g.TargetZoneId : NearestOwnTown(g.Side, g.X, g.Z)?.Id ?? 0, 0);
                g.GoesIn = goesIn && !ours;
            }
        }
        RefreshObjectives();
        BumpRevision(topology: true, counters: true);
    }

    public Zone NearestOwnTown(byte side, float x, float z)
    {
        Zone nearest = null;
        float best = float.MaxValue;
        for (int i = 0; i < zones.Count; i++)
        {
            Zone zone = zones[i];
            float d2 = (zone.X - x) * (zone.X - x) + (zone.Z - z) * (zone.Z - z);
            if (zone.Owner != side || d2 >= best) continue;
            best = d2;
            nearest = zone;
        }
        return nearest;
    }

    /// <summary>The town of ours a group lives off: the one it holds, the near end of the road it attacks along, or the nearest.</summary>
    public Zone HomeOf(BattleGroup group)
    {
        if (zoneById.TryGetValue(group.TargetZoneId, out Zone town) && town.Owner == group.Side) return town;
        if (!LeadsAcross(group.RoadId, group.Side)) return NearestOwnTown(group.Side, group.X, group.Z);
        Link road = linkById[group.RoadId];
        return zoneById[road.ZoneA].Owner == group.Side ? zoneById[road.ZoneA] : zoneById[road.ZoneB];
    }

    private int RoadBetween(int zoneA, int zoneB)
    {
        for (int i = 0; i < links.Count; i++)
        {
            Link road = links[i];
            if (!road.IsSeaOrAirFallback && ((road.ZoneA == zoneA && road.ZoneB == zoneB) || (road.ZoneA == zoneB && road.ZoneB == zoneA)))
                return road.Id;
        }
        return 0;
    }

    /// <summary>Whether a road one can drive leads from a town of this side to one that is not.</summary>
    public bool LeadsAcross(int roadId, byte side) =>
        linkById.TryGetValue(roadId, out Link road) && !road.IsSeaOrAirFallback &&
        zoneById[road.ZoneA].Owner == side != (zoneById[road.ZoneB].Owner == side);

    public int AllocateGroupId()
    {
        while (true)
        {
            int cand = nextGroupId++;
            bool used = false;
            for (int i = 0; i < groups.Count; i++)
                if (groups[i].Id == cand) { used = true; break; }
            if (!used) return cand;
        }
    }

    public BattleGroup FindGroup(int groupId)
    {
        for (int i = 0; i < groups.Count; i++)
            if (groups[i].Id == groupId) return groups[i];
        return null;
    }

    public bool TryGetGroup(int groupId, out BattleGroup group)
    {
        group = FindGroup(groupId);
        return group != null;
    }

    public void UpsertGroup(BattleGroup group, bool topologyChange = false)
    {
        if (group == null) return;
        bool found = false;
        for (int i = 0; i < groups.Count; i++)
        {
            if (groups[i].Id == group.Id)
            {
                groups[i] = group;
                found = true;
                break;
            }
        }
        if (!found)
        {
            if (group.Id >= nextGroupId) nextGroupId = group.Id + 1;
            groups.Add(group);
        }
        if (!found) group.Lane = FreeLane(group);
        BumpRevision(topology: topologyChange, counters: true);
    }

    public bool RemoveGroup(int groupId)
    {
        for (int i = 0; i < groups.Count; i++)
        {
            if (groups[i].Id == groupId)
            {
                postTowns.Remove(groups[i]);
                groups.RemoveAt(i);
                BumpRevision(counters: true);
                return true;
            }
        }
        return false;
    }

    /// <summary>Host only: a garrison of base defences that the mission put on hold. They stay where they stand, and nobody joins them.</summary>
    public bool StandsAtPosts(BattleGroup group) =>
        postTowns.TryGetValue(group, out int town) && group.Mission == WarGroupMission.Garrison && group.TargetZoneId == town &&
        zoneById.TryGetValue(town, out Zone zone) && zone.Owner == group.Side;

    /// <summary>True once, when a garrison that stood at its posts has a new task or has lost its town: an ordinary group from now on.</summary>
    public bool LeftPosts(BattleGroup group) => !StandsAtPosts(group) && postTowns.Remove(group);

    /// <summary>
    /// The one way to give a group a task: a town, and for the host the road in front of it that it holds or takes. It
    /// keeps its lane as long as both stay the same, so no other group's move ever shifts it.
    /// </summary>
    public void Assign(BattleGroup group, WarGroupMission mission, int zoneId, int roadId = 0)
    {
        if (group.Mission == mission && group.TargetZoneId == zoneId && group.RoadId == roadId) return;
        group.Mission = mission;
        group.TargetZoneId = zoneId;
        group.RoadId = roadId;
        group.Lane = FreeLane(group);
        group.GoesIn = group.IsSettledHold = false;
        BumpRevision(counters: true);
    }

    private int FreeLane(BattleGroup group)
    {
        for (int lane = 0; lane < WarRules.MaxGroupsPerSide; lane++)
        {
            bool taken = false;
            for (int i = 0; i < groups.Count && !taken; i++)
            {
                BattleGroup other = groups[i];
                taken = other.Id != group.Id && other.Side == group.Side && other.Mission == group.Mission &&
                    other.TargetZoneId == group.TargetZoneId && other.RoadId == group.RoadId && other.Lane == lane &&
                    other.Template == WarGroupTemplate.FireSupport == (group.Template == WarGroupTemplate.FireSupport);
            }
            if (!taken) return lane;
        }
        return 0;
    }

    public bool IsUnitInAnyGroup(int persistentUnitId)
    {
        if (persistentUnitId <= 0) return false;
        for (int i = 0; i < groups.Count; i++)
        {
            int[] ids = groups[i].UnitIds;
            for (int j = 0; j < ids.Length; j++)
                if (ids[j] == persistentUnitId) return true;
        }
        return false;
    }

    /// <summary>A name with the lowest number that no group of the side goes by.</summary>
    public string NewGroupName(byte side, WarGroupTemplate template)
    {
        for (int n = 1; ; n++)
        {
            string name = WarGroupCatalog.BuildDefaultGroupName(template, n);
            string number = name.Substring(0, name.IndexOf(' ') + 1);
            bool taken = false;
            for (int i = 0; i < groups.Count && !taken; i++)
                taken = groups[i].Side == side && groups[i].Name.StartsWith(number, StringComparison.Ordinal);
            if (!taken) return name;
        }
    }

    public BattleGroup AutoAdoptCluster(
        byte side,
        int[] clusterUnitIds,
        float x,
        float z,
        int nearestZoneId,
        WarGroupTemplate template = WarGroupTemplate.Mechanized,
        bool atPosts = false)
    {
        if (side == 0 || clusterUnitIds == null || clusterUnitIds.Length == 0) return null;

        var unassigned = new List<int>(clusterUnitIds.Length);
        for (int i = 0; i < clusterUnitIds.Length && unassigned.Count < WarRules.MaxVehiclesPerGroup; i++)
        {
            int uid = clusterUnitIds[i];
            if (uid <= 0 || IsUnitInAnyGroup(uid)) continue;
            unassigned.Add(uid);
        }
        if (unassigned.Count == 0) return null;

        int sideGroupCount = 0;
        for (int i = 0; i < groups.Count; i++)
            if (groups[i].Side == side) sideGroupCount++;
        if (sideGroupCount >= WarRules.MaxGroupsPerSide) return null;

        int id = AllocateGroupId();
        int[] ids = unassigned.ToArray();
        // Whoever fights in the field gathers at the nearest town, and the staff gives them theirs within seconds.
        WarGroupMission mission = atPosts ? WarGroupMission.Garrison : WarGroupCatalog.GetGroupTemplate(template).DefaultMission;
        if (mission == WarGroupMission.Objective) mission = WarGroupMission.Reserve;

        var group = new BattleGroup(
            id,
            side,
            NewGroupName(side, template),
            template,
            targetZoneId: nearestZoneId,
            mission: mission,
            stance: WarGroupStance.Balanced,
            readiness: 0.90f,
            aliveCount: ids.Length,
            maxCount: atPosts ? ids.Length : Math.Max(ids.Length, WarGroupCatalog.GetGroupTotalUnitCount(template, side)),
            x: x,
            z: z,
            leaderUnitId: ids[0],
            isAutoAdopted: true,
            unitIds: ids);
        if (atPosts) postTowns[group] = nearestZoneId;
        UpsertGroup(group, topologyChange: false);
        return group;
    }

    /// <summary>The groups that hold or take a town, those still on order included.</summary>
    public int GroupsAt(byte side, int zoneId, out int units)
    {
        int count = units = 0;
        for (int i = 0; i < groups.Count; i++)
        {
            BattleGroup g = groups[i];
            int strength = g.AliveCount + g.PendingSpawns;
            if (g.Side != side || g.TargetZoneId != zoneId || g.Mission != WarGroupMission.Objective || strength <= 0) continue;
            count++;
            units += strength;
        }
        return count;
    }

    public int AllocateAirPackageId()
    {
        while (true)
        {
            int cand = nextAirPackageId++;
            bool used = false;
            for (int i = 0; i < airPackages.Count; i++)
                if (airPackages[i].Id == cand) { used = true; break; }
            if (!used) return cand;
        }
    }

    public bool TryGetAirPackage(int id, out WarAirPackage package)
    {
        for (int i = 0; i < airPackages.Count; i++)
        {
            if (airPackages[i].Id == id)
            {
                package = airPackages[i];
                return true;
            }
        }
        package = null;
        return false;
    }

    public void UpsertAirPackage(WarAirPackage package)
    {
        if (package == null) return;
        bool found = false;
        for (int i = 0; i < airPackages.Count; i++)
        {
            if (airPackages[i].Id == package.Id)
            {
                airPackages[i] = package;
                found = true;
                break;
            }
        }
        if (!found)
        {
            if (package.Id >= nextAirPackageId) nextAirPackageId = package.Id + 1;
            airPackages.Add(package);
        }
        BumpRevision(counters: true);
    }

    public bool RemoveAirPackage(int id)
    {
        for (int i = 0; i < airPackages.Count; i++)
        {
            if (airPackages[i].Id == id)
            {
                airPackages.RemoveAt(i);
                BumpRevision(counters: true);
                return true;
            }
        }
        return false;
    }

    public WarAirDoctrineState GetOrCreateAirDoctrine(byte side)
    {
        if (side == 0) return null;
        for (int i = 0; i < airDoctrines.Count; i++)
            if (airDoctrines[i].Side == side) return airDoctrines[i];
        var created = new WarAirDoctrineState(side);
        airDoctrines.Add(created);
        return created;
    }

    public bool TryGetAirDoctrine(byte side, out WarAirDoctrineState doctrine)
    {
        for (int i = 0; i < airDoctrines.Count; i++)
        {
            if (airDoctrines[i].Side == side)
            {
                doctrine = airDoctrines[i];
                return true;
            }
        }
        doctrine = null;
        return false;
    }

    public WarGeneral FindGeneral(int generalId)
    {
        for (int i = 0; i < generals.Count; i++)
            if (generals[i].Id == generalId) return generals[i];
        return null;
    }

    /// <summary>The living general who has this town as his objective, on the way there or in place.</summary>
    public WarGeneral CommanderAt(byte side, int zoneId)
    {
        for (int i = 0; i < generals.Count; i++)
        {
            WarGeneral g = generals[i];
            if (g.Side == side && g.IsAlive && g.AttachmentKind == WarGeneralAttachmentKind.Objective && g.AttachmentTargetId == zoneId)
                return g;
        }
        return null;
    }

    public void UpsertGeneral(WarGeneral general)
    {
        if (general == null) return;
        for (int i = 0; i < generals.Count; i++)
            if (generals[i].Id == general.Id) { generals[i] = general; BumpRevision(); return; }
        generals.Add(general);
        generals.Sort((a, b) => a.Id.CompareTo(b.Id));
        BumpRevision();
    }

    public WarReconZone FindReconZone(byte viewerSide, int zoneId)
    {
        for (int i = 0; i < reconZones.Count; i++)
            if (reconZones[i].ViewerSide == viewerSide && reconZones[i].ZoneId == zoneId)
                return reconZones[i];
        return null;
    }

    public void UpsertReconZone(WarReconZone recon)
    {
        if (recon == null || recon.ViewerSide == 0 || recon.ZoneId <= 0) return;
        for (int i = 0; i < reconZones.Count; i++)
            if (reconZones[i].ViewerSide == recon.ViewerSide && reconZones[i].ZoneId == recon.ZoneId)
            {
                WarReconZone prev = reconZones[i];
                bool meaningful = prev.EstimatedUnitsMin != recon.EstimatedUnitsMin ||
                    prev.EstimatedUnitsMax != recon.EstimatedUnitsMax ||
                    prev.TrenchStage != recon.TrenchStage ||
                    prev.UrbanTier != recon.UrbanTier ||
                    prev.IntactNests != recon.IntactNests ||
                    prev.InitialNests != recon.InitialNests ||
                    MathF.Abs(prev.Confidence01 - recon.Confidence01) >= 0.04f;
                reconZones[i] = recon;
                if (meaningful) BumpRevision();
                return;
            }
        reconZones.Add(recon);
        BumpRevision();
    }

    public void SetAssetsIntel(WarTheaterAssetsIntelView intel)
    {
        if (assetsIntel.NavalPatrols == intel.NavalPatrols &&
            assetsIntel.NavalScreens == intel.NavalScreens &&
            assetsIntel.FriendlyAirSorties == intel.FriendlyAirSorties &&
            assetsIntel.EnemyAirSpotted == intel.EnemyAirSpotted &&
            assetsIntel.ActiveTrenchLines == intel.ActiveTrenchLines &&
            assetsIntel.ActiveUrbanSieges == intel.ActiveUrbanSieges)
            return;
        assetsIntel = intel;
        BumpRevision();
    }

    public void SetAssetsIntelForSide(byte side, WarTheaterAssetsIntelView intel)
    {
        if (side == 0) { SetAssetsIntel(intel); return; }
        if (assetsIntelBySide.TryGetValue(side, out WarTheaterAssetsIntelView prev) &&
            prev.NavalPatrols == intel.NavalPatrols &&
            prev.NavalScreens == intel.NavalScreens &&
            prev.FriendlyAirSorties == intel.FriendlyAirSorties &&
            prev.EnemyAirSpotted == intel.EnemyAirSpotted &&
            prev.ActiveTrenchLines == intel.ActiveTrenchLines &&
            prev.ActiveUrbanSieges == intel.ActiveUrbanSieges)
            return;
        assetsIntelBySide[side] = intel;
        if (side == localViewerSide || localViewerSide == 0)
            assetsIntel = intel;
        BumpRevision();
    }

    public WarTheaterAssetsIntelView GetAssetsIntelForSide(byte side)
    {
        if (side != 0 && assetsIntelBySide.TryGetValue(side, out WarTheaterAssetsIntelView view))
            return view;
        return assetsIntel;
    }

    public WarAssetsIntelSnapshot ExportAssetsIntelForSide(byte side)
    {
        WarTheaterAssetsIntelView v = GetAssetsIntelForSide(side);
        return new WarAssetsIntelSnapshot
        {
            NavalPatrols = v.NavalPatrols,
            NavalScreens = v.NavalScreens,
            FriendlyAirSorties = v.FriendlyAirSorties,
            EnemyAirSpotted = v.EnemyAirSpotted,
            ActiveTrenchLines = v.ActiveTrenchLines,
            ActiveUrbanSieges = v.ActiveUrbanSieges,
        };
    }

    public void SetAirDoctrineTelemetry(byte side, int maxAircraft, int readyFixed, int readyRotary)
    {
        if (side == 0) return;
        int cleanMax = maxAircraft > 0 ? maxAircraft : 16;
        int cleanFixed = readyFixed > 0 ? readyFixed : 0;
        int cleanRotary = readyRotary > 0 ? readyRotary : 0;
        if (airDoctrineTelemetryBySide.TryGetValue(side, out WarAirDoctrineSnapshot prev) &&
            prev.MaxAircraft == cleanMax &&
            prev.ReadyAirframesFixed == cleanFixed &&
            prev.ReadyAirframesRotary == cleanRotary)
            return;
        WarAirDoctrineState doc = GetOrCreateAirDoctrine(side);
        airDoctrineTelemetryBySide[side] = new WarAirDoctrineSnapshot
        {
            Side = side,
            Priority = doc.Priority,
            FormationSize = doc.FormationSize,
            ActivePackages = prev.ActivePackages,
            ActiveAircraft = prev.ActiveAircraft,
            MaxAircraft = cleanMax,
            ReadyAirframesFixed = cleanFixed,
            ReadyAirframesRotary = cleanRotary,
        };
        BumpRevision(counters: true);
    }

    public bool TryGetAirDoctrineTelemetry(byte side, out WarAirDoctrineSnapshot snapshot)
    {
        if (side != 0 && airDoctrineTelemetryBySide.TryGetValue(side, out snapshot))
            return true;
        snapshot = default;
        return false;
    }

    public void UpsertOffensive(Offensive offensive)
    {
        if (offensive == null) return;
        for (int i = 0; i < offensives.Count; i++) if (offensives[i].Id == offensive.Id) { offensives[i] = offensive; BumpRevision(topology: true); return; }
        offensives.Add(offensive); BumpRevision(topology: true);
    }

    public bool RemoveOffensive(int offensiveId)
    {
        for (int i = 0; i < offensives.Count; i++) if (offensives[i].Id == offensiveId) { offensives.RemoveAt(i); BumpRevision(topology: true); return true; }
        return false;
    }

    public void AddOrUpdateEffect(Effect effect)
    {
        if (effect == null) return;
        for (int i = 0; i < effects.Count; i++) if (effects[i].Id == effect.Id) { effects[i] = effect; BumpRevision(); return; }
        effects.Add(effect); BumpRevision();
    }

    public bool RemoveEffect(int effectId)
    {
        for (int i = 0; i < effects.Count; i++) if (effects[i].Id == effectId) { effects.RemoveAt(i); BumpRevision(); return true; }
        return false;
    }

    public int RemoveEffectsBySource(string sourceId)
    {
        if (string.IsNullOrEmpty(sourceId)) return 0;
        int removed = 0;
        for (int i = effects.Count - 1; i >= 0; i--)
            if (string.Equals(effects[i].SourceId, sourceId, StringComparison.Ordinal)) { effects.RemoveAt(i); removed++; }
        if (removed > 0) BumpRevision();
        return removed;
    }

    internal static bool TryParseOpsSourceSide(string sourceId, out byte side)
    {
        side = 0;
        if (string.IsNullOrEmpty(sourceId) || !sourceId.StartsWith("ops:", StringComparison.Ordinal)) return false;
        int end = sourceId.IndexOf(':', 4);
        if (end <= 4) return false;
        if (byte.TryParse(sourceId.Substring(4, end - 4), NumberStyles.None, CultureInfo.InvariantCulture, out byte parsed) && parsed != 0)
        {
            side = parsed;
            return true;
        }
        return false;
    }

    public int TickEffects(float gameTime)
    {
        GameTime = gameTime;
        int removed = ZoneCaptureRules.PruneExpiredEffects(effects, gameTime), flaresRemoved = PruneFlares(gameTime);
        if (removed > 0 || flaresRemoved > 0) BumpRevision();
        return removed;
    }

    public int AllocateEffectId() => nextInternalEffectId++;
    public int AllocateContractId() => nextContractId++;

    public WarSideState GetOrCreateSideState(byte side)
    {
        if (side == 0) return null;
        if (!sideStates.TryGetValue(side, out WarSideState st)) { st = new WarSideState(side); sideStates[side] = st; }
        return st;
    }

    public float GetMorale(byte side) => side != 0 && sideStates.TryGetValue(side, out WarSideState st) ? st.Morale : 50f;
    public WarDoctrine GetDoctrine(byte side) => side != 0 && sideStates.TryGetValue(side, out WarSideState st) ? st.Doctrine : WarDoctrine.None;

    public void SetMorale(byte side, float morale)
    {
        if (side == 0 || !float.IsFinite(morale)) return;
        WarSideState st = GetOrCreateSideState(side);
        float clamped = Math.Clamp(morale, 0f, 100f);
        if (MathF.Abs(st.Morale - clamped) <= 1e-3f) return;
        st.Morale = clamped; BumpRevision();
    }

    public void SetDoctrineState(byte side, WarDoctrine doctrine)
    {
        if (side == 0) return;
        WarSideState st = GetOrCreateSideState(side);
        if (st.Doctrine == doctrine) return;
        st.Doctrine = doctrine; BumpRevision();
    }

    public void UpsertContract(WarContract contract)
    {
        if (contract == null) return;
        for (int i = 0; i < contracts.Count; i++) if (contracts[i].Id == contract.Id) { contracts[i] = contract; BumpRevision(); return; }
        contracts.Add(contract); BumpRevision();
    }

    public bool RemoveContract(int id)
    {
        for (int i = 0; i < contracts.Count; i++) if (contracts[i].Id == id) { contracts.RemoveAt(i); BumpRevision(); return true; }
        return false;
    }

    public WarContract FindContract(int id)
    {
        for (int i = 0; i < contracts.Count; i++) if (contracts[i].Id == id) return contracts[i];
        return null;
    }

    public void SetWorldEvent(WarWorldEvent ev) { activeWorldEvent = ev ?? new WarWorldEvent(); BumpRevision(); }

    public void EmitBattleFlare(float x, float z, int zoneId, byte side, float durationS = 20f)
    {
        if (!float.IsFinite(x) || !float.IsFinite(z)) return;
        if (flares.Count >= 16) flares.RemoveAt(0);
        flares.Add(new WarBattleFlare { X = x, Z = z, ZoneId = zoneId, Side = side, UntilGameTime = GameTime + MathF.Max(1f, durationS) });
        BumpRevision();
    }

    public int PruneFlares(float gameTime)
    {
        int removed = 0;
        for (int i = flares.Count - 1; i >= 0; i--) if (gameTime >= flares[i].UntilGameTime) { flares.RemoveAt(i); removed++; }
        return removed;
    }

    public bool UpdateLinkEntrench(int linkId, float entrench)
    {
        if (!linkById.TryGetValue(linkId, out Link link)) return false;
        float clamped = Zone.Clamp01(entrench);
        if (MathF.Abs(link.EntrenchProgress - clamped) <= WarRules.StrengthChangeEpsilon) return false;
        float prev = link.EntrenchProgress;
        link.EntrenchProgress = clamped;
        bool visualBucketChanged = (int)MathF.Floor(prev * 20f) != (int)MathF.Floor(clamped * 20f) || prev <= 0f || clamped >= 1f;
        BumpRevision(topology: visualBucketChanged);
        return true;
    }

    public void BeginBatch() => batchDepth++;

    public void EndBatch()
    {
        if (batchDepth <= 0) return;
        batchDepth--;
        if (batchDepth > 0) return;
        if (batchTopologyDirty) TopologyRevision++;
        if (batchCountersDirty) CountersRevision++;
        if (batchDirty || batchTopologyDirty || batchCountersDirty) Revision++;
        batchDirty = batchTopologyDirty = batchCountersDirty = false;
    }

    private void BumpRevision(bool topology = false, bool counters = false)
    {
        if (batchDepth > 0)
        {
            batchDirty = true;
            if (topology) batchTopologyDirty = true;
            if (counters) batchCountersDirty = true;
            return;
        }
        if (topology) TopologyRevision++;
        if (counters) CountersRevision++;
        Revision++;
    }

    public void SetGameTime(float gameTime) => GameTime = gameTime;
    public void MarkDirty() => BumpRevision();
    public void MarkTopologyDirty() => BumpRevision(topology: true);
    public void MarkCountersDirty() => BumpRevision(counters: true);

    public float EvaluateStat(WarEffectTargetKind targetKind, int targetId, string stat, float baseValue, out bool frozen) =>
        ZoneCaptureRules.EvaluateStat(effects, targetKind, targetId, stat, baseValue, GameTime, out frozen);

    /// <summary>A side-wide stat multiplier (1 = no change) from every effect in force: traits, focuses, events, doctrines, generals, morale.</summary>
    public float SideStat(byte side, string stat) => EvaluateStat(WarEffectTargetKind.Side, side, stat, 1f, out _);

    public WarGraphSnapshot ExportGraphSnapshot()
    {
        var graph = new WarGraphSnapshot
        {
            GraphId = GraphId,
            Zones = new WarZoneStaticSnapshot[zones.Count],
            Links = new WarLinkStaticSnapshot[links.Count],
        };
        for (int i = 0; i < zones.Count; i++)
        {
            Zone z = zones[i];
            graph.Zones[i] = new WarZoneStaticSnapshot
            {
                Id = z.Id,
                Name = z.Name,
                Kind = z.Kind,
                X = z.X,
                Z = z.Z,
                RadiusM = z.RadiusM,
                LinkIds = CloneInts(z.LinkIds),
            };
        }
        for (int i = 0; i < links.Count; i++)
        {
            Link l = links[i];
            WarPoint[] pts = RoadGeometry.SubdivideRoadPathForWire(l.GetSnapshotRoadPoints());
            graph.Links[i] = new WarLinkStaticSnapshot
            {
                Id = l.Id,
                ZoneA = l.ZoneA,
                ZoneB = l.ZoneB,
                LengthM = l.LengthM,
                IsSeaOrAirFallback = l.IsSeaOrAirFallback,
                RoadPath = pts,
            };
        }
        return graph;
    }

    public void ApplyGraphSnapshot(WarGraphSnapshot graph)
    {
        if (graph == null) return;
        zoneById.Clear();
        zones.Clear();
        linkById.Clear();
        links.Clear();
        ClearObjectives();

        if (graph.Zones != null)
        {
            for (int i = 0; i < graph.Zones.Length; i++)
            {
                WarZoneStaticSnapshot zs = graph.Zones[i];
                var z = new Zone(zs.Id, zs.Name, zs.Kind, zs.X, zs.Z, owner: 0, strength: 0.5f, supply: 1f, radiusM: zs.RadiusM, linkIds: zs.LinkIds);
                if (!zoneById.ContainsKey(z.Id))
                {
                    zoneById.Add(z.Id, z);
                    zones.Add(z);
                }
            }
            zones.Sort((a, b) => a.Id.CompareTo(b.Id));
        }

        if (graph.Links != null)
        {
            for (int i = 0; i < graph.Links.Length; i++)
            {
                WarLinkStaticSnapshot ls = graph.Links[i];
                int nPts = ls.RoadPath != null ? ls.RoadPath.Length : 0;
                var pts = nPts > 0 ? new (float X, float Z)[nPts] : Array.Empty<(float X, float Z)>();
                for (int p = 0; p < nPts; p++) pts[p] = (ls.RoadPath[p].X, ls.RoadPath[p].Z);
                var l = new Link(ls.Id, ls.ZoneA, ls.ZoneB, pts, ls.LengthM, supplyFlow: 1f, isSeaOrAirFallback: ls.IsSeaOrAirFallback);
                if (!linkById.ContainsKey(l.Id) && zoneById.ContainsKey(l.ZoneA) && zoneById.ContainsKey(l.ZoneB))
                {
                    linkById.Add(l.Id, l);
                    links.Add(l);
                }
            }
            links.Sort((a, b) => a.Id.CompareTo(b.Id));
        }

        PopulateZoneLinkIds();
        GraphId = graph.GraphId;
        TopologyRevision++;
        CountersRevision++;
        Revision++;
        cachedViewRevision = -1;
        cachedViewerRevision = -1;
    }

    public WarModelSnapshot ExportSnapshot() => ExportSnapshot(includeStaticGraph: true);

    public WarModelSnapshot ExportSnapshot(bool includeStaticGraph)
    {
        var snap = new WarModelSnapshot
        {
            GraphId = GraphId,
            Revision = Revision,
            TopologyRevision = TopologyRevision,
            CountersRevision = CountersRevision,
            GameTime = GameTime,
            Zones = new WarZoneSnapshot[zones.Count],
            Links = new WarLinkSnapshot[links.Count],
            Objectives = ExportObjectives(),
            Groups = new WarGroupSnapshot[groups.Count],
            AirPackages = new WarAirPackageSnapshot[airPackages.Count],
            AirDoctrines = ExportAirDoctrines(),
            Generals = new WarGeneralSnapshot[generals.Count],
            ReconZones = new WarReconZoneSnapshot[reconZones.Count],
            AssetsIntel = ExportAssetsIntel(),
            Offensives = new WarOffensiveSnapshot[offensives.Count],
            Pools = new WarPoolSnapshot[pools.Count],
            Effects = ExportEffects(),
            Sides = ExportSides(),
            Contracts = ExportContracts(),
            WorldEvent = ExportWorldEvent(),
            Flares = flares.Count > 0 ? flares.ToArray() : Array.Empty<WarBattleFlare>(),
        };

        for (int i = 0; i < zones.Count; i++)
        {
            Zone z = zones[i];
            snap.Zones[i] = new WarZoneSnapshot
            {
                Id = z.Id,
                Name = includeStaticGraph ? z.Name : string.Empty,
                Kind = z.Kind,
                X = includeStaticGraph ? z.X : 0f,
                Z = includeStaticGraph ? z.Z : 0f,
                RadiusM = includeStaticGraph ? z.RadiusM : 0f,
                Owner = z.Owner,
                Strength = z.Strength,
                Supply = z.Supply,
                CaptureHoldSeconds = z.CaptureHoldSeconds,
                CandidateOwner = z.CandidateOwner,
                LinkIds = includeStaticGraph ? CloneInts(z.LinkIds) : Array.Empty<int>(),
            };
        }

        for (int i = 0; i < links.Count; i++)
        {
            Link l = links[i];
            WarPoint[] pts = includeStaticGraph ? l.GetSnapshotRoadPoints() : Array.Empty<WarPoint>();
            snap.Links[i] = new WarLinkSnapshot
            {
                Id = l.Id,
                ZoneA = l.ZoneA,
                ZoneB = l.ZoneB,
                RoadPath = pts,
                LengthM = l.LengthM,
                SupplyFlow = l.SupplyFlow,
                IsSeaOrAirFallback = l.IsSeaOrAirFallback,
                EntrenchProgress = l.EntrenchProgress,
            };
        }

        for (int i = 0; i < groups.Count; i++) snap.Groups[i] = ExportGroup(groups[i]);
        for (int i = 0; i < airPackages.Count; i++) snap.AirPackages[i] = ExportAirPackage(airPackages[i]);
        for (int i = 0; i < generals.Count; i++) snap.Generals[i] = ExportGeneral(generals[i]);
        for (int i = 0; i < reconZones.Count; i++) snap.ReconZones[i] = ExportReconZone(reconZones[i]);

        for (int i = 0; i < offensives.Count; i++)
        {
            Offensive o = offensives[i];
            snap.Offensives[i] = new WarOffensiveSnapshot
            {
                Id = o.Id, Side = o.Side, PathZoneIds = CloneInts(o.PathZoneIds),
                Phase = o.Phase, Progress = o.Progress, BuildUpRemainingS = o.BuildUpRemainingS, IsAirAssault = o.IsAirAssault,
                Wait = o.Wait, Assembled = o.Assembled,
            };
        }

        int poolIdx = 0;
        foreach (KeyValuePair<byte, Pool> kvp in pools)
            snap.Pools[poolIdx++] = new WarPoolSnapshot { Side = kvp.Key, Balance = kvp.Value.Balance, IncomePerMin = kvp.Value.IncomePerMin, SpentTotal = kvp.Value.SpentTotal };

        return snap;
    }

    // Effects are mutable, including in-place expiry and label changes. Retain the previous
    // wire values only when every field matches. A change to an empty list must still be sent.
    internal WarEffectSnapshot[] ExportEffects(WarEffectSnapshot[] previous = null)
    {
        if (effects.Count == 0) return Array.Empty<WarEffectSnapshot>();
        if (previous != null && previous.Length == effects.Count)
        {
            int i = 0;
            for (; i < effects.Count; i++)
            {
                Effect e = effects[i];
                ref readonly WarEffectSnapshot old = ref previous[i];
                if (old.Id != e.Id || old.SourceId != e.SourceId || old.TargetKind != e.TargetKind ||
                    old.TargetId != e.TargetId || old.Stat != e.Stat || old.Op != e.Op || old.Factor != e.Factor ||
                    old.UntilGameTime != e.UntilGameTime || old.Label != e.Label) break;
            }
            if (i == effects.Count) return previous;
        }

        var result = new WarEffectSnapshot[effects.Count];
        for (int i = 0; i < effects.Count; i++)
        {
            Effect e = effects[i];
            result[i] = new WarEffectSnapshot
            {
                Id = e.Id, SourceId = e.SourceId, TargetKind = e.TargetKind, TargetId = e.TargetId,
                Stat = e.Stat, Op = e.Op, Factor = e.Factor, UntilGameTime = e.UntilGameTime, Label = e.Label,
            };
        }

        return result;
    }

    internal WarObjectiveSnapshot[] ExportObjectives()
    {
        if (objectives.Count == 0) return Array.Empty<WarObjectiveSnapshot>();
        var list = new WarObjectiveSnapshot[objectives.Count];
        for (int i = 0; i < list.Length; i++)
        {
            WarObjective o = objectives[i];
            list[i] = new WarObjectiveSnapshot
            {
                Side = o.Side, ZoneId = o.ZoneId, Task = o.Task, Directive = o.Directive, Aggressiveness = o.Aggressiveness,
                PlanSentence = o.PlanSentence, FrozenUntilGameTime = o.FrozenUntilGameTime,
                OwnPower = o.OwnPower, EnemyPower = o.EnemyPower, Pressed = o.Pressed,
            };
        }
        return list;
    }

    private void ImportObjectives(WarObjectiveSnapshot[] list)
    {
        ClearObjectives();
        for (int i = 0; list != null && i < list.Length; i++)
        {
            WarObjectiveSnapshot os = list[i];
            if (os.Side == 0 || !zoneById.ContainsKey(os.ZoneId)) continue;
            WarObjective o = RequireObjective(os.Side, os.ZoneId);
            o.Task = os.Task;
            o.Directive = os.Directive;
            o.Aggressiveness = os.Aggressiveness;
            o.PlanSentence = os.PlanSentence ?? string.Empty;
            o.FrozenUntilGameTime = os.FrozenUntilGameTime;
            o.OwnPower = os.OwnPower;
            o.EnemyPower = os.EnemyPower;
            o.Pressed = os.Pressed;
        }
    }

    internal static WarGroupSnapshot ExportGroup(BattleGroup g) => new()
    {
        Id = g.Id, Side = g.Side, Name = g.Name, Template = g.Template, TargetZoneId = g.TargetZoneId, Mission = g.Mission, Stance = g.Stance,
        Readiness = g.Readiness, AliveCount = g.AliveCount, MaxCount = g.MaxCount, X = g.X, Z = g.Z,
        HeadingDeg = g.HeadingDeg, LeaderUnitId = g.LeaderUnitId, IsAutoAdopted = g.IsAutoAdopted,
        IsSettledHold = g.IsSettledHold, SpottedByMask = g.SpottedByMask, UnitIds = CloneInts(g.UnitIds),
        Activity = g.Activity, DestX = g.DestX, DestZ = g.DestZ,
    };

    private static BattleGroup ImportGroup(WarGroupSnapshot gs) => new(
        gs.Id, gs.Side, gs.Name, gs.Template, gs.TargetZoneId,
        gs.Mission, gs.Stance, gs.Readiness, gs.AliveCount, gs.MaxCount, gs.X, gs.Z,
        gs.HeadingDeg, gs.LeaderUnitId, gs.IsAutoAdopted, gs.IsSettledHold, gs.SpottedByMask, CloneInts(gs.UnitIds))
    {
        Activity = gs.Activity, DestX = gs.DestX, DestZ = gs.DestZ,
    };

    internal static WarAirPackageSnapshot ExportAirPackage(WarAirPackage p) => new()
    {
        Id = p.Id, Side = p.Side, Callsign = p.Callsign, Kind = p.Kind, Phase = p.Phase,
        FormationId = p.FormationId, IsRotary = p.IsRotary,
        TargetZoneId = p.TargetZoneId, BaseZoneId = p.BaseZoneId, AliveCount = p.AliveCount,
        PlannedCount = p.PlannedCount, X = p.X, Z = p.Z, HeadingDeg = p.HeadingDeg,
        TargetX = p.TargetX, TargetZ = p.TargetZ, LeaderUnitId = p.LeaderUnitId,
        PlayerOrdered = p.PlayerOrdered, SpottedByMask = p.SpottedByMask,
    };

    private static WarAirPackage ImportAirPackage(WarAirPackageSnapshot ps) => new(
        ps.Id, ps.Side, ps.Callsign, ps.Kind, ps.FormationId, ps.IsRotary,
        ps.TargetZoneId, ps.BaseZoneId, ps.PlannedCount, ps.AliveCount, ps.Phase,
        ps.X, ps.Z, ps.HeadingDeg, ps.TargetX, ps.TargetZ, ps.IsRotary ? 120f : 2200f,
        ps.LeaderUnitId, Array.Empty<int>(), ps.SpottedByMask, ps.PlayerOrdered);

    internal WarAirDoctrineSnapshot[] ExportAirDoctrines()
    {
        if (airDoctrines.Count == 0) return Array.Empty<WarAirDoctrineSnapshot>();
        var list = new WarAirDoctrineSnapshot[airDoctrines.Count];
        for (int i = 0; i < airDoctrines.Count; i++)
        {
            WarAirDoctrineState d = airDoctrines[i];
            int activePkgs = 0, activeAc = 0;
            for (int p = 0; p < airPackages.Count; p++)
            {
                if (airPackages[p].Side == d.Side && airPackages[p].AliveCount > 0)
                {
                    activePkgs++;
                    activeAc += airPackages[p].AliveCount;
                }
            }
            int maxAc = 16, readyFixed = 0, readyRotary = 0;
            if (airDoctrineTelemetryBySide.TryGetValue(d.Side, out WarAirDoctrineSnapshot tel))
            {
                if (tel.MaxAircraft > 0) maxAc = tel.MaxAircraft;
                readyFixed = tel.ReadyAirframesFixed;
                readyRotary = tel.ReadyAirframesRotary;
            }
            list[i] = new WarAirDoctrineSnapshot
            {
                Side = d.Side,
                Priority = d.Priority,
                FormationSize = d.FormationSize,
                ActivePackages = activePkgs,
                ActiveAircraft = activeAc,
                MaxAircraft = maxAc,
                ReadyAirframesFixed = readyFixed,
                ReadyAirframesRotary = readyRotary,
            };
        }
        return list;
    }

    private void ApplyAirDoctrineSnapshots(WarAirDoctrineSnapshot[] list)
    {
        airDoctrines.Clear();
        airDoctrineTelemetryBySide.Clear();
        if (list == null) return;
        for (int i = 0; i < list.Length; i++)
        {
            WarAirDoctrineSnapshot ds = list[i];
            if (ds.Side == 0) continue;
            var d = new WarAirDoctrineState(ds.Side)
            {
                Priority = ds.Priority,
                FormationSize = ds.FormationSize != 0 ? ds.FormationSize : WarFormationSize.Flight4,
            };
            airDoctrines.Add(d);
            airDoctrineTelemetryBySide[ds.Side] = ds;
        }
    }

    internal static WarGeneralSnapshot ExportGeneral(WarGeneral g) => new()
    {
        Id = g.Id, Side = g.Side, Name = g.Name, RankTitle = g.RankTitle, Trait = g.Trait,
        BonusSummary = g.BonusSummary, PreferredRole = g.PreferredRole, AttachmentKind = g.AttachmentKind,
        AttachmentTargetId = g.AttachmentTargetId, Status = g.Status, X = g.X, Z = g.Z,
        DestX = g.DestX, DestZ = g.DestZ, TransitEtaS = g.TransitEtaS, PhysicalUnitId = g.PhysicalUnitId,
        SpottedByMask = g.SpottedByMask, LastSpottedGameTime = g.LastSpottedGameTime,
    };

    private static WarGeneral ImportGeneral(WarGeneralSnapshot gs) => new(
        gs.Id, gs.Side, gs.Name, gs.RankTitle, gs.Trait, gs.BonusSummary, gs.PreferredRole,
        gs.AttachmentKind, gs.AttachmentTargetId, gs.Status, gs.X, gs.Z, gs.DestX, gs.DestZ,
        gs.TransitEtaS, gs.PhysicalUnitId, gs.SpottedByMask, gs.LastSpottedGameTime);

    internal static WarReconZoneSnapshot ExportReconZone(WarReconZone rz) => new()
    {
        ViewerSide = rz.ViewerSide, ZoneId = rz.ZoneId, EstimatedUnitsMin = rz.EstimatedUnitsMin,
        EstimatedUnitsMax = rz.EstimatedUnitsMax, LastObservedGameTime = rz.LastObservedGameTime,
        Confidence01 = rz.Confidence01, TrenchStage = rz.TrenchStage, UrbanTier = rz.UrbanTier,
        IntactNests = rz.IntactNests, InitialNests = rz.InitialNests,
    };

    private static WarReconZone ImportReconZone(WarReconZoneSnapshot rs) => new(
        rs.ViewerSide, rs.ZoneId, rs.EstimatedUnitsMin, rs.EstimatedUnitsMax, rs.LastObservedGameTime,
        rs.Confidence01, rs.TrenchStage, rs.UrbanTier, rs.IntactNests, rs.InitialNests);

    internal WarAssetsIntelSnapshot ExportAssetsIntel() => new()
    {
        NavalPatrols = assetsIntel.NavalPatrols,
        NavalScreens = assetsIntel.NavalScreens,
        FriendlyAirSorties = assetsIntel.FriendlyAirSorties,
        EnemyAirSpotted = assetsIntel.EnemyAirSpotted,
        ActiveTrenchLines = assetsIntel.ActiveTrenchLines,
        ActiveUrbanSieges = assetsIntel.ActiveUrbanSieges,
    };

    private static WarTheaterAssetsIntelView ImportAssetsIntel(WarAssetsIntelSnapshot s) => new(
        s.NavalPatrols, s.NavalScreens, s.FriendlyAirSorties, s.EnemyAirSpotted, s.ActiveTrenchLines, s.ActiveUrbanSieges);

    internal WarSideSnapshot[] ExportSides()
    {
        if (sideStates.Count == 0) return Array.Empty<WarSideSnapshot>();
        var list = new WarSideSnapshot[sideStates.Count];
        int idx = 0;
        foreach (WarSideState st in sideStates.Values)
            list[idx++] = ExportSide(st);
        return list;
    }

    internal WarContractSnapshot[] ExportContracts()
    {
        if (contracts.Count == 0) return Array.Empty<WarContractSnapshot>();
        var list = new WarContractSnapshot[contracts.Count];
        for (int i = 0; i < contracts.Count; i++)
        {
            WarContract c = contracts[i];
            list[i] = new WarContractSnapshot
            {
                Id = c.Id, Side = c.Side, Kind = c.Kind, TargetZoneId = c.TargetZoneId,
                TargetLinkId = c.TargetLinkId, SourceTag = c.SourceTag,
                Title = c.Title, Detail = c.Detail, TargetName = c.TargetName,
                X = c.X, Z = c.Z, RadiusM = c.RadiusM, Money = c.Money, Xp = c.Xp,
                Progress = c.Progress, ExpiresAt = c.ExpiresAt, Status = c.Status,
                AcceptedByPlayerId = c.AcceptedByPlayerId, AcceptedByName = c.AcceptedByName,
            };
        }
        return list;
    }

    internal WarWorldEventSnapshot ExportWorldEvent() => new WarWorldEventSnapshot
    {
        Id = activeWorldEvent.Id,
        Title = activeWorldEvent.Title,
        Summary = activeWorldEvent.Summary,
        PosterId = activeWorldEvent.PosterId,
        TargetSide = activeWorldEvent.TargetSide,
        StartedAt = activeWorldEvent.StartedAt,
        EndsAt = activeWorldEvent.EndsAt,
    };

    private static WarSideSnapshot ExportSide(WarSideState st)
    {
        return new WarSideSnapshot
        {
            Side = st.Side,
            Morale = st.Morale,
            Doctrine = st.Doctrine,
            CategoryPoints = CloneInts(st.Production.Points),
            ActiveFocusId = st.Focus.ActiveFocusId,
            ActiveFocusElapsed = st.Focus.ActiveElapsedSec,
            CompletedFocusMask = st.Focus.CompletedMask,
            IntactFactories = st.Production.IntactFactories,
            DamagedFactories = st.Production.DamagedFactories,
            SyntheticFactories = st.Production.SyntheticCapacity,
            Funds = st.Economy.Funds,
            IncomePerMin = st.Economy.IncomePerMin,
            UpkeepPerMin = st.Economy.UpkeepPerMin,
            GdpMillions = st.Economy.GdpMillions,
            GdpGrowthPctPerMin = st.Economy.GdpGrowthPctPerMin,
            IndustrialEfficiencyPct = st.Production.IndustrialEfficiencyPct,
            ManpowerTotal = st.Economy.ManpowerTotal,
            ManpowerFielded = st.Economy.ManpowerFielded,
            ManpowerCasualties = st.Economy.ManpowerCasualties,
            ManpowerReplenishPerMin = st.Economy.ManpowerReplenishPerMin,
            CategoryStocks = CloneInts(st.Production.CategoryStocks),
            CategoryUnitCounts = CloneInts(st.Production.CategoryUnitCounts),
            CategoryBreakdowns = CloneStrings(st.Production.CategoryBreakdowns),
            GdpHistory = CloneFloats(st.Economy.GdpHistory),
            FundsHistory = CloneFloats(st.Economy.FundsHistory),
            IndustryHistory = CloneFloats(st.Economy.IndustryHistory),
            ManpowerHistory = CloneFloats(st.Economy.ManpowerHistory),
        };
    }

    public void ApplySnapshot(WarModelSnapshot snap)
    {
        if (snap == null) return;

        bool mergeIntoStaticGraph = snap.GraphId != 0 && snap.GraphId == GraphId && zones.Count > 0;
        if (!mergeIntoStaticGraph)
        {
            zoneById.Clear();
            zones.Clear();
            linkById.Clear();
            links.Clear();
        }
        groups.Clear();
        airPackages.Clear();
        airDoctrines.Clear();
        generals.Clear();
        reconZones.Clear();
        offensives.Clear();
        pools.Clear();
        effects.Clear();
        sideStates.Clear();
        contracts.Clear();
        flares.Clear();
        activeWorldEvent = new WarWorldEvent();
        assetsIntel = ImportAssetsIntel(snap.AssetsIntel);

        if (snap.Zones != null)
        {
            if (mergeIntoStaticGraph)
            {
                for (int i = 0; i < snap.Zones.Length; i++)
                {
                    WarZoneSnapshot zs = snap.Zones[i];
                    if (!zoneById.TryGetValue(zs.Id, out Zone z)) continue;
                    z.Owner = zs.Owner;
                    z.Strength = Zone.Clamp01(zs.Strength);
                    z.Supply = Zone.Clamp01(zs.Supply);
                    z.CaptureHoldSeconds = zs.CaptureHoldSeconds >= 0f ? zs.CaptureHoldSeconds : 0f;
                    z.CandidateOwner = zs.CandidateOwner;
                }
            }
            else
            {
                for (int i = 0; i < snap.Zones.Length; i++)
                {
                    WarZoneSnapshot zs = snap.Zones[i];
                    var z = new Zone(
                        zs.Id, zs.Name, zs.Kind, zs.X, zs.Z, zs.Owner,
                        zs.Strength, zs.Supply, zs.RadiusM, zs.LinkIds,
                        zs.CaptureHoldSeconds, zs.CandidateOwner);
                    if (!zoneById.ContainsKey(z.Id))
                    {
                        zoneById.Add(z.Id, z);
                        zones.Add(z);
                    }
                }
                zones.Sort((a, b) => a.Id.CompareTo(b.Id));
            }
        }

        if (snap.Links != null)
        {
            if (mergeIntoStaticGraph)
            {
                for (int i = 0; i < snap.Links.Length; i++)
                {
                    WarLinkSnapshot ls = snap.Links[i];
                    if (!linkById.TryGetValue(ls.Id, out Link l)) continue;
                    l.SupplyFlow = Zone.Clamp01(ls.SupplyFlow);
                    l.EntrenchProgress = Zone.Clamp01(ls.EntrenchProgress);
                }
            }
            else
            {
                for (int i = 0; i < snap.Links.Length; i++)
                {
                    WarLinkSnapshot ls = snap.Links[i];
                    int nPts = ls.RoadPath != null ? ls.RoadPath.Length : 0;
                    var pts = nPts > 0 ? new (float X, float Z)[nPts] : Array.Empty<(float X, float Z)>();
                    for (int p = 0; p < nPts; p++)
                        pts[p] = (ls.RoadPath[p].X, ls.RoadPath[p].Z);
                    var l = new Link(ls.Id, ls.ZoneA, ls.ZoneB, pts, ls.LengthM, ls.SupplyFlow, ls.IsSeaOrAirFallback, ls.EntrenchProgress);
                    if (!linkById.ContainsKey(l.Id) && zoneById.ContainsKey(l.ZoneA) && zoneById.ContainsKey(l.ZoneB))
                    {
                        linkById.Add(l.Id, l);
                        links.Add(l);
                    }
                }
                links.Sort((a, b) => a.Id.CompareTo(b.Id));
            }
        }

        if (!mergeIntoStaticGraph)
        {
            PopulateZoneLinkIds();
            if (snap.GraphId != 0) GraphId = snap.GraphId;
        }

        ImportObjectives(snap.Objectives);

        if (snap.Groups != null)
            for (int i = 0; i < snap.Groups.Length; i++)
            {
                BattleGroup g = ImportGroup(snap.Groups[i]);
                groups.Add(g);
                if (g.Id >= nextGroupId) nextGroupId = g.Id + 1;
            }

        if (snap.AirPackages != null)
            for (int i = 0; i < snap.AirPackages.Length; i++)
            {
                WarAirPackage p = ImportAirPackage(snap.AirPackages[i]);
                airPackages.Add(p);
                if (p.Id >= nextAirPackageId) nextAirPackageId = p.Id + 1;
            }

        ApplyAirDoctrineSnapshots(snap.AirDoctrines);

        if (snap.Generals != null)
            for (int i = 0; i < snap.Generals.Length; i++)
                generals.Add(ImportGeneral(snap.Generals[i]));

        if (snap.ReconZones != null)
            for (int i = 0; i < snap.ReconZones.Length; i++)
                reconZones.Add(ImportReconZone(snap.ReconZones[i]));

        if (snap.Offensives != null)
            for (int i = 0; i < snap.Offensives.Length; i++)
            {
                WarOffensiveSnapshot os = snap.Offensives[i];
                offensives.Add(new Offensive(os.Id, os.Side, CloneInts(os.PathZoneIds), os.Phase, os.Progress, os.BuildUpRemainingS, os.IsAirAssault) { Wait = os.Wait, Assembled = os.Assembled });
            }

        if (snap.Pools != null)
            for (int i = 0; i < snap.Pools.Length; i++)
            {
                WarPoolSnapshot ps = snap.Pools[i];
                pools[ps.Side] = new Pool(ps.Balance, ps.IncomePerMin, ps.SpentTotal);
            }

        if (snap.Effects != null)
            for (int i = 0; i < snap.Effects.Length; i++)
            {
                WarEffectSnapshot es = snap.Effects[i];
                effects.Add(new Effect(es.Id, es.SourceId, es.TargetKind, es.TargetId, es.Stat, es.Op, es.Factor, es.UntilGameTime, es.Label));
            }

        ApplySideSnapshots(snap.Sides);
        ApplyContractSnapshots(snap.Contracts);
        ApplyWorldEventSnapshot(snap.WorldEvent);
        flares.Clear();
        if (snap.Flares != null)
            for (int i = 0; i < snap.Flares.Length; i++) flares.Add(snap.Flares[i]);

        GameTime = snap.GameTime;
        TopologyRevision = snap.TopologyRevision != 0 ? snap.TopologyRevision : TopologyRevision + 1;
        CountersRevision = snap.CountersRevision != 0 ? snap.CountersRevision : CountersRevision + 1;
        Revision = snap.Revision;
        cachedViewRevision = -1;
        cachedViewerRevision = -1;
    }

    public bool ApplyDelta(WarModelDelta delta)
    {
        if (delta == null) return false;
        if (delta.GraphId != 0 && GraphId != 0 && delta.GraphId != GraphId)
            return false;
        if (delta.BaseRevision != 0 && delta.BaseRevision != Revision)
            return false;

        bool ownerChanged = false;
        bool topologyDirty = delta.ObjectivesChanged;
        bool countersDirty = false;

        if (delta.ZoneDeltas != null)
        {
            for (int i = 0; i < delta.ZoneDeltas.Length; i++)
            {
                WarZoneDelta zd = delta.ZoneDeltas[i];
                if (!zoneById.TryGetValue(zd.ZoneId, out Zone z)) continue;
                bool wasContested = z.CandidateOwner != z.Owner && z.CaptureHoldSeconds > 0f;
                byte prevCandidate = z.CandidateOwner;
                if (z.Owner != zd.Owner)
                {
                    z.Owner = zd.Owner;
                    ownerChanged = true;
                }
                float nextStr = Zone.Clamp01(zd.Strength);
                if (MathF.Abs(z.Strength - nextStr) > WarRules.StrengthChangeEpsilon) z.Strength = nextStr;
                float nextSup = Zone.Clamp01(zd.Supply);
                if (MathF.Abs(z.Supply - nextSup) > WarRules.StrengthChangeEpsilon)
                    topologyDirty = true;
                z.Supply = nextSup;
                z.CaptureHoldSeconds = zd.CaptureHoldSeconds >= 0f ? zd.CaptureHoldSeconds : 0f;
                z.CandidateOwner = zd.CandidateOwner;
                bool nowContested = z.CandidateOwner != z.Owner && z.CaptureHoldSeconds > 0f;
                if (nowContested != wasContested || (nowContested && z.CandidateOwner != prevCandidate))
                    topologyDirty = true;
            }
        }

        if (delta.LinkDeltas != null)
        {
            for (int i = 0; i < delta.LinkDeltas.Length; i++)
            {
                WarLinkDelta ld = delta.LinkDeltas[i];
                if (linkById.TryGetValue(ld.LinkId, out Link l))
                {
                    float nextFlow = Zone.Clamp01(ld.SupplyFlow);
                    float nextEntrench = Zone.Clamp01(ld.EntrenchProgress);
                    if (MathF.Abs(l.SupplyFlow - nextFlow) > WarRules.StrengthChangeEpsilon ||
                        MathF.Abs(l.EntrenchProgress - nextEntrench) > WarRules.StrengthChangeEpsilon)
                        topologyDirty = true;
                    l.SupplyFlow = nextFlow;
                    l.EntrenchProgress = nextEntrench;
                }
            }
        }

        if (delta.Pools != null)
        {
            for (int i = 0; i < delta.Pools.Length; i++)
            {
                WarPoolSnapshot ps = delta.Pools[i];
                pools[ps.Side] = new Pool(ps.Balance, ps.IncomePerMin, ps.SpentTotal);
            }
        }

        if (delta.GroupDeltas != null && delta.GroupDeltas.Length > 0)
        {
            for (int i = 0; i < delta.GroupDeltas.Length; i++)
            {
                WarGroupDelta gd = delta.GroupDeltas[i];
                BattleGroup g = FindGroup(gd.GroupId);
                if (g == null) continue;
                g.X = float.IsFinite(gd.X) ? gd.X : g.X;
                g.Z = float.IsFinite(gd.Z) ? gd.Z : g.Z;
                g.Readiness = Zone.Clamp01(gd.Readiness);
                g.HeadingDeg = float.IsFinite(gd.HeadingDeg) ? gd.HeadingDeg : g.HeadingDeg;
                g.AliveCount = Math.Max(0, gd.AliveCount);
                g.IsSettledHold = gd.IsSettledHold;
                g.SpottedByMask = gd.SpottedByMask;
                g.Activity = gd.Activity;
                g.DestX = gd.DestX;
                g.DestZ = gd.DestZ;
                countersDirty = true;
            }
        }

        if (delta.AirPackageDeltas != null && delta.AirPackageDeltas.Length > 0)
        {
            for (int i = 0; i < delta.AirPackageDeltas.Length; i++)
            {
                WarAirPackageDelta pd = delta.AirPackageDeltas[i];
                if (!TryGetAirPackage(pd.PackageId, out WarAirPackage p)) continue;
                p.Phase = pd.Phase;
                p.X = float.IsFinite(pd.X) ? pd.X : p.X;
                p.Z = float.IsFinite(pd.Z) ? pd.Z : p.Z;
                p.HeadingDeg = float.IsFinite(pd.HeadingDeg) ? pd.HeadingDeg : p.HeadingDeg;
                p.AliveCount = Math.Max(0, pd.AliveCount);
                p.SpottedByMask = pd.SpottedByMask;
                countersDirty = true;
            }
        }

        if (delta.GeneralDeltas != null && delta.GeneralDeltas.Length > 0)
        {
            for (int i = 0; i < delta.GeneralDeltas.Length; i++)
            {
                WarGeneralDelta gd = delta.GeneralDeltas[i];
                WarGeneral g = FindGeneral(gd.GeneralId);
                if (g == null) continue;
                g.Status = gd.Status;
                g.X = float.IsFinite(gd.X) ? gd.X : g.X;
                g.Z = float.IsFinite(gd.Z) ? gd.Z : g.Z;
                g.TransitEtaS = gd.TransitEtaS >= 0f && float.IsFinite(gd.TransitEtaS) ? gd.TransitEtaS : 0f;
                g.SpottedByMask = gd.SpottedByMask;
                countersDirty = true;
            }
        }

        if (delta.OffensiveDeltas != null && delta.OffensiveDeltas.Length > 0)
        {
            for (int i = 0; i < delta.OffensiveDeltas.Length; i++)
            {
                WarOffensiveDelta od = delta.OffensiveDeltas[i];
                for (int o = 0; o < offensives.Count; o++)
                {
                    if (offensives[o].Id == od.OffensiveId)
                    {
                        float nextProg = Zone.Clamp01(od.Progress);
                        if (offensives[o].Phase != od.Phase || offensives[o].Wait != od.Wait ||
                            (int)(offensives[o].Assembled * 10f) != (int)(od.Assembled * 10f) ||
                            MathF.Abs(offensives[o].Progress - nextProg) > WarRules.StrengthChangeEpsilon)
                            topologyDirty = true;
                        offensives[o].Phase = od.Phase;
                        offensives[o].Progress = nextProg;
                        offensives[o].BuildUpRemainingS = od.BuildUpRemainingS >= 0f ? od.BuildUpRemainingS : 0f;
                        offensives[o].Wait = od.Wait;
                        offensives[o].Assembled = od.Assembled;
                        break;
                    }
                }
            }
        }

        if (delta.EffectsChanged)
        {
            effects.Clear();
            if (delta.Effects != null)
            {
                for (int i = 0; i < delta.Effects.Length; i++)
                {
                    WarEffectSnapshot es = delta.Effects[i];
                    effects.Add(new Effect(es.Id, es.SourceId, es.TargetKind, es.TargetId, es.Stat, es.Op, es.Factor, es.UntilGameTime, es.Label));
                }
            }
        }

        if (delta.ObjectivesChanged) ImportObjectives(delta.Objectives);

        if (delta.GroupsChanged)
        {
            groups.Clear();
            if (delta.Groups != null)
                for (int i = 0; i < delta.Groups.Length; i++) groups.Add(ImportGroup(delta.Groups[i]));
            countersDirty = true;
        }
        if (delta.AirPackagesChanged)
        {
            airPackages.Clear();
            if (delta.AirPackages != null)
                for (int i = 0; i < delta.AirPackages.Length; i++) airPackages.Add(ImportAirPackage(delta.AirPackages[i]));
            countersDirty = true;
        }
        if (delta.AirDoctrinesChanged)
            ApplyAirDoctrineSnapshots(delta.AirDoctrines);

        if (delta.GeneralsChanged)
        {
            generals.Clear();
            if (delta.Generals != null)
                for (int i = 0; i < delta.Generals.Length; i++) generals.Add(ImportGeneral(delta.Generals[i]));
            countersDirty = true;
        }
        if (delta.ReconChanged)
        {
            reconZones.Clear();
            if (delta.ReconZones != null)
                for (int i = 0; i < delta.ReconZones.Length; i++) reconZones.Add(ImportReconZone(delta.ReconZones[i]));
        }
        if (delta.AssetsIntelChanged)
            assetsIntel = ImportAssetsIntel(delta.AssetsIntel);
        if (delta.SidesChanged) ApplySideSnapshots(delta.Sides);
        if (delta.ContractsChanged) ApplyContractSnapshots(delta.Contracts);
        if (delta.WorldEventChanged) ApplyWorldEventSnapshot(delta.WorldEvent);
        if (delta.FlaresChanged)
        {
            flares.Clear();
            if (delta.Flares != null)
                for (int i = 0; i < delta.Flares.Length; i++) flares.Add(delta.Flares[i]);
        }

        GameTime = delta.GameTime;
        if (topologyDirty || ownerChanged)
            TopologyRevision = delta.TopologyRevision != 0 ? Math.Max(TopologyRevision + 1, delta.TopologyRevision) : TopologyRevision + 1;
        if (countersDirty)
            CountersRevision = delta.CountersRevision != 0 ? Math.Max(CountersRevision + 1, delta.CountersRevision) : CountersRevision + 1;
        Revision = delta.NewRevision != 0 ? delta.NewRevision : Revision + 1;
        cachedViewRevision = -1;
        cachedViewerRevision = -1;
        return true;
    }

    private void ApplySideSnapshots(WarSideSnapshot[] list)
    {
        sideStates.Clear();
        if (list == null) return;
        for (int i = 0; i < list.Length; i++)
        {
            WarSideSnapshot ss = list[i];
            if (ss.Side == 0) continue;
            WarSideState st = GetOrCreateSideState(ss.Side);
            st.Morale = Math.Clamp(ss.Morale, 0f, 100f);
            st.Doctrine = ss.Doctrine;
            if (ss.CategoryPoints != null && ss.CategoryPoints.Length == WarCategoryProduction.CategoryCount)
            {
                int sum = 0;
                for (int c = 0; c < WarCategoryProduction.CategoryCount; c++)
                {
                    int pts = Math.Clamp(ss.CategoryPoints[c], 0, WarCategoryProduction.MaxPointsPerCategory);
                    st.Production.Points[c] = pts;
                    sum += pts;
                }
                if (sum < WarCategoryProduction.MinTotalPoints)
                    st.Production.ResetDefaults();
            }
            st.Focus.ActiveFocusId = ss.ActiveFocusId;
            st.Focus.ActiveElapsedSec = MathF.Max(0f, ss.ActiveFocusElapsed);
            st.Focus.CompletedMask = ss.CompletedFocusMask;

            st.Production.IntactFactories = Math.Max(0, ss.IntactFactories);
            st.Production.DamagedFactories = Math.Max(0, ss.DamagedFactories);
            st.Production.SyntheticCapacity = MathF.Max(0f, ss.SyntheticFactories);
            if (ss.IndustrialEfficiencyPct > 0f)
            {
                st.Production.HasSyncedIndustrialEfficiency = true;
                st.Production.SyncedIndustrialEfficiencyPct = ss.IndustrialEfficiencyPct;
                st.Production.IndustrialEfficiencyPct = ss.IndustrialEfficiencyPct;
            }

            if (ss.GdpMillions > 0f)
            {
                st.Economy.Funds = MathF.Max(0f, ss.Funds);
                st.Economy.IncomePerMin = MathF.Max(0f, ss.IncomePerMin);
                st.Economy.UpkeepPerMin = MathF.Max(0f, ss.UpkeepPerMin);
                st.Economy.NetCashflowPerMin = st.Economy.IncomePerMin - st.Economy.UpkeepPerMin;
                st.Economy.GdpMillions = ss.GdpMillions;
                st.Economy.GdpGrowthPctPerMin = ss.GdpGrowthPctPerMin;
                st.Economy.ManpowerTotal = Math.Max(0, ss.ManpowerTotal);
                st.Economy.ManpowerFielded = Math.Max(0, ss.ManpowerFielded);
                st.Economy.ManpowerCasualties = Math.Max(0, ss.ManpowerCasualties);
                st.Economy.ManpowerReplenishPerMin = MathF.Max(0f, ss.ManpowerReplenishPerMin);
            }

            CopyInto(ss.CategoryStocks, st.Production.CategoryStocks);
            CopyInto(ss.CategoryUnitCounts, st.Production.CategoryUnitCounts);
            CopyInto(ss.CategoryBreakdowns, st.Production.CategoryBreakdowns);
            CopyInto(ss.GdpHistory, st.Economy.GdpHistory);
            CopyInto(ss.FundsHistory, st.Economy.FundsHistory);
            CopyInto(ss.IndustryHistory, st.Economy.IndustryHistory);
            CopyInto(ss.ManpowerHistory, st.Economy.ManpowerHistory);

            WarEconomyModel.TickSide(this, ss.Side, 0f, advanceFundsLocally: false);
            st.Production.IntactFactories = Math.Max(0, ss.IntactFactories);
            if (ss.IndustrialEfficiencyPct > 0f)
                st.Production.IndustrialEfficiencyPct = ss.IndustrialEfficiencyPct;
            if (ss.GdpMillions > 0f)
            {
                st.Economy.IncomePerMin = MathF.Max(0f, ss.IncomePerMin);
                st.Economy.UpkeepPerMin = MathF.Max(0f, ss.UpkeepPerMin);
                st.Economy.NetCashflowPerMin = st.Economy.IncomePerMin - st.Economy.UpkeepPerMin;
                st.Economy.GdpGrowthPctPerMin = ss.GdpGrowthPctPerMin;
                st.Economy.ManpowerFielded = Math.Max(0, ss.ManpowerFielded);
                st.Economy.ManpowerReplenishPerMin = MathF.Max(0f, ss.ManpowerReplenishPerMin);
            }
        }
    }

    private void ApplyContractSnapshots(WarContractSnapshot[] list)
    {
        contracts.Clear();
        if (list == null) return;
        for (int i = 0; i < list.Length; i++)
        {
            WarContractSnapshot cs = list[i];
            contracts.Add(new WarContract(
                cs.Id, cs.Side, cs.Kind, cs.TargetZoneId, cs.TargetLinkId,
                cs.SourceTag, cs.Title, cs.Detail, cs.TargetName, cs.X, cs.Z, cs.RadiusM,
                cs.Money, cs.Xp, cs.ExpiresAt, cs.Status, cs.Progress, cs.AcceptedByPlayerId, cs.AcceptedByName));
        }
    }

    private void ApplyWorldEventSnapshot(WarWorldEventSnapshot ws)
    {
        activeWorldEvent = new WarWorldEvent
        {
            Id = ws.Id ?? string.Empty,
            Title = ws.Title ?? string.Empty,
            Summary = ws.Summary ?? string.Empty,
            PosterId = ws.PosterId ?? string.Empty,
            TargetSide = ws.TargetSide,
            StartedAt = ws.StartedAt,
            EndsAt = ws.EndsAt,
        };
    }

    public WarSnapshotView ToSnapshotView()
    {
        if (cachedViewRevision == Revision && cachedViewSide == localViewerSide)
            return cachedView;

        PopulateSharedViewLists();

        WarGroupView[] groupArr = groups.Count > 0 ? new WarGroupView[groups.Count] : Array.Empty<WarGroupView>();
        for (int i = 0; i < groups.Count; i++) groupArr[i] = groups[i].ToView(viewerSide: 0);

        WarAirPackageView[] airArr = airPackages.Count > 0 ? new WarAirPackageView[airPackages.Count] : Array.Empty<WarAirPackageView>();
        for (int i = 0; i < airPackages.Count; i++) airArr[i] = airPackages[i].ToView(viewerSide: 0);

        WarAirDoctrineView[] docArr = BuildAirDoctrineViews();

        WarGeneralView[] generalArr = generals.Count > 0 ? new WarGeneralView[generals.Count] : Array.Empty<WarGeneralView>();
        spottedGeneralScratch.Clear();
        for (int i = 0; i < generals.Count; i++)
        {
            WarGeneral g = generals[i];
            generalArr[i] = g.ToView(localViewerSide);
            bool spottedForViewer = localViewerSide != 0
                ? g.Side != localViewerSide && g.IsAlive && g.IsSpottedBy(localViewerSide)
                : g.IsAlive && g.IsSpottedByAnyEnemy;
            if (spottedForViewer)
                spottedGeneralScratch.Add(new WarSpottedGeneralView(g.Id, g.Side, g.Name, g.X, g.Z, g.LastSpottedGameTime, g.IsInTransit));
        }

        reconZoneScratch.Clear();
        for (int i = 0; i < reconZones.Count; i++)
        {
            WarReconZone rz = reconZones[i];
            if (localViewerSide == 0 || rz.ViewerSide == localViewerSide)
                reconZoneScratch.Add(rz.ToView());
        }

        cachedViewRevision = Revision;
        cachedViewSide = localViewerSide;
        cachedView = new WarSnapshotView(
            Revision, TopologyRevision, CountersRevision, GameTime,
            zoneViews, linkViews, objectiveViews,
            offensiveViews, effectViews, contractViews, flareViews,
            activeWorldEvent.ToView(),
            groupArr,
            airArr,
            docArr,
            generalArr,
            reconZoneScratch.Count > 0 ? reconZoneScratch.ToArray() : Array.Empty<WarReconZoneView>(),
            spottedGeneralScratch.Count > 0 ? spottedGeneralScratch.ToArray() : Array.Empty<WarSpottedGeneralView>(),
            GetAssetsIntelForSide(localViewerSide));
        return cachedView;
    }

    /// <summary>
    /// Returns a strictly FOW-filtered snapshot view for <paramref name="viewerSide"/> (used on host by
    /// WarState.ViewerSnapshot so host UI never leaks the enemy's objectives, unspotted Battle Groups, Air Packages,
    /// Offensives or Generals, while server-side Support ops still read authoritative WarState.Snapshot).
    /// </summary>
    public WarSnapshotView ToViewerSnapshotView(byte viewerSide)
    {
        if (cachedViewerRevision == Revision && cachedViewerSide == viewerSide)
            return cachedViewerView;

        PopulateSharedViewLists();

        viewerObjectiveViews.Clear();
        for (int i = 0; i < objectiveViews.Count; i++)
            if (viewerSide != 0 && objectiveViews[i].Side == viewerSide) viewerObjectiveViews.Add(objectiveViews[i]);

        viewerOffensiveViews.Clear();
        viewerContractViews.Clear();
        viewerGroupScratch.Clear();
        viewerAirScratch.Clear();
        spottedGeneralScratch.Clear();
        reconZoneScratch.Clear();

        WarAirDoctrineView[] docArr = Array.Empty<WarAirDoctrineView>();
        WarGeneralView[] generalArr = Array.Empty<WarGeneralView>();
        WarTheaterAssetsIntelView viewerAssets = default;

        if (viewerSide != 0)
        {
            for (int i = 0; i < offensiveViews.Count; i++)
                if (offensiveViews[i].Side == viewerSide)
                    viewerOffensiveViews.Add(offensiveViews[i]);

            for (int i = 0; i < contractViews.Count; i++)
                if (contractViews[i].Side == viewerSide)
                    viewerContractViews.Add(contractViews[i]);

            for (int i = 0; i < groups.Count; i++)
            {
                BattleGroup g = groups[i];
                if (g.Side == viewerSide)
                {
                    viewerGroupScratch.Add(g.ToView(viewerSide));
                }
                else if (g.IsSpottedBy(viewerSide))
                {
                    WarGroupView v = g.ToView(viewerSide);
                    viewerGroupScratch.Add(new WarGroupView(
                        v.Id, v.Side, v.Name, v.Template, 0,
                        WarGroupMission.Objective, WarGroupStance.Balanced, v.Readiness,
                        v.AliveCount, v.MaxCount,
                        WarReconIntel.QuantizeIntelCoord(v.X), WarReconIntel.QuantizeIntelCoord(v.Z),
                        v.HeadingDeg, 0, v.IsAutoAdopted, v.IsSettledHold, v.SpottedByMask, Array.Empty<int>()));
                }
            }

            for (int i = 0; i < airPackages.Count; i++)
            {
                WarAirPackage p = airPackages[i];
                if (p.Side == viewerSide)
                {
                    viewerAirScratch.Add(p.ToView(viewerSide));
                }
                else if (p.IsSpottedBy(viewerSide))
                {
                    WarAirPackageView v = p.ToView(viewerSide);
                    viewerAirScratch.Add(new WarAirPackageView(
                        v.Id, v.Side, "HOSTILE FLIGHT", v.Kind, v.Phase, string.Empty, v.IsRotary,
                        0, 0, v.AliveCount, v.PlannedCount,
                        WarReconIntel.QuantizeIntelCoord(v.X), WarReconIntel.QuantizeIntelCoord(v.Z),
                        v.HeadingDeg, 0f, 0f, 0, false, v.SpottedByMask));
                }
            }

            docArr = BuildAirDoctrineViews(viewerSide, redactUnassigned: true);

            if (generals.Count > 0)
            {
                generalArr = new WarGeneralView[generals.Count];
                for (int i = 0; i < generals.Count; i++)
                {
                    WarGeneral g = generals[i];
                    if (g.Side != viewerSide && !g.IsSpottedBy(viewerSide))
                    {
                        generalArr[i] = new WarGeneralView(
                            g.Id, g.Side, g.Name, g.RankTitle, g.Trait, g.BonusSummary,
                            WarGeneralAttachmentKind.Unassigned, 0, WarGeneralStatus.Ready,
                            0f, 0f, 0f, 0, spottedByEnemy: false);
                    }
                    else
                    {
                        generalArr[i] = g.ToView(viewerSide);
                        if (g.Side != viewerSide && g.IsAlive && g.IsSpottedBy(viewerSide))
                            spottedGeneralScratch.Add(new WarSpottedGeneralView(g.Id, g.Side, g.Name, g.X, g.Z, g.LastSpottedGameTime, g.IsInTransit));
                    }
                }
            }

            for (int i = 0; i < reconZones.Count; i++)
            {
                WarReconZone rz = reconZones[i];
                if (rz.ViewerSide == viewerSide)
                    reconZoneScratch.Add(rz.ToView());
            }

            viewerAssets = GetAssetsIntelForSide(viewerSide);
        }

        cachedViewerRevision = Revision;
        cachedViewerSide = viewerSide;
        cachedViewerView = new WarSnapshotView(
            Revision, TopologyRevision, CountersRevision, GameTime,
            zoneViews, linkViews, viewerObjectiveViews,
            viewerOffensiveViews, effectViews, viewerContractViews, flareViews,
            activeWorldEvent.ToView(),
            viewerGroupScratch.Count > 0 ? viewerGroupScratch.ToArray() : Array.Empty<WarGroupView>(),
            viewerAirScratch.Count > 0 ? viewerAirScratch.ToArray() : Array.Empty<WarAirPackageView>(),
            docArr,
            generalArr,
            reconZoneScratch.Count > 0 ? reconZoneScratch.ToArray() : Array.Empty<WarReconZoneView>(),
            spottedGeneralScratch.Count > 0 ? spottedGeneralScratch.ToArray() : Array.Empty<WarSpottedGeneralView>(),
            viewerAssets);
        return cachedViewerView;
    }

    private void PopulateSharedViewLists()
    {
        zoneViews.Clear();
        for (int i = 0; i < zones.Count; i++)
        {
            Zone z = zones[i];
            zoneViews.Add(new WarZoneView(z.Id, z.Name, z.Kind, z.X, z.Z, z.RadiusM, z.Owner, z.CandidateOwner, z.Strength, z.Supply, z.CaptureHoldSeconds));
        }

        linkViews.Clear();
        for (int i = 0; i < links.Count; i++)
        {
            Link l = links[i];
            zoneById.TryGetValue(l.ZoneA, out Zone za);
            zoneById.TryGetValue(l.ZoneB, out Zone zb);
            bool contested = za != null && zb != null && za.Owner != zb.Owner;
            (WarPoint holdA, WarPoint holdB) = contested ? RoadGeometry.HoldPoints(l, za, zb) : default;
            linkViews.Add(new WarLinkView(l.Id, l.ZoneA, l.ZoneB, l.LengthM, l.SupplyFlow, l.IsSeaOrAirFallback, contested, l.GetSnapshotRoadPoints(), l.EntrenchProgress, holdA, holdB));
        }

        objectiveViews.Clear();
        for (int i = 0; i < objectives.Count; i++)
        {
            WarObjective o = objectives[i];
            int count = GroupsAt(o.Side, o.ZoneId, out int units);
            WarGeneral general = CommanderAt(o.Side, o.ZoneId);
            objectiveViews.Add(new WarObjectiveView(
                o.ZoneId, o.Side, o.Task, o.Directive, o.Aggressiveness, o.PlanSentence, count, units,
                general?.Id ?? 0, general?.Name, general?.Trait ?? WarCommanderTrait.None, o.FrozenUntilGameTime,
                EntrenchedAt(zoneById[o.ZoneId]), o.OwnPower, o.EnemyPower, o.Pressed));
        }

        offensiveViews.Clear();
        for (int i = 0; i < offensives.Count; i++)
        {
            Offensive o = offensives[i];
            offensiveViews.Add(new WarOffensiveView(o.Id, o.Side, o.Phase, o.Progress, o.BuildUpRemainingS, o.IsAirAssault, o.GetSnapshotPathZoneIds(), o.Wait, o.Assembled));
        }

        effectViews.Clear();
        for (int i = 0; i < effects.Count; i++)
        {
            Effect e = effects[i];
            effectViews.Add(new WarEffectView(e.Id, e.SourceId, e.TargetKind, e.TargetId, e.Stat, e.Op, e.Factor, e.UntilGameTime, e.Label));
        }

        contractViews.Clear();
        for (int i = 0; i < contracts.Count; i++) contractViews.Add(contracts[i].ToView());

        flareViews.Clear();
        for (int i = 0; i < flares.Count; i++)
        {
            WarBattleFlare fl = flares[i];
            if (GameTime < fl.UntilGameTime) flareViews.Add(new WarBattleFlareView(fl.X, fl.Z, fl.ZoneId, fl.Side, fl.UntilGameTime));
        }
    }

    private WarAirDoctrineView[] BuildAirDoctrineViews(byte viewerSide = 0, bool redactUnassigned = false)
    {
        if (airDoctrines.Count == 0 || (redactUnassigned && viewerSide == 0))
            return Array.Empty<WarAirDoctrineView>();
        var list = new List<WarAirDoctrineView>(airDoctrines.Count);
        for (int i = 0; i < airDoctrines.Count; i++)
        {
            WarAirDoctrineState d = airDoctrines[i];
            if (viewerSide != 0 && d.Side != viewerSide) continue;
            int activePkgs = 0, activeAc = 0;
            for (int p = 0; p < airPackages.Count; p++)
            {
                if (airPackages[p].Side == d.Side && airPackages[p].AliveCount > 0)
                {
                    activePkgs++;
                    activeAc += airPackages[p].AliveCount;
                }
            }
            int maxAc = 16, readyFixed = 0, readyRotary = 0;
            if (airDoctrineTelemetryBySide.TryGetValue(d.Side, out WarAirDoctrineSnapshot tel))
            {
                if (tel.MaxAircraft > 0) maxAc = tel.MaxAircraft;
                readyFixed = tel.ReadyAirframesFixed;
                readyRotary = tel.ReadyAirframesRotary;
            }
            list.Add(new WarAirDoctrineView(d.Side, d.Priority, d.FormationSize, activePkgs, activeAc, maxAc, readyFixed, readyRotary));
        }
        return list.Count > 0 ? list.ToArray() : Array.Empty<WarAirDoctrineView>();
    }

    /// <summary>How far the ground on the fought-over roads of a town is dug, on average.</summary>
    private float EntrenchedAt(Zone town)
    {
        float sum = 0f;
        int roads = 0;
        for (int i = 0; i < town.LinkIds.Length; i++)
        {
            if (!linkById.TryGetValue(town.LinkIds[i], out Link road) || road.IsSeaOrAirFallback ||
                zoneById[road.ZoneA].Owner == zoneById[road.ZoneB].Owner) continue;
            sum += road.EntrenchProgress;
            roads++;
        }
        return roads > 0 ? Zone.Clamp01(sum / roads) : 0f;
    }

    public bool TryGetZoneView(int zoneId, out WarZoneView view)
    {
        if (zoneById.TryGetValue(zoneId, out Zone z))
        {
            view = new WarZoneView(
                z.Id, z.Name, z.Kind, z.X, z.Z, z.RadiusM,
                z.Owner, z.CandidateOwner, z.Strength, z.Supply, z.CaptureHoldSeconds);
            return true;
        }
        view = default;
        return false;
    }

    public bool TryGetPoolView(byte side, out WarPoolView view)
    {
        if (pools.TryGetValue(side, out Pool p))
        {
            view = new WarPoolView(p.Balance, p.IncomePerMin, p.SpentTotal);
            return true;
        }
        view = default;
        return false;
    }

    private void PopulateZoneLinkIds()
    {
        var temp = new List<int>(8);
        for (int i = 0; i < zones.Count; i++)
        {
            Zone z = zones[i];
            temp.Clear();
            for (int j = 0; j < links.Count; j++)
            {
                Link l = links[j];
                if (l.ZoneA == z.Id || l.ZoneB == z.Id)
                    temp.Add(l.Id);
            }
            z.LinkIds = temp.Count > 0 ? temp.ToArray() : Array.Empty<int>();
        }
    }

    private static int[] CloneInts(int[] src)
    {
        if (src == null || src.Length == 0) return Array.Empty<int>();
        var copy = new int[src.Length];
        Array.Copy(src, copy, src.Length);
        return copy;
    }

    private static float[] CloneFloats(float[] src)
    {
        if (src == null || src.Length == 0) return Array.Empty<float>();
        var copy = new float[src.Length];
        Array.Copy(src, copy, src.Length);
        return copy;
    }

    private static string[] CloneStrings(string[] src)
    {
        if (src == null || src.Length == 0) return Array.Empty<string>();
        var copy = new string[src.Length];
        for (int i = 0; i < src.Length; i++) copy[i] = src[i] ?? string.Empty;
        return copy;
    }

    private static void CopyInto(int[] src, int[] dst)
    {
        if (src == null || dst == null) return;
        int n = Math.Min(src.Length, dst.Length);
        for (int i = 0; i < n; i++) dst[i] = src[i];
    }

    private static void CopyInto(float[] src, float[] dst)
    {
        if (src == null || dst == null) return;
        int n = Math.Min(src.Length, dst.Length);
        for (int i = 0; i < n; i++) dst[i] = src[i];
    }

    private static void CopyInto(string[] src, string[] dst)
    {
        if (src == null || dst == null) return;
        int n = Math.Min(src.Length, dst.Length);
        for (int i = 0; i < n; i++) dst[i] = src[i] ?? string.Empty;
    }
}
