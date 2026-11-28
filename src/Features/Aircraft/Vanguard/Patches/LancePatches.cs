using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Vanguard.Domain;
using BoscaliSummer.Features.Vanguard.Presentation;
using BoscaliSummer.Features.Vanguard.Runtime;

namespace BoscaliSummer.Features.Vanguard.Patches
{
    [HarmonyPatch(typeof(Gun), nameof(Gun.AttachToHardpoint))]
    internal static class LanceAttachPatch
    {
        private static void Postfix(Gun __instance, Aircraft aircraft)
        {
            if (__instance == null || aircraft == null || __instance.info == null || !__instance.info.name.Contains(VanguardKeys.LanceInfo)) return;
            LanceService.Register(__instance, aircraft);
        }
    }

    [HarmonyPatch(typeof(Gun), nameof(Gun.RemoteSingleFire))]
    internal static class LanceRemoteShotPatch
    {
        private const float FreshSeconds = 1.5f, DefaultPower = 0.6f, ReplayGuard = 0.15f;

        private static bool Prefix(Gun __instance, out LancePod __state)
        {
            __state = null;
            if (!LanceService.Pods.TryGetValue(__instance, out LancePod pod) || pod.Owner || !LanceAccess.Ensure()) return true;

            if (Time.time - pod.ShotAt < ReplayGuard) return false;
            __state = pod;
            LanceAccess.SetTracerSize(__instance, LanceCapacitor.Tracer(PowerOf(pod)));
            return true;
        }

        private static void Postfix(LancePod __state)
        {
            if (__state == null) return;
            float power = PowerOf(__state);
            __state.ShotAt = Time.time;
            __state.LastPower = power;
            __state.RemoteCharge = 0f;
            if (__state.View != null) __state.View.PlayShot(power);
        }

        private static float PowerOf(LancePod pod) => Time.time - pod.FxAt <= FreshSeconds ? pod.FxPower : DefaultPower;
    }

    [HarmonyPatch(typeof(DamageEffects), nameof(DamageEffects.ArmorPenetrate))]
    internal static class LanceArmorPenetratePatch
    {
        private static bool Prefix(Vector3 position, Vector3 velocity, float muzzleVelocity, float pierceDamage, float blastDamage, PersistentID dealerID)
        {
            if (!LanceCapacitor.IsSignature(pierceDamage, muzzleVelocity, blastDamage) || !GameAccess.IsServer()) return true;
            LanceServer.Resolve(position, velocity, dealerID);
            return false;
        }
    }

    [HarmonyPatch(typeof(TurbineEngine), nameof(TurbineEngine.Throttle))]
    internal static class LanceTurbineThrottlePatch
    {
        private static void Postfix(TurbineEngine __instance)
        {
            float factor = LanceEngineDraw.ThrottleFactor(__instance);
            if (factor < 1f) __instance.throttle *= factor;
        }
    }
}
