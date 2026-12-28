using BoscaliSummer.Features.Theater.Runtime;

namespace BoscaliSummer.Features.Theater;

internal sealed class TheaterModule : BoscaliExtension
{
    public override string Id => "theater";
    public override string DisplayName => "Theater";
    public override string Summary => "Living war, objectives & urban combat";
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
