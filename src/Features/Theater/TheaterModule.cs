using BoscaliSummer.Features.Theater.Runtime;

namespace BoscaliSummer.Features.Theater;

/// <summary>
/// Entry point of the Theater extension: its name and description, and the list of units it starts, from ground AI and
/// territory to trenches, combat changes, city sieges and the war.
/// </summary>
internal sealed class TheaterModule : BoscaliExtension
{
    public override string Id => "theater";
    public override string DisplayName => "Theater";
    public override string Summary => "Living war, frontlines & urban combat";
    public override string Description => "Territory control, AI generals, production, convoys, trenches, naval fronts, world events, air survival, combat rules, and urban sieges. Optional synergies with Command, Support, and Wing.";
    public override bool AffectsBattlefield => true;

    protected override ExtensionUnit[] CreateUnits() => new ExtensionUnit[]
    {
        new UnitLobotomyUnit(),
        new TerritoryAndNavalUnit(),
        new TrenchesUnit(),
        new CombatAdjustUnit(),
        new UrbanCombatUnit(),
        new WarSpineUnit(),
    };
}
