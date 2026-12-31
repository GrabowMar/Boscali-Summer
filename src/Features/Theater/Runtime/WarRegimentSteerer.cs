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
    private readonly Dictionary<string, bool> supportCache = new Dictionary<string, bool>(64, StringComparer.Ordinal);
    /// <summary>Ground height per cell; NaN where no vehicle can stand.</summary>
    private readonly Dictionary<long, float> groundCache = new Dictionary<long, float>(1024);
    private readonly List<List<(float X, float Z)>> bridges = new List<List<(float X, float Z)>>(16);
    private RoadNetwork bridgesOf;
    private readonly Queue<int> dirtyQueue = new Queue<int>(256);
    private readonly HashSet<int> dirtyQueued = new HashSet<int>(256);
    private readonly List<int> pruneIds = new List<int>(64);
    private readonly HashSet<int> seenIds = new HashSet<int>(256);

    private readonly Dictionary<int, VehicleDispatchState> dispatchByUnit = new Dictionary<int, VehicleDispatchState>(256);
    private readonly Stack<VehicleDispatchState> dispatchPool = new Stack<VehicleDispatchState>(128);
    private readonly WarRouteQueue routes = new WarRouteQueue();
    private readonly HashSet<PersistentID> activeBridgeIds = new HashSet<PersistentID>(512);
    private readonly List<int> clusteredUnitIdsScratch = new List<int>(512);
    private readonly HashSet<int> seenGroupIds = new HashSet<int>(64);
    private readonly HashSet<int> seenDispatchUnits = new HashSet<int>(256);
    private readonly SlotState[] batchSlots = new SlotState[RaycastsPerFrameCap];
    private readonly Footing[] batchDesiredFooting = new Footing[RaycastsPerFrameCap];
    private readonly float[] batchDesiredY = new float[RaycastsPerFrameCap];
    private readonly RaycastRequest[] groundRequests = new RaycastRequest[RaycastsPerFrameCap];
    private readonly RaycastHit[] groundHits = new RaycastHit[RaycastsPerFrameCap];
    private readonly long[] groundReqKeys = new long[RaycastsPerFrameCap];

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

    private bool cachedTacticsEnabled = true;
    private float nextTacticsRefreshAt;

    internal bool SteeringEnabled
    {
        get
        {
            if (!GameAccess.IsServer() || HasRtsCommander()) return false;
            if (tacticsEnabled == null) return true;
            float now = Time.unscaledTime;
            if (now >= nextTacticsRefreshAt)
            {
                nextTacticsRefreshAt = now + 0.5f;
                cachedTacticsEnabled = tacticsEnabled();
            }
            return cachedTacticsEnabled;
        }
    }

    private void Awake() => Active = this;

    internal void Configure(WarSpineService owner, Func<bool> allowTactics)
    {
        spine = owner;
        tacticsEnabled = allowTactics;
        cachedTacticsEnabled = true;
        nextTacticsRefreshAt = 0f;
    }

    public void ResetForScene()
    {
        foreach (SlotState s in slots.Values)
        {
            s.Reset();
            if (slotPool.Count < 256) slotPool.Push(s);
        }
        slots.Clear();
        supportCache.Clear();
        groundCache.Clear();
        dirtyQueue.Clear();
        dirtyQueued.Clear();
        Array.Clear(batchSlots, 0, batchSlots.Length);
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
        activeBridgeIds.Clear();
        clusteredUnitIdsScratch.Clear();
        seenGroupIds.Clear();
        seenDispatchUnits.Clear();
        GroundControlBridge.PruneMissing(null);
        GroundControlBridge.SetClusteredGroundUnitIds(null);

        lastFrameRaycasts = 0;
        MaxRaycastsPerFrameObserved = 0;
        MaxSteerTickMs = 0f;
        bridges.Clear();
        bridgesOf = null;
        cachedTacticsEnabled = true;
        nextTacticsRefreshAt = 0f;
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

        if (dirtyQueue.Count > 0) ResolveDirtyQueueGroundBatch();

        if (lastFrameRaycasts > MaxRaycastsPerFrameObserved)
            MaxRaycastsPerFrameObserved = lastFrameRaycasts;
    }

    private void ResolveDirtyQueueGroundBatch()
    {
        int pendingCount = 0;
        int reqCount = 0;
        while (pendingCount < RaycastsPerFrameCap && reqCount < RaycastsPerFrameCap && dirtyQueue.Count > 0)
        {
            int unitId = dirtyQueue.Dequeue();
            dirtyQueued.Remove(unitId);

            if (!slots.TryGetValue(unitId, out SlotState slot) || !slot.NeedsRaycast) continue;
            if (slot.Vehicle == null || slot.Vehicle.disabled) continue;

            batchSlots[pendingCount++] = slot;
            QueueUncachedGroundProbe(slot.DesiredX, slot.DesiredZ, ref reqCount);
        }

        if (pendingCount == 0) return;
        ExecuteGroundProbes(reqCount);

        int fbReqCount = 0;
        for (int i = 0; i < pendingCount; i++)
        {
            SlotState slot = batchSlots[i];
            Footing desired = ResolveGroundNoRay(slot.DesiredX, slot.DesiredZ, out float dy);
            batchDesiredFooting[i] = desired;
            batchDesiredY[i] = dy;
            if (desired == Footing.Bad && lastFrameRaycasts + fbReqCount < RaycastsPerFrameCap)
                QueueUncachedGroundProbe(slot.FallbackX, slot.FallbackZ, ref fbReqCount);
        }
        ExecuteGroundProbes(fbReqCount);

        for (int i = 0; i < pendingCount; i++)
        {
            SlotState slot = batchSlots[i];
            batchSlots[i] = null;
            float x = slot.DesiredX, z = slot.DesiredZ, y = batchDesiredY[i];
            if (batchDesiredFooting[i] == Footing.Bad &&
                ResolveGroundNoRay(slot.FallbackX, slot.FallbackZ, out float fallbackY) == Footing.Firm)
                (x, y, z) = (slot.FallbackX, fallbackY, slot.FallbackZ);
            slot.Destination = new GlobalPosition(x, y, z);
            slot.HasDestination = true;
            slot.NeedsRaycast = false;
        }
    }

    private static long GroundCacheKey(float x, float z) =>
        ((long)(int)MathF.Round(x / GroundCacheCellM) << 32) | (uint)(int)MathF.Round(z / GroundCacheCellM);

    private void QueueUncachedGroundProbe(float x, float z, ref int reqCount)
    {
        if (reqCount >= RaycastsPerFrameCap || Datum.origin == null || !float.IsFinite(x) || !float.IsFinite(z) || MetresToBridge(x, z) < OnBridgeM)
            return;
        long key = GroundCacheKey(x, z);
        if (groundCache.ContainsKey(key)) return;
        for (int i = 0; i < reqCount; i++)
            if (groundReqKeys[i] == key) return;

        // Matches PathfindingAgent.RaycastTerrain(GlobalPosition, out RaycastHit) verbatim.
        Vector3 origin = new GlobalPosition(x, 0f, z).ToLocalPosition() + Vector3.up * 10000f;
        groundReqKeys[reqCount] = key;
        groundRequests[reqCount] = new RaycastRequest(
            origin, Vector3.down, 20000f, (int)PhysicsLayers.StaticsMask, QueryTriggerInteraction.UseGlobal);
        reqCount++;
    }

    private void ExecuteGroundProbes(int reqCount)
    {
        if (reqCount <= 0) return;
        int hitCount = BatchRaycastService.ExecuteBatch(groundRequests.AsSpan(0, reqCount), groundHits.AsSpan(0, reqCount));
        lastFrameRaycasts += reqCount;
        if (groundCache.Count + reqCount > MaxGroundCacheEntries) groundCache.Clear();
        for (int i = 0; i < reqCount; i++)
        {
            float y = float.NaN;
            if (i < hitCount)
            {
                RaycastHit hit = groundHits[i];
                if (hit.collider != null && hit.point.y >= Datum.LocalSeaY && hit.normal.y >= 0.55f)
                    y = hit.point.ToGlobalPosition().y;
            }
            groundCache[groundReqKeys[i]] = y;
        }
    }

    private Footing ResolveGroundNoRay(float x, float z, out float y)
    {
        y = 0f;
        if (!float.IsFinite(x) || !float.IsFinite(z) || MetresToBridge(x, z) < OnBridgeM) return Footing.Bad;
        if (!groundCache.TryGetValue(GroundCacheKey(x, z), out y))
        {
            y = 0f;
            return Footing.Unknown;
        }
        if (!float.IsNaN(y)) return Footing.Firm;
        y = 0f;
        return Footing.Bad;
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

    /// <summary>A battery fires from two thirds of its range, on our side of the town at the other end of its road.</summary>
    private void ResolveFireSupportAnchor(
        WarModel model,
        BattleGroup group,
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

        Zone home = model.HomeOf(group);
        float friendlyX = home?.X ?? centerX, friendlyZ = home?.Z ?? centerZ;
        if (!TryEnds(model, group, out _, out _, out Zone target)) target = NearestHostileTown(model, group.Side, centerX, centerZ);
        if (target == null)
        {
            anchorX = friendlyX;
            anchorZ = friendlyZ;
            ComputeHeading(centerX, centerZ, anchorX, anchorZ, out headingX, out headingZ);
            return;
        }

        float targetX = target.X, targetZ = target.Z;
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
        long fireKey = ((long)target.Id << 40) ^ ((long)(cellX & 0xFFFFF) << 20) ^ (uint)(cellZ & 0xFFFFF);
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

    private static float ComputeGroupCombatWeight(WarModel model, BattleGroup group)
    {
        float atk = model.EvaluateStat(WarEffectTargetKind.Side, group.Side, "attack_power", 1f, out _);
        float def = model.EvaluateStat(WarEffectTargetKind.Side, group.Side, "defense", 1f, out _);
        atk *= model.EvaluateStat(WarEffectTargetKind.Group, group.Id, "attack_power", 1f, out _);
        def *= model.EvaluateStat(WarEffectTargetKind.Group, group.Id, "defense", 1f, out _);
        if (group.AssignedSectorId > 0)
        {
            atk *= model.EvaluateStat(WarEffectTargetKind.Sector, group.AssignedSectorId, "attack_power", 1f, out _);
            def *= model.EvaluateStat(WarEffectTargetKind.Sector, group.AssignedSectorId, "defense", 1f, out _);
        }
        if (group.TargetZoneId > 0)
            def *= model.EvaluateStat(WarEffectTargetKind.Zone, group.TargetZoneId, "defense", 1f, out _);

        float weight = group.GoesIn || group.Stance == WarGroupStance.Aggressive ? atk
            : group.Mission == WarGroupMission.Garrison || group.Stance == WarGroupStance.Defensive ? def
            : 0.5f * (atk + def);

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

    private static Zone NearestHostileTown(WarModel model, byte side, float x, float z)
    {
        Zone best = null;
        float bestM = float.PositiveInfinity;
        for (int i = 0; i < model.Zones.Count; i++)
        {
            Zone town = model.Zones[i];
            float metres = Distance(town.X, town.Z, x, z);
            if (town.Owner == 0 || town.Owner == side || metres >= bestM) continue;
            best = town;
            bestM = metres;
        }
        return best;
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
        long key = GroundCacheKey(x, z);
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
            {
                Road r = network.roads[i];
                if (r != null && r.IsBridge() && r.points != null && r.points.Count > 1)
                    bridges.Add(r.points.ConvertAll(p => (p.x, p.z)));
            }
        }
        float nearest = float.PositiveInfinity;
        for (int i = 0; i < bridges.Count; i++)
        {
            RoadGeometry.ProjectOnRoad(bridges[i], 0f, 0f, 0f, 0f, x, z, out float off);
            nearest = MathF.Min(nearest, off);
        }
        return nearest;
    }

    private static bool TryRaycastTerrain(float x, float z, out GlobalPosition ground)
    {
        ground = default;
        if (Datum.origin == null || !float.IsFinite(x) || !float.IsFinite(z)) return false;
        if (!PathfindingAgent.RaycastTerrain(new GlobalPosition(x, 0f, z), out RaycastHit hit)) return false;
        if (hit.point.y < Datum.LocalSeaY || hit.normal.y < 0.55f) return false;
        ground = hit.point.ToGlobalPosition();
        return true;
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
        IsMotionEligible(vehicle) && !IsSupport(vehicle);

    private bool IsSupport(GroundVehicle vehicle)
    {
        string key = vehicle.definition != null ? vehicle.definition.jsonKey : null;
        if (!string.IsNullOrEmpty(key) && supportCache.TryGetValue(key, out bool support)) return support;
        support = vehicle.GetComponentInChildren<MobileArtilleryAI>(true) != null ||
            vehicle.GetComponentInChildren<RearmVehicleAI>(true) != null ||
            vehicle.GetComponentInChildren<Rearmer>(true) != null ||
            vehicle.GetComponentInChildren<Repairer>(true) != null;
        if (!string.IsNullOrEmpty(key))
        {
            if (supportCache.Count >= 512) supportCache.Clear();
            supportCache[key] = support;
        }
        return support;
    }
}
