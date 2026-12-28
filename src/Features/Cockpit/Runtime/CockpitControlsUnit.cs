using System;
using BoscaliSummer.Features.Cockpit.Patches;
using BoscaliSummer.Features.Cockpit.Presentation;

namespace BoscaliSummer.Features.Cockpit.Runtime;

/// <summary>Starts the interaction menu, the landing light, the chaff controls and the chase and cinematic camera patches for the local player.</summary>
internal sealed class CockpitControlsUnit : ExtensionUnit
{
    public override string UnitId => "controls";
    public override bool ClientOnly => true;
    public override string[] DependsOnUnits => new[] { "chaff-and-laser-net", "autopilot" };

    public override Type[] PatchTypes => new[]
    {
        typeof(RadialMenuLifecyclePatches),
        typeof(MenuCancelSwallowPatch),
        typeof(ChaffNextPatch),
        typeof(ChaffTriggerPatch),
        typeof(ChaffActivePatch),
        typeof(ChaffActive3dPatch),
        typeof(FlareLookPatch),
        typeof(CinematicViewPatch),
        typeof(WingviewCameraPatch),
    };

    public override void Install(ModuleContext ctx)
    {
        CockpitControlsSettings settings = ctx.Services.GetRequired<CockpitSettings>().Controls;
        ChaffDispenser chaff = ctx.Services.GetRequired<ChaffDispenser>();

        ctx.AddSceneService<AceRadialMenuUi>(50).Configure(settings);
        LandingLight light = ctx.AddRunner(new LandingLight(), TickMask.Late, resetOrder: 51);
        chaff.Configure(settings);
        ctx.AddService(light);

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
}
