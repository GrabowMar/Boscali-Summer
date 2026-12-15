using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace BoscaliSummer.Core.Game
{
    internal static class MissionContentPatches
    {
        internal static readonly Type[] PatchTypes =
        {
            typeof(UnitAllowedPatch), typeof(MountAllowedPatch),
            typeof(LoadHardpointPatch), typeof(SpawnMountsPatch), typeof(HardpointSpawnMountPatch),
            typeof(WeaponPaintGuardPatch)
        };

        private static bool Blocked(string jsonKey) => MissionProfile.BlocksContent(jsonKey);

        [HarmonyPatch(typeof(UnitDefinition), nameof(UnitDefinition.IsAllowed))]
        private static class UnitAllowedPatch
        {
            [HarmonyPostfix]
            private static void Postfix(UnitDefinition __instance, ref bool __result)
            {
                if (__result && Blocked(__instance.jsonKey)) __result = false;
            }
        }

        [HarmonyPatch(typeof(WeaponMount), nameof(WeaponMount.IsAllowed))]
        private static class MountAllowedPatch
        {
            [HarmonyPostfix]
            private static void Postfix(WeaponMount __instance, ref bool __result)
            {
                if (__result && Blocked(__instance.jsonKey)) __result = false;
            }
        }

        [HarmonyPatch(typeof(WeaponManager), "LoadHardpointSet")]
        private static class LoadHardpointPatch
        {
            [HarmonyPrefix]
            private static void Prefix(ref WeaponMount weaponMount)
            {
                if (weaponMount != null && Blocked(weaponMount.jsonKey)) weaponMount = null;
            }
        }

        [HarmonyPatch(typeof(HardpointSet), nameof(HardpointSet.SpawnMounts))]
        private static class SpawnMountsPatch
        {
            [HarmonyPrefix]
            private static bool Prefix(HardpointSet __instance, WeaponMount weaponMount)
            {
                if (weaponMount != null && !Blocked(weaponMount.jsonKey)) return true;
                if (__instance != null) __instance.RemoveMounts();
                return false;
            }
        }

        [HarmonyPatch]
        private static class HardpointSpawnMountPatch
        {
            private static MethodBase TargetMethod() => GameRefs.AircraftRefs.HardpointSpawnMount;
            private static bool Prepare() => TargetMethod() != null;

            [HarmonyPrefix]
            private static bool Prefix(Hardpoint __instance, Aircraft aircraft, WeaponMount weaponMount, ref GameObject __result)
            {
                if (__instance == null || aircraft == null || __instance.transform == null ||
                    __instance.part == null || __instance.part.IsDetached() ||
                    weaponMount == null || weaponMount.prefab == null || aircraft.weaponManager == null)
                {
                    if (__instance != null && (weaponMount == null || weaponMount.prefab == null || __instance.part == null))
                    {
                        string ac = aircraft != null && aircraft.definition != null ? aircraft.definition.jsonKey : "unknown";
                        string mountKey = weaponMount != null ? weaponMount.jsonKey : "null";
                        ModLog.WarnOnce("Core.HardpointSpawnMount." + ac + "." + mountKey,
                            "Skipped invalid hardpoint mount spawn (aircraft=" + ac + ", mount=" + mountKey +
                            ", part=" + (__instance.part != null) + ", prefab=" + (weaponMount != null && weaponMount.prefab != null) + ")");
                    }
                    __result = null;
                    return false;
                }

                if (__instance.BuiltInTurrets == null) __instance.BuiltInTurrets = Array.Empty<Turret>();
                if (__instance.BuiltInWeapons == null) __instance.BuiltInWeapons = Array.Empty<Weapon>();

                if ((weaponMount.radar && weaponMount.prefab.GetComponentInChildren<Radar>(true) == null) ||
                    (weaponMount.countermeasure && weaponMount.prefab.GetComponentInChildren<Countermeasure>(true) == null) ||
                    (weaponMount.turret && weaponMount.prefab.GetComponentInChildren<Turret>(true) == null))
                {
                    string ac = aircraft.definition != null ? aircraft.definition.jsonKey : "unknown";
                    ModLog.WarnOnce("Core.HardpointSpawnMount.MissingComp." + ac + "." + weaponMount.jsonKey,
                        "Skipped mount '" + weaponMount.jsonKey + "' on '" + ac + "': prefab missing expected Radar/Countermeasure/Turret component.");
                    __result = null;
                    return false;
                }

                return true;
            }

            [HarmonyFinalizer]
            private static Exception Finalizer(Exception __exception, Aircraft aircraft, WeaponMount weaponMount)
            {
                if (__exception == null) return null;
                string ac = aircraft != null && aircraft.definition != null ? aircraft.definition.jsonKey : "unknown";
                string mountKey = weaponMount != null ? weaponMount.jsonKey : "null";
                PatchGuard.Report("Core.HardpointSpawnMount." + ac + "." + mountKey, __exception);
                return null;
            }
        }

        // A mount renderer that is gone or has no material throws in UpdateColorables. That aborts OrganizeWeaponStations,
        // so the aircraft flies with no selectable weapons and every weapon cycle throws too. Drop such renderers first.
        [HarmonyPatch(typeof(WeaponManager), nameof(WeaponManager.UpdateColorables))]
        private static class WeaponPaintGuardPatch
        {
            [HarmonyPrefix]
            private static void Prefix(Aircraft ___aircraft, List<Renderer> ___colorables, List<Renderer> ___skinnables)
            {
                try
                {
                    int dropped = Prune(___colorables) + Prune(___skinnables);
                    if (dropped == 0) return;
                    string ac = ___aircraft != null && ___aircraft.definition != null ? ___aircraft.definition.jsonKey : "unknown";
                    ModLog.WarnOnce("Core.WeaponPaintGuard." + ac,
                        "Dropped " + dropped + " weapon mount renderer(s) that were destroyed or had no material from " + ac + "'s livery paint.");
                }
                catch (Exception e)
                {
                    PatchGuard.Report("Core.WeaponPaintGuard", e);
                }
            }

            private static int Prune(List<Renderer> renderers) =>
                renderers == null ? 0 : renderers.RemoveAll(r => r == null || r.sharedMaterial == null);
        }
    }
}
