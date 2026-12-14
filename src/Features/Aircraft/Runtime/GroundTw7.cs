using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Features.Airframes.Runtime;

// TW-7 Volot reverse-knee walker on the AFV8_IFV: torso = the donor turret, both arms = its gun (one elevation pivot
// between the shoulders), shoulder box = its missile launcher. A GroundVehicle underneath; only the legs walk.
internal sealed class GroundTw7 : GroundTemplate
{
    internal GroundTw7() : base(GroundSpecs.Tw7) { }

    protected override void Configure(GroundBuild build)
    {
        // DESIGN: traverse 60 deg/s, elevation -10..45, cannons 900 rpm, a four-cell missile box.
        Turret torso = build.Find<Turret>("turret");
        GroundBinding.SetTraverse(torso, 60f);
        GroundBinding.SetElevation(torso, -10f, 45f);
        GroundBinding.SetFireRate(build.Find<Gun>("turret/gun"), 900f);
        MissileLauncher box = build.Find<MissileLauncher>("turret/missileLauncher");
        if (box != null) box.ammo = 4;
    }

    protected override void BindArt(GroundBuild build)
    {
        BindTorso(build);
        BindLegs(build);
    }

    protected override void AddBehaviour(GroundBuild build) => AddWalkerGait(build);

    // turret, gun, muzzle_0/1 (a Gun fires all its muzzles each shot), launcher + cell_0..3, sensor onto the donor's
    // turret, turret/gun, turret/missileLauncher and scanner; hide the donor; colliders from col_*.
    private static void BindTorso(GroundBuild build) { }

    // pelvis, thigh_L/R, shin_L/R, foot_L/R (toe_L/R): measure WalkerLegs off the rest pose for the gait.
    private static void BindLegs(GroundBuild build) { }

    // A component that advances GroundGait from the vehicle's speed and yaw rate and poses the leg nodes every frame
    // (offsets from GroundGait.Leg(legs, 0, 0, 0), body bob on pelvis); host and clients animate locally.
    private static void AddWalkerGait(GroundBuild build) { }
}
