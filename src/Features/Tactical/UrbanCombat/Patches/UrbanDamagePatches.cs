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
            if (__instance == null) return;
            ZoneGarrisonManager.NoteShellDamage(__instance);
        }
    }

    [HarmonyPatch]
    internal static class StrongpointDamagePatch
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(MapBuilding), "TakeDamage");
        private static bool Prepare() => TargetMethod() != null && GameAccess.MapBuildingHitPointsAvailable;

        private static bool Prefix(MapBuilding __instance)
        {
            if (ZoneGarrisonManager.SelfDamage || !GameAccess.IsServer()) return true;
            try
            {
                if (__instance == null || !ZoneGarrisonManager.MightBeStrongpointHit(__instance)) return true;
                return ZoneGarrisonManager.ApplyShellHit(__instance);
            }
            catch (Exception e)
            {
                PatchGuard.Report("Garrisons.StrongpointDamage", e);
                return true;
            }
        }
    }

    [HarmonyPatch]
    internal static class ShellShockwavePatch
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(MapBuilding), "TakeShockwave");
        private static bool Prepare() => TargetMethod() != null;

        private static void Prefix(MapBuilding __instance, UnityEngine.Vector3 origin, float blastPower)
        {
            if (GameAccess.IsServer()) ZoneGarrisonManager.NoteShockwave(__instance, origin, blastPower);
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
            AccessTools.Method(typeof(MapBuildingSet), "UserCode_CmdDestroyBuilding_1002795805");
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
