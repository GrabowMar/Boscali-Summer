using System;
using System.Collections.Generic;
using System.Diagnostics;
using BepInEx.Bootstrap;
using NuclearOption.Jobs;
using RoadPathfinding;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Theater.Domain;

namespace BoscaliSummer.Features.Theater.Runtime;

/// <summary>
/// The part of battle group steering that counts vehicles for the war on the host, checks whether ground can be driven on,
/// and issues road routes; an RTS commander mod stops the steering only.
/// </summary>
[DefaultExecutionOrder(61)]
internal sealed partial class WarRegimentSteerer : MonoBehaviour, ISceneService
{
    internal static WarRegimentSteerer Active { get; private set; }

    private const int RaycastsPerFrameCap = 32;
    private const int MaxTrackedUnits = 2048;
    private const int MaxGroundCacheEntries = 4096;
    private const float GroundCacheCellM = 40f;
    private const float TargetShiftThresholdM = 120f;
    private const float StationarySpeedThresholdMps = 0.40f;
    private const float StallProgressMinMoveM = 8f;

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

    private sealed class VehicleDispatchState
    {
        public float LastIssuedX;
        public float LastIssuedZ;
        public float LastIssuedAt;
        public float LastProgressX;
        public float LastProgressZ;
        public float LastProgressAt;
        public bool HasIssued;
        public bool IsExternalRoute;
        public GroundVehicle PendingVehicle;
        public GlobalPosition PendingDestination;
        public float CommandTime;

        public void Reset()
        {
            LastIssuedX = 0f;
            LastIssuedZ = 0f;
            LastIssuedAt = 0f;
            LastProgressX = 0f;
            LastProgressZ = 0f;
            LastProgressAt = 0f;
            HasIssued = false;
            IsExternalRoute = false;
            PendingVehicle = null;
            PendingDestination = default;
            CommandTime = 0f;
        }
    }

    private readonly Dictionary<int, SlotState> slots = new Dictionary<int, SlotState>(256);
    private readonly Stack<SlotState> slotPool = new Stack<SlotState>(128);
    private readonly Dictionary<int, VehicleMeta> metaCache = new Dictionary<int, VehicleMeta>(256);
    /// <summary>Ground height per cell; NaN where no vehicle can stand.</summary>
    private readonly Dictionary<long, float> groundCache = new Dictionary<long, float>(1024);
    private readonly List<List<(float X, float Z)>> bridges = new List<List<(float X, float Z)>>(16);
    private RoadNetwork bridgesOf;
    private readonly Dictionary<int, Front> frontLookup = new Dictionary<int, Front>(16);
    private readonly Dictionary<long, Offensive> offensiveByFront = new Dictionary<long, Offensive>(8);
    private readonly Queue<int> dirtyQueue = new Queue<int>(256);
    private readonly HashSet<int> dirtyQueued = new HashSet<int>(256);
    private readonly List<int> pruneIds = new List<int>(64);
    private readonly HashSet<int> seenIds = new HashSet<int>(256);

    private readonly Dictionary<int, VehicleDispatchState> dispatchByUnit = new Dictionary<int, VehicleDispatchState>(256);
    private readonly Stack<VehicleDispatchState> dispatchPool = new Stack<VehicleDispatchState>(128);
    private readonly WarRouteQueue routes = new WarRouteQueue();
    private readonly Dictionary<int, int> frontMaxSlot = new Dictionary<int, int>(16);
    private readonly HashSet<PersistentID> activeBridgeIds = new HashSet<PersistentID>(512);
    private readonly List<int> clusteredUnitIdsScratch = new List<int>(512);
    private readonly HashSet<int> seenGroupIds = new HashSet<int>(64);
    private readonly HashSet<int> seenDispatchUnits = new HashSet<int>(256);

    private static int rtsInstalled = -1;
    private Func<bool> tacticsEnabled;
    private WarSpineService spine;
    private int lastFrameRaycasts;

    internal int PendingRoutes => routes.Count;
    internal int MaxRoutesPerFrameObserved { get; private set; }
    internal int RoutesIssued { get; private set; }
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
        groundCache.Clear();
        frontLookup.Clear();
        offensiveByFront.Clear();
        dirtyQueue.Clear();
        dirtyQueued.Clear();
        pruneIds.Clear();
        seenIds.Clear();

        passModel = null;
        passGroups.Clear();
        classByKey.Clear();
        foreach (VehicleDispatchState d in dispatchByUnit.Values)
        {
            d.Reset();
            if (dispatchPool.Count < 256) dispatchPool.Push(d);
        }
        dispatchByUnit.Clear();
        routes.Clear();
        MaxRoutesPerFrameObserved = RoutesIssued = 0;
        groupStates.Clear();
        frontMaxSlot.Clear();
        activeBridgeIds.Clear();
        clusteredUnitIdsScratch.Clear();
        seenGroupIds.Clear();
        seenDispatchUnits.Clear();
        GroundControlBridge.PruneMissing(null);
        GroundControlBridge.SetClusteredGroundUnitIds(null);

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
    /// Routes a single supply-convoy or general-transit ground vehicle through the frame-budgeted
    /// WarRouteQueue instead of issuing synchronous RoadPathfinder calls inside service ticks.
    /// </summary>
    internal void ScheduleRoadRoute(GroundVehicle gv, GlobalPosition destination)
    {
        if (!GameAccess.IsServer() || gv == null || !gv.IsServer || gv.disabled || gv.UnitCommand == null ||
            gv.IsSlung() || UnitControlState.IsUnitPossessed(gv.persistentID))
            return;
        if (!float.IsFinite(destination.x) || !float.IsFinite(destination.z))
            return;

        int instId = gv.GetInstanceID();
        VehicleDispatchState state = DispatchStateOf(instId);
        state.IsExternalRoute = true;
        ScheduleRoute(state, instId, gv, destination);
    }

    internal bool TryGetDestination(GroundVehicle vehicle, out GlobalPosition destination)
    {
        destination = default;
        if (!SteeringEnabled || vehicle == null || UnitControlState.IsUnitPossessed(vehicle.persistentID)) return false;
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
        if (passModel != null)
            SteerGroups(Mathf.CeilToInt(passGroups.Count * Mathf.Min(1f, Time.deltaTime / PassSeconds)));

        while (lastFrameRaycasts < RaycastsPerFrameCap && dirtyQueue.Count > 0)
        {
            int unitId = dirtyQueue.Dequeue();
            dirtyQueued.Remove(unitId);

            if (!slots.TryGetValue(unitId, out SlotState slot) || !slot.NeedsRaycast) continue;
            if (slot.Vehicle == null || slot.Vehicle.disabled) continue;

            float x = slot.DesiredX, z = slot.DesiredZ;
            if (CheckGround(x, z, out float y) == Footing.Bad &&
                CheckGround(slot.FallbackX, slot.FallbackZ, out float fallbackY) == Footing.Firm)
                (x, y, z) = (slot.FallbackX, fallbackY, slot.FallbackZ);
            slot.Destination = new GlobalPosition(x, y, z);
            slot.HasDestination = true;
            slot.NeedsRaycast = false;
        }

        if (lastFrameRaycasts > MaxRaycastsPerFrameObserved)
            MaxRaycastsPerFrameObserved = lastFrameRaycasts;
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

    private static bool TryFindNearestFallbackFront(WarModel model, byte side, float nearX, float nearZ, out Front best)
    {
        best = null;
        float bestD2 = float.MaxValue;
        IReadOnlyList<Front> fronts = model.Fronts;
        for (int i = 0; i < fronts.Count; i++)
        {
            Front f = fronts[i];
            if (f.Side != side || !f.IsFallbackLine || f.ControlPoints == null || f.ControlPoints.Length < 2)
                continue;
            SamplePolyline(f.ControlPoints, 0.5f, out float mx, out float mz, out _, out _);
            float dx = mx - nearX;
            float dz = mz - nearZ;
            float d2 = dx * dx + dz * dz;
            if (d2 < bestD2)
            {
                bestD2 = d2;
                best = f;
            }
        }
        return best != null;
    }

    private void ResolveFireSupportAnchor(
        WarModel model,
        BattleGroup group,
        Front front,
        Offensive offensive,
        GroupState st,
        float centerX,
        float centerZ,
        out float anchorX,
        out float anchorZ,
        out float headingX,
        out float headingZ)
    {
        float maxWeaponRange = 10000f;
        for (int i = 0; i < st.Members.Count; i++)
        {
            float r = st.Members[i].Vehicle.GetMaxRange();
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
            Zone enemy = za.Owner == group.Side ? zb : za;
            targetX = enemy.X;
            targetZ = enemy.Z;
            hasTarget = true;
        }
        else if (TryFindNearestZone(model, group.Side, hostileOnly: true, centerX, centerZ, out Zone hostile))
        {
            targetX = hostile.X;
            targetZ = hostile.Z;
            hasTarget = true;
        }

        float friendlyX = centerX;
        float friendlyZ = centerZ;
        if (TryResolveStagingZone(model, group, front, centerX, centerZ, out Zone friendly))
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
        int cellX = (int)MathF.Round(anchorX / 200f);
        int cellZ = (int)MathF.Round(anchorZ / 200f);
        long fireKey = ((long)(front != null ? front.Id : 0) << 40) ^ ((long)(cellX & 0xFFFFF) << 20) ^ (uint)(cellZ & 0xFFFFF);
        if (fireKey == 0) fireKey = 1;
        if (st.FireKey == fireKey)
        {
            anchorX = st.FireX;
            anchorZ = st.FireZ;
        }
        else
        {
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
            st.FireKey = fireKey;
            st.FireX = anchorX;
            st.FireZ = anchorZ;
        }
        headingX = -backX;
        headingZ = -backZ;
    }

    private void ProcessRoutes()
    {
        long start = Stopwatch.GetTimestamp();
        int issued = 0;
        while (routes.TryTake(issued, Stopwatch.GetTimestamp() - start, out int id))
        {
            if (!dispatchByUnit.TryGetValue(id, out VehicleDispatchState state)) continue;
            GroundVehicle gv = state.PendingVehicle;
            bool isExternal = state.IsExternalRoute;
            state.PendingVehicle = null;
            if (isExternal) state.IsExternalRoute = false;

            if (gv == null || !gv.IsServer || gv.disabled || gv.UnitCommand == null ||
                (!isExternal && gv.GetHoldPosition()) ||
                gv.IsSlung() || UnitControlState.IsUnitPossessed(gv.persistentID))
                continue;

            UnitCommand.Command command = gv.UnitCommand.GetCommandCached();
            if (command.FromPlayer && (gv.commandedDestination || command.time != state.CommandTime))
                continue;

            GlobalPosition destination = state.PendingDestination;
            issued++;
            // The game ignores a destination given on a bridge: wait until it is over. Without a route it never gets off.
            if (gv.pathfinder != null && gv.pathfinder.IsOnBridge())
            {
                if (HasRoute(gv))
                {
                    state.PendingVehicle = gv;
                    state.IsExternalRoute = isExternal;
                    routes.Schedule(id);
                    continue;
                }
                gv.pathfinder.currentRoad = null;
            }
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

    private static float ComputeGroupCombatWeight(WarModel model, BattleGroup group, Front front)
    {
        float atk = model.EvaluateStat(WarEffectTargetKind.Side, group.Side, "attack_power", 1f, out _);
        float def = model.EvaluateStat(WarEffectTargetKind.Side, group.Side, "defense", 1f, out _);
        if (front != null)
        {
            atk *= model.EvaluateStat(WarEffectTargetKind.Front, front.Id, "attack_power", 1f, out _);
            def *= model.EvaluateStat(WarEffectTargetKind.Front, front.Id, "defense", 1f, out _);
        }
        if (group.TargetZoneId > 0)
            def *= model.EvaluateStat(WarEffectTargetKind.Zone, group.TargetZoneId, "defense", 1f, out _);

        bool attacking = group.Stance == WarGroupStance.Aggressive ||
            (front != null && front.ExecutePlan &&
             (front.Posture == WarPosture.Advance || front.Posture == WarPosture.Breakthrough));
        float weight;
        if (attacking)
            weight = atk;
        else if (group.Mission == WarGroupMission.Garrison ||
                 group.Mission == WarGroupMission.Fallback ||
                 group.Stance == WarGroupStance.Defensive)
            weight = def;
        else
            weight = 0.5f * (atk + def);

        return float.IsFinite(weight) ? Mathf.Clamp(weight, 0.70f, 1.45f) : 1.0f;
    }

    private static void NeutralizeRearmAiHijack(RearmVehicleAI rearmAi)
    {
        if (rearmAi == null) return;
        if (rearmAi.rearmer != null)
            rearmAi.rearmer.AvailableForMission = false;
        if (rearmAi.currentState != RearmVehicleAI.AIState.ReloadingFromRearmer)
        {
            rearmAi.UnitToRearm = null;
            rearmAi.currentState = RearmVehicleAI.AIState.ReloadingFromRearmer;
        }
    }

    private static bool IsVehicleSleeping(GroundVehicle gv) =>
        gv != null && gv.JobFields.IsCreated && !gv.JobFields.Ref().monoBehaviourEnabled && !GroundGlide.IsGliding(gv);

    private void PruneStaleRuntimeEntries()
    {
        pruneIds.Clear();
        foreach (KeyValuePair<int, VehicleDispatchState> kv in dispatchByUnit)
        {
            if (seenDispatchUnits.Contains(kv.Key)) continue;
            if (kv.Value.IsExternalRoute && kv.Value.PendingVehicle != null) continue;
            pruneIds.Add(kv.Key);
        }
        for (int i = 0; i < pruneIds.Count; i++)
        {
            int id = pruneIds[i];
            if (dispatchByUnit.TryGetValue(id, out VehicleDispatchState removed))
            {
                dispatchByUnit.Remove(id);
                removed.Reset();
                if (dispatchPool.Count < 256) dispatchPool.Push(removed);
            }
        }

        pruneIds.Clear();
        foreach (int gId in groupStates.Keys)
            if (!seenGroupIds.Contains(gId)) pruneIds.Add(gId);
        for (int i = 0; i < pruneIds.Count; i++)
            groupStates.Remove(pruneIds[i]);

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
        BattleGroup group,
        Front front,
        float nearX,
        float nearZ,
        out Zone zone)
    {
        if (group.TargetZoneId > 0 && model.TryGetZone(group.TargetZoneId, out zone) && zone.Owner == group.Side)
            return true;
        if (front != null && front.HqZoneId > 0 && model.TryGetZone(front.HqZoneId, out zone) && zone.Owner == group.Side)
            return true;
        return TryFindNearestZone(model, group.Side, hostileOnly: false, nearX, nearZ, out zone);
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

    private static float PolylineLength(WarPoint[] points)
    {
        float total = 0f;
        for (int i = 1; i < points.Length; i++)
            total += Distance(points[i - 1].X, points[i - 1].Z, points[i].X, points[i].Z);
        return total;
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
        float total = PolylineLength(points);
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

    /// <summary>Can a vehicle stand here? Unknown when this frame has no rays left; ask again next time.</summary>
    private Footing CheckGround(float x, float z, out float y)
    {
        y = 0f;
        if (!float.IsFinite(x) || !float.IsFinite(z) || MetresToBridge(x, z) < OnBridgeM) return Footing.Bad;
        long key = ((long)(int)MathF.Round(x / GroundCacheCellM) << 32) | (uint)(int)MathF.Round(z / GroundCacheCellM);
        if (!groundCache.TryGetValue(key, out y))
        {
            if (lastFrameRaycasts >= RaycastsPerFrameCap) return Footing.Unknown;
            lastFrameRaycasts++;
            y = TryRaycastTerrain(x, z, out GlobalPosition ground) ? ground.y : float.NaN;
            if (groundCache.Count >= MaxGroundCacheEntries) groundCache.Clear();
            groundCache[key] = y;
        }
        if (!float.IsNaN(y)) return Footing.Firm;
        y = 0f;
        return Footing.Bad;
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

    /// <summary>Metres to the nearest bridge. The game's own IsOnBridge misses those on the last roads of a route.</summary>
    private float MetresToBridge(float x, float z)
    {
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        RoadNetwork network = level != null ? level.roadNetwork : null;
        if (!ReferenceEquals(network, bridgesOf))
        {
            bridgesOf = network;
            bridges.Clear();
            for (int i = 0; network?.roads != null && i < network.roads.Count; i++)
                if (network.roads[i].IsBridge() && network.roads[i].points.Count > 1)
                    bridges.Add(network.roads[i].points.ConvertAll(p => (p.x, p.z)));
        }
        float nearest = float.PositiveInfinity;
        for (int i = 0; i < bridges.Count; i++)
        {
            FrontLineGeometry.ProjectOnRoad(bridges[i], 0f, 0f, 0f, 0f, x, z, out float off);
            nearest = MathF.Min(nearest, off);
        }
        return nearest;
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
        !vehicle.IsSlung() &&
        !UnitControlState.IsUnitPossessed(vehicle.persistentID);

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
