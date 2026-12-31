using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Cockpit.Domain;
using HarmonyLib;

#pragma warning disable IDE0051

namespace BoscaliSummer.Features.Cockpit.Patches;

/// <summary>Next and previous weapon pass over what is empty, for the pilot at this screen only.</summary>
internal static class SkipEmpty
{
    internal static ConfigEntry<bool> Setting;

    // The game always goes one station on, so it is put on the one just before the station it should reach.
    internal static void Prepare(WeaponManager manager, int step)
    {
        try
        {
            if (Setting == null || !Setting.Value || manager.currentWeaponStation == null) return;
            if (!GameManager.GetLocalAircraft(out Aircraft own) || own == null || own.weaponManager != manager) return;
            List<WeaponStation> all = own.weaponStations;
            int from = all.IndexOf(manager.currentWeaponStation);
            if (all.Count < 2 || all.Count > 64 || from < 0) return;
            Span<bool> spent = stackalloc bool[all.Count];
            for (int i = 0; i < all.Count; i++)
            {
                CargoStationRead.ReadAmmo(all[i], out int ammo, out int max);
                spent[i] = all[i] != null && !all[i].Reloading && StoresMath.Empty(ammo, max);
            }
            int before = (StoresMath.Next(spent, from, step) - step + all.Count) % all.Count;
            if (all[before] != null) manager.currentWeaponStation = all[before];
        }
        catch (Exception e)
        {
            PatchGuard.Report("Qol.SkipEmpty", e);
        }
    }
}

[HarmonyPatch(typeof(WeaponManager), nameof(WeaponManager.NextWeaponStation))]
internal static class SkipEmptyNextPatch
{
    [HarmonyPrefix]
    private static void Prefix(WeaponManager __instance) => SkipEmpty.Prepare(__instance, 1);
}

[HarmonyPatch(typeof(WeaponManager), nameof(WeaponManager.PreviousWeaponStation))]
internal static class SkipEmptyPreviousPatch
{
    [HarmonyPrefix]
    private static void Prefix(WeaponManager __instance) => SkipEmpty.Prepare(__instance, -1);
}
