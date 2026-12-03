using System;
using System.Collections.Generic;
using System.Reflection;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Modules;
using HarmonyLib;

namespace BoscaliSummer.Features.Nightjar
{
    internal sealed class NightjarModule : IModule
    {
        public ModuleMetadata Metadata => new ModuleMetadata("nightjar", "XF-72 Nightjar");
        public Type[] PatchTypes => new[] { typeof(NightjarCataloguePatch), typeof(NightjarBlueprinterPatch),
            typeof(NightjarHangarPatch), typeof(NightjarSupplyPatch) };

        public void Install(ModuleContext context) => context.OnTeardown(NightjarTemplate.Reset);
    }

    [HarmonyPatch]
    internal static class NightjarBlueprinterPatch
    {
        private static readonly Type Entry = AccessTools.TypeByName("Blueprinter.LoadedBundle");
        private static MethodBase TargetMethod() => Entry?.Assembly.GetType("Blueprinter.Ops.EncyclopediaLoader")?.GetMethod("Load",
            new[] { typeof(Encyclopedia), typeof(IReadOnlyList<>).MakeGenericType(Entry) });
        internal static bool Available => TargetMethod() != null;
        private static bool Prepare() => Available;

        // Keep the extension indices in the same order on the host and connecting clients.
        [HarmonyAfter("com.marci.boscalisummer.module.megaplane", "com.marci.boscalisummer.module.skylark")]
        private static void Postfix(Encyclopedia __0) => NightjarTemplate.Register(__0);
    }

    [HarmonyPatch]
    internal static class NightjarCataloguePatch
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(Encyclopedia), "AfterLoad", Type.EmptyTypes);
        private static bool Prepare() => TargetMethod() != null;

        private static void Prefix(Encyclopedia __instance)
        {
            try
            {
                // Vanilla rebuilds the network index from sorted lists. Re-append our entries after that rebuild.
                if (NightjarTemplate.Definition != null) __instance.aircraft.Remove(NightjarTemplate.Definition);
                __instance.weaponMounts.RemoveAll(m => m != null && m.jsonKey == NightjarBooster.Key);
            }
            catch (Exception e) { PatchGuard.Report("Nightjar.CatalogueRebuild", e); }
        }

        [HarmonyAfter("com.marci.boscalisummer.module.megaplane", "com.marci.boscalisummer.module.skylark", "com.marci.boscalisummer.module.sea-content")]
        private static void Postfix(Encyclopedia __instance)
        {
            if (NightjarTemplate.Definition != null || !NightjarBlueprinterPatch.Available)
                NightjarTemplate.Register(__instance);
        }
    }

    [HarmonyPatch]
    internal static class NightjarHangarPatch
    {
        private static readonly MethodBase AvailableAircraft = AccessTools.Method(typeof(Hangar), nameof(Hangar.GetAvailableAircraft));
        private static readonly MethodBase CanSpawn = AccessTools.Method(typeof(Hangar), nameof(Hangar.CanSpawnAircraft));
        private static bool Prepare() => AvailableAircraft != null && CanSpawn != null;
        private static IEnumerable<MethodBase> TargetMethods() => new[] { AvailableAircraft, CanSpawn };

        [HarmonyAfter("com.marci.boscalisummer.module.megaplane", "com.marci.boscalisummer.module.skylark")]
        private static void Prefix(Hangar __instance)
        {
            try
            {
                AircraftDefinition aircraft = NightjarTemplate.Definition;
                AircraftDefinition[] available = __instance.availableAircraft;
                if (aircraft == null || available == null || Array.IndexOf(available, aircraft) >= 0 ||
                    !Array.Exists(available, d => d != null && d.jsonKey == NightjarTemplate.DonorKey)) return;
                Array.Resize(ref available, available.Length + 1);
                available[available.Length - 1] = aircraft;
                __instance.availableAircraft = available;
            }
            catch (Exception e) { PatchGuard.Report("Nightjar.Hangar", e); }
        }
    }

    [HarmonyPatch]
    internal static class NightjarSupplyPatch
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(FactionHQ), "OnMissionLoad");
        private static bool Prepare() => TargetMethod() != null;
        private static void Postfix(FactionHQ __instance)
        {
            try
            {
                AircraftDefinition aircraft = NightjarTemplate.Definition;
                if (aircraft == null || __instance.AircraftSupply.ContainsKey(aircraft) ||
                    __instance.restrictedAircraft.Contains(aircraft.jsonKey) || __instance.restrictedAircraft.Contains(NightjarTemplate.DonorKey)) return;
                if (Encyclopedia.Lookup.TryGetValue(NightjarTemplate.DonorKey, out UnitDefinition donor) && __instance.GetUnitSupply(donor) > 0)
                    __instance.ModifyUnitSupply(aircraft, 1);
            }
            catch (Exception e) { PatchGuard.Report("Nightjar.Supply", e); }
        }
    }
}
