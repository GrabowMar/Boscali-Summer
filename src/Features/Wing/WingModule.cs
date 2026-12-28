using BoscaliSummer.Features.Wing.Runtime;

namespace BoscaliSummer.Features.Wing;

/// <summary>
/// Entry point of the Wing extension: its name and description for players and the list of its units: squad and
/// progression, direct unit control, and AI wingman command.
/// </summary>
internal sealed class WingModule : BoscaliExtension
{
    public override string Id => "wing";
    public override string DisplayName => "Wing";
    public override string Summary => "AI wingmen, squad hunts & unit control";
    public override string Description => "Commandable AI wingmen, squadron roster, ace hunts, career progression, and direct ground/naval/on-foot unit control. Optional synergy with Support perks.";
    public override bool AffectsBattlefield => true;

    protected override ExtensionUnit[] CreateUnits() => new ExtensionUnit[]
    {
        new WingSquadAndProgressionUnit(),
        new UnitControlUnit(),
        new WingCommandUnit(),
    };
}
