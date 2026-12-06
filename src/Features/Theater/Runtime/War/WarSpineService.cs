using System;
using System.Collections.Generic;
using BepInEx.Logging;
using Newtonsoft.Json.Linq;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Theater.Domain.War;

namespace BoscaliSummer.Features.Theater.Runtime.War;

[DefaultExecutionOrder(60)]
internal sealed class WarSpineService : MonoBehaviour, ISceneService
{
    internal static WarSpineService Active { get; private set; }

    private const float UpdateIntervalSeconds = 1.5f;
    private const float SnapshotHeartbeatSeconds = 20f;
    private const float MinUnitSearchRadiusM = 2500f;
    private const int MaxTrackedSides = 16;

    private readonly WarModel model = new WarModel();
    private readonly WarSideMap sideMap = new WarSideMap();
    private readonly Dictionary<int, Airbase> zoneAirbases = new Dictionary<int, Airbase>(16);
    private readonly Dictionary<int, List<Building>> zoneBuildings = new Dictionary<int, List<Building>>(16);
    private readonly List<WarZoneDelta> zoneDeltas = new List<WarZoneDelta>(32);

    private float[] zoneSidePower = Array.Empty<float>();
    private float[] zoneSearchRadiusSq = Array.Empty<float>();
    private byte[] prevOwners = Array.Empty<byte>();
    private float[] prevStrengths = Array.Empty<float>();
    private float[] prevSupplies = Array.Empty<float>();
    private float[] prevHolds = Array.Empty<float>();
    private byte[] prevCandidates = Array.Empty<byte>();

    private WarNet net;
    private ManualLogSource logger;
    private float nextUpdate;
    private float nextHeartbeat;
    private bool remoteSynced;
    private JObject pendingRestore;

    internal bool HasGraph => model.HasGraph;
    internal WarModel Model => model;

    private void Awake()
    {
        Active = this;
        BindWarState();
    }

    internal void Configure(WarNet warNet, ManualLogSource log)
    {
        net = warNet;
        logger = log;
        BindWarState();
    }

    public void ResetForScene()
    {
        model.Reset();
        sideMap.Clear();
        zoneAirbases.Clear();
        zoneBuildings.Clear();
        zoneDeltas.Clear();
        nextUpdate = 0f;
        nextHeartbeat = 0f;
        remoteSynced = false;
        pendingRestore = null;
        if (net != null) net.ResetForScene();
    }

    internal void TeardownReset()
    {
        ResetForScene();
        WarState.Unbind();
    }

    private void OnDestroy()
    {
        TeardownReset();
        if (ReferenceEquals(Active, this)) Active = null;
    }

    internal WarModelSnapshot ExportSnapshot() => model.ExportSnapshot();

    internal void ClearRemoteView()
    {
        if (GameAccess.IsServer()) return;
        remoteSynced = false;
        model.Reset();
    }

    internal void ApplyRemoteSnapshot(WarModelSnapshot snapshot)
    {
        if (GameAccess.IsServer() || snapshot == null) return;
        model.ApplySnapshot(snapshot);
        remoteSynced = model.HasGraph;
    }

    internal void ApplyRemoteDelta(WarModelDelta delta)
    {
        if (GameAccess.IsServer() || delta == null || !model.HasGraph) return;
        model.ApplyDelta(delta);
    }

    internal JToken CaptureSaveStub()
    {
        if (!model.HasGraph) return null;
        var zones = new JArray();
        IReadOnlyList<Zone> list = model.Zones;
        for (int i = 0; i < list.Count; i++)
        {
            Zone z = list[i];
            zones.Add(new JObject
            {
                ["id"] = z.Id,
                ["name"] = z.Name,
                ["owner"] = z.Owner,
                ["strength"] = z.Strength,
                ["supply"] = z.Supply,
            });
        }
        return new JObject
        {
            ["revision"] = model.Revision,
            ["gameTime"] = model.GameTime,
            ["zones"] = zones,
        };
    }

    internal void RestoreSaveStub(JToken token)
    {
        if (!(token is JObject obj)) return;
        if (model.HasGraph) ApplySaveStub(obj);
        else pendingRestore = obj;
    }

    private void Update()
    {
        if (!MissionManager.IsRunning || !GameAccess.IsServer()) return;
        float now = Time.unscaledTime;
        if (now < nextUpdate) return;
        nextUpdate = now + UpdateIntervalSeconds;

        if (!model.HasGraph)
        {
            TryInitializeGraph(now);
            return;
        }

        StepServer(now);
    }

    private void TryInitializeGraph(float now)
    {
        if (!WarGraphBuilder.TryBuild(sideMap, out WarGraphBuilder.BuiltGraph built)) return;

        zoneAirbases.Clear();
        foreach (KeyValuePair<int, Airbase> kvp in built.ZoneAirbases)
            zoneAirbases[kvp.Key] = kvp.Value;

        zoneBuildings.Clear();
        foreach (KeyValuePair<int, List<Building>> kvp in built.ZoneBuildings)
            zoneBuildings[kvp.Key] = kvp.Value;

        float gameTime = CurrentMissionTime();
        model.SetGraph(built.Zones, built.Links, gameTime);
        EnsureZoneBuffers(model.Zones.Count);

        if (pendingRestore != null)
        {
            ApplySaveStub(pendingRestore);
            pendingRestore = null;
        }

        EvaluateZones();
        SnapshotBaseline();
        if (net != null) net.BroadcastSnapshot();
        nextHeartbeat = now + SnapshotHeartbeatSeconds;

        logger?.LogInfo("[War] Graph ready: " + model.Zones.Count + " zones, " +
            model.Links.Count + " links, " + model.FrontLines.Count + " front(s).");
    }

    private void StepServer(float now)
    {
        int baseRevision = model.Revision;
        model.SetGameTime(CurrentMissionTime());

        EvaluateZones();

        if (model.Revision != baseRevision)
        {
            WarModelDelta delta = BuildZoneDelta(baseRevision, model.Revision, model.GameTime);
            SnapshotBaseline();
            if (net != null) net.BroadcastDelta(delta);
        }
        else if (now >= nextHeartbeat)
        {
            nextHeartbeat = now + SnapshotHeartbeatSeconds;
            if (net != null) net.BroadcastSnapshot();
        }
    }

    private void EvaluateZones()
    {
        IReadOnlyList<Zone> zones = model.Zones;
        int zoneCount = zones.Count;
        if (zoneCount == 0) return;

        EnsureZoneBuffers(zoneCount);
        Array.Clear(zoneSidePower, 0, zoneCount * MaxTrackedSides);

        // Sync live Airbase and Building ownership directly (M1 read-only spine respects game owners).
        for (int i = 0; i < zoneCount; i++)
        {
            Zone z = zones[i];
            if (z.Kind == WarZoneKind.Airbase &&
                zoneAirbases.TryGetValue(z.Id, out Airbase airbase) &&
                airbase != null && !airbase.UnitDestroyed())
            {
                byte realOwner = sideMap.SideOf(airbase.CurrentHQ);
                if (realOwner != z.Owner)
                    model.SetZoneOwner(z.Id, realOwner);
            }
            else if (z.Kind != WarZoneKind.Airbase &&
                zoneBuildings.TryGetValue(z.Id, out List<Building> buildings) &&
                buildings != null)
            {
                byte buildingOwner = DominantLivingBuildingOwner(buildings);
                if (buildingOwner != 0 && buildingOwner != z.Owner)
                    model.SetZoneOwner(z.Id, buildingOwner);
            }
        }

        List<Unit> all = UnitRegistry.allUnits;
        if (all != null)
        {
            int count = all.Count;
            for (int u = 0; u < count; u++)
            {
                Unit unit = all[u];
                if (unit == null || unit.disabled || unit.NetworkHQ == null) continue;
                float power = EvaluateUnitPower(unit);
                if (power <= 0f) continue;

                byte side = sideMap.SideOf(unit.NetworkHQ);
                if (side == 0 || side >= MaxTrackedSides) continue;

                GlobalPosition pos = unit.GlobalPosition();
                if (!float.IsFinite(pos.x) || !float.IsFinite(pos.z)) continue;

                for (int zi = 0; zi < zoneCount; zi++)
                {
                    Zone z = zones[zi];
                    float dx = pos.x - z.X;
                    float dz = pos.z - z.Z;
                    if (dx * dx + dz * dz <= zoneSearchRadiusSq[zi])
                        zoneSidePower[zi * MaxTrackedSides + side] += power;
                }
            }
        }

        for (int zi = 0; zi < zoneCount; zi++)
        {
            Zone z = zones[zi];
            int row = zi * MaxTrackedSides;
            float friendlyPower = z.Owner != 0 && z.Owner < MaxTrackedSides ? zoneSidePower[row + z.Owner] : 0f;

            byte topContenderSide = 0;
            float topContenderPower = 0f;
            for (int s = 1; s < MaxTrackedSides; s++)
            {
                if (s == z.Owner) continue;
                float p = zoneSidePower[row + s];
                if (p > topContenderPower)
                {
                    topContenderPower = p;
                    topContenderSide = (byte)s;
                }
            }

            float nextStrength;
            if (z.Owner == 0)
            {
                nextStrength = Zone.Clamp01(0.25f - 0.15f * (topContenderPower / (topContenderPower + 12f)));
            }
            else
            {
                float fNorm = friendlyPower / (friendlyPower + 12f);
                float cNorm = topContenderPower / (topContenderPower + 12f);
                nextStrength = Zone.Clamp01(0.25f + 0.75f * fNorm - 0.30f * cNorm);
            }

            float nextSupply = topContenderPower > 0f
                ? Zone.Clamp01(1f - 0.5f * (topContenderPower / (topContenderPower + friendlyPower + 4f)))
                : 1f;

            model.UpdateZoneMetrics(z.Id, nextStrength, nextSupply);
            // shortcut: M1 read-only spine mirrors live Airbase/Building ownership instead of auto-capturing zones; upgrade in M2/M4 when regiments actively contest zones.
        }
    }

    private byte DominantLivingBuildingOwner(List<Building> buildings)
    {
        for (int i = 0; i < buildings.Count; i++)
        {
            Building b = buildings[i];
            if (b != null && !b.disabled && b.NetworkHQ != null)
            {
                byte side = sideMap.SideOf(b.NetworkHQ);
                if (side != 0) return side;
            }
        }
        return 0;
    }

    private static float EvaluateUnitPower(Unit unit)
    {
        if (unit is GroundVehicle)
            return Math.Max(1f, unit.CaptureStrength + 1f) * UnitHealthRatio(unit);

        if (unit is Building)
        {
            float baseWeight = unit.definition is BuildingDefinition bd && bd.buildingType == BuildingType.DEF
                ? 2.5f
                : 1.0f;
            return baseWeight * UnitHealthRatio(unit);
        }

        if (unit is Ship)
            return 3f * UnitHealthRatio(unit);

        return 0f;
    }

    private static float UnitHealthRatio(Unit unit)
    {
        var parts = unit.damageables;
        if (parts == null || parts.Count == 0) return 1f;

        float sum = 0f;
        int counted = 0;
        for (int i = 0; i < parts.Count; i++)
        {
            if (parts[i].Removed)
            {
                counted++;
                continue;
            }
            if (parts[i].Damageable is UnitPart part && part != null)
            {
                sum += Math.Clamp(part.hitPoints / 100f, 0f, 1f);
                counted++;
            }
        }
        return counted > 0 ? Math.Max(0.1f, sum / counted) : 1f;
    }

    private void EnsureZoneBuffers(int zoneCount)
    {
        int requiredPower = zoneCount * MaxTrackedSides;
        if (zoneSidePower.Length < requiredPower)
            zoneSidePower = new float[requiredPower];

        if (zoneSearchRadiusSq.Length < zoneCount)
            zoneSearchRadiusSq = new float[zoneCount];

        IReadOnlyList<Zone> zones = model.Zones;
        for (int i = 0; i < zoneCount; i++)
        {
            float r = Math.Max(zones[i].RadiusM, MinUnitSearchRadiusM);
            zoneSearchRadiusSq[i] = r * r;
        }

        if (prevOwners.Length < zoneCount)
        {
            prevOwners = new byte[zoneCount];
            prevStrengths = new float[zoneCount];
            prevSupplies = new float[zoneCount];
            prevHolds = new float[zoneCount];
            prevCandidates = new byte[zoneCount];
        }
    }

    private void SnapshotBaseline()
    {
        IReadOnlyList<Zone> zones = model.Zones;
        EnsureZoneBuffers(zones.Count);
        for (int i = 0; i < zones.Count; i++)
        {
            Zone z = zones[i];
            prevOwners[i] = z.Owner;
            prevStrengths[i] = z.Strength;
            prevSupplies[i] = z.Supply;
            prevHolds[i] = z.CaptureHoldSeconds;
            prevCandidates[i] = z.CandidateOwner;
        }
    }

    private WarModelDelta BuildZoneDelta(int baseRevision, int newRevision, float gameTime)
    {
        IReadOnlyList<Zone> zones = model.Zones;
        zoneDeltas.Clear();
        bool ownerChanged = false;
        for (int i = 0; i < zones.Count; i++)
        {
            Zone z = zones[i];
            bool changed =
                z.Owner != prevOwners[i] ||
                MathF.Abs(z.Strength - prevStrengths[i]) > WarRules.StrengthChangeEpsilon ||
                MathF.Abs(z.Supply - prevSupplies[i]) > WarRules.StrengthChangeEpsilon ||
                MathF.Abs(z.CaptureHoldSeconds - prevHolds[i]) > 0.05f ||
                z.CandidateOwner != prevCandidates[i];
            if (!changed) continue;
            if (z.Owner != prevOwners[i]) ownerChanged = true;
            zoneDeltas.Add(new WarZoneDelta
            {
                ZoneId = z.Id,
                Owner = z.Owner,
                Strength = z.Strength,
                Supply = z.Supply,
                CaptureHoldSeconds = z.CaptureHoldSeconds,
                CandidateOwner = z.CandidateOwner,
            });
        }

        WarFrontSnapshot[] fronts = Array.Empty<WarFrontSnapshot>();
        if (ownerChanged)
        {
            IReadOnlyList<Front> list = model.Fronts;
            fronts = list.Count > 0 ? new WarFrontSnapshot[list.Count] : Array.Empty<WarFrontSnapshot>();
            for (int i = 0; i < list.Count; i++)
            {
                Front f = list[i];
                fronts[i] = new WarFrontSnapshot
                {
                    Id = f.Id,
                    Side = f.Side,
                    ComponentId = f.ComponentId,
                    LinkIds = (int[])f.LinkIds.Clone(),
                    RegimentIds = (int[])f.RegimentIds.Clone(),
                    Posture = f.Posture,
                    CommanderId = f.CommanderId,
                    HqZoneId = f.HqZoneId,
                    Aggressiveness = f.Aggressiveness,
                    PlanSentence = f.PlanSentence,
                };
            }
        }

        return new WarModelDelta
        {
            BaseRevision = baseRevision,
            NewRevision = newRevision,
            GameTime = gameTime,
            ZoneDeltas = zoneDeltas.Count > 0 ? zoneDeltas.ToArray() : Array.Empty<WarZoneDelta>(),
            FrontsChanged = ownerChanged,
            Fronts = fronts,
        };
    }

    private void ApplySaveStub(JObject obj)
    {
        if (!(obj["zones"] is JArray savedZones)) return;
        for (int i = 0; i < savedZones.Count; i++)
        {
            if (!(savedZones[i] is JObject item)) continue;
            int id = (int?)item["id"] ?? 0;
            if (!model.TryGetZone(id, out Zone z)) continue;
            byte owner = (byte)((int?)item["owner"] ?? z.Owner);
            float strength = (float?)item["strength"] ?? z.Strength;
            float supply = (float?)item["supply"] ?? z.Supply;
            if (z.Kind != WarZoneKind.Airbase && owner != z.Owner)
                model.SetZoneOwner(z.Id, owner);
            model.UpdateZoneMetrics(z.Id, strength, supply);
        }
    }

    private void BindWarState() =>
        WarState.Bind(
            IsAvailable,
            () => model.Revision,
            () => model.GameTime,
            () => model.ToSnapshotView(),
            model.TryGetZoneView,
            model.TryGetPoolView,
            ResetForScene);

    private bool IsAvailable() =>
        MissionManager.IsRunning && model.HasGraph && (GameAccess.IsServer() || remoteSynced);

    private static float CurrentMissionTime()
    {
        MissionManager mm = NetworkSceneSingleton<MissionManager>.i;
        return mm != null ? mm.MissionTime : Time.timeSinceLevelLoad;
    }
}
