using System.Collections.Generic;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

// The militias' three vehicles, all on the AFV8_IFV: its turret carries a gun, a missile launcher, a detector and its own
// UnitPart, which is all that a gun on a pickup's bed needs. Art contracts: nomodkit mods/boscalisummer/vehicles/<id>/art/SPEC.md.
internal static class MilitiaMount
{
    internal const string Turret = "turret";
    internal const string Gun = "turret/gun";
    internal const string Launcher = "turret/missileLauncher";
}

// TK-79 Sirocco 4x4 technical: a 14.5 mm machine gun behind a shield, no missiles.
internal sealed class GroundTk79 : GroundTemplate
{
    private const float LowestDeg = -10f, HighestDeg = 65f;

    internal GroundTk79() : base(GroundSpecs.Tk79) { }

    protected override void Configure(GroundBuild build)
    {
        build.Definition.CanSlingLoad = false; // dropping a load switches off the root's first box, here the hull
        build.Definition.roleIdentity = new RoleIdentity { antiSurface = 0.35f, antiAir = 0.20f };
        Turret turret = build.Find<Turret>(MilitiaMount.Turret);
        GroundBinding.SetTraverse(turret, 95f);
        GroundBinding.SetElevation(turret, LowestDeg, HighestDeg);
        if (turret != null) turret.elevationRate = 70f;
        GroundBinding.SetVisualRange(build.Find<TargetDetector>(MilitiaMount.Turret), 3200f);
        GroundArms.SetGun(turret, build.Find<Gun>(MilitiaMount.Gun), Spec.Gun);
        GroundArms.Drop(turret, build.Find<MissileLauncher>(MilitiaMount.Launcher));
    }

    protected override void BindArt(GroundBuild build)
    {
        Turret turret = build.Find<Turret>(MilitiaMount.Turret);
        Gun gun = build.Find<Gun>(MilitiaMount.Gun);
        GroundBinding.HideDonor(build);
        GroundBinding.RemoveLods(build.Prefab);
        GroundBinding.TakeTurret(build, turret);
        GroundBinding.TakeGun(build, gun);
        GroundBinding.MoveScanner(build.Find<TargetDetector>(MilitiaMount.Turret), build.Node("sensor")); // the sight rides on the gun
        GroundBinding.ReplaceColliders(build);
        GroundBinding.SetWheels(build);
        GroundWheelSteer.Attach(build, steeredAxles: 1, maxSteerDeg: 32f, maxInnerDeg: 36f);
        GroundBinding.AddDeployable(build.Vehicle, build.Node("deploy_tailgate"), Vector3.zero, new Vector3(-90f, 0f, 0f), 1.2f);
        GroundGunStops.Attach(build, turret, gun, LowestDeg);
    }
}

// BV-72 Jackal tracked infantry fighting vehicle: the donor's 30 mm gun and guided missiles, the gun with far more elevation,
// the missiles in a box that rises out of the turret roof.
internal sealed class GroundBv72 : GroundTemplate
{
    private const float BoxHighestDeg = 32f;

    internal GroundBv72() : base(GroundSpecs.Bv72) { }

    protected override void Configure(GroundBuild build)
    {
        build.Definition.CanSlingLoad = false;
        Turret turret = build.Find<Turret>(MilitiaMount.Turret);
        GroundBinding.SetTraverse(turret, 40f);
        GroundBinding.SetElevation(turret, -6f, 72f);
        GroundBinding.SetVisualRange(build.Find<TargetDetector>(MilitiaMount.Turret), 4500f);
        GroundBinding.SetFireRate(build.Find<Gun>(MilitiaMount.Gun), 550f);
        GroundArms.SetRounds(turret, build.Find<MissileLauncher>(MilitiaMount.Launcher), 4); // two in the box, two stowed
    }

    protected override void BindArt(GroundBuild build)
    {
        Turret turret = build.Find<Turret>(MilitiaMount.Turret);
        GroundBinding.HideDonor(build);
        GroundBinding.RemoveLods(build.Prefab);
        GroundBinding.TakeTurret(build, turret);
        GroundBinding.TakeGun(build, build.Find<Gun>(MilitiaMount.Gun));
        GroundBinding.TakeLauncher(build, build.Find<MissileLauncher>(MilitiaMount.Launcher));
        GroundBinding.MoveScanner(build.Find<TargetDetector>(MilitiaMount.Turret), build.Node("sensor"));
        GroundBinding.ReplaceColliders(build);
        List<Transform> gear = build.Numbered("wheel_L", 1);
        gear.AddRange(build.Numbered("wheel_R", 1));
        foreach (string name in new[] { "sprocket_L", "sprocket_R", "idler_L", "idler_R" })
            if (build.Node(name) != null) gear.Add(build.Node(name));
        GroundBinding.SetWheels(build.Vehicle, gear);
        GroundBinding.SetTracks(build, "tracks");
    }

    protected override void AddBehaviour(GroundBuild build)
    {
        GroundMissileBox.Attach(build, build.Find<Turret>(MilitiaMount.Turret), build.Find<Gun>(MilitiaMount.Gun),
            build.Find<MissileLauncher>(MilitiaMount.Launcher), BoxHighestDeg);
        GroundRams.Attach(build, "gun_elev_L", "gun_elev_R", "atgm_lift"); // the bow vane never opens, so its rams rest
    }
}

// KR-375 Barge 6x6 anti-aircraft gun truck: twin 23 mm guns that fire in turn and two of the stock light truck's anti-aircraft
// missiles on the same cradle.
internal sealed class GroundKr375 : GroundTemplate
{
    private const float LowestDeg = -8f, SidesUpDeg = 0f, HighestDeg = 85f;

    internal GroundKr375() : base(GroundSpecs.Kr375) { }

    protected override void Configure(GroundBuild build)
    {
        build.Definition.CanSlingLoad = false;
        build.Definition.typeIdentity.radar = 0f; // it aims by eye, whatever the stock gun tank carries
        build.Definition.roleIdentity = new RoleIdentity { antiSurface = 0.30f, antiAir = 0.60f, antiMissile = 0.10f };
        Turret turret = build.Find<Turret>(MilitiaMount.Turret);
        GroundBinding.SetTraverse(turret, 80f);
        GroundBinding.SetElevation(turret, SidesUpDeg, HighestDeg);
        if (turret != null) turret.elevationRate = 60f;
        GroundBinding.SetVisualRange(build.Find<TargetDetector>(MilitiaMount.Turret), 4000f);
        GroundArms.SetGun(turret, build.Find<Gun>(MilitiaMount.Gun), Spec.Gun);
        GroundArms.SetMissile(turret, build.Find<MissileLauncher>(MilitiaMount.Launcher), "LightTruck1_AA", 2);
    }

    protected override void BindArt(GroundBuild build)
    {
        Turret turret = build.Find<Turret>(MilitiaMount.Turret);
        Gun gun = build.Find<Gun>(MilitiaMount.Gun);
        MissileLauncher missiles = build.Find<MissileLauncher>(MilitiaMount.Launcher);
        GroundBinding.HideDonor(build);
        GroundBinding.RemoveLods(build.Prefab);
        GroundBinding.TakeTurret(build, turret);
        GroundBinding.TakeGun(build, gun);
        GroundBinding.AlternateMuzzles(gun, turret);
        if (gun != null && missiles != null)
        {
            missiles.transform.SetParent(gun.transform, true); // on the cradle: the Turret elevates the guns, they take it along
            if (turret != null) turret.elevationTransform = gun.transform;
        }
        GroundBinding.TakeLauncher(build, missiles);
        GroundBinding.MoveScanner(build.Find<TargetDetector>(MilitiaMount.Turret), build.Node("sensor"));
        GroundBinding.ReplaceColliders(build);
        GroundBinding.SetWheels(build);
        GroundWheelSteer.Attach(build, steeredAxles: 1, maxSteerDeg: 30f, maxInnerDeg: 34f);

        // Stopped, it drops its sides (hinged below, so outward) and stands on two outriggers that slide out while their three
        // stages reach down.
        foreach (string side in new[] { "_L", "_R" })
        {
            float away = side == "_L" ? -1f : 1f;
            Deploy(build, "deploy_side" + side, Vector3.zero, new Vector3(0f, 0f, -178f * away), 2.5f);
            Deploy(build, "deploy_jack" + side, new Vector3(0.71f * away, 0f, 0f), Vector3.zero, 1.2f);
            foreach (string stage in new[] { "deploy_leg1", "deploy_leg2", "deploy_foot" })
                Deploy(build, stage + side, new Vector3(0f, -0.3f, 0f), Vector3.zero, 3f);
        }
        GroundGunStops.Attach(build, turret, gun, LowestDeg, build.Node("deploy_side_L"), SidesUpDeg);
    }

    private static void Deploy(GroundBuild build, string node, Vector3 offset, Vector3 turn, float seconds) =>
        GroundBinding.AddDeployable(build.Vehicle, build.Node(node), offset, turn, seconds);
}
