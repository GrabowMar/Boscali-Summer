using System;
using System.Collections.Generic;
using System.Reflection;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Airframes.Domain;
using NuclearOption.Jobs;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

// Small moving parts that several ground vehicles share. Each poses its own vehicle on every peer; nothing here is networked.

// Keeps a turret's gun off its own vehicle (GroundSpec.GunStops): the Turret reads its lower elevation stop on every aim step,
// so the stop follows the traverse. A gun that rests below it, because the turret has no target, is lifted.
internal sealed class GroundGunStops : MonoBehaviour
{
    private const float LiftDegPerSecond = 40f;
    private const float DownDeg = 150f; // a drop side this far over is out of the way

    [SerializeField] private Turret turret;
    [SerializeField] private Transform gun, side;
    [SerializeField] private int spec;
    [SerializeField] private float free, sideUp;

    // side: a drop side round the gun, which may not point below `sideUp` until that is down; null when there is none.
    internal static void Attach(GroundBuild build, Turret turret, Gun gun, float free, Transform side = null, float sideUp = 0f)
    {
        int index = System.Array.IndexOf(GroundSpecs.All, build.Spec);
        if (turret == null || gun == null || index < 0) return;
        GroundGunStops stops = build.Prefab.AddComponent<GroundGunStops>();
        stops.turret = turret;
        stops.gun = gun.transform;
        stops.side = side;
        stops.spec = index;
        stops.free = free;
        stops.sideUp = sideUp;
    }

    private void FixedUpdate()
    {
        if (turret == null || gun == null) return;
        bool shut = side != null && Mathf.Abs(Mathf.DeltaAngle(0f, side.localEulerAngles.z)) < DownDeg;
        float stop = GroundGunSector.Limit(Mathf.DeltaAngle(0f, turret.transform.localEulerAngles.y), shut ? sideUp : free,
            GroundSpecs.All[spec].GunStops);
        turret.minElevation = stop;
        float elevation = -Mathf.DeltaAngle(0f, gun.localEulerAngles.x);
        if (elevation < stop - 0.1f)
            gun.localRotation = Quaternion.Euler(-Mathf.MoveTowards(elevation, stop, LiftDegPerSecond * Time.fixedDeltaTime), 0f, 0f);
    }
}

// Hydraulic rams: the cylinder on one part and its rod on another, each modelled in the rest pose with its origin in its pin and
// pointing at the other. Both keep pointing at each other while the parts move.
internal sealed class GroundRams : MonoBehaviour
{
    [SerializeField] private Transform[] cylinders, rods;
    [SerializeField] private Vector3[] cylinderAxes, rodAxes; // towards the other pin at rest, in the half's own parent
    private Vector3[] lastSpans;

    // Nodes `<name>_barrel` and `<name>_rod`.
    internal static void Attach(GroundBuild build, params string[] names)
    {
        if (!build.HasArt) return;
        var barrels = new List<Transform>();
        var pistons = new List<Transform>();
        foreach (string name in names)
        {
            Transform cylinder = build.Node(name + "_barrel"), rod = build.Node(name + "_rod");
            if (cylinder == null || rod == null)
            {
                ModLog.WarnOnce("ground.rams." + build.Spec.Id + name, build.Spec.Code + " art lacks the ram " + name + "; it stays in the rest pose");
                continue;
            }
            barrels.Add(cylinder);
            pistons.Add(rod);
        }
        if (barrels.Count == 0) return;
        GroundRams rams = build.Prefab.AddComponent<GroundRams>();
        rams.cylinders = barrels.ToArray();
        rams.rods = pistons.ToArray();
        rams.cylinderAxes = new Vector3[barrels.Count];
        rams.rodAxes = new Vector3[barrels.Count];
        for (int i = 0; i < barrels.Count; i++)
        {
            Vector3 span = pistons[i].position - barrels[i].position;
            rams.cylinderAxes[i] = barrels[i].parent.InverseTransformDirection(span);
            rams.rodAxes[i] = pistons[i].parent.InverseTransformDirection(-span);
        }
    }

    private void LateUpdate()
    {
        if (cylinders == null || cylinders.Length == 0) return;
        CameraStateManager camMgr = SceneSingleton<CameraStateManager>.i;
        Transform camTf = camMgr != null && camMgr.mainCamera != null ? camMgr.mainCamera.transform
            : (Camera.main != null ? Camera.main.transform : null);
        if (camTf != null && (camTf.position - transform.position).sqrMagnitude > 160000f) return;

        if (lastSpans == null || lastSpans.Length != cylinders.Length) lastSpans = new Vector3[cylinders.Length];
        for (int i = 0; i < cylinders.Length; i++)
        {
            Transform cylinder = cylinders[i], rod = rods[i];
            if (cylinder == null || rod == null) continue;
            Vector3 span = rod.position - cylinder.position;
            if (span.sqrMagnitude < 1e-6f) continue;
            if ((span - lastSpans[i]).sqrMagnitude < 1e-6f) continue;
            lastSpans[i] = span;
            cylinder.localRotation = Quaternion.FromToRotation(cylinderAxes[i], cylinder.parent.InverseTransformDirection(span));
            rod.localRotation = Quaternion.FromToRotation(rodAxes[i], rod.parent.InverseTransformDirection(-span));
        }
    }
}

// A missile box that lies flat on its turret and rises while that has something to shoot at, or while a player has chosen its
// missiles: a little above the line of the gun, which already points there.
internal sealed class GroundMissileBox : MonoBehaviour
{
    private const float AboveGunDeg = 4f, DegPerSecond = 25f, LingerS = 6f;

    [SerializeField] private Turret turret;
    [SerializeField] private MissileLauncher launcher;
    [SerializeField] private Transform gun;
    [SerializeField] private float highest, lowest;
    private int loaded;
    private float raised, fired = float.NegativeInfinity;

    // lowestDeg: what it needs at least to shoot clear of its own vehicle.
    internal static void Attach(GroundBuild build, Turret turret, Gun gun, MissileLauncher launcher, float highestDeg, float lowestDeg = 6f)
    {
        if (!build.HasArt || turret == null || gun == null || launcher == null) return;
        GroundMissileBox box = build.Prefab.AddComponent<GroundMissileBox>();
        box.turret = turret;
        box.launcher = launcher;
        box.gun = gun.transform;
        box.highest = highestDeg;
        box.lowest = lowestDeg;
    }

    private void FixedUpdate()
    {
        if (turret == null || launcher == null || gun == null) return;
        // The machines of the other players do not know the choice and may not know the target, but see a missile leave.
        int ammo = launcher.ammo;
        if (ammo < loaded) fired = Time.time;
        loaded = ammo;
        float wanted = 0f;
        if (Time.time - fired < LingerS || (ammo > 0 && (turret.GetTarget() != null || UnitControlState.IsWeaponChosen(launcher))))
            wanted = Mathf.Clamp(AboveGunDeg - Mathf.DeltaAngle(0f, gun.localEulerAngles.x), lowest, highest);
        if (Mathf.Approximately(raised, wanted)) return;
        raised = Mathf.MoveTowards(raised, wanted, DegPerSecond * Time.fixedDeltaTime);
        launcher.transform.localRotation = Quaternion.Euler(-raised, 0f, 0f);
    }
}

/// <summary>
/// Visually steers front wheel axles via Ackermann knuckles without fighting stock <c>GroundVehicle.AnimateWheels</c>
/// spin, auto-yields when third-party <c>PlayableVehicles</c> replaces wheel renderers, and informs its
/// <c>AutomaticDrive</c> spec of multi-axle front steering counts via reflection-only soft interop.
/// </summary>
[DefaultExecutionOrder(-50)]
internal sealed class GroundWheelSteer : MonoBehaviour
{
    private const float ApplyEpsilonDeg = 0.05f;
    private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private static bool pvFieldsResolved;
    private static FieldInfo pvAutomaticDriveField;
    private static FieldInfo pvSteeredAxlesField;
    private static FieldInfo pvAxleZField;
    private static FieldInfo pvMaxSteerDegField;

    [SerializeField] private GroundVehicle vehicle;
    [SerializeField] private Transform[] knuckles;
    [SerializeField] private Quaternion[] restRotations;
    [SerializeField] private float[] wheelAxleZ;
    [SerializeField] private float[] wheelX;
    [SerializeField] private Renderer watchRenderer;
    [SerializeField] private int steeredAxles;
    [SerializeField] private float pivotZ;
    [SerializeField] private float refWheelbase;
    [SerializeField] private float maxSteerDeg;
    [SerializeField] private float maxInnerDeg;

    private bool pvChecked;
    private bool hasPrevPose;
    private Vector3 prevPos;
    private float prevYawDeg;
    private float targetCenterDeg;
    private float currentCenterDeg;
    private float appliedCenterDeg = float.NaN;

    /// <summary>
    /// Wraps <c>wheel_L1..N</c> and <c>wheel_R1..N</c> for the first <paramref name="steeredAxles"/> front axles
    /// in sibling steering knuckles so <c>GroundVehicle.AnimateWheels</c> spins each wheel cleanly about local X.
    /// </summary>
    internal static void Attach(GroundBuild build, int steeredAxles, float maxSteerDeg, float maxInnerDeg)
    {
        if (build == null || !build.HasArt || build.Vehicle == null || steeredAxles < 1) return;

        List<Transform> left = build.Numbered("wheel_L", 1);
        List<Transform> right = build.Numbered("wheel_R", 1);
        int axleCount = Math.Min(left.Count, right.Count);
        if (axleCount < 2) return;

        int clampedSteered = Math.Clamp(steeredAxles, 1, axleCount - 1);
        Transform root = build.Prefab.transform;
        var axleZ = new float[axleCount];
        for (int i = 0; i < axleCount; i++)
        {
            Vector3 lLocal = root.InverseTransformPoint(left[i].position);
            Vector3 rLocal = root.InverseTransformPoint(right[i].position);
            axleZ[i] = 0.5f * (lLocal.z + rLocal.z);
        }

        float pivot = GroundWheelSteerDomain.ComputeRearPivotZ(axleZ, clampedSteered);
        float wheelbase = axleZ[0] - pivot;
        if (!float.IsFinite(pivot) || wheelbase <= 0.1f) return;

        var steerKnuckles = new List<Transform>(clampedSteered * 2);
        var restRots = new List<Quaternion>(clampedSteered * 2);
        var zList = new List<float>(clampedSteered * 2);
        var xList = new List<float>(clampedSteered * 2);
        Renderer firstRenderer = null;

        for (int i = 0; i < clampedSteered; i++)
        {
            WrapWheel(left[i], root, axleZ[i], steerKnuckles, restRots, zList, xList, ref firstRenderer);
            WrapWheel(right[i], root, axleZ[i], steerKnuckles, restRots, zList, xList, ref firstRenderer);
        }
        if (steerKnuckles.Count == 0) return;

        GroundWheelSteer comp = build.Prefab.AddComponent<GroundWheelSteer>();
        comp.vehicle = build.Vehicle;
        comp.knuckles = steerKnuckles.ToArray();
        comp.restRotations = restRots.ToArray();
        comp.wheelAxleZ = zList.ToArray();
        comp.wheelX = xList.ToArray();
        comp.watchRenderer = firstRenderer;
        comp.steeredAxles = clampedSteered;
        comp.pivotZ = pivot;
        comp.refWheelbase = wheelbase;
        comp.maxSteerDeg = maxSteerDeg;
        comp.maxInnerDeg = maxInnerDeg;
    }

    private static void WrapWheel(
        Transform wheel,
        Transform root,
        float z,
        List<Transform> knuckles,
        List<Quaternion> restRots,
        List<float> zList,
        List<float> xList,
        ref Renderer firstRenderer)
    {
        if (wheel == null || wheel.parent == null) return;
        Vector3 localInRoot = root.InverseTransformPoint(wheel.position);
        var knuckleGo = new GameObject("steer_" + wheel.name);
        knuckleGo.layer = wheel.gameObject.layer;
        Transform knuckle = knuckleGo.transform;
        knuckle.SetParent(wheel.parent, false);
        knuckle.localPosition = wheel.localPosition;
        knuckle.localRotation = wheel.localRotation;
        knuckle.localScale = Vector3.one;

        wheel.SetParent(knuckle, false);
        wheel.localPosition = Vector3.zero;
        wheel.localRotation = Quaternion.identity;

        knuckles.Add(knuckle);
        restRots.Add(knuckle.localRotation);
        zList.Add(z);
        xList.Add(localInRoot.x);
        if (firstRenderer == null) firstRenderer = wheel.GetComponent<Renderer>();
    }

    private void Awake() => pvChecked = TryPatchPlayableVehicles();

    private void Start()
    {
        if (!pvChecked) pvChecked = TryPatchPlayableVehicles();
    }

    private void Update()
    {
        if (knuckles == null || knuckles.Length == 0 || vehicle == null || vehicle.disabled || vehicle.displayDetail < 1)
            return;

        if (IsExternallyDriven())
        {
            targetCenterDeg = 0f;
            return;
        }

        if (vehicle.LocalSim && vehicle.JobFields.IsCreated && !Ptr<GroundVehicleFields>.JobRunningSafety)
        {
            ref GroundVehicleFields fields = ref vehicle.JobFields.Ref();
            float cmd = GroundWheelSteerDomain.RecoverSteerCommand(fields.inputs.steering, fields.angularVelocity.y);
            targetCenterDeg = cmd * maxSteerDeg;
            hasPrevPose = false;
            return;
        }

        float dt = Time.deltaTime;
        Vector3 pos = transform.position;
        float yawDeg = transform.eulerAngles.y;
        if (hasPrevPose && dt > 1e-4f)
        {
            float forwardSpeed = Vector3.Dot(pos - prevPos, transform.forward) / dt;
            float yawRateRad = Mathf.DeltaAngle(prevYawDeg, yawDeg) * Mathf.Deg2Rad / dt;
            targetCenterDeg = GroundWheelSteerDomain.KinematicCenterAngleDeg(forwardSpeed, yawRateRad, refWheelbase, maxSteerDeg);
        }
        prevPos = pos;
        prevYawDeg = yawDeg;
        hasPrevPose = true;
    }

    private void LateUpdate()
    {
        if (knuckles == null || knuckles.Length == 0 || vehicle == null || vehicle.disabled || vehicle.displayDetail < 1)
            return;

        if (IsExternallyDriven())
        {
            if (appliedCenterDeg != 0f)
            {
                currentCenterDeg = 0f;
                ApplyAngles(0f);
            }
            return;
        }

        currentCenterDeg = GroundWheelSteerDomain.StepAngle(
            currentCenterDeg, targetCenterDeg, GroundWheelSteerDomain.SteerSlewDegPerS, Time.deltaTime);

        if (float.IsFinite(appliedCenterDeg) && Mathf.Abs(currentCenterDeg - appliedCenterDeg) < ApplyEpsilonDeg)
            return;

        ApplyAngles(currentCenterDeg);
    }

    private bool IsExternallyDriven() =>
        watchRenderer != null && (!watchRenderer.enabled || !watchRenderer.gameObject.activeInHierarchy);

    private void ApplyAngles(float centerDeg)
    {
        appliedCenterDeg = centerDeg;
        for (int i = 0; i < knuckles.Length; i++)
        {
            Transform knuckle = knuckles[i];
            if (knuckle == null) continue;
            float deg = GroundWheelSteerDomain.AckermannWheelDeg(
                wheelAxleZ[i], wheelX[i], pivotZ, refWheelbase, centerDeg, maxInnerDeg);
            knuckle.localRotation = restRotations[i] * Quaternion.Euler(0f, deg, 0f);
        }
    }

    // Reflection-only soft interop: PlayableVehicles AutomaticChassis defaults SteeredAxles = 1 on all mod vehicles.
    // Runs once on Awake (and once on Start if late-installed) against definition.unitPrefab's PvVehicle.AutomaticDrive.
    private bool TryPatchPlayableVehicles()
    {
        if (steeredAxles <= 1 || vehicle == null || vehicle.definition == null) return true;
        try
        {
            GameObject prefab = vehicle.definition.unitPrefab;
            Component pv = prefab != null ? prefab.GetComponent("PvVehicle") : null;
            if (pv == null) pv = GetComponent("PvVehicle");
            if (pv == null) return false;

            if (!pvFieldsResolved)
            {
                pvAutomaticDriveField = pv.GetType().GetField("AutomaticDrive", AnyInstance);
                pvFieldsResolved = true;
            }
            if (pvAutomaticDriveField == null) return true;

            object drive = pvAutomaticDriveField.GetValue(pv);
            if (drive == null) return false;

            Type driveType = drive.GetType();
            if (pvSteeredAxlesField == null || pvSteeredAxlesField.DeclaringType != driveType)
            {
                pvSteeredAxlesField = driveType.GetField("SteeredAxles", AnyInstance);
                pvAxleZField = driveType.GetField("AxleZ", AnyInstance);
                pvMaxSteerDegField = driveType.GetField("MaxSteerDeg", AnyInstance);
            }
            if (pvSteeredAxlesField == null || pvAxleZField == null) return true;
            if (!(pvAxleZField.GetValue(drive) is float[] pvAxles)) return true;

            int desired = GroundWheelSteerDomain.ResolvePlayableVehiclesSteeredAxles(steeredAxles, pvAxles.Length);
            if (desired > 1 && pvSteeredAxlesField.GetValue(drive) is int current && current < desired)
            {
                pvSteeredAxlesField.SetValue(drive, desired);
                if (pvMaxSteerDegField != null && maxSteerDeg > 0f &&
                    pvMaxSteerDegField.GetValue(drive) is float curMax && curMax > maxSteerDeg)
                {
                    pvMaxSteerDegField.SetValue(drive, maxSteerDeg);
                }
            }
            return true;
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("ground.wheelsteer.pv", ex);
            return true;
        }
    }
}
