using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;

namespace BoscaliSummer.Features.Vanguard.Runtime
{
    [HarmonyPatch(typeof(Lightning), "Update")]
    internal static class Sa74LightningPatch
    {
        private static bool Prefix(Light ___flashLight)
        {
            if (!NuclearAftermath.Active) return true;
            if (___flashLight != null && ___flashLight.enabled) ___flashLight.enabled = false;
            return false;
        }
    }
}
