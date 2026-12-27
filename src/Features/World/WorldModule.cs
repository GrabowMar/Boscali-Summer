using BoscaliSummer.Features.World.Runtime;

namespace BoscaliSummer.Features.World;

internal sealed class WorldModule : BoscaliExtension
{
    public override string Id => "world";
    public override string DisplayName => "World";
    public override string Summary => "Custom maps, dynamic weather & sea forts";
    public override string Description => "Additional theater maps, dynamic cloud/rain weather systems, and armed sea structures/oil platforms.";
    public override bool AffectsBattlefield => true;

    protected override ExtensionUnit[] CreateUnits() => new ExtensionUnit[]
    {
        new MapsUnit(),
        new SeaStructuresUnit(),
        new ModularBaseUnit(),
        new WeatherUnit(),
    };
}
