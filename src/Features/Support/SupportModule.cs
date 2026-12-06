using System;
using BoscaliSummer.Features.Support.Patches;
using BoscaliSummer.Features.Support.Presentation;
using BoscaliSummer.Features.Support.Presentation.Fronts;
using BoscaliSummer.Features.Support.Presentation.Space;
using BoscaliSummer.Features.Support.Runtime;
using BoscaliSummer.Features.Support.Visuals;

namespace BoscaliSummer.Features.Support;

internal sealed class SupportModule : FeatureModule
{
    private static readonly string[] Deps = { "wing" };

    private static readonly Type[] Patches =
    {
        typeof(SupportMissileDetonatePatch),
        typeof(SupportMissileAuthorityPatch),
        typeof(SupportMissileDescentPatch),
        typeof(OrbitalLaunchMotionPatch),
        typeof(OrbitalLaunchInterceptPatch),
        typeof(OrbitalLaunchDisarmPatch),
        typeof(OrbitalLaunchSnapshotPatch),
        typeof(SpaceHeliFobClientPatch),
        typeof(CyberLaunchMountPatch),
        typeof(CyberLaunchFirePatch),
        typeof(CyberDetectScopePatch),
        typeof(CyberShareBlockPatch),
        typeof(AsatStorePatches),
        typeof(LaunchPadArtPatch)
    };

    public override string Id => "support";
    public override string DisplayName => "Support operations";
    public override string[] Dependencies => Deps;
    public override Type[] PatchTypes => Patches;

    public override void Install(ModuleContext ctx)
    {
        if (ctx == null) throw new ArgumentNullException(nameof(ctx));

        var settings = new SupportSettings(ctx);

        SupportManager manager = ctx.AddSceneService<SupportManager>(50);
        SpaceService space = ctx.AddSceneService<SpaceService>(51);
        CyberService cyberService = ctx.AddSceneService<CyberService>(52);
        SofService sofService = ctx.AddSceneService<SofService>(53);
        OpsService opsService = ctx.AddSceneService<OpsService>(59);
        OverlordService overlordService = ctx.AddSceneService<OverlordService>(60);
        FrontService frontService = ctx.AddSceneService<FrontService>(61);
        var network = new SupportNet(manager);
        SupportHudLine hudLine = ctx.AddSceneService<SupportHudLine>(56);
        SatelliteSky satellite = ctx.AddSceneService<SatelliteSky>(58);
        ctx.AddSceneService<OpsCompoundVisuals>(63);
        ctx.AddSceneService<AsatAirStoreService>(64);

        CallsController calls = ctx.AddSceneService<CallsController>(54);

        manager.Configure(settings, network, ctx.Logger);
        network.Register(ctx);
        space.Configure(manager);
        manager.AttachSpace(space);
        cyberService.Configure(manager, space);
        manager.AttachCyber(cyberService);
        sofService.Configure(manager, space, cyberService);
        manager.AttachSof(sofService);
        UnitReportKilledPatch.AfterReport += CyberUnitKilledPatch.RecordKill;
        ctx.OnTeardown(() => UnitReportKilledPatch.AfterReport -= CyberUnitKilledPatch.RecordKill);
        opsService.Configure(manager, space, cyberService, sofService);
        manager.AttachOps(opsService);
        overlordService.Configure(manager, space, cyberService, sofService);
        manager.AttachOverlord(overlordService);
        frontService.Configure(manager, space, cyberService, sofService, opsService);
        manager.ConfigureBypass(ctx.Registry.Diagnostics.BypassRequirements);
        manager.ConfigureDisableCooldowns(ctx.Registry.Diagnostics.DisableOpsCooldowns);

        SupportFrontState.CameraTarget.Bind(
            () => manager.CameraTargetAvailable,
            () => manager.CameraTargetHasMark,
            () => manager.CameraTargetCanCapture,
            () => manager.CameraTargetCanCallAtMark,
            () => manager.CameraTargetArmedActionName,
            () => manager.CameraTargetMark,
            () => manager.CameraTargetAgeSeconds,
            manager.CaptureCameraTarget,
            manager.CallAtCameraMark,
            manager.ClearCameraTarget);
        ctx.OnTeardown(SupportFrontState.CameraTarget.Unbind);

        SupportFrontState.CastHandler = manager.CastAt;
        ctx.OnTeardown(() => SupportFrontState.CastHandler = null);

        calls.Configure(manager, settings);
        manager.AttachCalls(calls);
        hudLine.Configure(manager, calls);
        SpaceFeedController feed = ctx.AddSceneService<SpaceFeedController>(57);
        feed.Configure(manager, calls, settings);

        var jobs = new SupportJobs(manager, calls, feed);
        JobBoardState.RegisterSource(jobs.ToSource());
        ctx.OnTeardown(() => JobBoardState.UnregisterSource("support"));

        var desk = new SpaceDesk();
        FrontController fronts = ctx.AddSceneService<FrontController>(62);
        fronts.Configure(manager, calls, feed, desk);
        SpaceDownlink downlink = ctx.AddSceneService<SpaceDownlink>(64);
        downlink.Configure(manager, feed, desk, fronts.SpaceView, fronts.CaptureNow);
        ctx.AddSceneService<SpaceMapLayer>(65).Configure(manager, feed, desk, () => downlink.IsOpen);
        ctx.AddMfdPage(new CallsPanel(manager, calls, fronts, desk, downlink));

        var perkFan = new OpsPerkFan(manager, calls);
        SupportFrontState.Perks.Bind(
            () => perkFan.PerkCount,
            perkFan.PerkLabel,
            perkFan.PerkNote,
            perkFan.PerkArmed,
            perkFan.PerkFront,
            perkFan.PerkCooldown,
            perkFan.PerkPress);
        ctx.OnTeardown(SupportFrontState.Perks.Unbind);

        var scopeFeed = new StrikeScopeFeed(manager, perkFan);
        scopeFeed.Register();
        ctx.OnTeardown(scopeFeed.Unregister);
        satellite.Configure(manager);
    }
}
