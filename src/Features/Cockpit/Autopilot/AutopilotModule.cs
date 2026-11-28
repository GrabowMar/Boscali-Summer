using System;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Flight.Control;
using BoscaliSummer.Core.Flight.Game;
using BoscaliSummer.Core.Flight.Guidance;
using BoscaliSummer.Core.Flight.Limits;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Features.Autopilot.Configuration;
using BoscaliSummer.Features.Autopilot.Patches;
using BoscaliSummer.Features.Autopilot.Runtime;

namespace BoscaliSummer.Features.Autopilot
{
    internal sealed class AutopilotModule : IModule
    {
        private static readonly ModuleMetadata Module =
            new ModuleMetadata("autopilot", "Autopilot");
        private static readonly Type[] Patches =
        {
            typeof(AutopilotLandInputPatch),
            typeof(PlayerAutopilotPatches),
            typeof(FlightAssistReportPatch)
        };

        public ModuleMetadata Metadata => Module;
        public Type[] PatchTypes => Patches;

        public void Install(ModuleContext context)
        {
            AutopilotSettings settings = context.Settings.Autopilot;
            AutopilotLandController controller = context.AddSceneService<AutopilotLandController>(48);
            controller.Configure(settings);
            FlightAccess.Initialise(context.Logger);
            PlayerAutopilot holds = context.AddSceneService<PlayerAutopilot>(47);
            holds.Configure(settings.HoldKeys, controller, context.Logger);
            context.AddService<IPlayerAutopilot>(holds);
            PlayerAutopilotGauge.Register();
            context.OnTeardown(PlayerAutopilotGauge.Unregister);
            context.AddSceneService<ApproachScopeFeed>(49).Configure(settings, controller);
            var landGauge = new AutopilotScopeGauge();
            landGauge.Register();
            context.OnTeardown(landGauge.Unregister);
            context.AddClientSetting("FLIGHT AIDS", "ILS APPROACH",
                "Gear down near a field: the TAC BOARD shows the APPROACH page (runway funnel, localizer, glideslope).",
                settings.IlsHud);
            context.Logger.LogInfo("Autopilot holds and land=local ownship native-autopilot takeover");
        }
    }
}
