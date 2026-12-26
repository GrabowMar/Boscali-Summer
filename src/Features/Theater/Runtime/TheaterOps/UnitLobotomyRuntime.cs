using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Theater.Domain.TheaterOps;
using BoscaliSummer.Features.Theater.Patches.AirSurvival;
using BoscaliSummer.Features.Theater.Patches.TheaterOps;
using BoscaliSummer.Features.Theater.Runtime.War;

namespace BoscaliSummer.Features.Theater.Runtime.TheaterOps;

/// <summary>
/// Server-side runtime coordinator for unit lobotomy settings, 4 Hz zero-alloc player/camera
/// observer positions, immediate UnitControl wake hooks, and live telemetry counters.
/// </summary>
internal sealed class UnitLobotomyRuntime : ITickRunner, ISceneService
{
    private const int MaxObservers = 64;
    private const float ObserverRefreshIntervalS = 0.25f;
    private const float SettingsRefreshIntervalS = 0.50f;

    public static UnitLobotomyRuntime Active { get; private set; }

    private static bool cachedEnabled = true;
    private static bool cachedAStarEnabled = true;
    private static bool cachedGroundFollowerEnabled = true;
    private static bool cachedGroundSleepEnabled = true;
    private static bool cachedGroundGlideEnabled = true;
    private static float cachedGroundFarLodMeters = 3500f;
    private static int cachedTurretThrottleMinUnits = 80;
    private static bool cachedAirWingmanEnabled = true;
    private static float cachedAirComplexEnterM = 2000f;
    private static float cachedAirComplexExitM = 3000f;

    // 4 Hz cached network/possession flags so 60 Hz FixedUpdate patches avoid UnityEngine.Object P/Invoke.
    private static bool cachedIsServer;
    private static bool cachedIsHost;
    private static bool cachedIsMultiplayer;
    private static PersistentID cachedLocalPossessedId = PersistentID.None;
    private static readonly HashSet<uint> cachedRemotePossessedIds = new HashSet<uint>(16);

    private static readonly Vector3[] observers = new Vector3[MaxObservers];
    private static int observerCount;

    private static int aStarCalls;
    private static float aStarMaxMs;

    private UnitLobotomySettings settings;
    private float nextObserverRefresh;
    private float nextSettingsRefresh;
    private float lastNow;
    private int simplePhysicsAiAircraftCount;
    private int sleepingGroundUnitsCount;

    public static bool Enabled => cachedEnabled;
    public static bool AStarEnabled => cachedEnabled && cachedAStarEnabled;
    public static bool GroundFollowerEnabled => cachedEnabled && cachedGroundFollowerEnabled;
    public static bool GroundSleepEnabled => cachedEnabled && cachedGroundSleepEnabled;
    public static bool GroundSettledSleep => cachedEnabled && cachedGroundSleepEnabled;
    private static bool GroundGlideEnabled => GroundSettledSleep && cachedGroundGlideEnabled && cachedIsServer;
    public static float GroundFarLodMeters => cachedGroundFarLodMeters;
    public static int TurretThrottleMinUnits => cachedTurretThrottleMinUnits;
    public static bool AirWingmanEnabled => cachedEnabled && cachedAirWingmanEnabled;
    public static float AirComplexPhysicsEnterM => cachedAirComplexEnterM;
    public static float AirComplexPhysicsExitM => cachedAirComplexExitM;
    public static bool IsServerCached => cachedIsServer;
    public static bool IsHostCached => cachedIsHost;
    public static bool IsMultiplayerCached => cachedIsMultiplayer;

    public static bool IsPossessedFast(PersistentID id)
    {
        if (!id.IsValid) return false;
        if (id == cachedLocalPossessedId) return true;
        return cachedIsMultiplayer &&
               cachedRemotePossessedIds.Count > 0 &&
               cachedRemotePossessedIds.Contains(id.Id);
    }

    public int SleepingGroundUnits => sleepingGroundUnitsCount;
    public int GlidingGroundUnits => GroundGlide.Count;
    public int LobotomizedFollowers => GroundControlBridge.FollowerCount;
    public int SimplePhysicsAiAircraft => simplePhysicsAiAircraftCount;
    public int AStarCalls => aStarCalls;
    public float AStarMaxMs => aStarMaxMs;

    internal void Configure(UnitLobotomySettings lobotomySettings)
    {
        settings = lobotomySettings;
        RefreshCachedSettings();
    }

    internal void Bind()
    {
        if (Active != null && Active != this)
            ModLog.WarnOnce("UnitLobotomyRuntime.Duplicate", "Duplicate UnitLobotomyRuntime Bind; replacing Active.");
        Active = this;
        RoadPathfinderPatch.OnSearchTimed = RecordAStarCall;
        RoadPathfinderPatch.DryGapBridgingEnabled = AStarEnabled;
        UnitControlState.LocalPossessionEntered += OnLocalPossessionEntered;
        RefreshNetworkAndPossessionCache();
    }

    internal void Unbind()
    {
        UnitControlState.LocalPossessionEntered -= OnLocalPossessionEntered;
        if (RoadPathfinderPatch.OnSearchTimed == RecordAStarCall)
            RoadPathfinderPatch.OnSearchTimed = null;
        ResetForScene();
        cachedIsServer = false;
        cachedIsHost = false;
        cachedIsMultiplayer = false;
        cachedLocalPossessedId = PersistentID.None;
        cachedRemotePossessedIds.Clear();
        if (ReferenceEquals(Active, this)) Active = null;
    }

    public void ResetForScene()
    {
        observerCount = 0;
        nextObserverRefresh = 0f;
        nextSettingsRefresh = 0f;
        lastNow = 0f;
        simplePhysicsAiAircraftCount = 0;
        sleepingGroundUnitsCount = 0;
        aStarCalls = 0;
        aStarMaxMs = 0f;
        cachedRemotePossessedIds.Clear();
        GroundGlide.ReleaseAll();
        RoadPathfinderPatch.ResetCache();
        GroundLobotomyState.Reset();
        AirSimplePhysicsState.Reset();
        TurretConeScanThrottlePatch.Reset();
        RefreshCachedSettings();
        RefreshNetworkAndPossessionCache();
    }

    public void Tick(float deltaTime)
    {
        float now = Time.timeSinceLevelLoad;
        if (now < lastNow)
            ResetForScene();
        lastNow = now;

        if (now >= nextSettingsRefresh)
        {
            nextSettingsRefresh = now + SettingsRefreshIntervalS;
            RefreshCachedSettings();
        }

        if (now >= nextObserverRefresh)
        {
            nextObserverRefresh = now + ObserverRefreshIntervalS;
            RefreshObserversAndTelemetry();
        }

        if (GroundGlide.Count == 0) return;
        if (GroundGlideEnabled) GroundGlide.Tick(now);
        else GroundGlide.ReleaseAll();
    }

    private void RefreshCachedSettings()
    {
        if (settings == null) return;
        cachedEnabled = settings.Enabled != null && settings.Enabled.Value;
        cachedAStarEnabled = settings.AStarRoadPathfinder == null || settings.AStarRoadPathfinder.Value;
        RoadPathfinderPatch.DryGapBridgingEnabled = AStarEnabled;
        cachedGroundFollowerEnabled = settings.GroundFollowerLobotomy == null || settings.GroundFollowerLobotomy.Value;
        cachedGroundSleepEnabled = settings.GroundSettledSleep == null || settings.GroundSettledSleep.Value;
        cachedGroundGlideEnabled = settings.GroundFarGlide == null || settings.GroundFarGlide.Value;
        cachedGroundFarLodMeters = settings.GroundFarLodMeters != null
            ? Mathf.Clamp(settings.GroundFarLodMeters.Value, 1500f, 15000f)
            : 3500f;
        cachedTurretThrottleMinUnits = settings.TurretThrottleMinUnits != null
            ? Mathf.Clamp(settings.TurretThrottleMinUnits.Value, 40, 400)
            : 80;
        cachedAirWingmanEnabled = settings.AirWingmanLobotomy == null || settings.AirWingmanLobotomy.Value;
        cachedAirComplexEnterM = settings.AirComplexPhysicsEnterM != null
            ? Mathf.Clamp(settings.AirComplexPhysicsEnterM.Value, 0f, 15000f)
            : 2000f;
        cachedAirComplexExitM = settings.AirComplexPhysicsExitM != null
            ? Mathf.Max(cachedAirComplexEnterM + 250f, Mathf.Clamp(settings.AirComplexPhysicsExitM.Value, 500f, 22000f))
            : 3000f;
    }

    private void RefreshNetworkAndPossessionCache()
    {
        bool isServer = false;
        bool isHost = false;
        bool isMultiplayer = false;
        try
        {
            NetworkManagerNuclearOption network = GameAccess.NetworkManagerOrNull;
            if (network != null && network.Server != null && network.Server.Active)
            {
                isServer = true;
                isHost = network.Client != null && network.Client.Active;
                isMultiplayer = network.Server.AuthenticatedPlayers != null &&
                                network.Server.AuthenticatedPlayers.Count > 1;
            }
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("UnitLobotomyRuntime.NetCache", ex);
        }

        cachedIsServer = isServer;
        cachedIsHost = isHost;
        cachedIsMultiplayer = isMultiplayer;
        cachedLocalPossessedId = UnitControlState.ControlledId;
    }

    private void RefreshObserversAndTelemetry()
    {
        RefreshNetworkAndPossessionCache();

        int count = 0;

        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        if (cam != null && cam.transform != null)
        {
            Vector3 camGlobal = cam.transform.GlobalPosition().AsVector3();
            if (float.IsFinite(camGlobal.x) && float.IsFinite(camGlobal.z))
                observers[count++] = camGlobal;
        }

        int simpleAiCount = 0;
        List<Aircraft> allAir = UnitRegistry.allAircraft;
        if (allAir != null)
        {
            for (int i = 0; i < allAir.Count; i++)
            {
                Aircraft ac = allAir[i];
                if (ac == null || ac.disabled) continue;

                bool isHuman = ac.Player != null || ac.playerRef.Valid() || GameManager.IsLocalAircraft(ac);
                if (isHuman)
                {
                    if (count < MaxObservers)
                    {
                        Vector3 p = ac.GlobalPosition().AsVector3();
                        if (float.IsFinite(p.x) && float.IsFinite(p.z))
                            observers[count++] = p;
                    }
                }
                else if (ac.simplePhysics)
                {
                    simpleAiCount++;
                }
            }
        }

        // Lightweight 4 Hz count of live ground vehicles currently sleeping in Burst jobs,
        // plus MP server-side lease cache & remote possessed surface-unit observer coverage.
        int sleeping = 0;
        cachedRemotePossessedIds.Clear();
        bool checkRemoteLeases = cachedIsServer && cachedIsMultiplayer;
        bool countSleeping = cachedIsServer && cachedEnabled && cachedGroundSleepEnabled;
        bool glide = GroundGlideEnabled;
        if (countSleeping || checkRemoteLeases)
        {
            List<Unit> allUnits = UnitRegistry.allUnits;
            if (allUnits != null)
            {
                for (int i = 0; i < allUnits.Count; i++)
                {
                    Unit u = allUnits[i];
                    if (u == null || u.disabled) continue;

                    if (countSleeping && u is GroundVehicle gv && gv.enabled && gv.JobFields.IsCreated)
                    {
                        if (!gv.JobFields.Ref().monoBehaviourEnabled)
                        {
                            if (!GroundGlide.IsGliding(gv)) sleeping++;
                        }
                        else if (glide) GroundGlide.TryEnter(gv, lastNow);
                    }

                    if (checkRemoteLeases && u.persistentID.IsValid && u.persistentID != cachedLocalPossessedId &&
                        UnitControlState.IsUnitPossessed(u.persistentID))
                    {
                        cachedRemotePossessedIds.Add(u.persistentID.Id);
                        if (!(u is Aircraft) && count < MaxObservers)
                        {
                            Vector3 rp = u.GlobalPosition().AsVector3();
                            if (float.IsFinite(rp.x) && float.IsFinite(rp.z))
                                observers[count++] = rp;
                        }
                    }
                }
            }
        }

        // Also include locally possessed surface/air unit as an observer so close-in vehicles stay full-LOD.
        Unit controlled = UnitControlState.ControlledUnit;
        if (controlled != null && !controlled.disabled && count < MaxObservers)
        {
            Vector3 cp = controlled.GlobalPosition().AsVector3();
            if (float.IsFinite(cp.x) && float.IsFinite(cp.z))
                observers[count++] = cp;
        }

        observerCount = count;
        simplePhysicsAiAircraftCount = simpleAiCount;
        sleepingGroundUnitsCount = sleeping;
    }

    private void OnLocalPossessionEntered(UnitControlKind kind)
    {
        try
        {
            PersistentID pid = UnitControlState.ControlledId;
            cachedLocalPossessedId = pid;
            if (!pid.IsValid) return;

            GroundControlBridge.WakeAndRelease(pid);
            AirLobotomyBridge.Release(pid);

            Unit unit = UnitControlState.ControlledUnit;
            if (unit is GroundVehicle gv && gv != null && !gv.disabled && cachedIsServer)
            {
                GroundGlide.Release(gv);
                GroundLobotomyState.WakeGroundVehicle(gv);
            }
            else if (unit is Aircraft ac && ac != null && !ac.disabled && ac.simplePhysics && cachedIsServer)
            {
                ac.SetPhysicsMode(simplePhysics: false).Forget();
            }
        }
        catch (Exception ex)
        {
            PatchGuard.Report("UnitLobotomyRuntime.PossessionWake", ex);
        }
    }

    internal static void RecordAStarCall(float elapsedMs)
    {
        aStarCalls++;
        if (elapsedMs > aStarMaxMs)
            aStarMaxMs = elapsedMs;
    }

    internal static float MinDistanceToPlayerMeters(GlobalPosition pos)
    {
        int n = observerCount;
        if (n <= 0)
        {
            CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
            if (cam == null || cam.transform == null) return 0f;
            return FastMath.Distance(cam.transform.GlobalPosition(), pos);
        }

        float px = pos.x;
        float py = pos.y;
        float pz = pos.z;
        float bestSq = float.MaxValue;
        for (int i = 0; i < n; i++)
        {
            Vector3 o = observers[i];
            float dx = o.x - px;
            float dy = o.y - py;
            float dz = o.z - pz;
            float sq = dx * dx + dy * dy + dz * dz;
            if (sq < bestSq) bestSq = sq;
        }
        return bestSq < float.MaxValue ? Mathf.Sqrt(bestSq) : 0f;
    }

    internal static bool IsGroundFarLod(GlobalPosition pos)
    {
        float dist = MinDistanceToPlayerMeters(pos);
        return dist >= cachedGroundFarLodMeters;
    }
}
