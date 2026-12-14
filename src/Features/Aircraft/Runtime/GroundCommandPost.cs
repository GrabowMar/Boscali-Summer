using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

// HLT / MSV Command Post (GroundSpecs.HltCommandPost on HLT-R, GroundSpecs.MsvCommandPost on Truck2-R): the stock radar
// truck with a command shelter instead of its radar upfit. Cab, chassis, wheels and outrigger legs stay the donor's,
// and so do its RDR type, size, armour, speeds and ride height; the spec adds 1 t and sets the value. Art contract:
// nomodkit mods/boscalisummer/vehicles/cp/art/SPEC.md (both BSMPs carry the same nodes).
internal sealed class GroundCommandPost : GroundTemplate
{
    private const string UpfitPath = "upfit";             // UnitPart (5 t), collider, deploy hinge; never deactivate it
    private const string HingePath = "upfit/radarHinge";  // the donor radar deployable moves this
    private const string RadarPath = "upfit/radarHinge/radar";
    private const float DeploySeconds = 5f;               // the donors' deploy rate, 0.2 per second
    private static readonly Vector3 MastStroke = new Vector3(0f, 1.5f, 0f); // each section, up its parent's axis

    internal GroundCommandPost(GroundSpec spec) : base(spec) { }

    // The stock wreck of every HLT / MSV variant is the burnt bare chassis: it stays, with our shelter charred on it.
    protected override bool KeepsDonorBody => true;

    protected override void BindArt(GroundBuild build)
    {
        Transform upfit = build.Prefab.transform.Find(UpfitPath);
        Transform hinge = build.Prefab.transform.Find(HingePath);
        Radar radar = build.Find<Radar>(RadarPath);
        Transform sensor = build.Node("sensor"), spin = build.Node("radar_spin");

        // The stock body, hinge and dish go; the outrigger legs (also under upfit) stay.
        MeshRenderer body = upfit != null ? upfit.GetComponent<MeshRenderer>() : null;
        if (body != null) body.enabled = false;
        GroundBinding.HideDonor(build, HingePath);

        // The donor Radar (with its UnitPart and deploy collider) rides the mast top and spins our panel. It leaves upfit
        // before the colliders there are replaced, so its own box survives, fitted to the panel.
        if (radar != null && sensor != null)
        {
            GroundBinding.AttachTo(radar.transform, sensor);
            GroundBinding.MoveScanner(radar, sensor); // the HLT's upfit TargetDetector shares this scanner
            GroundBinding.RetargetRotators(radar, spin);
            GroundBinding.FitCollider(radar.GetComponent<BoxCollider>(), spin);
        }

        // The shelter is the upfit part: col_shelter's box replaces the stock body's collider on that UnitPart.
        Transform shelterProxy = build.Node("col_shelter");
        if (shelterProxy != null && upfit != null) shelterProxy.SetParent(upfit, true);
        GroundBinding.ReplaceColliders(build, UpfitPath);

        // SPEC deploy values. The donor radar deployable raises the first mast section (the radar works only deployed and
        // its collider only when fully up, as vanilla); the other sections and both dishes move with it.
        Transform mast = build.Node("deploy_mast_1");
        if (mast != null)
            GroundBinding.RetargetDeployable(build.Vehicle, hinge, mast, Vector3.zero, Vector3.zero, mast.localPosition,
                mast.localPosition + MastStroke);
        GroundBinding.AddDeployable(build.Vehicle, build.Node("deploy_mast_2"), MastStroke, Vector3.zero, DeploySeconds);
        GroundBinding.AddDeployable(build.Vehicle, build.Node("deploy_mast_3"), MastStroke, Vector3.zero, DeploySeconds);
        GroundBinding.AddDeployable(build.Vehicle, build.Node("deploy_dish"), Vector3.zero, new Vector3(-50f, 0f, 0f), DeploySeconds);
        GroundBinding.AddDeployable(build.Vehicle, build.Node("deploy_dish2"), Vector3.zero, new Vector3(55f, 0f, 0f), DeploySeconds);
    }
}
