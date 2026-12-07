using System;
using System.Collections.Generic;
using System.Diagnostics;
using BepInEx.Bootstrap;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Theater.Domain.War;

namespace BoscaliSummer.Features.Theater.Runtime.War;

[DefaultExecutionOrder(61)]
internal sealed class WarRegimentSteerer : MonoBehaviour, ISceneService
{
    internal static WarRegimentSteerer Active { get; private set; }

    internal const int MaxRaycastsPerFrameBudget = 16;
    private const int RaycastsPerFrameCap = 6;
    private const int MaxTrackedUnits = 1024;
    private const int MaxSnapCacheEntries = 1024;
    private const float SnapCacheCellM = 40f;
    private const float TargetShiftThresholdM = 120f;
    private const float FormationSpacingM = 55f;

    private struct VehicleMeta
    {
        public bool IsSupport;
        public WarRegimentRole Role;
    }

    private sealed class SlotState
    {
        public GroundVehicle Vehicle;
        public float DesiredX;
        public float DesiredZ;
        public float FallbackX;
        public float FallbackZ;
        public GlobalPosition Destination;
        public bool HasDestination;
        public bool NeedsRaycast;

        public void Reset()
        {
            Vehicle = null;
            DesiredX = 0f;
            DesiredZ = 0f;
            FallbackX = 0f;
            FallbackZ = 0f;
            Destination = default;
            HasDestination = false;
            NeedsRaycast = false;
        }
    }

    private readonly Dictionary<int, SlotState> slots = new Dictionary<int, SlotState>(256);
    private readonly Stack<SlotState> slotPool = new Stack<SlotState>(128);
    private readonly Dictionary<int, VehicleMeta> metaCache = new Dictionary<int, VehicleMeta>(256);
    private readonly Dictionary<long, GlobalPosition> terrainSnapCache = new Dictionary<long, GlobalPosition>(256);
    private readonly Dictionary<int, Front> frontLookup = new Dictionary<int, Front>(16);
    private readonly Dictionary<long, Offensive> offensiveByFront = new Dictionary<long, Offensive>(8);
    private readonly Dictionary<byte, Offensive> primaryOffensiveBySide = new Dictionary<byte, Offensive>(4);
    private readonly Queue<int> dirtyQueue = new Queue<int>(256);
    private readonly HashSet<int> dirtyQueued = new HashSet<int>(256);
    private readonly List<int> pruneIds = new List<int>(64);
    private readonly HashSet<int> seenIds = new HashSet<int>(256);

    private static int rtsInstalled = -1;
    private Func<bool> tacticsEnabled;
    private WarSpineService spine;
    private int lastFrameRaycasts;

    internal int SteeredUnitCount => slots.Count;
    internal int LastFrameRaycasts => lastFrameRaycasts;
    internal int MaxRaycastsPerFrameObserved { get; private set; }
    internal float MaxSteerTickMs { get; private set; }

    internal bool SteeringEnabled =>
        GameAccess.IsServer() && !HasRtsCommander() && (tacticsEnabled == null || tacticsEnabled());

    private void Awake() => Active = this;

    internal void Configure(WarSpineService owner, Func<bool> allowTactics)
    {
        spine = owner;
        tacticsEnabled = allowTactics;
    }

    public void ResetForScene()
    {
        foreach (SlotState s in slots.Values)
        {
            s.Reset();
            if (slotPool.Count < 256) slotPool.Push(s);
        }
        slots.Clear();
        metaCache.Clear();
        terrainSnapCache.Clear();
        frontLookup.Clear();
        offensiveByFront.Clear();
        primaryOffensiveBySide.Clear();
        dirtyQueue.Clear();
        dirtyQueued.Clear();
        pruneIds.Clear();
        seenIds.Clear();
        lastFrameRaycasts = 0;
        MaxRaycastsPerFrameObserved = 0;
        MaxSteerTickMs = 0f;
    }

    private void OnDestroy()
    {
        ResetForScene();
        if (ReferenceEquals(Active, this)) Active = null;
    }

    internal static bool HasRtsCommander()
    {
        if (rtsInstalled < 0)
            rtsInstalled = Chainloader.PluginInfos.ContainsKey("com.groundcontrol.rts") ? 1 : 0;
        return rtsInstalled == 1;
    }

    internal void CollectUnitInputs(WarSideMap sideMap, List<WarUnitInput> output, Func<int, bool> excludeUnit = null)
    {
        output.Clear();
        List<Unit> all = UnitRegistry.allUnits;
        if (all == null) return;

        int count = all.Count;
        for (int i = 0; i < count; i++)
        {
            if (all[i] is GroundVehicle vehicle)
                CollectSlicedVehicle(vehicle, sideMap, output, excludeUnit);
        }
    }

    internal void CollectSlicedVehicle(
        GroundVehicle vehicle,
        WarSideMap sideMap,
        List<WarUnitInput> output,
        Func<int, bool> excludeUnit = null)
    {
        if (vehicle == null || !vehicle.IsServer || vehicle.disabled) return;
        if (!IsMotionEligible(vehicle)) return;

        int unitId = vehicle.GetInstanceID();
        if (excludeUnit != null && excludeUnit(unitId)) return;

        VehicleMeta meta = GetOrComputeMeta(unitId, vehicle);
        if (meta.IsSupport) return;

        byte side = sideMap.SideOf(vehicle.NetworkHQ);
        if (side == 0) return;

        GlobalPosition pos = vehicle.GlobalPosition();
        if (!float.IsFinite(pos.x) || !float.IsFinite(pos.z)) return;

        float strength = Math.Max(1f, vehicle.CaptureStrength + 1f);
        output.Add(new WarUnitInput(unitId, side, meta.Role, pos.x, pos.z, strength));
        EnsureSlot(unitId, vehicle);
    }

    private void EnsureSlot(int unitId, GroundVehicle vehicle)
    {
        if (!slots.TryGetValue(unitId, out SlotState slot))
        {
            if (slots.Count >= MaxTrackedUnits) return;
            slot = slotPool.Count > 0 ? slotPool.Pop() : new SlotState();
            slot.Reset();
            slot.Vehicle = vehicle;
            slots[unitId] = slot;
        }
        else
        {
            slot.Vehicle = vehicle;
        }
    }

    internal void Enroll(GroundVehicle vehicle)
    {
        if (!SteeringEnabled || !IsEligible(vehicle) || spine == null || !spine.HasGraph) return;
        int unitId = vehicle.GetInstanceID();
        EnsureSlot(unitId, vehicle);

        if (spine.TryGetNearestStagingPoint(vehicle.NetworkHQ, vehicle.GlobalPosition(), out float tx, out float tz) &&
            slots.TryGetValue(unitId, out SlotState slot))
            QueueSlotTarget(unitId, slot, tx, tz, tx, tz);
    }

    internal void SyncAssignments(WarModel model)
    {
        if (model == null || !model.HasGraph) return;
        if (!SteeringEnabled)
        {
            if (slots.Count > 0) ResetForScene();
            return;
        }

        long t0 = Stopwatch.GetTimestamp();
        seenIds.Clear();

        frontLookup.Clear();
        IReadOnlyList<Front> fronts = model.Fronts;
        for (int i = 0; i < fronts.Count; i++)
            frontLookup[fronts[i].Id] = fronts[i];

        offensiveByFront.Clear();
        primaryOffensiveBySide.Clear();
        IReadOnlyList<Offensive> offs = model.Offensives;
        for (int i = 0; i < offs.Count; i++)
        {
            Offensive o = offs[i];
            long key = OffensiveKey(o.Side, o.FrontId);
            if (!offensiveByFront.ContainsKey(key)) offensiveByFront[key] = o;
            if (!primaryOffensiveBySide.ContainsKey(o.Side)) primaryOffensiveBySide[o.Side] = o;
        }

        IReadOnlyList<Regiment> regiments = model.Regiments;
        for (int i = 0; i < regiments.Count; i++)
        {
            Regiment r = regiments[i];
            if (!ResolveRegimentTarget(model, r, out float tx, out float tz, out float fx, out float fz))
                continue;

            int[] unitIds = r.UnitIds;
            for (int u = 0; u < unitIds.Length; u++)
            {
                int unitId = unitIds[u];
                seenIds.Add(unitId);
                if (!slots.TryGetValue(unitId, out SlotState slot) || slot.Vehicle == null || slot.Vehicle.disabled)
                    continue;

                int col = (u % 3) - 1;
                int row = u / 3;
                float ox = tx + col * FormationSpacingM;
                float oz = tz - row * FormationSpacingM;
                QueueSlotTarget(unitId, slot, ox, oz, fx, fz);
            }
        }

        pruneIds.Clear();
        foreach (KeyValuePair<int, SlotState> kvp in slots)
        {
            SlotState s = kvp.Value;
            if (!seenIds.Contains(kvp.Key) || !IsMotionEligible(s.Vehicle))
                pruneIds.Add(kvp.Key);
        }
        for (int i = 0; i < pruneIds.Count; i++)
        {
            int id = pruneIds[i];
            if (slots.TryGetValue(id, out SlotState removed))
            {
                slots.Remove(id);
                removed.Reset();
                if (slotPool.Count < 256) slotPool.Push(removed);
            }
            dirtyQueued.Remove(id);
        }

        float ms = (float)((Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency);
        if (ms > MaxSteerTickMs) MaxSteerTickMs = ms;
    }

    internal bool TryGetDestination(GroundVehicle vehicle, out GlobalPosition destination)
    {
        destination = default;
        if (!SteeringEnabled || vehicle == null) return false;
        int unitId = vehicle.GetInstanceID();
        if (!slots.TryGetValue(unitId, out SlotState slot) || !slot.HasDestination) return false;
        destination = slot.Destination;
        return true;
    }

    private void Update()
    {
        lastFrameRaycasts = 0;
        if (!MissionManager.IsRunning || !SteeringEnabled || dirtyQueue.Count == 0) return;

        while (lastFrameRaycasts < RaycastsPerFrameCap && dirtyQueue.Count > 0)
        {
            int unitId = dirtyQueue.Dequeue();
            dirtyQueued.Remove(unitId);

            if (!slots.TryGetValue(unitId, out SlotState slot) || !slot.NeedsRaycast) continue;
            if (slot.Vehicle == null || slot.Vehicle.disabled) continue;

            if (TryResolveTerrainCached(slot.DesiredX, slot.DesiredZ, ref lastFrameRaycasts, out GlobalPosition ground))
            {
                slot.Destination = ground;
                slot.HasDestination = true;
                slot.NeedsRaycast = false;
                continue;
            }

            if (lastFrameRaycasts < RaycastsPerFrameCap &&
                (MathF.Abs(slot.FallbackX - slot.DesiredX) > 1f || MathF.Abs(slot.FallbackZ - slot.DesiredZ) > 1f) &&
                TryResolveTerrainCached(slot.FallbackX, slot.FallbackZ, ref lastFrameRaycasts, out GlobalPosition fbGround))
            {
                slot.Destination = fbGround;
                slot.HasDestination = true;
                slot.NeedsRaycast = false;
                continue;
            }

            slot.Destination = new GlobalPosition(slot.DesiredX, Datum.LocalSeaY, slot.DesiredZ);
            slot.HasDestination = true;
            slot.NeedsRaycast = false;
        }

        if (lastFrameRaycasts > MaxRaycastsPerFrameObserved)
            MaxRaycastsPerFrameObserved = lastFrameRaycasts;
    }

    private bool TryResolveTerrainCached(float x, float z, ref int raycasts, out GlobalPosition ground)
    {
        ground = default;
        if (!float.IsFinite(x) || !float.IsFinite(z)) return false;

        long key = SnapCacheKey(x, z);
        if (terrainSnapCache.TryGetValue(key, out ground))
            return true;

        if (raycasts >= RaycastsPerFrameCap) return false;
        raycasts++;
        if (!TryRaycastTerrain(x, z, out ground)) return false;

        if (terrainSnapCache.Count >= MaxSnapCacheEntries) terrainSnapCache.Clear();
        terrainSnapCache[key] = ground;
        return true;
    }

    private static long SnapCacheKey(float x, float z)
    {
        int gx = (int)MathF.Round(x / SnapCacheCellM);
        int gz = (int)MathF.Round(z / SnapCacheCellM);
        return ((long)gx << 32) | (uint)gz;
    }

    private void QueueSlotTarget(int unitId, SlotState slot, float desiredX, float desiredZ, float fallbackX, float fallbackZ)
    {
        if (!float.IsFinite(desiredX) || !float.IsFinite(desiredZ) || slot == null) return;

        float dx = desiredX - slot.DesiredX;
        float dz = desiredZ - slot.DesiredZ;
        if (slot.HasDestination && dx * dx + dz * dz < TargetShiftThresholdM * TargetShiftThresholdM)
            return;

        slot.DesiredX = desiredX;
        slot.DesiredZ = desiredZ;
        slot.FallbackX = float.IsFinite(fallbackX) ? fallbackX : desiredX;
        slot.FallbackZ = float.IsFinite(fallbackZ) ? fallbackZ : desiredZ;
        slot.NeedsRaycast = true;

        if (dirtyQueued.Add(unitId))
            dirtyQueue.Enqueue(unitId);
    }

    private static bool TryRaycastTerrain(float x, float z, out GlobalPosition ground)
    {
        ground = default;
        if (!float.IsFinite(x) || !float.IsFinite(z)) return false;
        if (!PathfindingAgent.RaycastTerrain(new GlobalPosition(x, 0f, z), out RaycastHit hit)) return false;
        if (hit.point.y < Datum.LocalSeaY || hit.normal.y < 0.55f) return false;
        ground = hit.point.ToGlobalPosition();
        return true;
    }

    private bool ResolveRegimentTarget(
        WarModel model,
        Regiment r,
        out float tx,
        out float tz,
        out float fx,
        out float fz)
    {
        tx = tz = fx = fz = 0f;
        Zone fallbackZone = model.TryGetZone(r.ZoneId, out Zone rz) ? rz : null;
        if (fallbackZone != null)
        {
            fx = fallbackZone.X;
            fz = fallbackZone.Z;
        }

        Offensive off = FindRegimentOffensive(r);
        if (off != null && off.PathZoneIds.Length > 0)
        {
            int targetId = PickOffensiveTargetZone(model, off);
            if (model.TryGetZone(targetId, out Zone targetZone))
            {
                if (off.Phase == WarOffensivePhase.Attack)
                {
                    if (TrySampleLinkPoint(model, r.Side, targetZone, 0.80f, out tx, out tz))
                        return true;
                    tx = targetZone.X;
                    tz = targetZone.Z;
                    return true;
                }

                if (off.Phase == WarOffensivePhase.BuildUp)
                {
                    if (TrySampleLinkPoint(model, r.Side, targetZone, 0.30f, out tx, out tz))
                        return true;
                }
            }
        }

        if (frontLookup.TryGetValue(r.FrontId, out Front front) && front.LinkIds.Length > 0)
        {
            int linkId = front.LinkIds[Math.Abs(r.Id) % front.LinkIds.Length];
            if (model.TryGetLink(linkId, out Link link) &&
                model.TryGetZone(link.ZoneA, out Zone za) &&
                model.TryGetZone(link.ZoneB, out Zone zb))
            {
                float ratio = FrontLineGeometry.ComputeStrengthRatio(za.Strength, zb.Strength);
                float offset = front.Posture == WarPosture.FallBack ? 0.16f
                    : front.Posture == WarPosture.Attack ? 0.00f
                    : 0.08f;
                float biased = za.Owner == r.Side
                    ? Math.Clamp(ratio - offset, 0.05f, 0.95f)
                    : Math.Clamp(ratio + offset, 0.05f, 0.95f);
                (tx, tz) = FrontLineGeometry.SampleRoadPath(link.RoadPath, za.X, za.Z, zb.X, zb.Z, biased, out _, out _);
                if (fallbackZone == null)
                {
                    Zone own = za.Owner == r.Side ? za : zb;
                    fx = own.X;
                    fz = own.Z;
                }
                return true;
            }
        }

        if (fallbackZone != null)
        {
            tx = fallbackZone.X;
            tz = fallbackZone.Z;
            return true;
        }
        return false;
    }

    private static bool TrySampleLinkPoint(
        WarModel model,
        byte side,
        Zone enemyZone,
        float fromFriendlyFraction,
        out float px,
        out float pz)
    {
        px = pz = 0f;
        for (int i = 0; i < enemyZone.LinkIds.Length; i++)
        {
            if (!model.TryGetLink(enemyZone.LinkIds[i], out Link link)) continue;
            if (!model.TryGetZone(link.ZoneA, out Zone za) || !model.TryGetZone(link.ZoneB, out Zone zb)) continue;
            if (za.Owner != side && zb.Owner != side) continue;

            float ratio = za.Owner == side ? fromFriendlyFraction : (1f - fromFriendlyFraction);
            (px, pz) = FrontLineGeometry.SampleRoadPath(link.RoadPath, za.X, za.Z, zb.X, zb.Z, ratio, out _, out _);
            return true;
        }
        return false;
    }

    private static long OffensiveKey(byte side, int frontId) => ((long)side << 32) | (uint)frontId;

    private Offensive FindRegimentOffensive(Regiment r)
    {
        if (offensiveByFront.TryGetValue(OffensiveKey(r.Side, r.FrontId), out Offensive o)) return o;
        if (r.Role == WarRegimentRole.Strike && primaryOffensiveBySide.TryGetValue(r.Side, out Offensive fallback))
            return fallback;
        return null;
    }

    private static int PickOffensiveTargetZone(WarModel model, Offensive off)
    {
        for (int i = 0; i < off.PathZoneIds.Length; i++)
        {
            int zid = off.PathZoneIds[i];
            if (model.TryGetZone(zid, out Zone z) && z.Owner != off.Side) return zid;
        }
        return off.PathZoneIds[off.PathZoneIds.Length - 1];
    }

    private static WarRegimentRole ClassifyRole(GroundVehicle vehicle)
    {
        if (vehicle.CaptureStrength > 0.05f)
            return WarRegimentRole.Strike;
        if (vehicle.definition is VehicleDefinition def)
        {
            RoleIdentity role = def.roleIdentity;
            if (role.antiSurface >= 0.5f && role.antiAir < 0.5f)
                return WarRegimentRole.Strike;
            if (role.antiAir >= 0.4f || role.antiRadar >= 0.4f || role.antiMissile >= 0.4f)
                return WarRegimentRole.Line;
        }
        return WarRegimentRole.Reserve;
    }

    private static bool IsMotionEligible(GroundVehicle vehicle) =>
        vehicle != null &&
        vehicle.IsServer &&
        !vehicle.disabled &&
        !vehicle.GetHoldPosition() &&
        vehicle.UnitCommand != null &&
        vehicle.navigateToObjectives &&
        !vehicle.commandedDestination &&
        !vehicle.IsSlung();

    private bool IsEligible(GroundVehicle vehicle) =>
        IsMotionEligible(vehicle) && !GetOrComputeMeta(vehicle.GetInstanceID(), vehicle).IsSupport;

    private VehicleMeta GetOrComputeMeta(int unitId, GroundVehicle vehicle)
    {
        if (metaCache.TryGetValue(unitId, out VehicleMeta cached)) return cached;
        bool support = vehicle.GetComponentInChildren<MobileArtilleryAI>(true) != null ||
                       vehicle.GetComponentInChildren<RearmVehicleAI>(true) != null ||
                       vehicle.GetComponentInChildren<Rearmer>(true) != null ||
                       vehicle.GetComponentInChildren<Repairer>(true) != null;
        var meta = new VehicleMeta
        {
            IsSupport = support,
            Role = ClassifyRole(vehicle),
        };
        if (metaCache.Count >= MaxTrackedUnits * 2) metaCache.Clear();
        metaCache[unitId] = meta;
        return meta;
    }
}
