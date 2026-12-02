using System;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Progression.Networking;
using BoscaliSummer.Features.Progression.Patches;
using BoscaliSummer.Features.Progression.Presentation;
using BoscaliSummer.Features.Progression.Runtime;

namespace BoscaliSummer.Features.Progression
{
    internal sealed class ProgressionModule : IModule
    {
        private static readonly ModuleMetadata Module =
            new ModuleMetadata("progression", "Progression", "squad");
        private static readonly Type[] Patches =
        {
            typeof(AircraftEngineMapPatch)
        };

        public ModuleMetadata Metadata => Module;
        public Type[] PatchTypes => Patches;

        public void Install(ModuleContext context)
        {
            ProgressionManager manager = context.AddSceneService<ProgressionManager>(45);
            ProgressionNet network = context.AddComponent<ProgressionNet>();
            network.Configure(manager);
            ISquadView squad = context.Services.GetRequired<ISquadView>();
            manager.Configure(context.Settings.Progression, context.Logger, network, squad);
            manager.ConfigureBypass(context.Settings.Diagnostics.BypassRequirements);
            context.OnTeardown(Core.Game.BattleSaves.Register("progression",
                () => Newtonsoft.Json.Linq.JObject.FromObject(manager.SavePicks()),
                saved => manager.LoadPicks(saved.ToObject<System.Collections.Generic.Dictionary<ulong, uint>>())));
            context.AddService<IPlayerPerks>(manager);
            context.AddService<IProgressionView>(manager);

            context.AddHostSettings(new HostSettingsTable("PROGRESSION")
                .Number(1, context.Settings.Progression.ScorePerPoint, "SCORE PER PICK",
                    "Score for the first OPS skill pick; pick n costs n x this, so picks get longer as they get better.",
                    50));

            if (!UnityEngine.Application.isBatchMode)
            {
                context.AddMfdPage(new SqdMfdPanel(manager, squad, context.Settings.Progression));
                context.AddSceneService<AceHuntHud>(54).Configure(squad);
                context.AddService<IMyAircraft>(new PlaneDossier(manager));
                context.AddService<ISquadronInsignia>(new SquadronInsignia(context.Settings.Progression));
                context.AddSceneService<Visuals.TailPaint>(56).Configure(
                    context.Settings.Progression, context.Logger, network.Crests, network);
            }
        }
    }
}
