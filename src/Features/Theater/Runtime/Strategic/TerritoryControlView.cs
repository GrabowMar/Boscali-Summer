using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using BepInEx.Logging;
using UnityEngine;
using BoscaliSummer.Core.Ai.Strategic;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;

namespace BoscaliSummer.Features.Theater.Runtime.Strategic;

internal sealed class TerritoryControlView : MonoBehaviour, ISceneService, TheaterState.ITerritoryHandler
{
    internal static TerritoryControlView Active { get; private set; }

    private sealed class Field
    {
        internal TacticalSectorGrid Grid;

        internal TacticalSectorGrid Back;
        internal Task Job;
        internal float Updated = -1;
        internal ulong Snapshot;
        internal bool Evaluated;
        internal bool SeaMasked;
        internal bool WarSeeded;
        internal readonly List<WarZoneSeed> ZoneSeeds = new List<WarZoneSeed>(96);
        internal readonly List<Observation> Observations = new List<Observation>(4096);
    }

    private struct WarZoneSeed
    {
        public int Id;
        public string Name;
        public float X;
        public float Z;
        public float MaxRadius;
        public SectorControl Faction;
        public bool IsAirbase;
    }

    private struct Observation
    {
        public float X;
        public float Z;
        public float Weight;
        public bool Hostile;
    }

    private readonly Dictionary<FactionHQ, Field> fields = new Dictionary<FactionHQ, Field>();
    private readonly List<FactionHQ> deadHqs = new List<FactionHQ>(8);
    private float cellSize;
    private ManualLogSource logger;

    private struct SharedObservation
    {
        public float X;
        public float Z;
        public float Weight;
        public int OwnerId;
        public string OwnerFaction;
    }

    private const int SharedScanCap = 4096;
    private const float LegacyScanIntervalS = 0.5f;
    private const float WarActiveScanIntervalS = 8.0f;
    private static readonly SharedObservation[] sharedScan = new SharedObservation[SharedScanCap];
    private static int sharedScanCount;
    private static float sharedScanStamp = -1f;

    private static void ScanShared(float now)
    {
        float minInterval = WarState.Available ? WarActiveScanIntervalS : LegacyScanIntervalS;
        if (sharedScanStamp >= 0f && now >= sharedScanStamp && now - sharedScanStamp < minInterval) return;
        sharedScanStamp = now;
        sharedScanCount = 0;
        List<Unit> units = UnitRegistry.allUnits;
        int count = units?.Count ?? 0;
        for (int i = 0; i < count && sharedScanCount < SharedScanCap; i++)
        {
            if (!TryGetGroundObservation(units[i], out Vector3 p,
                out float weight, out FactionHQ owner) || owner == null) continue;
            sharedScan[sharedScanCount++] = new SharedObservation
                { X = p.x, Z = p.z, Weight = weight, OwnerId = owner.GetInstanceID(), OwnerFaction = owner.faction != null ? owner.faction.factionName : null };
        }
    }

    private void Awake() => Active = this;

    internal void Configure(float cellSizeMetres, ManualLogSource log) { cellSize = cellSizeMetres; logger = log; }

    public TacticalSectorGrid Read(FactionHQ hq)
    {
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        var map = level != null ? level.LoadedMapSettings : null;
        if (hq == null || map == null || FactionRegistry.airbaseLookup == null) return null;
        if (!fields.TryGetValue(hq, out Field field))
        {
            PruneDeadFields();
            if (fields.Count >= 8) return null;

            field = new Field
            {
                Grid = new TacticalSectorGrid(cellSize, map.MapSize.x, map.MapSize.y, map.OffsetX, map.OffsetY),
                Back = new TacticalSectorGrid(cellSize, map.MapSize.x, map.MapSize.y, map.OffsetX, map.OffsetY)
            };
            fields.Add(hq, field);
        }

        if (field.Job != null)
        {
            if (!field.Job.IsCompleted) return field.Grid;
            Publish(field);
        }
        float now = Time.timeSinceLevelLoad;
        bool warAvailable = WarState.Available;
        IReadOnlyList<WarZoneView> warZones = warAvailable ? WarState.Snapshot.Zones : null;
        byte hqSide = warAvailable ? ResolveSide(hq) : (byte)0;
        bool useWarZones = warAvailable && hqSide != 0 && warZones != null && warZones.Count > 0;
        bool forceWarSeed = useWarZones && !field.WarSeeded;
        float minInterval = warAvailable ? WarActiveScanIntervalS : LegacyScanIntervalS;
        if (!forceWarSeed && field.Updated >= 0 && now >= field.Updated && now - field.Updated < minInterval) return field.Grid;

        if (!field.SeaMasked && CommandOverlayState.MapProjection.TryGetIsLand(out Func<float, float, bool> isLand))
        {
            field.SeaMasked = true;
            field.Back.SetSeaMask(isLand);
            field.Grid.SetSeaMask(isLand);
        }
        field.Back.Clear();
        ulong snapshot;
        if (useWarZones)
        {
            CollectWarZoneSeeds(field.ZoneSeeds, warZones, hqSide);
            snapshot = ComputeSeedHash(field.ZoneSeeds) ^ (field.SeaMasked ? 0x5EAUL : 0UL);
        }
        else
        {
            ReconcileMissionNodes(field.Back, hq);
            snapshot = field.Back.ComputeNodeHash() ^ (field.SeaMasked ? 0x5EAUL : 0UL);
        }
        field.Observations.Clear();
        ScanShared(now);
        int hqId = hq.GetInstanceID();
        string faction = hq.faction != null ? hq.faction.factionName : null;
        for (int i = 0; i < sharedScanCount; i++)
        {
            SharedObservation shared = sharedScan[i];
            bool hostile = shared.OwnerId != hqId;
            if (hostile && FactionPeace.Any && FactionPeace.Between(faction, shared.OwnerFaction)) continue;
            field.Observations.Add(new Observation { X = shared.X, Z = shared.Z, Weight = shared.Weight, Hostile = hostile });
            snapshot = HashObservation(snapshot, shared, hostile, field.Grid.CellSize);
        }

        bool snapshotChanged = !field.Evaluated || forceWarSeed || snapshot != field.Snapshot;
        if (!ControlFieldCore.TryElapsed(now, field.Updated, field.Evaluated, snapshotChanged,
            out float elapsed, out float consumed, Math.Max(ControlFieldCore.MaxElapsedSeconds, 2f * minInterval)) && !forceWarSeed)
            return field.Grid;
        field.Updated = consumed;
        field.Snapshot = snapshot;

        field.WarSeeded = useWarZones;
        if (useWarZones) ApplyWarZoneSeeds(field.Back, field.ZoneSeeds);
        float evalElapsed = forceWarSeed ? ControlFieldCore.MaxResponseElapsedSeconds : elapsed;
        bool first = !field.Evaluated;
        field.Evaluated = true;
        if (first)
        {
            Evaluate(field, evalElapsed);
            field.Grid.CopyResultFrom(field.Back);
        }
        else field.Job = Task.Run(() => Evaluate(field, evalElapsed));
        return field.Grid;
    }

    private static void Evaluate(Field field, float elapsed)
    {
        TacticalSectorGrid grid = field.Back;
        for (int i = 0; i < field.Observations.Count; i++)
        {
            Observation observation = field.Observations[i];
            grid.AddTroopPresence(observation.X, observation.Z, observation.Weight, observation.Hostile);
        }
        grid.EvaluateSectors(elapsed);
        grid.Prewarm();
    }

    private void Publish(Field field)
    {
        Task job = field.Job;
        field.Job = null;
        if (job.IsFaulted)
        {
            logger?.LogWarning("[STRATEGIC] Territory evaluation failed: " + job.Exception?.GetBaseException().Message);
            field.Back.CopyResultFrom(field.Grid);
            return;
        }
        field.Grid.CopyResultFrom(field.Back);
    }

    private static void ReconcileMissionNodes(TacticalSectorGrid grid, FactionHQ playerHq)
    {
        if (grid == null || playerHq == null) return;
        int examined = 0;
        foreach (Airbase airbase in FactionRegistry.airbaseLookup.Values)
        {
            if (++examined > TacticalSectorGrid.MaximumNodes) break;

            if (airbase == null || airbase.AttachedAirbase || airbase.UnitDestroyed()) continue;
            Transform anchor = airbase.center != null ? airbase.center : airbase.transform;
            Vector3 pos = anchor.GlobalPosition().AsVector3();
            SectorControl faction = airbase.CurrentHQ == null ? SectorControl.Neutral
                : airbase.CurrentHQ == playerHq ? SectorControl.Friendly
                : FactionPeace.Any && playerHq.faction != null && airbase.CurrentHQ.faction != null &&
                    FactionPeace.Between(playerHq.faction.factionName, airbase.CurrentHQ.faction.factionName)
                    ? SectorControl.Neutral : SectorControl.Hostile;
            grid.RegisterNode(airbase.GetInstanceID(), airbase.name, pos.x, pos.z, faction, 0f, true);
        }
    }

    private static byte ResolveSide(FactionHQ hq)
    {
        if (hq == null) return 0;
        int pf = PortraitFactions.Of(hq);
        if (pf == 0) return 1;
        if (pf == 1) return 2;
        if (GameAccess.TryGetLocalFaction(out FactionHQ localHq) && hq == localHq)
            return WarState.LocalSide;
        return 0;
    }

    private static void CollectWarZoneSeeds(List<WarZoneSeed> seeds, IReadOnlyList<WarZoneView> zones, byte hqSide)
    {
        seeds.Clear();
        int count = Math.Min(zones.Count, TacticalSectorGrid.MaximumNodes);
        for (int i = 0; i < count; i++)
        {
            WarZoneView z = zones[i];
            if (!float.IsFinite(z.X) || !float.IsFinite(z.Z)) continue;
            bool isAirbase = z.Kind == WarZoneKind.Airbase;
            SectorControl faction = z.Owner == 0
                ? SectorControl.Neutral
                : (z.Owner == hqSide ? SectorControl.Friendly : SectorControl.Hostile);
            float maxRadius = isAirbase ? 0f : Mathf.Clamp(Mathf.Max(z.RadiusM * 4.5f, 9000f), 6000f, 20000f);
            seeds.Add(new WarZoneSeed
            {
                Id = z.Id,
                Name = z.Name,
                X = z.X,
                Z = z.Z,
                MaxRadius = maxRadius,
                Faction = faction,
                IsAirbase = isAirbase
            });
        }
    }

    private static void ApplyWarZoneSeeds(TacticalSectorGrid grid, List<WarZoneSeed> seeds)
    {
        for (int i = 0; i < seeds.Count; i++)
        {
            WarZoneSeed seed = seeds[i];
            grid.RegisterNode(seed.Id, seed.Name, seed.X, seed.Z, seed.Faction, seed.MaxRadius, seed.IsAirbase);
        }
    }

    private static ulong ComputeSeedHash(List<WarZoneSeed> seeds)
    {
        ulong hash = 1469598103934665603UL;
        for (int i = 0; i < seeds.Count; i++)
        {
            WarZoneSeed seed = seeds[i];
            hash = (hash ^ (uint)seed.Id) * 1099511628211UL;
            hash = (hash ^ (uint)seed.X.GetHashCode()) * 1099511628211UL;
            hash = (hash ^ (uint)seed.Z.GetHashCode()) * 1099511628211UL;
            hash = (hash ^ (byte)seed.Faction) * 1099511628211UL;
            hash = (hash ^ (uint)seed.MaxRadius.GetHashCode()) * 1099511628211UL;
            hash = (hash ^ (seed.IsAirbase ? 1u : 0u)) * 1099511628211UL;
        }
        return hash ^ (uint)seeds.Count;
    }

    private static bool TryGetGroundObservation(Unit unit, out Vector3 position, out float weight, out FactionHQ owner)
    {
        position = default;
        weight = 0f;
        owner = null;

        if (!(unit is GroundVehicle || unit is Building) || unit == null || unit.disabled || unit.NetworkHQ == null) return false;
        owner = unit.NetworkHQ;

        position = unit.GlobalPosition().AsVector3();

        bool defensive = unit is Building &&
            unit.definition is BuildingDefinition building && building.buildingType == BuildingType.DEF;
        weight = TacticalSectorGrid.GroundObservationWeight(defensive);
        return true;
    }

    private static ulong HashObservation(ulong hash, SharedObservation observation, bool hostile, float gridCellSize)
    {
        float cell = gridCellSize > 0f ? gridCellSize : TacticalSectorGrid.DefaultCellSize;
        long cellX = (long)Math.Floor(observation.X * 4f / cell);
        long cellZ = (long)Math.Floor(observation.Z * 4f / cell);
        hash = (hash ^ (uint)observation.Weight.GetHashCode()) * 1099511628211UL;
        hash = (hash ^ (uint)cellX) * 1099511628211UL;
        hash = (hash ^ (uint)cellZ) * 1099511628211UL;
        hash = (hash ^ (hostile ? 1u : 0u)) * 1099511628211UL;
        return hash;
    }

    public bool TryNearestEdge(int factionId, float playerX, float playerZ, out float x, out float z)
    {
        x = z = 0;
        int checkedHqs = 0;
        foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
        {
            if (++checkedHqs > 8) break;
            if (hq == null || hq.GetInstanceID() != factionId) continue;
            TacticalSectorGrid grid = Read(hq);
            return grid != null && grid.TryNearestControlledEdge(playerX, playerZ, out x, out z);
        }
        return false;
    }
    private TacticalSectorGrid ReadFaction(int factionId)
    {
        int count = 0;
        foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
        {
            if (++count > 8) break;
            if (hq != null && hq.GetInstanceID() == factionId) return Read(hq);
        }
        return null;
    }

    public int CopyFrontlineTraces(int factionId, FrontlineTracePoint[] points, int[] lengths, float[] pressure)
        => ReadFaction(factionId)?.CopyFrontlineTraces(points, lengths, pressure) ?? 0;

    public bool TryGetHoldStrength(int factionId, float x, float z, out float hold)
    {
        hold = 0f;
        TacticalSectorGrid grid = ReadFaction(factionId);
        if (grid == null || !grid.WorldToCell(x, z, out int c, out int r)) return false;
        hold = grid.GetSectorHoldStrength(c, r);
        return float.IsFinite(hold);
    }

    private void PruneDeadFields()
    {
        if (fields.Count == 0) return;
        deadHqs.Clear();
        foreach (FactionHQ key in fields.Keys)
            if (key == null) deadHqs.Add(key);
        for (int i = 0; i < deadHqs.Count; i++) fields.Remove(deadHqs[i]);
        deadHqs.Clear();
    }

    public void ResetForScene()
    {
        fields.Clear();
        deadHqs.Clear();
        sharedScanCount = 0;
        sharedScanStamp = -1f;
        TheaterFrame.Invalidate();
    }
    private void OnDestroy()
    {
        ResetForScene();
        if (ReferenceEquals(Active, this)) Active = null;
    }
}
