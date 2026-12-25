using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

// QP-4 Karakurt four-legged all-terrain spider tank destroyer on the AFV8_IFV: armoured carapace + under-chassis spine =
// pelvis, low-profile unmanned dorsal weapon sled = donor turret on a level waist, twin heavy autocannons = donor gun
// (muzzle_0/1 alternating at 600 rpm), six-cell dorsal ATGM pod = donor missileLauncher, hunter-killer EO/IR = sensor.
internal sealed class GroundQp4 : GroundTemplate
{
    private const string TurretPath = "turret";
    private const string GunPath = "turret/gun";
    private const string LauncherPath = "turret/missileLauncher";
    private const float LegGap = 0.65f;
    private const float RayClear = 0.15f;

    internal GroundQp4() : base(GroundSpecs.Qp4) { }

    protected override void Configure(GroundBuild build)
    {
        Turret torso = build.Find<Turret>(TurretPath);
        GroundBinding.SetTraverse(torso, 75f);
        GroundBinding.SetElevation(torso, -14f, 48f);
        GroundBinding.SetFireRate(build.Find<Gun>(GunPath), 600f);
        GroundBinding.SetVisualRange(build.Find<TargetDetector>(TurretPath), 7500f);
        GroundBinding.SetLauncher(build.Find<MissileLauncher>(LauncherPath), 6, 1.2f, 35f);
    }

    protected override void BindArt(GroundBuild build)
    {
        // Resolve donor components before reparenting the dorsal weapon sled onto the level waist.
        Turret torso = build.Find<Turret>(TurretPath);
        Gun cannons = build.Find<Gun>(GunPath);
        MissileLauncher box = build.Find<MissileLauncher>(LauncherPath);
        TargetDetector detector = build.Find<TargetDetector>(TurretPath);
        GroundBinding.HideDonor(build);
        GroundBinding.RemoveLods(build.Prefab);
        GroundBinding.TakeTurret(build, torso);
        // The dorsal weapon sled rides a level waist so carapace pitch/roll never disturbs turret traverse or elevation.
        Transform pelvis = build.Node("pelvis");
        if (torso != null && pelvis != null)
        {
            Transform waist = new GameObject("waist").transform;
            waist.SetParent(pelvis.parent, false);
            waist.localPosition = pelvis.localPosition;
            torso.transform.SetParent(waist, true);
        }
        GroundBinding.TakeGun(build, cannons);           // muzzle_0, muzzle_1 twin heavy autocannons
        GroundBinding.AlternateMuzzles(cannons, torso);  // alternating barrels converged onto target range
        GroundBinding.TakeLauncher(build, box);          // cell_0..5 six-cell guided missile pod
        if (cannons != null) foreach (Transform muzzle in build.Numbered("muzzle_")) muzzle.SetParent(cannons.transform, true);
        if (box != null) foreach (Transform cell in build.Numbered("cell_")) cell.SetParent(box.transform, true);
        Transform sensor = build.Node("sensor");
        if (sensor != null && torso != null && !sensor.IsChildOf(torso.transform)) sensor.SetParent(torso.transform, true);
        GroundBinding.MoveScanner(detector, sensor);
        GroundBinding.ClearWheels(build.Vehicle);
        GroundBinding.ReplaceColliders(build);
        GuardSuspensionRayColliders(build.Prefab);
    }

    protected override void AddBehaviour(GroundBuild build) => GroundQp4Gait.Attach(build);

    // Ensures no hull BoxCollider crosses the downward suspension ray (0, -y, 0) below the unit root.
    private static void GuardSuspensionRayColliders(GameObject hull)
    {
        foreach (BoxCollider box in hull.GetComponents<BoxCollider>())
        {
            Vector3 c = box.center, half = box.size * 0.5f;
            if (c.y + half.y > 0.05f) continue; // above or enclosing the root (PhysX ignores rays starting inside)
            float left = c.x - half.x, right = c.x + half.x;
            float back = c.z - half.z, front = c.z + half.z;
            if (left >= RayClear || right <= -RayClear || back >= RayClear || front <= -RayClear) continue;

            float gapX = left < -LegGap && right > LegGap ? LegGap : RayClear;
            if (left < -gapX && right > gapX)
            {
                box.center = new Vector3((left - gapX) * 0.5f, c.y, c.z);
                box.size = new Vector3(-gapX - left, box.size.y, box.size.z);
                BoxCollider other = hull.AddComponent<BoxCollider>();
                other.sharedMaterial = box.sharedMaterial;
                other.center = new Vector3((gapX + right) * 0.5f, c.y, c.z);
                other.size = new Vector3(right - gapX, box.size.y, box.size.z);
            }
            else if (back < -RayClear && front > RayClear)
            {
                box.center = new Vector3(c.x, c.y, (back - RayClear) * 0.5f);
                box.size = new Vector3(box.size.x, box.size.y, -RayClear - back);
                BoxCollider other = hull.AddComponent<BoxCollider>();
                other.sharedMaterial = box.sharedMaterial;
                other.center = new Vector3(c.x, c.y, (RayClear + front) * 0.5f);
                other.size = new Vector3(box.size.x, box.size.y, front - RayClear);
            }
            else if (right - RayClear >= -RayClear - left && right > RayClear)
            {
                box.center = new Vector3((RayClear + right) * 0.5f, c.y, c.z);
                box.size = new Vector3(right - RayClear, box.size.y, box.size.z);
            }
            else if (-RayClear - left > 0.02f)
            {
                box.center = new Vector3((left - RayClear) * 0.5f, c.y, c.z);
                box.size = new Vector3(-RayClear - left, box.size.y, box.size.z);
            }
            else
            {
                Object.DestroyImmediate(box);
            }
        }
    }
}

// Visual-only QP-4 Karakurt 4-leg spider gait posed every frame on host and clients from Rigidbody motion.
// Past 1 km (displayDetail < 1) it rests like stock wheels.
internal sealed class GroundQp4Gait : MonoBehaviour
{
    private static readonly string[] LegTags = { "FL", "FR", "RL", "RR" };

    [SerializeField] private GroundVehicle vehicle;
    [SerializeField] private Rigidbody body;
    [SerializeField] private Transform pelvis, waist;
    [SerializeField] private Transform[] coxae, femora, tibiae, feet; // [0] FL, [1] FR, [2] RL, [3] RR
    [SerializeField] private Vector3[] pitchAxes;                     // Cross(u0, up).normalized per leg
    [SerializeField] private Quaternion[] footRest;
    [SerializeField] private Transform[] cylinders, rods;             // 8 actuators: femur_<L>, tibia_<L>
    [SerializeField] private Vector3[] cylinderAxes, rodAxes;
    [SerializeField] private Vector3 pelvisRest, waistRest;

    private readonly Qp4Spider spider = new Qp4Spider();
    private GlobalPosition lastGround;
    private Quaternion lastRotation;
    private bool seen;

    internal static void Attach(GroundBuild build)
    {
        if (!build.HasArt) return;
        Transform pelvis = build.Node("pelvis");
        Transform shell = build.Node("turret");
        Transform turret = shell != null ? shell.parent : null;
        Transform waist = turret != null ? turret.parent : null;
        Rigidbody body = build.Prefab.GetComponent<Rigidbody>();

        var coxae = new Transform[Qp4Rig.LegCount];
        var femora = new Transform[Qp4Rig.LegCount];
        var tibiae = new Transform[Qp4Rig.LegCount];
        var feet = new Transform[Qp4Rig.LegCount];
        bool legsComplete = true;
        for (int i = 0; i < Qp4Rig.LegCount; i++)
        {
            string tag = LegTags[i];
            coxae[i] = build.Node("coxa_" + tag);
            femora[i] = build.Node("femur_" + tag);
            tibiae[i] = build.Node("tibia_" + tag);
            feet[i] = build.Node("foot_" + tag);
            if (coxae[i] == null || femora[i] == null || tibiae[i] == null || feet[i] == null)
                legsComplete = false;
        }

        if (pelvis == null || turret == null || waist == null || turret.GetComponent<Turret>() == null || !legsComplete || body == null)
        {
            ModLog.WarnOnce("ground.qp4.gait", "QP-4 Karakurt art or donor lacks a required rig part; legs remain in rest pose");
            return;
        }

        var pitchAxes = new Vector3[Qp4Rig.LegCount];
        var footRest = new Quaternion[Qp4Rig.LegCount];
        Quaternion hull = Quaternion.Inverse(build.Prefab.transform.rotation);
        for (int i = 0; i < Qp4Rig.LegCount; i++)
        {
            Qp4Rig.GetPitchAxis((Qp4LegId)i, out float ax, out float ay, out float az);
            pitchAxes[i] = new Vector3(ax, ay, az).normalized;
            footRest[i] = hull * feet[i].rotation;
        }

        const int ramCount = Qp4Rig.LegCount * 2;
        var cylinders = new Transform[ramCount];
        var rods = new Transform[ramCount];
        var cylinderAxes = new Vector3[ramCount];
        var rodAxes = new Vector3[ramCount];
        for (int i = 0; i < Qp4Rig.LegCount; i++)
        {
            string tag = LegTags[i];
            BindRam(build, "piston_femur_" + tag, i * 2, cylinders, rods, cylinderAxes, rodAxes);
            BindRam(build, "piston_tibia_" + tag, i * 2 + 1, cylinders, rods, cylinderAxes, rodAxes);
        }

        GroundQp4Gait gait = build.Prefab.AddComponent<GroundQp4Gait>();
        gait.vehicle = build.Vehicle;
        gait.body = body;
        gait.pelvis = pelvis;
        gait.waist = waist;
        gait.coxae = coxae;
        gait.femora = femora;
        gait.tibiae = tibiae;
        gait.feet = feet;
        gait.pitchAxes = pitchAxes;
        gait.footRest = footRest;
        gait.cylinders = cylinders;
        gait.rods = rods;
        gait.cylinderAxes = cylinderAxes;
        gait.rodAxes = rodAxes;
        gait.pelvisRest = pelvis.localPosition;
        gait.waistRest = waist.localPosition;
    }

    private static void BindRam(GroundBuild build, string name, int slot, Transform[] cylinders, Transform[] rods,
        Vector3[] cylinderAxes, Vector3[] rodAxes)
    {
        Transform cyl = build.Node(name);
        Transform rod = build.Node(name + "_rod");
        if (cyl == null || rod == null || cyl.parent == null || rod.parent == null)
        {
            ModLog.WarnOnce("ground.qp4.rams", "QP-4 Karakurt art lacks hydraulic ram node " + name);
            return;
        }
        Vector3 span = rod.position - cyl.position;
        if (span.sqrMagnitude < 1e-6f) return;
        cylinders[slot] = cyl;
        rods[slot] = rod;
        cylinderAxes[slot] = cyl.parent.InverseTransformDirection(span).normalized;
        rodAxes[slot] = rod.parent.InverseTransformDirection(-span).normalized;
    }

    private void LateUpdate()
    {
        if (vehicle == null || body == null || pelvis == null || vehicle.disabled || vehicle.displayDetail < 1f) return;
        float dt = Time.deltaTime;
        if (!(dt > 0f)) return;

        Transform root = vehicle.transform;
        float speed = 0f, strafe = 0f, yawRate = 0f;
        if (!body.isKinematic)
        {
            speed = Vector3.Dot(body.linearVelocity, root.forward);
            strafe = Vector3.Dot(body.linearVelocity, root.right);
            yawRate = Vector3.Dot(body.angularVelocity, root.up) * Mathf.Rad2Deg;
        }

        // Measure hull displacement at the foot ankle height so slope pitching does not drag planted feet.
        GlobalPosition ground = (root.position - root.up * (Qp4Rig.BodyHeight - Qp4Rig.PivotHeight)).ToGlobalPosition();
        Vector3 moved = Vector3.zero, heading = Vector3.forward;
        if (seen)
        {
            Quaternion back = Quaternion.Inverse(lastRotation);
            moved = back * (ground - lastGround);
            heading = back * root.forward;
        }
        lastGround = ground;
        lastRotation = root.rotation;
        seen = true;

        Qp4Pose pose = spider.Step(dt, speed, yawRate, moved.x, moved.z,
            Mathf.Atan2(heading.x, heading.z) * Mathf.Rad2Deg, strafe);

        pelvis.localPosition = pelvisRest + new Vector3(pose.X, pose.Y, pose.Z);
        pelvis.localRotation = Quaternion.Euler(pose.Pitch, pose.Yaw, pose.Roll);
        PoseLeg(0, pose.FL);
        PoseLeg(1, pose.FR);
        PoseLeg(2, pose.RL);
        PoseLeg(3, pose.RR);
        for (int i = 0; i < cylinders.Length; i++) AimRam(i);
        // Waist stays level so turret traverse and gun/launcher/sensor aim lines never tilt with the carapace.
        waist.localPosition = waistRest + new Vector3(pose.WaistX, pose.WaistY, pose.WaistZ);
    }

    private void PoseLeg(int i, in Qp4Leg leg)
    {
        coxae[i].localRotation = Quaternion.AngleAxis(leg.Yaw, Vector3.up);
        femora[i].localRotation = Quaternion.AngleAxis(leg.Femur, pitchAxes[i]);
        tibiae[i].localRotation = Quaternion.AngleAxis(leg.Knee, pitchAxes[i]);
        feet[i].rotation = vehicle.transform.rotation * Quaternion.Euler(-leg.FootPitch, leg.FootYaw, 0f) * footRest[i];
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
