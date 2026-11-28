using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace BoscaliSummer.Features.Skylark
{
    internal static class SkylarkHangars
    {
        private static readonly HashSet<string> CompatibleAircraft = new HashSet<string>(StringComparer.Ordinal)
        {
            "AttackHelo1", "UtilityHelo1"
        };

        internal static void Include(Hangar hangar)
        {
            AircraftDefinition skylark = SkylarkTemplate.Definition;
            if (hangar == null || skylark == null) return;
            var aircraft = SkylarkTemplate.Get<AircraftDefinition[]>(hangar, "availableAircraft");
            if (aircraft == null || aircraft.Contains(skylark) || !aircraft.Any(IsCompatible)) return;
            var expanded = new AircraftDefinition[aircraft.Length + 1];
            Array.Copy(aircraft, expanded, aircraft.Length);
            expanded[aircraft.Length] = skylark;

            SkylarkTemplate.Set(hangar, "availableAircraft", expanded);
        }

        private static bool IsCompatible(AircraftDefinition definition) =>
            definition != null && CompatibleAircraft.Contains(definition.jsonKey);
    }

    [HarmonyPatch]
    internal static class SkylarkHangarAvailabilityPatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(Hangar), nameof(Hangar.GetAvailableAircraft));
            yield return AccessTools.Method(typeof(Hangar), nameof(Hangar.CanSpawnAircraft));
        }

        private static void Prefix(Hangar __instance) => SkylarkHangars.Include(__instance);
    }
}
