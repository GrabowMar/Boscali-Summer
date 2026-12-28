using BepInEx.Logging;
using BoscaliSummer.Features.Airframes.Runtime;

namespace BoscaliSummer.Features.Airframes;

/// <summary>
/// Entry point of the Aircraft extension: lists the units that install the added aircraft, hangar and tuning, drones,
/// ground vehicles and Vanguard weapons, and holds their shared log.
/// </summary>
internal sealed class AircraftModule : BoscaliExtension
{
    internal static ManualLogSource Log { get; private set; }

    public override string Id => "aircraft";
    public override string DisplayName => "Aircraft";
    public override string Summary => "Custom airframes, vehicles & Vanguard kit";
    public override string Description => "Additional aircraft, drones, ground vehicles, Vanguard weapons, custom hangar, liveries, and aircraft tuning parts. Optional synergy with Support orbital payloads.";
    public override bool AffectsBattlefield => true;

    protected override ExtensionUnit[] CreateUnits() =>
    [
        new AirframeCatalogueUnit(),
        new HangarAndTuningUnit(),
        new GrozaUnit(),
        new NightjarAndGigaflyUnit(),
        new RotorAndVtolAirframesUnit(),
        new JetAirframesUnit(),
        new VanguardArsenalUnit(),
    ];

    public override void Install(ModuleContext ctx)
    {
        ctx.BindState(() => Log = ctx.Logger, () => Log = null);
        InstallUnits(ctx);
    }
}
