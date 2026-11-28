using System;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Features.Radio.Patches;
using BoscaliSummer.Features.Radio.Runtime;

namespace BoscaliSummer.Features.Radio
{
    internal sealed class RadioModule : IModule
    {
        private static readonly ModuleMetadata Module =
            new ModuleMetadata("radio", "Radio");
        private static readonly Type[] Patches =
        {
            typeof(VanillaPlayMusicPatch),
            typeof(VanillaCrossFadeMusicPatch),
            typeof(VanillaQueueMusicPatch)
        };

        public ModuleMetadata Metadata => Module;
        public Type[] PatchTypes => Patches;

        public void Install(ModuleContext context)
        {
            RadioManager radio = context.AddSceneService<RadioManager>(40);
            radio.Configure(context.Settings.Radio, context.Services);
            context.AddService<IRadioRemote>(radio);
            context.AddService<IRadioComms>(radio);
            context.AddSceneService<Presentation.RadioHudLine>(41).Configure(radio);
            context.AddMfdPage(new Presentation.RadioPanel(radio));
            var gauge = new RadioScopeGauge(radio);
            gauge.Register();
            context.OnTeardown(gauge.Unregister);
            context.AddClientSetting("RADIO COMMS", "CIVILIAN RADIO",
                "Play civilian station adverts and news bulletins between radio music tracks.",
                context.Settings.Radio.BroadcastTalk);
        }
    }
}
