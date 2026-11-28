using System;
using HarmonyLib;
using NuclearOption.Networking;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Features.SeaStructures.Runtime;

namespace BoscaliSummer.Features.SeaStructures
{
    internal sealed class SeaStructuresModule : IModule
    {
        private static readonly ModuleMetadata Module = new ModuleMetadata("sea", "Sea structures");

        public ModuleMetadata Metadata => Module;
        public Type[] PatchTypes => Array.Empty<Type>();

        public void Install(ModuleContext context) =>
            context.AddSceneService<SeaStructureService>(79).Configure(context.Settings.SeaStructures);
    }

    internal sealed class SeaStructureContentModule : IModule
    {
        public ModuleMetadata Metadata => new ModuleMetadata("sea-content", "Sea platform content");
        public Type[] PatchTypes => new[] { typeof(SeaEncyclopediaPatch), typeof(SeaPrefabPatch), typeof(SeaFacilityCategoryPatch) };
        public void Install(ModuleContext context) { }
    }

    [HarmonyPatch(typeof(Encyclopedia), "AfterLoad", new Type[] { })]
    internal static class SeaEncyclopediaPatch
    {
        private static void Prefix(Encyclopedia __instance) =>
            __instance.ships.RemoveAll(d => d != null && (d.jsonKey == "BS_OilRig" || d.jsonKey == "BS_SeaFort"));

        [HarmonyBefore("com.nikkorap.blueprinter")]
        private static void Postfix(Encyclopedia __instance)
        {
            try { SeaTemplates.EnsureDefinitions(__instance); }
            catch (Exception e) { PatchGuard.Report("SeaStructures.Definitions", e); }
        }
    }

    [HarmonyPatch(typeof(NetworkManagerNuclearOption), "RegisterPrefabs")]
    internal static class SeaPrefabPatch
    {
        private static void Postfix()
        {
            try { SeaTemplates.EnsureRegistered(force: true); }
            catch (Exception e) { PatchGuard.Report("SeaStructures.RegisterPrefabs", e); }
        }
    }
}
