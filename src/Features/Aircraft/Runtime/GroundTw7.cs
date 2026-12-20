using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

// TW-7 Volot two-legged walker on the AFV8_IFV: torso = the donor turret, both arms = its gun (one elevation pivot
// between the shoulders), shoulder box = its missile launcher. A GroundVehicle underneath (the donor's one-ray wheel
// physics); the legs only walk for show. Art contract: nomodkit mods/boscalisummer/vehicles/tw7/art/SPEC.md.
internal sealed class GroundTw7 : GroundTemplate
{
    private const string TurretPath = "turret";
    private const string GunPath = "turret/gun";
    private const string LauncherPath = "turret/missileLauncher";

    internal GroundTw7() : base(GroundSpecs.Tw7) { }

    protected override void Configure(GroundBuild build)
    {
        // DESIGN: traverse 60 deg/s (the AFV8 turret already turns all round), elevation -10..45, cannons 900 rpm, a
        // four-cell missile box.
        Turret torso = build.Find<Turret>(TurretPath);
        GroundBinding.SetTraverse(torso, 60f);
        GroundBinding.SetElevation(torso, -10f, 45f);
        GroundBinding.SetFireRate(build.Find<Gun>(GunPath), 900f);
        MissileLauncher box = build.Find<MissileLauncher>(LauncherPath);
        if (box != null) box.ammo = 4;
    }

    protected override void BindArt(GroundBuild build)
    {
        // Look the donor parts up first: once the turret rides the pelvis their paths no longer resolve.
        Turret torso = build.Find<Turret>(TurretPath);
        Gun cannons = build.Find<Gun>(GunPath);
        MissileLauncher box = build.Find<MissileLauncher>(LauncherPath);
        TargetDetector detector = build.Find<TargetDetector>(TurretPath);
        GroundBinding.HideDonor(build);
        GroundBinding.RemoveLods(build.Prefab);
        GroundBinding.TakeTurret(build, torso);
        // The torso bobs and sways with the pelvis; the Turret only ever writes its own local yaw.
        Transform pelvis = build.Node("pelvis");
        if (torso != null && pelvis != null) torso.transform.SetParent(pelvis, true);
        GroundBinding.TakeGun(build, cannons);           // muzzle_0 left arm, muzzle_1 right arm
        GroundBinding.AlternateMuzzles(cannons, torso);  // one arm per round, not both
        GroundBinding.TakeLauncher(build, box);          // cell_0..3 in the shoulder box, launching level
        GroundBinding.MoveScanner(detector, build.Node("sensor"));
        GroundBinding.ClearWheels(build.Vehicle);        // walker has no wheels; stop spinning hidden donor wheels
        GroundBinding.ReplaceColliders(build);           // torso, box and arm boxes on the turret part; pelvis and legs on the hull
        SplitLegBox(build.Prefab);
    }

    protected override void AddBehaviour(GroundBuild build) => GroundTw7Gait.Attach(build);

    private const float LegGap = 0.7f; // m either side of the centreline: the legs' inner faces are 0.71 m out

    // GroundVehicle's suspension ray runs straight down from the unit root and takes the first collider it meets for the
    // ground, the unit's own included: on SPEC's one col_legs box across both legs the TW-7 stood on itself and shot
    // skywards. One box per leg leaves that line clear (the box around the root, col_pelvis, is never hit from inside).
    private static void SplitLegBox(GameObject hull)
    {
        foreach (BoxCollider box in hull.GetComponents<BoxCollider>())
        {
            Vector3 c = box.center, half = box.size * 0.5f;
            if (c.y + half.y > 0f || Mathf.Abs(c.x) >= half.x || Mathf.Abs(c.z) >= half.z) continue; // off the root's down line
            float left = c.x - half.x, right = c.x + half.x;
            if (left > -LegGap || right < LegGap) continue;
            box.center = new Vector3((left - LegGap) * 0.5f, c.y, c.z);
            box.size = new Vector3(-LegGap - left, box.size.y, box.size.z);
            BoxCollider other = hull.AddComponent<BoxCollider>();
            other.center = new Vector3((LegGap + right) * 0.5f, c.y, c.z);
            other.size = new Vector3(right - LegGap, box.size.y, box.size.z);
        }
    }
}

// The TW-7's legs, posed every frame on the host and on every client alike (visual only, nothing is networked): the
// gait advances from the unit's speed and yaw rate as its Rigidbody reports them (clients get both from the network
// sync, as GroundVehicle's own speed does), GroundGait poses pelvis, thighs, shins, feet and toes, the knee and
// lower-leg rams aim at each other and the sensor head sweeps. Past 1 km (displayDetail < 1) it rests, like the stock
// wheels.
internal sealed class GroundTw7Gait : MonoBehaviour
{
    private const float AnkleLimit = 30f * Mathf.Deg2Rad; // SPEC: the clevis joints open no gap within +-30 deg
    private const float ToeDroop = 12f;                   // toe plate nose down at the top of a full step, deg
    private const float PaceLag = 0.12f;                  // s: smooths the foot speed the stride is sized from
    private const float SwayM = 0.035f, SwayPeriod = 4.7f; // standing: the body shifts fore and aft ...
    private const float RiseM = 0.02f, RisePeriod = 3.1f;  // ... and breathes up and down
    private const float ScanDeg = 30f, ScanPeriod = 9f;   // sensor head sweep either side of the nose
    private const float Tau = 2f * Mathf.PI;

    private static readonly WalkerLegs Legs = GroundSpecs.Tw7Legs;
    private static readonly LegPose Rest = GroundGait.Leg(Legs, 0f, 0f, 0f); // the art's pose: angles are offsets from it

    [SerializeField] private GroundVehicle vehicle;
    [SerializeField] private Rigidbody body;
    [SerializeField] private Transform pelvis, head;
    [SerializeField] private Transform[] thighs, shins, feet, toes; // [0] left, [1] right
    [SerializeField] private Transform[] cylinders, rods;           // knee L, knee R, lower leg L, lower leg R
    [SerializeField] private Vector3[] cylinderAxes, rodAxes;       // rest axis of each half toward the other, parent space
    [SerializeField] private Vector3 pelvisRest;

    private float phase, pace, clock;

    // Runs on the template prefab after BindArt, in the art's rest pose (every node unrotated).
    internal static void Attach(GroundBuild build)
    {
        if (!build.HasArt) return;
        Transform pelvis = build.Node("pelvis"), head = build.Node("sensor_head");
        Transform[] thighs = Nodes(build, "thigh_L", "thigh_R"), shins = Nodes(build, "shin_L", "shin_R");
        Transform[] feet = Nodes(build, "foot_L", "foot_R"), toes = Nodes(build, "toe_L", "toe_R");
        Transform[] cylinders = Nodes(build, "piston_knee_L", "piston_knee_R", "piston_toe_L", "piston_toe_R");
        Transform[] rods = Nodes(build, "piston_knee_L_rod", "piston_knee_R_rod", "piston_toe_L_rod", "piston_toe_R_rod");
        Rigidbody body = build.Prefab.GetComponent<Rigidbody>();
        if (pelvis == null || head == null || thighs == null || shins == null || feet == null || toes == null ||
            cylinders == null || rods == null || body == null)
        {
            ModLog.WarnOnce("ground.tw7.gait", "TW-7 art lacks a rig node (SPEC.md); its legs stay in the rest pose");
            return;
        }
        var cylinderAxes = new Vector3[cylinders.Length];
        var rodAxes = new Vector3[rods.Length];
        for (int i = 0; i < cylinders.Length; i++)
        {
            Vector3 span = rods[i].position - cylinders[i].position;
            cylinderAxes[i] = cylinders[i].parent.InverseTransformDirection(span).normalized;
            rodAxes[i] = rods[i].parent.InverseTransformDirection(-span).normalized;
        }
        GroundTw7Gait gait = build.Prefab.AddComponent<GroundTw7Gait>();
        gait.vehicle = build.Vehicle;
        gait.body = body;
        gait.pelvis = pelvis;
        gait.head = head;
        gait.thighs = thighs;
        gait.shins = shins;
        gait.feet = feet;
        gait.toes = toes;
        gait.cylinders = cylinders;
        gait.rods = rods;
        gait.cylinderAxes = cylinderAxes;
        gait.rodAxes = rodAxes;
        gait.pelvisRest = pelvis.localPosition;
    }

    private static Transform[] Nodes(GroundBuild build, params string[] names)
    {
        var found = new Transform[names.Length];
        for (int i = 0; i < names.Length; i++)
            if ((found[i] = build.Node(names[i])) == null) return null;
        return found;
    }

    private void LateUpdate()
    {
        if (vehicle == null || body == null || pelvis == null || vehicle.disabled || vehicle.displayDetail < 1f) return; // dead, or out past 1 km
        float dt = Time.deltaTime;
        if (!(dt > 0f)) return;
        float speed = 0f, yawRate = 0f;
        if (!body.isKinematic) // parked (networkStationary): nothing moves
        {
            Transform root = vehicle.transform;
            speed = Vector3.Dot(body.linearVelocity, root.forward);
            yawRate = Vector3.Dot(body.angularVelocity, root.up);
        }
        // shortcut: starting and stopping resize the stride in place, so the feet slide home over about 0.3 s; add a
        // settling step if that shows up close.
        pace += (Mathf.Abs(speed) + Mathf.Abs(yawRate) * Legs.HalfSpan - pace) * Mathf.Min(dt / PaceLag, 1f);
        WalkerLegs paced = GroundGait.Pace(Legs, pace);
        phase = GroundGait.Advance(phase, speed * dt, yawRate * dt, paced);
        GroundGait.Shares(speed, yawRate, Legs.HalfSpan, out float left, out float right);
        clock += dt;
        float idle = 1f - Mathf.Min(pace / Legs.WalkSpeed, 1f);
        WalkerPose pose = GroundGait.Solve(paced, phase, left, right, idle * SwayM * Mathf.Sin(clock * Tau / SwayPeriod),
            idle * RiseM * Mathf.Sin(clock * Tau / RisePeriod));

        pelvis.localPosition = pelvisRest + new Vector3(0f, pose.Bob, pose.Sway);
        PoseLeg(0, pose.Left);
        PoseLeg(1, pose.Right);
        for (int i = 0; i < cylinders.Length; i++) AimRam(i);
        if (head != null)
        {
            // Keep the sensor head centered while player-controlled so the Gunner Optic on `sensor` stays steady.
            if (UnitControlState.ControlledUnit == vehicle)
                head.localRotation = Quaternion.RotateTowards(head.localRotation, Quaternion.identity, 180f * dt);
            else
                head.localRotation = Quaternion.Euler(0f, ScanDeg * Mathf.Sin(clock * Tau / ScanPeriod), 0f);
        }
    }

    private void PoseLeg(int side, in LegPose leg)
    {
        thighs[side].localRotation = Pitch(leg.Hip - Rest.Hip);
        shins[side].localRotation = Pitch(leg.Knee - Rest.Knee);
        // A planted foot never needs more than the limit (GroundDomainTests); a swinging one lets its sole trail.
        feet[side].localRotation = Pitch(Mathf.Clamp(leg.Ankle - Rest.Ankle, -AnkleLimit, AnkleLimit));
        toes[side].localRotation = Quaternion.Euler(ToeDroop * leg.Lift / Legs.StepHeight, 0f, 0f); // +X: toes down
    }

    // A gait angle (radians, positive toward the nose) about the joint's local X axis.
    private static Quaternion Pitch(float radians) => Quaternion.Euler(-radians * Mathf.Rad2Deg, 0f, 0f);

    // Each half of a ram turns about its eye so its rest axis points at the other half's eye (SPEC "Rams").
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
