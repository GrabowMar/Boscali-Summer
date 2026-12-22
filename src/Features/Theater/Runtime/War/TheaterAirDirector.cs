using System;
using System.Collections.Generic;
using BepInEx.Logging;
using Cysharp.Threading.Tasks;
using NuclearOption.SavedMission;
using UnityEngine;
using BoscaliSummer.Core.Ai.Flight.Game;
using BoscaliSummer.Core.Ai.Tactical;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Theater.Domain.AirSurvival;
using BoscaliSummer.Features.Theater.Domain.War;
using BoscaliSummer.Features.Theater.Runtime.UrbanCombat;

namespace BoscaliSummer.Features.Theater.Runtime.War;

/// <summary>
/// Server-authoritative Air &amp; Helicopter Formation director.
/// Spawns cohesive 2/4/6-ship fixed-wing and rotary packages via Path A (multi-hangar + staggered
/// airbase takeoff) or Path B (Core.Ai.Tactical.AirStart airborne ingress), drives wingman
/// formation slots directly via AirLobotomyBridge (no networked UnitGroups), distributes targets
/// via TargetAllocator every 2.5s, handles leader failover and UnitControl possession detach,
/// and runs autonomous WarAirDoctrine-driven sorties.
/// </summary>
[DefaultExecutionOrder(62)]
internal sealed class TheaterAirDirector : MonoBehaviour, ISceneService, IWarAirDirector
{
    internal static TheaterAirDirector Active { get; private set; }

    private const float FastSlotTickSeconds = 0.5f;
    private const float TargetAllocIntervalSeconds = 2.5f;
    private const float InitialAutoSortieDelaySeconds = 8.0f;
    private const float PathASpawnPacingSeconds = 0.25f;
    private const float HangarStaggerSeconds = 5.0f;
    private const float PendingBindTimeoutSeconds = 18.0f;
    private const float DefaultJetWeaponRangeM = 12000f;
    private const float DefaultHeloWeaponRangeM = 4500f;
    private const float FormationInSlotToleranceM = 650f;
    private const float RtbJetLandingSwitchDistM = 18000f;
    private const float RtbHeloLandingSwitchDistM = 8000f;
    private const float MinSortieAgeForWinchesterS = 18f;

    private struct ShipSlot
    {
        public PersistentID Id;
        public Aircraft Aircraft;
        public bool IsEscort;
        public bool IsAssaultTransport;
        public float MaxWeaponRangeM;
        public bool AirborneConfirmed;
    }

    private struct PendingSpawn
    {
        public AircraftDefinition Definition;
        public Loadout Loadout;
        public float FuelLevel;
        public LiveryKey Livery;
        public bool IsEscort;
        public int Retries;
    }

    private struct PendingHangarBind
    {
        public Hangar Hangar;
        public AircraftDefinition Definition;
        public bool IsEscort;
        public float ExpiresAt;
    }

    private struct PendingAirborneSpawn
    {
        public RuntimePackage Package;
        public AircraftDefinition Definition;
        public Loadout Loadout;
        public float FuelLevel;
        public LiveryKey Livery;
        public bool IsEscort;
        public int SlotIndex;
        public Vec3 FallbackLeadPos;
        public Vec3 FallbackLeadVel;
    }

    private sealed class RuntimePackage
    {
        public WarAirPackage Model;
        public WarAirShapeSpec Shape;
        public FactionHQ OwnerHq;
        public Airbase HomeAirbase;
        public float HomeX;
        public float HomeZ;
        public float CreatedAtRealtime;
        public float NextStaggerAt;
        public float NextTargetAllocAt;
        public float OrbitPhaseRad;
        public int PendingAirborneCount;
        public int PendingAssaultCount;
        public bool HadAssaultTransports;
        public readonly List<ShipSlot> Ships = new List<ShipSlot>(6);
        public readonly List<PendingSpawn> PendingSpawns = new List<PendingSpawn>(6);
        public readonly List<PendingHangarBind> PendingBinds = new List<PendingHangarBind>(6);
        public readonly int[] AllocCurrentIds = new int[6];
        public readonly float[] AllocLostTimers = new float[6];
        public readonly int[] AllocResultIds = new int[6];
    }

    private struct AirframeMeta
    {
        public AircraftDefinition Def;
        public bool IsRotary;
        public bool IsTransport;
        public bool HasJammerOrArm;
        public float TakeoffSpeed;
        public float MaxSpeed;
    }

    private AirFormationSettings settings;
    private ManualLogSource logger;
    private List<FormationDefinition> formationCatalog;
    private WarModel lastModel;
    private WarSideMap lastSideMap;

    private readonly List<RuntimePackage> packages = new List<RuntimePackage>(16);
    private readonly Dictionary<PersistentID, RuntimePackage> packageByUnit = new Dictionary<PersistentID, RuntimePackage>(128);
    private readonly Queue<PendingAirborneSpawn> pendingAirborneSpawns = new Queue<PendingAirborneSpawn>(16);
    // At most one aircraft spawn per frame across sides, packages and queues: each costs 7-15 ms, and two sides
    // launching in one tick, or a launch beside a staggered wingman, made 30-55 ms frames. Player orders still spawn at once.
    private int lastSpawnFrame = -1;
    private bool SpawnedThisFrame => lastSpawnFrame == Time.frameCount;
    private readonly Dictionary<byte, float> nextAutoSortieAt = new Dictionary<byte, float>(8);
    private readonly Dictionary<byte, int> sideRotationCounter = new Dictionary<byte, int>(8);
    private readonly Dictionary<byte, FactionHQ> hqCache = new Dictionary<byte, FactionHQ>(8);

    private Encyclopedia cachedEncyclopedia;
    private readonly List<AirframeMeta> cachedAirframes = new List<AirframeMeta>(32);

    // Zero-alloc per-tick scratch buffers
    private readonly HashSet<PersistentID> liveBridgeIdsScratch = new HashSet<PersistentID>();
    private readonly List<WarAirframeCandidate> candidateScratch = new List<WarAirframeCandidate>(32);
    private readonly List<WarAirShipQuery> shipQueryScratch = new List<WarAirShipQuery>(6);
    private readonly List<WarAirTargetCandidate> targetCandScratch = new List<WarAirTargetCandidate>(TargetAllocator.MaxTargets);
    private readonly List<Unit> targetUnitScratch = new List<Unit>(TargetAllocator.MaxTargets);
    private readonly List<Aircraft> assaultTransportsScratch = new List<Aircraft>(4);
    private readonly List<Aircraft> assaultEscortsScratch = new List<Aircraft>(4);
    private readonly List<int> unitIdScratch = new List<int>(6);
    private readonly List<FactionHQ> enemyHqsScratch = new List<FactionHQ>(4);

    private float nextFastTickAt;
    private bool possessionSubscribed;

    internal bool IsEnabled => settings == null || settings.Enabled.Value;
    internal int MaxAiAircraftPerSide => settings != null ? Math.Clamp(settings.MaxAiAircraftPerSide.Value, 4, 32) : 16;
    internal int MaxActivePackagesPerSide => settings != null ? Math.Clamp(settings.MaxActivePackagesPerSide.Value, 1, 10) : 5;
    internal float AutoSortieIntervalSeconds => settings != null ? Math.Clamp(settings.AutoSortieIntervalSeconds.Value, 15f, 180f) : 35f;
    internal bool AllowAirborneIngressSpawn => settings == null || settings.AllowAirborneIngressSpawn.Value;

    internal static bool SuppressVanillaDeploy => Active != null && Active.IsEnabled;

    internal int ActivePackageCount => packages.Count;

    internal int ActiveFormationShipCount
    {
        get
        {
            int count = 0;
            for (int i = 0; i < packages.Count; i++)
                count += packages[i].Ships.Count;
            return count;
        }
    }

    internal void Configure(AirFormationSettings airSettings, ManualLogSource log)
    {
        settings = airSettings;
        logger = log;
        EnsureFormationCatalog();
    }

    private void Awake()
    {
        if (Active != null && Active != this)
            ModLog.WarnOnce("AirDirector.Duplicate", "Duplicate TheaterAirDirector Awake; replacing Active.");
        Active = this;
        EnsureFormationCatalog();
        SubscribePossession();
    }

    private void OnDestroy() => TeardownReset();

    internal void TeardownReset()
    {
        UnsubscribePossession();
        ResetForScene();
        settings = null;
        logger = null;
        if (ReferenceEquals(Active, this)) Active = null;
    }

    public void ResetForScene()
    {
        packages.Clear();
        packageByUnit.Clear();
        pendingAirborneSpawns.Clear();
        nextAutoSortieAt.Clear();
        sideRotationCounter.Clear();
        hqCache.Clear();
        cachedEncyclopedia = null;
        cachedAirframes.Clear();
        liveBridgeIdsScratch.Clear();
        candidateScratch.Clear();
        shipQueryScratch.Clear();
        targetCandScratch.Clear();
        targetUnitScratch.Clear();
        assaultTransportsScratch.Clear();
        assaultEscortsScratch.Clear();
        unitIdScratch.Clear();
        enemyHqsScratch.Clear();
        lastModel = null;
        lastSideMap = null;
        nextFastTickAt = 0f;
        AirLobotomyBridge.Reset();
    }

    internal bool OwnsFaction(FactionHQ hq)
    {
        if (!IsEnabled || hq == null || lastModel == null || !lastModel.HasGraph || lastSideMap == null)
            return false;
        return lastSideMap.SideOf(hq) != 0;
    }

    internal bool TryGetPackageDestination(Aircraft aircraft, out GlobalPosition destination)
    {
        destination = default;
        if (aircraft == null || aircraft.disabled || !aircraft.persistentID.IsValid)
            return false;
        if (!packageByUnit.TryGetValue(aircraft.persistentID, out RuntimePackage pkg) || pkg == null || pkg.Model == null)
            return false;

        WarAirPackage m = pkg.Model;
        bool shipRtb = m.Phase == WarAirPhase.Rtb ||
            (AirLobotomyBridge.TryGet(aircraft.persistentID, out AirUnitLobotomyEntry bridgeEntry) &&
             bridgeEntry.Mode == AirWingmanMode.Rtb);
        if (shipRtb)
        {
            float rx = pkg.HomeX;
            float rz = pkg.HomeZ;
            if (pkg.HomeAirbase != null && !pkg.HomeAirbase.disabled && pkg.HomeAirbase.center != null)
            {
                GlobalPosition abPos = pkg.HomeAirbase.center.GlobalPosition();
                rx = abPos.x;
                rz = abPos.z;
            }
            float groundY = TerrainProbe.GroundY(new Vec3(rx, 0f, rz));
            float rtbAlt = m.IsRotary ? MathF.Max(120f, m.AltitudeM) : MathF.Max(1200f, m.AltitudeM * 0.7f);
            destination = new GlobalPosition(rx, groundY + rtbAlt, rz);
            return true;
        }

        // While Path A ships are still taking off and forming up, orbit a near-base rally point
        // so Ship 0 doesn't bolt 5-8 km ahead while wingmen #2..#6 are still taxiing.
        if (m.Phase == WarAirPhase.Launching)
        {
            float rx = pkg.HomeX;
            float rz = pkg.HomeZ;
            WarAirDoctrine.ComputeRallyOrbitWaypoint(
                pkg.HomeX, pkg.HomeZ, m.TargetX, m.TargetZ, m.IsRotary,
                Time.timeSinceLevelLoad, pkg.OrbitPhaseRad, out rx, out rz);
            float rallyGroundY = TerrainProbe.GroundY(new Vec3(rx, 0f, rz));
            destination = new GlobalPosition(rx, rallyGroundY + m.AltitudeM, rz);
            return true;
        }

        // HeloAirAssault escort gunships orbit 350 m overhead at 140 m AGL while covering the LZ drop.
        if (pkg.Shape.Kind == WarAirPackageKind.HeloAirAssault &&
            TryGetAssaultEscortIndex(pkg, aircraft.persistentID, out int escortIndex) &&
            IsAssaultPackageCoveringLz(pkg))
        {
            WarAirDoctrine.ComputeLzEscortOrbitWaypoint(
                m.TargetX, m.TargetZ, Time.timeSinceLevelLoad, escortIndex, out float ex, out float ez);
            float lzGroundY = TerrainProbe.GroundY(new Vec3(ex, 0f, ez));
            destination = new GlobalPosition(ex, lzGroundY + WarAirDoctrine.AssaultLzEscortOrbitAglM, ez);
            return true;
        }

        float destX = m.TargetX;
        float destZ = m.TargetZ;
        if (m.Phase == WarAirPhase.OnStation || m.Phase == WarAirPhase.Rejoining)
        {
            float angSpeed = m.IsRotary ? 0.032f : 0.048f;
            if (AirStationPolicy.ComputeOrbitWaypoint(
                m.TargetX, m.TargetZ, pkg.Shape.OrbitRadiusM, Time.timeSinceLevelLoad, angSpeed, pkg.OrbitPhaseRad,
                out float ox, out float oz))
            {
                destX = ox;
                destZ = oz;
            }
        }

        float targetGroundY = TerrainProbe.GroundY(new Vec3(destX, 0f, destZ));
        destination = new GlobalPosition(destX, targetGroundY + m.AltitudeM, destZ);
        return true;
    }

    private void Update()
    {
        if (!MissionManager.IsRunning || !GameAccess.IsServer())
            return;

        // Drain at most 1 Path B airborne wingman per frame so 4/6-ship launches never hitch a single frame.
        if (pendingAirborneSpawns.Count > 0 && !SpawnedThisFrame)
            StepOnePendingAirborneSpawn();

        if (packages.Count == 0)
            return;

        float now = Time.timeSinceLevelLoad;
        if (now < nextFastTickAt)
            return;
        nextFastTickAt = now + FastSlotTickSeconds;

        StepActivePackagesFast(now);
    }

    public void Tick(WarModel model, float gameTime, WarSideMap sideMap, IReadOnlyList<Unit> liveUnits)
    {
        if (!GameAccess.IsServer() || model == null || !model.HasGraph || sideMap == null)
            return;

        lastModel = model;
        lastSideMap = sideMap;
        EnsureFormationCatalog();
        RefreshHqCache(sideMap);

        float now = Time.timeSinceLevelLoad;

        // 1. Reconcile active packages, leader failover, phase transitions, FOW spotting, and model sync.
        SyncPackagesWithModel(model, gameTime, now, sideMap);

        // 2. Auto-launch cohesive 2/4/6-ship packages when mission is running and AirFormations + living-war are active.
        if (!MissionManager.IsRunning || !IsEnabled || !WarSpineService.Living)
            return;

        int maxPkgs = MaxActivePackagesPerSide;
        int maxAir = MaxAiAircraftPerSide;
        float interval = AutoSortieIntervalSeconds;

        foreach (byte side in model.SideStates.Keys)
        {
            if (side == 0) continue;
            // One launch per frame, and none after a staggered spawn this frame; the other sides launch next tick.
            if (SpawnedThisFrame) break;
            // Seed a brief settle delay when a side first becomes active so mission/scenario initial air
            // units and airbase hangars finish initializing before auto-sorties check airspace headroom.
            if (!nextAutoSortieAt.TryGetValue(side, out float due))
            {
                nextAutoSortieAt[side] = now + InitialAutoSortieDelaySeconds;
                continue;
            }
            if (now < due)
                continue;

            FactionHQ hq = FindHqForSide(side, sideMap);
            if (hq == null)
            {
                nextAutoSortieAt[side] = now + interval;
                continue;
            }

            CountSideActiveAiAircraft(side, sideMap, liveUnits, out int sidePkgs, out int sideShips, out int sideCapPkgs);
            if (sidePkgs >= maxPkgs || sideShips + 2 > maxAir)
            {
                nextAutoSortieAt[side] = now + 10f;
                continue;
            }

            CountReadyAirframes(hq, reserveForPlayers: true, out int readyFixed, out int readyRotary);
            if (readyFixed < 2 && readyRotary < 2)
            {
                nextAutoSortieAt[side] = now + 15f;
                continue;
            }

            int enemyAirCount = CountTrackedEnemyAircraft(hq);
            WarAirDoctrineState doctrine = model.GetOrCreateAirDoctrine(side);
            int rotSeed = sideRotationCounter.TryGetValue(side, out int r) ? r : 0;

            WarAutoSortiePlan plan = WarAirDoctrine.PlanAutoSortie(
                model,
                side,
                doctrine,
                sidePkgs,
                sideShips,
                maxPkgs,
                maxAir,
                readyFixed,
                readyRotary,
                enemyAirCount,
                sideCapPkgs,
                rotSeed);

            if (plan.ConsumedRotationSlot)
                sideRotationCounter[side] = rotSeed + 1;
            if (!plan.Valid)
            {
                nextAutoSortieAt[side] = now + interval;
                continue;
            }

            WarOrderResult launched = TryLaunchPackage(
                model, sideMap, side, plan.Kind, plan.TargetFrontId, plan.TargetZoneId, 0, plan.Size, playerOrdered: false);
            nextAutoSortieAt[side] = now + (launched.Accepted ? interval : MathF.Min(interval, 15f));
        }
    }

    public WarOrderResult TryLaunchPackage(
        WarModel model,
        WarSideMap sideMap,
        byte side,
        WarAirPackageKind kind,
        int targetFrontId,
        int targetZoneId,
        int baseZoneId,
        WarFormationSize size,
        bool playerOrdered)
    {
        if (!GameAccess.IsServer())
            return new WarOrderResult(false, "Air packages are host-authoritative");
        if (!IsEnabled)
            return new WarOrderResult(false, "Air Formations disabled in settings");
        if (model == null || !model.HasGraph || side == 0 || sideMap == null)
            return new WarOrderResult(false, "Theater not active");

        lastModel = model;
        lastSideMap = sideMap;
        EnsureFormationCatalog();
        RefreshHqCache(sideMap);

        FactionHQ hq = FindHqForSide(side, sideMap);
        if (hq == null)
            return new WarOrderResult(false, "Faction HQ unavailable");

        CountSideActiveAiAircraft(side, sideMap, liveUnits: null, out int activePkgs, out int activeShips, out _);
        int maxPkgs = MaxActivePackagesPerSide;
        int maxAir = MaxAiAircraftPerSide;
        if (activePkgs >= maxPkgs)
            return new WarOrderResult(false, $"Max active air packages reached ({activePkgs}/{maxPkgs})");

        int headroom = maxAir - activeShips;
        if (headroom < 2)
            return new WarOrderResult(false, $"Airspace cap reached ({activeShips}/{maxAir} aircraft)");

        WarAirDoctrineState doctrine = model.GetOrCreateAirDoctrine(side);
        WarFormationSize desiredSize = size == 0
            ? WarAirDoctrine.NormalizeSize(doctrine.FormationSize)
            : WarAirDoctrine.NormalizeSize(size);
        WarFormationSize clampedSize = WarAirDoctrine.ClampSizeToHeadroom(desiredSize, headroom);
        WarAirShapeSpec spec = WarAirDoctrine.ResolveShape(kind, clampedSize);

        WarAirDoctrine.ResolveTargetCoordinates(model, side, targetFrontId, targetZoneId, out float targetX, out float targetZ);
        Airbase homeAirbase = ResolveLaunchAirbase(model, side, hq, baseZoneId, targetX, targetZ, out int resolvedBaseZoneId, out float homeX, out float homeZ);

        // Special path: HeloAirAssault with AirAssaultController spawns cohesive heavy-stream transports + close-escort gunships.
        if (kind == WarAirPackageKind.HeloAirAssault &&
            AirAssaultController.Instance != null &&
            AirAssaultController.Instance.Available)
        {
            return LaunchEscortedHeloAirAssaultPackage(
                model, hq, side, spec, targetFrontId, targetZoneId, resolvedBaseZoneId,
                homeAirbase, homeX, homeZ, targetX, targetZ, playerOrdered);
        }

        // Select airframes for primary (and split escort if applicable).
        RefreshAirframeCache();
        AircraftDefinition primaryDef = SelectAirframeForPackage(hq, homeAirbase, kind, escortRole: false, spec.PrimaryCount, playerOrdered);
        if (primaryDef == null || primaryDef.unitPrefab == null)
            return new WarOrderResult(false, $"No ready airframes for {WarAirDoctrine.ShortKindLabel(kind)}");

        int primaryStock = GetSpendableSupply(hq, primaryDef, playerOrdered);
        if (primaryStock <= 0)
            return new WarOrderResult(false, $"Out of {primaryDef.unitName} stock");

        AircraftDefinition escortDef = null;
        int escortCount = spec.EscortCount;
        if (spec.HasSplitEscort)
        {
            escortDef = SelectAirframeForPackage(hq, homeAirbase, kind, escortRole: true, escortCount, playerOrdered);
            if (escortDef == null || escortDef.unitPrefab == null || GetSpendableSupply(hq, escortDef, playerOrdered) <= 0)
            {
                escortDef = primaryDef;
            }
        }

        // Clamp planned counts to actual available supply so we never spawn unfunded phantom ships.
        int primaryWanted = spec.PrimaryCount;
        if (escortDef == primaryDef)
        {
            int totalAvail = Math.Min(spec.TotalCount, primaryStock);
            if (totalAvail < 2)
                return new WarOrderResult(false, $"Need at least 2 ready {primaryDef.unitName} airframes");
            if (totalAvail < spec.TotalCount)
            {
                clampedSize = totalAvail >= 4 ? WarFormationSize.Flight4 : WarFormationSize.Pair2;
                spec = WarAirDoctrine.ResolveShape(kind, clampedSize);
                primaryWanted = spec.PrimaryCount;
                escortCount = spec.EscortCount;
            }
        }
        else
        {
            primaryWanted = Math.Min(primaryWanted, primaryStock);
            int escortStock = escortDef != null ? GetSpendableSupply(hq, escortDef, playerOrdered) : 0;
            escortCount = Math.Min(escortCount, escortStock);
            if (primaryWanted + escortCount < 2)
                return new WarOrderResult(false, $"Need at least 2 ready airframes for {WarAirDoctrine.ShortKindLabel(kind)}");
        }

        int pkgId = model.AllocateAirPackageId();
        string callsign = WarAirDoctrine.BuildCallsign(side, kind, pkgId);
        float nowGame = model.GameTime;
        float nowReal = Time.timeSinceLevelLoad;

        var modelPkg = new WarAirPackage(
            pkgId,
            side,
            callsign,
            kind,
            spec.PrimaryFormationId,
            spec.IsRotary,
            targetFrontId: targetFrontId,
            targetZoneId: targetZoneId,
            baseZoneId: resolvedBaseZoneId,
            plannedCount: primaryWanted + escortCount,
            aliveCount: 0,
            phase: WarAirPhase.Launching,
            x: homeX,
            z: homeZ,
            headingDeg: HeadingTo(homeX, homeZ, targetX, targetZ),
            targetX: targetX,
            targetZ: targetZ,
            altitudeM: spec.CruiseAltitudeM,
            leaderUnitId: 0,
            unitIds: Array.Empty<int>(),
            spottedByMask: 0,
            playerOrdered: playerOrdered,
            createdAtGameTime: nowGame,
            missionDeadlineGameTime: nowGame + spec.MissionDurationS);

        var rtPkg = new RuntimePackage
        {
            Model = modelPkg,
            Shape = spec,
            OwnerHq = hq,
            HomeAirbase = homeAirbase,
            HomeX = homeX,
            HomeZ = homeZ,
            CreatedAtRealtime = nowReal,
            NextStaggerAt = nowReal + HangarStaggerSeconds,
            NextTargetAllocAt = nowReal + TargetAllocIntervalSeconds,
            OrbitPhaseRad = (pkgId * 1.13f) % (MathF.PI * 2f),
        };

        bool usePathA = homeAirbase != null && !homeAirbase.disabled && homeAirbase.CanSpawnAircraft(primaryDef);
        bool spawnedAny = usePathA
            ? SpawnPackagePathA(rtPkg, hq, homeAirbase, primaryDef, primaryWanted, escortDef, escortCount, nowReal)
            : (AllowAirborneIngressSpawn && SpawnPackagePathB(rtPkg, hq, primaryDef, primaryWanted, escortDef, escortCount));

        if (!spawnedAny && usePathA && AllowAirborneIngressSpawn)
            spawnedAny = SpawnPackagePathB(rtPkg, hq, primaryDef, primaryWanted, escortDef, escortCount);

        if (!spawnedAny)
            return new WarOrderResult(false, $"Launch pads unavailable for {callsign}");

        packages.Add(rtPkg);
        RefreshRuntimePackageMembers(rtPkg, nowReal);
        UpdateBridgeEntriesForPackage(rtPkg, nowReal);
        model.UpsertAirPackage(rtPkg.Model);

        logger?.LogInfo(
            $"[AirDirector] Launched {callsign} ({rtPkg.Model.PlannedCount}x {WarAirDoctrine.ShortKindLabel(kind)}, shape={spec.PrimaryFormationId}" +
            $"{(spec.HasSplitEscort ? "+" + spec.EscortFormationId : "")}, path={(usePathA && rtPkg.Model.Phase == WarAirPhase.Launching ? "A-Airbase" : "B-AirStart")}).");

        return new WarOrderResult(true, $"{callsign} ({rtPkg.Model.PlannedCount}x {WarAirDoctrine.ShortKindLabel(kind)}) launching");
    }

    public WarOrderResult SetDoctrine(WarModel model, byte side, WarAirPriority priority, WarFormationSize size)
    {
        if (model == null || !model.HasGraph || side == 0)
            return new WarOrderResult(false, "Theater not active");

        WarAirDoctrineState state = model.GetOrCreateAirDoctrine(side);
        WarFormationSize normalized = WarAirDoctrine.NormalizeSize(size, state.FormationSize);
        state.Priority = priority;
        state.FormationSize = normalized;
        model.MarkCountersDirty();
        return new WarOrderResult(true, $"Air doctrine: {priority} · {(int)normalized}-ship formations");
    }

    public WarAirDoctrineView ReadDoctrineView(WarModel model, WarSideMap sideMap, byte side)
    {
        WarAirPriority prio = WarAirPriority.Balanced;
        WarFormationSize fSize = WarFormationSize.Flight4;
        if (model != null && side != 0 && model.TryGetAirDoctrine(side, out WarAirDoctrineState st) && st != null)
        {
            prio = st.Priority;
            fSize = WarAirDoctrine.NormalizeSize(st.FormationSize);
        }

        CountSideActiveAiAircraft(side, sideMap, liveUnits: null, out int activePkgs, out int activeShips, out _);
        int readyFixed = 0;
        int readyRotary = 0;
        FactionHQ hq = FindHqForSide(side, sideMap ?? lastSideMap);
        if (hq != null)
            CountReadyAirframes(hq, reserveForPlayers: false, out readyFixed, out readyRotary);

        return new WarAirDoctrineView(
            side,
            prio,
            fSize,
            activePkgs,
            activeShips,
            MaxAiAircraftPerSide,
            readyFixed,
            readyRotary);
    }

    public void CountSideAirTelemetry(byte side, out int friendlySorties, out int enemySpotted)
    {
        friendlySorties = 0;
        enemySpotted = 0;
        if (side == 0) return;

        WarSideMap sm = lastSideMap;
        FactionHQ sideHq = FindHqForSide(side, sm);
        List<Aircraft> all = UnitRegistry.allAircraft;
        if (all == null) return;

        for (int i = 0; i < all.Count; i++)
        {
            Aircraft a = all[i];
            if (a == null || a.disabled || a.NetworkHQ == null) continue;
            byte aSide = sm != null ? sm.SideOf(a.NetworkHQ) : (byte)0;
            if (aSide == side) friendlySorties++;
            else if (sideHq != null && sideHq.IsTargetBeingTracked(a)) enemySpotted++;
        }
    }

    private WarOrderResult LaunchEscortedHeloAirAssaultPackage(
        WarModel model,
        FactionHQ hq,
        byte side,
        WarAirShapeSpec spec,
        int targetFrontId,
        int targetZoneId,
        int baseZoneId,
        Airbase homeAirbase,
        float homeX,
        float homeZ,
        float targetX,
        float targetZ,
        bool playerOrdered)
    {
        AirAssaultController assault = AirAssaultController.Instance;
        if (assault == null || !assault.Available)
            return new WarOrderResult(false, "Air Assault unavailable");

        if (targetZoneId > 0 && assault.HasActiveWarAssaultForZone(targetZoneId))
            return new WarOrderResult(false, "Air assault already inbound to target zone");

        assaultTransportsScratch.Clear();
        assaultEscortsScratch.Clear();
        lastSpawnFrame = Time.frameCount;

        AirStationPolicy.ComputeIngressWaypoint(homeX, homeZ, targetX, targetZ, 1200f, out float launchX, out float launchZ);
        Vector3 launchLocal = new GlobalPosition(launchX, 0f, launchZ).ToLocalPosition();
        Vector3 lzLocal = new GlobalPosition(targetX, 0f, targetZ).ToLocalPosition();

        int transports = Math.Clamp(spec.PrimaryCount, 2, 4);
        int escorts = Math.Clamp(spec.EscortCount, 0, 2);

        RuntimePackage rtPkg = null;
        if (!assault.TryLaunchEscortedWarAirAssault(
            hq, launchLocal, lzLocal, targetZoneId, transports, escorts,
            assaultTransportsScratch, assaultEscortsScratch,
            out int queuedCount,
            (ac, isEscort) => OnDelayedAssaultShipSpawned(rtPkg, ac, isEscort)))
        {
            return new WarOrderResult(false, "Unable to launch escorted helicopter air assault");
        }

        int pkgId = model.AllocateAirPackageId();
        string callsign = WarAirDoctrine.BuildCallsign(side, WarAirPackageKind.HeloAirAssault, pkgId);
        float nowGame = model.GameTime;
        float nowReal = Time.timeSinceLevelLoad;

        int totalSpawnedNow = assaultTransportsScratch.Count + assaultEscortsScratch.Count;
        int totalPlanned = Math.Max(totalSpawnedNow, totalSpawnedNow + queuedCount);
        var modelPkg = new WarAirPackage(
            pkgId,
            side,
            callsign,
            WarAirPackageKind.HeloAirAssault,
            spec.PrimaryFormationId,
            isRotary: true,
            targetFrontId: targetFrontId,
            targetZoneId: targetZoneId,
            baseZoneId: baseZoneId,
            plannedCount: totalPlanned,
            aliveCount: totalSpawnedNow,
            phase: WarAirPhase.Ingress,
            x: launchX,
            z: launchZ,
            headingDeg: HeadingTo(launchX, launchZ, targetX, targetZ),
            targetX: targetX,
            targetZ: targetZ,
            altitudeM: spec.CruiseAltitudeM,
            leaderUnitId: 0,
            unitIds: Array.Empty<int>(),
            spottedByMask: 0,
            playerOrdered: playerOrdered,
            createdAtGameTime: nowGame,
            missionDeadlineGameTime: nowGame + spec.MissionDurationS);

        rtPkg = new RuntimePackage
        {
            Model = modelPkg,
            Shape = spec,
            OwnerHq = hq,
            HomeAirbase = homeAirbase,
            HomeX = homeX,
            HomeZ = homeZ,
            CreatedAtRealtime = nowReal,
            NextStaggerAt = float.PositiveInfinity,
            NextTargetAllocAt = nowReal + TargetAllocIntervalSeconds,
            OrbitPhaseRad = (pkgId * 1.13f) % (MathF.PI * 2f),
            PendingAssaultCount = queuedCount,
            HadAssaultTransports = true,
        };

        for (int i = 0; i < assaultTransportsScratch.Count; i++)
        {
            Aircraft t = assaultTransportsScratch[i];
            if (t == null || t.disabled || !t.persistentID.IsValid) continue;
            AddShipSlot(rtPkg, t, isEscort: false, isAssaultTransport: true, airborneConfirmed: true);
        }

        for (int i = 0; i < assaultEscortsScratch.Count; i++)
        {
            Aircraft e = assaultEscortsScratch[i];
            if (e == null || e.disabled || !e.persistentID.IsValid) continue;
            AddShipSlot(rtPkg, e, isEscort: true, isAssaultTransport: false, airborneConfirmed: true);
        }

        assaultTransportsScratch.Clear();
        assaultEscortsScratch.Clear();

        if (rtPkg.Ships.Count == 0)
            return new WarOrderResult(false, "Escorted air assault spawn returned no aircraft");

        packages.Add(rtPkg);
        RefreshRuntimePackageMembers(rtPkg, nowReal);
        UpdateBridgeEntriesForPackage(rtPkg, nowReal);
        model.UpsertAirPackage(rtPkg.Model);

        return new WarOrderResult(true, $"{callsign} ({totalPlanned}x Helo Air Assault + Gunships) inbound");
    }

    private void OnDelayedAssaultShipSpawned(RuntimePackage pkg, Aircraft aircraft, bool isEscort)
    {
        if (pkg == null) return;
        if (pkg.PendingAssaultCount > 0)
            pkg.PendingAssaultCount--;

        if (pkg.Model == null || !packages.Contains(pkg))
            return;

        if (aircraft == null || aircraft.disabled || !aircraft.persistentID.IsValid)
            return;

        AddShipSlot(pkg, aircraft, isEscort: isEscort, isAssaultTransport: !isEscort, airborneConfirmed: true);
        float nowReal = Time.timeSinceLevelLoad;
        RefreshRuntimePackageMembers(pkg, nowReal);
        UpdateBridgeEntriesForPackage(pkg, nowReal);
        if (lastModel != null)
            lastModel.UpsertAirPackage(pkg.Model);
    }

    private bool SpawnPackagePathA(
        RuntimePackage pkg,
        FactionHQ hq,
        Airbase airbase,
        AircraftDefinition primaryDef,
        int primaryCount,
        AircraftDefinition escortDef,
        int escortCount,
        float nowReal)
    {
        if (airbase == null || airbase.disabled) return false;

        Loadout primaryLoadout = PickRoleLoadout(primaryDef, hq, pkg.Shape.Kind, escortRole: false, out float primaryFuel);
        LiveryKey primaryLivery = PickLivery(primaryDef, hq);

        Loadout escortLoadout = null;
        float escortFuel = 1f;
        LiveryKey escortLivery = default;
        if (escortCount > 0 && escortDef != null)
        {
            escortLoadout = PickRoleLoadout(escortDef, hq, pkg.Shape.Kind, escortRole: true, out escortFuel);
            escortLivery = PickLivery(escortDef, hq);
        }

        // Spawn ONLY ship 0 synchronously on frame 0; queue ships 1..N-1 into PendingSpawns so Path A
        // drains 1 ship per step (~0.25-0.5s) instead of hitching a single frame for 45 ms.
        if (!TrySpawnOneFromHangar(pkg, hq, airbase, primaryDef, primaryLoadout, primaryFuel, primaryLivery, isEscort: false, nowReal))
            return false;

        int totalWanted = primaryCount + escortCount;
        for (int i = 1; i < totalWanted; i++)
        {
            bool isEscort = i >= primaryCount;
            AircraftDefinition def = isEscort && escortDef != null ? escortDef : primaryDef;
            Loadout lo = isEscort && escortDef != null ? escortLoadout : primaryLoadout;
            float fuel = isEscort && escortDef != null ? escortFuel : primaryFuel;
            LiveryKey liv = isEscort && escortDef != null ? escortLivery : primaryLivery;

            pkg.PendingSpawns.Add(new PendingSpawn
            {
                Definition = def,
                Loadout = lo,
                FuelLevel = fuel,
                Livery = liv,
                IsEscort = isEscort,
                Retries = 0,
            });
        }

        pkg.NextStaggerAt = nowReal + PathASpawnPacingSeconds;
        return true;
    }

    private bool TrySpawnOneFromHangar(
        RuntimePackage pkg,
        FactionHQ hq,
        Airbase airbase,
        AircraftDefinition def,
        Loadout loadout,
        float fuelLevel,
        LiveryKey livery,
        bool isEscort,
        float nowReal)
    {
        if (airbase == null || airbase.disabled || def == null || !airbase.CanSpawnAircraft(def))
            return false;

        // Path A: Airbase.TrySpawnAircraft -> Hangar.TrySpawnAircraft ALREADY decrements FactionHQ AircraftSupply.
        // Never call hq.ModifyUnitSupply(def, -1) here to avoid double-decrementing!
        lastSpawnFrame = Time.frameCount;
        Airbase.TrySpawnResult res = airbase.TrySpawnAircraft(null, def, livery, loadout, null, fuelLevel);
        if (!res.Allowed)
            return false;

        if (!res.DelayedSpawn && res.Hangar != null)
        {
            Aircraft newlySpawned = FindNewestUnboundHangarAircraft(hq, res.Hangar);
            if (newlySpawned != null)
            {
                AddShipSlot(pkg, newlySpawned, isEscort, isAssaultTransport: false, airborneConfirmed: false);
                return true;
            }
        }

        if (res.Hangar != null)
        {
            pkg.PendingBinds.Add(new PendingHangarBind
            {
                Hangar = res.Hangar,
                Definition = def,
                IsEscort = isEscort,
                ExpiresAt = nowReal + PendingBindTimeoutSeconds,
            });
            return true;
        }

        return false;
    }

    private bool SpawnPackagePathB(
        RuntimePackage pkg,
        FactionHQ hq,
        AircraftDefinition primaryDef,
        int primaryCount,
        AircraftDefinition escortDef,
        int escortCount)
    {
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        if (spawner == null || Datum.origin == null || primaryDef == null || primaryDef.unitPrefab == null)
            return false;

        WarAirShapeSpec spec = pkg.Shape;
        float standoff = spec.IsRotary ? 1400f : 3200f;
        AirStationPolicy.ComputeIngressWaypoint(pkg.HomeX, pkg.HomeZ, pkg.Model.TargetX, pkg.Model.TargetZ, standoff, out float startX, out float startZ);
        float leadGroundY = TerrainProbe.GroundY(new Vec3(startX, 0f, startZ));
        float leadAlt = leadGroundY + MathF.Max(spec.CruiseAltitudeM, spec.IsRotary ? 140f : 1800f);
        var leadPos = new Vec3(startX, leadAlt, startZ);

        float dx = pkg.Model.TargetX - startX;
        float dz = pkg.Model.TargetZ - startZ;
        Vec3 dirH = new Vec3(dx, 0f, dz).Normalized;
        if (dirH.SqrLength < 0.25f) dirH = Vec3.Forward;

        float cruiseSpeed = ComputeCruiseSpeed(primaryDef, spec.IsRotary);
        Vec3 rawLeadVel = dirH * cruiseSpeed;
        Vec3 leadVel = spec.IsRotary
            ? AirStart.RotaryVelocity(rawLeadVel, cruiseSpeed)
            : AirStart.Velocity(rawLeadVel, ComputeMinAirspeed(primaryDef));
        Quaternion rot = Quaternion.LookRotation((spec.IsRotary ? AirStart.Heading(leadVel) : AirStart.Direction(leadVel)).ToUnity(), Vector3.up);

        Loadout primaryLoadout = PickRoleLoadout(primaryDef, hq, spec.Kind, escortRole: false, out float primaryFuel);
        LiveryKey primaryLivery = PickLivery(primaryDef, hq);

        Loadout escortLoadout = null;
        float escortFuel = 1f;
        LiveryKey escortLivery = default;
        if (escortCount > 0 && escortDef != null)
        {
            escortLoadout = PickRoleLoadout(escortDef, hq, spec.Kind, escortRole: true, out escortFuel);
            escortLivery = PickLivery(escortDef, hq);
        }

        // Spawn ship 0 (package leader) synchronously on frame 0; queue wingmen 1..N-1
        // to drain 1 ship per Update() frame so 4/6-ship launches never cause a single-frame hitch.
        Vec3 leadShipVel = spec.IsRotary
            ? AirStart.RotaryVelocity(leadVel, ComputeCruiseSpeed(primaryDef, isRotary: true))
            : AirStart.Velocity(leadVel, ComputeMinAirspeed(primaryDef));

        lastSpawnFrame = Time.frameCount;
        Aircraft leader = spawner.SpawnAircraft(
            null,
            primaryDef.unitPrefab,
            primaryLoadout,
            primaryFuel,
            primaryLivery,
            leadPos.ToGlobal(),
            rot,
            leadShipVel.ToUnity(),
            null,
            hq,
            $"BS_WAR_AIR_{pkg.Model.Id}_1",
            1f,
            0.7f);

        if (leader == null || leader.disabled || !leader.persistentID.IsValid)
            return false;

        if (primaryLoadout == null && leader.weaponManager != null && pkg.HomeAirbase != null)
            leader.Networkloadout = leader.weaponManager.SelectAIAircraftWeapons(pkg.HomeAirbase);

        // Path B airborne spawn MUST consume FactionHQ AircraftSupply directly.
        if (hq.GetUnitSupply(primaryDef) > 0)
            hq.ModifyUnitSupply(primaryDef, -1);

        AddShipSlot(pkg, leader, isEscort: false, isAssaultTransport: false, airborneConfirmed: true);

        int totalWanted = primaryCount + escortCount;
        for (int i = 1; i < totalWanted; i++)
        {
            bool isEscort = i >= primaryCount;
            AircraftDefinition def = isEscort && escortDef != null ? escortDef : primaryDef;
            if (def == null || def.unitPrefab == null) continue;
            Loadout lo = isEscort && escortDef != null ? escortLoadout : primaryLoadout;
            float fuel = isEscort && escortDef != null ? escortFuel : primaryFuel;
            LiveryKey liv = isEscort && escortDef != null ? escortLivery : primaryLivery;

            pendingAirborneSpawns.Enqueue(new PendingAirborneSpawn
            {
                Package = pkg,
                Definition = def,
                Loadout = lo,
                FuelLevel = fuel,
                Livery = liv,
                IsEscort = isEscort,
                SlotIndex = i,
                FallbackLeadPos = leadPos,
                FallbackLeadVel = leadVel,
            });
            pkg.PendingAirborneCount++;
        }

        pkg.Model.Phase = WarAirPhase.Ingress;
        return true;
    }

    private void StepOnePendingAirborneSpawn()
    {
        if (pendingAirborneSpawns.Count == 0)
            return;

        PendingAirborneSpawn item = pendingAirborneSpawns.Dequeue();
        RuntimePackage pkg = item.Package;
        if (pkg != null && pkg.PendingAirborneCount > 0)
            pkg.PendingAirborneCount--;

        if (pkg == null || pkg.Model == null || pkg.OwnerHq == null || !packages.Contains(pkg))
            return;

        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        if (spawner == null || Datum.origin == null || item.Definition == null || item.Definition.unitPrefab == null)
            return;

        Vec3 leadPos = item.FallbackLeadPos;
        Vec3 leadVel = item.FallbackLeadVel;
        if (pkg.Ships.Count > 0 && pkg.Ships[0].Aircraft != null && !pkg.Ships[0].Aircraft.disabled)
        {
            Aircraft lead = pkg.Ships[0].Aircraft;
            leadPos = lead.GlobalPosition().ToVec3();
            Rigidbody rb = lead.CockpitRB();
            leadVel = rb != null
                ? rb.linearVelocity.ToVec3()
                : lead.transform.forward.ToVec3() * ComputeCruiseSpeed(item.Definition, pkg.Shape.IsRotary);
        }

        int slotIndex = Math.Max(1, item.SlotIndex);
        WarAirDoctrine.ResolveSlotForShip(formationCatalog, pkg.Shape, slotIndex, out SlotDef slot, out _, out _);
        Vec3 probe = pkg.Shape.IsRotary
            ? AirStart.RotaryPosition(leadPos, leadVel, slot.Right, slotIndex - 1, 0f)
            : AirStart.Position(leadPos, leadVel, slot.Right, slotIndex - 1, 0f);
        float groundY = TerrainProbe.GroundY(probe);
        Vec3 spawnPos = pkg.Shape.IsRotary
            ? AirStart.RotaryPosition(leadPos, leadVel, slot.Right, slotIndex - 1, groundY)
            : AirStart.Position(leadPos, leadVel, slot.Right, slotIndex - 1, groundY);
        Vec3 shipVel = pkg.Shape.IsRotary
            ? AirStart.RotaryVelocity(leadVel, ComputeCruiseSpeed(item.Definition, isRotary: true))
            : AirStart.Velocity(leadVel, ComputeMinAirspeed(item.Definition));
        Quaternion rot = Quaternion.LookRotation((pkg.Shape.IsRotary ? AirStart.Heading(shipVel) : AirStart.Direction(shipVel)).ToUnity(), Vector3.up);

        lastSpawnFrame = Time.frameCount;
        Aircraft aircraft = spawner.SpawnAircraft(
            null,
            item.Definition.unitPrefab,
            item.Loadout,
            item.FuelLevel,
            item.Livery,
            spawnPos.ToGlobal(),
            rot,
            shipVel.ToUnity(),
            null,
            pkg.OwnerHq,
            $"BS_WAR_AIR_{pkg.Model.Id}_{slotIndex + 1}",
            1f,
            0.7f);

        if (aircraft == null || aircraft.disabled || !aircraft.persistentID.IsValid)
            return;

        if (item.Loadout == null && aircraft.weaponManager != null && pkg.HomeAirbase != null)
            aircraft.Networkloadout = aircraft.weaponManager.SelectAIAircraftWeapons(pkg.HomeAirbase);

        // Path B airborne spawn MUST consume FactionHQ AircraftSupply directly.
        if (pkg.OwnerHq.GetUnitSupply(item.Definition) > 0)
            pkg.OwnerHq.ModifyUnitSupply(item.Definition, -1);

        AddShipSlot(pkg, aircraft, item.IsEscort, isAssaultTransport: false, airborneConfirmed: true);

        float nowReal = Time.timeSinceLevelLoad;
        RefreshRuntimePackageMembers(pkg, nowReal);
        UpdateBridgeEntriesForPackage(pkg, nowReal);
        if (lastModel != null)
            lastModel.UpsertAirPackage(pkg.Model);
    }

    private void StepActivePackagesFast(float nowReal)
    {
        liveBridgeIdsScratch.Clear();

        for (int i = packages.Count - 1; i >= 0; i--)
        {
            RuntimePackage pkg = packages[i];
            if (pkg == null || pkg.Model == null)
            {
                packages.RemoveAt(i);
                continue;
            }

            // 1. Adopt delayed carrier/hangar spawns & step staggered launches.
            ResolvePendingBinds(pkg, nowReal);
            StepStaggeredSpawns(pkg, nowReal);

            // 2. Leader failover, player/Wing/UnitControl detach, live position update.
            RefreshRuntimePackageMembers(pkg, nowReal);

            if (pkg.Ships.Count == 0 && pkg.PendingSpawns.Count == 0 && pkg.PendingBinds.Count == 0 &&
                pkg.PendingAirborneCount == 0 && pkg.PendingAssaultCount == 0)
            {
                int deadId = pkg.Model.Id;
                packages.RemoveAt(i);
                if (lastModel != null) lastModel.RemoveAirPackage(deadId);
                continue;
            }

            // 3. TargetAllocator spread every 2.5s when near target area.
            if (nowReal >= pkg.NextTargetAllocAt && pkg.Model.Phase != WarAirPhase.Launching && pkg.Model.Phase != WarAirPhase.Rtb)
            {
                pkg.NextTargetAllocAt = nowReal + TargetAllocIntervalSeconds;
                RunTargetAllocation(pkg, nowReal, TargetAllocIntervalSeconds);
            }

            // 4. Write formation slot poses & modes to AirLobotomyBridge.
            UpdateBridgeEntriesForPackage(pkg, nowReal);
        }

        AirLobotomyBridge.PruneMissing(liveBridgeIdsScratch);
    }

    private void SyncPackagesWithModel(WarModel model, float gameTime, float nowReal, WarSideMap sideMap)
    {
        liveBridgeIdsScratch.Clear();

        for (int i = packages.Count - 1; i >= 0; i--)
        {
            RuntimePackage pkg = packages[i];
            if (pkg == null || pkg.Model == null)
            {
                packages.RemoveAt(i);
                continue;
            }

            ResolvePendingBinds(pkg, nowReal);
            StepStaggeredSpawns(pkg, nowReal);
            RefreshRuntimePackageMembers(pkg, nowReal);

            if (pkg.Ships.Count == 0 && pkg.PendingSpawns.Count == 0 && pkg.PendingBinds.Count == 0 &&
                pkg.PendingAirborneCount == 0 && pkg.PendingAssaultCount == 0)
            {
                int deadId = pkg.Model.Id;
                packages.RemoveAt(i);
                model.RemoveAirPackage(deadId);
                continue;
            }

            EvaluatePackagePhaseAndRtb(pkg, gameTime, nowReal);
            UpdatePackageSpottedMask(pkg, sideMap);
            UpdateBridgeEntriesForPackage(pkg, nowReal);
            model.UpsertAirPackage(pkg.Model);
        }

        AirLobotomyBridge.PruneMissing(liveBridgeIdsScratch);
    }

    private void ResolvePendingBinds(RuntimePackage pkg, float nowReal)
    {
        if (pkg.PendingBinds.Count == 0 || pkg.OwnerHq == null) return;

        for (int i = pkg.PendingBinds.Count - 1; i >= 0; i--)
        {
            PendingHangarBind bind = pkg.PendingBinds[i];
            if (nowReal >= bind.ExpiresAt || bind.Hangar == null)
            {
                pkg.PendingBinds.RemoveAt(i);
                continue;
            }

            Aircraft found = FindNewestUnboundHangarAircraft(pkg.OwnerHq, bind.Hangar);
            if (found != null)
            {
                AddShipSlot(pkg, found, bind.IsEscort, isAssaultTransport: false, airborneConfirmed: false);
                pkg.PendingBinds.RemoveAt(i);
            }
        }
    }

    private void StepStaggeredSpawns(RuntimePackage pkg, float nowReal)
    {
        if (pkg.PendingSpawns.Count == 0 || nowReal < pkg.NextStaggerAt || pkg.OwnerHq == null || SpawnedThisFrame)
            return;

        // Drain at most 1 Path A hangar spawn per step (FIFO so primary ships precede escorts)
        // to eliminate multi-aircraft spawn frame spikes.
        while (pkg.PendingSpawns.Count > 0)
        {
            PendingSpawn ps = pkg.PendingSpawns[0];
            if (ps.Definition == null || ps.Definition.unitPrefab == null || pkg.OwnerHq.GetUnitSupply(ps.Definition) <= 0)
            {
                pkg.PendingSpawns.RemoveAt(0);
                continue;
            }

            if (pkg.HomeAirbase != null && !pkg.HomeAirbase.disabled &&
                TrySpawnOneFromHangar(pkg, pkg.OwnerHq, pkg.HomeAirbase, ps.Definition, ps.Loadout, ps.FuelLevel, ps.Livery, ps.IsEscort, nowReal))
            {
                pkg.PendingSpawns.RemoveAt(0);
                pkg.NextStaggerAt = nowReal + PathASpawnPacingSeconds;
                return;
            }

            ps.Retries++;
            if (ps.Retries >= 3)
            {
                // Fallback to 1-per-frame airborne Path B rejoin queue if runway/hangar stays blocked.
                if (AllowAirborneIngressSpawn)
                    EnqueueAirborneRejoinShip(pkg, ps);
                pkg.PendingSpawns.RemoveAt(0);
                pkg.NextStaggerAt = nowReal + PathASpawnPacingSeconds;
                return;
            }

            pkg.PendingSpawns[0] = ps;
            pkg.NextStaggerAt = nowReal + HangarStaggerSeconds;
            return;
        }
    }

    private void EnqueueAirborneRejoinShip(RuntimePackage pkg, in PendingSpawn ps)
    {
        if (pkg == null || pkg.OwnerHq == null || ps.Definition == null || ps.Definition.unitPrefab == null)
            return;

        float groundY = TerrainProbe.GroundY(new Vec3(pkg.HomeX, 0f, pkg.HomeZ));
        Vec3 fallbackPos = new Vec3(pkg.HomeX, groundY + pkg.Shape.CruiseAltitudeM, pkg.HomeZ);
        Vec3 dir = new Vec3(pkg.Model.TargetX - pkg.HomeX, 0f, pkg.Model.TargetZ - pkg.HomeZ).Normalized;
        if (dir.SqrLength < 0.25f) dir = Vec3.Forward;
        Vec3 fallbackVel = dir * ComputeCruiseSpeed(ps.Definition, pkg.Shape.IsRotary);

        pendingAirborneSpawns.Enqueue(new PendingAirborneSpawn
        {
            Package = pkg,
            Definition = ps.Definition,
            Loadout = ps.Loadout,
            FuelLevel = ps.FuelLevel,
            Livery = ps.Livery,
            IsEscort = ps.IsEscort,
            SlotIndex = Math.Max(1, pkg.Ships.Count + pkg.PendingAirborneCount),
            FallbackLeadPos = fallbackPos,
            FallbackLeadVel = fallbackVel,
        });
        pkg.PendingAirborneCount++;
    }

    private void RefreshRuntimePackageMembers(RuntimePackage pkg, float nowReal)
    {
        for (int i = pkg.Ships.Count - 1; i >= 0; i--)
        {
            ShipSlot slot = pkg.Ships[i];
            Aircraft a = slot.Aircraft;
            bool possessed = slot.Id.IsValid && UnitControlState.IsUnitPossessed(slot.Id);
            if (possessed || IsExcludedAircraft(a) || (pkg.OwnerHq != null && a.NetworkHQ != pkg.OwnerHq))
            {
                if (slot.Id.IsValid)
                {
                    AirLobotomyBridge.Release(slot.Id);
                    packageByUnit.Remove(slot.Id);
                }
                if (possessed && a != null && !a.disabled && a.simplePhysics)
                    a.SetPhysicsMode(false).Forget();
                pkg.Ships.RemoveAt(i);
                continue;
            }

            // Release landed RTB ships cleanly back to vanilla airbase recovery.
            bool shipRtb = pkg.Model.Phase == WarAirPhase.Rtb ||
                (AirLobotomyBridge.TryGet(slot.Id, out AirUnitLobotomyEntry rtbEntry) &&
                 rtbEntry.Mode == AirWingmanMode.Rtb);
            if (shipRtb && !slot.IsAssaultTransport &&
                a.IsLanded() && a.speed < 5f && nowReal - pkg.CreatedAtRealtime > 40f)
            {
                AirLobotomyBridge.Release(slot.Id);
                packageByUnit.Remove(slot.Id);
                pkg.Ships.RemoveAt(i);
                continue;
            }

            if (!slot.AirborneConfirmed && IsAirborneAboveFloor(a))
            {
                slot.AirborneConfirmed = true;
                pkg.Ships[i] = slot;
            }
        }

        // Update WarAirPackage fields & leader failover.
        WarAirPackage m = pkg.Model;
        m.AliveCount = pkg.Ships.Count;
        if (pkg.Ships.Count == 0)
        {
            m.LeaderUnitId = 0;
            m.UnitIds = Array.Empty<int>();
            return;
        }

        // Ships[0] is always the promoted live leader.
        Aircraft lead = pkg.Ships[0].Aircraft;
        m.LeaderUnitId = unchecked((int)lead.persistentID.Id);

        unitIdScratch.Clear();
        for (int i = 0; i < pkg.Ships.Count; i++)
            unitIdScratch.Add(unchecked((int)pkg.Ships[i].Id.Id));

        if (m.UnitIds == null || m.UnitIds.Length != unitIdScratch.Count)
        {
            m.UnitIds = unitIdScratch.ToArray();
        }
        else
        {
            for (int i = 0; i < unitIdScratch.Count; i++)
                m.UnitIds[i] = unitIdScratch[i];
        }

        GlobalPosition lp = lead.GlobalPosition();
        if (float.IsFinite(lp.x) && float.IsFinite(lp.z))
        {
            m.X = lp.x;
            m.Z = lp.z;
        }
        Rigidbody leadRb = lead.CockpitRB();
        Vector3 vel = leadRb != null ? leadRb.linearVelocity : lead.transform.forward;
        Vec3 vh = vel.ToVec3().Horizontal;
        if (vh.SqrLength > 1f)
            m.HeadingDeg = Vec3.HeadingDeg(vh);
        else
            m.HeadingDeg = Vec3.HeadingDeg(lead.transform.forward.ToVec3());
    }

    private void EvaluatePackagePhaseAndRtb(RuntimePackage pkg, float gameTime, float nowReal)
    {
        if (pkg.Ships.Count == 0) return;

        WarAirPackage m = pkg.Model;
        WarAirPhase prevPhase = m.Phase;
        float distToTarget = Scalar.Distance2D(m.X, m.Z, m.TargetX, m.TargetZ);
        float elapsedReal = nowReal - pkg.CreatedAtRealtime;

        bool allAirborne = true;
        bool anyAirborne = false;
        bool anyEngaging = false;
        bool allCombatWinchester = true;
        bool anyCombatShip = false;
        bool leadBingo = false;
        bool escortsBingo = false;
        bool allInFormation = true;
        int activeTransportCount = 0;
        int activeInsertingTransports = 0;
        AirAssaultController assaultCtrl = pkg.Shape.Kind == WarAirPackageKind.HeloAirAssault
            ? AirAssaultController.Instance
            : null;

        for (int i = 0; i < pkg.Ships.Count; i++)
        {
            ShipSlot s = pkg.Ships[i];
            Aircraft a = s.Aircraft;
            if (s.AirborneConfirmed) anyAirborne = true;
            else allAirborne = false;

            if (s.IsAssaultTransport)
            {
                activeTransportCount++;
                if (assaultCtrl != null && assaultCtrl.IsWarAssaultTransportInserting(a))
                    activeInsertingTransports++;
            }
            else
            {
                anyCombatShip = true;
                if (elapsedReal < MinSortieAgeForWinchesterS || HasCombatAmmo(a))
                    allCombatWinchester = false;

                if (elapsedReal >= MinSortieAgeForWinchesterS && a.GetFuelLevel() < WarAirDoctrine.BingoFuelRatio)
                {
                    if (i == 0) leadBingo = true;
                    if (s.IsEscort) escortsBingo = true;
                }
            }

            if (AirLobotomyBridge.TryGet(s.Id, out AirUnitLobotomyEntry entry))
            {
                if (entry.Mode == AirWingmanMode.Engaging) anyEngaging = true;
                if (i > 0 && !s.IsAssaultTransport)
                {
                    GlobalPosition pos = a.GlobalPosition();
                    float gap = Scalar.Distance2D(pos.x, pos.z, entry.SlotWorldPos.x, entry.SlotWorldPos.z);
                    if (gap > FormationInSlotToleranceM) allInFormation = false;
                }
            }
        }

        bool missionExpired = m.MissionDeadlineGameTime > 0f && gameTime >= m.MissionDeadlineGameTime;
        bool shouldRtb;
        if (pkg.Shape.Kind == WarAirPackageKind.HeloAirAssault)
        {
            bool allTransportsDone = activeInsertingTransports == 0 && pkg.PendingAssaultCount == 0 && elapsedReal >= 5f;
            shouldRtb = m.Phase == WarAirPhase.Rtb ||
                WarAirDoctrine.ShouldAssaultPackageRtb(
                    pkg.HadAssaultTransports,
                    activeTransportCount,
                    allTransportsDone,
                    missionExpired,
                    anyCombatShip && allCombatWinchester,
                    escortsBingo);
        }
        else
        {
            shouldRtb = m.Phase == WarAirPhase.Rtb ||
                missionExpired ||
                leadBingo ||
                (anyCombatShip && allCombatWinchester);
        }

        bool anyTargetInArea = false;
        if (pkg.OwnerHq != null && distToTarget <= pkg.Shape.TargetScanRangeM)
            anyTargetInArea = HasTrackedHostileNear(pkg.OwnerHq, m.TargetX, m.TargetZ, pkg.Shape.EngageZoneRadiusM * 1.4f, pkg.Shape.Kind);

        bool hasPending = pkg.PendingSpawns.Count > 0 || pkg.PendingBinds.Count > 0 ||
            pkg.PendingAirborneCount > 0 || pkg.PendingAssaultCount > 0;

        WarAirPhase nextPhase = WarAirDoctrine.StepPackagePhase(
            m.Phase,
            allAirborne,
            hasPending,
            distToTarget,
            pkg.Shape.EngageZoneRadiusM,
            anyEngaging,
            anyTargetInArea,
            shouldRtb,
            allInFormation,
            elapsedReal,
            anyAirborneAboveFloor: anyAirborne);

        m.Phase = nextPhase;

        // If Launching timed out at 45s with >=1 airborne ship, drop still-grounded stragglers & blocked
        // hangar queues so the airborne element proceeds cleanly on Ingress without stalling forever.
        if (prevPhase == WarAirPhase.Launching && nextPhase == WarAirPhase.Ingress &&
            elapsedReal >= WarAirDoctrine.LaunchingTimeoutSeconds)
        {
            pkg.PendingSpawns.Clear();
            pkg.PendingBinds.Clear();
            bool droppedStraggler = false;
            for (int i = pkg.Ships.Count - 1; i >= 0; i--)
            {
                ShipSlot s = pkg.Ships[i];
                if (!s.AirborneConfirmed && !s.IsAssaultTransport)
                {
                    if (s.Id.IsValid)
                    {
                        AirLobotomyBridge.Release(s.Id);
                        packageByUnit.Remove(s.Id);
                    }
                    pkg.Ships.RemoveAt(i);
                    droppedStraggler = true;
                }
            }
            if (droppedStraggler)
                RefreshRuntimePackageMembers(pkg, nowReal);
        }

        if (nextPhase == WarAirPhase.Rtb)
        {
            CommandShipsRtb(pkg, allShips: true);
        }
        else
        {
            // Also honor per-ship bingo-fuel RTB flagged by AirLobotomyPatches.On5s.
            CommandShipsRtb(pkg, allShips: false);
        }
    }

    private void RunTargetAllocation(RuntimePackage pkg, float nowReal, float dt)
    {
        if (pkg.Ships.Count == 0 || pkg.OwnerHq == null) return;

        WarAirPackage m = pkg.Model;
        float distLeadToTarget = Scalar.Distance2D(m.X, m.Z, m.TargetX, m.TargetZ);
        if (distLeadToTarget > pkg.Shape.TargetScanRangeM && m.Phase != WarAirPhase.Engaging)
            return;

        // 1. Collect up to 16 HQ-tracked enemy units near target area / package lead.
        targetCandScratch.Clear();
        targetUnitScratch.Clear();
        Dictionary<PersistentID, TrackingInfo> db = pkg.OwnerHq.trackingDatabase;
        if (db == null || db.Count == 0) return;

        float searchRad = pkg.Shape.TargetScanRangeM;
        float searchRadSq = searchRad * searchRad;

        foreach (KeyValuePair<PersistentID, TrackingInfo> kv in db)
        {
            if (targetCandScratch.Count >= TargetAllocator.MaxTargets) break;
            TrackingInfo ti = kv.Value;
            if (ti == null || !ti.TryGetUnit(out Unit u) || u == null || u.disabled || u.NetworkHQ == pkg.OwnerHq)
                continue;
            if (u is Missile) continue;

            GlobalPosition up = ti.lastKnownPosition;
            if (!float.IsFinite(up.x) || !float.IsFinite(up.z)) continue;

            float dLeadSq = Scalar.Distance2DSquared(up.x, up.z, m.X, m.Z);
            float dTgtSq = Scalar.Distance2DSquared(up.x, up.z, m.TargetX, m.TargetZ);
            if (dLeadSq > searchRadSq && dTgtSq > searchRadSq) continue;

            bool isAir = u is Aircraft;
            bool isShip = u is Ship;
            bool isRadarOrSam = u.HasRadarEmission() || (u.definition != null && (u.definition.typeIdentity.radar >= 0.4f || u.definition.roleIdentity.antiAir >= 0.45f));
            bool isGround = u is GroundVehicle || u is Building;
            float threat = u.definition != null ? u.definition.roleIdentity.antiAir + u.definition.typeIdentity.strategic : 0.2f;

            // Quick role pre-filter so CAP slots don't fill with trucks and CAS slots don't fill with distant fighters.
            if (pkg.Shape.Kind == WarAirPackageKind.CapSweep && !isAir) continue;
            if ((pkg.Shape.Kind == WarAirPackageKind.CasStrike || pkg.Shape.Kind == WarAirPackageKind.HeloAttack) &&
                !pkg.Shape.HasSplitEscort && isAir)
                continue;

            targetUnitScratch.Add(u);
            targetCandScratch.Add(new WarAirTargetCandidate(
                unchecked((int)u.persistentID.Id),
                up.x, up.y, up.z,
                isAir, isRadarOrSam, isGround, isShip, threat, alive: true));
        }

        if (targetCandScratch.Count == 0)
            return;

        // 2. Build ship queries for alive non-transport combat ships.
        shipQueryScratch.Clear();
        for (int i = 0; i < pkg.Ships.Count && shipQueryScratch.Count < 6; i++)
        {
            ShipSlot s = pkg.Ships[i];
            if (s.IsAssaultTransport || s.Aircraft == null || s.Aircraft.disabled) continue;
            GlobalPosition sp = s.Aircraft.GlobalPosition();
            AircraftDefinition def = s.Aircraft.definition;
            bool canAir = def != null && def.roleIdentity.antiAir >= 0.25f;
            bool canGround = def == null || def.roleIdentity.antiSurface >= 0.20f || !canAir;
            bool canRadar = def != null && (def.roleIdentity.antiRadar >= 0.20f || def.roleIdentity.antiSurface >= 0.25f);
            shipQueryScratch.Add(new WarAirShipQuery(
                unchecked((int)s.Id.Id),
                sp.x, sp.y, sp.z,
                s.MaxWeaponRangeM,
                s.IsEscort,
                canAir,
                canGround,
                canRadar));
        }

        if (shipQueryScratch.Count == 0) return;

        WarAirDoctrine.PlanTargetSpread(
            pkg.Shape.Kind,
            shipQueryScratch,
            targetCandScratch,
            pkg.AllocCurrentIds,
            pkg.AllocLostTimers,
            dt,
            pkg.AllocResultIds);

        // 3. Apply spread targets to AirLobotomyBridge and wake wingmen within 1.15x weapon range.
        int queryIdx = 0;
        for (int i = 0; i < pkg.Ships.Count && queryIdx < shipQueryScratch.Count; i++)
        {
            ShipSlot s = pkg.Ships[i];
            if (s.IsAssaultTransport || s.Aircraft == null || s.Aircraft.disabled) continue;

            int assignedIntId = pkg.AllocResultIds[queryIdx];
            pkg.AllocCurrentIds[queryIdx] = assignedIntId;
            queryIdx++;

            Unit targetUnit = FindTargetByIntId(targetUnitScratch, assignedIntId);
            PersistentID assignedPid = targetUnit != null ? targetUnit.persistentID : PersistentID.None;

            bool hasMissileWarn = HasMissileAlert(s.Aircraft);
            float distToAssigned = targetUnit != null
                ? FastMath.Distance(s.Aircraft.GlobalPosition(), targetUnit.GlobalPosition())
                : float.PositiveInfinity;

            if (i == 0)
            {
                // PackageLead: push spread target if idle so lead also cooperates with flight spread.
                if (targetUnit != null)
                    PushTargetToCombatState(s.Aircraft, pkg.OwnerHq, targetUnit, onlyIfIdle: true);
                continue;
            }

            if (!s.AirborneConfirmed) continue;

            bool alreadyEngaging = AirLobotomyBridge.TryGet(s.Id, out AirUnitLobotomyEntry existing) &&
                existing.Mode == AirWingmanMode.Engaging;
            float wakeUntil = alreadyEngaging ? existing.WakeUntilTime : 0f;

            bool shouldEngage = WarAirDoctrine.ShouldWakeWingmanToEngage(
                hasMissileWarn,
                targetUnit != null && !targetUnit.disabled,
                distToAssigned,
                s.MaxWeaponRangeM,
                pkg.Shape.IsRotary,
                alreadyEngaging,
                nowReal,
                wakeUntil);

            if (shouldEngage)
            {
                AirLobotomyBridge.WakeToEngage(s.Id, WarAirDoctrine.WingmanWakeHoldSeconds, nowReal, assignedPid);
                if (targetUnit != null)
                    PushTargetToCombatState(s.Aircraft, pkg.OwnerHq, targetUnit, onlyIfIdle: false);
            }
            else if (alreadyEngaging && nowReal >= wakeUntil && !hasMissileWarn)
            {
                // Keep HeloAirAssault escort gunships awake in LZ orbit while covering an active drop.
                if (pkg.Shape.Kind == WarAirPackageKind.HeloAirAssault && s.IsEscort && IsAssaultPackageCoveringLz(pkg))
                    continue;
                existing.Mode = AirWingmanMode.LobotomizedFollow;
                existing.AssignedTargetId = assignedPid;
                AirLobotomyBridge.SetEntry(s.Id, existing);
            }
        }
    }

    private void UpdateBridgeEntriesForPackage(RuntimePackage pkg, float nowReal)
    {
        if (pkg.Ships.Count == 0) return;

        ShipSlot leadSlot = pkg.Ships[0];
        Aircraft lead = leadSlot.Aircraft;
        if (lead == null || lead.disabled) return;

        Vec3 leadPos = lead.GlobalPosition().ToVec3();
        Rigidbody leadRb = lead.CockpitRB();
        Vec3 leadVel = leadRb != null ? leadRb.linearVelocity.ToVec3() : lead.transform.forward.ToVec3() * ComputeCruiseSpeed(lead.definition, pkg.Shape.IsRotary);
        Vec3 leadFwd = lead.transform.forward.ToVec3();
        float leadBankDeg = ComputeBankDeg(lead);
        bool packageRtb = pkg.Model.Phase == WarAirPhase.Rtb;
        bool assaultCoveringLz = pkg.Shape.Kind == WarAirPackageKind.HeloAirAssault &&
            !packageRtb && IsAssaultPackageCoveringLz(pkg);

        for (int i = 0; i < pkg.Ships.Count; i++)
        {
            ShipSlot s = pkg.Ships[i];
            Aircraft a = s.Aircraft;
            if (a == null || a.disabled || !s.Id.IsValid) continue;

            // Assault transports are driven by AirAssaultController's WarAssaultPilotState, never lobotomized.
            if (s.IsAssaultTransport)
                continue;

            bool hasPrev = AirLobotomyBridge.TryGet(s.Id, out AirUnitLobotomyEntry entry);
            entry.PackageId = pkg.Model.Id;
            entry.IsRotary = pkg.Shape.IsRotary;
            entry.LeaderId = leadSlot.Id;

            if (i == 0)
            {
                entry.Mode = packageRtb ? AirWingmanMode.Rtb : AirWingmanMode.PackageLead;
                entry.SlotWorldPos = leadPos.ToUnity();
                entry.SlotVelocity = leadVel.ToUnity();
                entry.SlotUpdatedAt = nowReal;
                entry.TargetAltitudeM = pkg.Model.AltitudeM;
                AirLobotomyBridge.SetEntry(s.Id, entry);
                liveBridgeIdsScratch.Add(s.Id);
                continue;
            }

            // Wingmen still taking off from airbase stay completely in native taxi/takeoff until > 60m AGL.
            if (!s.AirborneConfirmed)
                continue;

            bool missileWarn = HasMissileAlert(a);
            if (missileWarn)
            {
                entry.Mode = AirWingmanMode.Engaging;
                entry.WakeUntilTime = MathF.Max(entry.WakeUntilTime, nowReal + WarAirDoctrine.WingmanWakeHoldSeconds);
            }
            else if (packageRtb || (hasPrev && entry.Mode == AirWingmanMode.Rtb))
            {
                entry.Mode = AirWingmanMode.Rtb;
            }
            else if (assaultCoveringLz && s.IsEscort)
            {
                // Wake escort gunships out of LobotomizedFollow into Engaging/overhead LZ orbit when
                // within 3 km of the LZ or while transports slow to hover/land.
                entry.Mode = AirWingmanMode.Engaging;
                entry.WakeUntilTime = MathF.Max(entry.WakeUntilTime, nowReal + 8f);
            }
            else if (hasPrev && entry.Mode == AirWingmanMode.Engaging)
            {
                if (nowReal >= entry.WakeUntilTime && !HasLiveAssignedTarget(entry.AssignedTargetId))
                    entry.Mode = AirWingmanMode.LobotomizedFollow;
            }
            else
            {
                entry.Mode = AirWingmanMode.LobotomizedFollow;
            }

            WarAirDoctrine.ComputeFormationSlotPose(
                formationCatalog,
                pkg.Shape,
                i,
                leadPos,
                leadVel,
                leadFwd,
                leadBankDeg,
                groundY: 0f,
                out Vec3 probePos,
                out _,
                out _);

            float slotGroundY = TerrainProbe.GroundY(probePos);
            WarAirDoctrine.ComputeFormationSlotPose(
                formationCatalog,
                pkg.Shape,
                i,
                leadPos,
                leadVel,
                leadFwd,
                leadBankDeg,
                slotGroundY,
                out Vec3 slotPos,
                out Vec3 slotVel,
                out float targetAltM);

            entry.SlotWorldPos = slotPos.ToUnity();
            entry.SlotVelocity = slotVel.ToUnity();
            entry.SlotUpdatedAt = nowReal;
            entry.TargetAltitudeM = targetAltM;

            AirLobotomyBridge.SetEntry(s.Id, entry);
            liveBridgeIdsScratch.Add(s.Id);
        }
    }

    private static bool TryGetAssaultEscortIndex(RuntimePackage pkg, PersistentID shipId, out int escortIndex)
    {
        escortIndex = 0;
        int seen = 0;
        for (int i = 0; i < pkg.Ships.Count; i++)
        {
            ShipSlot s = pkg.Ships[i];
            if (s.IsAssaultTransport) continue;
            if (s.Id == shipId)
            {
                escortIndex = seen;
                return true;
            }
            seen++;
        }
        return false;
    }

    private static bool IsAssaultPackageCoveringLz(RuntimePackage pkg)
    {
        if (pkg == null || pkg.Model == null || pkg.Ships.Count == 0)
            return false;

        WarAirPackage m = pkg.Model;
        for (int i = 0; i < pkg.Ships.Count; i++)
        {
            ShipSlot s = pkg.Ships[i];
            if (!s.IsAssaultTransport || s.Aircraft == null || s.Aircraft.disabled) continue;
            GlobalPosition pos = s.Aircraft.GlobalPosition();
            float distToLz = Scalar.Distance2D(pos.x, pos.z, m.TargetX, m.TargetZ);
            bool landedOrHover = s.Aircraft.IsLanded() || s.Aircraft.radarAlt <= 55f;
            if (WarAirDoctrine.ShouldAssaultEscortCoverLz(distToLz, s.Aircraft.speed, landedOrHover))
                return true;
        }

        float leadDist = Scalar.Distance2D(m.X, m.Z, m.TargetX, m.TargetZ);
        return WarAirDoctrine.ShouldAssaultEscortCoverLz(leadDist, float.PositiveInfinity, transportLandedOrHovering: false);
    }

    private void CommandShipsRtb(RuntimePackage pkg, bool allShips)
    {
        if (pkg.OwnerHq == null) return;

        for (int i = 0; i < pkg.Ships.Count; i++)
        {
            ShipSlot s = pkg.Ships[i];
            if (s.IsAssaultTransport) continue;
            if (!allShips && !(AirLobotomyBridge.TryGet(s.Id, out AirUnitLobotomyEntry bridgeEntry) && bridgeEntry.Mode == AirWingmanMode.Rtb))
                continue;
            Aircraft a = s.Aircraft;
            if (a == null || a.disabled || a.pilots == null || a.pilots.Length == 0) continue;
            Pilot p = a.pilots[0];
            if (p == null || p.dead || p.playerControlled) continue;

            if (p.currentState is AIPilotCombatModes)
            {
                AircraftParameters ap = a.GetAircraftParameters();
                if (ap == null || a.definition == null) continue;
                var query = new RunwayQuery
                {
                    RunwayType = RunwayQueryType.Landing,
                    MinSize = ap.verticalLanding ? a.definition.length : ap.takeoffDistance,
                    LandingSpeed = ap.verticalLanding ? 0f : ap.takeoffSpeed,
                    TailHook = a.weaponManager != null && a.weaponManager.HasTailHook(),
                };
                Airbase landingBase = pkg.OwnerHq.GetNearestAirbase(a.transform.position, query);
                if (landingBase != null && landingBase.center != null &&
                    FastMath.InRange(a.transform.position, landingBase.center.position, RtbJetLandingSwitchDistM))
                {
                    if (p.AILandingState == null) p.AILandingState = new AIPilotLandingState();
                    p.SwitchState(p.AILandingState);
                }
            }
            else if (p.currentState is AIHeloCombatState)
            {
                var query = new RunwayQuery
                {
                    RunwayType = RunwayQueryType.Vertical,
                    MinSize = a.maxRadius,
                };
                if (pkg.OwnerHq.TryGetNearestAirbase(a.transform.position, out Airbase landingBase, query) &&
                    landingBase != null && landingBase.center != null &&
                    FastMath.InRange(a.transform.position, landingBase.center.position, RtbHeloLandingSwitchDistM) &&
                    landingBase.TryRequestVerticalLanding(a, query, out _))
                {
                    if (p.AIHeloLandingState == null) p.AIHeloLandingState = new AIHeloLandingState();
                    p.SwitchState(p.AIHeloLandingState);
                }
            }
        }
    }

    private void UpdatePackageSpottedMask(RuntimePackage pkg, WarSideMap sideMap)
    {
        pkg.Model.SpottedByMask = 0;
        if (pkg.Ships.Count == 0 || sideMap == null) return;

        enemyHqsScratch.Clear();
        var allHqs = FactionRegistry.GetAllHQs();
        if (allHqs == null) return;
        foreach (FactionHQ otherHq in allHqs)
        {
            if (otherHq == null || otherHq == pkg.OwnerHq) continue;
            byte viewerSide = sideMap.SideOf(otherHq);
            if (viewerSide == 0 || viewerSide == pkg.Model.Side) continue;
            enemyHqsScratch.Add(otherHq);
        }

        for (int h = 0; h < enemyHqsScratch.Count; h++)
        {
            FactionHQ viewerHq = enemyHqsScratch[h];
            byte viewerSide = sideMap.SideOf(viewerHq);
            for (int s = 0; s < pkg.Ships.Count; s++)
            {
                Aircraft a = pkg.Ships[s].Aircraft;
                if (a != null && !a.disabled && viewerHq.IsTargetBeingTracked(a))
                {
                    pkg.Model.SetSpottedBy(viewerSide, true);
                    break;
                }
            }
        }
    }

    private void AddShipSlot(RuntimePackage pkg, Aircraft aircraft, bool isEscort, bool isAssaultTransport, bool airborneConfirmed)
    {
        if (aircraft == null || aircraft.disabled || !aircraft.persistentID.IsValid) return;
        if (packageByUnit.ContainsKey(aircraft.persistentID)) return;

        float maxRange = ComputeMaxWeaponRange(aircraft, pkg.Shape.IsRotary);
        pkg.Ships.Add(new ShipSlot
        {
            Id = aircraft.persistentID,
            Aircraft = aircraft,
            IsEscort = isEscort,
            IsAssaultTransport = isAssaultTransport,
            MaxWeaponRangeM = maxRange,
            AirborneConfirmed = airborneConfirmed || IsAirborneAboveFloor(aircraft),
        });
        packageByUnit[aircraft.persistentID] = pkg;
    }

    private void OnLocalPossessionEntered(UnitControlKind kind)
    {
        if (kind != UnitControlKind.Aircraft) return;
        PersistentID pid = UnitControlState.ControlledId;
        if (!pid.IsValid) return;

        AirLobotomyBridge.Release(pid);
        if (packageByUnit.TryGetValue(pid, out RuntimePackage pkg) && pkg != null)
        {
            packageByUnit.Remove(pid);
            RefreshRuntimePackageMembers(pkg, Time.timeSinceLevelLoad);
            UpdateBridgeEntriesForPackage(pkg, Time.timeSinceLevelLoad);
            if (lastModel != null)
            {
                if (pkg.Ships.Count > 0 || pkg.PendingSpawns.Count > 0 || pkg.PendingBinds.Count > 0 ||
                    pkg.PendingAirborneCount > 0 || pkg.PendingAssaultCount > 0)
                    lastModel.UpsertAirPackage(pkg.Model);
                else
                    lastModel.RemoveAirPackage(pkg.Model.Id);
            }
        }
    }

    private void SubscribePossession()
    {
        if (possessionSubscribed) return;
        UnitControlState.LocalPossessionEntered += OnLocalPossessionEntered;
        possessionSubscribed = true;
    }

    private void UnsubscribePossession()
    {
        if (!possessionSubscribed) return;
        UnitControlState.LocalPossessionEntered -= OnLocalPossessionEntered;
        possessionSubscribed = false;
    }

    private void EnsureFormationCatalog()
    {
        if (formationCatalog != null && formationCatalog.Count > 0)
            return;

        List<FormationDefinition> builtIns = WarAirDoctrine.BuiltInFallbackCatalog();
        string json = AssetStore.Text("WingCommand.formations.json");
        if (!string.IsNullOrEmpty(json))
        {
            var errors = new List<string>();
            List<FormationDefinition> parsed = FormationCatalog.Parse(json, errors);
            if (parsed.Count > 0)
            {
                formationCatalog = FormationCatalog.Merge(builtIns, parsed);
                return;
            }
        }

        formationCatalog = builtIns;
    }

    private void RefreshAirframeCache()
    {
        Encyclopedia enc = Encyclopedia.i;
        if (enc == null || enc.aircraft == null) return;
        if (ReferenceEquals(enc, cachedEncyclopedia) && cachedAirframes.Count > 0)
            return;

        cachedEncyclopedia = enc;
        cachedAirframes.Clear();

        for (int i = 0; i < enc.aircraft.Count; i++)
        {
            AircraftDefinition def = enc.aircraft[i];
            if (def == null || def.unitPrefab == null || !def.IsAllowed(MissionManager.AllowEventContent))
                continue;

            Aircraft template = def.unitPrefab.GetComponent<Aircraft>();
            bool isRotary = false;
            if (template != null && template.pilots != null && template.pilots.Length > 0 && template.pilots[0] != null)
            {
                Pilot.PilotType pt = template.pilots[0].pilotType;
                isRotary = pt == Pilot.PilotType.Helo || pt == Pilot.PilotType.Tiltwing;
            }
            else if (def.aircraftParameters != null && def.aircraftParameters.takeoffSpeed < 5f)
            {
                isRotary = true;
            }

            string key = def.jsonKey ?? string.Empty;
            string name = def.unitName ?? string.Empty;
            bool isTransport = def.CanSlingLoad ||
                key.IndexOf("UtilityHelo", StringComparison.OrdinalIgnoreCase) >= 0 ||
                key.IndexOf("QuadVTOL", StringComparison.OrdinalIgnoreCase) >= 0 ||
                key.IndexOf("SV78", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("Ibis", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("Tarantula", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("Shearwater", StringComparison.OrdinalIgnoreCase) >= 0;

            bool hasJammerOrArm = def.roleIdentity.antiRadar >= 0.45f ||
                key.IndexOf("EW", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("Medusa", StringComparison.OrdinalIgnoreCase) >= 0;

            cachedAirframes.Add(new AirframeMeta
            {
                Def = def,
                IsRotary = isRotary,
                IsTransport = isTransport,
                HasJammerOrArm = hasJammerOrArm,
                TakeoffSpeed = def.aircraftParameters != null ? def.aircraftParameters.takeoffSpeed : 55f,
                MaxSpeed = def.aircraftParameters != null ? def.aircraftParameters.maxSpeed : 220f,
            });
        }
    }

    private AircraftDefinition SelectAirframeForPackage(
        FactionHQ hq,
        Airbase preferredBase,
        WarAirPackageKind kind,
        bool escortRole,
        int desiredCount,
        bool playerOrdered)
    {
        candidateScratch.Clear();
        for (int i = 0; i < cachedAirframes.Count; i++)
        {
            AirframeMeta meta = cachedAirframes[i];
            AircraftDefinition def = meta.Def;
            if (def == null || hq.restrictedAircraft.Contains(def.jsonKey)) continue;

            int supply = GetSpendableSupply(hq, def, playerOrdered);
            if (supply <= 0) continue;

            bool canBase = preferredBase != null && !preferredBase.disabled && preferredBase.CanSpawnAircraft(def);
            candidateScratch.Add(new WarAirframeCandidate(
                i,
                def.jsonKey,
                def.unitName,
                def.roleIdentity.antiAir,
                def.roleIdentity.antiSurface,
                def.roleIdentity.antiRadar,
                meta.TakeoffSpeed,
                meta.MaxSpeed,
                def.value,
                meta.IsRotary,
                meta.IsTransport,
                def.CanSlingLoad,
                meta.HasJammerOrArm,
                canBase,
                supply));
        }

        int bestIdx = WarAirDoctrine.SelectBestAirframeIndex(kind, escortRole, candidateScratch, desiredCount);
        return bestIdx >= 0 && bestIdx < cachedAirframes.Count ? cachedAirframes[bestIdx].Def : null;
    }

    private void CountReadyAirframes(FactionHQ hq, bool reserveForPlayers, out int fixedReady, out int rotaryReady)
    {
        fixedReady = 0;
        rotaryReady = 0;
        if (hq == null) return;

        RefreshAirframeCache();
        for (int i = 0; i < cachedAirframes.Count; i++)
        {
            AirframeMeta meta = cachedAirframes[i];
            if (meta.Def == null || hq.restrictedAircraft.Contains(meta.Def.jsonKey)) continue;
            int avail = GetSpendableSupply(hq, meta.Def, playerOrdered: !reserveForPlayers);
            if (avail <= 0) continue;
            if (meta.IsRotary) rotaryReady += avail;
            else fixedReady += avail;
        }
    }

    private static int GetSpendableSupply(FactionHQ hq, AircraftDefinition def, bool playerOrdered)
    {
        if (hq == null || def == null) return 0;
        int total = hq.GetUnitSupply(def);
        if (total <= 0) return 0;
        if (playerOrdered) return total;
        int reserve = hq.reserveAirframes + hq.factionPlayers.Count * hq.extraReservesPerPlayer;
        return Math.Max(0, total - reserve);
    }

    /// <summary>
    /// Counts active packages and ALL live non-player AI aircraft belonging to <paramref name="side"/>
    /// (including mission/scenario-spawned aircraft, not just WarAirPackage members), plus reserved
    /// pending package spawn slots not yet registered in UnitRegistry.
    /// </summary>
    private void CountSideActiveAiAircraft(
        byte side,
        WarSideMap sideMap,
        IReadOnlyList<Unit> liveUnits,
        out int activePackages,
        out int totalActiveAiAircraft,
        out int activeCapPackages)
    {
        activePackages = 0;
        activeCapPackages = 0;
        int packageLiveShips = 0;
        int pendingPackageShips = 0;
        for (int i = 0; i < packages.Count; i++)
        {
            RuntimePackage p = packages[i];
            if (p == null || p.Model == null || p.Model.Side != side) continue;
            activePackages++;
            packageLiveShips += p.Ships.Count;
            pendingPackageShips += p.PendingSpawns.Count + p.PendingBinds.Count + p.PendingAirborneCount + p.PendingAssaultCount;
            if (p.Model.Kind == WarAirPackageKind.CapSweep) activeCapPackages++;
        }

        int liveSideAiAircraft = 0;
        WarSideMap sm = sideMap != null ? sideMap : lastSideMap;
        FactionHQ sideHq = FindHqForSide(side, sm);
        List<Aircraft> allAir = UnitRegistry.allAircraft;
        if (allAir != null && allAir.Count > 0)
        {
            for (int i = 0; i < allAir.Count; i++)
            {
                Aircraft a = allAir[i];
                if (a == null || a.disabled || a.NetworkHQ == null) continue;
                if (IsHumanOrPossessedAircraft(a)) continue;
                bool sameSide = sm != null
                    ? sm.SideOf(a.NetworkHQ) == side
                    : (sideHq != null && a.NetworkHQ == sideHq);
                if (sameSide)
                    liveSideAiAircraft++;
            }
        }
        else if (liveUnits != null)
        {
            for (int i = 0; i < liveUnits.Count; i++)
            {
                if (!(liveUnits[i] is Aircraft a) || a == null || a.disabled || a.NetworkHQ == null) continue;
                if (IsHumanOrPossessedAircraft(a)) continue;
                bool sameSide = sm != null
                    ? sm.SideOf(a.NetworkHQ) == side
                    : (sideHq != null && a.NetworkHQ == sideHq);
                if (sameSide)
                    liveSideAiAircraft++;
            }
        }

        totalActiveAiAircraft = Math.Max(liveSideAiAircraft, packageLiveShips) + pendingPackageShips;
    }

    private static bool IsHumanOrPossessedAircraft(Aircraft a)
    {
        if (a == null) return true;
        if (a.Player != null || a.playerRef.Valid() || GameManager.IsLocalAircraft(a)) return true;
        if (a.pilots != null && a.pilots.Length > 0 && a.pilots[0] != null && a.pilots[0].playerControlled)
            return true;
        return a.persistentID.IsValid && UnitControlState.IsUnitPossessed(a.persistentID);
    }

    private Airbase ResolveLaunchAirbase(
        WarModel model,
        byte side,
        FactionHQ hq,
        int baseZoneId,
        float targetX,
        float targetZ,
        out int resolvedBaseZoneId,
        out float homeX,
        out float homeZ)
    {
        resolvedBaseZoneId = 0;
        homeX = targetX;
        homeZ = targetZ;

        // First: if player explicitly picked a friendly base zone, find the airbase closest to it.
        if (baseZoneId > 0 && model.TryGetZone(baseZoneId, out Zone requestedZone) && requestedZone.Owner == side)
        {
            resolvedBaseZoneId = requestedZone.Id;
            homeX = requestedZone.X;
            homeZ = requestedZone.Z;
            Airbase nearRequested = FindNearestFriendlyAirbase(hq, requestedZone.X, requestedZone.Z, maxDistM: 3500f);
            if (nearRequested != null) return nearRequested;
        }

        // Next: nearest functional friendly airbase to target coordinates.
        Airbase best = FindNearestFriendlyAirbase(hq, targetX, targetZ, maxDistM: float.MaxValue);
        if (best != null && best.center != null)
        {
            GlobalPosition bp = best.center.GlobalPosition();
            homeX = bp.x;
            homeZ = bp.z;
            resolvedBaseZoneId = FindNearestFriendlyZoneId(model, side, homeX, homeZ);
            return best;
        }

        // Fallback: any owned zone coordinates (for airborne ingress spawn when all bases are damaged/mobile).
        for (int i = 0; i < model.Zones.Count; i++)
        {
            Zone z = model.Zones[i];
            if (z.Owner == side)
            {
                resolvedBaseZoneId = z.Id;
                homeX = z.X;
                homeZ = z.Z;
                if (z.Kind == WarZoneKind.Airbase) break;
            }
        }
        return null;
    }

    private static Airbase FindNearestFriendlyAirbase(FactionHQ hq, float x, float z, float maxDistM)
    {
        if (hq == null || FactionRegistry.airbaseLookup == null) return null;
        Airbase best = null;
        float bestD2 = maxDistM < float.MaxValue ? maxDistM * maxDistM : float.MaxValue;
        foreach (Airbase ab in FactionRegistry.airbaseLookup.Values)
        {
            if (ab == null || ab.disabled || ab.CurrentHQ != hq || ab.center == null) continue;
            if (!ab.AnyHangarsAvailable()) continue;
            GlobalPosition pos = ab.center.GlobalPosition();
            float d2 = Scalar.Distance2DSquared(pos.x, pos.z, x, z);
            if (d2 < bestD2)
            {
                bestD2 = d2;
                best = ab;
            }
        }
        return best;
    }

    private static int FindNearestFriendlyZoneId(WarModel model, byte side, float x, float z)
    {
        int bestId = 0;
        float bestD2 = float.MaxValue;
        for (int i = 0; i < model.Zones.Count; i++)
        {
            Zone zn = model.Zones[i];
            if (zn.Owner != side) continue;
            float d2 = Scalar.Distance2DSquared(zn.X, zn.Z, x, z);
            if (d2 < bestD2)
            {
                bestD2 = d2;
                bestId = zn.Id;
            }
        }
        return bestId;
    }

    private Aircraft FindNewestUnboundHangarAircraft(FactionHQ hq, Hangar hangar)
    {
        List<Aircraft> all = UnitRegistry.allAircraft;
        if (all == null || hangar == null) return null;
        for (int i = all.Count - 1; i >= 0; i--)
        {
            Aircraft a = all[i];
            if (a == null || a.disabled || a.NetworkHQ != hq || !a.persistentID.IsValid) continue;
            if (IsExcludedAircraft(a)) continue;
            if (packageByUnit.ContainsKey(a.persistentID)) continue;
            if (a.NetworkspawningHangar == hangar)
                return a;
        }
        return null;
    }

    private void RefreshHqCache(WarSideMap sideMap)
    {
        hqCache.Clear();
        if (sideMap == null) return;
        var hqs = FactionRegistry.GetAllHQs();
        if (hqs == null) return;
        foreach (FactionHQ hq in hqs)
        {
            if (hq == null) continue;
            byte side = sideMap.SideOf(hq);
            if (side != 0 && !hqCache.ContainsKey(side))
                hqCache[side] = hq;
        }
    }

    private FactionHQ FindHqForSide(byte side, WarSideMap sideMap)
    {
        if (side == 0) return null;
        if (hqCache.TryGetValue(side, out FactionHQ cached) && cached != null)
            return cached;
        if (sideMap == null) return null;
        var hqs = FactionRegistry.GetAllHQs();
        if (hqs == null) return null;
        foreach (FactionHQ hq in hqs)
        {
            if (hq != null && sideMap.SideOf(hq) == side)
            {
                hqCache[side] = hq;
                return hq;
            }
        }
        return null;
    }

    private static bool IsExcludedAircraft(Aircraft a)
    {
        if (a == null || a.disabled || !a.persistentID.IsValid) return true;
        if (a.Player != null || a.playerRef.Valid() || GameManager.IsLocalAircraft(a)) return true;
        if (a.pilots != null && a.pilots.Length > 0 && a.pilots[0] != null)
        {
            Pilot p = a.pilots[0];
            if (p.playerControlled || p.dead || p.ejected) return true;
        }
        if (UnitControlState.IsUnitPossessed(a.persistentID)) return true;
        if (WingRosterState.IsMember(a.persistentID.GetHashCode()) || WingRosterState.WingOrders.IsMember(a))
            return true;
        return false;
    }

    private static bool IsAirborneAboveFloor(Aircraft a)
    {
        if (a == null || a.disabled || a.IsLanded()) return false;
        if (a.radarAlt <= WarAirDoctrine.LaunchAirborneMinAglM) return false;
        if (a.pilots == null || a.pilots.Length == 0 || a.pilots[0] == null) return false;
        PilotBaseState st = a.pilots[0].currentState;
        return st is AIPilotCombatModes || st is AIHeloCombatState;
    }

    private static bool HasMissileAlert(Aircraft a)
    {
        if (a == null) return false;
        MissileWarning mw = a.GetMissileWarningSystem();
        if (mw == null) return false;
        return mw.IsWarning() || (mw.knownMissiles != null && mw.knownMissiles.Count > 0);
    }

    private static bool HasCombatAmmo(Aircraft a)
    {
        if (a == null || a.weaponStations == null || a.weaponStations.Count == 0)
            return true;
        for (int i = 0; i < a.weaponStations.Count; i++)
        {
            WeaponStation ws = a.weaponStations[i];
            if (ws == null || ws.Cargo || ws.WeaponInfo == null) continue;
            if (ws.WeaponInfo.troops || ws.WeaponInfo.cargo || ws.WeaponInfo.rearmGround ||
                ws.WeaponInfo.rearmShip || ws.WeaponInfo.sling || ws.WeaponInfo.mountedUnit)
                continue;
            if (ws.Ammo > 0) return true;
        }
        return false;
    }

    private static bool HasLiveAssignedTarget(PersistentID targetId)
    {
        if (!targetId.IsValid) return false;
        return UnitRegistry.TryGetUnit(targetId, out Unit u) && u != null && !u.disabled;
    }

    private static void PushTargetToCombatState(Aircraft a, FactionHQ hq, Unit target, bool onlyIfIdle)
    {
        if (a == null || target == null || target.disabled || a.pilots == null || a.pilots.Length == 0)
            return;
        Pilot pilot = a.pilots[0];
        if (pilot == null || pilot.dead || pilot.playerControlled) return;

        if (pilot.currentState is AIPilotCombatModes fw)
        {
            if (onlyIfIdle && fw.currentTarget != null && !fw.currentTarget.disabled)
                return;
            fw.currentTarget = target;
            if (hq != null) fw.currentTargetTracking = hq.GetTrackingData(target.persistentID);
            WeaponStation bestWs = SelectArmedStationForTarget(a, target);
            if (bestWs != null && bestWs.WeaponInfo != null)
            {
                if (a.weaponManager != null) a.weaponManager.currentWeaponStation = bestWs;
                fw.currentWeaponInfo = bestWs.WeaponInfo;
            }
            pilot.flightInfo.EnemyContact = true;
            if (a.weaponManager != null)
            {
                a.weaponManager.ClearTargetList();
                a.weaponManager.AddTargetList(target);
            }
        }
        else if (pilot.currentState is AIHeloCombatState helo)
        {
            if (onlyIfIdle && helo.currentTarget != null && !helo.currentTarget.disabled)
                return;
            helo.currentTarget = target;
            WeaponStation bestWs = SelectArmedStationForTarget(a, target);
            if (bestWs != null && bestWs.WeaponInfo != null)
            {
                if (a.weaponManager != null) a.weaponManager.currentWeaponStation = bestWs;
                helo.currentWeaponInfo = bestWs.WeaponInfo;
            }
            pilot.flightInfo.EnemyContact = true;
            if (a.weaponManager != null)
            {
                a.weaponManager.ClearTargetList();
                a.weaponManager.AddTargetList(target);
            }
        }
    }

    private static WeaponStation SelectArmedStationForTarget(Aircraft a, Unit target)
    {
        if (a == null || a.weaponStations == null || a.weaponStations.Count == 0) return null;
        WeaponStation best = null;
        float bestScore = -1f;
        for (int i = 0; i < a.weaponStations.Count; i++)
        {
            WeaponStation ws = a.weaponStations[i];
            if (ws == null || ws.Ammo <= 0 || ws.Cargo || ws.WeaponInfo == null) continue;
            WeaponInfo info = ws.WeaponInfo;
            if (info.troops || info.cargo || info.rearmGround || info.rearmShip || info.sling || info.mountedUnit)
                continue;
            float opp = target != null && target.definition != null
                ? info.effectiveness.OpportunityAgainst(target.definition.typeIdentity)
                : 0.5f;
            if (info.missile) opp += 0.15f;
            if (opp > bestScore)
            {
                bestScore = opp;
                best = ws;
            }
        }
        return best;
    }

    private static float ComputeMaxWeaponRange(Aircraft a, bool isRotary)
    {
        float best = isRotary ? DefaultHeloWeaponRangeM : DefaultJetWeaponRangeM;
        if (a == null || a.weaponStations == null) return best;
        float maxFound = 0f;
        for (int i = 0; i < a.weaponStations.Count; i++)
        {
            WeaponStation ws = a.weaponStations[i];
            if (ws == null || ws.Cargo || ws.WeaponInfo == null || ws.Ammo <= 0) continue;
            float r = ws.WeaponInfo.targetRequirements.maxRange;
            if (r > maxFound && r < 120000f) maxFound = r;
        }
        return maxFound > 500f ? maxFound : best;
    }

    private static Loadout PickRoleLoadout(
        AircraftDefinition def,
        FactionHQ hq,
        WarAirPackageKind kind,
        bool escortRole,
        out float fuelLevel)
    {
        fuelLevel = def != null && def.aircraftParameters != null ? def.aircraftParameters.DefaultFuelLevel : 1f;
        if (def == null || def.aircraftParameters == null) return null;

        StandardLoadout[] std = def.aircraftParameters.StandardLoadouts;
        if (std == null || std.Length == 0) return null;

        Aircraft template = def.unitPrefab != null ? def.unitPrefab.GetComponent<Aircraft>() : null;
        WeaponManager wm = template != null ? template.weaponManager : null;
        WarAirPackageKind effectiveKind = escortRole && !WarAirDoctrine.IsRotaryKind(kind)
            ? WarAirPackageKind.CapSweep
            : kind;

        StandardLoadout best = null;
        float bestScore = float.NegativeInfinity;

        for (int i = 0; i < std.Length; i++)
        {
            StandardLoadout s = std[i];
            if (s == null || s.disabled || s.loadout == null) continue;
            if (wm != null && hq != null && !s.AllowedByHQ(wm, hq)) continue;
            if (IsCargoOnlyLoadout(s.loadout) && effectiveKind != WarAirPackageKind.HeloAirAssault)
                continue;

            float score = ScoreStandardLoadout(s.Name ?? string.Empty, effectiveKind);
            if (score > bestScore)
            {
                bestScore = score;
                best = s;
            }
        }

        if (best == null)
            best = def.aircraftParameters.GetRandomStandardLoadout(def, hq);

        if (best != null)
        {
            if (best.FuelRatio > 0.25f) fuelLevel = best.FuelRatio;
            return best.loadout;
        }
        return null;
    }

    private static bool IsCargoOnlyLoadout(Loadout loadout)
    {
        if (loadout == null || loadout.mounts == null || loadout.mounts.Count == 0) return false;
        bool hasCargo = false;
        for (int i = 0; i < loadout.mounts.Count; i++)
        {
            Loadout.Mount m = loadout.mounts[i];
            if (m.CargoLoad != null && m.CargoLoad.CarriedUnits != null && m.CargoLoad.CarriedUnits.Count > 0)
                hasCargo = true;
        }
        return hasCargo;
    }

    private static float ScoreStandardLoadout(string name, WarAirPackageKind kind)
    {
        float score = 1f;
        switch (kind)
        {
            case WarAirPackageKind.CapSweep:
                if (HasToken(name, "cap", "air", "intercept", "a2a", "fighter", "superiority")) score += 4f;
                if (HasToken(name, "bomb", "cas", "cargo", "nuke", "nuclear")) score -= 2f;
                break;
            case WarAirPackageKind.CasStrike:
            case WarAirPackageKind.HeloAttack:
            case WarAirPackageKind.HeloGunshipEscort:
                if (HasToken(name, "cas", "ground", "armor", "strike", "attack", "multi", "atgm", "rocket")) score += 4f;
                if (HasToken(name, "cargo", "nuke", "nuclear")) score -= 3f;
                break;
            case WarAirPackageKind.Sead:
                if (HasToken(name, "sead", "arm", "ew", "jam", "radar", "suppress")) score += 5f;
                else if (HasToken(name, "strike", "multi", "standoff")) score += 2f;
                if (HasToken(name, "cargo", "nuke", "nuclear")) score -= 3f;
                break;
            case WarAirPackageKind.EscortedStrike:
                if (HasToken(name, "strike", "bomb", "standoff", "cruise", "heavy", "anti-ship")) score += 4f;
                if (HasToken(name, "cargo", "nuke", "nuclear")) score -= 2f;
                break;
            case WarAirPackageKind.HeloAirAssault:
                if (HasToken(name, "troop", "infantry", "assault")) score += 5f;
                break;
        }
        return score;
    }

    private static bool HasToken(string text, params string[] tokens)
    {
        if (string.IsNullOrEmpty(text)) return false;
        for (int i = 0; i < tokens.Length; i++)
            if (text.IndexOf(tokens[i], StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
        return false;
    }

    private static LiveryKey PickLivery(AircraftDefinition def, FactionHQ hq)
    {
        if (def == null || def.aircraftParameters == null || def.aircraftParameters.liveries == null ||
            def.aircraftParameters.liveries.Count == 0 || hq == null || hq.faction == null)
            return default;
        return new LiveryKey(def.aircraftParameters.GetRandomLiveryForFaction(hq.faction));
    }

    private static float ComputeCruiseSpeed(AircraftDefinition def, bool isRotary)
    {
        if (def != null && def.aircraftParameters != null && def.aircraftParameters.maxSpeed > 10f)
        {
            float max = def.aircraftParameters.maxSpeed;
            return isRotary ? Math.Clamp(max * 0.72f, 35f, 75f) : Math.Clamp(max * 0.65f, 130f, 280f);
        }
        return isRotary ? 52f : 185f;
    }

    private static float ComputeMinAirspeed(AircraftDefinition def)
    {
        if (def != null && def.aircraftParameters != null && def.aircraftParameters.takeoffSpeed > 10f)
            return Math.Clamp(def.aircraftParameters.takeoffSpeed * 1.15f, 75f, 160f);
        return 100f;
    }

    private static float ComputeBankDeg(Aircraft a)
    {
        if (a == null) return 0f;
        Vector3 right = a.transform.right;
        Vector3 up = a.transform.up;
        return Mathf.Atan2(right.y, up.y) * Mathf.Rad2Deg;
    }

    private static int CountTrackedEnemyAircraft(FactionHQ hq)
    {
        if (hq == null || hq.trackingDatabase == null) return 0;
        int count = 0;
        foreach (TrackingInfo ti in hq.trackingDatabase.Values)
            if (ti != null && ti.TryGetUnit(out Unit u) && u is Aircraft && !u.disabled)
                count++;
        return count;
    }

    private static bool HasTrackedHostileNear(FactionHQ hq, float x, float z, float radiusM, WarAirPackageKind kind)
    {
        if (hq == null || hq.trackingDatabase == null) return false;
        float rSq = radiusM * radiusM;
        foreach (TrackingInfo ti in hq.trackingDatabase.Values)
        {
            if (ti == null || !ti.TryGetUnit(out Unit u) || u == null || u.disabled || u.NetworkHQ == hq || u is Missile)
                continue;
            if (kind == WarAirPackageKind.CapSweep && !(u is Aircraft)) continue;
            GlobalPosition pos = ti.lastKnownPosition;
            if (Scalar.Distance2DSquared(pos.x, pos.z, x, z) <= rSq)
                return true;
        }
        return false;
    }

    private static Unit FindTargetByIntId(List<Unit> list, int intId)
    {
        if (intId == 0) return null;
        uint targetId = unchecked((uint)intId);
        for (int i = 0; i < list.Count; i++)
        {
            Unit u = list[i];
            if (u != null && !u.disabled && u.persistentID.Id == targetId)
                return u;
        }
        return null;
    }

    private static float HeadingTo(float fromX, float fromZ, float toX, float toZ) =>
        Vec3.HeadingDeg(new Vec3(toX - fromX, 0f, toZ - fromZ));
}
