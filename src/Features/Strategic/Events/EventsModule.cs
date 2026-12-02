using System;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Events.Networking;
using BoscaliSummer.Features.Events.Presentation;
using BoscaliSummer.Features.Events.Runtime;

namespace BoscaliSummer.Features.Events
{
    internal sealed class EventsModule : IModule
    {
        private static readonly ModuleMetadata Module =
            new ModuleMetadata("events", "World events and their modifiers");

        public ModuleMetadata Metadata => Module;

        public Type[] PatchTypes => Array.Empty<Type>();

        public void Install(ModuleContext context)
        {
            EventsNet network = context.AddComponent<EventsNet>();
            EventsManager manager = context.AddSceneService<EventsManager>(62);
            manager.Configure(context.Settings.Events, network);
            network.Configure(manager);
            context.AddService<IActiveEventsView>(manager);
            context.OnTeardown(Core.Game.BattleSaves.Register("events",
                () => new Newtonsoft.Json.Linq.JArray(manager.SaveRotation()),
                saved => manager.LoadRotation(saved.ToObject<int[]>())));

            var cabinet = new CabinetDispatch();
            context.AddService<IPoliticalDispatch>(cabinet);

            context.AddMfdPage(new EventsMfdPanel(context.Settings.Events, manager)).Cabinet = cabinet;

            SuperEventAlert alert = context.AddSceneService<SuperEventAlert>(67);
            alert.Configure(context.Settings.Events, manager);
            alert.Cabinet = cabinet;

            context.AddClientSetting("MISSIONS", "EVENT PICTURES",
                "Show event artwork. OFF uses a generic event symbol in event cards, archive dossiers and alerts. Applies now.",
                context.Settings.Events.PicturesEnabled);

            context.AddHostSettings(new HostSettingsTable("WORLD EVENTS")
                .Toggle(1, context.Settings.Events.SuperEventsEnabled, "SUPEREVENTS",
                    "Allow scripted, faction-targeted superevents when the theater leans.")
                .Number(2, context.Settings.Events.EffectStrength, "EFFECT STRENGTH",
                    "Scales every event modifier without editing the catalog. 0 makes events flavour only.",
                    0.05f, v => UnityEngine.Mathf.RoundToInt(v * 100f) + "%"));
        }
    }
}
