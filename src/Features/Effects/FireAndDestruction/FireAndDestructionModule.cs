using System;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Effects.Buildings;
using BoscaliSummer.Features.FireAndDestruction.Configuration;
using BoscaliSummer.Features.FireAndDestruction.Networking;
using BoscaliSummer.Features.FireAndDestruction.Patches;
using BoscaliSummer.Features.FireAndDestruction.Runtime;

namespace BoscaliSummer.Features.FireAndDestruction
{
    internal sealed class FireAndDestructionModule : IModule
    {
        private static readonly ModuleMetadata Module =
            new ModuleMetadata("fire-and-destruction", "Fire and destruction");
        private static readonly Type[] Patches =
        {
            typeof(BulletImpactPatch),
            typeof(MissileImpactPatch),
            typeof(HostBuildingDestructPatch),
            typeof(GroundVehicleDestructionPatch),
            typeof(AircraftWreckPersistencePatch)
        };

        public ModuleMetadata Metadata => Module;
        public Type[] PatchTypes => Patches;

        public void Install(ModuleContext context)
        {
            FireAndDestructionSettings fire = context.Settings.FireAndDestruction;
            ImpactFireManager fires = context.AddSceneService<ImpactFireManager>(10);
            fires.Configure(context.Services, fire, context.Settings.Diagnostics);
            context.AddSceneService<RuinLedger>(21);
            context.AddSceneService<ModNet>(100).Configure(fire);
            context.AddService<IFoliageCover>(fires);
            context.AddService<IFireStarter>(fires);

            context.AddHostSettings(new HostSettingsTable("FIRE AND DESTRUCTION", HostSettingsPage.Effects)
                .Toggle(1, context.Settings.FireAndDestruction.FiresEnabled, "FIRE IGNITION",
                    "Impacts on forests and buildings can start fires that then spread on their own.")
                .Number(2, context.Settings.FireAndDestruction.FireIntensity, "FIRE INTENSITY",
                    "Ignition chance, spread and visual intensity. Performance budgets stay bounded at any value.",
                    0.05f, v => v.ToString("P0"))
                .Number(4, context.Settings.FireAndDestruction.ActiveFireLimit, "MAX FIRE SITES",
                    "Load limit for new fire sites; current fires expire normally. Lower values reduce fire simulation and effects.", 4)
                .Toggle(3, context.Settings.FireAndDestruction.DemolishUnoccupiedBuildings, "BURN DOWN SHELLS",
                    "Demolish a civilian building after its fire burns out, unless a faction owns it."));
        }
    }
}
