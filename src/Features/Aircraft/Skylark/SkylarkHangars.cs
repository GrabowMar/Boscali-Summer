using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using BoscaliSummer.Core.Diagnostics;

namespace BoscaliSummer.Features.Skylark
{
    internal static class SkylarkHangars
    {
        private const string ReferenceKey = "AttackHelo1";

        internal static void Include(Hangar hangar)
        {
            AircraftDefinition skylark = SkylarkTemplate.Definition;
            if (hangar == null || skylark == null) return;
            var aircraft = hangar.availableAircraft;
            if (aircraft == null || aircraft.Contains(skylark) || !aircraft.Any(IsCompatible)) return;
            var expanded = new AircraftDefinition[aircraft.Length + 1];
            Array.Copy(aircraft, expanded, aircraft.Length);
            expanded[aircraft.Length] = skylark;

            hangar.availableAircraft = expanded;
        }

        internal static void MatchSupply(FactionHQ hq)
        {
            AircraftDefinition skylark = SkylarkTemplate.Definition;
            if (hq == null || skylark == null || Encyclopedia.Lookup == null) return;
            if (hq.AircraftSupply.ContainsKey(skylark)) return;
            if (!Encyclopedia.Lookup.TryGetValue(ReferenceKey, out UnitDefinition donor) || donor is not AircraftDefinition reference) return;
            int count = hq.GetUnitSupply(reference);
            if (count > 0) hq.ModifyUnitSupply(skylark, count);
        }

        private static bool IsCompatible(AircraftDefinition definition) =>
            definition != null && string.Equals(definition.jsonKey, ReferenceKey, StringComparison.Ordinal);
    }

    [HarmonyPatch]
    internal static class SkylarkHangarAvailabilityPatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(Hangar), nameof(Hangar.GetAvailableAircraft));
            yield return AccessTools.Method(typeof(Hangar), nameof(Hangar.CanSpawnAircraft));
        }

        private static bool Prepare() => TargetMethods().All(m => m != null);

        private static void Prefix(Hangar __instance)
        {
            try { SkylarkHangars.Include(__instance); }
            catch (Exception error) { PatchGuard.Report(nameof(SkylarkHangarAvailabilityPatch), error); }
        }
    }

    [HarmonyPatch]
    internal static class SkylarkSupplyPatch
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(FactionHQ), "OnMissionLoad");
        private static bool Prepare() => TargetMethod() != null;
        private static void Postfix(FactionHQ __instance)
        {
            try { SkylarkHangars.MatchSupply(__instance); }
            catch (Exception error) { PatchGuard.Report(nameof(SkylarkSupplyPatch), error); }
        }
    }
}
