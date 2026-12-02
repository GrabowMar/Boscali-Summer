using System;
using Newtonsoft.Json.Linq;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Strategic.Nation.Configuration;
using BoscaliSummer.Features.Strategic.Nation.Networking;
using BoscaliSummer.Features.Strategic.Nation.Patches;
using BoscaliSummer.Features.Strategic.Nation.Runtime;
using BoscaliSummer.Features.Strategic.Networking;
using BoscaliSummer.Features.Strategic.Runtime;

namespace BoscaliSummer.Features.Strategic
{
    internal sealed class StrategicModule : IModule
    {
        private static readonly ModuleMetadata Module =
            new ModuleMetadata("strategic", "Strategic layer: territory, morale, census, nation");

        public ModuleMetadata Metadata => Module;

        public Type[] PatchTypes => new[] { typeof(NationFactoryPatch), typeof(NationConvoyDrawPatch), typeof(NationConvoyGatePatch), typeof(NationKillPatch) };

        public void Install(ModuleContext context)
        {
            TheaterStateService theater = context.AddSceneService<TheaterStateService>(52);
            context.AddService<IFactionMoraleView>(theater);
            context.AddService<ITheaterCensusSource>(theater);
            FactionMoraleNet moraleNet = context.AddComponent<FactionMoraleNet>();
            moraleNet.Configure(theater);
            TerritoryControlView territory = context.AddSceneService<TerritoryControlView>(52);
            territory.Configure(context.Settings.Command.GridCellSizeMetres.Value, context.Logger);
            context.AddService<ITerritoryIngress>(territory);
            theater.Configure(moraleNet, territory);
            // Battle saves: by faction name, because the morale table is keyed by instance ids that change with every load.
            context.OnTeardown(BattleSaves.Register("morale",
                () =>
                {
                    var saved = new JObject();
                    foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
                        if (hq != null && hq.faction != null && theater.Morale.TryGet(hq.GetInstanceID(), out float morale))
                            saved[hq.faction.factionName] = morale;
                    return saved;
                },
                saved =>
                {
                    foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
                        if (hq != null && hq.faction != null && saved[hq.faction.factionName] != null)
                            theater.Morale.TrySet(hq.GetInstanceID(), (float)saved[hq.faction.factionName]);
                }));
            context.Logger.LogInfo("[STRATEGIC] Faction Morale ready: host-owned, 0–100; new contract rewards scale from 0.8x to 1.1x.");

            NationSettings settings = context.Settings.Nation;
            NationNet network = context.AddComponent<NationNet>();
            NationService service = context.AddSceneService<NationService>(47);
            service.Configure(settings, network);
            network.Configure(service);
            context.AddService<INationView>(service);
            context.AddService<INationModifiers>(service);

            context.AddHostSettings(new HostSettingsTable("NATION")
                .Toggle(1, settings.Enabled, "FACTORIES AND POLITICS",
                    "Run the nation layer in Escalation, Terminal Control and Domination. Factories produce the stock; war support, one doctrine and the cabinet move the war. The staff runs it when nobody does.")
                .Number(2, settings.StartingStock, "STARTING STOCK",
                    "Share of the mission's own aircraft and vehicle stock a faction starts with; the rest is produced. Read at mission start.", 0.05f,
                    value => Math.Round(value * 100f) + " %")
                .Number(3, settings.FactoryCost, "FACTORY COST", "Faction funds a new factory costs.", 500));
        }
    }
}
