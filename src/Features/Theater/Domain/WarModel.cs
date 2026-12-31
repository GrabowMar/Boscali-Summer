using System;
using System.Collections.Generic;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Theater.Domain;

/// <summary>
/// Whole state of the strategic sector war: zones, road links, dynamic strategic sectors, battle groups,
/// named generals, OPS pools, active effects, economy/production, and pilot sortie contracts.
/// </summary>
internal sealed partial class WarModel
{
    private readonly Dictionary<int, Zone> zoneById = new Dictionary<int, Zone>(32);
    private readonly List<Zone> zones = new List<Zone>(32);
    private readonly Dictionary<int, Link> linkById = new Dictionary<int, Link>(64);
    private readonly List<Link> links = new List<Link>(64);
    private readonly List<BattleGroup> groups = new List<BattleGroup>(32);
    private readonly Dictionary<int, BattleGroup> groupById = new Dictionary<int, BattleGroup>(32);
    private readonly Dictionary<BattleGroup, int> postTowns = new Dictionary<BattleGroup, int>(16);
    private readonly List<WarGeneral> generals = new List<WarGeneral>(16);
    private readonly Dictionary<int, WarGeneral> generalById = new Dictionary<int, WarGeneral>(16);
    private readonly Dictionary<byte, Pool> pools = new Dictionary<byte, Pool>(4);
    private readonly List<Effect> effects = new List<Effect>(16);
    private readonly Dictionary<byte, WarSideState> sideStates = new Dictionary<byte, WarSideState>(4);
    private readonly List<WarContract> contracts = new List<WarContract>(16);
    private byte localViewerSide;

    // Pre-allocated Core.State view caches so WarState.Snapshot reads allocate minimal garbage.
    private readonly List<WarZoneView> zoneViews = new List<WarZoneView>(32);
    private readonly List<WarLinkView> linkViews = new List<WarLinkView>(64);
    private readonly List<WarEffectView> effectViews = new List<WarEffectView>(16);
    private readonly List<WarContractView> contractViews = new List<WarContractView>(16);
    private readonly List<WarContractView> viewerContractViews = new List<WarContractView>(16);
    private readonly List<WarGroupView> viewerGroupScratch = new List<WarGroupView>(32);
    private readonly List<byte> ownerScratch = new List<byte>(4);
    private int cachedViewRevision = -1;
    private byte cachedViewSide;
    private WarSnapshotView cachedView = WarSnapshotView.Empty;
    private int cachedViewerRevision = -1;
    private byte cachedViewerSide;
    private WarSnapshotView cachedViewerView = WarSnapshotView.Empty;
    private int nextGroupId = 1;
    private int nextContractId = 1;
    private int nextInternalEffectId = 500000;
    private int batchDepth;
    private bool batchDirty;
    private bool batchTopologyDirty;
    private bool batchCountersDirty;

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
    public IReadOnlyList<BattleGroup> Groups => groups;
    public IReadOnlyList<WarGeneral> Generals => generals;
    public IReadOnlyDictionary<byte, Pool> Pools => pools;
    public IReadOnlyList<Effect> Effects => effects;
    public IReadOnlyDictionary<byte, WarSideState> SideStates => sideStates;
    public IReadOnlyList<WarContract> Contracts => contracts;
    /// <summary>Host only: accepted contracts whose time ran out, until the war service has settled them.</summary>
    public readonly List<WarContract> LapsedContracts = new List<WarContract>(2);

    public void Reset()
    {
        zoneById.Clear();
        zones.Clear();
        linkById.Clear();
        links.Clear();
        ClearSectors();
        groups.Clear();
        groupById.Clear();
        postTowns.Clear();
        generals.Clear();
        generalById.Clear();
        pools.Clear();
        effects.Clear();
        sideStates.Clear();
        contracts.Clear();
        LapsedContracts.Clear();
        ownerScratch.Clear();
        nextGroupId = 1;
        nextContractId = 1;
        nextInternalEffectId = 500000;
        batchDepth = 0;
        batchDirty = batchTopologyDirty = batchCountersDirty = false;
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
        RebuildSectorsFromGraph();
        GraphId++;
        GameTime = gameTime;
        EnsureOwnedSideStates();
        RefreshSectorRollups();
        TopologyRevision++;
        CountersRevision++;
        Revision++;
        cachedViewRevision = -1;
        cachedViewerRevision = -1;
    }

    private void EnsureOwnedSideStates()
    {
        CollectOwnersInto(ownerScratch);
        for (int i = 0; i < ownerScratch.Count; i++)
        {
            byte owner = ownerScratch[i];
            WarEconomyModel.EnsureSideInitialized(this, owner);
            WarCategoryProduction.RecomputeDerivedMetrics(this, owner);
        }
    }

    public bool TryGetZone(int zoneId, out Zone zone) => zoneById.TryGetValue(zoneId, out zone);
    public bool TryGetLink(int linkId, out Link link) => linkById.TryGetValue(linkId, out link);
    public bool TryGetPool(byte side, out Pool pool) => pools.TryGetValue(side, out pool);

    public void SetPool(byte side, Pool pool)
    {
        if (pools.TryGetValue(side, out Pool e) && MathF.Abs(e.Balance - pool.Balance) <= 1e-4f &&
            MathF.Abs(e.IncomePerMin - pool.IncomePerMin) <= 1e-4f && MathF.Abs(e.SpentTotal - pool.SpentTotal) <= 1e-4f) return;
        pools[side] = pool;
        BumpRevision();
    }

    public bool SetZoneOwner(int zoneId, byte newOwner)
    {
        if (!zoneById.TryGetValue(zoneId, out Zone zone)) return false;
        bool changed = zone.Owner != newOwner;
        zone.CandidateOwner = 0;
        zone.CaptureHoldSeconds = 0f;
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
        zone.Strength = cs;
        zone.Supply = cp;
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
                BumpRevision(topology: true);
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

    public List<byte> CollectOwners()
    {
        var sides = new List<byte>(3);
        CollectOwnersInto(sides);
        return sides;
    }

    internal void CollectOwnersInto(List<byte> sides)
    {
        sides.Clear();
        for (int i = 0; i < zones.Count; i++)
        {
            byte owner = zones[i].Owner;
            if (owner != 0 && !sides.Contains(owner)) sides.Add(owner);
        }
        if (sides.Count == 2)
        {
            if (sides[0] > sides[1]) (sides[0], sides[1]) = (sides[1], sides[0]);
        }
        else if (sides.Count > 2)
        {
            sides.Sort();
        }
    }

    private void OnOwnerChanged(Zone town, byte lostBy)
    {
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
                bool ours = zoneById.TryGetValue(g.TargetZoneId, out Zone tz) && tz.Owner == g.Side;
                bool goesIn = g.GoesIn;
                bool stays = goesIn || (ours && g.TargetZoneId != town.Id);
                Assign(g, g.Mission, stays ? g.TargetZoneId : NearestOwnTown(g.Side, g.X, g.Z)?.Id ?? 0, 0);
                g.GoesIn = goesIn && !ours;
            }
        }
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

    public bool LeadsAcross(int roadId, byte side) =>
        linkById.TryGetValue(roadId, out Link road) && !road.IsSeaOrAirFallback &&
        zoneById[road.ZoneA].Owner == side != (zoneById[road.ZoneB].Owner == side);

    public int AllocateGroupId()
    {
        while (true)
        {
            int cand = nextGroupId++;
            if (!groupById.ContainsKey(cand)) return cand;
        }
    }

    public BattleGroup FindGroup(int groupId) =>
        groupById.TryGetValue(groupId, out BattleGroup group) ? group : null;

    public bool TryGetGroup(int groupId, out BattleGroup group) =>
        groupById.TryGetValue(groupId, out group);

    public void UpsertGroup(BattleGroup group, bool topologyChange = false)
    {
        if (group == null) return;
        if (group.AssignedSectorId == 0 && group.TargetZoneId > 0)
            group.AssignedSectorId = GetSectorIdOfZone(group.TargetZoneId);
        if (groupById.TryGetValue(group.Id, out BattleGroup existing))
        {
            if (!ReferenceEquals(existing, group))
            {
                for (int i = 0; i < groups.Count; i++)
                    if (groups[i].Id == group.Id) { groups[i] = group; break; }
                groupById[group.Id] = group;
            }
        }
        else
        {
            if (group.Id >= nextGroupId) nextGroupId = group.Id + 1;
            groups.Add(group);
            groupById.Add(group.Id, group);
            group.Lane = FreeLane(group);
        }
        BumpRevision(topology: topologyChange, counters: true);
    }

    public bool RemoveGroup(int groupId)
    {
        if (!groupById.TryGetValue(groupId, out BattleGroup existing)) return false;
        groupById.Remove(groupId);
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
        postTowns.Remove(existing);
        BumpRevision(counters: true);
        return true;
    }

    public bool StandsAtPosts(BattleGroup group) =>
        postTowns.TryGetValue(group, out int town) && group.Mission == WarGroupMission.Garrison && group.TargetZoneId == town &&
        zoneById.TryGetValue(town, out Zone zone) && zone.Owner == group.Side;

    public bool LeftPosts(BattleGroup group) => !StandsAtPosts(group) && postTowns.Remove(group);

    public void Assign(BattleGroup group, WarGroupMission mission, int zoneId, int roadId = 0)
    {
        if (group.Mission == mission && group.TargetZoneId == zoneId && group.RoadId == roadId) return;
        group.Mission = mission;
        group.TargetZoneId = zoneId;
        group.RoadId = roadId;
        group.Lane = FreeLane(group);
        group.GoesIn = group.IsSettledHold = false;
        if (group.AssignedSectorId == 0 && zoneId > 0)
            group.AssignedSectorId = GetSectorIdOfZone(zoneId);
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
        WarGroupMission mission = atPosts ? WarGroupMission.Garrison : WarGroupCatalog.GetGroupTemplate(template).DefaultMission;
        if (mission == WarGroupMission.Objective) mission = WarGroupMission.Reserve;

        int sectorId = GetSectorIdOfZone(nearestZoneId);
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
            unitIds: ids,
            assignedSectorId: sectorId,
            sectorOrder: mission == WarGroupMission.Reserve ? WarSectorOrderKind.Reserve : WarSectorOrderKind.Garrison);
        if (atPosts) postTowns[group] = nearestZoneId;
        UpsertGroup(group, topologyChange: false);
        return group;
    }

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

    public WarGeneral FindGeneral(int generalId) =>
        generalById.TryGetValue(generalId, out WarGeneral general) ? general : null;

    public WarGeneral CommanderAtSector(byte side, int sectorId)
    {
        for (int i = 0; i < generals.Count; i++)
        {
            WarGeneral g = generals[i];
            if (g.Side == side && g.IsAlive && g.AttachmentKind == WarGeneralAttachmentKind.Sector && g.AttachmentTargetId == sectorId)
                return g;
        }
        return null;
    }

    public void UpsertGeneral(WarGeneral general)
    {
        if (general == null) return;
        if (generalById.TryGetValue(general.Id, out WarGeneral existing))
        {
            if (!ReferenceEquals(existing, general))
            {
                for (int i = 0; i < generals.Count; i++)
                    if (generals[i].Id == general.Id) { generals[i] = general; break; }
                generalById[general.Id] = general;
            }
            BumpRevision();
            return;
        }
        generalById.Add(general.Id, general);
        generals.Add(general);
        generals.Sort((a, b) => a.Id.CompareTo(b.Id));
        BumpRevision();
    }

    public void AddOrUpdateEffect(Effect effect)
    {
        if (effect == null) return;
        for (int i = 0; i < effects.Count; i++) if (effects[i].Id == effect.Id) { effects[i] = effect; BumpRevision(); return; }
        effects.Add(effect);
        BumpRevision();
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

    public int TickEffects(float gameTime)
    {
        GameTime = gameTime;
        int removed = ZoneCaptureRules.PruneExpiredEffects(effects, gameTime);
        if (removed > 0) BumpRevision();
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

    public void UpsertContract(WarContract contract)
    {
        if (contract == null) return;
        if (contract.SectorId == 0 && contract.TargetZoneId > 0)
            contract.SectorId = GetSectorIdOfZone(contract.TargetZoneId);
        for (int i = 0; i < contracts.Count; i++) if (contracts[i].Id == contract.Id) { contracts[i] = contract; BumpRevision(); return; }
        contracts.Add(contract);
        BumpRevision();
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

    public float SideStat(byte side, string stat) => EvaluateStat(WarEffectTargetKind.Side, side, stat, 1f, out _);

    internal struct WarStatAccum
    {
        public float AddSum;
        public float MultProd;
        public bool Frozen;
        public float Apply(float baseValue) => (baseValue + AddSum) * MultProd;
    }

    internal static long PackEffectStatKey(WarEffectTargetKind targetKind, int targetId) =>
        ((long)(byte)targetKind << 32) | (uint)targetId;

    internal void IndexEffectStat(string stat, Dictionary<long, WarStatAccum> dest)
    {
        dest.Clear();
        if (effects.Count == 0 || string.IsNullOrEmpty(stat)) return;
        float now = GameTime;
        for (int i = 0; i < effects.Count; i++)
        {
            Effect e = effects[i];
            if (e == null || ZoneCaptureRules.IsExpired(e, now)) continue;
            if (!string.Equals(e.Stat, stat, StringComparison.OrdinalIgnoreCase)) continue;
            long key = PackEffectStatKey(e.TargetKind, e.TargetId);
            if (!dest.TryGetValue(key, out WarStatAccum acc))
                acc = new WarStatAccum { MultProd = 1f };
            switch (e.Op)
            {
                case WarEffectOp.Add:
                    if (float.IsFinite(e.Factor)) acc.AddSum += e.Factor;
                    break;
                case WarEffectOp.Multiply:
                    if (float.IsFinite(e.Factor)) acc.MultProd *= e.Factor;
                    break;
                case WarEffectOp.Freeze:
                    acc.Frozen = true;
                    break;
            }
            dest[key] = acc;
        }
    }

    internal static float EvalIndexed(
        Dictionary<long, WarStatAccum> index,
        WarEffectTargetKind targetKind,
        int targetId,
        float baseValue,
        out bool frozen)
    {
        if (index.TryGetValue(PackEffectStatKey(targetKind, targetId), out WarStatAccum acc))
        {
            frozen = acc.Frozen;
            return acc.Apply(baseValue);
        }
        frozen = false;
        return baseValue;
    }

    public WarGraphSnapshot ExportGraphSnapshot()
    {
        var graph = new WarGraphSnapshot
        {
            GraphId = GraphId,
            Zones = new WarZoneStaticSnapshot[zones.Count],
            Links = new WarLinkStaticSnapshot[links.Count],
            Sectors = ExportStaticSectors(),
            SectorLinks = ExportStaticSectorLinks(),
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

        if (graph.Zones != null)
        {
            for (int i = 0; i < graph.Zones.Length; i++)
            {
                WarZoneStaticSnapshot zs = graph.Zones[i];
                var z = new Zone(zs.Id, zs.Name, zs.Kind, zs.X, zs.Z, 0, 0.5f, 1f, zs.RadiusM, zs.LinkIds);
                if (!zoneById.ContainsKey(z.Id)) { zoneById.Add(z.Id, z); zones.Add(z); }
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
                var l = new Link(ls.Id, ls.ZoneA, ls.ZoneB, pts, ls.LengthM, 1f, ls.IsSeaOrAirFallback);
                if (!linkById.ContainsKey(l.Id) && zoneById.ContainsKey(l.ZoneA) && zoneById.ContainsKey(l.ZoneB))
                {
                    linkById.Add(l.Id, l);
                    links.Add(l);
                }
            }
            links.Sort((a, b) => a.Id.CompareTo(b.Id));
        }

        PopulateZoneLinkIds();
        if (graph.Sectors != null && graph.Sectors.Length > 0)
        {
            var staticSectors = new List<Sector>(graph.Sectors.Length);
            for (int i = 0; i < graph.Sectors.Length; i++)
            {
                SectorStaticSnapshot ss = graph.Sectors[i];
                staticSectors.Add(new Sector(
                    ss.Id, ss.Code, ss.Name, ss.StructuralArchetype, ss.AnchorZoneId,
                    CloneInts(ss.ZoneIds), CloneInts(ss.NeighborSectorIds),
                    ss.CenterX, ss.CenterZ, ss.AirbaseCount, ss.FactoryCount, ss.PortCount,
                    ss.AnchorKind));
            }
            var staticLinks = new List<SectorLink>(graph.SectorLinks != null ? graph.SectorLinks.Length : 0);
            if (graph.SectorLinks != null)
            {
                for (int i = 0; i < graph.SectorLinks.Length; i++)
                {
                    SectorLinkStaticSnapshot sl = graph.SectorLinks[i];
                    staticLinks.Add(new SectorLink(sl.Id, sl.SectorA, sl.SectorB, CloneInts(sl.ZoneLinkIds), sl.IsSeaOrAirOnly, sl.ShortestLengthM));
                }
            }
            ApplyPartitionResult(WarSectorPartitioner.RebuildFromStatic(staticSectors, staticLinks));
        }
        else
        {
            RebuildSectorsFromGraph();
        }

        GraphId = graph.GraphId;
        TopologyRevision++;
        CountersRevision++;
        Revision++;
        cachedViewRevision = -1;
        cachedViewerRevision = -1;
    }

    public WarModelSnapshot ExportSnapshot(bool includeStaticGraph = true)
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
            Sectors = ExportDynamicSectors(0),
            SectorOrders = ExportSectorOrders(),
            Groups = new WarGroupSnapshot[groups.Count],
            Generals = new WarGeneralSnapshot[generals.Count],
            Pools = new WarPoolSnapshot[pools.Count],
            Effects = ExportEffects(),
            Sides = ExportSides(),
            Contracts = ExportContracts(),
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
            snap.Links[i] = new WarLinkSnapshot
            {
                Id = l.Id,
                ZoneA = l.ZoneA,
                ZoneB = l.ZoneB,
                RoadPath = includeStaticGraph ? l.GetSnapshotRoadPoints() : Array.Empty<WarPoint>(),
                LengthM = l.LengthM,
                SupplyFlow = l.SupplyFlow,
                IsSeaOrAirFallback = l.IsSeaOrAirFallback,
                EntrenchProgress = l.EntrenchProgress,
            };
        }

        for (int i = 0; i < groups.Count; i++) snap.Groups[i] = ExportGroup(groups[i]);
        for (int i = 0; i < generals.Count; i++) snap.Generals[i] = ExportGeneral(generals[i]);

        int poolIdx = 0;
        foreach (KeyValuePair<byte, Pool> kvp in pools)
            snap.Pools[poolIdx++] = new WarPoolSnapshot { Side = kvp.Key, Balance = kvp.Value.Balance, IncomePerMin = kvp.Value.IncomePerMin, SpentTotal = kvp.Value.SpentTotal };
        return snap;
    }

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

    internal static WarGroupSnapshot ExportGroup(BattleGroup g) => new()
    {
        Id = g.Id, Side = g.Side, Name = g.Name, Template = g.Template, TargetZoneId = g.TargetZoneId,
        AssignedSectorId = g.AssignedSectorId, SectorOrder = g.SectorOrder,
        Mission = g.Mission, Stance = g.Stance, Readiness = g.Readiness, AliveCount = g.AliveCount,
        MaxCount = g.MaxCount, X = g.X, Z = g.Z, HeadingDeg = g.HeadingDeg, LeaderUnitId = g.LeaderUnitId,
        IsAutoAdopted = g.IsAutoAdopted, IsSettledHold = g.IsSettledHold, SpottedByMask = g.SpottedByMask,
        UnitIds = CloneInts(g.UnitIds), Activity = g.Activity, DestX = g.DestX, DestZ = g.DestZ,
    };

    private static BattleGroup ImportGroup(WarGroupSnapshot gs) => new(
        gs.Id, gs.Side, gs.Name, gs.Template, gs.TargetZoneId,
        gs.Mission, gs.Stance, gs.Readiness, gs.AliveCount, gs.MaxCount, gs.X, gs.Z,
        gs.HeadingDeg, gs.LeaderUnitId, gs.IsAutoAdopted, gs.IsSettledHold, gs.SpottedByMask,
        CloneInts(gs.UnitIds), assignedSectorId: gs.AssignedSectorId, sectorOrder: gs.SectorOrder)
    {
        Activity = gs.Activity, DestX = gs.DestX, DestZ = gs.DestZ,
    };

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

    internal WarSideSnapshot[] ExportSides()
    {
        if (sideStates.Count == 0) return Array.Empty<WarSideSnapshot>();
        var list = new WarSideSnapshot[sideStates.Count];
        int idx = 0;
        foreach (WarSideState st in sideStates.Values) list[idx++] = ExportSide(st);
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
                TargetLinkId = c.TargetLinkId, SectorId = c.SectorId, SourceTag = c.SourceTag,
                Title = c.Title, Detail = c.Detail, TargetName = c.TargetName,
                X = c.X, Z = c.Z, RadiusM = c.RadiusM, Money = c.Money, Xp = c.Xp,
                Progress = c.Progress, ExpiresAt = c.ExpiresAt, Status = c.Status,
                AcceptedByPlayerId = c.AcceptedByPlayerId, AcceptedByName = c.AcceptedByName,
            };
        }
        return list;
    }

    private static WarSideSnapshot ExportSide(WarSideState st) => new()
    {
        Side = st.Side,
        CategoryPoints = CloneInts(st.Production.Points),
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
        groupById.Clear();
        generals.Clear();
        generalById.Clear();
        pools.Clear();
        effects.Clear();
        sideStates.Clear();
        contracts.Clear();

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
                    var z = new Zone(zs.Id, zs.Name, zs.Kind, zs.X, zs.Z, zs.Owner, zs.Strength, zs.Supply, zs.RadiusM, zs.LinkIds, zs.CaptureHoldSeconds, zs.CandidateOwner);
                    if (!zoneById.ContainsKey(z.Id)) { zoneById.Add(z.Id, z); zones.Add(z); }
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
                    for (int p = 0; p < nPts; p++) pts[p] = (ls.RoadPath[p].X, ls.RoadPath[p].Z);
                    var l = new Link(ls.Id, ls.ZoneA, ls.ZoneB, pts, ls.LengthM, ls.SupplyFlow, ls.IsSeaOrAirFallback, ls.EntrenchProgress);
                    if (!linkById.ContainsKey(l.Id) && zoneById.ContainsKey(l.ZoneA) && zoneById.ContainsKey(l.ZoneB))
                    { linkById.Add(l.Id, l); links.Add(l); }
                }
                links.Sort((a, b) => a.Id.CompareTo(b.Id));
            }
        }

        if (!mergeIntoStaticGraph)
        {
            PopulateZoneLinkIds();
            RebuildSectorsFromGraph();
            if (snap.GraphId != 0) GraphId = snap.GraphId;
        }

        ApplyDynamicSectors(snap.Sectors);
        ApplySectorOrders(snap.SectorOrders);

        if (snap.Groups != null)
            for (int i = 0; i < snap.Groups.Length; i++)
            {
                BattleGroup g = ImportGroup(snap.Groups[i]);
                groups.Add(g);
                groupById.TryAdd(g.Id, g);
                if (g.Id >= nextGroupId) nextGroupId = g.Id + 1;
            }

        if (snap.Generals != null)
            for (int i = 0; i < snap.Generals.Length; i++)
            {
                WarGeneral g = ImportGeneral(snap.Generals[i]);
                generals.Add(g);
                generalById.TryAdd(g.Id, g);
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
        if (delta.GraphId != 0 && GraphId != 0 && delta.GraphId != GraphId) return false;
        if (delta.BaseRevision != 0 && delta.BaseRevision != Revision) return false;

        bool ownerChanged = false;
        bool topologyDirty = delta.SectorOrdersChanged;
        bool countersDirty = false;

        if (delta.ZoneDeltas != null)
        {
            for (int i = 0; i < delta.ZoneDeltas.Length; i++)
            {
                WarZoneDelta zd = delta.ZoneDeltas[i];
                if (!zoneById.TryGetValue(zd.ZoneId, out Zone z)) continue;
                bool wasContested = z.IsBeingTaken;
                byte prevCand = z.CandidateOwner;
                if (z.Owner != zd.Owner) { z.Owner = zd.Owner; ownerChanged = true; }
                z.Strength = Zone.Clamp01(zd.Strength);
                float nextSup = Zone.Clamp01(zd.Supply);
                if (MathF.Abs(z.Supply - nextSup) > WarRules.StrengthChangeEpsilon) topologyDirty = true;
                z.Supply = nextSup;
                z.CaptureHoldSeconds = zd.CaptureHoldSeconds >= 0f ? zd.CaptureHoldSeconds : 0f;
                z.CandidateOwner = zd.CandidateOwner;
                if (z.IsBeingTaken != wasContested || (z.IsBeingTaken && z.CandidateOwner != prevCand)) topologyDirty = true;
            }
        }

        if (delta.LinkDeltas != null)
        {
            for (int i = 0; i < delta.LinkDeltas.Length; i++)
            {
                WarLinkDelta ld = delta.LinkDeltas[i];
                if (!linkById.TryGetValue(ld.LinkId, out Link l)) continue;
                float nextFlow = Zone.Clamp01(ld.SupplyFlow), nextEntrench = Zone.Clamp01(ld.EntrenchProgress);
                if (MathF.Abs(l.SupplyFlow - nextFlow) > WarRules.StrengthChangeEpsilon ||
                    MathF.Abs(l.EntrenchProgress - nextEntrench) > WarRules.StrengthChangeEpsilon)
                    topologyDirty = true;
                l.SupplyFlow = nextFlow;
                l.EntrenchProgress = nextEntrench;
            }
        }

        if (delta.SectorDeltas != null && delta.SectorDeltas.Length > 0)
        {
            for (int i = 0; i < delta.SectorDeltas.Length; i++)
            {
                WarSectorDelta sd = delta.SectorDeltas[i];
                if (!sectorById.TryGetValue(sd.SectorId, out Sector s)) continue;
                if (s.Owner != sd.Owner || s.IsContested != sd.IsContested || s.ContenderOwner != sd.ContenderOwner)
                    topologyDirty = true;
                s.Archetype = sd.Archetype;
                s.BonusTag = sd.BonusTag ?? string.Empty;
                s.Owner = sd.Owner;
                s.ContenderOwner = sd.ContenderOwner;
                s.CaptureProgress01 = Zone.Clamp01(sd.CaptureProgress01);
                s.IsContested = sd.IsContested;
                s.Supply = Zone.Clamp01(sd.Supply01);
                s.Strength = Zone.Clamp01(sd.Strength01);
                s.UrbanTier = sd.UrbanTier;
                s.HasTrenchLine = sd.HasTrenchLine;
                s.ResourceMask = sd.ResourceMask;
                s.PlantMask = sd.PlantMask;
                s.PlantStandingMask = sd.PlantStandingMask;
                s.PlantRebuildSec = sd.PlantRebuildSec;
                s.Fuel = sd.Fuel;
                s.Munitions = sd.Munitions;
                s.Components = sd.Components;
                s.Nuclear = sd.Nuclear;
                s.GdpMillions = sd.GdpMillions;
                s.ManpowerPerMin = sd.ManpowerPerMin;
                s.CashPerMin = sd.CashPerMin;
                s.FactoryIntact = sd.FactoryIntact;
                s.FactoryDamaged = sd.FactoryDamaged;
                s.EconEfficiency01 = sd.EconEfficiency01 > 0f ? sd.EconEfficiency01 : 1f;
                s.UnderInterdiction = sd.UnderInterdiction;
                if (s.FortressIntact != sd.FortressIntact || s.FortressRebuildSec != sd.FortressRebuildSec ||
                    MathF.Abs(s.FortressX - sd.FortressX) > 2f || MathF.Abs(s.FortressZ - sd.FortressZ) > 2f)
                    topologyDirty = true;
                s.FortressIntact = sd.FortressIntact;
                if (float.IsFinite(sd.FortressX)) s.FortressX = sd.FortressX;
                if (float.IsFinite(sd.FortressZ)) s.FortressZ = sd.FortressZ;
                s.FortressRebuildSec = sd.FortressRebuildSec;
            }
            RefreshSectorRollups();
        }

        if (delta.Pools != null)
            for (int i = 0; i < delta.Pools.Length; i++)
                pools[delta.Pools[i].Side] = new Pool(delta.Pools[i].Balance, delta.Pools[i].IncomePerMin, delta.Pools[i].SpentTotal);

        if (delta.GroupDeltas != null && delta.GroupDeltas.Length > 0)
        {
            for (int i = 0; i < delta.GroupDeltas.Length; i++)
            {
                WarGroupDelta gd = delta.GroupDeltas[i];
                BattleGroup g = FindGroup(gd.GroupId);
                if (g == null) continue;
                g.AssignedSectorId = gd.AssignedSectorId;
                g.SectorOrder = gd.SectorOrder;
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

        if (delta.EffectsChanged)
        {
            effects.Clear();
            if (delta.Effects != null)
                for (int i = 0; i < delta.Effects.Length; i++)
                {
                    WarEffectSnapshot es = delta.Effects[i];
                    effects.Add(new Effect(es.Id, es.SourceId, es.TargetKind, es.TargetId, es.Stat, es.Op, es.Factor, es.UntilGameTime, es.Label));
                }
        }

        if (delta.SectorOrdersChanged) ApplySectorOrders(delta.SectorOrders);

        if (delta.GroupsChanged)
        {
            groups.Clear();
            groupById.Clear();
            if (delta.Groups != null)
                for (int i = 0; i < delta.Groups.Length; i++)
                {
                    BattleGroup g = ImportGroup(delta.Groups[i]);
                    groups.Add(g);
                    groupById.TryAdd(g.Id, g);
                }
            countersDirty = true;
        }

        if (delta.GeneralsChanged)
        {
            generals.Clear();
            generalById.Clear();
            if (delta.Generals != null)
                for (int i = 0; i < delta.Generals.Length; i++)
                {
                    WarGeneral g = ImportGeneral(delta.Generals[i]);
                    generals.Add(g);
                    generalById.TryAdd(g.Id, g);
                }
            countersDirty = true;
        }

        if (delta.SidesChanged) ApplySideSnapshots(delta.Sides);
        if (delta.ContractsChanged) ApplyContractSnapshots(delta.Contracts);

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
            if (ss.CategoryPoints != null && ss.CategoryPoints.Length == WarCategoryProduction.CategoryCount)
            {
                int sum = 0;
                for (int c = 0; c < WarCategoryProduction.CategoryCount; c++)
                {
                    int pts = Math.Clamp(ss.CategoryPoints[c], 0, WarCategoryProduction.MaxPointsPerCategory);
                    st.Production.Points[c] = pts;
                    sum += pts;
                }
                if (sum < WarCategoryProduction.MinTotalPoints) st.Production.ResetDefaults();
            }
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
                cs.Money, cs.Xp, cs.ExpiresAt, cs.Status, cs.Progress, cs.AcceptedByPlayerId, cs.AcceptedByName, cs.SectorId));
        }
    }

    public WarSnapshotView ToSnapshotView()
    {
        if (cachedViewRevision == Revision && cachedViewSide == localViewerSide)
            return cachedView;

        PopulateSharedViewLists();
        PopulateSectorViews(localViewerSide);

        WarGroupView[] groupArr = groups.Count > 0 ? new WarGroupView[groups.Count] : Array.Empty<WarGroupView>();
        for (int i = 0; i < groups.Count; i++) groupArr[i] = groups[i].ToView(0);

        WarGeneralView[] generalArr = generals.Count > 0 ? new WarGeneralView[generals.Count] : Array.Empty<WarGeneralView>();
        for (int i = 0; i < generals.Count; i++) generalArr[i] = generals[i].ToView(localViewerSide);

        WarEconomyTelemetryView econ = localViewerSide != 0 ? WarEconomyModel.BuildView(this, localViewerSide) : default;
        WarCategoryProductionView cat = localViewerSide != 0 ? WarCategoryProduction.BuildView(this, localViewerSide, true) : default;

        cachedViewRevision = Revision;
        cachedViewSide = localViewerSide;
        cachedView = new WarSnapshotView(
            Revision, TopologyRevision, CountersRevision, GameTime,
            zoneViews, linkViews, sectorViews, sectorLinkViews, cachedSectorBorders,
            effectViews, contractViews, groupArr, generalArr,
            WarState.OpsSites, econ, cat, WarResources.Plants);
        return cachedView;
    }

    public WarSnapshotView ToViewerSnapshotView(byte viewerSide)
    {
        if (cachedViewerRevision == Revision && cachedViewerSide == viewerSide)
            return cachedViewerView;

        PopulateSharedViewLists();
        PopulateSectorViews(viewerSide);

        viewerContractViews.Clear();
        viewerGroupScratch.Clear();
        WarGeneralView[] generalArr = Array.Empty<WarGeneralView>();

        if (viewerSide != 0)
        {
            for (int i = 0; i < contractViews.Count; i++)
                if (contractViews[i].Side == viewerSide) viewerContractViews.Add(contractViews[i]);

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
                        QuantizeIntelCoord(v.X), QuantizeIntelCoord(v.Z),
                        v.HeadingDeg, 0, v.IsAutoAdopted, v.IsSettledHold, v.SpottedByMask, Array.Empty<int>()));
                }
            }

            if (generals.Count > 0)
            {
                generalArr = new WarGeneralView[generals.Count];
                for (int i = 0; i < generals.Count; i++)
                    generalArr[i] = generals[i].ToView(viewerSide);
            }
        }

        WarEconomyTelemetryView econ = viewerSide != 0 ? WarEconomyModel.BuildView(this, viewerSide) : default;
        WarCategoryProductionView cat = viewerSide != 0 ? WarCategoryProduction.BuildView(this, viewerSide, true) : default;

        cachedViewerRevision = Revision;
        cachedViewerSide = viewerSide;
        cachedViewerView = new WarSnapshotView(
            Revision, TopologyRevision, CountersRevision, GameTime,
            zoneViews, linkViews, sectorViews, sectorLinkViews, cachedSectorBorders,
            effectViews, viewerContractViews,
            viewerGroupScratch.Count > 0 ? viewerGroupScratch.ToArray() : Array.Empty<WarGroupView>(),
            generalArr, WarState.OpsSites, econ, cat, WarResources.Plants);
        return cachedViewerView;
    }

    private void PopulateSharedViewLists()
    {
        zoneViews.Clear();
        for (int i = 0; i < zones.Count; i++)
        {
            Zone z = zones[i];
            zoneViews.Add(new WarZoneView(z.Id, z.Name, z.Kind, z.X, z.Z, z.RadiusM,
                z.Owner, z.CandidateOwner, z.Strength, z.Supply, z.CaptureHoldSeconds, GetSectorIdOfZone(z.Id)));
        }

        linkViews.Clear();
        for (int i = 0; i < links.Count; i++)
        {
            Link l = links[i];
            zoneById.TryGetValue(l.ZoneA, out Zone za);
            zoneById.TryGetValue(l.ZoneB, out Zone zb);
            bool contested = za != null && zb != null && za.Owner != zb.Owner;
            (WarPoint holdA, WarPoint holdB) = contested ? RoadGeometry.HoldPoints(l, za, zb) : default;
            linkViews.Add(new WarLinkView(l.Id, l.ZoneA, l.ZoneB, l.LengthM, l.SupplyFlow, l.IsSeaOrAirFallback,
                contested, l.GetSnapshotRoadPoints(), l.EntrenchProgress, holdA, holdB));
        }

        effectViews.Clear();
        for (int i = 0; i < effects.Count; i++)
        {
            Effect e = effects[i];
            effectViews.Add(new WarEffectView(e.Id, e.SourceId, e.TargetKind, e.TargetId, e.Stat, e.Op, e.Factor, e.UntilGameTime, e.Label));
        }

        contractViews.Clear();
        for (int i = 0; i < contracts.Count; i++) contractViews.Add(contracts[i].ToView());
    }

    public bool TryGetZoneView(int zoneId, out WarZoneView view)
    {
        if (zoneById.TryGetValue(zoneId, out Zone z))
        {
            view = new WarZoneView(z.Id, z.Name, z.Kind, z.X, z.Z, z.RadiusM,
                z.Owner, z.CandidateOwner, z.Strength, z.Supply, z.CaptureHoldSeconds, GetSectorIdOfZone(z.Id));
            return true;
        }
        view = default;
        return false;
    }

    public bool TryGetPoolView(byte side, out WarPoolView view)
    {
        if (pools.TryGetValue(side, out Pool p)) { view = new WarPoolView(p.Balance, p.IncomePerMin, p.SpentTotal); return true; }
        view = default;
        return false;
    }

    private void PopulateZoneLinkIds()
    {
        var map = new Dictionary<int, List<int>>(zones.Count);
        for (int i = 0; i < zones.Count; i++) map[zones[i].Id] = new List<int>(4);
        for (int i = 0; i < links.Count; i++)
        {
            Link l = links[i];
            if (map.TryGetValue(l.ZoneA, out List<int> la)) la.Add(l.Id);
            if (map.TryGetValue(l.ZoneB, out List<int> lb)) lb.Add(l.Id);
        }
        for (int i = 0; i < zones.Count; i++)
        {
            List<int> list = map[zones[i].Id];
            list.Sort();
            zones[i].LinkIds = list.Count > 0 ? list.ToArray() : Array.Empty<int>();
        }
    }

    internal static float QuantizeIntelCoord(float value) =>
        float.IsFinite(value) ? MathF.Round(value / 100f) * 100f : 0f;

    internal static WarModelSnapshot FilterSnapshotForViewer(WarModelSnapshot src, byte viewerSide)
    {
        if (src == null) return null;
        byte viewerBit = viewerSide >= 1 && viewerSide <= 8 ? (byte)(1 << (viewerSide - 1)) : (byte)0;

        WarSectorOrderSnapshot[] orders = FilterSectorOrders(src.SectorOrders, viewerSide);
        WarGroupSnapshot[] fGroups = FilterGroups(src.Groups, viewerSide, viewerBit);
        WarGeneralSnapshot[] fGens = FilterGenerals(src.Generals, viewerSide, viewerBit);
        WarPoolSnapshot[] fPools = FilterPools(src.Pools, viewerSide);
        WarSideSnapshot[] fSides = FilterSides(src.Sides, viewerSide);
        WarContractSnapshot[] fContracts = FilterContracts(src.Contracts, viewerSide);

        return new WarModelSnapshot
        {
            GraphId = src.GraphId, Revision = src.Revision, TopologyRevision = src.TopologyRevision,
            CountersRevision = src.CountersRevision, GameTime = src.GameTime,
            Zones = src.Zones, Links = src.Links, Sectors = src.Sectors, SectorOrders = orders,
            Groups = fGroups, Generals = fGens, Pools = fPools, Effects = src.Effects,
            Sides = fSides, Contracts = fContracts,
        };
    }

    internal static WarModelDelta FilterDeltaForViewer(WarModelDelta src, byte viewerSide, WarModel model)
    {
        if (src == null) return null;
        byte viewerBit = viewerSide >= 1 && viewerSide <= 8 ? (byte)(1 << (viewerSide - 1)) : (byte)0;

        return new WarModelDelta
        {
            GraphId = src.GraphId, BaseRevision = src.BaseRevision, NewRevision = src.NewRevision,
            TopologyRevision = src.TopologyRevision, CountersRevision = src.CountersRevision, GameTime = src.GameTime,
            ZoneDeltas = src.ZoneDeltas, LinkDeltas = src.LinkDeltas, SectorDeltas = src.SectorDeltas, Pools = FilterPools(src.Pools, viewerSide),
            GroupDeltas = FilterGroupDeltas(src.GroupDeltas, viewerSide, viewerBit, model),
            GeneralDeltas = FilterGeneralDeltas(src.GeneralDeltas, viewerSide, viewerBit, model),
            EffectsChanged = src.EffectsChanged, Effects = src.Effects,
            SectorOrdersChanged = src.SectorOrdersChanged, SectorOrders = src.SectorOrdersChanged ? FilterSectorOrders(src.SectorOrders, viewerSide) : Array.Empty<WarSectorOrderSnapshot>(),
            GroupsChanged = src.GroupsChanged, Groups = src.GroupsChanged ? FilterGroups(src.Groups, viewerSide, viewerBit) : Array.Empty<WarGroupSnapshot>(),
            GeneralsChanged = src.GeneralsChanged, Generals = src.GeneralsChanged ? FilterGenerals(src.Generals, viewerSide, viewerBit) : Array.Empty<WarGeneralSnapshot>(),
            SidesChanged = src.SidesChanged, Sides = src.SidesChanged ? FilterSides(src.Sides, viewerSide) : Array.Empty<WarSideSnapshot>(),
            ContractsChanged = src.ContractsChanged, Contracts = src.ContractsChanged ? FilterContracts(src.Contracts, viewerSide) : Array.Empty<WarContractSnapshot>(),
        };
    }

    private static WarPoolSnapshot[] FilterPools(WarPoolSnapshot[] src, byte viewerSide)
    {
        if (viewerSide == 0 || src == null || src.Length == 0) return Array.Empty<WarPoolSnapshot>();
        var list = new List<WarPoolSnapshot>(src.Length);
        for (int i = 0; i < src.Length; i++) if (src[i].Side == viewerSide) list.Add(src[i]);
        return list.Count > 0 ? list.ToArray() : Array.Empty<WarPoolSnapshot>();
    }

    private static WarSideSnapshot[] FilterSides(WarSideSnapshot[] src, byte viewerSide)
    {
        if (viewerSide == 0 || src == null || src.Length == 0) return Array.Empty<WarSideSnapshot>();
        var list = new List<WarSideSnapshot>(src.Length);
        for (int i = 0; i < src.Length; i++) if (src[i].Side == viewerSide) list.Add(src[i]);
        return list.Count > 0 ? list.ToArray() : Array.Empty<WarSideSnapshot>();
    }

    private static WarSectorOrderSnapshot[] FilterSectorOrders(WarSectorOrderSnapshot[] src, byte viewerSide)
    {
        if (viewerSide == 0 || src == null || src.Length == 0) return Array.Empty<WarSectorOrderSnapshot>();
        var list = new List<WarSectorOrderSnapshot>(src.Length);
        for (int i = 0; i < src.Length; i++) if (src[i].Side == viewerSide) list.Add(src[i]);
        return list.Count > 0 ? list.ToArray() : Array.Empty<WarSectorOrderSnapshot>();
    }

    private static WarGroupSnapshot[] FilterGroups(WarGroupSnapshot[] src, byte viewerSide, byte viewerBit)
    {
        if (viewerSide == 0 || src == null || src.Length == 0) return Array.Empty<WarGroupSnapshot>();
        var list = new List<WarGroupSnapshot>(src.Length);
        for (int i = 0; i < src.Length; i++)
        {
            WarGroupSnapshot g = src[i];
            if (g.Side == viewerSide) { list.Add(g); continue; }
            if (viewerBit == 0 || (g.SpottedByMask & viewerBit) == 0) continue;
            g.TargetZoneId = g.AssignedSectorId = g.LeaderUnitId = 0;
            g.SectorOrder = WarSectorOrderKind.Garrison;
            g.Mission = WarGroupMission.Objective;
            g.Stance = WarGroupStance.Balanced;
            g.UnitIds = Array.Empty<int>();
            g.Activity = WarGroupActivity.Hold;
            g.DestX = g.DestZ = 0f;
            g.X = QuantizeIntelCoord(g.X);
            g.Z = QuantizeIntelCoord(g.Z);
            list.Add(g);
        }
        return list.Count > 0 ? list.ToArray() : Array.Empty<WarGroupSnapshot>();
    }

    private static WarGroupDelta[] FilterGroupDeltas(WarGroupDelta[] src, byte viewerSide, byte viewerBit, WarModel model)
    {
        if (viewerSide == 0 || src == null || src.Length == 0) return Array.Empty<WarGroupDelta>();
        var list = new List<WarGroupDelta>(src.Length);
        for (int i = 0; i < src.Length; i++)
        {
            WarGroupDelta gd = src[i];
            BattleGroup g = model?.FindGroup(gd.GroupId);
            byte side = g != null ? g.Side : (byte)0;
            if (side == viewerSide) { list.Add(gd); continue; }
            if (side == 0 || viewerBit == 0 || (gd.SpottedByMask & viewerBit) == 0) continue;
            gd.AssignedSectorId = 0;
            gd.SectorOrder = WarSectorOrderKind.Garrison;
            gd.Activity = WarGroupActivity.Hold;
            gd.DestX = gd.DestZ = 0f;
            gd.X = QuantizeIntelCoord(gd.X);
            gd.Z = QuantizeIntelCoord(gd.Z);
            list.Add(gd);
        }
        return list.Count > 0 ? list.ToArray() : Array.Empty<WarGroupDelta>();
    }

    private static WarGeneralSnapshot[] FilterGenerals(WarGeneralSnapshot[] src, byte viewerSide, byte viewerBit)
    {
        if (viewerSide == 0 || src == null || src.Length == 0) return Array.Empty<WarGeneralSnapshot>();
        var result = new WarGeneralSnapshot[src.Length];
        for (int i = 0; i < src.Length; i++)
        {
            WarGeneralSnapshot g = src[i];
            bool friendly = g.Side == viewerSide;
            bool spotted = viewerBit != 0 && (g.SpottedByMask & viewerBit) != 0;
            if (!friendly && !spotted)
            {
                g.X = g.Z = g.DestX = g.DestZ = g.TransitEtaS = 0f;
                g.PhysicalUnitId = g.AttachmentTargetId = 0;
                g.AttachmentKind = WarGeneralAttachmentKind.Unassigned;
                g.Status = WarGeneralStatus.Ready;
                g.SpottedByMask = 0;
            }
            result[i] = g;
        }
        return result;
    }

    private static WarGeneralDelta[] FilterGeneralDeltas(WarGeneralDelta[] src, byte viewerSide, byte viewerBit, WarModel model)
    {
        if (viewerSide == 0 || src == null || src.Length == 0) return Array.Empty<WarGeneralDelta>();
        var result = new WarGeneralDelta[src.Length];
        for (int i = 0; i < src.Length; i++)
        {
            WarGeneralDelta gd = src[i];
            byte gSide = model?.FindGeneral(gd.GeneralId)?.Side ?? (byte)(gd.GeneralId / 100);
            bool friendly = gSide == viewerSide;
            bool spotted = viewerBit != 0 && (gd.SpottedByMask & viewerBit) != 0;
            if (!friendly && !spotted)
            {
                gd.Status = WarGeneralStatus.Ready;
                gd.X = gd.Z = gd.TransitEtaS = 0f;
                gd.SpottedByMask = 0;
            }
            result[i] = gd;
        }
        return result;
    }

    private static WarContractSnapshot[] FilterContracts(WarContractSnapshot[] src, byte viewerSide)
    {
        if (viewerSide == 0 || src == null || src.Length == 0) return Array.Empty<WarContractSnapshot>();
        var list = new List<WarContractSnapshot>(src.Length);
        for (int i = 0; i < src.Length; i++) if (src[i].Side == viewerSide) list.Add(src[i]);
        return list.Count > 0 ? list.ToArray() : Array.Empty<WarContractSnapshot>();
    }

    private static int[] CloneInts(int[] src) => src == null || src.Length == 0 ? Array.Empty<int>() : (int[])src.Clone();
    private static string[] CloneStrings(string[] src) => src == null || src.Length == 0 ? Array.Empty<string>() : (string[])src.Clone();
    private static float[] CloneFloats(float[] src) => src == null || src.Length == 0 ? Array.Empty<float>() : (float[])src.Clone();
    private static void CopyInto<T>(T[] src, T[] dst) { if (src == null || dst == null) return; int n = Math.Min(src.Length, dst.Length); if (n > 0) Array.Copy(src, dst, n); }
}
