using System;
using UnityEngine;
using BoscaliSummer.Features.World.Domain;
using BoscaliSummer.Features.World.Patches;
using BoscaliSummer.Features.World.Presentation;
using BoscaliSummer.Features.World.Visuals;
using BoscaliSummer.Core.Ui;

namespace BoscaliSummer.Features.World.Runtime;

/// <summary>
/// Switches the weather on: wires its manager, network message, ocean, ENV page and console key, and offers the local
/// weather and canopy glass to other extensions.
/// </summary>
internal sealed class WeatherUnit : ExtensionUnit
{
    public override string UnitId => "weather";

    public override Type[] PatchTypes => new[]
    {
        typeof(CloudSeekerPatch),
        typeof(RainRadarPatch),
        typeof(SkyReflectionPatch),
        typeof(MoonPlacePatch),
        typeof(MissileWaterSplashPatch),
        typeof(UnitPartWaterSplashPatch),
    };

    public override void Install(ModuleContext ctx)
    {
        var weatherSettings = new WeatherSettings(ctx.Settings("Weather"));
        ctx.AddKey(MfdStrings.Options.WEATHERCONSOLE, MfdStrings.Options.WEATHERCONSOLETip, weatherSettings.ConsoleKey);

        var weatherNet = new WeatherNet();
        weatherNet.BindHub(ctx.Net);
        ctx.BindPeerAuth(weatherNet.OnPeerAuthenticated);
        ctx.AddRunner(weatherNet, TickMask.Frame, NetRole.Server, "weather");

        WeatherManager weather = ctx.AddSceneService<WeatherManager>(10);
        weather.Configure(weatherSettings, weatherNet, ctx.Logger);
        weather.RegisterClientEffects(ctx);

        var ocean = new OceanDressing();
        ocean.Configure(weatherSettings, weather, ctx.Logger);
        ctx.AddRunner(ocean, TickMask.Late, subsystem: "weather", resetOrder: 20);
        ctx.AddClientEffect(ocean);
        ctx.OnTeardown(ocean.Dispose);
        ctx.AddService(weather);

        ctx.AddNetMessage<WeatherSyncMessage>(WeatherNet.Write, WeatherNet.Read, onClient: weatherNet.ReceiveWeatherSync);
        if (!Application.isBatchMode)
            ctx.AddMfdPage(new WeatherMfdPanel(weatherSettings, weather));

        ctx.BindState(
            () =>
            {
                WeatherState.ReducedFlashes = () => weatherSettings.ReducedFlashes.Value;
                MenuReturnCleanup.Register("world.weather", () =>
                {
                    ocean.ReleaseFx();
                    if (weather != null) weather.ReleaseMenuBundles();
                }, order: 50);
            },
            () =>
            {
                MenuReturnCleanup.Unregister("world.weather");
                WeatherState.ClearBindings();
                CanopyGlassResolver.ResetForScene();
                WaterSplashRing.Clear();
                TreeWindField.Clear();
                HighAltitudeSky.Release();
                AtmosphereSky.ReleaseBundles();
                CanopyShaderBundle.ReleaseForMenu();
                SurfaceShaderBundle.Release();
                WeatherClimate.Local = null;
            });
        ctx.BindPort<WeatherState.EnvironmentReader>(WeatherState.EnvironmentSlot, weather.TryGet);
        ctx.BindPort<WeatherState.SampleReader>(WeatherState.SamplerSlot, weather.TrySampleView);
        ctx.BindPort<WeatherState.CanopyGlassResolver>(WeatherState.CanopyGlassSlot, CanopyGlassView.Resolve);
        ctx.BindPort<Func<bool>>(WeatherState.ActiveSlot, CloudVolumeView.ActiveDelegate);
    }
}
