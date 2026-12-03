using System;
using System.Collections;
using System.Reflection;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Vanguard.Domain;
using BoscaliSummer.Features.Vanguard.Presentation;
using BoscaliSummer.Features.Vanguard.Runtime;

namespace BoscaliSummer.Features.Vanguard.Patches
{
    [HarmonyPatch]
    internal static class AegisRegisterPatch
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(WeaponManager), nameof(WeaponManager.RegisterWeapon));
        private static bool Prepare() => TargetMethod() != null && AegisCountermeasure.HasNativeRail;

        private static bool Prefix(Weapon weapon, WeaponMount weaponMount, Hardpoint hardpoint, Aircraft ___aircraft)
        {
            if (weapon == null || !(weapon is MountedMissile cell) || !AegisTrigger.IsAegis(cell.info)) return true;
            try
            {
                if (___aircraft == null || hardpoint == null) return true;
                cell.AttachToHardpoint(___aircraft, hardpoint, weaponMount);
                Transform pod = cell.transform.parent != null ? cell.transform.parent : cell.transform;
                if (!pod.TryGetComponent<AegisCountermeasure>(out var cm)) cm = pod.gameObject.AddComponent<AegisCountermeasure>();
                cm.AddCell(cell, ___aircraft, hardpoint);
            }
            catch (Exception error)
            {
                PatchGuard.Report("Vanguard.AegisRegister", error);
                return true;
            }
            return false;
        }
    }

    [HarmonyPatch]
    internal static class AegisCountermeasureOrderPatch
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(CountermeasureManager), nameof(CountermeasureManager.RegisterCountermeasure));
        private static bool Prepare() => TargetMethod() != null;

        private static void Postfix(CountermeasureManager __instance)
        {
            try
            {
                if (!(AircraftReadout.Stations(__instance) is IList stations) || stations.Count <= 1) return;
                MoveAfterStock(stations, AegisIntercept.DisplayName);
                MoveAfterStock(stations, AlexScreenProfile.DisplayName);
            }
            catch (Exception error)
            {
                PatchGuard.Report("Vanguard.AegisCmOrder", error);
            }
        }

        private static void MoveAfterStock(IList stations, string name)
        {
            for (int i = 0; i < stations.Count - 1; i++)
            {
                if (AircraftReadout.StationName(stations[i]) != name) continue;
                object station = stations[i];
                stations.RemoveAt(i);
                stations.Add(station);
                return;
            }
        }
    }

    [HarmonyPatch]
    internal static class AegisCountermeasureRemovalPatch
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(CountermeasureManager), "DeregisterCountermeasure");
        private static bool Prepare() => TargetMethod() != null;

        private static void Postfix(CountermeasureManager __instance, Countermeasure countermeasure)
        {
            if (!(countermeasure is AegisCountermeasure) && !(countermeasure is AlexCountermeasure)) return;
            try
            {
                if (!(AircraftReadout.Stations(__instance) is IList stations) || __instance.activeIndex == byte.MaxValue) return;
                bool selectionRemoved = __instance.activeIndex >= stations.Count;
                if (selectionRemoved)
                    __instance.activeIndex = stations.Count > 0 ? (byte)0 : byte.MaxValue;
                if (selectionRemoved || AircraftReadout.StationName(stations[__instance.activeIndex]) == AegisIntercept.DisplayName ||
                    AircraftReadout.StationName(stations[__instance.activeIndex]) == AlexScreenProfile.DisplayName)
                    AegisCombatHudPatch.RefreshSelection(__instance, requirePod: false);
            }
            catch (Exception error)
            {
                PatchGuard.Report("Vanguard.AegisCmRemoval", error);
            }
        }
    }

    [HarmonyPatch]
    internal static class AegisCountermeasureRearmPatch
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(CountermeasureManager), "Rearm");
        private static bool Prepare() => TargetMethod() != null;

        private static void Postfix(CountermeasureManager __instance)
        {
            try { AegisCombatHudPatch.RefreshSelection(__instance, requirePod: true); }
            catch (Exception error) { PatchGuard.Report("Vanguard.AegisCmRearm", error); }
        }
    }

    [HarmonyPatch]
    internal static class AegisIndicatorPatch
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(CountermeasureIndicator), nameof(CountermeasureIndicator.Refresh));
        private static bool Prepare() => TargetMethod() != null &&
            AccessTools.Field(typeof(CountermeasureIndicator), "aircraft")?.FieldType == typeof(Aircraft) &&
            AccessTools.Field(typeof(CountermeasureIndicator), "counterImage")?.FieldType == typeof(Image) &&
            AccessTools.Field(typeof(CountermeasureIndicator), "counterName")?.FieldType == typeof(Text) &&
            AccessTools.Field(typeof(CountermeasureIndicator), "counterAmmo")?.FieldType == typeof(Text);

        private static bool Prefix(CountermeasureIndicator __instance, Aircraft ___aircraft, Image ___counterImage, Text ___counterName, Text ___counterAmmo)
        {
            try
            {
                if (__instance == null || !PlayerSettings.hudWeapons || ___counterImage == null || ___counterName == null || ___counterAmmo == null) return true;
                Countermeasure active = AircraftReadout.ActiveCountermeasure(___aircraft);
                if (!(active is AegisCountermeasure) && !(active is AlexCountermeasure))
                {
                    if (active != null && (___counterName.text == AegisIntercept.DisplayName ||
                        ___counterName.text == AlexScreenProfile.DisplayName)) ___counterImage.enabled = true;
                    return true;
                }

                int ammo = active is AlexCountermeasure ? AlexService.TotalAmmo(___aircraft) : AegisTrigger.TotalAmmo(___aircraft);
                Color color = ammo > 0 ? Color.green : Color.grey;
                if (!__instance.gameObject.activeSelf) __instance.gameObject.SetActive(true);
                ___counterImage.enabled = active.displayImage != null;
                ___counterImage.sprite = active.displayImage;
                ___counterImage.color = color;
                ___counterName.text = active.displayName;
                ___counterName.color = color;
                ___counterAmmo.text = ammo.ToString();
                ___counterAmmo.color = color;
                return false;
            }
            catch (Exception error)
            {
                PatchGuard.Report("Vanguard.AegisIndicator", error);
                return true;
            }
        }
    }

    [HarmonyPatch]
    internal static class AegisCombatHudPatch
    {
        internal static void RefreshSelection(CountermeasureManager manager, bool requirePod)
        {
            CombatHUD hud = SceneSingleton<CombatHUD>.i;
            Aircraft aircraft = hud != null ? hud.aircraft : null;
            if (aircraft == null || aircraft.disabled || aircraft.countermeasureManager != manager ||
                !GameManager.IsLocalAircraft(aircraft) || (requirePod && !AegisTrigger.HasPods(aircraft))) return;

            Countermeasure active = AircraftReadout.ActiveCountermeasure(aircraft);
            if (active == null) return;
            if (AircraftReadout.Stations(manager) is IList stations && manager.activeIndex < stations.Count &&
                AircraftReadout.StationName(stations[manager.activeIndex]) != active.displayName)
                active.UpdateHUD();
            else manager.UpdateHUD();
        }

        private static MethodBase TargetMethod() => AccessTools.Method(typeof(CombatHUD), nameof(CombatHUD.DisplayCountermeasureAmmo));
        private static bool Prepare() => TargetMethod() != null &&
            AccessTools.Field(typeof(CombatHUD), "countermeasureName")?.FieldType == typeof(TextMeshProUGUI) &&
            AccessTools.Field(typeof(CombatHUD), "countermeasureAmmo")?.FieldType == typeof(TextMeshProUGUI);

        private static void Postfix(TextMeshProUGUI ___countermeasureName, TextMeshProUGUI ___countermeasureAmmo)
        {
            try
            {
                if (___countermeasureName != null && ___countermeasureAmmo != null &&
                    (___countermeasureName.text == AegisIntercept.DisplayName || ___countermeasureName.text == AlexScreenProfile.DisplayName))
                    ___countermeasureAmmo.enabled = true;
            }
            catch (Exception error)
            {
                PatchGuard.Report("Vanguard.AegisCombatHud", error);
            }
        }
    }

    [HarmonyPatch]
    internal static class AegisFinsPatch
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(Missile), "StartMissile");
        private static bool Prepare() => TargetMethod() != null;

        private static void Postfix(Missile __instance)
        {
            if (__instance != null && __instance.definition != null) AegisFins.Attach(__instance);
        }
    }
}
