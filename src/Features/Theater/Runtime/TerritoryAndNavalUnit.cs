using System;
using BepInEx.Configuration;
using BoscaliSummer.Core.Ai.Strategic;

namespace BoscaliSummer.Features.Theater.Runtime;

/// <summary>
/// Installs the territory map (who holds which ground) and the AI warship routing, and creates the theatre operations
/// settings that other parts of the war share.
/// </summary>
internal sealed class TerritoryAndNavalUnit : ExtensionUnit
{
    public override string UnitId => "territory-and-naval";

    public override Type[] PatchTypes => new[]
    {
        typeof(NavalFrontChooseTargetPatch),
    };

    public override void Install(ModuleContext ctx)
    {
        var theaterOpsSettings = new TheaterOpsSettings(ctx, WarRegimentSteerer.HasRtsCommander);
        ctx.AddService(theaterOpsSettings);

        TerritoryControlView territory = ctx.AddRunner(new TerritoryControlView(), TickMask.None, NetRole.Any, resetOrder: 52);
        float cellSize = ctx.Registry.TryGet("Command", "GridCellSizeMetres", out ConfigEntry<int> gridCell)
            ? gridCell.Value
            : TacticalSectorGrid.DefaultCellSize;
        territory.Configure(cellSize, ctx.Logger);
        ctx.BindState(territory.Bind, territory.Unbind);
        ctx.BindPort<TheaterState.ITerritoryHandler>(TheaterState.TerritorySlot, territory);

        NavalFrontService naval = ctx.AddRunner(new NavalFrontService(), TickMask.None, NetRole.Any, resetOrder: 50);
        naval.Configure(theaterOpsSettings);
        ctx.BindState(naval.Bind, naval.Unbind);
    }
}
