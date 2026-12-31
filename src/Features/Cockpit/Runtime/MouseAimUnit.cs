using System;
using BoscaliSummer.Features.Cockpit.Patches;
using BoscaliSummer.Features.Cockpit.Presentation;

namespace BoscaliSummer.Features.Cockpit.Runtime;

/// <summary>
/// Starts the arcade mouse-aim flight director, its camera and input patches, ScopeBus gauge, and diegetic HUD reticle
/// for the local player.
/// </summary>
internal sealed class MouseAimUnit : ExtensionUnit
{
    public override string UnitId => "mouse-aim";
    public override bool ClientOnly => true;
    public override string[] DependsOnUnits => new[] { "autopilot" };

    public override Type[] PatchTypes => new[]
    {
        typeof(MouseAimAxisPatch),
        typeof(MouseAimEnterStatePatch),
        typeof(MouseAimCockpitCameraPatch),
        typeof(MouseAimOrbitCameraPatch),
        typeof(MouseAimPhysicalVJoySetPatch),
        typeof(MouseAimPhysicalVJoyUpdatePatch),
    };

    public override void Install(ModuleContext ctx)
    {
        MouseAimSettings settings = ctx.Services.GetRequired<CockpitSettings>().MouseAim;

        MouseAimController controller = ctx.AddRunner(
            new MouseAimController(),
            TickMask.Frame,
            subsystem: "cockpit",
            resetOrder: 48);
        controller.Configure(settings);

        MouseAimHud hud = ctx.AddRunner(
            new MouseAimHud(controller.ReadHudSnapshot),
            TickMask.None,
            resetOrder: 82);

        ctx.AddService(controller);

        ctx.BindState(
            () => controller.Bind(),
            () =>
            {
                hud.Dispose();
                controller.Teardown();
            });
    }
}
