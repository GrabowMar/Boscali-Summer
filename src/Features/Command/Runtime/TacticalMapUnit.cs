using System;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Command.Patches;
using BoscaliSummer.Features.Command.Presentation;

namespace BoscaliSummer.Features.Command.Runtime;

/// <summary>
/// Switches on the improved big map on a client: 3D relief, sector control, threat, road, logistics and order layers, Quick
/// Map key and terrain ghost, with the map patches.
/// </summary>
internal sealed class TacticalMapUnit : ExtensionUnit
{
    private static readonly IMapProjectionPort MapProjectionPort = new MapProjectionPortAdapter();

    public override string UnitId => "tactical-map";
    public override bool ClientOnly => true;
    public override string[] DependsOnUnits => new[] { "target-presets" };

    public override Type[] PatchTypes => new[]
    {
        typeof(MfdReliefMapCursorPatch),
        typeof(MfdReliefMapBoundsPatch),
        typeof(MfdReliefGridLabelsPatch),
        typeof(MfdReliefUnitIconPatch),
        typeof(MfdReliefAirbaseIconPatch),
        typeof(MfdReliefObjectivePatch),
        typeof(ExclusionZoneCirclePatch),
        typeof(TargetMarkerHidePatch),
        typeof(MapControlsPanelGuardPatch),
        typeof(MapBoxIconClickGuardPatch),
        typeof(QuickMapCancelPatch),
        typeof(MapCursorPanelGuardPatch),
        typeof(AirbaseIconClickGuardPatch),
        typeof(DynamicMapJumpCameraGuardPatch),
        typeof(GridLabelsPatch),
        typeof(GridLabelsOnMapChangedPatch),
        typeof(GridLabelsMinorPatch),
    };

    public override void Install(ModuleContext ctx)
    {
        CommandSettings settings = ctx.Services.GetRequired<CommandSettings>();

        ComMapOverlay overlay = ctx.AddSceneService<ComMapOverlay>(53);
        overlay.Configure(settings);
        ctx.AddService(overlay);

        ThreatMapOverlay threats = ctx.AddRunner(new ThreatMapOverlay(settings), TickMask.Late, NetRole.Any, "command", resetOrder: 54);
        ctx.BindState(threats.Bind, threats.Unbind);

        RoadMapOverlay roads = ctx.AddRunner(new RoadMapOverlay(settings), TickMask.None, NetRole.Any, "command", resetOrder: 54);
        ctx.BindState(roads.Bind, roads.Unbind);

        LogisticsMapOverlay logistics = ctx.AddSceneService<LogisticsMapOverlay>(55);
        logistics.Configure(settings);
        ctx.AddSceneService<OrderMapOverlay>(55).Configure(settings);
        ctx.AddSceneService<SamCoverOverlay>(55).Configure(settings);

        ctx.AddSceneService<MapUiManager>(57);
        ctx.AddSceneService<TerrainGhostOverlay>(61).Configure(settings);
        MapHoldKey quickMap = ctx.AddSceneService<MapHoldKey>(62);
        quickMap.Configure(settings);
        ctx.BindState(
            () => MapTool.ReadsQuickMapKeys = quickMap.HandlesKeys,
            () => MapTool.ReadsQuickMapKeys = null);

        ctx.BindState(null, CommandOverlayState.MapProjection.ClearHosts);
        ctx.BindPort(CommandOverlayState.MapProjectionSlot, MapProjectionPort);
        ctx.BindState(
            () =>
            {
                CommandOverlayState.GetTerrainGhost = () => settings.TerrainGhost.Value;
                CommandOverlayState.SetTerrainGhost = v => settings.TerrainGhost.Value = v;
            },
            () =>
            {
                CommandOverlayState.GetTerrainGhost = null;
                CommandOverlayState.SetTerrainGhost = null;
            });
    }

    private sealed class MapProjectionPortAdapter : IMapProjectionPort
    {
        public bool IsActive => MfdTerrainRelief.IsDrawing;
        public int Revision => MfdTerrainRelief.ViewRevision;

        public bool TryProject(float worldX, float worldZ, out float mapX, out float mapY) =>
            MfdMapProjection.Instance.TryProject(worldX, worldZ, out mapX, out mapY);

        public bool Focus(float worldX, float worldZ) => MapFocus.To(worldX, worldZ, true);

        public bool TryGetIsLand(out Func<float, float, bool> isLand) =>
            MfdMapProjection.Instance.TryGetIsLand(out isLand);
    }
}
