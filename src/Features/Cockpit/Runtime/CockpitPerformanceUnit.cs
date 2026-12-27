using System;
using BoscaliSummer.Features.Cockpit.Patches;

namespace BoscaliSummer.Features.Cockpit.Runtime;

internal sealed class CockpitPerformanceUnit : ExtensionUnit
{
    public override string UnitId => "performance";
    public override bool ClientOnly => true;
    public override string[] DependsOnUnits => new[] { "autopilot" };

    public override Type[] PatchTypes => new[]
    {
        typeof(RemoteTurretSearchPatch),
        typeof(SleepingTurretPatch),
        typeof(DistantTracerPatch),
        typeof(AudioSourcePlayGuardPatch),
        typeof(UnitAudioSpawnCullPatch),
        typeof(UnitAudioInitWakePatch),
    };

    public override void Install(ModuleContext ctx)
    {
        PerformanceSettings settings = ctx.Services.GetRequired<CockpitSettings>().Performance;

        PerformanceMonitor monitor = ctx.AddRunner(new PerformanceMonitor(), TickMask.Frame, subsystem: "performance", resetOrder: 90);
        monitor.Configure(settings);
        ctx.BindState(null, monitor.ResetForScene);

        BaseGameTuning tuning = ctx.AddSceneService<BaseGameTuning>(91);
        tuning.Configure(settings);

        ClientSavings savings = ctx.AddSceneService<ClientSavings>(92);
        savings.Configure(settings);
        ctx.AddService(savings);
    }
}
