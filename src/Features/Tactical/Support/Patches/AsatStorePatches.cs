using System;
using System.Reflection;
using HarmonyLib;
using NuclearOption.Networking;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Features.Support.Runtime;

namespace BoscaliSummer.Features.Support.Patches
{
    [HarmonyPatch]
    internal static class AsatStorePatches
    {
        private static MethodBase TargetMethod() =>
            AccessTools.Method(typeof(NetworkManagerNuclearOption), "RegisterPrefabs");

        private static bool Prepare() => TargetMethod() != null;

        private static void Postfix()
        {
            try { AsatAirStore.EnsureRegistered(); }
            catch (Exception e) { PatchGuard.Report("Support.AsatRegisterPrefabs", e); }
        }
    }
}
