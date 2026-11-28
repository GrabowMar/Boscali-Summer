using System;
using System.Collections.Generic;
using HarmonyLib;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Features.Vanguard.Presentation;
using BoscaliSummer.Features.Vanguard.Runtime;

namespace BoscaliSummer.Features.Vanguard.Patches
{
    [HarmonyPatch(typeof(WeaponManager), nameof(WeaponManager.RegisterWeapon))]
    internal static class HiddenPodRegisterPatch
    {
        private static bool Prefix(Weapon weapon, WeaponMount weaponMount, Hardpoint hardpoint, Aircraft ___aircraft)
        {
            if (!(weapon is IHiddenPod)) return true;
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
            try { listToFilter?.RemoveAll(RuntimeStores.AiSkips); }
            catch (Exception error) { PatchGuard.Report("Vanguard.AiLoadoutFilter", error); }
        }
    }
}
