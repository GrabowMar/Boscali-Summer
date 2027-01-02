using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

// RK-6 Lasica fast 6x6 scout on the AFV8_IFV: unmanned 30 mm turret with two ATGM tubes, a mast sensor that rises
// when stopped. Art contract: nomodkit mods/boscalisummer/vehicles/rk6/art/SPEC.md.
internal sealed class GroundRk6 : GroundTemplate
{
    private const string TurretPath = "turret";
    private const string GunPath = "turret/gun";
    private const string LauncherPath = "turret/missileLauncher";

    internal GroundRk6() : base(GroundSpecs.Rk6) { }

    protected override void Configure(GroundBuild build)
    {
        // DESIGN: traverse 60 deg/s, elevation -8..50, sees 9000 m, 4 ATGMs. SPEC Arcs: past +-157 deg the barrel
        // would pass through the mast and the antenna whips, so the turret stops there.
        Turret turret = build.Find<Turret>(TurretPath);
        GroundBinding.SetTraverse(turret, 60f);
        GroundBinding.SetTraverseRange(turret, 157f);
        GroundBinding.SetElevation(turret, -8f, 50f);
        GroundBinding.SetVisualRange(build.Find<TargetDetector>(TurretPath), 9000f);
        MissileLauncher atgm = build.Find<MissileLauncher>(LauncherPath);
        if (atgm != null) atgm.ammo = 4;
    }

    protected override void BindArt(GroundBuild build)
    {
        Turret turret = build.Find<Turret>(TurretPath);
        Gun gun = build.Find<Gun>(GunPath);
        MissileLauncher atgm = build.Find<MissileLauncher>(LauncherPath);
        GroundBinding.HideDonor(build);
        GroundBinding.RemoveLods(build.Prefab);
        GroundBinding.TakeTurret(build, turret);
        GroundBinding.TakeGun(build, gun);
        GroundBinding.TakeLauncher(build, atgm);
        GroundBinding.MoveScanner(build.Find<TargetDetector>(TurretPath), build.Node("sensor"));
        GroundBinding.ReplaceColliders(build);
        GroundBinding.SetWheels(build);
        GroundWheelSteer.Attach(build, steeredAxles: 1, maxSteerDeg: 26f, maxInnerDeg: 30f);
        // SPEC Deploy: the mast slides 1.6 m up when the scout stops (the scanner rides on it) and drops when it drives.
        GroundBinding.AddDeployable(build.Vehicle, build.Node("deploy_mast"), new Vector3(0f, 1.6f, 0f), Vector3.zero, 3.5f);
    }
}
