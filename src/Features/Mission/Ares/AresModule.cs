using System;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Features.Ares.Presentation;
using BoscaliSummer.Features.Ares.Runtime;

namespace BoscaliSummer.Features.Ares
{
    internal sealed class AresModule : IModule
    {
        private static readonly ModuleMetadata Module = new ModuleMetadata("ares", "ARES game master");

        public ModuleMetadata Metadata => Module;

        public Type[] PatchTypes => new[]
        {
            typeof(AresUnitDamagePatch),
            typeof(AresAircraftDamagePatch),
            typeof(AresPartDamagePatch),
            typeof(AresShockwavePatch),
            typeof(AresGForceDamagePatch),
            typeof(AresWaterDamagePatch),
            typeof(AresBlackoutPatch),
            typeof(AresFuelPatch)
        };

        public void Install(ModuleContext context)
        {
            AresHost host = context.AddSceneService<AresHost>(76);
            host.Configure(context.Settings, context.Logger);
            context.AddService<IMiscTabs>(new AresTabs(host, context.Settings));
        }
    }
}
