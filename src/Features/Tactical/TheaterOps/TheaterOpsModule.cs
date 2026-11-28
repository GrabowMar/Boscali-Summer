using System;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Features.TheaterOps.Configuration;
using BoscaliSummer.Features.TheaterOps.Networking;
using BoscaliSummer.Features.TheaterOps.Patches;
using BoscaliSummer.Features.TheaterOps.Runtime;

namespace BoscaliSummer.Features.TheaterOps
{
    internal sealed class TheaterOpsModule : IModule
    {
        private static readonly ModuleMetadata Module =
            new ModuleMetadata("theater-ops", "Living Front staff and ground steering");

        public ModuleMetadata Metadata => Module;

        public Type[] PatchTypes => new[]
        {
            typeof(MissionPositionAdvancePriorityPatch),
            typeof(MissionPositionDeliveryPriorityPatch),
            typeof(GroundFrontDepotPatch),
            typeof(NavalFrontChooseTargetPatch)
        };

        public void Install(ModuleContext context)
        {
            TheaterOpsNet network = context.AddComponent<TheaterOpsNet>();
            LivingFrontNet livingNetwork = context.AddComponent<LivingFrontNet>();

            TheaterPriorityService priority = context.AddSceneService<TheaterPriorityService>(50);
            TheaterLogisticsService logistics = context.AddSceneService<TheaterLogisticsService>(50);
            NavalFrontService naval = context.AddSceneService<NavalFrontService>(50);
            LivingFrontService living = context.AddSceneService<LivingFrontService>(50);
            GroundFrontService groundFront = context.AddSceneService<GroundFrontService>(50);
            Presentation.TheaterOpsHudLine hudLine = context.AddSceneService<Presentation.TheaterOpsHudLine>(51);

            priority.Configure(context.Settings.TheaterOps, network);
            logistics.Configure(context.Settings.TheaterOps);
            naval.Configure(context.Settings.TheaterOps);
            living.Configure(context.Settings.TheaterOps, priority, livingNetwork, naval);
            livingNetwork.Configure(living);
            groundFront.Configure(context.Settings.TheaterOps, living);
            network.Configure(priority);
            hudLine.Configure(living);

            context.AddService<IEnemyIntentSource>(priority);
            context.AddService<ITheaterWarView>(living);
            context.AddService<ITheaterAirStationView>(living);
            context.AddService<ITheaterWarHost>(living);
            context.AddService<IOperationFocusSource>(living);
            context.AddService<ITheaterWarPolicy>(living);
            context.AddService<IConvoyPurchase>(logistics);

            context.AddHostSettings(TheaterOpsHostSettings.Build(context.Settings.TheaterOps, groundFront.HasRtsCommander));
        }
    }
}
