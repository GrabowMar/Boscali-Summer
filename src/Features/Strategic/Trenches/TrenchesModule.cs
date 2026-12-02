using System;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Trenches.Networking;
using BoscaliSummer.Features.Trenches.Presentation;
using BoscaliSummer.Features.Trenches.Runtime;
using BoscaliSummer.Features.Trenches.Visuals;

namespace BoscaliSummer.Features.Trenches
{
    internal sealed class TrenchesModule : IModule
    {
        private static readonly Type[] Patches =
        {
            typeof(TrenchNestClientPatch),
            typeof(TrenchNestServerPatch),
            typeof(TrenchWorksDetectionPatch)
        };

        public ModuleMetadata Metadata { get; } = new ModuleMetadata("trenches", "Natural front-line trench curves");
        public Type[] PatchTypes => Patches;

        public void Install(ModuleContext context)
        {
            TrenchInstancedRenderer visuals = context.AddSceneService<TrenchInstancedRenderer>(60);
            visuals.Configure(context.Settings.Trenches);

            TrenchManager manager = context.AddSceneService<TrenchManager>(61);
            manager.Configure(context.Settings.Trenches, visuals);

            TrenchMapOverlay overlay = context.AddSceneService<TrenchMapOverlay>(62);
            overlay.Configure(context.Settings.Trenches, manager);

            TrenchNet net = context.AddSceneService<TrenchNet>(63);
            net.Configure(manager);

            context.AddHostSettings(new HostSettingsTable("TRENCHES")
                .Number(1, context.Settings.Trenches.MaxTrenchPositions, "MAX NETWORKS",
                    "Maximum concurrent trench positions per theater. Lower values limit future positions; existing lines remain.", 1)
                .Number(2, context.Settings.Trenches.GrowthIntervalSeconds, "GROWTH INTERVAL",
                    "Seconds between trench growth passes. Higher values reduce host work and slow fortification.",
                    15f, v => v.ToString("0") + "s"));

            context.Logger.LogInfo("[Trenches] Modular GPU-instanced combat fortifications ready: front traces become curved segmentable earthworks with corrugated steel/timber revetments, HESCO firing bays, zigzags, anti-drone nets, buried dugouts, T-junctions, and concertina/dragon's-teeth obstacle belts, staffed by native MG/ATGM/MANPADS/23mm defenders.");
        }
    }
}
