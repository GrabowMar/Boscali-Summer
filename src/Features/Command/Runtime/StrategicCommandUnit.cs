using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Command.Patches;
using BoscaliSummer.Features.Command.Presentation;

namespace BoscaliSummer.Features.Command.Runtime;

/// <summary>
/// Switches on the Theater (STR) and Drones pages, the left navigation rail with its page column, and the tactical log on a
/// client, with the patches they need.
/// </summary>
internal sealed class StrategicCommandUnit : ExtensionUnit
{
    private static readonly ITacticalLogPort TacticalLogPort = new TacticalLogPortAdapter();

    public override string UnitId => "strategic-command";
    public override bool ClientOnly => true;
    public override string[] DependsOnUnits => new[] { "target-presets", "tactical-map" };

    public override Type[] PatchTypes => new[]
    {
        typeof(FactionMfdMergePatch),
        typeof(MfdRailPatch),
        typeof(MfdScreenChromePatch),
        typeof(MfdSinglePanelPatch),
        typeof(TacticalLogFeedPatch),
        typeof(TacticalLogKillPatch),
    };

    public override void Install(ModuleContext ctx)
    {
        CommandSettings settings = ctx.Services.GetRequired<CommandSettings>();
        ctx.Services.TryGet(out ComMapOverlay overlay);

        ctx.AddSceneService<StrCommanderController>(58);
        ctx.AddMfdPage(new DroneMfdPanel());
        ctx.AddMfdPage(new StrMfdPanel(settings));

        ctx.BindPort(CommandOverlayState.TacticalLogSlot, TacticalLogPort);

        Action onAppearance = () => MfdMapDeck.ApplyAppearance(settings);
        Action onLayout = MfdRailPatch.Reconcile;
        Action onTicker = () => { if (DynamicMap.mapMaximized) MfdRailPatch.ReLayoutNow(); };
        Action onGrid = overlay != null ? (Action)overlay.SyncSettings : null;
        Action<string> onPolitics = headline => TacticalLog.Add(TacticalLogEntry.News, headline);

        ctx.BindState(
            () =>
            {
                CommandOverlayState.AppearanceChanged += onAppearance;
                SupportMapMode.TabChanged += SatelliteOverlay.PanelOpsFocus;
                SupportMapMode.SatelliteImage = () => MfdTerrainRelief.SatelliteImage;
                CommandOverlayState.LayoutChanged += onLayout;
                CommandOverlayState.TickerChanged += onTicker;
                if (onGrid != null) CommandOverlayState.GridOverlayChanged += onGrid;
                PoliticsWire.Posted += onPolitics;
            },
            () =>
            {
                CommandOverlayState.AppearanceChanged -= onAppearance;
                SupportMapMode.TabChanged -= SatelliteOverlay.PanelOpsFocus;
                SupportMapMode.SatelliteImage = null;
                CommandOverlayState.LayoutChanged -= onLayout;
                CommandOverlayState.TickerChanged -= onTicker;
                if (onGrid != null) CommandOverlayState.GridOverlayChanged -= onGrid;
                PoliticsWire.Posted -= onPolitics;
                MapSymbology.Reset();
                TacticalLog.Reset();
                MapControlRects.ClearDragProbes();
                MfdReliefUnitIconPatch.FlushClustered();
                StrMapToolbar.Reset();
                StrMapHitLayer.Reset();
            });
    }

    private sealed class TacticalLogPortAdapter : ITacticalLogPort
    {
        public void Radio(string text) => TacticalLog.Radio(text);
        public IReadOnlyList<TacticalLogEntry> Entries => TacticalLog.Entries;
    }
}
