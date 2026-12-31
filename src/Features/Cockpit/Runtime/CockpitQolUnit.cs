using System;
using BoscaliSummer.Features.Cockpit.Patches;

namespace BoscaliSummer.Features.Cockpit.Runtime;

/// <summary>
/// Starts the markpoint key, the separate speedbrake and the gun aim assist for the local player, and offers the markpoint
/// to other extensions.
/// </summary>
internal sealed class CockpitQolUnit : ExtensionUnit
{
    public override string UnitId => "qol";
    public override bool ClientOnly => true;
    public override string[] DependsOnUnits => new[] { "autopilot" };

    public override Type[] PatchTypes => new[]
    {
        typeof(GunAimAssistPatch),
        typeof(SkipEmptyNextPatch),
        typeof(SkipEmptyPreviousPatch),
        typeof(SpeedbrakeAirbrakePatch),
        typeof(SpeedbrakeSurfacePatch),
    };

    public override void Install(ModuleContext ctx)
    {
        QoLSettings settings = ctx.Services.GetRequired<CockpitSettings>().QoL;

        ArMarkpointTracker markpoint = ctx.AddRunner(new ArMarkpointTracker(), TickMask.Frame, subsystem: "qol", resetOrder: 54);
        markpoint.Configure(settings);

        ctx.BindState(
            () =>
            {
                SpeedbrakeInput.Configure(settings);
                GunAimAssistPatch.BindSettings(settings.GunAimAssist, settings.Enabled, settings.AllowGunAimAssist);
                SkipEmpty.Setting = settings.SkipEmptyWeapons;
            },
            () =>
            {
                markpoint.Teardown();
                SpeedbrakeInput.Reset();
                GunAimAssistPatch.ClearSettings();
                SkipEmpty.Setting = null;
            });
        ctx.BindPort(CockpitState.MarkpointSlot, markpoint.CreatePort());
    }
}
