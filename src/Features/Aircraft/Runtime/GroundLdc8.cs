using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Features.Airframes.Runtime;

// LDC-8 Roj 8-axle drone carrier on the Truck2-MLRS: the MLRS turret and launcher become the elevating 24-cell drone
// magazine; MobileArtilleryAI on the root keeps it an artillery unit that answers fire-support requests.
internal sealed class GroundLdc8 : GroundTemplate
{
    private const string TurretPath = "MLRS_platform/Turret";
    private const string LauncherPath = "MLRS_platform/Turret/launcherElevation";

    internal GroundLdc8() : base(GroundSpecs.Ldc8) { }

    protected override void Configure(GroundBuild build)
    {
        // DESIGN: 24 rounds, one every 0.8 s, 60 s reload; the box elevates from flat to 40 degrees.
        GroundBinding.SetLauncher(build.Find<MissileLauncher>(LauncherPath), 24, 0.8f, 60f);
        GroundBinding.SetElevation(build.Find<Turret>(TurretPath), 0f, 40f);
        UseKrd9Munition(build);
    }

    protected override void BindArt(GroundBuild build)
    {
        BindMagazine(build);
        BindWheels(build);
        BindJacks(build);
    }

    // launcher.missile = the KRD-9 Kanyuk (Kr37Domain's key; Kr37Template registers it before the ground vehicles)
    // once it is proven to fly from a ground launcher; until then and without it the donor rocket stays.
    private static void UseKrd9Munition(GroundBuild build) { }

    // turret (box traverse), launcher (the elevating box, origin = hinge) + cell_0..23, sensor onto the donor's
    // Turret, launcherElevation and scanner; hide the donor; colliders from col_*.
    private static void BindMagazine(GroundBuild build) { }

    // wheel_L1..8 / wheel_R1..8 -> GroundBinding.SetWheels.
    private static void BindWheels(GroundBuild build) { }

    // deploy_jack_* (optional): retarget the donor's MLRS_platform/legs deployable or add new ones.
    private static void BindJacks(GroundBuild build) { }
}
