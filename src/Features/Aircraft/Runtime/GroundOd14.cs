using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using NuclearOption.Networking;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

// OD-14 Redoubt Mk.II colossal orbital invasion bastion and stationary beachhead citadel (built on AFV8_IFV):
// - Zero drive speed (RoadKph = OffroadKph = Acceleration = 0f, explicitly forced because GroundBinding.SetDrive ignores 0f)
// - CanSlingLoad = false and ImpactDetectors stripped so orbital entry and touchdown crush never instakill
// - Twin-barrel 30 mm autocannon (GroundGuns.Od14Auto30) + 4-cell ATGM box
// - Grafted 8-cell VLS SAM deck (Frigate1 donor) + 3D search radar (Frigate1) + 9 km EO/IR lookout (Destroyer1)
// - All 17 hydraulic rams from spec.json wired via GroundRams.Attach
internal sealed class GroundOd14 : GroundTemplate
{
    private const string TurretPath = "turret";
    private const string GunPath = "turret/gun";
    private const string LauncherPath = "turret/missileLauncher";
    private const float LookoutRangeM = 9000f;
    private const float RadarSpinDegPerS = 90f;

    private sealed class Mounts
    {
        public Radar Radar;
        public TargetDetector Lookout;
        public Turret SamTurret;
        public MissileLauncher SamCells;
    }

    private Mounts mounts;

    internal GroundOd14() : base(GroundSpecs.Od14) { }

    internal static void StripImpactDetectors(GameObject go)
    {
        if (go == null) return;
        foreach (ImpactDetector det in go.GetComponentsInChildren<ImpactDetector>(true))
            if (det != null) Object.DestroyImmediate(det);
    }

    protected override void Configure(GroundBuild build)
    {
        mounts = new Mounts();
        build.Definition.CanSlingLoad = false;
        StripImpactDetectors(build.Prefab);

        // GroundBinding.SetDrive ignores 0f to preserve donor values, so zero all drive fields explicitly here.
        if (GameRefs.GroundRefs.VehicleMobileRef != null)
            GameRefs.GroundRefs.VehicleMobileRef(build.Vehicle) = false;
        if (GameRefs.GroundRefs.VehicleTopSpeedOnroadRef != null)
            GameRefs.GroundRefs.VehicleTopSpeedOnroadRef(build.Vehicle) = 0f;
        if (GameRefs.GroundRefs.VehicleTopSpeedOffroadRef != null)
            GameRefs.GroundRefs.VehicleTopSpeedOffroadRef(build.Vehicle) = 0f;
        if (GameRefs.GroundRefs.VehicleAccelerationRef != null)
            GameRefs.GroundRefs.VehicleAccelerationRef(build.Vehicle) = 0f;

        Transform root = build.Prefab.transform;
        UnitPart part = build.Prefab.GetComponent<UnitPart>();
        UnitPart[] hull = part != null ? new[] { part } : Array.Empty<UnitPart>();

        Turret turret = build.Find<Turret>(TurretPath);
        Gun gun = build.Find<Gun>(GunPath);
        MissileLauncher launcher = build.Find<MissileLauncher>(LauncherPath);
        GroundBinding.SetTraverse(turret, 55f);
        GroundBinding.SetElevation(turret, -18f, 65f);
        GroundArms.SetGun(turret, gun, GroundGuns.Od14Auto30);
        GroundBinding.SetVisualRange(build.Find<TargetDetector>(TurretPath), LookoutRangeM);
        GroundBinding.SetLauncher(launcher, 4, 1.2f, 24f);
        GroundArms.SetRounds(turret, launcher, 4);

        mounts.Radar = GroundGrafts.AddRadar(build, root, new Vector3(0f, 12.60f, 0f), part);
        mounts.Lookout = GroundGrafts.AddLookout(build, root, new Vector3(0f, 11.80f, 1.20f), part, LookoutRangeM);

        GameObject samClone = GroundGrafts.Clone(build, GroundDonor.SamCells, root, "od14_vls_sam");
        if (GroundGrafts.Find(samClone, out mounts.SamTurret, out mounts.SamCells))
        {
            samClone.transform.SetLocalPositionAndRotation(new Vector3(0f, 6.40f, -2.50f), Quaternion.identity);
            GroundGrafts.SetCells(build.Vehicle, samClone, mounts.SamTurret, mounts.SamCells, 8, 1.5f, 30f, 0.3f, hull);
        }
        else
        {
            if (samClone != null) Object.DestroyImmediate(samClone);
            ModLog.WarnOnce("od14.vls.missing", "OD-14 Redoubt: Frigate1 VLS SAM donor unavailable; proceeding without VLS deck.");
        }
    }

    protected override void BindArt(GroundBuild build)
    {
        Turret turret = build.Find<Turret>(TurretPath);
        Gun gun = build.Find<Gun>(GunPath);
        MissileLauncher launcher = build.Find<MissileLauncher>(LauncherPath);
        TargetDetector detector = build.Find<TargetDetector>(TurretPath);

        GroundBinding.HideDonor(build);
        GroundBinding.RemoveLods(build.Prefab);
        GroundBinding.TakeTurret(build, turret);
        // Keep the donor Turret riding on deploy_turret_lift so the twin-30mm turret physically lowers inside the prow well.
        Transform lift = build.Node("deploy_turret_lift");
        if (turret != null && lift != null) turret.transform.SetParent(lift, true);
        GroundBinding.TakeGun(build, gun);
        GroundBinding.AlternateMuzzles(gun, turret);
        GroundBinding.TakeLauncher(build, launcher);

        Transform sensorNode = build.Node("sensor");
        GroundBinding.MoveScanner(detector, sensorNode);
        GroundBinding.MoveScanner(mounts?.Lookout, sensorNode);
        GroundGrafts.BindRadar(mounts?.Radar, build.Node("radar_spin"), RadarSpinDegPerS);

        if (mounts?.SamTurret != null)
        {
            Transform vlsBlock = build.Node("vls");
            List<Transform> vlsCells = build.Numbered("vls_cell_");
            if (vlsBlock != null) mounts.SamTurret.transform.position = vlsBlock.position;
            if (vlsCells.Count > 0)
                GroundGrafts.StandCells(mounts.SamCells, vlsCells);
            else
                ModLog.WarnOnce("od14.vls.cells.missing", "OD-14 Redoubt art lacks vls_cell_* nodes; VLS uses fallback cell.");
        }

        GroundBinding.ClearWheels(build.Vehicle);
        GroundBinding.ReplaceColliders(build);
        GroundRams.Attach(build, Od14DescentDomain.ActuatorIds);
    }

    protected override void AddBehaviour(GroundBuild build)
    {
        GroundOd14Controller.Attach(build, mounts?.SamTurret, mounts?.Radar);
        GroundGrafts.RefreshGlobalParticles(build.Prefab);
        mounts = null;
    }

    protected override void OnReset() => mounts = null;
}

// Public telemetry snapshot read by SimHooks and tests without requiring internal domain types.
public struct Od14Telemetry
{
    public uint UnitId;
    public string Phase;
    public float ElapsedS;
    public float AltitudeM;
    public float UprangeM;
    public float SpeedMs;
    public float DecelG;
    public float DynamicPressureKpa;
    public float Plasma01;
    public float VaporCone01;
    public float RetroThrottle01;
    public float GroundBlast01;
    public float PurgeGas01;
    public float CrushStrokeM;
    public float NoseCollar01;
    public float NoseCollarDeg;
    public float RwsLiftM;
    public float MastExtendM;
    public float Ramps01;
    public bool TurretInterlockClear;
    public int UgvCount;
    public int FenrirCount;
    public int InfantryCount;
    public bool IsDescending;
    public bool IsDeployed;
    public float TerrainSlopeDeg;
    public float ResidualTiltDeg;
    public Vector3 PodPosition;
    public Vector3 TargetPosition;
}

// Per-unit orbital descent, articulation, turret/VLS interlock, and combined-arms rollout controller
// (2x combat UGVs + 4x Fenrirs + 3x infantry fireteam emplacements).
// Runs at execution order -20 so all articulated pivots move before GroundRams.LateUpdate aims cylinders and rods.
[DefaultExecutionOrder(-20)]
public sealed class GroundOd14Controller : MonoBehaviour
{
    private const float RadarSpinDegPerS = 90f;
    private const float UgvRampExitDistanceM = 12.2f;
    private const float UgvRallyDistanceM = 28.0f;
    private const float FenrirRampExitDistanceM = 11.4f;
    private const float FenrirRallySideM = 27.5f;
    private const float FenrirRallyForeM = 10.5f;
    private const float PerimeterArriveDistM = 5.5f;
    private const float PerimeterMaxRadiusM = 36.0f;
    private const float PerimeterMonitorWindowS = 25.0f;
    private const float MinInfantryClearanceM = 18.0f;

    private static readonly string[] UgvKeys = { "UGV1_grenade", "UGV1_SAM" };

    // Balanced perimeter nests clear of fore/aft UGV lanes (0/180 deg) and port/stbd Fenrir ramps (+/-70/+/-110 deg).
    private static readonly (string PrefKey, string Fallback, float AzimuthDeg, float DistM, string Label)[] InfantrySpecs =
    {
        ("Emplacement1_MG", "MG", 30f, 26f, "MG"),
        ("Emplacement1_ATGM", "ATGM", -30f, 26f, "ATGM"),
        ("Emplacement1_MANPADS", "MANPADS", 150f, 27f, "AA"),
    };

    private static readonly float[] InfantryProbeRadii = { 0f, 5f, 10f };

    // Intercardinal hinge tangent axes in Unity frame (Blender axis (ax, ay, az) -> Unity (ax, az, ay)).
    private static readonly Vector3[] IntercardinalAxes =
    {
        new Vector3(-0.70710678f, 0f, 0.70710678f),  // 45 deg
        new Vector3(-0.70710678f, 0f, -0.70710678f), // 135 deg
        new Vector3(0.70710678f, 0f, -0.70710678f),  // 225 deg
        new Vector3(0.70710678f, 0f, 0.70710678f),   // 315 deg
    };

    private static readonly List<GroundOd14Controller> Active = new List<GroundOd14Controller>(8);
    private static int dropSerial;
    private static int ugvSerial;
    private static int fenrirSerial;
    private static int infantrySerial;

    [SerializeField] private GroundVehicle vehicle;
    [SerializeField] private Rigidbody body;
    [SerializeField] private Turret turret;
    [SerializeField] private Gun gun;
    [SerializeField] private Turret samTurret;
    [SerializeField] private Radar radar;
    [SerializeField] private bool hasArt;

    [SerializeField] private Transform artRoot;
    [SerializeField] private Transform[] legs, fins, brakes;
    [SerializeField] private Transform rampF, rampA, petalL, petalR, capL, capR;
    [SerializeField] private Transform turretLift, mast, radarSpin;
    [SerializeField] private Transform[] retroNozzles;
    [SerializeField] private Renderer[] rwsRenderers, mastRenderers, vlsRenderers;

    [SerializeField] private Quaternion[] legRest, finRest, brakeRest;
    [SerializeField] private Quaternion rampFRest, rampARest, petalLRest, petalRRest, capLRest, capRRest;
    [SerializeField] private Vector3 turretLiftRest, mastRest;

    private readonly List<GroundVehicle> spawnedUgvs = new List<GroundVehicle>(Od14DescentDomain.UgvCount);
    private readonly List<GlobalPosition> ugvRallyTargets = new List<GlobalPosition>(Od14DescentDomain.UgvCount);
    private readonly List<bool> ugvArrived = new List<bool>(Od14DescentDomain.UgvCount);
    private readonly List<GroundVehicle> spawnedFenrirs = new List<GroundVehicle>(Od14DescentDomain.FenrirCount);
    private readonly List<GlobalPosition> fenrirRallyTargets = new List<GlobalPosition>(Od14DescentDomain.FenrirCount);
    private readonly List<bool> fenrirArrived = new List<bool>(Od14DescentDomain.FenrirCount);
    private readonly List<Building> spawnedInfantry = new List<Building>(Od14DescentDomain.InfantryCount);
    private Od14Fx fx;
    private Od14DescentState state;
    private GlobalPosition targetGlobalPos;
    private Vector3 targetGroundNormal = Vector3.up;
    private Vector3 approachDir = Vector3.forward;
    private Quaternion landedRot = Quaternion.identity;
    private float terrainSlopeDeg;
    private float residualTiltDeg;
    private float elapsedS;
    private float rolloutMonitorAgeS;
    private float nextImpactSweepTime;
    private int ugvAttempts;
    private int fenrirAttempts;
    private int infantryAttempts;
    private bool sequenceActive;
    private bool joinChecked;
    private bool touchdownFired;
    private bool interlockApplied;
    private bool lastInterlockState;
    private bool rwsShown = true;
    private bool mastShown = true;
    private bool vlsShown = true;
    private bool settledStatic;
    private float radarYawDeg;
    private Vector3 lastPosWorld;

    private Vector3 TargetLocal => targetGlobalPos.ToLocalPosition();

    public static int ActiveCount => Active.Count;
    public IReadOnlyList<GroundVehicle> SpawnedUgvs => spawnedUgvs;
    public IReadOnlyList<GroundVehicle> SpawnedFenrirs => spawnedFenrirs;
    public IReadOnlyList<Building> SpawnedInfantry => spawnedInfantry;
    public bool IsDescending => sequenceActive && state.Phase <= Od14Phase.RetroHover;
    public bool IsDeployed => !sequenceActive || state.Phase == Od14Phase.Deployed;

    internal static void Attach(GroundBuild build, Turret samTurret = null, Radar radar = null)
    {
        GroundOd14Controller ctrl = build.Prefab.AddComponent<GroundOd14Controller>();
        ctrl.vehicle = build.Vehicle;
        ctrl.body = build.Prefab.GetComponent<Rigidbody>();
        // Turret may have been reparented under deploy_turret_lift during BindArt, so search the whole hierarchy.
        ctrl.turret = build.Prefab.GetComponentInChildren<Turret>(true);
        ctrl.gun = build.Prefab.GetComponentInChildren<Gun>(true);
        ctrl.samTurret = samTurret;
        ctrl.radar = radar;
        ctrl.hasArt = build.HasArt;

        if (!build.HasArt) return;

        ctrl.artRoot = build.Art.transform;
        ctrl.legs = new Transform[4];
        ctrl.fins = new Transform[4];
        ctrl.brakes = new Transform[4];
        ctrl.legRest = new Quaternion[4];
        ctrl.finRest = new Quaternion[4];
        ctrl.brakeRest = new Quaternion[4];
        for (int i = 0; i < 4; i++)
        {
            ctrl.legs[i] = build.Node("deploy_leg_" + i);
            ctrl.fins[i] = build.Node("deploy_fin_" + i);
            ctrl.brakes[i] = build.Node("deploy_brake_" + i);
            if (ctrl.legs[i] != null) ctrl.legRest[i] = ctrl.legs[i].localRotation;
            if (ctrl.fins[i] != null) ctrl.finRest[i] = ctrl.fins[i].localRotation;
            if (ctrl.brakes[i] != null) ctrl.brakeRest[i] = ctrl.brakes[i].localRotation;
        }

        ctrl.rampF = build.Node("deploy_ramp_F");
        ctrl.rampA = build.Node("deploy_ramp_A");
        ctrl.petalL = build.Node("deploy_petal_L");
        ctrl.petalR = build.Node("deploy_petal_R");
        ctrl.capL = build.Node("deploy_cap_L");
        ctrl.capR = build.Node("deploy_cap_R");
        if (ctrl.rampF != null) ctrl.rampFRest = ctrl.rampF.localRotation;
        if (ctrl.rampA != null) ctrl.rampARest = ctrl.rampA.localRotation;
        if (ctrl.petalL != null) ctrl.petalLRest = ctrl.petalL.localRotation;
        if (ctrl.petalR != null) ctrl.petalRRest = ctrl.petalR.localRotation;
        if (ctrl.capL != null) ctrl.capLRest = ctrl.capL.localRotation;
        if (ctrl.capR != null) ctrl.capRRest = ctrl.capR.localRotation;

        ctrl.turretLift = build.Node("deploy_turret_lift");
        ctrl.mast = build.Node("deploy_mast");
        ctrl.radarSpin = build.Node("radar_spin");
        if (ctrl.turretLift != null) ctrl.turretLiftRest = ctrl.turretLift.localPosition;
        if (ctrl.mast != null) ctrl.mastRest = ctrl.mast.localPosition;

        List<Transform> nozzles = build.Numbered("retro_");
        ctrl.retroNozzles = nozzles.Count > 0 ? nozzles.ToArray() : Array.Empty<Transform>();

        ctrl.rwsRenderers = CollectArtRenderers(ctrl.turretLift, build.ArtRenderers, null);
        ctrl.mastRenderers = CollectArtRenderers(ctrl.mast, build.ArtRenderers, ctrl.rwsRenderers);
        var exclude = new List<Renderer>(ctrl.rwsRenderers.Length + ctrl.mastRenderers.Length);
        exclude.AddRange(ctrl.rwsRenderers);
        exclude.AddRange(ctrl.mastRenderers);
        ctrl.vlsRenderers = CollectArtRenderers(build.Node("vls"), build.ArtRenderers, exclude.ToArray());
    }

    private static Renderer[] CollectArtRenderers(Transform root, HashSet<Renderer> artRenderers, Renderer[] exclude)
    {
        if (root == null || artRenderers == null) return Array.Empty<Renderer>();
        var list = new List<Renderer>();
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
        {
            if (r == null || !artRenderers.Contains(r)) continue;
            if (exclude != null && Array.IndexOf(exclude, r) >= 0) continue;
            list.Add(r);
        }
        return list.ToArray();
    }

    // Spawns a fresh BS_OD14Redoubt at orbital entry altitude (6,400 m AGL, 2,300 m uprange) and begins the full 5-phase drop.
    public static GroundOd14Controller SpawnDrop(Vector3 targetWorldPos, Vector3 approachDir, FactionHQ hq = null, string callsign = null)
    {
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        if (spawner == null || Encyclopedia.Lookup == null ||
            !Encyclopedia.Lookup.TryGetValue(GroundSpecs.Od14.JsonKey, out UnitDefinition found) ||
            !(found is VehicleDefinition def) || def.unitPrefab == null)
        {
            ModLog.WarnOnce("od14.spawn.missing", "OD-14 Redoubt prefab or Spawner is unavailable.");
            return null;
        }

        Vector3 ground = targetWorldPos;
        Vector3 normal = Vector3.up;
        if (Physics.Raycast(targetWorldPos + Vector3.up * 600f, Vector3.down, out RaycastHit hit, 1800f,
                PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore))
        {
            ground = hit.point;
            normal = hit.normal.sqrMagnitude > 1e-4f ? hit.normal.normalized : Vector3.up;
        }
        else if (ground.y < Datum.LocalSeaY)
        {
            ground.y = Datum.LocalSeaY;
        }

        Vector3 approach = SnapApproach(approachDir);

        Vector3 startPos = ground + Vector3.up * (Od14DescentDomain.RideHeightM + Od14DescentDomain.StartAltM) -
                           approach * Od14DescentDomain.UprangeOffsetM;
        Quaternion startRot = Quaternion.LookRotation(approach, Vector3.up) * Quaternion.Euler(34f, 0f, 0f);

        GroundVehicle spawned = spawner.SpawnVehicle(
            def.unitPrefab,
            startPos.ToGlobalPosition(),
            startRot,
            Vector3.zero,
            hq,
            string.IsNullOrEmpty(callsign) ? "OD14_" + (++dropSerial) : callsign,
            1f,
            true,
            null);
        if (spawned == null) return null;

        GroundOd14Controller ctrl = spawned.GetComponent<GroundOd14Controller>();
        if (ctrl != null) ctrl.BeginOrbitalDrop(ground, approach);
        return ctrl;
    }

    /// <summary>Server: the OPS pod drop; seconds to touchdown, 0 when no pod could be spawned.</summary>
    internal static float DropFromOrbit(GlobalPosition target, GlobalPosition from, FactionHQ hq) =>
        SpawnDrop(target.ToLocalPosition(), new Vector3(target.x - from.x, 0f, target.z - from.z), hq) != null
            ? Od14DescentDomain.RetroEndS : 0f;

    private static Vector3 SnapApproach(Vector3 dir) =>
        Quaternion.Euler(0f, Od14DescentDomain.SnapHeadingDeg(Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg), 0f) * Vector3.forward;

    // The network sends a pod's pose only when it spawns (a kinematic body is never updated), so a joined player's game
    // finds the landing point and the time from that pose and flies the rest of the fall itself.
    private void JoinDrop()
    {
        Vector3 pos = transform.position, approach = SnapApproach(transform.forward);
        const float Rest = Od14DescentDomain.RideHeightM + Od14DescentDomain.CrushVerticalMaxM;
        float HeightAt(float uprangeM) => pos.y - Rest - GroundUnder(pos + approach * uprangeM).y;
        if (HeightAt(0f) < 25f) return; // landed before this player joined

        float t = Od14DescentDomain.SolveTimeS(HeightAt);
        BeginOrbitalDrop(GroundUnder(pos + approach * Od14DescentDomain.Evaluate(t).UprangeM), approach);
        elapsedS = t;
    }

    private static Vector3 GroundUnder(Vector3 at)
    {
        if (Physics.Raycast(at, Vector3.down, out RaycastHit hit, 12000f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore))
            return hit.point;
        at.y = Datum.LocalSeaY;
        return at;
    }

    public static bool TryGetActive(uint unitId, out GroundOd14Controller controller)
    {
        for (int i = Active.Count - 1; i >= 0; i--)
        {
            GroundOd14Controller c = Active[i];
            if (c == null)
            {
                Active.RemoveAt(i);
                continue;
            }
            if (unitId != 0 && c.vehicle != null && c.vehicle.persistentID.Id == unitId)
            {
                controller = c;
                return true;
            }
        }
        controller = null;
        return false;
    }

    public static bool TryGetLatest(out GroundOd14Controller controller)
    {
        for (int i = Active.Count - 1; i >= 0; i--)
        {
            GroundOd14Controller c = Active[i];
            if (c != null)
            {
                controller = c;
                return true;
            }
            Active.RemoveAt(i);
        }
        controller = null;
        return false;
    }

    public static bool TryGetTelemetry(uint unitId, out Od14Telemetry telemetry)
    {
        if (TryGetActive(unitId, out GroundOd14Controller ctrl))
        {
            telemetry = ctrl.GetTelemetry();
            return true;
        }
        telemetry = default;
        return false;
    }

    public static void CleanupAll(bool destroyFenrirs = true)
    {
        for (int i = Active.Count - 1; i >= 0; i--)
        {
            GroundOd14Controller c = Active[i];
            if (c != null) c.Cleanup(destroyFenrirs);
        }
        Active.Clear();
    }

    // Initiates or restarts the full 5-phase orbital insertion toward targetWorldPos along approachDir.
    public void BeginOrbitalDrop(Vector3 targetWorldPosIn, Vector3 approachDirIn)
    {
        Vector3 ground = targetWorldPosIn;
        Vector3 normal = Vector3.up;
        if (Physics.Raycast(targetWorldPosIn + Vector3.up * 250f, Vector3.down, out RaycastHit hit, 1200f,
                PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore))
        {
            ground = hit.point;
            normal = hit.normal.sqrMagnitude > 1e-4f ? hit.normal.normalized : Vector3.up;
        }
        targetGlobalPos = ground.ToGlobalPosition();
        targetGroundNormal = normal;
        terrainSlopeDeg = Vector3.Angle(Vector3.up, normal);
        residualTiltDeg = Od14DescentDomain.ComputeResidualTiltDeg(terrainSlopeDeg);

        approachDir = SnapApproach(approachDirIn);

        // Compute landed upright orientation tilted by at most residualTiltDeg along the terrain slope.
        Vector3 levelledUp = Vector3.RotateTowards(Vector3.up, targetGroundNormal, residualTiltDeg * Mathf.Deg2Rad, 0f);
        Vector3 landedFwd = Vector3.ProjectOnPlane(approachDir, levelledUp);
        if (landedFwd.sqrMagnitude < 1e-4f) landedFwd = Vector3.ProjectOnPlane(Vector3.forward, levelledUp);
        landedRot = Quaternion.LookRotation(landedFwd.normalized, levelledUp.normalized);

        ClearRolloutRefs();
        ugvAttempts = 0;
        fenrirAttempts = 0;
        infantryAttempts = 0;
        elapsedS = 0f;
        sequenceActive = true;
        touchdownFired = false;
        settledStatic = false;
        state = Od14DescentDomain.Evaluate(0f);

        // Disable GroundVehicle simulation during orbital entry so GroundVehicleJob never applies spring forces,
        // upright torque, underwater checks, or TryAttachToSurface at 6,400 m AGL.
        if (vehicle != null) vehicle.enabled = false;
        if (body != null)
        {
            if (!body.isKinematic)
            {
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
            }
            body.isKinematic = true;
            body.useGravity = false;
            body.interpolation = RigidbodyInterpolation.None;
        }

        ApplyTransform(in state);
        ApplyArticulation(in state, 0f);
        ApplyTurretInterlock(false);
        lastPosWorld = transform.position;
        if (fx != null) fx.ResetSequence();
    }

    public Vector3 GetTargetWorldPos() => TargetLocal;

    public Od14Telemetry GetTelemetry() => new Od14Telemetry
    {
        UnitId = vehicle != null ? vehicle.persistentID.Id : 0,
        Phase = state.Phase.ToString(),
        ElapsedS = elapsedS,
        AltitudeM = state.AltitudeM,
        UprangeM = state.UprangeM,
        SpeedMs = state.SpeedMs,
        DecelG = state.DecelG,
        DynamicPressureKpa = state.DynamicPressureKpa,
        Plasma01 = state.Plasma01,
        VaporCone01 = state.VaporCone01,
        RetroThrottle01 = state.RetroThrottle01,
        GroundBlast01 = state.GroundBlast01,
        PurgeGas01 = state.PurgeGas01,
        CrushStrokeM = state.CrushStrokeM,
        NoseCollar01 = state.NoseCollar01,
        NoseCollarDeg = state.NoseCollarDeg,
        RwsLiftM = state.RwsLiftM,
        MastExtendM = state.MastExtendM,
        Ramps01 = state.Ramps01,
        TurretInterlockClear = state.TurretInterlockClear,
        UgvCount = spawnedUgvs.Count,
        FenrirCount = spawnedFenrirs.Count,
        InfantryCount = spawnedInfantry.Count,
        IsDescending = IsDescending,
        IsDeployed = IsDeployed,
        TerrainSlopeDeg = terrainSlopeDeg,
        ResidualTiltDeg = residualTiltDeg,
        PodPosition = transform.position,
        TargetPosition = TargetLocal,
    };

    public void Cleanup(bool destroyFenrirs = false)
    {
        if (fx != null) fx.SilenceAll();
        if (destroyFenrirs)
        {
            for (int i = 0; i < spawnedUgvs.Count; i++)
                DestroySpawnedUnit(spawnedUgvs[i]);
            for (int i = 0; i < spawnedFenrirs.Count; i++)
                DestroySpawnedUnit(spawnedFenrirs[i]);
            for (int i = 0; i < spawnedInfantry.Count; i++)
                DestroySpawnedUnit(spawnedInfantry[i]);
        }
        ClearRolloutRefs();
        if (vehicle != null) Object.Destroy(vehicle.gameObject);
    }

    private static void DestroySpawnedUnit(Unit unit)
    {
        if (unit == null) return;
        if (GameAccess.IsServer() && NetworkManagerNuclearOption.i != null &&
            NetworkManagerNuclearOption.i.ServerObjectManager != null && unit.Identity != null)
        {
            NetworkManagerNuclearOption.i.ServerObjectManager.Destroy(unit.Identity, true);
            return;
        }
        Object.Destroy(unit.gameObject);
    }

    private void Awake()
    {
        if (vehicle == null) vehicle = GetComponent<GroundVehicle>();
        if (body == null) body = GetComponent<Rigidbody>();
        GroundOd14.StripImpactDetectors(gameObject);

        // Normal editor/scenario spawn defaults cleanly to settled beachhead_deployed pose.
        state = Od14DescentDomain.Evaluate(Od14DescentDomain.DeployEndS);
        elapsedS = Od14DescentDomain.DeployEndS;
        targetGlobalPos = (transform.position - Vector3.up * Od14DescentDomain.RideHeightM).ToGlobalPosition();
        landedRot = transform.rotation;
        lastPosWorld = transform.position;

        if (Od14Fx.IsVisualRuntime)
        {
            fx = gameObject.AddComponent<Od14Fx>();
            fx.Setup(transform, artRoot, retroNozzles, radarSpin != null ? radarSpin : mast, fins, brakes);
        }
    }

    private void OnEnable()
    {
        GroundOd14.StripImpactDetectors(gameObject);
        if (!Active.Contains(this)) Active.Add(this);
        if (!sequenceActive && body != null)
        {
            body.isKinematic = true;
            body.interpolation = RigidbodyInterpolation.None;
        }
    }

    private void OnDisable()
    {
        Active.Remove(this);
        if (fx != null) fx.SilenceAll();
    }

    private void OnDestroy()
    {
        Active.Remove(this);
    }

    private void FixedUpdate()
    {
        if (vehicle == null || vehicle.disabled) return;

        float now = Time.time;
        if (now >= nextImpactSweepTime)
        {
            nextImpactSweepTime = now + 2f;
            if (TryGetComponent(out ImpactDetector det)) Destroy(det);
        }

        if (!joinChecked)
        {
            joinChecked = true;
            if (!GameAccess.IsServer()) JoinDrop();
        }

        if (GameAccess.IsServer() && (spawnedUgvs.Count > 0 || spawnedFenrirs.Count > 0))
            MonitorPerimeterRollout(Time.fixedDeltaTime);

        if (!sequenceActive)
        {
            if (body != null && !body.isKinematic) body.isKinematic = true;
            return;
        }

        float dt = Time.fixedDeltaTime;
        elapsedS += dt;
        state = Od14DescentDomain.Evaluate(elapsedS);

        ApplyTransform(in state);

        if (!touchdownFired && elapsedS >= Od14DescentDomain.RetroEndS)
        {
            touchdownFired = true;
            if (fx != null) fx.TriggerTouchdown(TargetLocal, targetGroundNormal);
        }

        if (GameAccess.IsServer())
        {
            while (ugvAttempts < state.UgvReleasedCount && ugvAttempts < Od14DescentDomain.UgvCount)
                SpawnNextUgv(ugvAttempts++);
            while (fenrirAttempts < state.FenrirReleasedCount && fenrirAttempts < Od14DescentDomain.FenrirCount)
                SpawnNextFenrir(fenrirAttempts++);
            while (infantryAttempts < state.InfantryReleasedCount && infantryAttempts < Od14DescentDomain.InfantryCount)
                SpawnNextInfantry(infantryAttempts++);
        }

        if (!settledStatic && state.Phase == Od14Phase.Deployed)
        {
            settledStatic = true;
            sequenceActive = false;
            ApplyTurretInterlock(true);
            if (body != null)
            {
                if (!body.isKinematic)
                {
                    body.linearVelocity = Vector3.zero;
                    body.angularVelocity = Vector3.zero;
                }
                body.isKinematic = true;
                body.interpolation = RigidbodyInterpolation.None;
            }
            if (vehicle != null)
            {
                vehicle.radarAlt = 0f;
                if (GameAccess.IsServer())
                {
                    vehicle.SetHoldPosition(true, false);
                    vehicle.NetworknetworkStationary = true;
                }
            }
        }
    }

    private void LateUpdate()
    {
        if (vehicle == null || vehicle.disabled)
        {
            if (fx != null) fx.SilenceAll();
            return;
        }

        float dt = Time.deltaTime;
        ApplyArticulation(in state, dt);
        ApplyTurretInterlock(state.TurretInterlockClear);

        if (fx != null)
        {
            Vector3 podPos = transform.position;
            Vector3 flightDir = state.Phase <= Od14Phase.RetroHover
                ? (approachDir * state.HorizontalSpeedMs + Vector3.up * state.VerticalSpeedMs)
                : Vector3.down;
            if (flightDir.sqrMagnitude < 1e-3f)
            {
                Vector3 delta = podPos - lastPosWorld;
                flightDir = delta.sqrMagnitude > 1e-5f ? delta : Vector3.down;
            }
            fx.UpdateDescent(dt, in state, podPos, TargetLocal, targetGroundNormal, flightDir.normalized, false);
            lastPosWorld = podPos;
        }
    }

    private void ApplyTransform(in Od14DescentState s)
    {
        float preCrushLift = Od14DescentDomain.CrushVerticalMaxM - s.CrushDropM;
        Vector3 pos = TargetLocal - approachDir * s.UprangeM +
                      Vector3.up * (Od14DescentDomain.RideHeightM + s.AltitudeM + preCrushLift);
        Quaternion rot;
        if (s.Phase <= Od14Phase.RetroHover)
        {
            // Realistic hypersonic / high-Q aerodynamic micro-buffeting (+-1.6 deg), damping to zero as grid fins lock in.
            float qNorm = Mathf.Clamp01(s.DynamicPressureKpa / 220f);
            float buffetAmp = s.Phase <= Od14Phase.AeroBrake
                ? 1.6f * Mathf.Clamp01(0.55f * s.HeatFlux01 + 0.65f * qNorm) * Mathf.Clamp01(1f - s.GridFins01)
                : 0f;
            float bp = buffetAmp > 1e-4f
                ? (Mathf.Sin(s.TimeS * 17.3f) * 0.55f + Mathf.Sin(s.TimeS * 31.7f + 1.1f) * 0.45f) * buffetAmp
                : 0f;
            float by = buffetAmp > 1e-4f
                ? (Mathf.Sin(s.TimeS * 13.9f + 2.3f) * 0.60f + Mathf.Sin(s.TimeS * 27.1f + 0.4f) * 0.40f) * buffetAmp * 0.75f
                : 0f;
            float br = buffetAmp > 1e-4f
                ? (Mathf.Sin(s.TimeS * 21.1f + 0.7f) * 0.50f + Mathf.Sin(s.TimeS * 37.9f + 2.8f) * 0.50f) * buffetAmp
                : 0f;
            rot = Quaternion.LookRotation(approachDir, Vector3.up) * Quaternion.Euler(s.PitchDeg + bp, by, s.BankDeg + br);
        }
        else
        {
            rot = landedRot;
        }

        transform.SetPositionAndRotation(pos, rot);
        if (body != null && body.isKinematic)
        {
            body.MovePosition(pos);
            body.MoveRotation(rot);
        }
        if (vehicle != null) vehicle.radarAlt = s.AltitudeM;
    }

    private void ApplyArticulation(in Od14DescentState s, float dt)
    {
        if (!hasArt) return;

        // Rest pose in model is beachhead_deployed: legs/fins/ramps/petals/caps/turretLift/mast at 1.0; brakes at 0.0.
        float crush01 = Od14DescentDomain.CrushStrokeMaxM > 0f
            ? Mathf.Clamp01(s.CrushStrokeM / Od14DescentDomain.CrushStrokeMaxM)
            : 0f;
        for (int i = 0; i < 4; i++)
        {
            Vector3 axis = IntercardinalAxes[i];
            if (legs[i] != null)
            {
                float legDeg = (1f - s.LandingLegs01) * Od14DescentDomain.LegDeployDeg +
                               crush01 * Od14DescentDomain.LegCrushDeg;
                legs[i].localRotation = legRest[i] * Quaternion.AngleAxis(legDeg, axis);
            }
            if (fins[i] != null)
                fins[i].localRotation = finRest[i] * Quaternion.AngleAxis((1f - s.GridFins01) * Od14DescentDomain.GridFinSweepDeg, axis);
            if (brakes[i] != null)
                brakes[i].localRotation = brakeRest[i] * Quaternion.AngleAxis(s.Speedbrakes01 * Od14DescentDomain.SpeedbrakeOpenDeg, axis);
        }

        if (rampF != null) rampF.localRotation = rampFRest * Quaternion.AngleAxis((s.Ramps01 - 1f) * Od14DescentDomain.RampOpenDeg, Vector3.right);
        if (rampA != null) rampA.localRotation = rampARest * Quaternion.AngleAxis((1f - s.Ramps01) * Od14DescentDomain.RampOpenDeg, Vector3.right);
        if (petalL != null) petalL.localRotation = petalLRest * Quaternion.AngleAxis((1f - s.SidePetals01) * Od14DescentDomain.SidePetalOpenDeg, Vector3.back);
        if (petalR != null) petalR.localRotation = petalRRest * Quaternion.AngleAxis((1f - s.SidePetals01) * Od14DescentDomain.SidePetalOpenDeg, Vector3.forward);
        if (capL != null) capL.localRotation = capLRest * Quaternion.AngleAxis((1f - s.NoseCollar01) * Od14DescentDomain.NoseCollarMaxDeg, Vector3.back);
        if (capR != null) capR.localRotation = capRRest * Quaternion.AngleAxis((1f - s.NoseCollar01) * Od14DescentDomain.NoseCollarMaxDeg, Vector3.forward);

        if (turretLift != null)
            turretLift.localPosition = turretLiftRest - Vector3.up * ((1f - s.RwsLift01) * Od14DescentDomain.RwsLiftMaxM);
        if (mast != null)
            mast.localPosition = mastRest - Vector3.up * ((1f - s.Mast01) * Od14DescentDomain.MastExtendMaxM);

        // Hide stowed roof turret, VLS deck, and radar mast while the armored prow doors are closed.
        bool showRws = s.NoseCollar01 >= 0.25f || s.RwsLift01 >= 0.05f;
        if (showRws != rwsShown)
        {
            rwsShown = showRws;
            SetRenderersVisible(rwsRenderers, showRws);
        }
        bool showVls = s.NoseCollar01 >= 0.25f;
        if (showVls != vlsShown)
        {
            vlsShown = showVls;
            SetRenderersVisible(vlsRenderers, showVls);
        }
        bool showMast = s.NoseCollar01 >= 0.25f || s.Mast01 >= 0.05f;
        if (showMast != mastShown)
        {
            mastShown = showMast;
            SetRenderersVisible(mastRenderers, showMast);
        }

        // GroundGrafts.BindRadar owns radarSpin when the Frigate1 radar is present; spin manually only without it.
        if (radar == null && radarSpin != null && s.Mast01 > 0.70f)
        {
            radarYawDeg = Mathf.Repeat(radarYawDeg + RadarSpinDegPerS * dt, 360f);
            radarSpin.localRotation = Quaternion.Euler(0f, radarYawDeg, 0f);
        }
    }

    private static void SetRenderersVisible(Renderer[] renderers, bool visible)
    {
        if (renderers == null) return;
        for (int i = 0; i < renderers.Length; i++)
            if (renderers[i] != null) renderers[i].enabled = visible;
    }

    private void ApplyTurretInterlock(bool clear)
    {
        if (!interlockApplied || lastInterlockState != clear)
        {
            interlockApplied = true;
            lastInterlockState = clear;
            if (turret != null) turret.SetStowed(!clear);
            if (samTurret != null) samTurret.SetStowed(!clear);
        }
        if (!clear && turret != null)
        {
            turret.transform.localRotation = Quaternion.identity;
            if (gun != null) gun.transform.localRotation = Quaternion.identity;
        }
    }

    private void SpawnNextUgv(int index)
    {
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        if (spawner == null || Encyclopedia.Lookup == null || index < 0 || index >= UgvKeys.Length) return;

        string key = UgvKeys[index];
        if (!Encyclopedia.Lookup.TryGetValue(key, out UnitDefinition found) || !(found is VehicleDefinition def) || def.unitPrefab == null)
        {
            ModLog.WarnOnce("od14.ugv.missing." + key, "OD-14 rollout: UGV definition '" + key + "' unavailable.");
            return;
        }

        bool fore = index == 0;
        Vector3 rampDir = fore ? approachDir : -approachDir;
        Vector3 targetLocal = TargetLocal;
        Vector3 spawnProbe = targetLocal + rampDir * UgvRampExitDistanceM;
        ProbeGround(spawnProbe, 25f, 80f, out Vector3 spawnGround, out Vector3 spawnNormal);

        Vector3 spawnPos = spawnGround + spawnNormal * (def.spawnOffset.y + 0.06f);
        Vector3 along = Vector3.ProjectOnPlane(rampDir, spawnNormal);
        if (along.sqrMagnitude < 1e-4f) along = rampDir;
        Quaternion spawnRot = Quaternion.LookRotation(along.normalized, spawnNormal);

        GroundVehicle ugv = spawner.SpawnVehicle(
            def.unitPrefab,
            spawnPos.ToGlobalPosition(),
            spawnRot,
            Vector3.zero,
            vehicle != null ? vehicle.NetworkHQ : null,
            "UGV_OD14_" + (++ugvSerial) + (fore ? "_F" : "_A"),
            1f,
            false,
            null);
        if (ugv == null) return;

        spawnedUgvs.Add(ugv);
        if (fx != null) fx.TriggerFenrirRolloutDust(spawnGround, rampDir);

        Vector3 rally = targetLocal + rampDir * UgvRallyDistanceM;
        ProbeGround(rally, 40f, 120f, out rally, out _);
        GlobalPosition rallyGlobal = rally.ToGlobalPosition();
        ugvRallyTargets.Add(rallyGlobal);
        ugvArrived.Add(false);
        if (ugv.UnitCommand != null)
            ugv.UnitCommand.SetDestination(rallyGlobal, false);
    }

    private void SpawnNextFenrir(int index)
    {
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        if (spawner == null) return;
        VehicleDefinition fenrirDef = FenrirVehicleStore.VehicleDefinition;
        if (fenrirDef == null || fenrirDef.unitPrefab == null)
        {
            if (Encyclopedia.Lookup == null ||
                !Encyclopedia.Lookup.TryGetValue(VanguardKeys.Fenrir, out UnitDefinition found) ||
                !(found is VehicleDefinition vd) || vd.unitPrefab == null)
            {
                ModLog.WarnOnce("od14.fenrir.missing", "VG_Fenrir definition unavailable during OD-14 rollout.");
                return;
            }
            fenrirDef = vd;
        }

        // Port (-X) and starboard (+X) assault drawbridges deploy the 4 Fenrir scouts to flank perimeter quadrants.
        bool port = (index & 1) == 0;
        float sideSign = port ? -1f : 1f;
        float foreSign = index < 2 ? 1f : -1f;
        Vector3 right = Vector3.Cross(Vector3.up, approachDir);
        Vector3 rampDir = right * sideSign;

        Vector3 targetLocal = TargetLocal;
        Vector3 spawnProbe = targetLocal + rampDir * FenrirRampExitDistanceM + approachDir * (foreSign * 1.1f);
        ProbeGround(spawnProbe, 25f, 80f, out Vector3 spawnGround, out Vector3 spawnNormal);

        Vector3 spawnPos = spawnGround + spawnNormal * (fenrirDef.spawnOffset.y + 0.06f);
        Vector3 along = Vector3.ProjectOnPlane(rampDir, spawnNormal);
        if (along.sqrMagnitude < 1e-4f) along = rampDir;
        Quaternion spawnRot = Quaternion.LookRotation(along.normalized, spawnNormal);

        GroundVehicle dog = spawner.SpawnVehicle(
            fenrirDef.unitPrefab,
            spawnPos.ToGlobalPosition(),
            spawnRot,
            Vector3.zero,
            vehicle != null ? vehicle.NetworkHQ : null,
            "FENRIR_OD14_" + (++fenrirSerial),
            1f,
            false,
            null);
        if (dog == null) return;

        spawnedFenrirs.Add(dog);
        if (fx != null) fx.TriggerFenrirRolloutDust(spawnGround, rampDir);

        Vector3 rally = targetLocal + rampDir * FenrirRallySideM + approachDir * (foreSign * FenrirRallyForeM);
        ProbeGround(rally, 40f, 120f, out rally, out _);
        GlobalPosition rallyGlobal = rally.ToGlobalPosition();
        fenrirRallyTargets.Add(rallyGlobal);
        fenrirArrived.Add(false);
        if (dog.UnitCommand != null)
            dog.UnitCommand.SetDestination(rallyGlobal, false);
    }

    private void SpawnNextInfantry(int index)
    {
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        FactionHQ hq = vehicle != null ? vehicle.NetworkHQ : null;
        if (spawner == null || hq == null || index < 0 || index >= InfantrySpecs.Length) return;

        var spec = InfantrySpecs[index];
        BuildingDefinition def = ResolveDefenseBuilding(spec.PrefKey, spec.Fallback);
        if (def == null)
        {
            ModLog.WarnOnce("od14.inf.missing." + spec.PrefKey, "OD-14 rollout: emplacement '" + spec.PrefKey + "' unavailable.");
            return;
        }

        Vector3 targetLocal = TargetLocal;
        float azRad = spec.AzimuthDeg * Mathf.Deg2Rad;
        Vector3 right = Vector3.Cross(Vector3.up, approachDir);
        Vector3 dirOut = (approachDir * Mathf.Cos(azRad) + right * Mathf.Sin(azRad)).normalized;
        Vector3 desired = targetLocal + dirOut * spec.DistM;
        Quaternion rot = Quaternion.LookRotation(dirOut, Vector3.up);

        if (!FindInfantrySpot(def, desired, targetLocal, rot, out Vector3 placed))
        {
            ModLog.WarnOnce("od14.inf.spot." + spec.Label, "OD-14 rollout: no flat terrain for " + spec.Label + " nest.");
            return;
        }

        Building spawned = spawner.SpawnBuilding(
            def.unitPrefab,
            placed.ToGlobalPosition(),
            rot,
            hq,
            null,
            "INF_OD14_" + (++infantrySerial) + "_" + spec.Label,
            false,
            null);
        if (spawned == null) return;

        spawned.ModifyCaptureStrength(4f);
        spawnedInfantry.Add(spawned);
        if (fx != null) fx.TriggerFenrirRolloutDust(placed, dirOut);
    }

    private static BuildingDefinition ResolveDefenseBuilding(string preferredKey, string fallbackKeyword)
    {
        if (Encyclopedia.i == null || Encyclopedia.i.buildings == null) return null;
        BuildingDefinition fallback = null;
        for (int i = 0; i < Encyclopedia.i.buildings.Count; i++)
        {
            BuildingDefinition def = Encyclopedia.i.buildings[i];
            if (def == null || def.unitPrefab == null || def.buildingType != BuildingType.DEF) continue;
            string key = def.jsonKey ?? string.Empty;
            if (string.Equals(key, preferredKey, StringComparison.OrdinalIgnoreCase)) return def;
            if (fallback == null &&
                (key.IndexOf(fallbackKeyword, StringComparison.OrdinalIgnoreCase) >= 0 ||
                 (def.unitName != null && def.unitName.IndexOf(fallbackKeyword, StringComparison.OrdinalIgnoreCase) >= 0)))
                fallback = def;
        }
        return fallback;
    }

    private static bool FindInfantrySpot(
        BuildingDefinition def,
        Vector3 desired,
        Vector3 podCenter,
        Quaternion rot,
        out Vector3 placed)
    {
        for (int r = 0; r < InfantryProbeRadii.Length; r++)
        {
            int steps = r == 0 ? 1 : 8;
            for (int k = 0; k < steps; k++)
            {
                float a = k * (Mathf.PI * 0.25f) + r * 0.4f;
                Vector3 candidate = desired + new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)) * InfantryProbeRadii[r];
                Vector3 flatDelta = candidate - podCenter;
                flatDelta.y = 0f;
                if (flatDelta.sqrMagnitude < MinInfantryClearanceM * MinInfantryClearanceM) continue;
                if (GroundPlacement.TryPlace(def, candidate, rot, out placed)) return true;
            }
        }

        // Fallback when airfield proximity rules reject GroundPlacement.TryPlace on a clear flat landing patch.
        for (int r = 0; r < InfantryProbeRadii.Length; r++)
        {
            int steps = r == 0 ? 1 : 8;
            for (int k = 0; k < steps; k++)
            {
                float a = k * (Mathf.PI * 0.25f) + r * 0.4f;
                Vector3 candidate = desired + new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)) * InfantryProbeRadii[r];
                Vector3 flatDelta = candidate - podCenter;
                flatDelta.y = 0f;
                if (flatDelta.sqrMagnitude < MinInfantryClearanceM * MinInfantryClearanceM) continue;
                if (Physics.Raycast(candidate + Vector3.up * 40f, Vector3.down, out RaycastHit hit, 120f,
                        PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore) &&
                    hit.point.y > Datum.LocalSeaY + 1f && hit.normal.y >= 0.88f)
                {
                    placed = hit.point + hit.normal * (def.spawnOffset.y + 0.05f);
                    return true;
                }
            }
        }
        placed = default;
        return false;
    }

    private static void ProbeGround(Vector3 probe, float upM, float maxDistM, out Vector3 point, out Vector3 normal)
    {
        if (Physics.Raycast(probe + Vector3.up * upM, Vector3.down, out RaycastHit hit, maxDistM,
                PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore))
        {
            point = hit.point;
            normal = hit.normal.sqrMagnitude > 1e-4f ? hit.normal.normalized : Vector3.up;
            return;
        }
        point = probe;
        normal = Vector3.up;
    }

    private void MonitorPerimeterRollout(float dt)
    {
        if (settledStatic)
        {
            if (rolloutMonitorAgeS > PerimeterMonitorWindowS) return;
            rolloutMonitorAgeS += dt;
        }

        Vector3 podLocal = TargetLocal;
        MonitorUnitGroup(spawnedUgvs, ugvRallyTargets, ugvArrived, podLocal);
        MonitorUnitGroup(spawnedFenrirs, fenrirRallyTargets, fenrirArrived, podLocal);
    }

    private static void MonitorUnitGroup(
        List<GroundVehicle> units,
        List<GlobalPosition> rallyTargets,
        List<bool> arrived,
        Vector3 podLocal)
    {
        int count = Math.Min(units.Count, Math.Min(rallyTargets.Count, arrived.Count));
        float arriveSq = PerimeterArriveDistM * PerimeterArriveDistM;
        float maxRadiusSq = PerimeterMaxRadiusM * PerimeterMaxRadiusM;
        for (int i = 0; i < count; i++)
        {
            if (arrived[i]) continue;
            GroundVehicle u = units[i];
            if (u == null || u.disabled)
            {
                arrived[i] = true;
                continue;
            }

            Vector3 pos = u.transform.position;
            Vector3 toRally = pos - rallyTargets[i].ToLocalPosition();
            toRally.y = 0f;
            Vector3 fromPod = pos - podLocal;
            fromPod.y = 0f;

            if (toRally.sqrMagnitude <= arriveSq || fromPod.sqrMagnitude >= maxRadiusSq)
            {
                arrived[i] = true;
                u.SetHoldPosition(true, false);
            }
        }
    }

    private void ClearRolloutRefs()
    {
        spawnedUgvs.Clear();
        ugvRallyTargets.Clear();
        ugvArrived.Clear();
        spawnedFenrirs.Clear();
        fenrirRallyTargets.Clear();
        fenrirArrived.Clear();
        spawnedInfantry.Clear();
        rolloutMonitorAgeS = 0f;
    }
}
