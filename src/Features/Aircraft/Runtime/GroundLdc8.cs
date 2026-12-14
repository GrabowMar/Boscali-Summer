using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

// LDC-8 Roj 8-axle drone carrier on the Truck2-MLRS: the MLRS turret and launcher become the elevating 24-cell drone
// magazine; MobileArtilleryAI on the root keeps it an artillery unit that answers fire-support requests. Art contract:
// nomodkit mods/boscalisummer/vehicles/ldc8/art/SPEC.md.
internal sealed class GroundLdc8 : GroundTemplate
{
    private const string TurretPath = "MLRS_platform/Turret";
    private const string LauncherPath = "MLRS_platform/Turret/launcherElevation";

    // KRD-9 ground launch. Its thrust only just beats its weight and its wing needs ~120 m/s, so from the donor's 20 m/s
    // kick it sags into the ground: the canister booster throws it out at this speed, and the box rises at least this
    // far to fire (the Turret aims a missile straight at a ground target, which would leave the box flat).
    private const float Krd9EjectionMs = 100f;
    private const float Krd9LaunchElevationDeg = 30f;

    internal GroundLdc8() : base(GroundSpecs.Ldc8) { }

    protected override void Configure(GroundBuild build)
    {
        // DESIGN: 24 rounds, one every 0.8 s, 60 s reload; the box elevates from flat to 40 degrees. The donor turret
        // already turns all round (traverseRange 1000) and stows facing forward.
        MissileLauncher launcher = build.Find<MissileLauncher>(LauncherPath);
        Turret turret = build.Find<Turret>(TurretPath);
        GroundBinding.SetLauncher(launcher, 24, 0.8f, 60f);
        GroundBinding.SetElevation(turret, 0f, 40f);
        UseKrd9Munition(launcher, turret);
        // A 38 t carrier is no sling load, and a sling drop would switch off the root's first box (col_cab, LEDGER).
        build.Definition.CanSlingLoad = false;
    }

    // The KRD-9 Kanyuk with its own weapon info (name, 400 m..45 km, mass per round) when the KR-37 code registered it,
    // which it does before the ground vehicles; otherwise the donor rocket stays. Only this clone's launcher changes: the
    // KR-37's air launch keeps its own mount. Fired at 30 deg or more, the 200 m fire line-cast from the hinge also clears
    // our cab (flat, it hits col_cab and the Turret never fires forward). StowForward still lays the box flat.
    // shortcut: the KRD-9's IR seeker drops a target it cannot see from the tube and flies straight on, so datalink
    // targets over the horizon waste drones (gating on line of sight from the hinge also skipped visible targets);
    // give ground launches a datalink seeker when the carrier must strike over ridges.
    private static void UseKrd9Munition(MissileLauncher launcher, Turret turret)
    {
        MissileDefinition krd9 = Kr37Krd9Store.Definition;
        Missile drone = krd9 != null && krd9.unitPrefab != null ? krd9.unitPrefab.GetComponent<Missile>() : null;
        if (launcher == null || drone == null || drone.GetWeaponInfo() == null) return;
        launcher.missile = krd9;
        launcher.info = drone.GetWeaponInfo();
        GameRefs.GroundRefs.LauncherEjectionVelocity?.SetValue(launcher, new Vector3(0f, 0f, Krd9EjectionMs));
        GroundBinding.SetElevation(turret, Krd9LaunchElevationDeg, 40f);
    }

    protected override void BindArt(GroundBuild build)
    {
        Turret turret = build.Find<Turret>(TurretPath);
        MissileLauncher launcher = build.Find<MissileLauncher>(LauncherPath);
        GroundBinding.HideDonor(build);                  // the donor's outrigger legs too: our jacks stand in for them
        GroundBinding.RemoveLods(build.Prefab);
        GroundBinding.TakeTurret(build, turret);         // turret = the box traverse; the ram cylinder rides on it
        GroundBinding.TakeLauncher(build, launcher);     // launcher = the box (origin = hinge), cell_0..23 at the tube mouths
        GroundBinding.MoveScanner(build.Find<TargetDetector>(""), build.Node("sensor"));
        GroundBinding.ReplaceColliders(build);           // col_cab and col_body on the hull, col_box on the launcher part
        GroundBinding.SetWheels(build);                  // wheel_L1..8, wheel_R1..8
        // SPEC Deploy: the four stabiliser jacks drop 0.5 m when the carrier stops and rise when it drives.
        foreach (Transform jack in build.Prefixed("deploy_jack_"))
            GroundBinding.AddDeployable(build.Vehicle, jack, new Vector3(0f, -0.5f, 0f), Vector3.zero, 2f);
    }

    protected override void AddBehaviour(GroundBuild build) => GroundLdc8Rams.Attach(build, build.Find<MissileLauncher>(LauncherPath));
}

// The two hydraulic rams under the box (SPEC "Rams"): the cylinder `ram` on the turret and the rod `ram_rod` on the box
// both look from the cylinder's eye to the rod's eye (aiming +z of each at the other would flip the rod). Re-aimed
// whenever the Turret moves the box, on the host and on every client alike (each peer poses its own box); traverse
// carries both, so only the elevation changes their line.
internal sealed class GroundLdc8Rams : MonoBehaviour
{
    [SerializeField] private Transform box, cylinder, rod;
    private Quaternion aimedFor; // the box pose the rams were last aimed for; the default (0,0,0,0) matches none

    internal static void Attach(GroundBuild build, MissileLauncher launcher)
    {
        if (!build.HasArt) return;
        Transform cylinder = build.Node("ram"), rod = build.Node("ram_rod");
        if (cylinder == null || rod == null || launcher == null)
        {
            ModLog.WarnOnce("ground.ldc8.rams", "LDC-8 art lacks ram or ram_rod (SPEC.md); its rams stay in the rest pose");
            return;
        }
        GroundLdc8Rams rams = build.Prefab.AddComponent<GroundLdc8Rams>();
        rams.box = launcher.transform; // the elevation pivot the Turret turns; our launcher node rides on it
        rams.cylinder = cylinder;
        rams.rod = rod;
    }

    private void LateUpdate()
    {
        Quaternion pose = box.localRotation;
        if (pose == aimedFor) return;
        aimedFor = pose;
        Quaternion look = Quaternion.LookRotation(rod.position - cylinder.position, box.up);
        cylinder.rotation = look;
        rod.rotation = look;
    }
}
