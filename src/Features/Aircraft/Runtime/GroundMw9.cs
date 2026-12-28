using BoscaliSummer.Core.Ai.Flight.Game;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

// MW-9 Zubr heavy biped assault walker on the AFV8_IFV: casemate visor head-torso = donor turret, outboard twin-barrel
// 30 mm shoulder gun pods = donor gun (four alternating barrels across one elevation axis), dorsal right shoulder pod =
// four-cell ATGM launcher. Driven by the donor's GroundVehicle physics; procedural IK poses legs, rams and visor head.
internal sealed class GroundMw9 : GroundTemplate
{
    private const string TurretPath = "turret";
    private const string GunPath = "turret/gun";
    private const string LauncherPath = "turret/missileLauncher";
    private const float LegGap = 0.70f; // m either side of centreline; inner leg armour faces sit >= 0.72 m out

    internal GroundMw9() : base(GroundSpecs.Mw9) { }

    protected override void Configure(GroundBuild build)
    {
        Turret torso = build.Find<Turret>(TurretPath);
        GroundBinding.SetTraverse(torso, 65f);
        GroundBinding.SetElevation(torso, -12f, 50f);
        GroundBinding.SetFireRate(build.Find<Gun>(GunPath), 1100f);
        GroundBinding.SetVisualRange(build.Find<TargetDetector>(TurretPath), 6500f);
        GroundBinding.SetLauncher(build.Find<MissileLauncher>(LauncherPath), 4, 1.2f, 35f);
    }

    protected override void BindArt(GroundBuild build)
    {
        // Resolve donor components before reparenting the turret onto the stabilized waist.
        Turret torso = build.Find<Turret>(TurretPath);
        Gun cannons = build.Find<Gun>(GunPath);
        MissileLauncher box = build.Find<MissileLauncher>(LauncherPath);
        TargetDetector detector = build.Find<TargetDetector>(TurretPath);
        GroundBinding.HideDonor(build);
        GroundBinding.RemoveLods(build.Prefab);
        GroundBinding.TakeTurret(build, torso);
        // The casemate head-torso rides a level waist that follows pelvis height/surge without tilting, so Turret yaw stays true.
        Transform pelvis = build.Node("pelvis");
        if (torso != null && pelvis != null)
        {
            Transform waist = new GameObject("waist").transform;
            waist.SetParent(pelvis.parent, false);
            waist.localPosition = pelvis.localPosition;
            torso.transform.SetParent(waist, true);
        }
        GroundBinding.TakeGun(build, cannons);           // muzzle_0..3 across left/right twin 30 mm pods
        GroundBinding.AlternateMuzzles(cannons, torso);  // one barrel per round, converged onto target range
        GroundBinding.TakeLauncher(build, box);          // cell_0..3 in right dorsal ATGM pod
        if (cannons != null) foreach (Transform muzzle in build.Numbered("muzzle_")) muzzle.SetParent(cannons.transform, true);
        if (box != null) foreach (Transform cell in build.Numbered("cell_")) cell.SetParent(box.transform, true);
        GroundBinding.MoveScanner(detector, build.Node("sensor"));
        GroundBinding.ClearWheels(build.Vehicle);
        GroundBinding.ReplaceColliders(build);
        SplitLegBox(build.Prefab);
    }

    protected override void AddBehaviour(GroundBuild build) => GroundMw9Gait.Attach(build);

    // Keeps the unit root's downward suspension ray clear of any single wide leg BoxCollider spanning both legs.
    private static void SplitLegBox(GameObject hull)
    {
        foreach (BoxCollider box in hull.GetComponents<BoxCollider>())
        {
            Vector3 c = box.center, half = box.size * 0.5f;
            if (c.y + half.y > 0f || Mathf.Abs(c.x) >= half.x || Mathf.Abs(c.z) >= half.z) continue;
            float left = c.x - half.x, right = c.x + half.x;
            if (left > -LegGap || right < LegGap) continue;
            box.center = new Vector3((left - LegGap) * 0.5f, c.y, c.z);
            box.size = new Vector3(-LegGap - left, box.size.y, box.size.z);
            BoxCollider other = hull.AddComponent<BoxCollider>();
            other.sharedMaterial = box.sharedMaterial;
            other.center = new Vector3((LegGap + right) * 0.5f, c.y, c.z);
            other.size = new Vector3(right - LegGap, box.size.y, box.size.z);
        }
    }
}

// Visual-only MW-9 Zubr biped gait posed every frame on host and clients from the hull's motion and the ground under each foot.
// Past 1 km (displayDetail < 1) it rests like stock wheels.
internal sealed class GroundMw9Gait : MonoBehaviour
{
    private const float SwayM = 0.032f, SwayPeriod = 4.6f;
    private const float RiseM = 0.018f, RisePeriod = 3.2f;
    private const float StillPace = 2.5f;
    private const float ScanDeg = 25f, ScanPeriod = 8.5f; // +-25 deg sensor_head sweep, locked centered for player gunner
    private const float MostRiseM = 0.5f, MostDropM = 0.45f, MostTiltDeg = 12f; // of the ground under a foot against the hull's plane
    private const float Tau = 2f * Mathf.PI;

    [SerializeField] private GroundVehicle vehicle;
    [SerializeField] private Rigidbody body;
    [SerializeField] private Transform pelvis, waist, head, sensor;
    [SerializeField] private Transform turret, shell, gun, launcher;
    [SerializeField] private Transform[] thighs, shins, feet, toes;  // [0] left, [1] right
    [SerializeField] private Transform[] cylinders, rods;            // knee L, knee R, toe L, toe R
    [SerializeField] private Vector3[] cylinderAxes, rodAxes;
    [SerializeField] private Vector3 pelvisRest, waistRest;
    [SerializeField] private Vector3 gunRest, launcherRest;
    [SerializeField] private Vector3 sensorRest;
    [SerializeField] private Quaternion[] toeRest;

    private readonly float[] rise = new float[2];
    private readonly Vector3[] slope = { Vector3.up, Vector3.up }; // of the ground under each foot, in the hull
    private Mw9Walker walker;
    private GroundWalk walk;
    private GlobalPosition lastGround;
    private Quaternion lastRotation;
    private float clock, step;

    internal static void Attach(GroundBuild build)
    {
        if (!build.HasArt) return;
        Transform pelvis = build.Node("pelvis"), head = build.Node("sensor_head"), sensor = build.Node("sensor");
        Transform shell = build.Node("turret"), gun = build.Node("gun"), launcher = build.Node("launcher");
        Transform turret = shell != null ? shell.parent : null;
        Transform[] thighs = Nodes(build, "thigh_L", "thigh_R"), shins = Nodes(build, "shin_L", "shin_R");
        Transform[] feet = Nodes(build, "foot_L", "foot_R"), toes = Nodes(build, "toe_L", "toe_R");
        Rigidbody body = build.Prefab.GetComponent<Rigidbody>();
        if (pelvis == null || turret == null || turret.parent == null || turret.GetComponent<Turret>() == null ||
            gun == null || launcher == null || thighs == null || shins == null || feet == null || toes == null || body == null)
        {
            ModLog.WarnOnce("ground.mw9.gait", "MW-9 Zubr art or donor lacks a required rig part; legs remain in rest pose");
            return;
        }

        string[] ramNames = { "piston_knee_L", "piston_knee_R", "piston_toe_L", "piston_toe_R" };
        var cylinders = new Transform[ramNames.Length];
        var rods = new Transform[ramNames.Length];
        var cylinderAxes = new Vector3[ramNames.Length];
        var rodAxes = new Vector3[ramNames.Length];
        for (int i = 0; i < ramNames.Length; i++)
        {
            Transform cyl = build.Node(ramNames[i]);
            Transform rod = build.Node(ramNames[i] + "_rod");
            if (cyl == null || rod == null || cyl.parent == null || rod.parent == null)
            {
                ModLog.WarnOnce("ground.mw9.rams", "MW-9 Zubr art lacks hydraulic ram node " + ramNames[i]);
                continue;
            }
            Vector3 span = rod.position - cyl.position;
            if (span.sqrMagnitude < 1e-6f) continue;
            cylinders[i] = cyl;
            rods[i] = rod;
            cylinderAxes[i] = cyl.parent.InverseTransformDirection(span).normalized;
            rodAxes[i] = rod.parent.InverseTransformDirection(-span).normalized;
        }

        Quaternion hull = Quaternion.Inverse(build.Prefab.transform.rotation);
        GroundMw9Gait gait = build.Prefab.AddComponent<GroundMw9Gait>();
        gait.vehicle = build.Vehicle;
        gait.body = body;
        gait.pelvis = pelvis;
        gait.waist = turret.parent;
        gait.head = head;
        gait.sensor = sensor;
        gait.sensorRest = sensor != null ? sensor.localPosition : Vector3.zero;
        gait.turret = turret;
        gait.shell = shell;
        gait.gun = gun;
        gait.launcher = launcher;
        gait.thighs = thighs;
        gait.shins = shins;
        gait.feet = feet;
        gait.toes = toes;
        gait.cylinders = cylinders;
        gait.rods = rods;
        gait.cylinderAxes = cylinderAxes;
        gait.rodAxes = rodAxes;
        gait.pelvisRest = pelvis.localPosition;
        gait.waistRest = turret.parent.localPosition;
        gait.gunRest = turret.InverseTransformPoint(gun.position);
        gait.launcherRest = turret.InverseTransformPoint(launcher.position);
        gait.toeRest = new[] { hull * toes[0].rotation, hull * toes[1].rotation };
    }

    private static Transform[] Nodes(GroundBuild build, params string[] names)
    {
        var found = new Transform[names.Length];
        for (int i = 0; i < names.Length; i++)
            if ((found[i] = build.Node(names[i])) == null) return null;
        return found;
    }

    private void Awake() => walker = new Mw9Walker(Under);

    // The hull stands square to the ground under its middle; under its feet it may lie higher or lower. A foot that stands is on
    // it at once. One in the air comes to it a little later, so that it does not jump at a step.
    private float Under(bool right, float x, float z, bool stands)
    {
        int side = right ? 1 : 0;
        Transform root = vehicle.transform;
        Vector3 at = root.TransformPoint(new Vector3(x, -Mw9Rig.HipHeight, z)), up = Vector3.up;
        float over = 0f;
        if (GroundWalk.Ground(at.ToVec3(), out Vec3 point, out Vec3 normal))
        {
            over = Mathf.Clamp((point.Y - at.y) * root.up.y, -MostDropM, MostRiseM);
            up = Vector3.RotateTowards(up, root.InverseTransformDirection(normal.ToUnity()), MostTiltDeg * Mathf.Deg2Rad, 0f);
        }
        float k = 1f - Mathf.Exp(-(stands ? 40f : 14f) * step);
        rise[side] += (over - rise[side]) * k;
        slope[side] = Vector3.Slerp(slope[side], up, k);
        return rise[side];
    }

    private void LateUpdate()
    {
        if (vehicle == null || body == null || pelvis == null || vehicle.disabled) return;
        if (vehicle.displayDetail < 1f)
        {
            walk.Pause();
            return;
        }
        float dt = Time.deltaTime;
        if (!(dt > 0f)) return;
        Transform root = vehicle.transform;
        bool known = walk.Follow(root, body, dt);
        step = known ? dt : 1f; // after a pause the feet stand on whatever is there now
        float speed = Vector3.Dot(walk.Velocity, root.forward), yawRate = walk.Turning * Mathf.Rad2Deg;
        GlobalPosition ground = (root.position - root.up * (Mw9Rig.HipHeight - Mw9Rig.PivotHeight)).ToGlobalPosition();
        Vector3 moved = Vector3.zero, heading = Vector3.forward;
        if (known)
        {
            Quaternion back = Quaternion.Inverse(lastRotation);
            moved = back * (ground - lastGround);
            heading = back * root.forward;
        }
        lastGround = ground;
        lastRotation = root.rotation;

        clock += dt;
        float idle = 1f - Mathf.Min(walker.Pace / StillPace, 1f);
        Mw9Pose pose = walker.Step(dt, speed, yawRate, moved.x, moved.z, Mathf.Atan2(heading.x, heading.z) * Mathf.Rad2Deg,
            idle * SwayM * Mathf.Sin(clock * Tau / SwayPeriod), idle * RiseM * Mathf.Sin(clock * Tau / RisePeriod));

        pelvis.localPosition = pelvisRest + new Vector3(pose.X, pose.Y, pose.Z);
        pelvis.localRotation = Quaternion.Euler(pose.Pitch, pose.Yaw, pose.Roll);
        PoseLeg(0, pose.Left);
        PoseLeg(1, pose.Right);
        for (int i = 0; i < cylinders.Length; i++) AimRam(i);
        PoseTorso(pose);

        if (head != null)
        {
            if (UnitControlState.ControlledUnit == vehicle)
                head.localRotation = Quaternion.RotateTowards(head.localRotation, Quaternion.identity, 180f * dt);
            else
                head.localRotation = Quaternion.Euler(0f, ScanDeg * Mathf.Sin(clock * Tau / ScanPeriod), 0f);
            if (sensor != null)
                sensor.position = turret.TransformPoint(head.localPosition + head.localRotation * sensorRest);
        }
    }

    private void PoseLeg(int side, in Mw9Leg leg)
    {
        thighs[side].localRotation = Quaternion.Euler(0f, 0f, leg.Splay) * Pitch(leg.Hip);
        shins[side].localRotation = Pitch(leg.Knee);
        feet[side].localRotation = Pitch(leg.Ankle);
        toes[side].rotation = vehicle.transform.rotation * Quaternion.FromToRotation(Vector3.up, slope[side]) *
            Quaternion.Euler(-leg.ToePitch, leg.ToeYaw, 0f) * toeRest[side];
    }

    private static Quaternion Pitch(float degrees) => Quaternion.Euler(-degrees, 0f, 0f);

    private void PoseTorso(in Mw9Pose pose)
    {
        waist.localPosition = waistRest + new Vector3(0f, pose.WaistRise, pose.WaistSurge);
        Quaternion tip = Quaternion.Euler(pose.Lean * Mathf.Cos(turret.localEulerAngles.y * Mathf.Deg2Rad), 0f, 0f);
        shell.localRotation = tip;
        launcher.SetPositionAndRotation(turret.TransformPoint(tip * launcherRest), turret.rotation * tip);
        gun.position = gun.parent.position + turret.TransformVector(tip * gunRest - gunRest);
    }

    private void AimRam(int i)
    {
        Transform cylinder = cylinders[i], rod = rods[i];
        if (cylinder == null || rod == null || cylinder.parent == null || rod.parent == null) return;
        Vector3 span = rod.position - cylinder.position;
        if (span.sqrMagnitude < 1e-6f) return;
        cylinder.localRotation = Quaternion.FromToRotation(cylinderAxes[i], cylinder.parent.InverseTransformDirection(span));
        rod.localRotation = Quaternion.FromToRotation(rodAxes[i], rod.parent.InverseTransformDirection(-span));
    }
}
