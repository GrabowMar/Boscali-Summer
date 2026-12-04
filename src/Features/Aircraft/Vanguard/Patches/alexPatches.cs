using System.Reflection;
using HarmonyLib;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Features.Vanguard.Domain;
using BoscaliSummer.Features.Vanguard.Runtime;

namespace BoscaliSummer.Features.Vanguard.Patches
{
    [HarmonyPatch]
    internal static class AlexRegisterPatch
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(WeaponManager), nameof(WeaponManager.RegisterWeapon));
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
}
