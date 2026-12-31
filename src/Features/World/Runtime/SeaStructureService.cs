using System;
using System.Collections;
using System.Collections.Generic;
using Mirage;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Features.World.Runtime;

internal sealed class SeaStructureService : MonoBehaviour, ITickRunner, ISceneService
{
    public const string NamePrefix = "SEA#";
    private const float SeedDelay = 30f, Spacing = 3000f, UnitClearance = 1500f;

    public static SeaStructureService Active { get; private set; }

    private SeaStructureSettings settings;
    private bool cachedEnabled, cachedSeaAllowed = true;
    private bool seeded, waitingForPlayer;
    private float runningSince = -1f;
    private int serial;

    public void Configure(SeaStructureSettings value)
    {
        if (settings != null && settings.Enabled != null)
            settings.Enabled.SettingChanged -= OnEnabledChanged;
        MissionProfile.Changed -= OnProfileChanged;
        settings = value;
        if (settings != null && settings.Enabled != null)
        {
            cachedEnabled = settings.Enabled.Value;
            settings.Enabled.SettingChanged += OnEnabledChanged;
        }
        else cachedEnabled = false;
        MissionProfile.Changed += OnProfileChanged;
        OnProfileChanged();
    }

    private void OnEnabledChanged(object sender, EventArgs args) => cachedEnabled = settings != null && settings.Enabled.Value;
    private void OnProfileChanged() => cachedSeaAllowed = MissionProfile.AllowsModule("sea");

    private void Awake() => Active = this;

    private void OnDestroy()
    {
        if (settings != null && settings.Enabled != null)
            settings.Enabled.SettingChanged -= OnEnabledChanged;
        MissionProfile.Changed -= OnProfileChanged;
        if (ReferenceEquals(Active, this)) Active = null;
        settings = null;
    }

    public void ResetForScene()
    {
        StopAllCoroutines();
        seeded = false;
        waitingForPlayer = false;
        runningSince = -1f;
    }

    void ITickRunner.Tick(float dt)
    {
        SeaTemplates.EnsureRegistered();
        if (seeded || settings == null || !cachedEnabled || !cachedSeaAllowed ||
            !MissionManager.IsRunning || !GameAccess.IsServer())
        {
            if (!MissionManager.IsRunning) runningSince = -1f;
            return;
        }
        if (runningSince < 0f) runningSince = Time.time;
        if (Time.time - runningSince < SeedDelay) return;

        if (!LocalPlayerReady())
        {
            if (!waitingForPlayer) Debug.Log("[SeaStructures] waiting for the local player to spawn before seeding");
            waitingForPlayer = true;
            return;
        }
        waitingForPlayer = false;
        seeded = true;
        StartCoroutine(Seed());
    }

    private static bool LocalPlayerReady()
    {
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NOMODKIT_SIM_SCENARIO"))) return true;
        if (!GameManager.GetLocalPlayer<Player>(out Player player) || player == null) return true;
        if (player.AircraftSpawnPending) return false;
        return player.Aircraft != null || player.UnitID.HasValue;
    }

    // A coroutine: each structure is an Instantiate plus a network spawn (6-13 ms), and building all of them in one
    // frame hitched 40-80 ms. Errors end it and Unity logs them.
    private IEnumerator Seed()
    {
        var bases = new List<Airbase>();
        if (FactionRegistry.airbaseLookup != null)
            foreach (Airbase airbase in FactionRegistry.airbaseLookup.Values)
                if (airbase != null && airbase.CurrentHQ != null && airbase.GetComponent<Unit>() == null) bases.Add(airbase);
        if (bases.Count == 0) yield break;
        bases.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
        var taken = new List<Vector3>();
        int forts = 0;
        if (!ModularBaseService.ShouldRetireLegacySeaFortSpawns)
        {
            yield return StartCoroutine(Build(SeaKind.SeaFort, settings.SeaForts.Value, 3500f, 9000f, bases, taken, 0));
            forts = taken.Count;
        }
        yield return StartCoroutine(Build(SeaKind.OilRig, settings.OilRigs.Value, 8000f, 16000f, bases, taken, bases.Count / 2));
        Debug.Log("[SeaStructures] built " + forts + " sea forts and " + (taken.Count - forts) + " oil platforms");
    }

    // One structure per frame.
    private IEnumerator Build(SeaKind kind, int count, float near, float far, List<Airbase> bases, List<Vector3> taken, int first)
    {
        int built = 0;
        for (int i = 0; i < bases.Count && built < count; i++)
        {
            Airbase airbase = bases[(first + i) % bases.Count];
            if (airbase == null || !FindSite(airbase.transform.position, near, far, taken, out Vector3 site)) continue;
            if (Spawn(kind, site.ToGlobalPosition(), UnityEngine.Random.Range(0, 8) * 45f, airbase.CurrentHQ) == null) yield break;
            taken.Add(site);
            built++;
            yield return null;
        }
    }

    private static readonly List<Vector2> unitPosScratch = new List<Vector2>(256);
    private static readonly List<Vector3> candidateScratch = new List<Vector3>(128);
    private static RaycastRequest[] requestScratch = new RaycastRequest[128];
    private static RaycastHit[] hitScratch = new RaycastHit[128];
    private static readonly RaycastRequest[] ringRequestScratch = new RaycastRequest[8];
    private static readonly RaycastHit[] ringHitScratch = new RaycastHit[8];

    public static bool FindSite(Vector3 centre, float near, float far, List<Vector3> taken, out Vector3 site)
    {
        float start = UnityEngine.Random.Range(0f, 360f);
        SnapshotUnitPositions();
        candidateScratch.Clear();
        try
        {
            for (float r = near; r <= far; r += 1500f)
                for (int b = 0; b < 12; b++)
                {
                    float a = (start + b * 30f) * Mathf.Deg2Rad;
                    var p = new Vector3(centre.x + Mathf.Sin(a) * r, Datum.LocalSeaY, centre.z + Mathf.Cos(a) * r);
                    if (!Clear(p, taken) || !InMapBounds(p) || !ClearOfUnitsSnapshot(p)) continue;
                    candidateScratch.Add(p);
                }

            int total = candidateScratch.Count;
            if (total == 0) { site = default; return false; }

            EnsureRayScratch(Math.Min(total, BatchRaycastService.MaxBatchSize));
            float seaY = Datum.LocalSeaY;
            for (int offset = 0; offset < total; offset += BatchRaycastService.MaxBatchSize)
            {
                int batchCount = Math.Min(BatchRaycastService.MaxBatchSize, total - offset);
                for (int i = 0; i < batchCount; i++)
                {
                    Vector3 p = candidateScratch[offset + i];
                    requestScratch[i] = new RaycastRequest(
                        new Vector3(p.x, seaY + 6000f, p.z), Vector3.down, 7000f,
                        PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore);
                }
                BatchRaycastService.ExecuteBatch(
                    new ReadOnlySpan<RaycastRequest>(requestScratch, 0, batchCount),
                    new Span<RaycastHit>(hitScratch, 0, batchCount));

                for (int i = 0; i < batchCount; i++)
                {
                    RaycastHit centerHit = hitScratch[i];
                    if (centerHit.collider != null && centerHit.point.y > seaY - 12f) continue;

                    Vector3 p = candidateScratch[offset + i];
                    bool inBounds = true;
                    for (int k = 0; k < 8; k++)
                    {
                        float ka = k * 45f * Mathf.Deg2Rad;
                        Vector3 probe = p + new Vector3(Mathf.Sin(ka), 0f, Mathf.Cos(ka)) * 300f;
                        if (!InMapBounds(probe)) { inBounds = false; break; }
                        ringRequestScratch[k] = new RaycastRequest(
                            new Vector3(probe.x, seaY + 6000f, probe.z), Vector3.down, 7000f,
                            PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore);
                    }
                    if (!inBounds) continue;

                    BatchRaycastService.ExecuteBatch(
                        new ReadOnlySpan<RaycastRequest>(ringRequestScratch, 0, 8),
                        new Span<RaycastHit>(ringHitScratch, 0, 8));
                    bool open = true;
                    for (int k = 0; k < 8; k++)
                    {
                        RaycastHit ringHit = ringHitScratch[k];
                        if (ringHit.collider != null && ringHit.point.y > seaY - 4f) { open = false; break; }
                    }
                    if (!open) continue;
                    site = p;
                    return true;
                }
            }
            site = default;
            return false;
        }
        finally
        {
            unitPosScratch.Clear();
            candidateScratch.Clear();
        }
    }

    private static void EnsureRayScratch(int needed)
    {
        int size = Math.Max(8, needed);
        if (requestScratch.Length >= size) return;
        requestScratch = new RaycastRequest[size];
        hitScratch = new RaycastHit[size];
    }

    private static void SnapshotUnitPositions()
    {
        unitPosScratch.Clear();
        List<Unit> units = UnitRegistry.allUnits;
        if (units != null)
        {
            for (int i = 0; i < units.Count; i++)
            {
                Unit unit = units[i];
                if (unit == null) continue;
                Vector3 pos = unit.transform.position;
                unitPosScratch.Add(new Vector2(pos.x, pos.z));
            }
        }
        if (GameManager.GetLocalPlayer<Player>(out Player player) && player != null && player.Aircraft != null)
        {
            Vector3 pos = player.Aircraft.transform.position;
            unitPosScratch.Add(new Vector2(pos.x, pos.z));
        }
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        if (cam != null)
        {
            Vector3 pos = cam.transform.position;
            unitPosScratch.Add(new Vector2(pos.x, pos.z));
        }
        if (FactionRegistry.airbaseLookup != null)
        {
            foreach (Airbase airbase in FactionRegistry.airbaseLookup.Values)
            {
                if (airbase == null) continue;
                Vector3 pos = airbase.transform.position;
                unitPosScratch.Add(new Vector2(pos.x, pos.z));
            }
        }
    }

    private static bool Clear(Vector3 p, List<Vector3> taken)
    {
        if (taken != null)
            foreach (Vector3 t in taken)
                if ((t - p).sqrMagnitude < Spacing * Spacing) return false;
        return true;
    }

    private static bool ClearOfUnitsSnapshot(Vector3 p)
    {
        float minSq = UnitClearance * UnitClearance;
        for (int i = 0; i < unitPosScratch.Count; i++)
        {
            Vector2 pos = unitPosScratch[i];
            float dx = pos.x - p.x, dz = pos.y - p.z;
            if (dx * dx + dz * dz < minSq) return false;
        }
        return true;
    }

    private static bool InMapBounds(Vector3 local)
    {
        Vector2 size = TheaterFrame.Resolve();
        float halfX = size.x * 0.5f - 1000f;
        float halfZ = size.y * 0.5f - 1000f;
        if (halfX <= 0f || halfZ <= 0f) return true;
        GlobalPosition global = local.ToGlobalPosition();
        return Mathf.Abs(global.x) <= halfX && Mathf.Abs(global.z) <= halfZ;
    }

    public Ship Spawn(SeaKind kind, GlobalPosition at, float heading, FactionHQ hq)
    {
        GameObject template = SeaTemplates.Of(kind);
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        if (template == null || spawner == null || !GameAccess.IsServer()) return null;
        SeaTemplates.EnsureRegistered();
        Vector3 local = at.ToLocalPosition();
        local.y = Datum.LocalSeaY;
        Quaternion rotation = Quaternion.Euler(0f, heading, 0f);

        GameObject go = Instantiate(template, local, rotation);
        if (go.TryGetComponent<Rigidbody>(out var body))
        {
            body.position = local;
            body.rotation = rotation;
        }
        Ship ship = go.GetComponent<Ship>();
        ship.NetworkHQ = hq;
        ship.NetworkUniqueName = NamePrefix + (int)kind + ":" + serial++ + ":" + Guid.NewGuid().ToString("N").Substring(0, 6);
        // Game 0.35+: Mirage spawn values carry position and rotation; unitName comes from the template's definition.
        ship.skill = hq != null ? hq.surfaceSkillMultiplier : 1f;
        ship.SetHoldPosition(true);
        if (ship.TryGetComponent(out Airbase airbase)) airbase.SetupAttachedAirbase(ship);
        spawner.ServerObjectManager.Spawn(go.GetComponent<NetworkIdentity>());
        return ship;
    }
}
