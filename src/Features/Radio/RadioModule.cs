using System;
using UnityEngine;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Radio.Domain;
using BoscaliSummer.Features.Radio.Patches;
using BoscaliSummer.Features.Radio.Presentation;
using BoscaliSummer.Features.Radio.Runtime;

namespace BoscaliSummer.Features.Radio;

/// <summary>
/// Installs cockpit radio stations and military chatter on each player's own machine: settings, services, the Radio MFD
/// page and the patches on the game's music and kill messages.
/// </summary>
internal sealed class RadioModule : BoscaliExtension
{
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
    public override string DisplayName => "Radio";
    public override string Summary => "Cockpit radio stations & combat chatter";
    public override string Description => "In-cockpit music/talk radio stations and dynamic radio net combat chatter. Local client experience.";
    public override bool ClientOnly => true;
    public override bool AffectsBattlefield => false;
    public override Type[] PatchTypes => Patches;

    public override void Install(ModuleContext ctx)
    {
        if (ctx == null) throw new ArgumentNullException(nameof(ctx));

        var settings = new RadioSettings(ctx);
        ctx.BindState(null, settings.Unsubscribe);

        PortLease<IRadioRemotePort> remoteLease = ctx.BindPortLease(RadioState.RemoteSlot);
        PortLease<IRadioExtendedPort> extendedLease = ctx.BindPortLease(RadioState.ExtendedSlot);
        PortLease<ChatterBus.IHost> chatterLease = ctx.BindPortLease(RadioState.RadioSlot);

        RadioManager radio = ctx.AddSceneService<RadioManager>(40);
        radio.Configure(settings, ctx.Logger, remoteLease, extendedLease);

        if (!Application.isBatchMode)
        {
            ctx.AddSceneService<RadioHudLine>(41).Configure(radio);
            ctx.AddMfdPage(new RadioMfdPanel(radio));
            GaugeProvider radioGauge = radio.ReadScopeGauge;
            ctx.BindState(
                () => ScopeBus.RegisterGauge("radio", radioGauge),
                () => ScopeBus.UnregisterGauge("radio", radioGauge));
        }

        ChatterService chatter = ctx.AddSceneService<ChatterService>(35);
        chatter.Configure(settings, ctx.Logger, chatterLease);
    }
}
