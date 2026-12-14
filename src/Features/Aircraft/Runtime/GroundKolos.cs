using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Features.Airframes.Runtime;

// Kolos land cruiser on the MBT (Type-12): its own MBT_turret forward, the rest grafted from stock ground vehicles
// (never ship parts): an aft MBT_turret, RadarSAM1's radar turret with its 16-cell launcher as the VLS, four
// Truck2-CRAM CIWS. 3800 t on four track units; GroundSuspension scales spring and damper to the vanilla sag.
internal sealed class GroundKolos : GroundTemplate
{
    internal GroundKolos() : base(GroundSpecs.Kolos) { }

    protected override void Configure(GroundBuild build)
    {
        GraftAftTurret(build);
        GraftVls(build);
        GraftCiws(build);
    }

    protected override void BindArt(GroundBuild build)
    {
        BindHull(build);
        BindTracks(build);
        BindTurrets(build);
    }

    // GroundGraft.Clone(build, "MBT", "MBT_turret", root, "turret_aft"), placed aft even without art.
    private static void GraftAftTurret(GroundBuild build) { }

    // GroundGraft.Clone(build, "RadarSAM1", "turret", root, "vls"): its Radar and 16-cell missileLauncher.
    private static void GraftVls(GroundBuild build) { }

    // GroundGraft.Clone(build, "Truck2-CRAM", "CIWS_turret", root, ...) four times: ciws_FL, ciws_FR, ciws_AL, ciws_AR.
    private static void GraftCiws(GroundBuild build) { }

    // Hide the donor and the grafts' meshes; colliders from col_*.
    private static void BindHull(GroundBuild build) { }

    // track_L1.. / track_R1.. -> GroundBinding.SetTracks; the BSMP "track" material already is the MBT's tread.
    private static void BindTracks(GroundBuild build) { }

    // turret/gun/muzzle_0..1 on MBT_turret, turret_aft/gun_aft/muzzle_aft_0..1, vls + vls_cell_0..15 (rotate the cells
    // to fire up), ciws_* with _gun and _muzzle, mg/mg_gun/mg_muzzle on MBT_turret/mgTurret (or drop it).
    private static void BindTurrets(GroundBuild build) { }
}
