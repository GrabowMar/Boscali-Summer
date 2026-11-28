using System;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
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
            TrenchManager manager = context.AddSceneService<TrenchManager>(60);
#if !PUBLIC_RELEASE
            context.AddService<TrenchManager>(manager);
#endif
            manager.Configure(context.Settings.Trenches);

            TrenchMapOverlay overlay = context.AddSceneService<TrenchMapOverlay>(61);
            overlay.Configure(context.Settings.Trenches, manager);

            TrenchNet net = context.AddSceneService<TrenchNet>(62);
            net.Configure(manager);

            context.AddHostSettings(new HostSettingsTable("TRENCHES")
                .Number(1, context.Settings.Trenches.MaxTrenchPositions, "MAX NETWORKS",
                    "Maximum concurrent trench positions per theater. Lower values limit future positions; existing lines remain.", 1)
                .Number(2, context.Settings.Trenches.GrowthIntervalSeconds, "GROWTH INTERVAL",
                    "Seconds between trench growth passes. Higher values reduce host work and slow fortification.",
                    15f, v => v.ToString("0") + "s"));

            context.Logger.LogInfo("[Trenches] Combat fortifications ready: the theater's front traces become owned-side trench curves sited on defensible relief, forest edges, clear of roads and off airfields, with beachheads dug one band landward and opposing mirror pairs facing each other across no-man's-land. Hot sectors dig fast and stand heavy, quiet ones mature slowly behind an MG screen. Each position matures from scrape through fire trench, support line and redoubt to forward saps, with up to eight native MG/ATGM/MANPADS/23mm defenders (the ATGM team watches the nearest road) and infantry works. Damage suppresses growth; losses never respawn. Native defenders and works replicate; ditch curves replicate so clients carve the same meshes, wire and map marks locally.");
        }
    }
}
