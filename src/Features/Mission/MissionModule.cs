using BoscaliSummer.Features.Mission.Runtime;

namespace BoscaliSummer.Features.Mission;

internal sealed class MissionModule : BoscaliExtension
{
    public override string Id => "mission";
    public override string DisplayName => "Mission";
    public override string Summary => "Scenarios, gamemodes, PMC & ARES";
    public override string Description => "Custom scripted scenarios, WarBox/Fuzzball gamemodes, PMC faction, seasonal bosses, and host ARES game-master console.";
    public override bool AffectsBattlefield => true;

    protected override ExtensionUnit[] CreateUnits() => new ExtensionUnit[]
    {
        new ScenariosUnit(),
        new GamemodesUnit(),
        new PmcUnit(),
        new SpooktoberUnit(),
        new AresUnit(),
    };
}
