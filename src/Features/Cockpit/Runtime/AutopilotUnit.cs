using System;
using BoscaliSummer.Core.Ai.Flight.Guidance;
using BoscaliSummer.Features.Cockpit.Patches;

namespace BoscaliSummer.Features.Cockpit.Runtime;

/// <summary>
/// Starts the player's autopilot holds, autoland and approach data, creates the Cockpit settings, and offers the autopilot
/// to other extensions through its port.
/// </summary>
internal sealed class AutopilotUnit : ExtensionUnit
{
    public override string UnitId => "autopilot";
    public override bool ClientOnly => true;

    public override Type[] PatchTypes => new[]
    {
        typeof(AutopilotLandInputPatch),
        typeof(PlayerAutopilotPatches),
        typeof(FlightAssistReportPatch),
    };

    public override void Install(ModuleContext ctx)
    {
        var settings = new CockpitSettings(ctx);
        ctx.AddService(settings);

        PlayerAutopilot holds = ctx.AddSceneService<PlayerAutopilot>(42);
        AutopilotLandController landing = ctx.AddRunner(new AutopilotLandController(), TickMask.None, resetOrder: 43);
        ApproachScopeFeed approach = ctx.AddRunner(new ApproachScopeFeed(), TickMask.None, resetOrder: 44);
        holds.Configure(settings.Autopilot, landing, ctx.Logger);
        landing.Configure(settings.Autopilot);
        approach.Configure(settings.Autopilot, landing);

        ctx.AddService(holds);
        ctx.AddService(landing);

        ctx.BindState(
            () =>
            {
                approach.Register();
                holds.RegisterGauges();
            },
            () =>
            {
                approach.Unregister();
                holds.UnregisterGauges();
                landing.Teardown();
            });
        ctx.BindPort<IAutopilotPort>(CockpitState.AutopilotSlot, new AutopilotPortAdapter(holds));
    }

    private sealed class AutopilotPortAdapter : IAutopilotPort
    {
        private readonly PlayerAutopilot holds;

        public AutopilotPortAdapter(PlayerAutopilot holds) => this.holds = holds;

        public bool Engaged => holds != null && holds.Engaged;
        public bool NavActive => holds != null && holds.NavActive;
        public string Status => holds != null ? holds.Status : string.Empty;
        public bool LandingEngaged => holds != null && holds.LandingEngaged;
        public bool CanLand => holds != null && holds.CanLand;
        public void Command(AutopilotCommand cmd) { if (holds != null) holds.Command(cmd); }
        public bool EngageNav(NavPoint[] points, int count) => holds != null && holds.EngageNav(points, count);
        public void ToggleLanding() { if (holds != null) holds.ToggleLanding(); }
    }
}
