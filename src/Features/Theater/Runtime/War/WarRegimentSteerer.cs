using System;
using System.Collections.Generic;
using System.Diagnostics;
using BepInEx.Bootstrap;
using NuclearOption.Jobs;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Theater.Domain.War;
using BoscaliSummer.Features.Theater.Runtime.TheaterOps;

namespace BoscaliSummer.Features.Theater.Runtime.War;

[DefaultExecutionOrder(61)]
internal sealed class WarRegimentSteerer : MonoBehaviour, ISceneService
{
    internal static WarRegimentSteerer Active { get; private set; }

    private const int RaycastsPerFrameCap = 6;
    private const int GroupSyncRaycastCap = 4;
    private const int MaxTrackedUnits = 1024;
    private const int MaxSnapCacheEntries = 1024;
    private const float SnapCacheCellM = 40f;
    private const float TargetShiftThresholdM = 120f;
    private const float FormationSpacingM = 45f;
    private const float GarrisonSettleRadiusM = 120f;
    private const float FrontHoldSettleRadiusM = 160f;
    private const float FireSupportSettleRadiusM = 140f;
    private const float StationarySpeedThresholdMps = 0.40f;
    private const float BreadcrumbSpacingM = 25f;
    private const float FollowerTrailSpacingM = 26f;
    private const float StallProgressMinMoveM = 8f;
    private const int BreadcrumbRingCapacity = 24;
    private const float BridgeClearanceHysteresisM = 400f;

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

    private sealed class GroupRuntimeState
    {
        public readonly GlobalPosition[] Breadcrumbs = new GlobalPosition[BreadcrumbRingCapacity];
        public int BreadcrumbHead;
        public int BreadcrumbCount;
        public int LastLeaderId;
        public bool BridgeHysteresisActive;
        public float BridgeExitX;
        public float BridgeExitZ;
        public long CachedFireAnchorKey;
        public float CachedFireAnchorX;
        public float CachedFireAnchorZ;

        public void Reset()
        {
            BreadcrumbHead = 0;
            BreadcrumbCount = 0;
            LastLeaderId = 0;
            BridgeHysteresisActive = false;
            BridgeExitX = 0f;
            BridgeExitZ = 0f;
            CachedFireAnchorKey = 0;
            CachedFireAnchorX = 0f;
            CachedFireAnchorZ = 0f;
        }

        public void RecordLeaderBreadcrumb(int leaderId, GlobalPosition pos)
        {
            // Keep existing breadcrumb trail across leader handoffs so followers crossing a bridge never lose the column path.
            if (leaderId != LastLeaderId)
                LastLeaderId = leaderId;

            if (BreadcrumbCount > 0)
            {
                int latest = (BreadcrumbHead + BreadcrumbRingCapacity - 1) % BreadcrumbRingCapacity;
                GlobalPosition prev = Breadcrumbs[latest];
                float dx = pos.x - prev.x;
                float dz = pos.z - prev.z;
                if (dx * dx + dz * dz < BreadcrumbSpacingM * BreadcrumbSpacingM)
                    return;
            }

            Breadcrumbs[BreadcrumbHead] = pos;
            BreadcrumbHead = (BreadcrumbHead + 1) % BreadcrumbRingCapacity;
            if (BreadcrumbCount < BreadcrumbRingCapacity)
                BreadcrumbCount++;
        }

        public bool TrySampleTrail(GlobalPosition leaderPos, float trailDistM, out GlobalPosition sampled)
        {
            sampled = leaderPos;
            if (BreadcrumbCount == 0 || trailDistM <= 0f) return false;

            float remaining = trailDistM;
            GlobalPosition cur = leaderPos;
            for (int step = 0; step < BreadcrumbCount; step++)
            {
                int idx = (BreadcrumbHead - 1 - step + BreadcrumbRingCapacity * 2) % BreadcrumbRingCapacity;
                GlobalPosition pt = Breadcrumbs[idx];
                float dx = pt.x - cur.x;
                float dz = pt.z - cur.z;
                float seg = MathF.Sqrt(dx * dx + dz * dz);
                if (seg >= remaining && seg > 0.1f)
                {
                    float t = remaining / seg;
                    sampled = new GlobalPosition(
                        cur.x + dx * t,
                        cur.y + (pt.y - cur.y) * t,
                        cur.z + dz * t);
                    return true;
                }
                remaining -= seg;
                cur = pt;
            }

            sampled = cur;
            return true;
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
        public bool Holding;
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
            Holding = false;
            IsExternalRoute = false;
            PendingVehicle = null;
            PendingDestination = default;
            CommandTime = 0f;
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

    // Unified Battle Group leader-only steering scratch buffers (zero steady-state allocations).
    private readonly Dictionary<int, GroundVehicle> vehicleByPersistentId = new Dictionary<int, GroundVehicle>(512);
    private readonly Dictionary<int, GroundVehicle> vehicleByInstanceId = new Dictionary<int, GroundVehicle>(512);
    private readonly Dictionary<int, RearmVehicleAI> rearmAiCache = new Dictionary<int, RearmVehicleAI>(256);
    private readonly Dictionary<int, VehicleDispatchState> dispatchByUnit = new Dictionary<int, VehicleDispatchState>(256);
    private readonly Stack<VehicleDispatchState> dispatchPool = new Stack<VehicleDispatchState>(128);
    private readonly WarRouteQueue routes = new WarRouteQueue();
    private readonly Dictionary<int, GroupRuntimeState> groupStates = new Dictionary<int, GroupRuntimeState>(64);
    private readonly Dictionary<int, int> frontMaxSlot = new Dictionary<int, int>(16);
    private readonly List<GroundVehicle> groupUnitScratch = new List<GroundVehicle>(16);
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
        groupStates.Clear();
        frontMaxSlot.Clear();
        groupUnitScratch.Clear();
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
        if (!dispatchByUnit.TryGetValue(instId, out VehicleDispatchState state))
        {
            state = dispatchPool.Count > 0 ? dispatchPool.Pop() : new VehicleDispatchState();
            state.Reset();
            dispatchByUnit[instId] = state;
        }

        state.IsExternalRoute = true;
        state.Holding = false;
        state.PendingVehicle = gv;
        state.PendingDestination = destination;
        state.CommandTime = gv.UnitCommand.GetCommandCached().time;
        routes.Schedule(instId);
    }

    /// <summary>
    /// Unified server-side Battle Group steering:
    /// - Routes ONLY each group's persistent leader through WarRouteQueue using event-driven
    ///   repathing (target shift > 80 m or stall > 18 s — zero periodic 6 s repath timer).
    /// - Publishes deterministic formation or bridge-safe column-trail slot targets and lobotomy
    ///   flags (IsGroupLeader / IsGroupFollower / IsSensorLead / SettledHold / FarLod / SuppressSidecar)
    ///   to GroundControlBridge for O(1) patch reads.
    /// - Uses sticky FrontSlotIndex, canonical enemy-oriented front facing normals, and EMA-smoothed
    ///   Link.CommittedFrontRatio so frontlines never oscillate or shuffle slots when a group dies.
    /// </summary>
    internal void SyncGroups(WarModel model, IReadOnlyList<Unit> sharedUnits)
    {
        if (model == null || !model.HasGraph) return;
        if (!SteeringEnabled)
        {
            if (slots.Count > 0 || groupStates.Count > 0 || GroundControlBridge.HasAnyControl)
                ResetForScene();
            return;
        }

        IReadOnlyList<BattleGroup> groups = model.Groups;
        if (groups == null || groups.Count == 0)
        {
            seenDispatchUnits.Clear();
            seenGroupIds.Clear();
            seenIds.Clear();
            if (dispatchByUnit.Count > 0 || slots.Count > 0) PruneStaleRuntimeEntries();
            GroundControlBridge.PruneMissing(null);
            GroundControlBridge.SetClusteredGroundUnitIds(null);
            return;
        }

        long t0 = Stopwatch.GetTimestamp();
        float now = Time.timeSinceLevelLoad;
        int tickRaycasts = 0;
        int dryFallbacks = 0;

        RebuildVehicleLookups(sharedUnits ?? UnitRegistry.allUnits);
        RebuildFrontAndOffensiveMaps(model);

        frontMaxSlot.Clear();
        for (int i = 0; i < groups.Count; i++)
        {
            BattleGroup g = groups[i];
            if (g == null || g.FrontId <= 0) continue;
            if (g.Mission != WarGroupMission.Frontline && g.Mission != WarGroupMission.Fallback) continue;
            if (g.FrontSlotIndex < 0)
                g.FrontSlotIndex = model.AssignStickyFrontSlot(g.FrontId, g.Side, g.Id);
            if (!frontMaxSlot.TryGetValue(g.FrontId, out int maxSlot) || g.FrontSlotIndex > maxSlot)
                frontMaxSlot[g.FrontId] = g.FrontSlotIndex;
        }

        activeBridgeIds.Clear();
        clusteredUnitIdsScratch.Clear();
        seenGroupIds.Clear();
        seenDispatchUnits.Clear();
        seenIds.Clear();

        bool anyCounterChanged = false;

        for (int i = 0; i < groups.Count; i++)
        {
            BattleGroup group = groups[i];
            if (group == null || group.UnitIds == null || group.UnitIds.Length == 0) continue;
            seenGroupIds.Add(group.Id);

            groupUnitScratch.Clear();
            float sumX = 0f;
            float sumZ = 0f;
            int[] unitIds = group.UnitIds;
            for (int u = 0; u < unitIds.Length; u++)
            {
                if (!TryFindLiveVehicle(unitIds[u], out GroundVehicle gv)) continue;
                GlobalPosition gp = gv.GlobalPosition();
                if (!float.IsFinite(gp.x) || !float.IsFinite(gp.z)) continue;
                groupUnitScratch.Add(gv);
                sumX += gp.x;
                sumZ += gp.z;
                if (gv.persistentID.IsValid && !UnitControlState.IsUnitPossessed(gv.persistentID))
                    clusteredUnitIdsScratch.Add((int)gv.persistentID.Id);
            }

            int aliveCount = groupUnitScratch.Count;
            if (aliveCount == 0)
            {
                if (group.AliveCount != 0)
                {
                    group.AliveCount = 0;
                    anyCounterChanged = true;
                }
                continue;
            }

            float centerX = sumX / aliveCount;
            float centerZ = sumZ / aliveCount;

            GroundVehicle leader = SelectOrKeepLeader(group, groupUnitScratch);
            if (leader == null) continue;

            int leaderPidRaw = leader.persistentID.IsValid ? (int)leader.persistentID.Id : 0;
            PersistentID leaderPid = leader.persistentID;
            group.LeaderUnitId = leaderPidRaw;

            Front front = group.FrontId > 0 && frontLookup.TryGetValue(group.FrontId, out Front foundFront) &&
                foundFront.Side == group.Side ? foundFront : null;
            Offensive offensive = front != null &&
                offensiveByFront.TryGetValue(OffensiveKey(group.Side, front.Id), out Offensive foundOff)
                ? foundOff : null;

            float damageWeight = ComputeGroupCombatWeight(model, group, front);
            GroupRuntimeState rt = GetOrCreateGroupState(group.Id);

            ResolveGroupAnchorAndMode(
                model,
                group,
                front,
                offensive,
                rt,
                groupUnitScratch,
                centerX,
                centerZ,
                out Front spreadFront,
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

            float headingDeg = MathF.Atan2(headingX, headingZ) * (180f / MathF.PI);
            if (headingDeg < 0f) headingDeg += 360f;

            // Record leader breadcrumb trail for road/bridge column following.
            GlobalPosition leaderPos = leader.GlobalPosition();
            rt.RecordLeaderBreadcrumb(leaderPidRaw, leaderPos);

            // Resolve dry anchor destination for the leader (budget-capped raycast; never unbounded) and dispatch event-driven road route.
            GlobalPosition leaderDest = ResolveDryDestination(
                leader, anchorX, anchorZ, centerX, centerZ, leaderPos.y, allowPathfinderDryFallback: true, ref tickRaycasts, ref dryFallbacks);
            float ldx = leaderPos.x - leaderDest.x;
            float ldz = leaderPos.z - leaderDest.z;
            float leaderDistSq = ldx * ldx + ldz * ldz;

            int leaderInstId = leader.GetInstanceID();
            seenIds.Add(leaderInstId);
            seenDispatchUnits.Add(leaderInstId);

            bool wasSettled = group.IsSettledHold;
            bool leaderHolding = DispatchLeaderOrder(
                leader,
                leaderInstId,
                leaderPos,
                leaderDest,
                leaderDistSq,
                holdWhenSettled,
                settleRadiusM,
                now,
                unstowOnHold: group.Template == WarGroupTemplate.FireSupport);

            bool groupSettled = holdWhenSettled && leaderHolding;
            if (wasSettled && !groupSettled)
                GroundControlBridge.WakeGroup(group.Id, clearHoldPosition: true);

            // Bridge drowning guard: when leader is crossing a bridge or clearing the exit (400 m hysteresis),
            // keep followers trailing in single-file along the leader's 600 m breadcrumb column with 0 m lateral offset.
            bool leaderOnBridge = leader.pathfinder != null && leader.pathfinder.IsOnBridge();
            if (leaderOnBridge)
            {
                rt.BridgeHysteresisActive = true;
                rt.BridgeExitX = leaderPos.x;
                rt.BridgeExitZ = leaderPos.z;
            }
            else if (rt.BridgeHysteresisActive)
            {
                float bdx = leaderPos.x - rt.BridgeExitX;
                float bdz = leaderPos.z - rt.BridgeExitZ;
                if (bdx * bdx + bdz * bdz >= BridgeClearanceHysteresisM * BridgeClearanceHysteresisM)
                    rt.BridgeHysteresisActive = false;
            }
            bool columnMarch = leaderOnBridge || rt.BridgeHysteresisActive ||
                (!groupSettled && leader.speed > 2.0f && leaderDistSq > (settleRadiusM * 2f) * (settleRadiusM * 2f));

            Vector3 leaderForward = leader.transform.forward;
            leaderForward.y = 0f;
            float lfMag = leaderForward.magnitude;
            if (lfMag > 0.01f) leaderForward /= lfMag;
            else leaderForward = new Vector3(headingX, 0f, headingZ);

            int followerRank = 0;
            for (int u = 0; u < aliveCount; u++)
            {
                GroundVehicle gv = groupUnitScratch[u];
                if (UnitControlState.IsUnitPossessed(gv.persistentID))
                    continue;

                int instId = gv.GetInstanceID();
                bool isLeader = ReferenceEquals(gv, leader);
                seenIds.Add(instId);

                string vKey = gv.definition != null ? gv.definition.jsonKey : string.Empty;
                bool keyIsSupport = WarBrigadeCatalog.IsSupportVehicleKey(vKey);
                RearmVehicleAI rearmAi = keyIsSupport ? GetCachedRearmAi(instId, gv) : null;
                bool unitIsSupport = keyIsSupport || rearmAi != null;
                if (rearmAi != null)
                    NeutralizeRearmAiHijack(rearmAi);

                bool isSensorLead = isLeader ||
                    WarBrigadeCatalog.IsSensorVehicleKey(vKey) ||
                    WarBrigadeCatalog.IsAirDefenseVehicleKey(vKey);
                bool isArtyOrSam = WarBrigadeCatalog.IsArtilleryVehicleKey(vKey) ||
                    WarBrigadeCatalog.IsAirDefenseVehicleKey(vKey);

                GlobalPosition slotPos;
                if (isLeader)
                {
                    slotPos = leaderDest;
                    EnsureSlot(instId, gv);
                    if (slots.TryGetValue(instId, out SlotState slot))
                    {
                        slot.DesiredX = leaderDest.x;
                        slot.DesiredZ = leaderDest.z;
                        slot.FallbackX = anchorX;
                        slot.FallbackZ = anchorZ;
                        slot.Destination = leaderDest;
                        slot.HasDestination = true;
                        slot.NeedsRaycast = false;
                    }
                }
                else
                {
                    followerRank++;
                    if (columnMarch)
                    {
                        float trailM = followerRank * FollowerTrailSpacingM;
                        if (rt.TrySampleTrail(leaderPos, trailM, out GlobalPosition trailPos))
                        {
                            slotPos = trailPos;
                        }
                        else
                        {
                            slotPos = new GlobalPosition(
                                leaderPos.x - leaderForward.x * trailM,
                                leaderPos.y,
                                leaderPos.z - leaderForward.z * trailM);
                        }
                    }
                    else
                    {
                        ComputeFollowerSlotPosition(
                            group,
                            spreadFront,
                            followerRank,
                            Math.Max(1, aliveCount - 1),
                            unitIsSupport,
                            isArtyOrSam,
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
                        slotPos = ResolveDryDestination(
                            gv, slotX, slotZ, anchorX, anchorZ, leaderDest.y, allowPathfinderDryFallback: false, ref tickRaycasts, ref dryFallbacks);
                    }
                }

                GlobalPosition curPos = gv.GlobalPosition();
                float fdx = curPos.x - slotPos.x;
                float fdz = curPos.z - slotPos.z;
                float distSq = fdx * fdx + fdz * fdz;

                bool unitSettled;
                if (isLeader)
                {
                    unitSettled = groupSettled;
                }
                else
                {
                    float followerSettleR = settleRadiusM + 40f;
                    float stationarySettleR = settleRadiusM * 1.4f;
                    bool withinSlot = distSq <= followerSettleR * followerSettleR;
                    bool parkedNearSlot = gv.speed < StationarySpeedThresholdMps && distSq <= stationarySettleR * stationarySettleR;
                    unitSettled = holdWhenSettled && (withinSlot || parkedNearSlot);
                    if (!gv.GetHoldOrderedByPlayer())
                    {
                        if (unitSettled)
                        {
                            if (!gv.GetHoldPosition()) gv.SetHoldPosition(true);
                            if (group.Template == WarGroupTemplate.FireSupport) gv.StowTurrets(false);
                        }
                        else if (!holdWhenSettled || distSq > stationarySettleR * stationarySettleR)
                        {
                            if (gv.GetHoldPosition())
                            {
                                gv.SetHoldPosition(false);
                                gv.resetStationary = true;
                            }
                            if (IsVehicleSleeping(gv))
                                GroundControlBridge.TryWakeUnit(gv.persistentID, clearHoldPosition: true);
                        }
                    }
                }

                if (gv.persistentID.IsValid)
                {
                    activeBridgeIds.Add(gv.persistentID);

                    GroundLobotomyFlags flags = GroundLobotomyFlags.ManagedByWar | GroundLobotomyFlags.SuppressSidecar;
                    flags |= isLeader ? GroundLobotomyFlags.IsGroupLeader : GroundLobotomyFlags.IsGroupFollower;
                    if (isSensorLead) flags |= GroundLobotomyFlags.IsSensorLead;
                    if (unitSettled) flags |= GroundLobotomyFlags.SettledHold;
                    if (UnitLobotomyRuntime.IsGroundFarLod(curPos)) flags |= GroundLobotomyFlags.FarLod;

                    bool directActive = isLeader && !leaderHolding && leaderDistSq > 36f;
                    GroundControlBridge.SetGroupUnitControl(
                        gv.persistentID,
                        group.Id,
                        group.Stance,
                        flags,
                        damageWeight,
                        leaderPid,
                        slotPos.AsVector3(),
                        now,
                        columnMarch,
                        directActive,
                        slotPos.AsVector3());
                }
            }

            if (MathF.Abs(group.X - centerX) > 20f || MathF.Abs(group.Z - centerZ) > 20f ||
                group.AliveCount != aliveCount || group.IsSettledHold != groupSettled)
            {
                anyCounterChanged = true;
            }
            group.X = centerX;
            group.Z = centerZ;
            group.HeadingDeg = headingDeg;
            group.AliveCount = aliveCount;
            group.IsSettledHold = groupSettled;
        }

        groupUnitScratch.Clear();
        if (anyCounterChanged)
            model.MarkCountersDirty();

        GroundControlBridge.PruneMissing(activeBridgeIds);
        GroundControlBridge.SetClusteredGroundUnitIds(clusteredUnitIdsScratch);
        PruneStaleRuntimeEntries();

        float ms = (float)((Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency);
        if (ms > MaxSteerTickMs) MaxSteerTickMs = ms;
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

    private static GroundVehicle SelectOrKeepLeader(BattleGroup group, List<GroundVehicle> liveUnits)
    {
        if (group.LeaderUnitId > 0)
        {
            for (int i = 0; i < liveUnits.Count; i++)
            {
                GroundVehicle gv = liveUnits[i];
                if (gv.persistentID.IsValid && (int)gv.persistentID.Id == group.LeaderUnitId &&
                    !UnitControlState.IsUnitPossessed(gv.persistentID))
                    return gv;
            }
        }

        GroundVehicle firstNonSupport = null;
        GroundVehicle firstAny = null;
        for (int i = 0; i < liveUnits.Count; i++)
        {
            GroundVehicle gv = liveUnits[i];
            if (UnitControlState.IsUnitPossessed(gv.persistentID)) continue;
            if (firstAny == null) firstAny = gv;

            string key = gv.definition != null ? gv.definition.jsonKey : string.Empty;
            if (WarBrigadeCatalog.IsCombatLeadKey(key))
                return gv;
            if (firstNonSupport == null && !WarBrigadeCatalog.IsSupportVehicleKey(key))
                firstNonSupport = gv;
        }

        return firstNonSupport != null ? firstNonSupport : firstAny;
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

    private void ResolveGroupAnchorAndMode(
        WarModel model,
        BattleGroup group,
        Front front,
        Offensive offensive,
        GroupRuntimeState rt,
        List<GroundVehicle> units,
        float centerX,
        float centerZ,
        out Front spreadFront,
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
        spreadFront = front;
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

        // 1. Garrison: defensive perimeter ring around target zone.
        if (group.Mission == WarGroupMission.Garrison)
        {
            if (TryResolveStagingZone(model, group, front, centerX, centerZ, out Zone gz))
            {
                anchorX = gz.X;
                anchorZ = gz.Z;
                useRingSpread = true;
                ringRadiusM = Mathf.Clamp(gz.RadiusM * 0.22f, 180f, 320f);
                holdWhenSettled = true;
            }
            return;
        }

        // 2. Reserve: stage safely at assigned or nearest friendly rear zone.
        if (group.Mission == WarGroupMission.Reserve)
        {
            if (TryResolveStagingZone(model, group, front, centerX, centerZ, out Zone rz))
            {
                anchorX = rz.X;
                anchorZ = rz.Z;
                ComputeHeading(centerX, centerZ, anchorX, anchorZ, out headingX, out headingZ);
                holdWhenSettled = true;
            }
            return;
        }

        // 3. FireSupport archetype stays at standoff (~0.67 * max weapon range) behind its assigned front/offensive.
        if (group.Template == WarGroupTemplate.FireSupport)
        {
            ResolveFireSupportAnchor(model, group, front, offensive, rt, units, centerX, centerZ,
                out anchorX, out anchorZ, out headingX, out headingZ);
            holdWhenSettled = true;
            settleRadiusM = FireSupportSettleRadiusM;
            return;
        }

        // 3b. FallBack posture retreats frontline groups onto the nearest player-drawn fallback line when one exists.
        if (front != null && front.Posture == WarPosture.FallBack && !front.IsFallbackLine &&
            (group.Mission == WarGroupMission.Frontline || group.Mission == WarGroupMission.Fallback) &&
            TryFindNearestFallbackFront(model, group.Side, centerX, centerZ, out Front fallbackFront))
        {
            int fbTotal = frontMaxSlot.TryGetValue(fallbackFront.Id, out int fbMx) ? fbMx + 1 : 1;
            int fbSlot = Math.Clamp(
                group.FrontSlotIndex >= 0 ? group.FrontSlotIndex % fbTotal : Math.Abs(group.Id) % fbTotal,
                0,
                fbTotal - 1);
            sliceStart01 = (float)fbSlot / fbTotal;
            sliceEnd01 = (float)(fbSlot + 1) / fbTotal;
            float fbMid01 = 0.5f * (sliceStart01 + sliceEnd01);
            SamplePolyline(fallbackFront.ControlPoints, fbMid01, out anchorX, out anchorZ, out _, out _);
            if (MathF.Abs(fallbackFront.FacingX) > 1e-3f || MathF.Abs(fallbackFront.FacingZ) > 1e-3f)
            {
                headingX = fallbackFront.FacingX;
                headingZ = fallbackFront.FacingZ;
            }
            else
            {
                (headingX, headingZ) = FrontLineGeometry.ComputeFacingNormal(model, fallbackFront.Side, fallbackFront.ControlPoints, fallbackFront.LinkIds);
            }
            spreadFront = fallbackFront;
            usePolylineSpread = true;
            settleRadiusM = FrontHoldSettleRadiusM;
            holdWhenSettled = true;
            return;
        }

        // 4. Frontline & Fallback: active offensive push when ExecutePlan==true and posture is Advance/Breakthrough.
        bool posturePushes = front != null &&
            (front.Posture == WarPosture.Advance || front.Posture == WarPosture.Breakthrough);
        bool canPush = group.Mission == WarGroupMission.Frontline &&
            front != null &&
            posturePushes &&
            front.ExecutePlan &&
            !front.IsFallbackLine &&
            !WarTheaterRules.IsFrontPlanFrozen(model, front.Id);
        bool offensiveRegrouping = offensive != null &&
            (offensive.Phase == WarOffensivePhase.Exhausted || offensive.Phase == WarOffensivePhase.Cooldown);

        if (canPush && offensive != null && offensive.PathZoneIds.Length > 0 &&
            WarSupplyLogic.GetOffensiveSupplyFactor(model, offensive, front) >= WarSupplyLogic.StallSupplyThreshold)
        {
            int targetId = WarGeneralAi.GetCurrentTargetZoneId(model, offensive);
            if (model.TryGetZone(targetId, out Zone targetZone) && targetZone.Owner != group.Side)
            {
                if (offensive.Phase == WarOffensivePhase.Attack)
                {
                    if (!TrySampleLinkPoint(model, group.Side, targetZone, 0.85f, out anchorX, out anchorZ))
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
                    if (TrySampleLinkPoint(model, group.Side, targetZone, 0.32f, out anchorX, out anchorZ))
                    {
                        ComputeHeading(anchorX, anchorZ, targetZone.X, targetZone.Z, out headingX, out headingZ);
                        holdWhenSettled = false;
                        return;
                    }
                }
            }
        }

        if (canPush && !offensiveRegrouping && front.Directive.Intent == WarIntent.Secure &&
            front.Directive.ObjectiveId > 0 &&
            model.TryGetZone(front.Directive.ObjectiveId, out Zone secureZone) &&
            secureZone.Owner != group.Side)
        {
            if (!TrySampleLinkPoint(model, group.Side, secureZone, 0.78f, out anchorX, out anchorZ))
            {
                anchorX = secureZone.X;
                anchorZ = secureZone.Z;
            }
            ComputeHeading(centerX, centerZ, secureZone.X, secureZone.Z, out headingX, out headingZ);
            holdWhenSettled = false;
            return;
        }

        // 5. Distribute along player-drawn ControlPoints polyline using sticky FrontSlotIndex and enemy-oriented facing.
        if (front != null && front.ControlPoints != null && front.ControlPoints.Length >= 2)
        {
            int totalSlots = frontMaxSlot.TryGetValue(front.Id, out int mx) ? mx + 1 : 1;
            int mySlot = Math.Clamp(group.FrontSlotIndex >= 0 ? group.FrontSlotIndex : 0, 0, totalSlots - 1);

            sliceStart01 = (float)mySlot / totalSlots;
            sliceEnd01 = (float)(mySlot + 1) / totalSlots;
            float mid01 = 0.5f * (sliceStart01 + sliceEnd01);
            SamplePolyline(front.ControlPoints, mid01, out anchorX, out anchorZ, out _, out _);

            if (MathF.Abs(front.FacingX) > 1e-3f || MathF.Abs(front.FacingZ) > 1e-3f)
            {
                headingX = front.FacingX;
                headingZ = front.FacingZ;
            }
            else
            {
                (headingX, headingZ) = FrontLineGeometry.ComputeFacingNormal(model, front.Side, front.ControlPoints, front.LinkIds);
            }

            if (canPush && !offensiveRegrouping && offensive == null)
            {
                float pushM = front.Posture == WarPosture.Breakthrough ? 1400f : 800f;
                anchorX += headingX * pushM;
                anchorZ += headingZ * pushM;
                usePolylineSpread = false;
                settleRadiusM = FrontHoldSettleRadiusM;
                holdWhenSettled = false;
                return;
            }

            usePolylineSpread = true;
            settleRadiusM = FrontHoldSettleRadiusM;
            holdWhenSettled = group.Mission == WarGroupMission.Fallback ||
                front.IsFallbackLine ||
                !posturePushes ||
                !front.ExecutePlan ||
                offensiveRegrouping;
            return;
        }

        // 6. Distribute along contested front links using sticky FrontSlotIndex and EMA-smoothed CommittedFrontRatio.
        if (front != null && front.LinkIds.Length > 0)
        {
            int slotIndex = group.FrontSlotIndex >= 0 ? group.FrontSlotIndex : Math.Abs(group.Id);
            int linkId = front.LinkIds[slotIndex % front.LinkIds.Length];
            if (model.TryGetLink(linkId, out Link link) &&
                model.TryGetZone(link.ZoneA, out Zone za) &&
                model.TryGetZone(link.ZoneB, out Zone zb))
            {
                float ratio = link.CommittedFrontRatio;
                bool activeLinkPush = canPush && !offensiveRegrouping && offensive == null;
                float biased;
                if (activeLinkPush)
                {
                    float pushTarget = front.Posture == WarPosture.Breakthrough ? 0.78f : 0.68f;
                    biased = za.Owner == group.Side
                        ? Math.Clamp(MathF.Max(ratio, pushTarget), 0.06f, 0.94f)
                        : Math.Clamp(MathF.Min(ratio, 1f - pushTarget), 0.06f, 0.94f);
                }
                else
                {
                    float offset = (group.Mission == WarGroupMission.Fallback || front.Posture == WarPosture.FallBack) ? 0.18f
                        : (posturePushes && front.ExecutePlan && !offensiveRegrouping) ? 0.00f
                        : 0.08f;
                    biased = za.Owner == group.Side
                        ? Math.Clamp(ratio - offset, 0.06f, 0.94f)
                        : Math.Clamp(ratio + offset, 0.06f, 0.94f);
                }
                (anchorX, anchorZ) = FrontLineGeometry.SampleRoadPath(link.RoadPath, za.X, za.Z, zb.X, zb.Z, biased, out float tx, out float tz);
                float enemyX = za.Owner == group.Side ? zb.X : za.X;
                float enemyZ = za.Owner == group.Side ? zb.Z : za.Z;
                ComputeHeading(anchorX, anchorZ, enemyX, enemyZ, out headingX, out headingZ);
                if (MathF.Abs(headingX) < 1e-4f && MathF.Abs(headingZ) < 1e-4f) { headingX = tx; headingZ = tz; }
                settleRadiusM = FrontHoldSettleRadiusM;
                holdWhenSettled = group.Mission == WarGroupMission.Fallback || !posturePushes || !front.ExecutePlan || offensiveRegrouping;
                return;
            }
        }

        if (TryResolveStagingZone(model, group, front, centerX, centerZ, out Zone fallbackZone))
        {
            anchorX = fallbackZone.X;
            anchorZ = fallbackZone.Z;
            ComputeHeading(centerX, centerZ, anchorX, anchorZ, out headingX, out headingZ);
            holdWhenSettled = true;
        }
    }

    private static void ComputeFollowerSlotPosition(
        BattleGroup group,
        Front front,
        int followerRank,
        int followerCount,
        bool isSupportTruck,
        bool isArtyOrSam,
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
            float span = sliceEnd01 - sliceStart01;
            float frac = followerCount <= 1
                ? 0.5f * (sliceStart01 + sliceEnd01)
                : Mathf.Lerp(sliceStart01 + 0.05f * span, sliceEnd01 - 0.05f * span, (float)(followerRank - 1) / Math.Max(1, followerCount - 1));
            SamplePolyline(front.ControlPoints, frac, out slotX, out slotZ, out _, out _);
            // Tuck support/SAM/artillery cleanly behind the enemy-facing normal (independent of draw direction).
            float tuckM = isSupportTruck ? 42f : isArtyOrSam ? 26f : 0f;
            if (tuckM > 0f)
            {
                slotX -= headingX * tuckM;
                slotZ -= headingZ * tuckM;
            }
            return;
        }

        if (useRingSpread)
        {
            float angle = (group.Id * 0.7f) + (2f * Mathf.PI * followerRank) / Math.Max(1, followerCount + 1);
            float radius = isSupportTruck ? ringRadiusM * 0.55f : isArtyOrSam ? ringRadiusM * 0.75f : ringRadiusM;
            slotX = anchorX + Mathf.Cos(angle) * radius;
            slotZ = anchorZ + Mathf.Sin(angle) * radius;
            return;
        }

        if (group.Template == WarGroupTemplate.FireSupport)
        {
            if (isSupportTruck)
            {
                float side = ((followerRank % 2) == 0 ? -1f : 1f) * 28f;
                slotX = anchorX - headingX * 42f + rightX * side;
                slotZ = anchorZ - headingZ * 42f + rightZ * side;
            }
            else
            {
                float centered = followerRank - (followerCount + 1) * 0.5f;
                slotX = anchorX + rightX * (centered * FormationSpacingM);
                slotZ = anchorZ + rightZ * (centered * FormationSpacingM);
            }
            return;
        }

        // Standard rotated combat formation: 3-wide echelon behind leader facing enemy.
        int col = (followerRank % 3) - 1;
        int row = (followerRank / 3) + 1;
        float lateral = col * FormationSpacingM;
        float depth = -(row * FormationSpacingM) - (isSupportTruck ? 40f : isArtyOrSam ? 22f : 0f);
        slotX = anchorX + rightX * lateral + headingX * depth;
        slotZ = anchorZ + rightZ * lateral + headingZ * depth;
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
        GroupRuntimeState rt,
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
        if (rt != null && rt.CachedFireAnchorKey == fireKey)
        {
            anchorX = rt.CachedFireAnchorX;
            anchorZ = rt.CachedFireAnchorZ;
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
            if (rt != null)
            {
                rt.CachedFireAnchorKey = fireKey;
                rt.CachedFireAnchorX = anchorX;
                rt.CachedFireAnchorZ = anchorZ;
            }
        }
        headingX = -backX;
        headingZ = -backZ;
    }

    private GlobalPosition ResolveDryDestination(
        GroundVehicle gv,
        float desiredX,
        float desiredZ,
        float fallbackX,
        float fallbackZ,
        float approxY,
        bool allowPathfinderDryFallback,
        ref int raycasts,
        ref int dryFallbacks)
    {
        if (TryResolveTerrainCached(desiredX, desiredZ, ref raycasts, GroupSyncRaycastCap, out GlobalPosition snapped))
            return snapped;

        // Cap expensive synchronous pathfinder.GetDryPosition to at most 1 call per sync tick so cold sync never spikes.
        if (allowPathfinderDryFallback && dryFallbacks < 1 && raycasts < GroupSyncRaycastCap && gv.pathfinder != null)
        {
            dryFallbacks++;
            raycasts += 2;
            GlobalPosition dry = gv.pathfinder.GetDryPosition(
                gv.GlobalPosition(),
                new GlobalPosition(desiredX, 0f, desiredZ));
            if (float.IsFinite(dry.x) && float.IsFinite(dry.z) && dry.y >= Datum.LocalSeaY - 0.5f)
            {
                long key = SnapCacheKey(desiredX, desiredZ);
                if (terrainSnapCache.Count >= MaxSnapCacheEntries) terrainSnapCache.Clear();
                terrainSnapCache[key] = dry;
                return dry;
            }
        }

        if (raycasts < GroupSyncRaycastCap &&
            (MathF.Abs(fallbackX - desiredX) > 1f || MathF.Abs(fallbackZ - desiredZ) > 1f) &&
            TryResolveTerrainCached(fallbackX, fallbackZ, ref raycasts, GroupSyncRaycastCap, out GlobalPosition fbSnapped))
            return fbSnapped;

        return new GlobalPosition(desiredX, Mathf.Max(float.IsFinite(approxY) ? approxY : Datum.LocalSeaY, Datum.LocalSeaY), desiredZ);
    }

    private bool DispatchLeaderOrder(
        GroundVehicle gv,
        int instId,
        GlobalPosition curPos,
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
            state.LastProgressX = curPos.x;
            state.LastProgressZ = curPos.z;
            state.LastProgressAt = now;
            dispatchByUnit[instId] = state;
        }
        state.IsExternalRoute = false;

        if (UnitControlState.IsUnitPossessed(gv.persistentID))
        {
            state.PendingVehicle = null;
            return true;
        }

        if (gv.GetHoldOrderedByPlayer())
        {
            state.PendingVehicle = null;
            state.Holding = true;
            return true;
        }

        bool leaderSettled = holdWhenSettled && (distSq <= settleRadiusM * settleRadiusM ||
            (gv.speed < StationarySpeedThresholdMps && distSq <= (settleRadiusM * 1.5f) * (settleRadiusM * 1.5f)));
        if (leaderSettled)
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
        if (IsVehicleSleeping(gv))
            GroundControlBridge.TryWakeUnit(gv.persistentID, clearHoldPosition: true);
        state.Holding = false;

        // Track actual movement progress so stalled leaders recover after LeaderStallTimeoutS (18 s)
        // without spamming periodic 6 s repaths while moving smoothly.
        float progDx = curPos.x - state.LastProgressX;
        float progDz = curPos.z - state.LastProgressZ;
        if (progDx * progDx + progDz * progDz >= StallProgressMinMoveM * StallProgressMinMoveM || wasHolding)
        {
            state.LastProgressX = curPos.x;
            state.LastProgressZ = curPos.z;
            state.LastProgressAt = now;
        }

        float shiftX = destPos.x - state.LastIssuedX;
        float shiftZ = destPos.z - state.LastIssuedZ;
        bool movedSignificantly = !state.HasIssued ||
            (shiftX * shiftX + shiftZ * shiftZ) > WarRules.LeaderRepathShiftM * WarRules.LeaderRepathShiftM;
        bool stalled = state.HasIssued &&
            (now - state.LastProgressAt) >= WarRules.LeaderStallTimeoutS &&
            (now - state.LastIssuedAt) >= WarRules.LeaderStallTimeoutS &&
            distSq > settleRadiusM * settleRadiusM;

        if (wasHolding || movedSignificantly || stalled)
        {
            state.PendingVehicle = gv;
            state.PendingDestination = destPos;
            state.CommandTime = gv.UnitCommand.GetCommandCached().time;
            if (stalled) state.LastProgressAt = now;
            routes.Schedule(instId);
        }
        else
        {
            state.PendingVehicle = null;
        }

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
            bool isExternal = state.IsExternalRoute;
            state.PendingVehicle = null;
            if (isExternal) state.IsExternalRoute = false;

            if (gv == null || !gv.IsServer || gv.disabled || gv.UnitCommand == null ||
                (!isExternal && (state.Holding || gv.GetHoldPosition())) ||
                gv.IsSlung() || UnitControlState.IsUnitPossessed(gv.persistentID))
                continue;

            UnitCommand.Command command = gv.UnitCommand.GetCommandCached();
            if (command.FromPlayer && (gv.commandedDestination || command.time != state.CommandTime))
                continue;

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
        if (rearmAi.currentState != RearmVehicleAI.AIState.ReloadingFromRearmer)
        {
            rearmAi.UnitToRearm = null;
            rearmAi.currentState = RearmVehicleAI.AIState.ReloadingFromRearmer;
        }
    }

    private GroupRuntimeState GetOrCreateGroupState(int groupId)
    {
        if (!groupStates.TryGetValue(groupId, out GroupRuntimeState state))
        {
            state = new GroupRuntimeState();
            groupStates[groupId] = state;
        }
        return state;
    }

    private static bool IsVehicleSleeping(GroundVehicle gv) =>
        gv != null && gv.JobFields.IsCreated && !gv.JobFields.Ref().monoBehaviourEnabled;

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

        // Prune rearmAiCache against ALL live group units (seenIds), not just leaders in dispatchByUnit.
        pruneIds.Clear();
        foreach (int id in rearmAiCache.Keys)
            if (!seenIds.Contains(id)) pruneIds.Add(id);
        for (int i = 0; i < pruneIds.Count; i++)
            rearmAiCache.Remove(pruneIds[i]);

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
