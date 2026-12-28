using System;
using BoscaliSummer.Features.Cockpit.Patches;
using BoscaliSummer.Features.Cockpit.Presentation;

namespace BoscaliSummer.Features.Cockpit.Runtime;

/// <summary>
/// Starts the TAC BOARD HUD with its message, unit marker and start-up patches, and connects it to the HUD bus that other
/// extensions post notices to.
/// </summary>
internal sealed class HudBoardUnit : ExtensionUnit
{
    public override string UnitId => "hud-board";
    public override bool ClientOnly => true;
    public override string[] DependsOnUnits => new[] { "autopilot" };

    public override Type[] PatchTypes => new[]
    {
        typeof(ShotDetonatePatch),
        typeof(EventFeedPatch),
        typeof(CueReportPatch),
        typeof(CueReservePatch),
        typeof(CueAllocationPatch),
        typeof(CueScorePatch),
        typeof(CueBonusPatch),
        typeof(MarkerUpdatePatch),
        typeof(MarkerPositionPatch),
        typeof(MarkerJammingPatch),
        typeof(TargetSelectExternalMarkersPatch),
        typeof(MarkerColorPatch),
        typeof(HudBootJoinPatch),
    };

    public override void Install(ModuleContext ctx)
    {
        HudSettings settings = ctx.Services.GetRequired<CockpitSettings>().Hud;

        HudBoard board = ctx.AddSceneService<HudBoard>(80);
        board.Configure(settings);
        ctx.AddService(board);

        ctx.BindState(
            () =>
            {
                TacBoardState.Bind(settings.CreateProfile());
                HudBus.Bind(board.Acquire, board.Notice, board.TryGetScreenBox, () => board.ShowsWing, () => board.ShowsNotices);
            },
            () =>
            {
                HudBus.Unbind();
                TacBoardState.Unbind();
                CueFeed.Log.Clear();
                CueFeed.Callouts.Clear();
                CueFeed.Charge = 0;
                EventFeed.Log.Clear();
                ShotFeed.Ledger.Clear();
                MarkerInk.Watch(null);
                StoreIcons.Clear();
                NativeRefs.Reset();
                NativeSchematic.Reset();
            });
    }
}
