using System;
using UnityEngine;
using BoscaliSummer.Features.Cockpit.Domain;
using BoscaliSummer.Features.Cockpit.Patches;
using BoscaliSummer.Features.Cockpit.Presentation;
using BoscaliSummer.Features.Cockpit.Presentation.Scope;
using BoscaliSummer.Features.Cockpit.Runtime;

namespace BoscaliSummer.Features.Cockpit;

internal sealed class CockpitModule : FeatureModule
{
    public override string Id => "cockpit";
    public override string DisplayName => "Cockpit & Flight Systems";

    public override ModuleMetadata[] SubSystems => new[]
    {
        new ModuleMetadata("autopilot", "Autopilot"),
        new ModuleMetadata("hud", "Tac Board & HUD"),
        new ModuleMetadata("performance", "Performance & Tuning"),
        new ModuleMetadata("qol", "Quality of life"),
    };

    // Not client-only: a dedicated server runs the host's half of a joined pilot's chaff and laser switch, and nothing else.
    public override Type[] PatchTypes => Application.isBatchMode ? Type.EmptyTypes : new[]
    {
        typeof(AutopilotLandInputPatch),
        typeof(PlayerAutopilotPatches),
        typeof(FlightAssistReportPatch),
        typeof(RadialMenuLifecyclePatches),
        typeof(MenuCancelSwallowPatch),
        typeof(ChaffNextPatch),
        typeof(ChaffTriggerPatch),
        typeof(ChaffActivePatch),
        typeof(ChaffActive3dPatch),
        typeof(FlareLookPatch),
        typeof(CinematicViewPatch),
        typeof(WingviewCameraPatch),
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
        typeof(RemoteTurretSearchPatch),
        typeof(SleepingTurretPatch),
        typeof(DistantTracerPatch),
        typeof(AudioSourcePlayGuardPatch),
        typeof(UnitAudioSpawnCullPatch),
        typeof(UnitAudioInitWakePatch),
        typeof(GunAimAssistPatch),
        typeof(SpeedbrakeAirbrakePatch),
        typeof(SpeedbrakeSurfacePatch),
        typeof(AirbaseOverlayHidePatch),
        typeof(HudBootJoinPatch),
    };

    public override void Install(ModuleContext ctx)
    {
        ChaffDispenser chaff = ctx.AddSceneService<ChaffDispenser>(51);
        ctx.AddNetMessage<LaserSwitchMessage>(LaserSwitchNet.Write, LaserSwitchNet.Read,
            onServer: LaserSwitchNet.FromPilot, onClient: LaserSwitchNet.FromHost);
        ctx.AddNetMessage<ChaffFireMessage>(ChaffDispenser.Write, ChaffDispenser.Read, onServer: chaff.FromPilot, onClient: chaff.FromHost);
        if (Application.isBatchMode) return;

        var settings = new CockpitSettings(ctx);

        InstallAutopilot(ctx, settings.Autopilot);
        InstallControls(ctx, settings.Controls, chaff);
        InstallHud(ctx, settings.Hud);
        InstallPerformance(ctx, settings.Performance);
        InstallQoL(ctx, settings.QoL);
    }

    private static void InstallAutopilot(ModuleContext ctx, AutopilotSettings settings)
    {
        PlayerAutopilot holds = ctx.AddSceneService<PlayerAutopilot>(42);
        AutopilotLandController landing = ctx.AddSceneService<AutopilotLandController>(43);
        ApproachScopeFeed approach = ctx.AddSceneService<ApproachScopeFeed>(44);
        holds.Configure(settings, landing, ctx.Logger);
        landing.Configure(settings);
        approach.Configure(settings, landing);

        ctx.AddService(holds);
        ctx.AddService(landing);

        holds.RegisterGauges();
        CockpitState.Autopilot.Bind(
            () => holds.Engaged,
            () => holds.NavActive,
            () => holds.Status,
            () => holds.LandingEngaged,
            () => holds.CanLand,
            cmd => holds.Command(cmd),
            (pts, count) => holds.EngageNav(pts, count),
            () => holds.ToggleLanding());

        ctx.OnTeardown(() =>
        {
            holds.UnregisterGauges();
            CockpitState.Autopilot.Unbind();
        });
    }

    private static void InstallControls(ModuleContext ctx, CockpitControlsSettings settings, ChaffDispenser chaff)
    {
        ctx.AddSceneService<AceRadialMenuUi>(50).Configure(settings);
        LandingLight light = ctx.AddSceneService<LandingLight>(51);
        chaff.Configure(settings);
        ctx.AddService(light);
        ctx.AddService(chaff);

        CinematicViewPatch.Setting = settings.CinematicCamera;
        ctx.OnTeardown(() =>
        {
            CinematicViewPatch.Setting = null;
            MenuCancelSwallowPatch.Reset();
            AceRadialInputGuard.Release();
            AceRadialPauseGate.ForceRelease();
            CockpitStateProbe.Reset();
            MenuGame.Reset();
        });
    }

    private static void InstallHud(ModuleContext ctx, HudSettings settings)
    {
        HudBoard board = ctx.AddSceneService<HudBoard>(80);
        board.Configure(settings);
        ctx.AddService(board);

        TacBoardState.Bind(settings.CreateProfile());
        HudBus.Bind(board.Acquire, board.Notice, board.TryGetScreenBox, () => board.ShowsWing, () => board.ShowsNotices);

        ctx.OnTeardown(() =>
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
        });

        ctx.Logger.LogInfo("Hud: TargetCamera=" + NativeCamera.Available);
    }

    private static void InstallPerformance(ModuleContext ctx, PerformanceSettings settings)
    {
        ctx.AddSceneService<PerformanceMonitor>(90).Configure(settings);
        ctx.AddSceneService<BaseGameTuning>(91).Configure(settings);
        ClientSavings savings = ctx.AddSceneService<ClientSavings>(92);
        savings.Configure(settings);
        ctx.AddService(savings);
    }

    private static void InstallQoL(ModuleContext ctx, QoLSettings settings)
    {
        ArMarkpointTracker markpoint = ctx.AddSceneService<ArMarkpointTracker>(54);
        markpoint.Configure(settings);

        SpeedbrakeInput.Configure(settings);

        GunAimAssistPatch.Setting = settings.GunAimAssist;
        GunAimAssistPatch.QolEnabled = settings.Enabled;
        GunAimAssistPatch.Allowed = settings.AllowGunAimAssist;

        ctx.OnTeardown(() =>
        {
            CockpitState.Markpoint.Unbind();
            SpeedbrakeInput.Reset();
            GunAimAssistPatch.Setting = null;
            GunAimAssistPatch.QolEnabled = null;
            GunAimAssistPatch.Allowed = null;
        });
    }
}
