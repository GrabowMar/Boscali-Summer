using System;
using UnityEngine;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Features.Cockpit.Domain;
using BoscaliSummer.Features.Cockpit.Patches;
using BoscaliSummer.Features.Cockpit.Presentation;
using BoscaliSummer.Features.Cockpit.Presentation.Scope;
using BoscaliSummer.Features.Cockpit.Runtime;

namespace BoscaliSummer.Features.Cockpit;

internal sealed class CockpitModule : BoscaliExtension
{
    private static readonly ModuleMetadata[] Subs =
    {
        Subsystem("autopilot", "Autopilot"),
        Subsystem("hud", "Tac Board & HUD"),
        Subsystem("performance", "Performance & Tuning"),
        Subsystem("qol", "Quality of life"),
    };

    private static readonly Type[] Patches =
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

    public override string Id => "cockpit";
    public override string DisplayName => "Cockpit & Flight Systems";
    public override ModuleMetadata[] SubSystems => Subs;

    // Not client-only: a dedicated server runs the host's half of a joined pilot's chaff and laser switch, and nothing else.
    public override Type[] PatchTypes => Application.isBatchMode ? Type.EmptyTypes : Patches;

    protected override void ConfigureSettings(SettingsRegistry settings) { }

    protected override bool IsEnabled(SettingsRegistry settings) => true;

    public override void Install(ModuleContext ctx)
    {
        ChaffDispenser chaff = ctx.AddSceneService<ChaffDispenser>(51);
        ctx.Every(ChaffDispenser.ServiceSeconds, chaff.ServiceAll, unscaled: false, label: "ChaffService");
        ctx.AddRunner(new LaserSwitchNet.SceneService(), TickMask.None, resetOrder: 51);
        ctx.BindPeerDisconnect(LaserSwitchNet.OnPeerDisconnected);
        ctx.AddNetMessage<LaserSwitchMessage>(LaserSwitchNet.Write, LaserSwitchNet.Read,
            onServer: LaserSwitchNet.FromPilot, onClient: LaserSwitchNet.FromHost);
        ctx.AddNetMessage<ChaffFireMessage>(ChaffDispenser.Write, ChaffDispenser.Read,
            onServer: chaff.FromPilot, onClient: chaff.FromHost);
        ctx.BindState(null, LaserSwitchNet.Reset);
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
        AutopilotLandController landing = ctx.AddRunner(new AutopilotLandController(), TickMask.None, resetOrder: 43);
        ApproachScopeFeed approach = ctx.AddRunner(new ApproachScopeFeed(), TickMask.None, resetOrder: 44);
        holds.Configure(settings, landing, ctx.Logger);
        landing.Configure(settings);
        approach.Configure(settings, landing);

        ctx.AddService(holds);
        ctx.AddService(landing);

        ctx.BindState(
            () =>
            {
                approach.Register();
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
            },
            () =>
            {
                approach.Unregister();
                holds.UnregisterGauges();
                CockpitState.Autopilot.Unbind();
                landing.Teardown();
            });
    }

    private static void InstallControls(ModuleContext ctx, CockpitControlsSettings settings, ChaffDispenser chaff)
    {
        ctx.AddSceneService<AceRadialMenuUi>(50).Configure(settings);
        LandingLight light = ctx.AddRunner(new LandingLight(), TickMask.Late, resetOrder: 51);
        chaff.Configure(settings);
        ctx.AddService(light);
        ctx.AddService(chaff);

        ctx.BindState(
            () => CinematicViewPatch.Setting = settings.CinematicCamera,
            () =>
            {
                light.ResetForScene();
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

    private static void InstallPerformance(ModuleContext ctx, PerformanceSettings settings)
    {
        PerformanceMonitor monitor = ctx.AddRunner(new PerformanceMonitor(), TickMask.Frame, subsystem: "performance", resetOrder: 90);
        monitor.Configure(settings);
        ctx.BindState(null, monitor.ResetForScene);

        BaseGameTuning tuning = ctx.AddSceneService<BaseGameTuning>(91);
        tuning.Configure(settings);

        ClientSavings savings = ctx.AddSceneService<ClientSavings>(92);
        savings.Configure(settings);
        ctx.AddService(savings);
    }

    private static void InstallQoL(ModuleContext ctx, QoLSettings settings)
    {
        ArMarkpointTracker markpoint = ctx.AddRunner(new ArMarkpointTracker(), TickMask.Frame, subsystem: "qol", resetOrder: 54);
        markpoint.Configure(settings);

        ctx.BindState(
            () =>
            {
                markpoint.BindMarkpoint();
                SpeedbrakeInput.Configure(settings);
                GunAimAssistPatch.Setting = settings.GunAimAssist;
                GunAimAssistPatch.QolEnabled = settings.Enabled;
                GunAimAssistPatch.Allowed = settings.AllowGunAimAssist;
            },
            () =>
            {
                markpoint.Teardown();
                SpeedbrakeInput.Reset();
                GunAimAssistPatch.Setting = null;
                GunAimAssistPatch.QolEnabled = null;
                GunAimAssistPatch.Allowed = null;
            });
    }
}
