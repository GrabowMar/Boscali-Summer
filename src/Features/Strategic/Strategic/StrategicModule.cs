using System;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Modules.Strategic.Networking;
using BoscaliSummer.Modules.Strategic.Runtime;

namespace BoscaliSummer.Modules.Strategic
{
    internal sealed class StrategicModule : IModule
    {
        private static readonly ModuleMetadata Module =
            new ModuleMetadata("strategic", "Strategic layer: territory, morale, census");

        public ModuleMetadata Metadata => Module;

        public Type[] PatchTypes => Type.EmptyTypes;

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
            context.Logger.LogInfo("[STRATEGIC] Faction Morale ready: host-owned, 0–100; new contract rewards scale from 0.8x to 1.1x.");
        }
    }
}
