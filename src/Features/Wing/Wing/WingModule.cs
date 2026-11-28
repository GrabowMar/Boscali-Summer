using System;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Flight.Control;
using BoscaliSummer.Core.Flight.Game;
using BoscaliSummer.Core.Flight.Guidance;
using BoscaliSummer.Core.Flight.Limits;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Features.Wing.Configuration;
using BoscaliSummer.Features.Wing.Networking;
using BoscaliSummer.Features.Wing.Presentation;
using BoscaliSummer.Features.Wing.Presentation.Wmc;
using BoscaliSummer.Features.Wing.Runtime;
using BoscaliSummer.Features.Wing.Runtime.Chatter;
using BoscaliSummer.Features.Wing.Runtime.Personnel;

namespace BoscaliSummer.Features.Wing
{
    internal sealed class WingModule : IModule
    {
        private static readonly ModuleMetadata Module =
            new ModuleMetadata("wing", "Wing");
        private static readonly Type[] Patches =
        {
            typeof(BoscaliSummer.Features.Wing.Presentation.WingHudTint.UpdateColorPatch),
            typeof(BoscaliSummer.Features.Wing.Presentation.WingMapTint.MapIconColorPatch),
            typeof(BoscaliSummer.Features.Wing.Presentation.WingMapTint.ShowAirbasePatch),
            typeof(BoscaliSummer.Features.Wing.Presentation.Wmc.WmcMapControlsPatch),
            typeof(BoscaliSummer.Features.Wing.Presentation.Wmc.WmcMapSelection.ClickIconPatch),
            typeof(BoscaliSummer.Features.Wing.Runtime.BounceGuard),
            typeof(BoscaliSummer.Features.Wing.Runtime.EjectGuard),
            typeof(BoscaliSummer.Features.Wing.Runtime.RunwayLockPatch),
            typeof(BoscaliSummer.Features.Wing.Runtime.SwitchStateGuard),
            typeof(BoscaliSummer.Features.Wing.Runtime.Personnel.WingEcmSpecialistPatch),
            typeof(BoscaliSummer.Features.Wing.Runtime.Personnel.WingFlareReflexPatch),
            typeof(BoscaliSummer.Features.Wing.Runtime.Personnel.WingKillMessagePatch),
            typeof(BoscaliSummer.Features.Wing.Runtime.Personnel.WingLuckPatch),
            typeof(BoscaliSummer.Features.Wing.Runtime.Personnel.WingPilotFatalDamagePatch),
            typeof(BoscaliSummer.Features.Wing.Runtime.Personnel.WingPilotKillerPatch),
            typeof(BoscaliSummer.Features.Wing.Runtime.WingSquad.AceTargetPatch),
            typeof(BoscaliSummer.Features.Wing.Runtime.WingSquad.SurvivorCapturePatch),
            typeof(BoscaliSummer.Features.Wing.Runtime.WingSquad.SurvivorDisabledPatch),
            typeof(BoscaliSummer.Features.Wing.Runtime.WingSquad.SurvivorSpawnPatch),
            typeof(BoscaliSummer.Features.Wing.Runtime.WingSquad.SurvivorStatePatch),
            typeof(BoscaliSummer.Features.Wing.Runtime.Personnel.WingSurvivorCapturePatch),
            typeof(BoscaliSummer.Features.Wing.Runtime.Personnel.WingSurvivorDeathPatch),
            typeof(BoscaliSummer.Features.Wing.Runtime.Personnel.WingSurvivorReturnPatch),
            typeof(BoscaliSummer.Features.Wing.Runtime.Personnel.WingSurvivorSpawnPatch),
            typeof(BoscaliSummer.Features.Wing.Runtime.Personnel.WingTakeoverPatches),
            typeof(BoscaliSummer.Features.Wing.Runtime.WingTargetPatch),
        };

        public ModuleMetadata Metadata => Module;
        public Type[] PatchTypes => Patches;

        public void Install(ModuleContext context)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));
            WingLog.Init(context.Logger);
            WingSettings.Instance = context.Settings.Wing;
            WingSavedPilots.Me = context.Settings.Progression?.PilotProfile;
            WingLogExport.Start();
            GameAccess.Initialise();
            FlightAccess.Initialise(context.Logger);
            WingNet.Init();
            WingData.Load();

            var wing = new WingService();
            wing.RosterChanged += () => WingMembership.Publish(wing.Members);
            WingManager runtime = context.AddSceneService<WingManager>(60);
            runtime.Configure(context.Settings.Wing);
            runtime.Register(wing);
            runtime.Register(new WingPlans());
            runtime.Register(new WingChatter());
            runtime.Register(new SpawnService());
            runtime.Register(new WingHotkeys());
            runtime.Register(new WingHudPanel());
            runtime.Register(new WingScopeFeed());
            runtime.Register(new WmcPanel());
            context.AddClientSetting("SCREENS", "WING PANEL", "The WMC wing panel on a map bezel button.", context.Settings.Wing.ShowWmc);
            runtime.Register(new DevService());
            context.AddComponent<BridgeState>();
            context.AddService<IWingSquad>(new WingSquadService());
            context.AddService<IWingOrders>(new WingRadialOrders());
            context.AddService<IMapWingMenu>(new WingMapMenu());
            var sorties = new WingSortieOrders();
            runtime.Register(sorties);
            context.AddService<IWingSortieOrders>(sorties);

            context.Logger.LogInfo($"Wing {WingLog.FullVersion} loaded.");
            context.Logger.LogInfo(new WingDiagnostic(WingDiagnosticEvent.PluginReady, 0));
            if (WingConfig.SimRun)
                context.Logger.LogInfo("Sim run: the player's records are left alone; this run's go to " + WingConfig.RecordsRoot);
            WingLog.Verbose($"Effective settings: Mode={context.Settings.Wing.Mode.Value} DevTools={context.Settings.Wing.DevTools.Value} " +
                $"DataRoot={WingConfig.DataRoot}");
        }
    }
}
