using BoscaliSummer.Features.Cockpit.Runtime;

namespace BoscaliSummer.Features.Cockpit;

internal sealed class CockpitModule : BoscaliExtension
{
    public override string Id => "cockpit";
    public override string DisplayName => "Cockpit";
    public override string Summary => "Autopilot, HUD, scopes & radial menu";
    public override string Description => "Autopilot holds and autoland, tactical HUD board, cockpit scopes, radial action wheel, camera views, and cockpit QoL. Local client experience.";
    public override bool AffectsBattlefield => false;

    protected override ExtensionUnit[] CreateUnits() => new ExtensionUnit[]
    {
        new ChaffAndLaserNetUnit(),
        new AutopilotUnit(),
        new CockpitControlsUnit(),
        new HudBoardUnit(),
        new CockpitPerformanceUnit(),
        new CockpitQolUnit(),
    };
}
