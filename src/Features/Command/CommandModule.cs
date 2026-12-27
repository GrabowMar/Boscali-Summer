using System;
using BepInEx.Configuration;
using UnityEngine;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Command.Patches;
using BoscaliSummer.Features.Command.Presentation;
using BoscaliSummer.Features.Command.Runtime;

namespace BoscaliSummer.Features.Command;

internal sealed class CommandModule : BoscaliExtension
{
    private static readonly Type[] Patches =
    {
        typeof(FactionMfdMergePatch),
        typeof(MfdRailPatch),
        typeof(MfdReliefMapCursorPatch),
        typeof(MfdReliefMapBoundsPatch),
        typeof(MfdReliefGridLabelsPatch),
        typeof(MfdReliefUnitIconPatch),
        typeof(MfdReliefAirbaseIconPatch),
        typeof(MfdReliefObjectivePatch),
        typeof(ExclusionZoneCirclePatch),
        typeof(MfdScreenChromePatch),
        typeof(MfdSinglePanelPatch),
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
        typeof(TacticalLogFeedPatch),
        typeof(TacticalLogKillPatch),
    };

    private ConfigEntry<bool> enabled;

    public override string Id => "command";
    public override string DisplayName => "Command";
    public override string Summary => "Tactical map, MFD dock & STR board";
    public override string Description => "Expanded tactical map, terrain relief, MFD panel dock, drone control board, and strategic command console. Optional synergies with Theater, Support, and Wing.";
    public override bool AffectsBattlefield => false;
    public override bool ClientOnly => true;
    public override Type[] PatchTypes => Patches;

    protected override void ConfigureSettings(SettingsRegistry settings)
    {
        enabled = CommandSettings.BindEnabled(settings.Section("Command"));
    }

    protected override bool IsEnabled(SettingsRegistry settings) =>
        enabled == null || enabled.Value;

    public override void Install(ModuleContext ctx)
    {
        if (ctx == null) throw new ArgumentNullException(nameof(ctx));
        if (Application.isBatchMode) return;

        var settings = new CommandSettings(ctx, enabled);
        CommandSettings.Bind(ctx, settings);

        ctx.BindState(
            () =>
            {
                AvConsole.KeyName = code => MfdRailCatalog.For(code).Name;
                AvConsole.PressKey = code => MfdRail.Open(code) || (DynamicMap.mapMaximized && MfdPages.Open(code));
                TargetPresetRuntime.Configure(settings);
                MfdMapDeck.Configure(settings);
            },
            () =>
            {
                MfdMapDeck.Configure(null);
                TargetPresetRuntime.Configure(null);
                AvConsole.KeyName = null;
                AvConsole.PressKey = null;
            });

        ctx.AddRunner(new TargetPresetHotkeys(settings), TickMask.Frame, NetRole.Any, "command", resetOrder: 49);
        ctx.AddRadialPage(new TargetPresetRadialPage());

        ComMapOverlay overlay = ctx.AddSceneService<ComMapOverlay>(53);
        overlay.Configure(settings);

        ThreatMapOverlay threats = ctx.AddRunner(new ThreatMapOverlay(settings), TickMask.Late, NetRole.Any, "command", resetOrder: 54);
        ctx.BindState(threats.Bind, threats.Unbind);

        RoadMapOverlay roads = ctx.AddRunner(new RoadMapOverlay(settings), TickMask.None, NetRole.Any, "command", resetOrder: 54);
        ctx.BindState(roads.Bind, roads.Unbind);

        LogisticsMapOverlay logistics = ctx.AddSceneService<LogisticsMapOverlay>(55);
        logistics.Configure(settings);
        ctx.AddSceneService<OrderMapOverlay>(55).Configure(settings);

        ctx.AddSceneService<MapUiManager>(57);
        ctx.AddSceneService<StrCommanderController>(58);
        ctx.AddMfdPage(new DroneMfdPanel());
        ctx.AddSceneService<TerrainGhostOverlay>(61).Configure(settings);
        MapHoldKey quickMap = ctx.AddSceneService<MapHoldKey>(62);
        quickMap.Configure(settings);
        ctx.BindState(
            () => MapTool.ReadsQuickMapKeys = quickMap.HandlesKeys,
            () => MapTool.ReadsQuickMapKeys = null);

        ctx.AddMfdPage(new StrMfdPanel(settings));

        ctx.BindState(
            () => CommandOverlayState.MapProjection.Bind(
                () => MfdTerrainRelief.IsDrawing,
                () => MfdTerrainRelief.ViewRevision,
                MfdMapProjection.Instance.TryProject,
                (x, z) => MapFocus.To(x, z, true),
                MfdMapProjection.Instance.TryGetIsLand),
            CommandOverlayState.MapProjection.Unbind);
        ctx.BindState(
            () => CommandOverlayState.TacticalLog.Bind(
                TacticalLog.Radio,
                () => TacticalLog.Entries),
            CommandOverlayState.TacticalLog.Unbind);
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

        Action onAppearance = () => MfdMapDeck.ApplyAppearance(settings);
        Action onLayout = MfdRailPatch.Reconcile;
        Action onTicker = () => { if (DynamicMap.mapMaximized) MfdRailPatch.ReLayoutNow(); };
        Action onGrid = overlay.SyncSettings;
        Action<string> onPolitics = headline => TacticalLog.Add(TacticalLogEntry.News, headline);

        ctx.BindState(
            () =>
            {
                CommandOverlayState.AppearanceChanged += onAppearance;
                SupportMapMode.TabChanged += SatelliteOverlay.PanelOpsFocus;
                SupportMapMode.SatelliteImage = () => MfdTerrainRelief.SatelliteImage;
                CommandOverlayState.LayoutChanged += onLayout;
                CommandOverlayState.TickerChanged += onTicker;
                CommandOverlayState.GridOverlayChanged += onGrid;
                PoliticsWire.Posted += onPolitics;
            },
            () =>
            {
                CommandOverlayState.AppearanceChanged -= onAppearance;
                SupportMapMode.TabChanged -= SatelliteOverlay.PanelOpsFocus;
                SupportMapMode.SatelliteImage = null;
                CommandOverlayState.LayoutChanged -= onLayout;
                CommandOverlayState.TickerChanged -= onTicker;
                CommandOverlayState.GridOverlayChanged -= onGrid;
                PoliticsWire.Posted -= onPolitics;
                MapSymbology.Reset();
                TacticalLog.Reset();
                MapControlRects.ClearDragProbes();
                MfdReliefUnitIconPatch.FlushClustered();
                StrMapToolbar.Reset();
                StrMapHitLayer.Reset();
            });
    }
}
