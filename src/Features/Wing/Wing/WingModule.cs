using System;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Flight.Game;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Features.Wing.Configuration;
using BoscaliSummer.Features.Wing.Networking;
using BoscaliSummer.Features.Wing.Presentation;
using BoscaliSummer.Features.Wing.Presentation.Wmc;
using BoscaliSummer.Features.Wing.Runtime;
using BoscaliSummer.Features.Wing.Runtime.Chatter;
using BoscaliSummer.Features.Wing.Runtime.Personnel;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Wing
{
    internal sealed class WingModule : IModule
    {
        private static readonly ModuleMetadata Module =
            new ModuleMetadata("wing", "Wing");
        private static readonly Type[] Patches =
        {
            typeof(WingHudTint.UpdateColorPatch),
            typeof(WingMapTint.MapIconColorPatch),
            typeof(WingMapTint.ShowAirbasePatch),
            typeof(WmcMapControlsPatch),
            typeof(WmcMapSelection.ClickIconPatch),
            typeof(BounceGuard),
            typeof(EjectGuard),
            typeof(RunwayLockPatch),
            typeof(SwitchStateGuard),
            typeof(WingEcmSpecialistPatch),
            typeof(WingFlareReflexPatch),
            typeof(WingKillMessagePatch),
            typeof(WingLuckPatch),
            typeof(WingPilotFatalDamagePatch),
            typeof(WingPilotKillerPatch),
            typeof(WingSquad.AceTargetPatch),
            typeof(WingSquad.SurvivorCapturePatch),
            typeof(WingSquad.SurvivorDisabledPatch),
            typeof(WingSquad.SurvivorSpawnPatch),
            typeof(WingSquad.SurvivorStatePatch),
            typeof(WingTakeoverPatches),
            typeof(WingTargetPatch),
            typeof(WingShotDisciplinePatch),
            typeof(WingFlyOffNosePatch),
            typeof(WingLastDitchPatch),
        };

        public ModuleMetadata Metadata => Module;
        public Type[] PatchTypes => Patches;

        public void Install(ModuleContext context)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));
            WingLog.Init(context.Logger);
            var settings = context.Settings.Wing;
            var runtime = context.AddSceneService<WingManager>(60);
            runtime.Configure(settings);
            WingSettings.Instance = settings;
            WingSavedPilots.Me = context.Settings.Progression?.PilotProfile;
            FlightAccess.Initialise(context.Logger);
            WingNet.Init();
            WingData.Load();

            var wing = new WingService();
            runtime.Mission.Register(wing, WingUpdates.Frame | WingUpdates.Physics, hostOnly: true, release: wing.ReleaseInstance);
            void PublishRoster() => WingMembership.Publish(wing.Members);
            wing.RosterChanged += PublishRoster;
            context.OnTeardown(() =>
            {
                wing.RosterChanged -= PublishRoster;
                PresenceBoard.SetInts(PresenceBoard.WingMemberIds, null);
                PresenceBoard.SetString(PresenceBoard.WingGuid, null);
            });

            var plans = new WingPlans();
            runtime.Mission.Register(plans, WingUpdates.Frame, hostOnly: true, release: plans.ReleaseInstance);
            var chatter = new WingChatter();
            runtime.Mission.Register(chatter, WingUpdates.Frame, hostOnly: true, release: chatter.ReleaseInstance);
            var spawns = new SpawnService();
            runtime.Mission.Register(spawns, WingUpdates.Physics, hostOnly: true, release: spawns.ReleaseInstance);
            var sorties = new WingSortieOrders();
            runtime.Mission.Register(sorties, WingUpdates.Frame, hostOnly: true);

            runtime.Mission.Register(new WingHotkeys(), WingUpdates.Frame);
            runtime.Mission.Register(new WingHudPanel(), WingUpdates.Frame);
            runtime.Mission.Register(new WingScopeFeed(), WingUpdates.None);
            var panel = context.AddMfdPage(new WmcPanel());
            runtime.Mission.Register(panel, WingUpdates.Frame, release: panel.ReleaseInstance, late: panel.Overlay.LateTick);

            context.AddClientSetting("SCREENS", "WING PANEL", "The WMC wing panel on a map bezel button.", settings.ShowWmc);
            context.AddService<IWingSquad>(new WingSquadService());
            context.AddService<IWingOrders>(new WingRadialOrders());
            context.AddService<IMapWingMenu>(new WingMapMenu());
            context.AddService<IWingSortieOrders>(sorties);

            context.Logger.LogInfo($"Wing {WingLog.FullVersion} loaded.");
            context.Logger.LogInfo(new WingDiagnostic(WingDiagnosticEvent.PluginReady, 0));
            if (WingConfig.SimRun)
                context.Logger.LogInfo("Wing simulation records go to " + WingConfig.RecordsRoot);
            WingLog.Verbose($"DevTools={settings.DevTools.Value} DataRoot={WingConfig.DataRoot}");
        }
    }
}
