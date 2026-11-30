using System;
using BepInEx.Configuration;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Chatter.Runtime;

namespace BoscaliSummer.Features.Chatter
{
    internal sealed class ChatterModule : IModule
    {
        private static readonly ModuleMetadata Module = new ModuleMetadata("chatter", "Chatter");
        private static readonly Type[] Patches =
        {
            typeof(BoscaliSummer.Features.Chatter.Patches.ChatterKillPatch),
            typeof(BoscaliSummer.Features.Chatter.Patches.ChatterShipPatch),
            typeof(BoscaliSummer.Features.Chatter.Patches.ChatterNoticePatch),
        };

        private const string Comms = "RADIO COMMS";

        public ModuleMetadata Metadata => Module;
        public Type[] PatchTypes => Patches;

        public void Install(ModuleContext context)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));
            var chatter = context.Settings.Chatter;
            ChatterHost host = context.AddSceneService<ChatterHost>(35);
            host.Configure(context.Settings.Wing, context.Logger, chatter.Allows, chatter.Volume, () => chatter.Density, () => chatter.Effects,
                chatter.SetEnabled, chatter.SetVolume, density => chatter.Density = density);
            context.AddService<IChatter>(host);
            context.AddService<IRadioChannels>(host);

            Channel(context, "AWACS COMMS", "Play AWACS (SKYWATCH) traffic: picture, bandits, missile warnings, kills and fuel reminders.",
                chatter.AwacsEnabled, "AWACS VOLUME", chatter.AwacsVolume);
            Channel(context, "GROUND FORCES", "Play ground forces and paratrooper traffic: base captures, withdrawals and air assault insertions.",
                chatter.GroundForcesEnabled, "GROUND VOLUME", chatter.GroundForcesVolume);
            Channel(context, "NAVAL COMMS", "Play naval traffic: carrier evacuation orders and ship loss reports.",
                chatter.NavalEnabled, "NAVAL VOLUME", chatter.NavalVolume);
            Channel(context, "COMMAND & HQ", "Play theater command traffic: world events, operations, OPS perks, contracts, drones and support.",
                chatter.CommandEnabled, "COMMAND VOLUME", chatter.CommandVolume);
            Channel(context, "AIRFIELD TOWER", "Play airfield tower traffic: startup, taxi, takeoff and landing clearances and airfield alarms.",
                chatter.TowerEnabled, "TOWER VOLUME", chatter.TowerVolume);
            Channel(context, "WINGMEN COMMS", "Play wingman traffic: acknowledgements, weapon calls, kills, damage and fuel calls.",
                chatter.WingmenEnabled, "WINGMEN VOLUME", chatter.WingmenVolume);
            Channel(context, "ALLIED FLIGHTS", "Play other friendly flights nearby: kills, ejections and thanks.",
                chatter.AlliedFlightsEnabled, "ALLIED VOLUME", chatter.AlliedFlightsVolume);
            Channel(context, "ENEMY SIGINT", "Play rare intercepted transmissions from enemy pilots you are fighting.",
                chatter.EnemySigintEnabled, "SIGINT VOLUME", chatter.EnemySigintVolume);
            context.AddClientChoice(Comms, "TRAFFIC DENSITY",
                "MINIMAL: no ambient chatter, long gaps. STANDARD: routine calls with breathing room. FULL: everything. Combat and emergency calls are never thinned.",
                chatter.TrafficDensity, new[] { "MINIMAL", "STANDARD", "FULL" });
            context.AddClientSetting(Comms, "RADIO EFFECTS",
                "Band-pass, distortion, static and battlefield beds per channel. Off plays clean voices; key-up clicks stay.",
                chatter.RadioEffects);
        }

        private static void Channel(ModuleContext context, string label, string help, ConfigEntry<bool> enabled, string volumeLabel, ConfigEntry<float> volume)
        {
            ClientSettingToggle toggle = context.AddClientSetting(Comms, label, help, enabled);
            context.AddClientLevel(Comms, volumeLabel, "Loudness of this channel, on top of the military receiver volume.",
                volume, 0f, 1f, .1f, requires: toggle);
        }
    }
}
