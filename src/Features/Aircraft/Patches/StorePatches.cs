using System.Collections.Generic;
using System.Collections;
using System.Reflection;
using System;
using UnityEngine.UI;
using UnityEngine;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using BoscaliSummer.Features.Airframes.Runtime;
using HarmonyLib;
using Mirage;
using NuclearOption.Networking;
using NuclearOption.PhysicalHUD;
using NuclearOption.SavedMission;
using TMPro;

namespace BoscaliSummer.Features.Airframes.Patches;

[HarmonyPatch]
internal static class AegisRegisterPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.WeaponManagerRegisterWeapon;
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
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.CountermeasureManagerRegister;
    private static bool Prepare() => TargetMethod() != null;

    private static void Postfix(CountermeasureManager __instance)
    {
        try
        {
            if (!(AircraftReadout.Stations(__instance) is IList stations) || stations.Count <= 1) return;
            MoveAfterStock(stations, AegisIntercept.DisplayName);
            MoveAfterStock(stations, AlexScreenProfile.DisplayName);
            MoveAfterStock(stations, VeilProfile.DisplayName);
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
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.CountermeasureManagerDeregister;
    private static bool Prepare() => TargetMethod() != null;

    private static void Postfix(CountermeasureManager __instance, Countermeasure countermeasure)
    {
        if (!(countermeasure is AegisCountermeasure) && !(countermeasure is AlexCountermeasure) && !(countermeasure is VeilCountermeasure)) return;
        try
        {
            if (!(AircraftReadout.Stations(__instance) is IList stations) || !(__instance.activeIndex is byte active)) return;
            bool selectionRemoved = active >= stations.Count;
            if (selectionRemoved)
                __instance.activeIndex = stations.Count > 0 ? (byte)0 : null;
            if (selectionRemoved || AircraftReadout.StationName(stations[active]) == AegisIntercept.DisplayName ||
                AircraftReadout.StationName(stations[active]) == AlexScreenProfile.DisplayName ||
                AircraftReadout.StationName(stations[active]) == VeilProfile.DisplayName)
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
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.CountermeasureManagerRearm;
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
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.CountermeasureIndicatorRefresh;
    private static bool Prepare() => TargetMethod() != null &&
        GameRefs.AircraftRefs.CountermeasureIndicatorAircraft?.FieldType == typeof(Aircraft) &&
        GameRefs.AircraftRefs.CountermeasureIndicatorCounterImage?.FieldType == typeof(Image) &&
        GameRefs.AircraftRefs.CountermeasureIndicatorCounterName?.FieldType == typeof(Text) &&
        GameRefs.AircraftRefs.CountermeasureIndicatorCounterAmmo?.FieldType == typeof(Text);

    private static bool Prefix(CountermeasureIndicator __instance, Aircraft ___aircraft, Image ___counterImage, Text ___counterName, Text ___counterAmmo)
    {
        try
        {
            if (__instance == null || PlayerSettings.hudWeapons != 1 || ___counterImage == null || ___counterName == null || ___counterAmmo == null) return true;
            Countermeasure active = AircraftReadout.ActiveCountermeasure(___aircraft);
            if (!Read(___aircraft, active, out string label, out string amount, out Color color))
            {
                if (active != null && (___counterName.text == AegisIntercept.DisplayName ||
                    ___counterName.text == AlexScreenProfile.DisplayName ||
                    ___counterName.text == VeilProfile.DisplayName)) ___counterImage.enabled = true;
                return true;
            }

            if (!__instance.gameObject.activeSelf) __instance.gameObject.SetActive(true);
            ___counterImage.enabled = active.displayImage != null;
            ___counterImage.sprite = active.displayImage;
            ___counterImage.color = color;
            ___counterName.text = label;
            ___counterName.color = color;
            ___counterAmmo.text = amount;
            ___counterAmmo.color = color;
            return false;
        }
        catch (Exception error)
        {
            PatchGuard.Report("Vanguard.AegisIndicator", error);
            return true;
        }
    }

    /// <summary>What the mod's own countermeasures show. The game calls everything but flares a jammer and shows the battery.</summary>
    internal static bool Read(Aircraft aircraft, Countermeasure active, out string label, out string amount, out Color color)
    {
        label = amount = null;
        color = Color.green;
        if (active is ICountermeasureActivity system)
        {
            PowerSupply supply = aircraft.GetPowerSupply();
            float charge = supply != null ? Mathf.Clamp01(supply.GetCharge()) : 0f;
            label = active.displayName + (system.Engaged ? " ON" : " OFF");
            amount = Mathf.RoundToInt(charge * 100f) + "%";
            if (charge < .01f) color = Color.red;
            return true;
        }
        int ammo;
        if (active is AlexCountermeasure) ammo = AlexService.TotalAmmo(aircraft);
        else if (active is VeilCountermeasure) ammo = VeilPodService.TotalAmmo(aircraft);
        else if (active is AegisCountermeasure) ammo = AegisTrigger.TotalAmmo(aircraft);
        else if (active is ChaffEjector) ammo = active.ammo;
        else return false;
        label = active.displayName;
        amount = ammo.ToString();
        if (ammo <= 0) color = Color.grey;
        return true;
    }
}

[HarmonyPatch(typeof(PhysicalCounterMeasureIndicator), nameof(PhysicalCounterMeasureIndicator.Refresh))]
internal static class Countermeasure3dPatch
{
    private static void Postfix(Aircraft ___aircraft, MeshRenderer ___counterImage, TextMeshPro ___counterName, TextMeshPro ___counterAmmo)
    {
        try
        {
            if (___counterName == null || !___counterName.enabled || ___counterAmmo == null ||
                !AegisIndicatorPatch.Read(___aircraft, AircraftReadout.ActiveCountermeasure(___aircraft), out string label, out string amount, out Color color)) return;
            ___counterName.text = label;
            ___counterName.color = color;
            ___counterAmmo.text = amount;
            ___counterAmmo.color = color;
            if (___counterImage != null) ___counterImage.SetColor(PhysicalHUDApp.BaseColorId, color);
        }
        catch (Exception error) { PatchGuard.Report("Vanguard.Countermeasure3d", error); }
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
            !GameManager.IsLocalAircraft(aircraft) || (requirePod && !AegisTrigger.HasPods(aircraft) && !VeilPodService.HasPods(aircraft))) return;

        Countermeasure active = AircraftReadout.ActiveCountermeasure(aircraft);
        if (active == null) return;
        if (AircraftReadout.Stations(manager) is IList stations && manager.activeIndex is byte index && index < stations.Count &&
            AircraftReadout.StationName(stations[index]) != active.displayName)
            active.UpdateHUD();
        else manager.UpdateHUD();
    }

    private static MethodBase TargetMethod() => GameRefs.UiRefs.CombatHudDisplayCountermeasureAmmo;
    private static bool Prepare() => TargetMethod() != null &&
        GameRefs.UiRefs.CombatHudCountermeasureName?.FieldType == typeof(TextMeshProUGUI) &&
        GameRefs.UiRefs.CombatHudCountermeasureAmmo?.FieldType == typeof(TextMeshProUGUI);

    private static void Postfix(TextMeshProUGUI ___countermeasureName, TextMeshProUGUI ___countermeasureAmmo)
    {
        try
        {
            if (___countermeasureName != null && ___countermeasureAmmo != null &&
                (___countermeasureName.text == AegisIntercept.DisplayName ||
                 ___countermeasureName.text == AlexScreenProfile.DisplayName ||
                 ___countermeasureName.text == VeilProfile.DisplayName))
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
    private static MethodBase TargetMethod() => GameRefs.NativeCore.MissileStartMissile;
    private static bool Prepare() => TargetMethod() != null;

    private static void Postfix(Missile __instance)
    {
        if (MissionProfile.AllowsModule("vanguard") && __instance != null && __instance.definition != null) AegisFins.Attach(__instance);
    }
}

[HarmonyPatch]
internal static class AlexRegisterPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.WeaponManagerRegisterWeapon;
    private static bool Prepare() => TargetMethod() != null && AegisCountermeasure.HasNativeRail;

    private static bool Prefix(Weapon weapon, WeaponMount weaponMount, Hardpoint hardpoint, Aircraft ___aircraft)
    {
        if (weaponMount == null || weaponMount.jsonKey != AlexScreenProfile.MountKey || !(weapon is MountedMissile cell) ||
            cell == null || ___aircraft == null || hardpoint == null) return true;
        try
        {
            cell.AttachToHardpoint(___aircraft, hardpoint, weaponMount);
            var pod = cell.transform.parent != null ? cell.transform.parent : cell.transform;
            if (!pod.TryGetComponent(out AlexCountermeasure countermeasure))
                countermeasure = pod.gameObject.AddComponent<AlexCountermeasure>();
            countermeasure.AddCell(cell, ___aircraft, hardpoint);
            return false;
        }
        catch (System.Exception error)
        {
            PatchGuard.Report("Vanguard.AlexRegister", error);
            return true;
        }
    }
}

[HarmonyPatch(typeof(WeaponManager), nameof(WeaponManager.RegisterWeapon))]
internal static class HiddenPodRegisterPatch
{
    private static bool Prefix(Weapon weapon, WeaponMount weaponMount, Hardpoint hardpoint, Aircraft ___aircraft)
    {
        if (!(weapon is StormcellUnit)) return true;
        try
        {
            if (___aircraft != null && hardpoint != null) weapon.AttachToHardpoint(___aircraft, hardpoint, weaponMount);
        }
        catch (Exception error) { PatchGuard.Report("Vanguard.HiddenPodRegister", error); }
        return false;
    }
}

[HarmonyPatch(typeof(WeaponChecker), nameof(WeaponChecker.PreferNukesFilter))]
internal static class AiLoadoutFilterPatch
{
    private static void Postfix(List<WeaponMount> listToFilter)
    {
        if (!MissionProfile.AllowsModule("vanguard")) return;
        try { listToFilter?.RemoveAll(RuntimeStores.AiSkips); }
        catch (Exception error) { PatchGuard.Report("Vanguard.AiLoadoutFilter", error); }
    }
}

[HarmonyPatch(typeof(NetworkManagerNuclearOption), "RegisterPrefabs")]
internal static class StorePrefabsPatch
{
    private static void Postfix()
    {
        try { MantaStore.EnsureRegistered(true); }
        catch (Exception error) { PatchGuard.Report("Vanguard.MantaPrefabs", error); }
        try { Sa74Store.EnsureRegistered(true); }
        catch (Exception error) { PatchGuard.Report("Vanguard.Sa74Prefabs", error); }
        try { ApogeeStore.EnsureRegistered(true); }
        catch (Exception error) { PatchGuard.Report("Vanguard.ApogeePrefabs", error); }
        try { Vanguard2EwWiring.EnsurePrefabs(true); }
        catch (Exception error) { PatchGuard.Report("Vanguard.V2EwPrefabs", error); }
        try { Vanguard2OrdnanceWiring.EnsurePrefabs(true); }
        catch (Exception error) { PatchGuard.Report("Vanguard.V2OrdnancePrefabs", error); }
        try { Vanguard2GroundWiring.EnsurePrefabs(true); }
        catch (Exception error) { PatchGuard.Report("Vanguard.V2GroundPrefabs", error); }
    }
}

[HarmonyPatch(typeof(HardpointSet), nameof(HardpointSet.BlockedByOtherHardpoint))]
internal static class StoreBlockedPatch
{
    private static void Postfix(HardpointSet __instance, Loadout loadout, ref bool __result)
    {
        if (__result || !MissionProfile.AllowsModule("vanguard")) return;
        try { __result = Sa74Store.Blocks(__instance, loadout); }
        catch (Exception error) { PatchGuard.Report("Vanguard.Sa74Blocked", error); }
        if (__result) return;
        try { __result = Vanguard2OrdnanceWiring.Blocks(__instance, loadout); }
        catch (Exception error) { PatchGuard.Report("Vanguard.V2OrdnanceBlocked", error); }
        if (__result) return;
        try { __result = Vanguard2GroundWiring.Blocks(__instance, loadout); }
        catch (Exception error) { PatchGuard.Report("Vanguard.V2GroundBlocked", error); }
        if (__result) return;
        try { __result = StationFitGate.Blocks(__instance, loadout); }
        catch (Exception error) { PatchGuard.Report("Vanguard.RackSpacing", error); }
    }
}

[HarmonyPatch(typeof(WeaponManager), nameof(WeaponManager.SelectAIAircraftWeapons))]
internal static class AiLoadoutBlockPatch
{
    private static void Postfix(WeaponManager __instance, Loadout __result)
    {
        if (!MissionProfile.AllowsModule("vanguard")) return;
        try { StationFitGate.DropBlocked(__instance.hardpointSets, __result); }
        catch (Exception error) { PatchGuard.Report("Vanguard.AiLoadoutBlock", error); }
    }
}
