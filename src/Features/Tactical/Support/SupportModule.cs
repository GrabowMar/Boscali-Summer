using System;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Features.Support.Configuration;
using BoscaliSummer.Features.Support.Networking;
using BoscaliSummer.Features.Support.Presentation;
using BoscaliSummer.Features.Support.Presentation.Fronts;
using BoscaliSummer.Features.Support.Runtime;

namespace BoscaliSummer.Features.Support
{
    internal sealed class SupportModule : IModule
    {
        private static readonly ModuleMetadata Module =
            new ModuleMetadata("support", "Support operations", "progression");

        public ModuleMetadata Metadata => Module;
        public Type[] PatchTypes => new[]
        {
            typeof(Patches.SupportMissileDetonatePatch),
            typeof(Patches.SupportMissileAuthorityPatch),
            typeof(Patches.SupportMissileDescentPatch),
            typeof(Patches.OrbitalLaunchMotionPatch),
            typeof(Patches.OrbitalLaunchInterceptPatch),
            typeof(Patches.OrbitalLaunchDisarmPatch),
            typeof(Patches.OrbitalLaunchSnapshotPatch),
            typeof(Patches.SpaceHeliFobClientPatch),
            typeof(Patches.CyberLaunchMountPatch),
            typeof(Patches.CyberLaunchFirePatch),
            typeof(Patches.CyberDetectScopePatch),
            typeof(Patches.CyberShareBlockPatch),
            typeof(Patches.AsatStorePatches),
            typeof(Patches.LaunchPadArtPatch)
        };

        public void Install(ModuleContext context)
        {
            IPlayerPerks perks = context.Services.GetRequired<IPlayerPerks>();

            SupportManager manager = context.AddSceneService<SupportManager>(50);
            SpaceService space = context.AddSceneService<SpaceService>(51);
            CyberService cyberService = context.AddSceneService<CyberService>(52);
            SofService sofService = context.AddSceneService<SofService>(53);
            OpsService opsService = context.AddSceneService<OpsService>(59);
            OverlordService overlordService = context.AddSceneService<OverlordService>(60);
            FrontService frontService = context.AddSceneService<FrontService>(61);
            SupportNet network = context.AddComponent<SupportNet>();
            SupportHudLine hudLine = context.AddSceneService<SupportHudLine>(56);
            Visuals.SatelliteSky satellite = context.AddSceneService<Visuals.SatelliteSky>(58);
            context.AddSceneService<Visuals.OpsCompoundVisuals>(63);
            context.AddSceneService<Runtime.AsatAirStoreService>(64);

            CallsController calls = context.AddSceneService<CallsController>(54);

            network.Configure(manager);
            manager.Configure(context.Settings.Support, perks, network, context.Logger);
            space.Configure(manager);
            manager.AttachSpace(space);
            cyberService.Configure(manager, space);
            manager.AttachCyber(cyberService);
            sofService.Configure(manager, space, cyberService);
            manager.AttachSof(sofService);
            UnitReportKilledPatch.AfterReport += Patches.CyberUnitKilledPatch.RecordKill;
            context.OnTeardown(() => UnitReportKilledPatch.AfterReport -= Patches.CyberUnitKilledPatch.RecordKill);
            opsService.Configure(manager, space, cyberService, sofService);
            manager.AttachOps(opsService);
            overlordService.Configure(manager, space, cyberService, sofService);
            manager.AttachOverlord(overlordService);
            frontService.Configure(manager, space, cyberService, sofService, opsService);
            manager.ConfigureBypass(context.Settings.Diagnostics.BypassRequirements);
            manager.ConfigureDisableCooldowns(context.Settings.Diagnostics.DisableOpsCooldowns);
            context.AddService<ICameraTargetService>(manager);
            context.AddService<ISupportCast>(manager);
            calls.Configure(manager, context.Settings.Support);
            manager.AttachCalls(calls);
            hudLine.Configure(manager, calls);
            SpaceFeedController feed = context.AddSceneService<SpaceFeedController>(57);
            feed.Configure(manager, calls, context.Settings.Support);
            context.AddService<ISupportJobs>(new SupportJobs(manager, calls, feed));
            var desk = new Presentation.Space.SpaceDesk();
            FrontController fronts = context.AddSceneService<FrontController>(62);
            fronts.Configure(manager, calls, feed, desk);
            var downlink = context.AddSceneService<Presentation.Space.SpaceDownlink>(64);
            downlink.Configure(manager, feed, desk, fronts.SpaceView, fronts.CaptureNow);
            context.AddSceneService<Presentation.Space.SpaceMapLayer>(65).Configure(manager, feed, desk, () => downlink.IsOpen);
            context.AddMfdPage(new CallsPanel(manager, calls, fronts, desk, downlink));
            var perkFan = new OpsPerkFan(manager, calls);
            context.AddService<IOpsPerks>(perkFan);
            var scopeFeed = new StrikeScopeFeed(manager, perkFan);
            scopeFeed.Register();
            context.OnTeardown(scopeFeed.Unregister);
            satellite.Configure(manager);

            context.AddHostSettings(SupportHostSettings.Build(context.Settings.Support));
        }
    }
}
