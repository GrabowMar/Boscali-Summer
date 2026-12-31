using System;
using System.Collections;
using System.Collections.Generic;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Theater.Visuals;

namespace BoscaliSummer.Features.Theater.Runtime;

/// <summary>
/// Drops infantry from aircraft: Ibis fast-rope and rappel, HALO paratroopers, rope exfil of a squad, and the AI transport
/// helicopters the war sends to a landing zone.
/// </summary>
internal sealed class AirAssaultController : MonoBehaviour, ISceneService
{
    public static AirAssaultController Instance { get; private set; }
    public bool Available => MissionProfile.AllowsModule("urban-combat");
    public event Action<int, float, float, int> Landed;
    /// <summary>Host: a squad is back aboard this aircraft.</summary>
    internal event Action<Aircraft, int> SquadAboard;
    public bool TryRooftop(float x, float z, out int shellId, out float roofX, out float roofZ)
    {
        shellId = 0; roofX = roofZ = 0f;
        return Available && ZoneGarrisonManager.Instance != null &&
            ZoneGarrisonManager.Instance.TryMissionRooftop(x, z, out shellId, out roofX, out roofZ);
    }
    public bool IsRooftopAvailable(int shellId) => Available && ZoneGarrisonManager.Instance != null &&
        ZoneGarrisonManager.Instance.IsMissionRooftopAvailable(shellId);

    private readonly Dictionary<int, float> nextDropTimes = new Dictionary<int, float>();
    private int pendingDrops;
    private int rappelWaves;
    private float localRopeEndAt;
    private bool localRopeExfil;
    private const int MaximumTrackedAircraft = 64;
    private const int MaximumPendingDrops = 16;
    private const int MaximumRappelWaves = 4;
    private const float MinFireInterval = 0.8f;
    private const float CargoDoorHoldSeconds = 10f;

    private const float ExfilRadius = 70f;
    private const float ExfilMaxSpeed = 8f;
    private const float MaxTetherHeight = 135f;

    internal const string HaloMountKey = "AB_Paratroopers_x16";
    internal const string Halo8MountKey = "AB_Paratroopers_x8";

    private const float HaloRampSeconds = 2.5f;
    private static readonly RaycastHit[] DeckHitScratch = new RaycastHit[16];
    private static readonly List<Renderer> RendererScratch = new List<Renderer>(16);

    private const int MaxActiveWarAssaults = 12;
    private const float WarAssaultCruiseMps = 55f;
    private const float WarAssaultLaunchAltM = 120f;
    private const float WarAssaultDropRadiusM = 170f;
    private const float WarAssaultApproachRadiusM = 380f;
    private const float WarAssaultDropAltM = 45f;
    private const float WarAssaultHoverDropSeconds = 20f;
    private const float WarAssaultRtbRadiusM = 300f;
    private const float WarAssaultRtbTimeoutS = 420f;
    private static readonly string[] WarHeliKeys =
    {
        "UtilityHelo1", "UtilityHelo", "UH-90", "Ibis",
        "VL-49", "Tarantula", "QuadVTOL", "SV-78", "Shearwater"
    };
    private static readonly string[] WarGunshipKeys =
    {
        "AttackHelo1", "AttackHelo", "Chicane", "SAH-46", "AH-"
    };

    private enum WarAssaultStage : byte { Inserting = 0, Returning = 1 }

    private sealed class WarAssaultMission
    {
        public int TargetZoneId;
        public FactionHQ OwnerHq;
        public GlobalPosition HomeGlobal;
        public GlobalPosition LzGlobal;
        public Aircraft Heli;
        public WarAssaultPilotState Flight;
        public WarAssaultStage Stage;
        public float Deadline;
        public float NearLzSince;
        public AircraftDefinition FromStock;
    }

    private struct PendingWarAssaultSpawn
    {
        public int TargetZoneId;
        public FactionHQ OwnerHq;
        public Aircraft LeadTransport;
        public AircraftDefinition Definition;
        public Loadout Loadout;
        public float FuelLevel;
        public LiveryKey Livery;
        public Vector3 HomeGround;
        public Vector3 LzLocal;
        public Vector3 Fwd;
        public Vector3 Right;
        public Quaternion Rotation;
        public GlobalPosition HomeGlobal;
        public float Deadline;
        public bool IsEscort;
        public int SlotIndex;
        public Action<Aircraft, bool> OnSpawned;
    }

    private readonly List<WarAssaultMission> warAssaults = new List<WarAssaultMission>(MaxActiveWarAssaults);
    private readonly Queue<PendingWarAssaultSpawn> pendingWarAssaultSpawns = new Queue<PendingWarAssaultSpawn>(12);
    private Encyclopedia cachedWarHeliEncyclopedia;
    private Encyclopedia cachedWarGunshipEncyclopedia;
    private AircraftDefinition cachedWarHeliDef;
    private AircraftDefinition cachedWarGunshipDef;
    private int warAssaultSerial;

    private UrbanCombatSettings urban;

    internal bool HasActiveWarAssaultForZone(int targetZoneId)
    {
        for (int i = 0; i < warAssaults.Count; i++)
            if (warAssaults[i].TargetZoneId == targetZoneId && warAssaults[i].Stage == WarAssaultStage.Inserting)
                return true;
        foreach (PendingWarAssaultSpawn p in pendingWarAssaultSpawns)
            if (!p.IsEscort && p.TargetZoneId == targetZoneId)
                return true;
        return false;
    }

    internal bool IsWarAssaultTransportInserting(Aircraft heli)
    {
        if (heli == null || heli.disabled) return false;
        for (int i = 0; i < warAssaults.Count; i++)
        {
            WarAssaultMission m = warAssaults[i];
            if (m.Heli == heli && m.Stage == WarAssaultStage.Inserting)
                return true;
        }
        return false;
    }

    internal void Configure(UrbanCombatSettings settings) => urban = settings;

    private void Awake()
    {
        if (Instance != null && Instance != this)
            ModLog.WarnOnce("AirAssault.Duplicate", "Duplicate AirAssaultController Awake; replacing Instance.");
        Instance = this;
    }

    private void OnDestroy() => TeardownReset();

    internal void TeardownReset()
    {
        ResetForScene();
        Landed = null;
        SquadAboard = null;
        urban = null;
        if (ReferenceEquals(Instance, this)) Instance = null;
    }

    public void ResetForScene()
    {
        StopAllCoroutines();
        if (GameAccess.IsServer())
        {
            for (int i = 0; i < warAssaults.Count; i++)
                DespawnWarAssaultHeli(warAssaults[i].Heli);
        }
        warAssaults.Clear();
        pendingWarAssaultSpawns.Clear();
        cachedWarHeliEncyclopedia = null;
        cachedWarGunshipEncyclopedia = null;
        cachedWarHeliDef = null;
        cachedWarGunshipDef = null;
        warAssaultSerial = 0;
        pendingDrops = 0;
        rappelWaves = 0;
        localRopeEndAt = 0f;
        localRopeExfil = false;
        nextDropTimes.Clear();
        AirAssaultVisuals.ResetForScene();
    }

    /// <summary>What a war air assault flies, so the caller can hold it against the side's stock.</summary>
    internal AircraftDefinition WarTransport => ResolveWarHeliDefinition();
    internal AircraftDefinition WarGunship => ResolveWarGunshipDefinition();

    /// <summary>Ships still waiting to spawn: they are taken from stock only then.</summary>
    internal int QueuedWarAirframes(FactionHQ hq, AircraftDefinition def)
    {
        int queued = 0;
        foreach (PendingWarAssaultSpawn p in pendingWarAssaultSpawns)
            if (p.OwnerHq == hq && p.Definition == def) queued++;
        return queued;
    }

    internal bool TryLaunchEscortedWarAirAssault(
        FactionHQ hq,
        Vector3 launchPos,
        Vector3 lzPos,
        int targetZoneId,
        int transportCount,
        int escortCount,
        List<Aircraft> spawnedTransportsOut,
        List<Aircraft> spawnedEscortsOut) =>
        TryLaunchEscortedWarAirAssault(
            hq, launchPos, lzPos, targetZoneId, transportCount, escortCount,
            spawnedTransportsOut, spawnedEscortsOut, out _, null);

    /// <summary>
    /// Spawns transport #0 synchronously and queues remaining transports + flanking close-escort
    /// attack gunships to drain 1 ship per Update() frame so 4-6 ship waves never hitch a frame.
    /// Transports physically fly to the LZ, insert troops/encampment, and RTB; spawned aircraft are
    /// reported to the caller via spawnedTransportsOut/spawnedEscortsOut/onDelayedSpawn.
    /// </summary>
    internal bool TryLaunchEscortedWarAirAssault(
        FactionHQ hq,
        Vector3 launchPos,
        Vector3 lzPos,
        int targetZoneId,
        int transportCount,
        int escortCount,
        List<Aircraft> spawnedTransportsOut,
        List<Aircraft> spawnedEscortsOut,
        out int queuedCount,
        Action<Aircraft, bool> onDelayedSpawn)
    {
        queuedCount = 0;
        if (!GameAccess.IsServer() || !Available || hq == null ||
            NetworkSceneSingleton<Spawner>.i == null || Datum.origin == null)
            return false;

        int pendingTransports = 0;
        foreach (PendingWarAssaultSpawn p in pendingWarAssaultSpawns)
            if (!p.IsEscort) pendingTransports++;

        int room = MaxActiveWarAssaults - (warAssaults.Count + pendingTransports);
        if (room <= 0)
            return false;

        AircraftDefinition transportDef = ResolveWarHeliDefinition();
        if (transportDef == null || transportDef.unitPrefab == null)
            return false;

        int transportsWanted = Mathf.Clamp(transportCount, 1, Mathf.Min(4, room));
        int escortsWanted = Mathf.Clamp(escortCount, 0, 2);

        Vector3 lzLocal = SnapToGround(lzPos);
        Vector3 launchLocal = launchPos;
        Vector3 flatToLz = lzLocal - launchLocal;
        flatToLz.y = 0f;
        if (flatToLz.sqrMagnitude < 50f * 50f)
        {
            Airbase nearest = FindNearestAirbase(lzLocal, hq);
            Vector3 backDir = nearest != null
                ? (nearest.transform.position - lzLocal)
                : Vector3.back;
            backDir.y = 0f;
            if (backDir.sqrMagnitude < 1f) backDir = Vector3.back;
            launchLocal = lzLocal + backDir.normalized * 600f;
            flatToLz = lzLocal - launchLocal;
            flatToLz.y = 0f;
        }

        Vector3 homeGround = SnapToGround(launchLocal);
        Vector3 fwd = flatToLz.sqrMagnitude > 1f ? flatToLz.normalized : Vector3.forward;
        Vector3 right = Vector3.Cross(Vector3.up, fwd).normalized;
        Quaternion rot = Quaternion.LookRotation(fwd, Vector3.up);
        GlobalPosition homeGlobal = homeGround.ToGlobalPosition();
        LiveryKey transportLivery = PickWarLivery(transportDef, hq);
        Loadout transportLoadout = PickWarAssaultLoadout(transportDef);
        float routeM = Vector3.Distance(homeGround, lzLocal);
        float deadline = Time.time + Mathf.Max(90f, routeM / WarAssaultCruiseMps * 2.0f + 90f);

        // Spawn transport #0 synchronously on frame 0; queue ships 1..N-1 (1 ship/frame) to prevent hitching.
        Aircraft leadTransport = SpawnSingleWarAssaultTransport(
            hq, transportDef, transportLoadout, transportLivery,
            homeGround, lzLocal, fwd, right, rot, homeGlobal, targetZoneId, deadline, slotIndex: 0);

        if (leadTransport == null)
            return false;

        if (spawnedTransportsOut != null) spawnedTransportsOut.Add(leadTransport);

        for (int t = 1; t < transportsWanted; t++)
        {
            pendingWarAssaultSpawns.Enqueue(new PendingWarAssaultSpawn
            {
                TargetZoneId = targetZoneId,
                OwnerHq = hq,
                LeadTransport = leadTransport,
                Definition = transportDef,
                Loadout = transportLoadout,
                FuelLevel = 1f,
                Livery = transportLivery,
                HomeGround = homeGround,
                LzLocal = lzLocal,
                Fwd = fwd,
                Right = right,
                Rotation = rot,
                HomeGlobal = homeGlobal,
                Deadline = deadline,
                IsEscort = false,
                SlotIndex = t,
                OnSpawned = onDelayedSpawn,
            });
            queuedCount++;
        }

        int queuedEscorts = 0;
        if (escortsWanted > 0)
        {
            AircraftDefinition gunshipDef = ResolveWarGunshipDefinition();
            if (gunshipDef != null && gunshipDef.unitPrefab != null)
            {
                LiveryKey gunshipLivery = PickWarLivery(gunshipDef, hq);
                Loadout gunshipLoadout = PickWarGunshipLoadout(gunshipDef, hq);
                float gunshipFuel = gunshipDef.aircraftParameters != null ? gunshipDef.aircraftParameters.DefaultFuelLevel : 1f;

                for (int e = 0; e < escortsWanted; e++)
                {
                    pendingWarAssaultSpawns.Enqueue(new PendingWarAssaultSpawn
                    {
                        TargetZoneId = targetZoneId,
                        OwnerHq = hq,
                        LeadTransport = leadTransport,
                        Definition = gunshipDef,
                        Loadout = gunshipLoadout,
                        FuelLevel = gunshipFuel,
                        Livery = gunshipLivery,
                        HomeGround = homeGround,
                        LzLocal = lzLocal,
                        Fwd = fwd,
                        Right = right,
                        Rotation = rot,
                        HomeGlobal = homeGlobal,
                        Deadline = deadline,
                        IsEscort = true,
                        SlotIndex = e,
                        OnSpawned = onDelayedSpawn,
                    });
                    queuedCount++;
                    queuedEscorts++;
                }
            }
        }

        Plugin.Logger?.LogInfo(
            $"[AIR ASSAULT] Launching {transportsWanted}x {transportDef.jsonKey} + {queuedEscorts}x escort gunships (1/frame staggered) for zone {targetZoneId} ({routeM:0} m to LZ).");
        return true;
    }

    private Aircraft SpawnSingleWarAssaultTransport(
        FactionHQ hq,
        AircraftDefinition transportDef,
        Loadout transportLoadout,
        LiveryKey transportLivery,
        Vector3 anchorGround,
        Vector3 lzLocal,
        Vector3 fwd,
        Vector3 right,
        Quaternion rot,
        GlobalPosition homeGlobal,
        int targetZoneId,
        float deadline,
        int slotIndex)
    {
        if (NetworkSceneSingleton<Spawner>.i == null || hq == null || transportDef == null || transportDef.unitPrefab == null)
            return null;

        // Heavy-stream trail spacing (120 m aft, 10 m vertical stack) to prevent rotor collisions.
        Vector3 trailOffset = -fwd * (120f * slotIndex) + right * ((slotIndex & 1) == 0 ? 0f : 35f);
        Vector3 slotGround = SnapToGround(anchorGround + trailOffset);
        float spawnY = Mathf.Max(slotGround.y, Datum.LocalSeaY) + WarAssaultLaunchAltM + 10f * slotIndex;
        GlobalPosition spawnGlobal = new Vector3(slotGround.x, spawnY, slotGround.z).ToGlobalPosition();

        Vector3 lzSpread = slotIndex == 0
            ? lzLocal
            : SnapToGround(lzLocal + right * (((slotIndex & 1) == 1 ? 1f : -1f) * 55f) - fwd * (30f * slotIndex));
        GlobalPosition lzGlobal = lzSpread.ToGlobalPosition();

        Aircraft heli = NetworkSceneSingleton<Spawner>.i.SpawnAircraft(
            null,
            transportDef.unitPrefab,
            transportLoadout,
            1f,
            transportLivery,
            spawnGlobal,
            rot,
            fwd * 28f,
            null,
            hq,
            "BS_WAR_AIRASSAULT_" + targetZoneId + "_" + (++warAssaultSerial),
            1f,
            0.7f);

        if (heli == null || heli.pilots == null || heli.pilots.Length == 0 || heli.pilots[0] == null)
        {
            DespawnWarAssaultHeli(heli);
            return null;
        }

        bool tookFromStock = hq.GetUnitSupply(transportDef) > 0;
        if (tookFromStock)
            hq.ModifyUnitSupply(transportDef, -1);

        var flight = new WarAssaultPilotState(heli.pilots[0]);
        flight.SetGoal(lzGlobal, "War Air Assault");
        flight.Keep(heli);

        warAssaults.Add(new WarAssaultMission
        {
            TargetZoneId = targetZoneId,
            OwnerHq = hq,
            HomeGlobal = homeGlobal,
            LzGlobal = lzGlobal,
            Heli = heli,
            Flight = flight,
            Stage = WarAssaultStage.Inserting,
            Deadline = deadline,
            NearLzSince = 0f,
            FromStock = tookFromStock ? transportDef : null,
        });

        return heli;
    }

    private void StepOnePendingWarAssaultSpawn()
    {
        if (pendingWarAssaultSpawns.Count == 0)
            return;

        PendingWarAssaultSpawn item = pendingWarAssaultSpawns.Dequeue();
        Aircraft spawned = null;

        if (Available && item.OwnerHq != null && NetworkSceneSingleton<Spawner>.i != null &&
            Datum.origin != null && item.Definition != null && item.Definition.unitPrefab != null)
        {
            Vector3 anchorGround = item.HomeGround;
            if (item.LeadTransport != null && !item.LeadTransport.disabled)
                anchorGround = SnapToGround(item.LeadTransport.GlobalPosition().ToLocalPosition());

            if (!item.IsEscort)
            {
                if (warAssaults.Count < MaxActiveWarAssaults)
                {
                    spawned = SpawnSingleWarAssaultTransport(
                        item.OwnerHq, item.Definition, item.Loadout, item.Livery,
                        anchorGround, item.LzLocal, item.Fwd, item.Right, item.Rotation,
                        item.HomeGlobal, item.TargetZoneId, item.Deadline, item.SlotIndex);
                }
            }
            else
            {
                float flankSign = item.SlotIndex % 2 == 0 ? -1f : 1f;
                Vector3 escortOffset = item.Right * (flankSign * 110f) - item.Fwd * (65f + 45f * (item.SlotIndex / 2));
                Vector3 escortGround = SnapToGround(anchorGround + escortOffset);
                float escortY = Mathf.Max(escortGround.y, Datum.LocalSeaY) + WarAssaultLaunchAltM + 25f;
                GlobalPosition escortGlobal = new Vector3(escortGround.x, escortY, escortGround.z).ToGlobalPosition();

                Aircraft gunship = NetworkSceneSingleton<Spawner>.i.SpawnAircraft(
                    null,
                    item.Definition.unitPrefab,
                    item.Loadout,
                    item.FuelLevel,
                    item.Livery,
                    escortGlobal,
                    item.Rotation,
                    item.Fwd * 32f,
                    null,
                    item.OwnerHq,
                    "BS_WAR_ASSAULTESCORT_" + item.TargetZoneId + "_" + (++warAssaultSerial),
                    1f,
                    0.75f);

                if (gunship == null || gunship.pilots == null || gunship.pilots.Length == 0 || gunship.pilots[0] == null)
                {
                    DespawnWarAssaultHeli(gunship);
                }
                else
                {
                    if (item.OwnerHq.GetUnitSupply(item.Definition) > 0)
                        item.OwnerHq.ModifyUnitSupply(item.Definition, -1);
                    spawned = gunship;
                }
            }
        }

        item.OnSpawned?.Invoke(spawned, item.IsEscort);
    }

    private void Update()
    {
        if (!GameAccess.IsServer()) return;

        if (pendingWarAssaultSpawns.Count > 0)
            StepOnePendingWarAssaultSpawn();

        if (warAssaults.Count == 0) return;

        float now = Time.time;
        for (int i = warAssaults.Count - 1; i >= 0; i--)
        {
            WarAssaultMission m = warAssaults[i];
            if (m.Stage == WarAssaultStage.Inserting)
            {
                if (m.Heli == null || m.Heli.disabled || m.OwnerHq == null || m.Heli.NetworkHQ != m.OwnerHq)
                {
                    Plugin.Logger?.LogInfo($"[AIR ASSAULT] Insertion helo for zone {m.TargetZoneId} lost en route — air assault failed.");
                    warAssaults.RemoveAt(i);
                    continue;
                }
                if (now >= m.Deadline)
                {
                    Plugin.Logger?.LogInfo($"[AIR ASSAULT] Insertion helo for zone {m.TargetZoneId} timed out — aborting to RTB.");
                    m.Stage = WarAssaultStage.Returning;
                    m.Flight.SetGoal(m.HomeGlobal, "Air Assault RTB");
                    if (!UnitControlState.IsUnitPossessed(m.Heli.persistentID))
                        m.Flight.Keep(m.Heli);
                    m.Deadline = now + WarAssaultRtbTimeoutS;
                    continue;
                }

                if (UnitControlState.IsUnitPossessed(m.Heli.persistentID))
                    continue;

                m.Flight.Keep(m.Heli);
                GlobalPosition pos = m.Heli.GlobalPosition();
                float dx = pos.x - m.LzGlobal.x;
                float dz = pos.z - m.LzGlobal.z;
                float dSq = dx * dx + dz * dz;

                if (dSq <= WarAssaultApproachRadiusM * WarAssaultApproachRadiusM)
                {
                    if (m.NearLzSince <= 0f) m.NearLzSince = now;
                    bool settled = (dSq <= WarAssaultDropRadiusM * WarAssaultDropRadiusM && m.Heli.radarAlt <= WarAssaultDropAltM) ||
                        (now - m.NearLzSince >= WarAssaultHoverDropSeconds);
                    if (settled)
                    {
                        CompleteWarAirAssaultDrop(m);
                        m.Stage = WarAssaultStage.Returning;
                        m.Flight.SetGoal(m.HomeGlobal, "Air Assault RTB");
                        if (!UnitControlState.IsUnitPossessed(m.Heli.persistentID))
                            m.Flight.Keep(m.Heli);
                        m.Deadline = now + WarAssaultRtbTimeoutS;
                    }
                }
                else
                {
                    m.NearLzSince = 0f;
                }
                continue;
            }

            if (m.Heli == null || m.Heli.disabled)
            {
                warAssaults.RemoveAt(i);
                continue;
            }

            // A taken-over helicopter is the player's: no autopilot, no return credit, no despawn.
            if (m.Heli.Player != null || UnitControlState.IsUnitPossessed(m.Heli.persistentID))
                continue;

            m.Flight.Keep(m.Heli);
            GlobalPosition cur = m.Heli.GlobalPosition();
            float hx = cur.x - m.HomeGlobal.x;
            float hz = cur.z - m.HomeGlobal.z;
            bool landedHome = hx * hx + hz * hz <= WarAssaultRtbRadiusM * WarAssaultRtbRadiusM && m.Heli.radarAlt <= 8f;
            if (landedHome || now >= m.Deadline)
            {
                // The game's own return credit; a free airframe must not turn into stock.
                if (m.FromStock != null && m.OwnerHq != null) m.OwnerHq.AddSupplyUnit(m.FromStock, 1);
                DespawnWarAssaultHeli(m.Heli);
                warAssaults.RemoveAt(i);
            }
        }
    }

    private void CompleteWarAirAssaultDrop(WarAssaultMission m)
    {
        if (m.OwnerHq == null || m.Heli == null) return;

        Vector3 dropLocal = SnapToGround(m.Heli.GlobalPosition().ToLocalPosition());
        if (dropLocal.y <= Datum.LocalSeaY + 0.5f)
            dropLocal = SnapToGround(m.LzGlobal.ToLocalPosition());

        GlobalPosition dropGlobal = dropLocal.ToGlobalPosition();
        Landed?.Invoke(m.OwnerHq.GetInstanceID(), dropGlobal.x, dropGlobal.z, 0);

        Airbase nearestAny = FindNearestAirbase(dropLocal, m.OwnerHq);
        ZoneGarrisonManager garrisons = ZoneGarrisonManager.Instance;
        bool deployed = false;

        if (garrisons != null)
        {
            if (garrisons.TryFindEnemyStrongpointNear(dropLocal, 120f, m.OwnerHq, out GameObject enemyShell) &&
                garrisons.TryStartBreach(enemyShell, m.OwnerHq, TroopDeploymentMath.DefaultSquadSize))
            {
                deployed = true;
            }
            if (!deployed && garrisons.TryOccupyNearbyBuilding(dropLocal, 120f, m.OwnerHq))
                deployed = true;
            if (!deployed && garrisons.TryDeployEncampment(dropLocal, m.OwnerHq, nearestAny, TroopDeploymentMath.DefaultSquadSize, 1))
                deployed = true;
        }
        else
        {
            deployed = InfantryEncampmentBuilder.DeployRappelEncampment(dropLocal, m.OwnerHq, nearestAny);
        }

        Plugin.Logger?.LogInfo(deployed
            ? $"[AIR ASSAULT] War helo inserted assault squad at zone {m.TargetZoneId} ({dropGlobal.x:0}, {dropGlobal.z:0})."
            : $"[AIR ASSAULT] War helo reached zone {m.TargetZoneId} LZ but no buildable ground position was available.");
    }

    private AircraftDefinition ResolveWarHeliDefinition()
    {
        Encyclopedia enc = Encyclopedia.i;
        if (enc == null || enc.aircraft == null) return null;
        if (ReferenceEquals(enc, cachedWarHeliEncyclopedia) && cachedWarHeliDef != null)
            return cachedWarHeliDef;

        cachedWarHeliEncyclopedia = enc;
        cachedWarHeliDef = null;

        // Exact UtilityHelo1 key first, then Ibis/VTOL key fallback.
        for (int k = 0; k < WarHeliKeys.Length; k++)
        {
            string wanted = WarHeliKeys[k];
            for (int i = 0; i < enc.aircraft.Count; i++)
            {
                AircraftDefinition a = enc.aircraft[i];
                if (a == null || a.unitPrefab == null || a.disabled) continue;
                string key = a.jsonKey ?? string.Empty;
                string name = a.unitName ?? string.Empty;
                if (k == 0 && string.Equals(key, wanted, StringComparison.OrdinalIgnoreCase))
                {
                    cachedWarHeliDef = a;
                    return a;
                }
                if (key.IndexOf(wanted, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf(wanted, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    cachedWarHeliDef = a;
                    return a;
                }
            }
        }

        // Generic VTOL/helo fallback by near-zero takeoff speed.
        for (int i = 0; i < enc.aircraft.Count; i++)
        {
            AircraftDefinition a = enc.aircraft[i];
            if (a != null && a.unitPrefab != null && !a.disabled &&
                a.aircraftParameters != null && a.aircraftParameters.takeoffSpeed < 5f)
            {
                cachedWarHeliDef = a;
                return a;
            }
        }
        return null;
    }

    private AircraftDefinition ResolveWarGunshipDefinition()
    {
        Encyclopedia enc = Encyclopedia.i;
        if (enc == null || enc.aircraft == null) return null;
        if (ReferenceEquals(enc, cachedWarGunshipEncyclopedia) && cachedWarGunshipDef != null)
            return cachedWarGunshipDef;

        cachedWarGunshipEncyclopedia = enc;
        cachedWarGunshipDef = null;

        for (int k = 0; k < WarGunshipKeys.Length; k++)
        {
            string wanted = WarGunshipKeys[k];
            for (int i = 0; i < enc.aircraft.Count; i++)
            {
                AircraftDefinition a = enc.aircraft[i];
                if (a == null || a.unitPrefab == null || a.disabled) continue;
                string key = a.jsonKey ?? string.Empty;
                string name = a.unitName ?? string.Empty;
                if (k == 0 && string.Equals(key, wanted, StringComparison.OrdinalIgnoreCase))
                {
                    cachedWarGunshipDef = a;
                    return a;
                }
                if (key.IndexOf(wanted, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf(wanted, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    cachedWarGunshipDef = a;
                    return a;
                }
            }
        }

        // Generic rotary attack fallback: vertical takeoff, not a sling transport, strong anti-surface role.
        AircraftDefinition best = null;
        float bestAntiSurface = 0.25f;
        for (int i = 0; i < enc.aircraft.Count; i++)
        {
            AircraftDefinition a = enc.aircraft[i];
            if (a == null || a.unitPrefab == null || a.disabled || a.CanSlingLoad) continue;
            if (a.aircraftParameters == null || a.aircraftParameters.takeoffSpeed >= 5f) continue;
            if (a == cachedWarHeliDef) continue;
            if (a.roleIdentity.antiSurface > bestAntiSurface)
            {
                bestAntiSurface = a.roleIdentity.antiSurface;
                best = a;
            }
        }
        cachedWarGunshipDef = best;
        return best;
    }

    private static LiveryKey PickWarLivery(AircraftDefinition def, FactionHQ hq)
    {
        if (def == null || def.aircraftParameters == null || def.aircraftParameters.liveries == null ||
            def.aircraftParameters.liveries.Count == 0 || hq == null || hq.faction == null)
            return default;
        int idx = def.aircraftParameters.GetRandomLiveryForFaction(hq.faction);
        return new LiveryKey(idx);
    }

    private static Loadout PickWarGunshipLoadout(AircraftDefinition def, FactionHQ hq)
    {
        if (def == null || def.aircraftParameters == null || def.aircraftParameters.StandardLoadouts == null)
            return null;

        Aircraft template = def.unitPrefab != null ? def.unitPrefab.GetComponent<Aircraft>() : null;
        WeaponManager wm = template != null ? template.weaponManager : null;
        StandardLoadout[] std = def.aircraftParameters.StandardLoadouts;

        Loadout firstAllowed = null;
        for (int i = 0; i < std.Length; i++)
        {
            StandardLoadout s = std[i];
            if (s == null || s.disabled || s.loadout == null) continue;
            if (wm != null && hq != null && !s.AllowedByHQ(wm, hq)) continue;
            if (firstAllowed == null) firstAllowed = s.loadout;
            string n = s.Name ?? string.Empty;
            if (n.IndexOf("cas", StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("armor", StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("strike", StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("escort", StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("multi", StringComparison.OrdinalIgnoreCase) >= 0)
                return s.loadout;
        }
        return firstAllowed;
    }

    private static Loadout PickWarAssaultLoadout(AircraftDefinition def)
    {
        StandardLoadout[] std = def != null && def.aircraftParameters != null
            ? def.aircraftParameters.StandardLoadouts
            : null;
        if (std == null) return null;

        Loadout firstValid = null;
        for (int i = 0; i < std.Length; i++)
        {
            StandardLoadout s = std[i];
            if (s == null || s.disabled || s.loadout == null) continue;
            if (firstValid == null) firstValid = s.loadout;
            string n = s.Name ?? string.Empty;
            if (n.IndexOf("troop", StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("infantry", StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("assault", StringComparison.OrdinalIgnoreCase) >= 0)
                return s.loadout;
        }
        return firstValid;
    }

    private static Vector3 SnapToGround(Vector3 localPos)
    {
        Vector3 probe = new Vector3(localPos.x, Datum.LocalSeaY + 4000f, localPos.z);
        if (Physics.Raycast(probe, Vector3.down, out RaycastHit hit, 8000f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore))
            return new Vector3(localPos.x, Mathf.Max(hit.point.y, Datum.LocalSeaY), localPos.z);
        return new Vector3(localPos.x, Mathf.Max(localPos.y, Datum.LocalSeaY), localPos.z);
    }

    private static void DespawnWarAssaultHeli(Aircraft heli)
    {
        if (heli == null || heli.Player != null || !GameAccess.IsServer()) return;
        if (NetworkManagerNuclearOption.i == null || NetworkManagerNuclearOption.i.ServerObjectManager == null) return;
        NetworkManagerNuclearOption.i.ServerObjectManager.Destroy(heli.Identity, true);
    }

    private sealed class WarAssaultPilotState : PilotBaseState
    {
        private const float SettleRadiusM = 280f;
        private const float ApproachFloorM = 35f;

        private float hoverHeight = 20f;
        private float dispenserPickedAt = -10f;
        private bool flareThreat;

        internal GlobalPosition Goal { get; private set; }

        internal WarAssaultPilotState(Pilot ownerPilot)
        {
            Initialize(ownerPilot);
            pilot = ownerPilot;
        }

        internal void SetGoal(GlobalPosition goal, string label)
        {
            Goal = goal;
            stateDisplayName = label;
        }

        internal void Keep(Aircraft heli)
        {
            // A takeover puts a player on the aircraft; it takes no unit control lease.
            if (heli == null || heli.Player != null) return;
            Pilot p = heli.pilots != null && heli.pilots.Length > 0 ? heli.pilots[0] : null;
            if (p != null && !ReferenceEquals(p.currentState, this))
                p.SwitchState(this);
        }

        public override void EnterState(Pilot p)
        {
            pilot = p;
            aircraft = p != null ? p.aircraft : null;
            if (aircraft == null) return;
            controlInputs = aircraft.GetInputs();
            aircraft.SetFlightAssistToDefault();
            aircraft.SetGear(false);
        }

        public override void UpdateState(Pilot p) { }

        public override void LeaveState() { }

        public override void FixedUpdateState(Pilot p)
        {
            if (aircraft == null || aircraft.autopilot == null) return;
            RunCountermeasures();

            GlobalPosition selfPos = aircraft.GlobalPosition();
            Vector3 to = Goal - selfPos;
            to.y = 0f;
            float dist = to.magnitude;
            AircraftParameters parms = aircraft.GetAircraftParameters();
            float alt = parms != null ? parms.minimumRadarAlt : 50f;
            if (dist < 1500f) alt = Mathf.Max(alt * 0.35f, ApproachFloorM);

            bool gear = dist < 1000f;
            if (aircraft.gearDeployed != gear) aircraft.SetGear(gear);
            aircraft.SetFlightAssist(enabled: true);

            if (dist >= SettleRadiusM)
            {
                ControlsFilter filter = aircraft.GetControlsFilter();
                if (aircraft.IsAutoHoverEnabled() && filter != null)
                    filter.SetAutoHover(enabled: false);
                hoverHeight = 20f;
                aircraft.autopilot.AutoAim(Goal, alt, Vector3.zero, Vector3.zero, followTerrain: dist > 200f);
                return;
            }

            if (!aircraft.IsAutoHoverEnabled())
            {
                ControlsFilter filter = aircraft.GetControlsFilter();
                if (filter != null) filter.SetAutoHover(enabled: true);
                aircraft.SetFlightAssist(enabled: false);
            }

            hoverHeight = dist > 25f ? 20f : Mathf.Max(2f, hoverHeight - 2f * Time.fixedDeltaTime);
            Vector3 facing = dist > 50f
                ? Goal - selfPos
                : (aircraft.cockpit != null && aircraft.cockpit.xform != null ? aircraft.cockpit.xform.forward : aircraft.transform.forward);
            aircraft.autopilot.Hover(Goal, hoverHeight, facing);

            if (aircraft.radarAlt < 2.5f && controlInputs != null)
            {
                controlInputs.brake = 1f;
                controlInputs.throttle = 0f;
                controlInputs.pitch = 0f;
                controlInputs.yaw = 0f;
                controlInputs.roll = 0f;
            }
        }

        private void RunCountermeasures()
        {
            MissileWarning warning = aircraft.GetMissileWarningSystem();
            CountermeasureManager cm = aircraft.countermeasureManager;
            if (warning == null || cm == null) return;

            if (warning.knownMissiles == null || warning.knownMissiles.Count == 0)
            {
                if (aircraft.countermeasureTrigger)
                    aircraft.Countermeasures(active: false, cm.activeIndex);
                return;
            }

            if (Time.timeSinceLevelLoad - dispenserPickedAt > 2f)
            {
                dispenserPickedAt = Time.timeSinceLevelLoad;
                flareThreat = cm.ChooseCountermeasure(warning.knownMissiles[0]) == "IR";
            }

            if (flareThreat && !aircraft.countermeasureTrigger)
                aircraft.Countermeasures(active: true, cm.activeIndex);
        }
    }

    internal bool IsLocalRopeActive(out float remainingSeconds, out bool isExfil)
    {
        float now = Time.time;
        if (localRopeEndAt > now)
        {
            remainingSeconds = localRopeEndAt - now;
            isExfil = localRopeExfil;
            return true;
        }
        remainingSeconds = 0f;
        isExfil = false;
        return false;
    }

    public void DeployFromWeaponStation(Aircraft aircraft, MountedTroops mountedTroops, WeaponStation station, Unit target, GlobalPosition aimpoint)
    {
        if (aircraft == null) return;

        if (nextDropTimes.TryGetValue(aircraft.GetInstanceID(), out float readyAt) && Time.time < readyAt)
            return;

        AircraftDefinition def = aircraft.definition as AircraftDefinition;
        string name = def != null ? (def.unitName ?? def.jsonKey ?? "") : aircraft.name ?? "";

        if (mountedTroops == null)
            mountedTroops = aircraft.GetComponentInChildren<MountedTroops>();

        bool halo = IsHalo(mountedTroops);
        if (!halo && !IsIbis(name, def)) return;

        int needed = halo ? 1 : TroopDeploymentMath.DefaultSquadSize;
        if (station != null)
            foreach (Weapon weapon in station.Weapons)
                if (weapon is MountedTroops troops && troops.IsAttached() && troops.ammo >= needed && IsHalo(troops) == halo)
                {
                    mountedTroops = troops;
                    break;
                }
        int aboard = mountedTroops != null ? Mathf.Max(0, mountedTroops.ammo) : 0;
        if (aboard < needed)
        {
            NotifyDropOutcome(aircraft, HudTone.Warning, "AIR ASSAULT UNAVAILABLE", "OUT OF INFANTRY. REARM AT AIRBASE");
            Plugin.Logger.LogInfo($"[Air Assault] Cannot deploy: {aboard} infantry remaining aboard {name}! Rearm at an airbase.");
            return;
        }

        if (halo)
            DeployHalo(aircraft, mountedTroops, station, aboard, target, aimpoint);
        else
            DeployFastRope(aircraft, mountedTroops, station);
    }

    private static bool IsHalo(MountedTroops troops) =>
        CargoStationRead.Mount(troops) is WeaponMount mount &&
        (mount.jsonKey == HaloMountKey || mount.jsonKey == Halo8MountKey);

    private void DeployHalo(Aircraft aircraft, MountedTroops troops, WeaponStation station, int aboard, Unit target, GlobalPosition aimpoint)
    {
        int desired = urban != null ? urban.TroopsPerDeploy.Value : TroopDeploymentMath.DefaultSquadSize;
        int dropCount = TroopDeploymentMath.ComputeDropSize(aboard, Mathf.Clamp(desired, 2, HaloGlidePlan.MaxJumpers));
        Vector3 velocity = aircraft.rb != null ? aircraft.rb.linearVelocity : aircraft.transform.forward * 60f;

        Vector3 exit = ComputeCargoDropExitPosition(aircraft, dropCount) + velocity * HaloRampSeconds;

        bool onZone = LandingZones.TryGet(aircraft, out GlobalPosition zone);
        Vector3? aim = onZone ? zone.AsVector3() : HaloAim(aircraft, target, aimpoint);
        HaloGlidePlan plan = HaloGlidePlan.Build(exit.ToGlobalPosition().AsVector3(), velocity, aim, HaloGroundAt, dropCount);
        ConsumeTroops(aircraft, troops, station, dropCount);
        Throttle(aircraft, MinFireInterval);
        Vector3 landing = plan.StickLanding;
        Plugin.Logger.LogInfo($"[AIRBORNE] HALO stick of {dropCount} away from {aircraft.name}: " +
            (onZone ? "gliding onto the landing zone" : aim.HasValue ? "gliding onto the designated target" : "no designation, gliding down the heading") +
            $" ({(plan.LowDrop ? "low drop, canopies off the ramp" : "wingsuit glide")}), on the ground in {plan.TotalSeconds:0} s. {troops.ammo} aboard.");

        if (GameAccess.IsServer())
        {
            FactionHQ owner = aircraft.NetworkHQ;
            Airbase airbase = FindNearestAirbase(aircraft.transform.position, owner);
            var ground = new GlobalPosition(landing.x, landing.y, landing.z);

            Schedule(HaloRampSeconds + plan.FirstLandingSeconds, () => ResolveParadrop(ground, owner, airbase, dropCount, aircraft));
        }

        if (GameManager.IsHeadless) return;
        BeginCargoAccess(aircraft, ResolveCargoDoors(aircraft, troops));
        AirAssaultVisuals.SpawnHaloDrop(plan, HaloRampSeconds, aircraft);
    }

    private static Vector3? HaloAim(Aircraft aircraft, Unit target, GlobalPosition aimpoint)
    {
        if (target != null && !target.disabled)
            return target.GlobalPosition().AsVector3();

        Vector3 point = aimpoint.AsVector3();
        Vector3 self = aircraft.GlobalPosition().AsVector3();
        if (point.sqrMagnitude > 1f && new Vector2(point.x - self.x, point.z - self.z).sqrMagnitude > 200f * 200f)
            return point;
        return null;
    }

    internal static float HaloGroundAt(Vector3 global)
    {
        Vector3 local = new GlobalPosition(global.x, global.y, global.z).ToLocalPosition();
        float sea = new Vector3(local.x, Datum.LocalSeaY, local.z).ToGlobalPosition().AsVector3().y;
        var from = new Vector3(local.x, Datum.LocalSeaY + 9000f, local.z);
        if (Physics.Raycast(from, Vector3.down, out RaycastHit hit, 12000f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore))
            return Mathf.Max(sea, hit.point.ToGlobalPosition().AsVector3().y);
        return sea;
    }

    private void ResolveParadrop(GlobalPosition landing, FactionHQ owner, Airbase airbase, int troopCount, Aircraft launcher)
    {
        ZoneGarrisonManager garrisons = ZoneGarrisonManager.Instance;
        if (owner == null || garrisons == null) return;

        Vector3 point = landing.ToLocalPosition();
        int minTier = troopCount >= 16 ? 4 : troopCount >= 8 ? 2 : 1;
        if (!Physics.Raycast(point + Vector3.up * 300f, Vector3.down, out RaycastHit hit, 6300f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore) ||
            hit.point.y <= Datum.LocalSeaY + 0.5f)
        {
            if (garrisons.TryDeployEncampment(point, owner, airbase, troopCount, minTier))
            {
                Landed?.Invoke(owner.GetInstanceID(), landing.x, landing.z, 0);
                NotifyResolved(launcher, HudTone.Info, "PARATROOPERS DOWN", "BEACHHEAD ESTABLISHED");
                return;
            }
            Plugin.Logger.LogInfo($"[Paratroopers] Stick of {troopCount} came down at sea near ({point.x:0}, {point.z:0}); no position established.");
            NotifyResolved(launcher, HudTone.Warning, "PARATROOPERS LOST", "WATER LANDING");
            return;
        }

        GameObject building = ResolveCivilianBuilding(hit.collider);
        int shellId = building != null ? building.GetInstanceID() : 0;
        Landed?.Invoke(owner.GetInstanceID(), landing.x, landing.z, shellId);

        if (garrisons.TryFindEnemyStrongpointNear(hit.point, 90f, owner, out GameObject enemyShell) &&
            garrisons.TryStartBreach(enemyShell, owner, troopCount))
        {
            NotifyResolved(launcher, HudTone.Info, "PARATROOPERS DOWN", "ASSAULTING ENEMY STRONGPOINT");
            return;
        }

        if (building != null && garrisons.TryOccupyBuilding(building, owner))
        {
            bool second = troopCount >= 12 && garrisons.TryOccupyNearbyBuilding(hit.point, 80f, owner);
            Plugin.Logger.LogInfo($"[AIR ASSAULT] Paratrooper squad ({troopCount} troops) secured and fortified building: {building.name}!");
            NotifyResolved(launcher, HudTone.Info, "PARATROOPERS DOWN", second ? "TWO ROOFTOPS FORTIFIED" : "ROOFTOP FORTIFIED");
            return;
        }

        if (garrisons.TryDeployEncampment(hit.point, owner, airbase, troopCount, minTier))
        {
            Plugin.Logger.LogInfo($"[AIR ASSAULT] Paratroopers ({troopCount} troops) established combat encampment at ({hit.point.x:0}, {hit.point.z:0})!");
            NotifyResolved(launcher, HudTone.Info, "PARATROOPERS DOWN", "OUTPOST ESTABLISHED");
        }
        else
        {
            Plugin.Logger.LogInfo($"[AIR ASSAULT] Paratroopers ({troopCount} troops) landed at ({hit.point.x:0}, {hit.point.z:0}) but found no position to hold.");
            NotifyResolved(launcher, HudTone.Caution, "PARATROOPERS DOWN", "NO POSITION AVAILABLE");
        }
    }

    /// <summary>A result only the host reaches: a joined pilot gets it from the host.</summary>
    private static void NotifyResolved(Aircraft launcher, HudTone tone, string title, string detail)
    {
        if (launcher != null) WarSpineService.NotifyPilot(launcher.Player, tone, title, detail, "urban.airborne");
        NotifyDropOutcome(launcher, tone, title, detail);
    }

    private static void NotifyDropOutcome(Aircraft launcher, HudTone tone, string title, string detail)
    {
        if (Application.isBatchMode || launcher == null) return;
        if (!GameManager.GetLocalAircraft(out Aircraft me) || me != launcher || me.Player == null) return;
        if (HudBus.Bound) HudBus.Notice("urban.airborne", tone, title, detail);
        else if (SceneSingleton<AircraftActionsReport>.i != null) SceneSingleton<AircraftActionsReport>.i.ReportText(title + " · " + detail, 5f);
    }

    private void DeployFastRope(Aircraft aircraft, MountedTroops troops, WeaponStation station)
    {
        Vector3 origin = aircraft.transform.position;
        if (DeckBelow(aircraft, out Ship ship, out _))
        {
            TryShipBoarding(aircraft, ship);
            return;
        }
        if (!Physics.Raycast(origin, Vector3.down, out RaycastHit hit, FastRopePlan.RappelMaxHeight + 400f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore))
        {
            NotifyDropOutcome(aircraft, HudTone.Caution, "FAST-ROPE ABORTED", "NO SURFACE BELOW HELICOPTER");
            Plugin.Logger.LogInfo("[Air Assault] Aborted: No surface detected below helicopter.");
            return;
        }
        if (hit.point.y <= Datum.LocalSeaY + 1f)
        {
            NotifyDropOutcome(aircraft, HudTone.Warning, "FAST-ROPE ABORTED", "CANNOT ROPE OVER WATER");
            Plugin.Logger.LogInfo("[Air Assault] Aborted: Cannot rope down over open water.");
            return;
        }

        float height = origin.y - hit.point.y;
        RopeMode? mode = FastRopePlan.ModeFor(height);
        if (mode == null)
        {
            NotifyDropOutcome(aircraft, HudTone.Caution, "OUT OF ROPE RANGE",
                $"ALT {height:0}M, NEED {FastRopePlan.MinHeight:0}-{FastRopePlan.RappelMaxHeight:0}M");
            Plugin.Logger.LogInfo($"[Air Assault] {height:0} m is out of rope range: fast-rope below {FastRopePlan.FastRopeMaxHeight:0} m, rappel below {FastRopePlan.RappelMaxHeight:0} m.");
            return;
        }

        GameObject shell = ResolveCivilianBuilding(hit.collider);
        int dropCount = TroopDeploymentMath.DefaultSquadSize;
        ConsumeTroops(aircraft, troops, station, dropCount);
        float descent = FastRopePlan.InsertionSeconds(mode.Value, height, dropCount);

        if (GameManager.GetLocalAircraft(out Aircraft me) && me == aircraft)
        {
            localRopeEndAt = Time.time + descent;
            localRopeExfil = false;
        }

        Throttle(aircraft, descent + 1f);
        HoverHold.Engage(aircraft, descent + 1f);
        string how = mode == RopeMode.FastRope ? "Fast-roping" : "Rappelling";
        Plugin.Logger.LogInfo($"[IBIS] {how} {dropCount} infantry {height:0} m down to ({hit.point.x:0}, {hit.point.z:0})" +
            (shell != null ? $" on {shell.name}" : "") + $"; off the ropes in {descent:0} s. {troops.ammo} infantry remaining aboard.");

        GlobalPosition landing = hit.point.ToGlobalPosition();
        if (GameAccess.IsServer())
        {
            FactionHQ owner = aircraft.NetworkHQ;
            Airbase airbase = FindNearestAirbase(origin, owner);
            int landingShellId = shell != null ? shell.GetInstanceID() : 0;
            Schedule(descent, () => ResolveFastRope(aircraft, owner, airbase, landing, shell, landingShellId, troops, dropCount));
        }

        if (GameManager.IsHeadless) return;
        BeginCargoAccess(aircraft, ResolveCargoDoors(aircraft, troops));
        AirAssaultVisuals.SpawnRopeInsertion(aircraft, mode.Value, height, hit.point, shell, dropCount);
    }

    private static bool DeckBelow(Aircraft aircraft, out Ship ship, out Vector3 deck)
    {
        ship = null;
        deck = default;
        int hitCount = Physics.RaycastNonAlloc(aircraft.transform.position, Vector3.down, DeckHitScratch,
            FastRopePlan.RappelMaxHeight + 10f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        for (int i = 1; i < hitCount; i++)
        {
            RaycastHit key = DeckHitScratch[i];
            int j = i - 1;
            while (j >= 0 && DeckHitScratch[j].distance > key.distance)
            {
                DeckHitScratch[j + 1] = DeckHitScratch[j];
                j--;
            }
            DeckHitScratch[j + 1] = key;
        }
        bool found = false;
        for (int i = 0; i < hitCount; i++)
        {
            RaycastHit hit = DeckHitScratch[i];
            if (hit.collider == null || AircraftParts.OwnerOf(hit.collider) == aircraft) continue;
            ship = hit.collider.GetComponentInParent<Ship>();
            deck = hit.point;
            found = ship != null;
            break;
        }
        if (hitCount > 0) Array.Clear(DeckHitScratch, 0, hitCount);
        return found;
    }

    private static bool TryShipBoarding(Aircraft aircraft, Ship ship)
    {
        NotifyDropOutcome(aircraft, HudTone.Caution, "SHIP BOARDING UNAVAILABLE", ship != null ? ship.name.ToUpperInvariant() : "");
        Plugin.Logger.LogInfo($"[Air Assault] Ship boarding ({ship.name}) is not available yet; the squad stays aboard {aircraft.name}.");
        return false;
    }

    private static MountedTroops Bench(Aircraft aircraft)
    {
        foreach (MountedTroops troops in AircraftParts.Find<MountedTroops>(aircraft, false))
            if (troops.IsAttached() && !IsHalo(troops) && troops.ammo < TroopDeploymentMath.DefaultSquadSize) return troops;
        return null;
    }

    internal static bool IsIbisAircraft(Aircraft aircraft)
    {
        if (aircraft == null) return false;
        AircraftDefinition def = aircraft.definition as AircraftDefinition;
        string name = def != null ? (def.unitName ?? def.jsonKey ?? "") : aircraft.name ?? "";
        return IsIbis(name, def);
    }

    public bool CanExfil(Aircraft aircraft)
    {
        if (aircraft == null || aircraft.disabled || aircraft.rb == null) return false;
        if (!IsIbisAircraft(aircraft) || aircraft.rb.linearVelocity.sqrMagnitude >= ExfilMaxSpeed * ExfilMaxSpeed || Bench(aircraft) == null)
            return false;
        Vector3 origin = aircraft.transform.position;
        if (!Physics.Raycast(origin, Vector3.down, out RaycastHit hit, FastRopePlan.RappelMaxHeight + 10f,
            PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore))
            return false;
        return FastRopePlan.ModeFor(origin.y - hit.point.y) != null;
    }

    public bool TryExfil(Aircraft aircraft, out Vector3 site, out int count, out float height)
    {
        site = default;
        count = 0;
        height = 0f;
        if (!GameAccess.IsServer() || !CanExfil(aircraft)) return false;
        Vector3 origin = aircraft.transform.position;
        if (!Physics.Raycast(origin, Vector3.down, out RaycastHit hit, FastRopePlan.RappelMaxHeight + 10f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore))
            return false;
        FactionHQ owner = aircraft.NetworkHQ;
        MountedTroops bench = Bench(aircraft);
        int missing = bench != null ? TroopDeploymentMath.DefaultSquadSize - bench.ammo : 0;
        if (missing <= 0) return false;

        bool found = InfantryEncampmentBuilder.PeekExfilSite(hit.point, ExfilRadius, owner, missing, out Vector3 centre, out int troops);
        if (!found)
        {
            troops = TroopDeploymentMath.DefaultSquadSize;
            found = ZoneGarrisonManager.Instance != null && ZoneGarrisonManager.Instance.PeekAssaultSite(hit.point, ExfilRadius, owner, out centre);
        }
        if (!found)
        {
            NotifyResolved(aircraft, HudTone.Caution, "NO EXFIL SQUAD BELOW", $"NONE WITHIN {ExfilRadius:0}M");
            Plugin.Logger.LogInfo($"[Air Assault] Exfil: no friendly squad position within {ExfilRadius:0} m below {aircraft.name}.");
            return false;
        }
        height = origin.y - hit.point.y;
        count = Mathf.Min(missing, Mathf.Max(1, troops));
        site = centre.ToGlobalPosition().AsVector3();
        Plugin.Logger.LogInfo($"[IBIS] Exfil: {count} infantry clipping onto the ropes of {aircraft.name}.");
        return true;
    }

    public void PlayExfil(Aircraft aircraft, Vector3 site, int count, float height)
    {
        MountedTroops bench = aircraft != null ? Bench(aircraft) : null;
        if (bench == null || count <= 0) return;
        float seconds = height / FastRopePlan.ReelSpeed + 25f;
        if (GameManager.GetLocalAircraft(out Aircraft me) && me == aircraft)
        {
            localRopeEndAt = Time.time + seconds;
            localRopeExfil = true;
        }
        Throttle(aircraft, seconds);
        HoverHold.Engage(aircraft, seconds);
        Vector3 localSite = new GlobalPosition(site.x, site.y, site.z).ToLocalPosition();
        if (GameAccess.IsServer())
        {
            FactionHQ owner = aircraft.NetworkHQ;
            Schedule(Mathf.Max(2f, seconds - 2f), () => CompleteExfil(aircraft, bench, owner, new GlobalPosition(site.x, site.y, site.z), count));
        }
        if (GameManager.IsHeadless) return;
        BeginCargoAccess(aircraft, ResolveCargoDoors(aircraft, bench));
        AirAssaultVisuals.SpawnRopeExtraction(aircraft, localSite, count, height);
    }

    private void CompleteExfil(Aircraft aircraft, MountedTroops bench, FactionHQ owner, GlobalPosition siteGlobal, int count)
    {
        if (aircraft == null || aircraft.disabled || aircraft.NetworkHQ != owner || bench == null)
        {
            NotifyResolved(aircraft, HudTone.Warning, "EXFIL ABORTED", "AIRCRAFT LOST OR SWITCHED SIDES");
            return;
        }
        Vector3 siteLocal = siteGlobal.ToLocalPosition();
        if (!WithinTether(aircraft, siteLocal, ExfilRadius + 25f))
        {
            NotifyResolved(aircraft, HudTone.Warning, "EXFIL ABORTED", "LEFT HOVER ZONE");
            return;
        }
        int missing = TroopDeploymentMath.DefaultSquadSize - bench.ammo;
        if (missing <= 0) return;
        bool released = InfantryEncampmentBuilder.TryRelease(siteLocal, ExfilRadius, owner, out _, out _, missing);
        if (!released && ZoneGarrisonManager.Instance != null)
            released = ZoneGarrisonManager.Instance.TryReleaseOccupation(siteLocal, ExfilRadius, owner, out _);
        if (!released)
        {
            NotifyResolved(aircraft, HudTone.Warning, "EXFIL ABORTED", "SQUAD LOST ON GROUND");
            return;
        }
        int add = Mathf.Min(missing, count);
        if (add > 0)
        {
            RefillTroops(aircraft, bench, add);
            SquadAboard?.Invoke(aircraft, add);
        }
        NotifyResolved(aircraft, HudTone.Info, "EXFIL COMPLETE", $"+{add} INFANTRY ABOARD");
    }

    private static bool WithinTether(Aircraft aircraft, Vector3 anchorLocal, float maxHorizontal)
    {
        if (aircraft == null || aircraft.disabled) return false;
        Vector3 delta = aircraft.transform.position - anchorLocal;
        float horizSq = delta.x * delta.x + delta.z * delta.z;
        return horizSq <= maxHorizontal * maxHorizontal && delta.y >= -5f && delta.y <= MaxTetherHeight;
    }

    private void ResolveFastRope(Aircraft aircraft, FactionHQ owner, Airbase airbase, GlobalPosition landing, GameObject shell, int landingShellId,
        MountedTroops troops, int dropCount)
    {
        if (owner == null) return;
        if (aircraft == null || aircraft.disabled || aircraft.NetworkHQ != owner)
        {
            Plugin.Logger.LogInfo("[AIR ASSAULT] Fast-rope insertion lost: the helicopter was lost before the squad reached the ground.");
            return;
        }
        Vector3 landingLocal = landing.ToLocalPosition();
        if (!WithinTether(aircraft, landingLocal, 45f))
        {
            // The squad never let go of the ropes, so it is still aboard.
            if (troops != null && troops.IsAttached())
            {
                RefillTroops(aircraft, troops, dropCount);
                SquadAboard?.Invoke(aircraft, dropCount);
            }
            NotifyResolved(aircraft, HudTone.Warning, "FAST-ROPE ABORTED", "HELICOPTER LEFT HOVER ZONE");
            Plugin.Logger.LogInfo("[AIR ASSAULT] Fast-rope insertion aborted: helicopter departed hover zone.");
            return;
        }
        if (landingShellId != 0 && (shell == null || !shell.activeInHierarchy ||
            shell.GetComponentInParent<Building>() is Building building && building.disabled))
        {
            NotifyResolved(aircraft, HudTone.Warning, "FAST-ROPE LOST", "TARGET BUILDING COLLAPSED");
            Plugin.Logger.LogInfo("[AIR ASSAULT] Fast-rope insertion lost: the target building fell during the descent.");
            return;
        }

        Vector3 global = landing.AsVector3();
        Landed?.Invoke(owner.GetInstanceID(), global.x, global.z, landingShellId);

        ZoneGarrisonManager garrisons = ZoneGarrisonManager.Instance;
        if (garrisons != null && garrisons.TryFindEnemyStrongpointNear(landingLocal, 90f, owner, out GameObject enemyShell) &&
            garrisons.TryStartBreach(enemyShell, owner, TroopDeploymentMath.DefaultSquadSize))
        {
            NotifyResolved(aircraft, HudTone.Info, "IBIS ASSAULT", "BREACHING ENEMY STRONGPOINT");
            return;
        }

        if (shell != null && garrisons != null && garrisons.TryOccupyBuilding(shell, owner))
        {
            NotifyResolved(aircraft, HudTone.Info, "IBIS INSERTION", "ROOFTOP STRONGPOINT FORTIFIED");
            Plugin.Logger.LogInfo($"[AIR ASSAULT] Roped squad secured and fortified building: {shell.name}!");
            return;
        }
        if (rappelWaves >= MaximumRappelWaves)
        {
            bool deployed = InfantryEncampmentBuilder.DeployRappelEncampment(landingLocal, owner, airbase);
            NotifyResolved(aircraft, deployed ? HudTone.Info : HudTone.Caution, "IBIS INSERTION",
                deployed ? "FIREBASE ESTABLISHED" : "NO POSITION AVAILABLE");
            Plugin.Logger.LogInfo(deployed
                ? "[AIR ASSAULT] Eight troops established MG / AT / AA / MG encampment."
                : "[AIR ASSAULT] Encampment placement unavailable after insertion.");
            return;
        }
        rappelWaves++;
        StartCoroutine(ResolveRappelCamps(aircraft, landingLocal, owner, airbase));
    }

    private IEnumerator ResolveRappelCamps(Aircraft aircraft, Vector3 position, FactionHQ owner, Airbase airbase)
    {
        bool placed = false;
        try
        {
            InfantryEncampmentBuilder.PruneFallenSites();
            placed = InfantryEncampmentBuilder.TryCreateRappelCamp(position, owner, airbase);
            yield return null;
        }
        finally
        {
            rappelWaves = Math.Max(0, rappelWaves - 1);
        }
        NotifyResolved(aircraft, placed ? HudTone.Info : HudTone.Caution, "IBIS INSERTION",
            placed ? "FIREBASE ESTABLISHED" : "NO POSITION AVAILABLE");
        Plugin.Logger.LogInfo(placed
            ? "[AIR ASSAULT] Eight troops established MG / AT / AA / MG encampment."
            : "[AIR ASSAULT] Encampment placement unavailable after insertion.");
    }

    private void Throttle(Aircraft aircraft, float seconds)
    {
        if (nextDropTimes.Count >= MaximumTrackedAircraft)
            nextDropTimes.Clear();
        nextDropTimes[aircraft.GetInstanceID()] = Time.time + seconds;
    }

    private void Schedule(float delay, Action outcome)
    {
        if (pendingDrops >= MaximumPendingDrops)
        {
            outcome();
            return;
        }
        pendingDrops++;
        StartCoroutine(ResolveLater(delay, outcome));
    }

    private static readonly WaitForSeconds CachedDelayStep = new WaitForSeconds(0.1f);

    private IEnumerator ResolveLater(float delay, Action outcome)
    {
        try
        {
            float endAt = Time.time + delay;
            while (Time.time < endAt)
                yield return CachedDelayStep;
        }
        finally
        {
            pendingDrops = Math.Max(0, pendingDrops - 1);
        }
        outcome();
    }

    private static void ConsumeTroops(Aircraft aircraft, MountedTroops troops, WeaponStation station, int count) =>
        ModifyTroopAmmo(aircraft, troops, station, -count);

    /// <summary>Client: the host has the squad back aboard; put it on this machine's copy too.</summary>
    internal void RefillFromHost(Aircraft aircraft, int count)
    {
        MountedTroops bench = Bench(aircraft);
        if (bench == null) return;
        int add = Mathf.Min(count, TroopDeploymentMath.DefaultSquadSize - bench.ammo);
        if (add > 0) RefillTroops(aircraft, bench, add);
    }

    private static void RefillTroops(Aircraft aircraft, MountedTroops troops, int count) =>
        ModifyTroopAmmo(aircraft, troops, troops.weaponStation, count);

    private static void ModifyTroopAmmo(Aircraft aircraft, MountedTroops troops, WeaponStation station, int signedDelta)
    {
        int prevAmmo = troops.ammo;
        troops.ammo = Mathf.Max(0, prevAmmo + signedDelta);
        int applied = troops.ammo - prevAmmo;
        float massDelta = applied * (troops.info != null ? troops.info.massPerRound : 0f);
        troops.mass += massDelta;
        Hardpoint hardpoint = troops.hardpoint;
        if (hardpoint != null) hardpoint.ModifyMass(massDelta);
        if (GameAccess.IsServer())
        {
            troops.captureStrength = troops.ammo;
            if (troops.captureActive && applied != 0) aircraft.ModifyCaptureStrength(applied);
        }

        // forceRenderingOff, not enabled: the SV-78 and CH-56 mounts keep their donor soldiers disabled, and a refill must not show them.
        if (troops.ammo == 0 || applied > 0)
        {
            bool hide = troops.ammo == 0;
            RendererScratch.Clear();
            troops.GetComponentsInChildren(true, RendererScratch);
            for (int i = 0; i < RendererScratch.Count; i++)
                RendererScratch[i].forceRenderingOff = hide;
            RendererScratch.Clear();
        }
        if (station != null) station.AccountAmmo();
    }

    // MountedTroops has no Rearm of its own, so a rearm on the ground puts the squad back here.
    internal static void RefillOnRearm(Unit unit)
    {
        // The game rearms on the ground only; an airborne rearm (SKYWELL) must not board troops.
        if (!(unit is Aircraft aircraft) || aircraft.radarAlt > 1f || aircraft.weaponStations == null) return;
        foreach (WeaponStation station in aircraft.weaponStations)
        {
            if (station == null || station.Weapons == null) continue;
            foreach (Weapon weapon in station.Weapons)
            {
                if (!(weapon is MountedTroops troops) || troops == null || !troops.IsAttached()) continue;
                WeaponMount mount = CargoStationRead.Mount(troops);
                MountedTroops full = mount != null && mount.prefab != null ? mount.prefab.GetComponentInChildren<MountedTroops>(true) : null;
                if (full == null || troops.ammo >= (int)full.captureStrength) continue;
                RefillTroops(aircraft, troops, (int)full.captureStrength - troops.ammo);
                station.Updated();
            }
        }
    }

    private static Vector3 ComputeCargoDropExitPosition(Aircraft aircraft, int dropCount)
    {
        if (aircraft == null) return Vector3.zero;

        Transform anchor = null;
        float rearOffset = Mathf.Lerp(0f, 2f, Mathf.InverseLerp(1, 16, dropCount));

        CargoRamp ramp = AircraftParts.First<CargoRamp>(aircraft);
        if (ramp != null && ramp.transform != null)
        {
            anchor = ramp.transform;
        }
        else
        {
            List<BayDoor> bayDoors = AircraftParts.Find<BayDoor>(aircraft);
            if (bayDoors != null && bayDoors.Count > 0)
            {
                float best = float.MaxValue;
                Vector3 aircraftPos = aircraft.transform.position;
                Vector3 forward = aircraft.transform.forward;
                for (int i = 0; i < bayDoors.Count; i++)
                {
                    if (bayDoors[i] == null) continue;
                    Transform candidate = bayDoors[i].transform;
                    if (candidate == null) continue;

                    float score = Vector3.Dot(candidate.position - aircraftPos, forward);
                    if (score < best)
                    {
                        best = score;
                        anchor = candidate;
                    }
                }
            }
        }

        if (anchor != null)
        {
            Vector3 backward = -aircraft.transform.forward * (2.2f + rearOffset * 0.4f);
            Vector3 dropOffset = backward - aircraft.transform.up * 0.55f;
            return anchor.position + dropOffset;
        }

        return aircraft.transform.position - aircraft.transform.forward * (9.5f + rearOffset * 0.5f) - aircraft.transform.up * 0.9f;
    }

    private static bool IsIbis(string name, AircraftDefinition def)
    {
        if (string.IsNullOrEmpty(name)) return false;
        if (name.Contains("tarantula", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("tarantulla", StringComparison.OrdinalIgnoreCase))
            return false;

        return name.Contains("ibis", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("utilityhelo", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("uh-90", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("uh-80", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("shearwater", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("sv-78", StringComparison.OrdinalIgnoreCase) ||
               (def != null && (def.CanSlingLoad || def.jsonKey == "BS_SV78Shearwater"));
    }

    internal static GameObject ResolveCivilianBuilding(Collider col)
    {
        if (col == null) return null;
        MapBuilding mb = col.GetComponentInParent<MapBuilding>();
        if (mb != null) return mb.gameObject;

        Building b = col.GetComponentInParent<Building>();
        if (b != null && b.definition is BuildingDefinition bDef && bDef.buildingType == BuildingType.CIV)
            return b.gameObject;

        return null;
    }

    private static Airbase FindNearestAirbase(Vector3 pos, FactionHQ owner)
    {
        if (FactionRegistry.airbaseLookup == null) return null;
        Airbase best = null;
        float bestDistSq = float.MaxValue;
        foreach (Airbase ab in FactionRegistry.airbaseLookup.Values)
        {
            if (ab == null || !ab.gameObject.scene.IsValid() || ab.AttachedAirbase || ab.CurrentHQ != owner) continue;
            Vector3 center = ab.center != null ? ab.center.position : ab.transform.position;
            float dSq = (center - pos).sqrMagnitude;
            if (dSq < bestDistSq)
            {
                bestDistSq = dSq;
                best = ab;
            }
        }
        return best;
    }

    private static IReadOnlyList<BayDoor> ResolveCargoDoors(Aircraft aircraft, MountedTroops troops)
    {
        if (troops != null)
        {
            Hardpoint hardpoint = troops.hardpoint;
            if (hardpoint != null && hardpoint.bayDoors != null && hardpoint.bayDoors.Length > 0)
                return hardpoint.bayDoors;
        }

        return aircraft != null ? AircraftParts.Find<BayDoor>(aircraft) : null;
    }

    private static bool BeginCargoAccess(Aircraft aircraft, IReadOnlyList<BayDoor> doors)
    {
        if (aircraft == null) return false;

        bool opened = false;
        CargoRamp ramp = AircraftParts.First<CargoRamp>(aircraft);
        if (ramp != null && InvokeDoorOpen(ramp)) opened = true;

        if (doors != null)
        {
            for (int i = 0; i < doors.Count; i++)
            {
                BayDoor door = doors[i];
                if (door == null || ReferenceEquals(door, ramp)) continue;
                if (InvokeDoorOpen(door)) opened = true;
            }
        }

        return opened;
    }

    private static bool InvokeDoorOpen(BayDoor door)
    {
        if (door == null) return false;
        try
        {
            door.OpenDoor(CargoDoorHoldSeconds);
            return true;
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("UrbanCombat.DoorOpen", ex);
            return false;
        }
    }
}
