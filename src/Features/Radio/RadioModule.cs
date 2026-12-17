using System;
using UnityEngine;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Radio.Domain;
using BoscaliSummer.Features.Radio.Patches;
using BoscaliSummer.Features.Radio.Presentation;
using BoscaliSummer.Features.Radio.Runtime;

namespace BoscaliSummer.Features.Radio;

internal sealed class RadioModule : FeatureModule
{
    private static readonly ModuleMetadata[] Subs =
    {
        new ModuleMetadata("radio", "Radio"),
        new ModuleMetadata("chatter", "Chatter"),
    };

    private static readonly Type[] Patches =
    {
        typeof(VanillaPlayMusicPatch),
        typeof(VanillaCrossFadeMusicPatch),
        typeof(VanillaQueueMusicPatch),
        typeof(VanillaIsPlayingPatch),
        typeof(MusicAreaHoldPatch),
        typeof(ChatterKillPatch),
        typeof(ChatterShipPatch),
        typeof(ChatterNoticePatch),
    };

    public override string Id => "radio";
    public override string DisplayName => "Radio & Combat Chatter";
    public override bool ClientOnly => true;
    public override ModuleMetadata[] SubSystems => Subs;
    public override Type[] PatchTypes => Patches;

    public override void Install(ModuleContext ctx)
    {
        if (ctx == null) throw new ArgumentNullException(nameof(ctx));

        var settings = new RadioSettings(ctx);

        RadioManager radio = ctx.AddSceneService<RadioManager>(40);
        radio.Configure(settings, ctx.Logger);
        ctx.OnTeardown(RadioState.UnbindExtended);
        ctx.OnTeardown(RadioState.UnbindRemote);

        if (!Application.isBatchMode)
        {
            ctx.AddSceneService<RadioHudLine>(41).Configure(radio);
            ctx.AddMfdPage(new RadioMfdPanel(radio));
            ScopeBus.RegisterGauge("radio", (GaugeProvider)radio.ReadScopeGauge);
            ctx.OnTeardown(() => ScopeBus.UnregisterGauge("radio", (GaugeProvider)radio.ReadScopeGauge));
        }

        ChatterService chatter = ctx.AddSceneService<ChatterService>(35);
        chatter.Configure(settings, ctx.Logger);
        ctx.OnTeardown(ChatterBus.Unbind);
    }
}
