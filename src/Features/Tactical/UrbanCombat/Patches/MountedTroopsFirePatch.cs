using System.Reflection;
using HarmonyLib;
using BoscaliSummer.Features.UrbanCombat.Runtime;

namespace BoscaliSummer.Features.UrbanCombat.Patches
{
    [HarmonyPatch(typeof(MountedTroops), nameof(MountedTroops.Fire))]
    internal static class MountedTroopsFirePatch
    {
        private static bool Prepare() => AccessTools.Method(typeof(MountedTroops), nameof(MountedTroops.Fire)) != null;

        private static void Postfix(MountedTroops __instance, bool __runOriginal, Unit owner, Unit target, WeaponStation weaponStation, GlobalPosition aimpoint)
        {
            if (!__runOriginal) return;
            AirAssaultController controller = AirAssaultController.Instance;
            if (__instance == null || controller == null) return;
            Aircraft aircraft = owner as Aircraft;
            if (aircraft == null) aircraft = __instance.GetComponentInParent<Aircraft>();
            if (aircraft != null)
                controller.DeployFromWeaponStation(aircraft, __instance, weaponStation, target, aimpoint);
        }
    }
}
