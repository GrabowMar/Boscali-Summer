using System.Reflection;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;

namespace BoscaliSummer.Features.Vanguard.Runtime
{
    [HarmonyPatch(typeof(Lightning), "Update")]
    internal static class Sa74LightningPatch
    {
        private static readonly FieldInfo Flash = AccessTools.Field(typeof(Lightning), "flashLight");

        private static bool Prefix(Lightning __instance)
        {
            if (!NuclearAftermath.Active) return true;
            if (Flash?.GetValue(__instance) is Light flash && flash.enabled) flash.enabled = false;
            return false;
        }
    }
}
