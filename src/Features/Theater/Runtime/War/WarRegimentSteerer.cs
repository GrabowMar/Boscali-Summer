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
    private const int RaycastsPerFrameCap = 6;
    private const int BrigadeSyncRaycastCap = 32;
    private const int MaxTrackedUnits = 1024;
    private const int MaxSnapCacheEntries = 1024;
    private const float SnapCacheCellM = 40f;
    private const float TargetShiftThresholdM = 120f;
    private const float DirectShiftThresholdM = 45f;
    private const float DirectReissueIntervalS = 6f;
    private const float FormationSpacingM = 45f;
    private const float PatrolReachRadiusM = 180f;
    private const float PatrolAdvanceCooldownS = 6f;
    private const float GarrisonSettleRadiusM = 55f;
    private const float FireSupportSettleRadiusM = 75f;
    private const float DefaultMoveSpeedMps = 12f;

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

    private sealed class BrigadeRuntimeState
    {
        public int PatrolLeg;
        public float LastPatrolAdvanceAt;
    }

    private sealed class VehicleDispatchState
    {
        public float LastIssuedX;
        public float LastIssuedZ;
        public float LastIssuedAt;
        public bool HasIssued;
        public bool Holding;
        public GroundVehicle PendingVehicle;
        public GlobalPosition PendingDestination;
        public float CommandTime;

        public void Reset()
        {
            LastIssuedX = 0f;
            LastIssuedZ = 0f;
            LastIssuedAt = 0f;
            HasIssued = false;
            Holding = false;
            PendingVehicle = null;
        }
    }

    private readonly Dictionary<int, SlotState> slots = new Dictionary<int, SlotState>(256);
    private readonly Stack<SlotState> slotPool = new Stack<SlotState>(128);
    private readonly Dictionary<int, VehicleMeta> metaCache = new Dictionary<int, VehicleMeta>(256);
    private readonly Dictionary<long, GlobalPosition> terrainSnapCache = new Dictionary<long, GlobalPosition>(256);
    private readonly Dictionary<int, Front> frontLookup = new Dictionary<int, Front>(16);
    private readonly Dictionary<long, Offensive> offensiveByFront = new Dictionary<long, Offensive>(8);
    private readonly Queue<int> dirtyQueue = new Queue<int>(256);
    private readonly HashSet<int> dirtyQueued = new HashSet<int>(256);
    private readonly List<int> pruneIds = new List<int>(64);
    private readonly HashSet<int> seenIds = new HashSet<int>(256);

    // Direct brigade steering scratch buffers (zero steady-state per-tick heap allocations).
    private readonly Dictionary<int, GroundVehicle> vehicleByPersistentId = new Dictionary<int, GroundVehicle>(512);
    private readonly Dictionary<int, GroundVehicle> vehicleByInstanceId = new Dictionary<int, GroundVehicle>(512);
    private readonly Dictionary<int, RearmVehicleAI> rearmAiCache = new Dictionary<int, RearmVehicleAI>(256);
    private readonly Dictionary<int, VehicleDispatchState> dispatchByUnit = new Dictionary<int, VehicleDispatchState>(512);
    private readonly Stack<VehicleDispatchState> dispatchPool = new Stack<VehicleDispatchState>(128);
    private readonly WarRouteQueue routes = new WarRouteQueue();
    internal int PendingRoutes => routes.Count;
    internal int MaxRoutesPerFrameObserved { get; private set; }
    internal int RoutesIssued { get; private set; }
    private readonly Dictionary<int, BrigadeRuntimeState> brigadeStates = new Dictionary<int, BrigadeRuntimeState>(64);
    private readonly Dictionary<int, int> frontBrigadeTotals = new Dictionary<int, int>(16);
    private readonly Dictionary<int, int> frontBrigadeCursors = new Dictionary<int, int>(16);
    private readonly List<GroundVehicle> brigadeUnitScratch = new List<GroundVehicle>(16);
    private readonly HashSet<PersistentID> activeBridgeIds = new HashSet<PersistentID>(512);
    private readonly HashSet<int> seenBrigadeIds = new HashSet<int>(64);
    private readonly HashSet<int> seenDispatchUnits = new HashSet<int>(512);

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
        dirtyQueue.Clear();
        dirtyQueued.Clear();
        pruneIds.Clear();
        seenIds.Clear();

        vehicleByPersistentId.Clear();
        vehicleByInstanceId.Clear();
        rearmAiCache.Clear();
        foreach (VehicleDispatchState d in dispatchByUnit.Values)
        {
            d.Reset();
            if (dispatchPool.Count < 256) dispatchPool.Push(d);
        }
        dispatchByUnit.Clear();
        routes.Clear();
        MaxRoutesPerFrameObserved = RoutesIssued = 0;
        brigadeStates.Clear();
        frontBrigadeTotals.Clear();
        frontBrigadeCursors.Clear();
        brigadeUnitScratch.Clear();
        activeBridgeIds.Clear();
        seenBrigadeIds.Clear();
        seenDispatchUnits.Clear();
        GroundControlBridge.PruneMissing(null);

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
        // With steering off a slot only makes SyncBrigades wipe every cache on the next tick.
        if (SteeringEnabled) EnsureSlot(unitId, vehicle);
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

    /// <summary>
    /// Direct server-side brigade steering for all persistent WarModel.Brigades:
    /// computes formation slots per standing mission, immediately issues throttled server
    /// UnitCommand.SetDestination orders (bypassing the 4s CheckObstacles lag), neutralizes
    /// support-truck RearmVehicleAI hijacks, and populates GroundControlBridge.
    /// </summary>
    internal void SyncBrigades(
        WarModel model,
        IReadOnlyList<Unit> allUnits,
        Func<byte, int, (bool ok, float x, float z)> escortPositionLookup)
    {
        if (model == null || !model.HasGraph) return;
        if (!SteeringEnabled)
        {
            if (slots.Count > 0 || brigadeStates.Count > 0 || GroundControlBridge.HasAnyControl)
                ResetForScene();
            return;
        }

        IReadOnlyList<Brigade> brigades = model.Brigades;
        if (brigades == null || brigades.Count == 0)
        {
            routes.Clear();
            seenDispatchUnits.Clear();
            seenBrigadeIds.Clear();
            if (dispatchByUnit.Count > 0) PruneStaleRuntimeEntries();
            GroundControlBridge.PruneMissing(null);
            return;
        }

        long t0 = Stopwatch.GetTimestamp();
        float now = Time.timeSinceLevelLoad;
        int tickRaycasts = 0;

        RebuildVehicleLookups(allUnits ?? UnitRegistry.allUnits);
        RebuildFrontAndOffensiveMaps(model);

        frontBrigadeTotals.Clear();
        frontBrigadeCursors.Clear();
        for (int i = 0; i < brigades.Count; i++)
        {
            Brigade b = brigades[i];
            if (b == null || b.FrontId <= 0 || b.HasMicroOrder) continue;
            if (b.Mission != WarBrigadeMission.Frontline && b.Mission != WarBrigadeMission.Fallback) continue;
            frontBrigadeTotals[b.FrontId] = frontBrigadeTotals.TryGetValue(b.FrontId, out int c) ? c + 1 : 1;
        }

        activeBridgeIds.Clear();
        seenBrigadeIds.Clear();
        seenDispatchUnits.Clear();
        seenIds.Clear();

        for (int i = 0; i < brigades.Count; i++)
        {
            Brigade brigade = brigades[i];
            if (brigade == null || brigade.UnitIds == null || brigade.UnitIds.Length == 0) continue;
            seenBrigadeIds.Add(brigade.Id);

            brigadeUnitScratch.Clear();
            float sumX = 0f;
            float sumZ = 0f;
            int[] unitIds = brigade.UnitIds;
            for (int u = 0; u < unitIds.Length; u++)
            {
                if (!TryFindLiveVehicle(unitIds[u], out GroundVehicle gv)) continue;
                GlobalPosition gp = gv.GlobalPosition();
                if (!float.IsFinite(gp.x) || !float.IsFinite(gp.z)) continue;
                brigadeUnitScratch.Add(gv);
                sumX += gp.x;
                sumZ += gp.z;
            }

            int aliveCount = brigadeUnitScratch.Count;
            brigade.AliveCount = aliveCount;
            if (aliveCount == 0) continue;

            float centerX = sumX / aliveCount;
            float centerZ = sumZ / aliveCount;
            brigade.X = centerX;
            brigade.Z = centerZ;

            Front front = brigade.FrontId > 0 && frontLookup.TryGetValue(brigade.FrontId, out Front foundFront) &&
                foundFront.Side == brigade.Side ? foundFront : null;
            Offensive offensive = front != null &&
                offensiveByFront.TryGetValue(OffensiveKey(brigade.Side, front.Id), out Offensive foundOff)
                ? foundOff : null;

            float damageWeight = ComputeBrigadeCombatWeight(model, brigade, front);
            bool templateManagedSupport =
                brigade.Template == WarBrigadeTemplate.Logistics ||
                brigade.Template == WarBrigadeTemplate.Engineer ||
                brigade.Template == WarBrigadeTemplate.Artillery;
            PersistentID focusTargetId = brigade.FocusUnitId > 0
                ? new PersistentID { Id = (uint)brigade.FocusUnitId }
                : PersistentID.None;

            ResolveBrigadeAnchorAndMode(
                model,
                brigade,
                front,
                offensive,
                brigadeUnitScratch,
                centerX,
                centerZ,
                now,
                escortPositionLookup,
                out float anchorX,
                out float anchorZ,
                out float headingX,
                out float headingZ,
                out bool holdWhenSettled,
                out float settleRadiusM,
                out bool usePolylineSpread,
                out bool useRingSpread,
                out float ringRadiusM,
                out float sliceStart01,
                out float sliceEnd01);

            float distToAnchor = Mathf.Sqrt((anchorX - centerX) * (anchorX - centerX) + (anchorZ - centerZ) * (anchorZ - centerZ));
            brigade.EtaSeconds = distToAnchor > 60f ? distToAnchor / DefaultMoveSpeedMps : 0f;

            for (int u = 0; u < aliveCount; u++)
            {
                GroundVehicle gv = brigadeUnitScratch[u];
                int instId = gv.GetInstanceID();
                seenIds.Add(instId);
                seenDispatchUnits.Add(instId);

                RearmVehicleAI rearmAi = GetCachedRearmAi(instId, gv);
                bool unitIsSupport = rearmAi != null;
                if (unitIsSupport)
                    NeutralizeRearmAiHijack(rearmAi);

                ComputeUnitSlotPosition(
                    brigade,
                    front,
                    u,
                    aliveCount,
                    unitIsSupport,
                    anchorX,
                    anchorZ,
                    headingX,
                    headingZ,
                    usePolylineSpread,
                    useRingSpread,
                    ringRadiusM,
                    sliceStart01,
                    sliceEnd01,
                    out float slotX,
                    out float slotZ);

                GlobalPosition destPos = ResolveDryDestination(gv, slotX, slotZ, anchorX, anchorZ, ref tickRaycasts);

                // Keep slot table aligned so MissionPositionAdvancePriorityPatch never overrides brigade orders.
                EnsureSlot(instId, gv);
                if (slots.TryGetValue(instId, out SlotState slot))
                {
                    slot.DesiredX = destPos.x;
                    slot.DesiredZ = destPos.z;
                    slot.FallbackX = anchorX;
                    slot.FallbackZ = anchorZ;
                    slot.Destination = destPos;
                    slot.HasDestination = true;
                    slot.NeedsRaycast = false;
                }

                GlobalPosition curPos = gv.GlobalPosition();
                float dx = curPos.x - destPos.x;
                float dz = curPos.z - destPos.z;
                float distSq = dx * dx + dz * dz;

                bool isHolding = DispatchVehicleOrder(
                    gv, instId, destPos, distSq, holdWhenSettled, settleRadiusM, now,
                    unstowOnHold: brigade.Mission == WarBrigadeMission.FireSupport);

                if (gv.persistentID.IsValid)
                {
                    activeBridgeIds.Add(gv.persistentID);
                    bool directActive = !isHolding && distSq > 6f * 6f;
                    GroundControlBridge.SetUnitControl(
                        gv.persistentID,
                        brigade.Stance,
                        focusTargetId,
                        templateManagedSupport || unitIsSupport,
                        damageWeight,
                        directActive,
                        destPos.AsVector3());
                }
            }
        }

        brigadeUnitScratch.Clear();
        GroundControlBridge.PruneMissing(activeBridgeIds);
        PruneStaleRuntimeEntries();

        float ms = (float)((Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency);
        if (ms > MaxSteerTickMs) MaxSteerTickMs = ms;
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
        RebuildFrontAndOffensiveMaps(model);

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
        if (!MissionManager.IsRunning || !SteeringEnabled)
        {
            if (routes.Count > 0) routes.Clear();
            return;
        }
        if (routes.Count > 0) ProcessRoutes();
        if (dirtyQueue.Count == 0) return;

        while (lastFrameRaycasts < RaycastsPerFrameCap && dirtyQueue.Count > 0)
        {
            int unitId = dirtyQueue.Dequeue();
            dirtyQueued.Remove(unitId);

            if (!slots.TryGetValue(unitId, out SlotState slot) || !slot.NeedsRaycast) continue;
            if (slot.Vehicle == null || slot.Vehicle.disabled) continue;

            if (TryResolveTerrainCached(slot.DesiredX, slot.DesiredZ, ref lastFrameRaycasts, RaycastsPerFrameCap, out GlobalPosition ground))
            {
                slot.Destination = ground;
                slot.HasDestination = true;
                slot.NeedsRaycast = false;
                continue;
            }

            if (lastFrameRaycasts < RaycastsPerFrameCap &&
                (MathF.Abs(slot.FallbackX - slot.DesiredX) > 1f || MathF.Abs(slot.FallbackZ - slot.DesiredZ) > 1f) &&
                TryResolveTerrainCached(slot.FallbackX, slot.FallbackZ, ref lastFrameRaycasts, RaycastsPerFrameCap, out GlobalPosition fbGround))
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

    private void RebuildVehicleLookups(IReadOnlyList<Unit> allUnits)
    {
        vehicleByPersistentId.Clear();
        vehicleByInstanceId.Clear();
        if (allUnits == null) return;

        int count = allUnits.Count;
        for (int i = 0; i < count; i++)
        {
            if (!(allUnits[i] is GroundVehicle gv) || gv == null || !gv.IsServer || gv.disabled || gv.IsSlung())
                continue;
            if (gv.UnitCommand == null) continue;
            if (gv.persistentID.IsValid)
                vehicleByPersistentId[(int)gv.persistentID.Id] = gv;
            vehicleByInstanceId[gv.GetInstanceID()] = gv;
        }
    }

    private bool TryFindLiveVehicle(int unitId, out GroundVehicle vehicle)
    {
        if (vehicleByPersistentId.TryGetValue(unitId, out vehicle) && vehicle != null && !vehicle.disabled)
            return true;
        if (vehicleByInstanceId.TryGetValue(unitId, out vehicle) && vehicle != null && !vehicle.disabled)
            return true;
        vehicle = null;
        return false;
    }

    private void RebuildFrontAndOffensiveMaps(WarModel model)
    {
        frontLookup.Clear();
        IReadOnlyList<Front> fronts = model.Fronts;
        for (int i = 0; i < fronts.Count; i++)
            frontLookup[fronts[i].Id] = fronts[i];

        offensiveByFront.Clear();
        IReadOnlyList<Offensive> offs = model.Offensives;
        for (int i = 0; i < offs.Count; i++)
        {
            Offensive o = offs[i];
            long key = OffensiveKey(o.Side, o.FrontId);
            if (!offensiveByFront.ContainsKey(key)) offensiveByFront[key] = o;
        }
    }

    private void ResolveBrigadeAnchorAndMode(
        WarModel model,
        Brigade brigade,
        Front front,
        Offensive offensive,
        List<GroundVehicle> units,
        float centerX,
        float centerZ,
        float now,
        Func<byte, int, (bool ok, float x, float z)> escortPositionLookup,
        out float anchorX,
        out float anchorZ,
        out float headingX,
        out float headingZ,
        out bool holdWhenSettled,
        out float settleRadiusM,
        out bool usePolylineSpread,
        out bool useRingSpread,
        out float ringRadiusM,
        out float sliceStart01,
        out float sliceEnd01)
    {
        anchorX = centerX;
        anchorZ = centerZ;
        headingX = 0f;
        headingZ = 1f;
        holdWhenSettled = false;
        settleRadiusM = GarrisonSettleRadiusM;
        usePolylineSpread = false;
        useRingSpread = false;
        ringRadiusM = 220f;
        sliceStart01 = 0f;
        sliceEnd01 = 1f;

        // 1. MicroOverride always takes priority until RejoinFront clears it.
        if (brigade.Mission == WarBrigadeMission.MicroOverride || brigade.HasMicroOrder)
        {
            anchorX = brigade.MicroTargetX;
            anchorZ = brigade.MicroTargetZ;
            ComputeHeading(centerX, centerZ, anchorX, anchorZ, out headingX, out headingZ);
            holdWhenSettled = false;
            return;
        }

        // 2. ConvoyEscort: ride alongside a live VIP General truck or supply convoy.
        if (brigade.Mission == WarBrigadeMission.ConvoyEscort)
        {
            if (escortPositionLookup != null)
            {
                (bool ok, float ex, float ez) = escortPositionLookup(brigade.Side, brigade.Id);
                if (ok && float.IsFinite(ex) && float.IsFinite(ez))
                {
                    anchorX = ex;
                    anchorZ = ez;
                    ComputeHeading(centerX, centerZ, ex, ez, out headingX, out headingZ);
                    holdWhenSettled = false;
                    return;
                }
            }
            if (TryResolveStagingZone(model, brigade, front, centerX, centerZ, out Zone stage))
            {
                anchorX = stage.X;
                anchorZ = stage.Z;
                ComputeHeading(centerX, centerZ, anchorX, anchorZ, out headingX, out headingZ);
                holdWhenSettled = true;
            }
            return;
        }

        // 3. Garrison: defensive perimeter ring around target zone.
        if (brigade.Mission == WarBrigadeMission.Garrison)
        {
            if (TryResolveStagingZone(model, brigade, front, centerX, centerZ, out Zone gz))
            {
                anchorX = gz.X;
                anchorZ = gz.Z;
                useRingSpread = true;
                ringRadiusM = Mathf.Clamp(gz.RadiusM * 0.22f, 180f, 320f);
                holdWhenSettled = true;
            }
            return;
        }

        // 4. Patrol: continuously cycle 3 road/perimeter patrol legs around target zone or link.
        if (brigade.Mission == WarBrigadeMission.Patrol)
        {
            BrigadeRuntimeState rt = GetOrCreateBrigadeState(brigade.Id);
            ComputePatrolLeg(model, brigade, front, centerX, centerZ, rt.PatrolLeg, out float lx, out float lz);
            float dx = lx - centerX;
            float dz = lz - centerZ;
            if (dx * dx + dz * dz <= PatrolReachRadiusM * PatrolReachRadiusM &&
                now - rt.LastPatrolAdvanceAt >= PatrolAdvanceCooldownS)
            {
                rt.PatrolLeg = (rt.PatrolLeg + 1) % 3;
                rt.LastPatrolAdvanceAt = now;
                ComputePatrolLeg(model, brigade, front, centerX, centerZ, rt.PatrolLeg, out lx, out lz);
            }
            anchorX = lx;
            anchorZ = lz;
            ComputeHeading(centerX, centerZ, anchorX, anchorZ, out headingX, out headingZ);
            holdWhenSettled = false;
            return;
        }

        // 5. FireSupport: position artillery/MLRS at ~0.67 * maxRange (6-10 km standoff) behind front/target.
        if (brigade.Mission == WarBrigadeMission.FireSupport)
        {
            ResolveFireSupportAnchor(model, brigade, front, offensive, units, centerX, centerZ,
                out anchorX, out anchorZ, out headingX, out headingZ);
            holdWhenSettled = true;
            settleRadiusM = FireSupportSettleRadiusM;
            return;
        }

        // 6. Reserve: stage safely at assigned or nearest friendly rear zone.
        if (brigade.Mission == WarBrigadeMission.Reserve)
        {
            if (TryResolveStagingZone(model, brigade, front, centerX, centerZ, out Zone rz))
            {
                anchorX = rz.X;
                anchorZ = rz.Z;
                ComputeHeading(centerX, centerZ, anchorX, anchorZ, out headingX, out headingZ);
                holdWhenSettled = true;
            }
            return;
        }

        // 7. Frontline & Fallback: active offensive push when ExecutePlan==true, else hold front/fallback line.
        bool canPush = brigade.Mission == WarBrigadeMission.Frontline &&
            front != null &&
            front.ExecutePlan &&
            !front.IsFallbackLine &&
            !WarTheaterRules.IsFrontPlanFrozen(model, front.Id);

        if (canPush && offensive != null && offensive.PathZoneIds.Length > 0 &&
            WarSupplyLogic.GetOffensiveSupplyFactor(model, offensive, front) >= WarSupplyLogic.StallSupplyThreshold)
        {
            int targetId = WarGeneralAi.GetCurrentTargetZoneId(model, offensive);
            if (model.TryGetZone(targetId, out Zone targetZone) && targetZone.Owner != brigade.Side)
            {
                if (offensive.Phase == WarOffensivePhase.Attack)
                {
                    if (!TrySampleLinkPoint(model, brigade.Side, targetZone, 0.85f, out anchorX, out anchorZ))
                    {
                        anchorX = targetZone.X;
                        anchorZ = targetZone.Z;
                    }
                    ComputeHeading(centerX, centerZ, targetZone.X, targetZone.Z, out headingX, out headingZ);
                    holdWhenSettled = false;
                    return;
                }
                if (offensive.Phase == WarOffensivePhase.BuildUp)
                {
                    if (TrySampleLinkPoint(model, brigade.Side, targetZone, 0.32f, out anchorX, out anchorZ))
                    {
                        ComputeHeading(anchorX, anchorZ, targetZone.X, targetZone.Z, out headingX, out headingZ);
                        holdWhenSettled = false;
                        return;
                    }
                }
            }
        }

        if (canPush && front.Posture == WarPosture.Attack &&
            front.Directive.Intent == WarIntent.Secure &&
            front.Directive.ObjectiveId > 0 &&
            model.TryGetZone(front.Directive.ObjectiveId, out Zone secureZone) &&
            secureZone.Owner != brigade.Side)
        {
            if (!TrySampleLinkPoint(model, brigade.Side, secureZone, 0.78f, out anchorX, out anchorZ))
            {
                anchorX = secureZone.X;
                anchorZ = secureZone.Z;
            }
            ComputeHeading(centerX, centerZ, secureZone.X, secureZone.Z, out headingX, out headingZ);
            holdWhenSettled = false;
            return;
        }

        // Distribute along player-drawn ControlPoints polyline when present.
        if (front != null && front.ControlPoints != null && front.ControlPoints.Length >= 2)
        {
            int totalOnFront = frontBrigadeTotals.TryGetValue(front.Id, out int t) && t > 0 ? t : 1;
            int myIndex = frontBrigadeCursors.TryGetValue(front.Id, out int c) ? c : 0;
            frontBrigadeCursors[front.Id] = myIndex + 1;

            sliceStart01 = (float)myIndex / totalOnFront;
            sliceEnd01 = (float)(myIndex + 1) / totalOnFront;
            float mid01 = 0.5f * (sliceStart01 + sliceEnd01);
            SamplePolyline(front.ControlPoints, mid01, out anchorX, out anchorZ, out float tanX, out float tanZ);
            headingX = -tanZ;
            headingZ = tanX;
            usePolylineSpread = true;
            holdWhenSettled = brigade.Mission == WarBrigadeMission.Fallback ||
                front.IsFallbackLine ||
                front.Posture != WarPosture.Attack ||
                !front.ExecutePlan;
            return;
        }

        // Distribute along contested front links.
        if (front != null && front.LinkIds.Length > 0)
        {
            int myIndex = frontBrigadeCursors.TryGetValue(front.Id, out int c) ? c : 0;
            frontBrigadeCursors[front.Id] = myIndex + 1;
            int linkId = front.LinkIds[myIndex % front.LinkIds.Length];
            if (model.TryGetLink(linkId, out Link link) &&
                model.TryGetZone(link.ZoneA, out Zone za) &&
                model.TryGetZone(link.ZoneB, out Zone zb))
            {
                float ratio = FrontLineGeometry.ComputeStrengthRatio(za.Strength, zb.Strength);
                float offset = (brigade.Mission == WarBrigadeMission.Fallback || front.Posture == WarPosture.FallBack) ? 0.18f
                    : (front.Posture == WarPosture.Attack && front.ExecutePlan) ? 0.00f
                    : 0.08f;
                float biased = za.Owner == brigade.Side
                    ? Math.Clamp(ratio - offset, 0.06f, 0.94f)
                    : Math.Clamp(ratio + offset, 0.06f, 0.94f);
                (anchorX, anchorZ) = FrontLineGeometry.SampleRoadPath(link.RoadPath, za.X, za.Z, zb.X, zb.Z, biased, out float tx, out float tz);
                float enemyX = za.Owner == brigade.Side ? zb.X : za.X;
                float enemyZ = za.Owner == brigade.Side ? zb.Z : za.Z;
                ComputeHeading(anchorX, anchorZ, enemyX, enemyZ, out headingX, out headingZ);
                if (MathF.Abs(headingX) < 1e-4f && MathF.Abs(headingZ) < 1e-4f) { headingX = tx; headingZ = tz; }
                holdWhenSettled = brigade.Mission == WarBrigadeMission.Fallback ||
                    front.Posture != WarPosture.Attack ||
                    !front.ExecutePlan;
                return;
            }
        }

        if (TryResolveStagingZone(model, brigade, front, centerX, centerZ, out Zone fallbackZone))
        {
            anchorX = fallbackZone.X;
            anchorZ = fallbackZone.Z;
            ComputeHeading(centerX, centerZ, anchorX, anchorZ, out headingX, out headingZ);
            holdWhenSettled = true;
        }
    }

    private static void ComputeUnitSlotPosition(
        Brigade brigade,
        Front front,
        int unitIndex,
        int unitCount,
        bool isSupportTruck,
        float anchorX,
        float anchorZ,
        float headingX,
        float headingZ,
        bool usePolylineSpread,
        bool useRingSpread,
        float ringRadiusM,
        float sliceStart01,
        float sliceEnd01,
        out float slotX,
        out float slotZ)
    {
        float rightX = headingZ;
        float rightZ = -headingX;

        if (usePolylineSpread && front != null && front.ControlPoints != null && front.ControlPoints.Length >= 2)
        {
            float frac = unitCount <= 1
                ? 0.5f * (sliceStart01 + sliceEnd01)
                : Mathf.Lerp(sliceStart01 + 0.05f * (sliceEnd01 - sliceStart01),
                             sliceEnd01 - 0.05f * (sliceEnd01 - sliceStart01),
                             (float)unitIndex / (unitCount - 1));
            SamplePolyline(front.ControlPoints, frac, out slotX, out slotZ, out float tanX, out float tanZ);
            if (isSupportTruck)
            {
                // Tuck logistics/ammo support slightly behind the trench line.
                slotX -= -tanZ * 35f;
                slotZ -= tanX * 35f;
            }
            return;
        }

        if (useRingSpread)
        {
            float angle = (brigade.Id * 0.7f) + (2f * Mathf.PI * unitIndex) / Math.Max(1, unitCount);
            float radius = isSupportTruck ? ringRadiusM * 0.55f : ringRadiusM;
            slotX = anchorX + Mathf.Cos(angle) * radius;
            slotZ = anchorZ + Mathf.Sin(angle) * radius;
            return;
        }

        if (brigade.Mission == WarBrigadeMission.ConvoyEscort)
        {
            // Escort diamond: point/lead, left flank, right flank, rear guard around VIP/convoy.
            int pattern = unitIndex % 4;
            int tier = unitIndex / 4;
            float dist = 42f + tier * 35f;
            float fwdOff = pattern == 0 ? dist : pattern == 3 ? -dist : 0f;
            float sideOff = pattern == 1 ? -dist : pattern == 2 ? dist : 0f;
            slotX = anchorX + headingX * fwdOff + rightX * sideOff;
            slotZ = anchorZ + headingZ * fwdOff + rightZ * sideOff;
            return;
        }

        if (brigade.Mission == WarBrigadeMission.FireSupport)
        {
            if (isSupportTruck)
            {
                // Keep munitions trucks right behind the firing battery center.
                float side = ((unitIndex % 2) == 0 ? -1f : 1f) * 28f;
                slotX = anchorX - headingX * 42f + rightX * side;
                slotZ = anchorZ - headingZ * 42f + rightZ * side;
            }
            else
            {
                float centered = unitIndex - (unitCount - 1) * 0.5f;
                slotX = anchorX + rightX * (centered * FormationSpacingM);
                slotZ = anchorZ + rightZ * (centered * FormationSpacingM);
            }
            return;
        }

        // Standard rotated combat formation (3-wide echelon/line facing heading).
        int col = (unitIndex % 3) - 1;
        int row = unitIndex / 3;
        float lateral = col * FormationSpacingM;
        float depth = -(row * FormationSpacingM) - (isSupportTruck ? 38f : 0f);
        slotX = anchorX + rightX * lateral + headingX * depth;
        slotZ = anchorZ + rightZ * lateral + headingZ * depth;
    }

    private void ResolveFireSupportAnchor(
        WarModel model,
        Brigade brigade,
        Front front,
        Offensive offensive,
        List<GroundVehicle> units,
        float centerX,
        float centerZ,
        out float anchorX,
        out float anchorZ,
        out float headingX,
        out float headingZ)
    {
        float maxWeaponRange = 10000f;
        for (int i = 0; i < units.Count; i++)
        {
            float r = units[i].GetMaxRange();
            if (r > 3000f && r > maxWeaponRange) maxWeaponRange = r;
        }
        float standoffM = Mathf.Clamp(maxWeaponRange * 0.67f, 5500f, 10000f);

        bool hasTarget = false;
        float targetX = centerX;
        float targetZ = centerZ;

        if (offensive != null && offensive.PathZoneIds.Length > 0 &&
            model.TryGetZone(WarGeneralAi.GetCurrentTargetZoneId(model, offensive), out Zone offZone))
        {
            targetX = offZone.X;
            targetZ = offZone.Z;
            hasTarget = true;
        }
        else if (front != null && front.ControlPoints != null && front.ControlPoints.Length >= 2)
        {
            SamplePolyline(front.ControlPoints, 0.5f, out targetX, out targetZ, out _, out _);
            hasTarget = true;
        }
        else if (front != null && front.LinkIds.Length > 0 &&
                 model.TryGetLink(front.LinkIds[0], out Link link) &&
                 model.TryGetZone(link.ZoneA, out Zone za) &&
                 model.TryGetZone(link.ZoneB, out Zone zb))
        {
            Zone enemy = za.Owner == brigade.Side ? zb : za;
            targetX = enemy.X;
            targetZ = enemy.Z;
            hasTarget = true;
        }
        else if (TryFindNearestZone(model, brigade.Side, hostileOnly: true, centerX, centerZ, out Zone hostile))
        {
            targetX = hostile.X;
            targetZ = hostile.Z;
            hasTarget = true;
        }

        float friendlyX = centerX;
        float friendlyZ = centerZ;
        if (TryResolveStagingZone(model, brigade, front, centerX, centerZ, out Zone friendly))
        {
            friendlyX = friendly.X;
            friendlyZ = friendly.Z;
        }

        if (!hasTarget)
        {
            anchorX = friendlyX;
            anchorZ = friendlyZ;
            ComputeHeading(centerX, centerZ, anchorX, anchorZ, out headingX, out headingZ);
            return;
        }

        float backX = friendlyX - targetX;
        float backZ = friendlyZ - targetZ;
        float backLen = Mathf.Sqrt(backX * backX + backZ * backZ);
        if (backLen < 1f)
        {
            backX = centerX - targetX;
            backZ = centerZ - targetZ;
            backLen = Mathf.Sqrt(backX * backX + backZ * backZ);
        }
        if (backLen < 1f) { backX = 0f; backZ = -1f; backLen = 1f; }
        backX /= backLen;
        backZ /= backLen;

        anchorX = targetX + backX * standoffM;
        anchorZ = targetZ + backZ * standoffM;
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        if (level != null && level.roadNetwork != null &&
            level.roadNetwork.TryGetNearestPoint(new GlobalPosition(anchorX, 0f, anchorZ), out GlobalPosition roadPt, out _, out _))
        {
            float rdx = roadPt.x - anchorX;
            float rdz = roadPt.z - anchorZ;
            if (rdx * rdx + rdz * rdz <= 1800f * 1800f)
            {
                anchorX = roadPt.x;
                anchorZ = roadPt.z;
            }
        }
        headingX = -backX;
        headingZ = -backZ;
    }

    private static void ComputePatrolLeg(
        WarModel model,
        Brigade brigade,
        Front front,
        float centerX,
        float centerZ,
        int legIndex,
        out float legX,
        out float legZ)
    {
        if (brigade.TargetLinkId > 0 && model.TryGetLink(brigade.TargetLinkId, out Link link) &&
            model.TryGetZone(link.ZoneA, out Zone za) && model.TryGetZone(link.ZoneB, out Zone zb))
        {
            float frac = legIndex == 0 ? 0.25f : legIndex == 1 ? 0.50f : 0.75f;
            (legX, legZ) = FrontLineGeometry.SampleRoadPath(link.RoadPath, za.X, za.Z, zb.X, zb.Z, frac, out _, out _);
            return;
        }

        if (TryResolveStagingZone(model, brigade, front, centerX, centerZ, out Zone z))
        {
            float radius = Mathf.Clamp(z.RadiusM * 0.55f, 450f, 900f);
            float angle = (legIndex % 3) * (2f * Mathf.PI / 3f) + (brigade.Id * 0.35f);
            legX = z.X + Mathf.Cos(angle) * radius;
            legZ = z.Z + Mathf.Sin(angle) * radius;
            return;
        }

        legX = centerX;
        legZ = centerZ;
    }

    private GlobalPosition ResolveDryDestination(
        GroundVehicle gv,
        float desiredX,
        float desiredZ,
        float fallbackX,
        float fallbackZ,
        ref int raycasts)
    {
        if (TryResolveTerrainCached(desiredX, desiredZ, ref raycasts, BrigadeSyncRaycastCap, out GlobalPosition snapped))
            return snapped;

        if (gv.pathfinder != null)
        {
            GlobalPosition dry = gv.pathfinder.GetDryPosition(
                gv.GlobalPosition(),
                new GlobalPosition(desiredX, 0f, desiredZ));
            if (float.IsFinite(dry.x) && float.IsFinite(dry.z) && dry.y >= Datum.LocalSeaY - 0.5f)
                return dry;
        }

        if ((MathF.Abs(fallbackX - desiredX) > 1f || MathF.Abs(fallbackZ - desiredZ) > 1f) &&
            TryResolveTerrainCached(fallbackX, fallbackZ, ref raycasts, BrigadeSyncRaycastCap, out GlobalPosition fbSnapped))
            return fbSnapped;

        GlobalPosition cur = gv.GlobalPosition();
        return new GlobalPosition(desiredX, Mathf.Max(cur.y, Datum.LocalSeaY), desiredZ);
    }

    private bool DispatchVehicleOrder(
        GroundVehicle gv,
        int instId,
        GlobalPosition destPos,
        float distSq,
        bool holdWhenSettled,
        float settleRadiusM,
        float now,
        bool unstowOnHold)
    {
        if (!dispatchByUnit.TryGetValue(instId, out VehicleDispatchState state))
        {
            state = dispatchPool.Count > 0 ? dispatchPool.Pop() : new VehicleDispatchState();
            state.Reset();
            dispatchByUnit[instId] = state;
        }

        // Game 0.35: a hold the player orders from the map wins over the regiment's moves until the player lifts it.
        if (gv.GetHoldOrderedByPlayer())
        {
            state.PendingVehicle = null;
            state.Holding = true;
            return true;
        }

        if (holdWhenSettled && distSq <= settleRadiusM * settleRadiusM)
        {
            state.PendingVehicle = null;
            bool newlyHolding = !state.Holding;
            if (!gv.GetHoldPosition())
                gv.SetHoldPosition(true);
            if (newlyHolding && unstowOnHold)
                gv.StowTurrets(false);
            state.Holding = true;
            return true;
        }

        bool wasHolding = state.Holding || gv.GetHoldPosition();
        if (gv.GetHoldPosition())
        {
            gv.SetHoldPosition(false);
            gv.resetStationary = true;
        }
        state.Holding = false;

        float shiftX = destPos.x - state.LastIssuedX;
        float shiftZ = destPos.z - state.LastIssuedZ;
        bool movedSignificantly = !state.HasIssued ||
            (shiftX * shiftX + shiftZ * shiftZ) > DirectShiftThresholdM * DirectShiftThresholdM;
        bool dueForRefresh = (now - state.LastIssuedAt) >= DirectReissueIntervalS && distSq > 40f * 40f;

        if (wasHolding || movedSignificantly || dueForRefresh)
        {
            state.PendingVehicle = gv;
            state.PendingDestination = destPos;
            state.CommandTime = gv.UnitCommand.GetCommandCached().time;
            routes.Schedule(instId);
        }
        else state.PendingVehicle = null;

        return false;
    }

    private void ProcessRoutes()
    {
        long start = Stopwatch.GetTimestamp();
        int issued = 0;
        while (routes.TryTake(issued, Stopwatch.GetTimestamp() - start, out int id))
        {
            if (!dispatchByUnit.TryGetValue(id, out VehicleDispatchState state)) continue;
            GroundVehicle gv = state.PendingVehicle;
            state.PendingVehicle = null;
            if (gv == null || !gv.IsServer || gv.disabled || gv.UnitCommand == null ||
                state.Holding || gv.GetHoldPosition() || gv.IsSlung()) continue;
            // A player can supersede an AI request while it waits for the next frame.
            UnitCommand.Command command = gv.UnitCommand.GetCommandCached();
            if (command.FromPlayer && (gv.commandedDestination || command.time != state.CommandTime)) continue;

            GlobalPosition destination = state.PendingDestination;
            issued++;
            try
            {
                gv.UnitCommand.SetDestination(destination, playerCommand: false);
                gv.resetStationary = true;
                state.LastIssuedX = destination.x;
                state.LastIssuedZ = destination.z;
                state.LastIssuedAt = Time.timeSinceLevelLoad;
                state.HasIssued = true;
                RoutesIssued++;
            }
            catch (Exception ex) { ModLog.WarnOnce("WarRegimentSteerer.ProcessRoutes", ex); }
        }
        if (issued > MaxRoutesPerFrameObserved) MaxRoutesPerFrameObserved = issued;
    }

    private static float ComputeBrigadeCombatWeight(WarModel model, Brigade brigade, Front front)
    {
        float atk = model.EvaluateStat(WarEffectTargetKind.Side, brigade.Side, "attack_power", 1f, out _);
        float def = model.EvaluateStat(WarEffectTargetKind.Side, brigade.Side, "defense", 1f, out _);
        if (front != null)
        {
            atk *= model.EvaluateStat(WarEffectTargetKind.Front, front.Id, "attack_power", 1f, out _);
            def *= model.EvaluateStat(WarEffectTargetKind.Front, front.Id, "defense", 1f, out _);
        }
        if (brigade.TargetZoneId > 0)
            def *= model.EvaluateStat(WarEffectTargetKind.Zone, brigade.TargetZoneId, "defense", 1f, out _);

        float weight;
        if (brigade.Stance == WarBrigadeStance.Aggressive ||
            (front != null && front.Posture == WarPosture.Attack && front.ExecutePlan))
            weight = atk;
        else if (brigade.Mission == WarBrigadeMission.Garrison ||
                 brigade.Mission == WarBrigadeMission.Fallback ||
                 brigade.Stance == WarBrigadeStance.Defensive)
            weight = def;
        else
            weight = 0.5f * (atk + def);

        return float.IsFinite(weight) ? Mathf.Clamp(weight, 0.70f, 1.45f) : 1.0f;
    }

    private RearmVehicleAI GetCachedRearmAi(int instId, GroundVehicle gv)
    {
        if (rearmAiCache.TryGetValue(instId, out RearmVehicleAI cached))
            return cached;
        if (rearmAiCache.Count >= MaxTrackedUnits * 2) rearmAiCache.Clear();
        RearmVehicleAI found = gv.GetComponentInChildren<RearmVehicleAI>(true);
        rearmAiCache[instId] = found;
        return found;
    }

    private static void NeutralizeRearmAiHijack(RearmVehicleAI rearmAi)
    {
        if (rearmAi == null) return;
        if (rearmAi.rearmer != null)
            rearmAi.rearmer.AvailableForMission = false;
        // Setting ReloadingFromRearmer cleanly exits LeaveDepot/Wait/DrivingRearmMission/DrivingToRestock loops
        // without removing the passive Rearmer component, so brigade ammo trucks stay with their brigade.
        if (rearmAi.currentState != RearmVehicleAI.AIState.ReloadingFromRearmer)
        {
            rearmAi.UnitToRearm = null;
            rearmAi.currentState = RearmVehicleAI.AIState.ReloadingFromRearmer;
        }
    }

    private BrigadeRuntimeState GetOrCreateBrigadeState(int brigadeId)
    {
        if (!brigadeStates.TryGetValue(brigadeId, out BrigadeRuntimeState state))
        {
            state = new BrigadeRuntimeState();
            brigadeStates[brigadeId] = state;
        }
        return state;
    }

    private void PruneStaleRuntimeEntries()
    {
        pruneIds.Clear();
        foreach (int id in dispatchByUnit.Keys)
            if (!seenDispatchUnits.Contains(id)) pruneIds.Add(id);
        for (int i = 0; i < pruneIds.Count; i++)
        {
            int id = pruneIds[i];
            if (dispatchByUnit.TryGetValue(id, out VehicleDispatchState removed))
            {
                dispatchByUnit.Remove(id);
                removed.Reset();
                if (dispatchPool.Count < 256) dispatchPool.Push(removed);
            }
            rearmAiCache.Remove(id);
        }

        pruneIds.Clear();
        foreach (int bId in brigadeStates.Keys)
            if (!seenBrigadeIds.Contains(bId)) pruneIds.Add(bId);
        for (int i = 0; i < pruneIds.Count; i++)
            brigadeStates.Remove(pruneIds[i]);

        pruneIds.Clear();
        foreach (KeyValuePair<int, SlotState> kvp in slots)
            if (!seenIds.Contains(kvp.Key) || kvp.Value.Vehicle == null || kvp.Value.Vehicle.disabled)
                pruneIds.Add(kvp.Key);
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
        pruneIds.Clear();
    }

    private static bool TryResolveStagingZone(
        WarModel model,
        Brigade brigade,
        Front front,
        float nearX,
        float nearZ,
        out Zone zone)
    {
        if (brigade.TargetZoneId > 0 && model.TryGetZone(brigade.TargetZoneId, out zone) && zone.Owner == brigade.Side)
            return true;
        if (front != null && front.HqZoneId > 0 && model.TryGetZone(front.HqZoneId, out zone) && zone.Owner == brigade.Side)
            return true;
        return TryFindNearestZone(model, brigade.Side, hostileOnly: false, nearX, nearZ, out zone);
    }

    private static bool TryFindNearestZone(
        WarModel model,
        byte side,
        bool hostileOnly,
        float nearX,
        float nearZ,
        out Zone best)
    {
        best = null;
        float bestSq = float.MaxValue;
        IReadOnlyList<Zone> zones = model.Zones;
        for (int i = 0; i < zones.Count; i++)
        {
            Zone z = zones[i];
            if (hostileOnly)
            {
                if (z.Owner == 0 || z.Owner == side) continue;
            }
            else if (z.Owner != side)
            {
                continue;
            }

            float dx = z.X - nearX;
            float dz = z.Z - nearZ;
            float sq = dx * dx + dz * dz;
            if (sq < bestSq)
            {
                bestSq = sq;
                best = z;
            }
        }
        return best != null;
    }

    private static void SamplePolyline(
        WarPoint[] points,
        float t01,
        out float px,
        out float pz,
        out float tanX,
        out float tanZ)
    {
        int n = points.Length;
        t01 = Mathf.Clamp01(t01);
        float total = 0f;
        for (int i = 1; i < n; i++)
        {
            float dx = points[i].X - points[i - 1].X;
            float dz = points[i].Z - points[i - 1].Z;
            total += Mathf.Sqrt(dx * dx + dz * dz);
        }

        if (total < 1e-3f)
        {
            px = points[0].X;
            pz = points[0].Z;
            tanX = 1f;
            tanZ = 0f;
            return;
        }

        float target = t01 * total;
        float acc = 0f;
        for (int i = 1; i < n; i++)
        {
            float dx = points[i].X - points[i - 1].X;
            float dz = points[i].Z - points[i - 1].Z;
            float seg = Mathf.Sqrt(dx * dx + dz * dz);
            if (acc + seg >= target || i == n - 1)
            {
                float localT = seg > 1e-3f ? Mathf.Clamp01((target - acc) / seg) : 0f;
                px = points[i - 1].X + dx * localT;
                pz = points[i - 1].Z + dz * localT;
                tanX = seg > 1e-3f ? dx / seg : 1f;
                tanZ = seg > 1e-3f ? dz / seg : 0f;
                return;
            }
            acc += seg;
        }

        px = points[n - 1].X;
        pz = points[n - 1].Z;
        tanX = 1f;
        tanZ = 0f;
    }

    private static void ComputeHeading(float fromX, float fromZ, float toX, float toZ, out float hx, out float hz)
    {
        float dx = toX - fromX;
        float dz = toZ - fromZ;
        float len = Mathf.Sqrt(dx * dx + dz * dz);
        if (len > 1f)
        {
            hx = dx / len;
            hz = dz / len;
        }
        else
        {
            hx = 0f;
            hz = 1f;
        }
    }

    private bool TryResolveTerrainCached(float x, float z, ref int raycasts, int cap, out GlobalPosition ground)
    {
        ground = default;
        if (!float.IsFinite(x) || !float.IsFinite(z)) return false;

        long key = SnapCacheKey(x, z);
        if (terrainSnapCache.TryGetValue(key, out ground))
            return true;

        if (raycasts >= cap) return false;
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

        if (frontLookup.TryGetValue(r.FrontId, out Front front) && front.Side != r.Side) front = null;
        if (front != null && front.Directive.AllowsOffensive &&
            offensiveByFront.TryGetValue(OffensiveKey(r.Side, r.FrontId), out Offensive off) &&
            off.PathZoneIds.Length > 0 && WarGeneralAi.CommittedToOperation(model, front, r) &&
            !WarTheaterRules.IsFrontPlanFrozen(model, front.Id) &&
            WarSupplyLogic.GetOffensiveSupplyFactor(model, off, front) >= WarSupplyLogic.StallSupplyThreshold)
        {
            int targetId = WarGeneralAi.GetCurrentTargetZoneId(model, off);
            if (model.TryGetZone(targetId, out Zone targetZone) && targetZone.Owner != r.Side)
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

        if (front != null && front.LinkIds.Length > 0)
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
