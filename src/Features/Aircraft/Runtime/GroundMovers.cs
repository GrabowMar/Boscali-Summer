using System.Collections.Generic;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Airframes.Domain;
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
