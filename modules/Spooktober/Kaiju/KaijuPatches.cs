using System;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Modules.Spooktober.Kaiju.Runtime;
using HarmonyLib;
using NuclearOption.Networking;

namespace BoscaliSummer.Modules.Spooktober.Kaiju
{
    [HarmonyPatch(typeof(NetworkManagerNuclearOption), "RegisterPrefabs")]
    internal static class KaijuPrefabPatch
    {
        private static void Postfix()
        {
            try { KaijuAssets.EnsureRegistered(force: true); }
            catch (Exception e) { PatchGuard.Report("Kaiju.RegisterPrefabs", e); }
        }
    }

    [HarmonyPatch(typeof(UnitPart), nameof(UnitPart.TakeDamage))]
    internal static class KaijuSelfDamagePatch
    {
        private static bool Prefix(UnitPart __instance, PersistentID dealerID) => !KaijuBody.IsSelfHit(__instance.parentUnit, dealerID);
    }
}
