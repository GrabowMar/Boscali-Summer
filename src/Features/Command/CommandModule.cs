using System;
using BepInEx.Configuration;
using UnityEngine;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Command.Patches;
using BoscaliSummer.Features.Command.Presentation;
using BoscaliSummer.Features.Command.Presentation.MapUi;
using BoscaliSummer.Features.Command.Runtime;

namespace BoscaliSummer.Features.Command;

internal sealed class CommandModule : FeatureModule
{
    private static readonly ModuleMetadata[] Subs =
    {
        new ModuleMetadata("command", "Avionics and tactical map"),
        new ModuleMetadata("strategic-command", "Strategic command", "command"),
    };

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
        typeof(MapControlsPanelGuardPatch),
        typeof(MapBoxIconClickGuardPatch),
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
    public override string DisplayName => "Avionics and tactical map";
    public override bool ClientOnly => true;
    public override ModuleMetadata[] SubSystems => Subs;
    public override Type[] PatchTypes => Patches;

    public override bool IsAvailable(SettingsRegistry settings)
    {
        if (settings == null) return true;
        enabled ??= CommandSettings.BindEnabled(settings.Section("Command"));
        return enabled.Value;
    }

    public override void Install(ModuleContext ctx)
    {
        if (ctx == null) throw new ArgumentNullException(nameof(ctx));
        if (Application.isBatchMode) return;

        var settings = new CommandSettings(ctx, enabled);
        CommandSettings.Bind(ctx, settings);

        AvConsole.KeyName = code => MfdRailCatalog.For(code).Name;
        AvConsole.KeyGlyph = code => MfdRailCatalog.For(code).Glyph;
        AvConsole.PressKey = code => MfdRail.Open(code) || (DynamicMap.mapMaximized && MfdPages.Open(code));

        TargetPresetRuntime.Configure(settings);
        ctx.AddSceneService<TargetPresetHotkeys>(49).Configure(settings);
        ctx.AddRadialPage(new TargetPresetRadialPage());
        MfdMapDeck.Configure(settings);

        ComMapOverlay overlay = ctx.AddSceneService<ComMapOverlay>(53);
        overlay.Configure(settings);

        ThreatMapOverlay threats = ctx.AddSceneService<ThreatMapOverlay>(54);
        threats.Configure(settings);

        RoadMapOverlay roads = ctx.AddSceneService<RoadMapOverlay>(54);
        roads.Configure(settings);

        LogisticsMapOverlay logistics = ctx.AddSceneService<LogisticsMapOverlay>(55);
        logistics.Configure(settings);

        ctx.AddSceneService<MapUiManager>(57);
        ctx.AddSceneService<StrCommanderController>(58);
        ctx.AddMfdPage(new DroneMfdPanel());
        ctx.AddSceneService<TerrainGhostOverlay>(61).Configure(settings);
        MapHoldKey quickMap = ctx.AddSceneService<MapHoldKey>(62);
        quickMap.Configure(settings);
        MapTool.ReadsQuickMapKeys = quickMap.HandlesKeys;
        ctx.OnTeardown(() => MapTool.ReadsQuickMapKeys = null);

        ctx.AddMfdPage(new StrMfdPanel(settings, null));

        CommandOverlayState.MapProjection.Bind(
            () => MfdTerrainRelief.IsDrawing,
            () => MfdTerrainRelief.ViewRevision,
            MfdMapProjection.Instance.TryProject,
            (x, z) => MapFocus.To(x, z, true),
            MfdMapProjection.Instance.TryGetIsLand);
        CommandOverlayState.TacticalLog.Bind(
            TacticalLog.Radio,
            (category, text) => TacticalLog.Add(category, text),
            () => TacticalLog.Entries,
            () => TacticalLog.Revision);
        CommandOverlayState.GetTerrainGhost = () => settings.TerrainGhost.Value;
        CommandOverlayState.SetTerrainGhost = v => settings.TerrainGhost.Value = v;

        Action onAppearance = () => MfdMapDeck.ApplyAppearance(settings);
        Action onLayout = MfdRailPatch.Reconcile;
        Action onTicker = () => { if (DynamicMap.mapMaximized) MfdRailPatch.ReLayoutNow(); };
        Action onGrid = overlay.SyncSettings;
        Action<string> onPolitics = headline => TacticalLog.Add(TacticalLogEntry.News, headline);

        CommandOverlayState.AppearanceChanged += onAppearance;
        SupportMapMode.TabChanged += SatelliteOverlay.PanelOpsFocus;
        SupportMapMode.SatelliteImage = () => MfdTerrainRelief.SatelliteImage;
        CommandOverlayState.LayoutChanged += onLayout;
        CommandOverlayState.TickerChanged += onTicker;
        CommandOverlayState.GridOverlayChanged += onGrid;
        PoliticsWire.Posted += onPolitics;

        ctx.OnTeardown(() =>
        {
            CommandOverlayState.AppearanceChanged -= onAppearance;
            SupportMapMode.TabChanged -= SatelliteOverlay.PanelOpsFocus;
            SupportMapMode.SatelliteImage = null;
            CommandOverlayState.LayoutChanged -= onLayout;
            CommandOverlayState.TickerChanged -= onTicker;
            CommandOverlayState.GridOverlayChanged -= onGrid;
            PoliticsWire.Posted -= onPolitics;
            CommandOverlayState.GetTerrainGhost = null;
            CommandOverlayState.SetTerrainGhost = null;
            CommandOverlayState.MapProjection.Unbind();
            CommandOverlayState.TacticalLog.Unbind();
            AvConsole.KeyName = null;
            AvConsole.KeyGlyph = null;
            AvConsole.PressKey = null;
            MapSymbology.Reset();
            MapMinis.Dispose();
            TacticalLog.Reset();
            MapControlRects.ClearDragProbes();
            StrMapToolbar.Reset();
            StrMapHitLayer.Reset();
        });
    }
}
