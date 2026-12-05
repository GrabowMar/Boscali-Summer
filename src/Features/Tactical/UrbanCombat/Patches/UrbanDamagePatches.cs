using System;
using System.Reflection;
using HarmonyLib;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.UrbanCombat.Runtime;

namespace BoscaliSummer.Features.UrbanCombat.Patches
{
    [HarmonyPatch]
    internal static class ShellDamagePatch
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(MapBuilding), "TakeDamage");
        private static bool Prepare() => TargetMethod() != null && GameAccess.MapBuildingHitPointsAvailable;

        private static void Postfix(MapBuilding __instance)
        {
            if (__instance == null || !GameAccess.IsServer()) return;
            ZoneGarrisonManager.NoteShellDamage(__instance);
        }
    }

    [HarmonyPatch]
    internal static class StrongpointClientGuardPatch
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(MapBuilding), "TakeDamage");
        private static bool Prepare() => TargetMethod() != null;

        private static bool Prefix(MapBuilding __instance)
        {
            if (GameAccess.IsServer()) return true;
            try
            {
                return !(__instance != null && NestRegistry.IsStrongpointShell(__instance));
            }
            catch (Exception e)
            {
                PatchGuard.Report("Garrisons.StrongpointClientGuard", e);
                return true;
            }
        }
    }

    [HarmonyPatch]
    internal static class DestroyCommandGuardPatch
    {
        private static MethodBase TargetMethod() =>
            NativeRpc.Find(typeof(MapBuildingSet), "UserCode_CmdDestroyBuilding_");
        private static bool Prepare() =>
            TargetMethod() != null && GameAccess.MapBuildingSetBuildingsAvailable;

        private static bool Prefix(MapBuildingSet __instance, int index)
        {
            try
            {
                if (__instance != null &&
                    GameAccess.TryGetMapBuilding(__instance, index, out MapBuilding building) &&
                    GarrisonOccupancy.IsOccupied(building.gameObject))
                    return false;
                return true;
            }
            catch (Exception e)
            {
                PatchGuard.Report("Garrisons.DestroyCommandGuard", e);
                return true;
            }
        }
    }

    [HarmonyPatch]
    internal static class ShellDestructPatch
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(MapBuilding), "Destruct");
        private static bool Prepare() => TargetMethod() != null;

        private static void Postfix(MapBuilding __instance)
        {
            if (__instance == null) return;
            ZoneGarrisonManager.NoteShellDestroyed(__instance);
        }
    }
}
