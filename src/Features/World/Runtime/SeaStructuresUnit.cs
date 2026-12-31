using System;
using BoscaliSummer.Features.World.Patches;

namespace BoscaliSummer.Features.World.Runtime;

/// <summary>
/// Switches on what stands or sails at sea: patches and services for oil platforms, sea forts, the carrier Clause Nine and
/// the submarine Fathom.
/// </summary>
internal sealed class SeaStructuresUnit : ExtensionUnit
{
    public override string UnitId => "sea-structures";

    public override Type[] PatchTypes => new[]
    {
        typeof(SeaEncyclopediaPatch),
        typeof(SeaPrefabPatch),
        typeof(FathomAfloatPatch),
        typeof(FathomMissilePatch),
        typeof(FathomWaterPatch),
        typeof(SeaFacilityCategoryPatch),
        typeof(ClauseNineStopPatch),
        typeof(ClauseNineGoAroundPatch),
        typeof(ClauseNineSpawnPatch),
        typeof(ClimbOutPatch),
        typeof(ParkedAircraftPatch),
        typeof(DryBelowDeckPatch),
    };

    public override void Install(ModuleContext ctx)
    {
        var seaSettings = new SeaStructureSettings(ctx.Settings("SeaStructures"));
        SeaStructureService seaService = ctx.AddComponent<SeaStructureService>();
        seaService.Configure(seaSettings);
        ctx.AddRunner(seaService, TickMask.Frame, NetRole.Any, resetOrder: 20);
        ctx.AddService(seaService);
        ctx.BindPort(SubmarineState.Slot, new FathomHelm());
        ctx.AddRunner(ctx.AddComponent<ClauseNineAboard>(), TickMask.Frame, NetRole.Any, resetOrder: 20);
    }
}
