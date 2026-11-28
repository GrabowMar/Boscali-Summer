using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Features.Vanguard.Domain;
using BoscaliSummer.Features.Vanguard.Presentation;
using BoscaliSummer.Features.Vanguard.Runtime;

namespace BoscaliSummer.Features.Vanguard.Patches
{
    [HarmonyPatch(typeof(WeaponManager), nameof(WeaponManager.Fire))]
    internal static class AlexPressPatch
    {
        private static bool Prefix(WeaponManager __instance, Aircraft ___aircraft) =>
            !AlexFire.Press(___aircraft, __instance.currentWeaponStation);
    }

    [HarmonyPatch(typeof(WeaponStation), nameof(WeaponStation.LaunchMount))]
    internal static class AlexLaunchPatch
    {
        private static bool Prefix(WeaponStation __instance, Unit owner) => !AlexFire.Intercept(__instance, owner);
    }

    [HarmonyPatch(typeof(ARHSeeker), nameof(ARHSeeker.Seek))]
    internal static class AlexDeflectArhPatch
    {
        private static void Postfix(Missile ___missile) => AlexDeflect.Apply(___missile);
    }

    [HarmonyPatch(typeof(SARHSeeker), nameof(SARHSeeker.Seek))]
    internal static class AlexDeflectSarhPatch
    {
        private static void Postfix(Missile ___missile) => AlexDeflect.Apply(___missile);
    }

    [HarmonyPatch(typeof(Turret), "FixedUpdate")]
    internal static class AlexSuppressPatch
    {
        private static readonly AccessTools.FieldRef<Turret, Unit> Target = AccessTools.FieldRefAccess<Turret, Unit>("target");
        private static readonly AccessTools.FieldRef<Turret, float> TimeOnTarget = AccessTools.FieldRefAccess<Turret, float>("timeOnTarget");

        private static void Postfix(Turret __instance)
        {
            if (AlexSuppress.Count == 0) return;
            Unit target = Target(__instance);
            if (!AlexSuppress.Applies(target)) return;
            ref float held = ref TimeOnTarget(__instance);
            held = Mathf.Max(0f, held - AlexKite.SuppressRefund(Time.deltaTime));
            AlexSuppress.Touch(target);
        }
    }
}
