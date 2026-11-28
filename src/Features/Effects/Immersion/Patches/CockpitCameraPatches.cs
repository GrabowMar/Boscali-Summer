using System;
using System.Reflection;
using HarmonyLib;
using BoscaliSummer.Core;
using BoscaliSummer.Features.Immersion.Runtime;

namespace BoscaliSummer.Features.Immersion.Patches
{
    [HarmonyPatch(typeof(CameraCockpitState), "UpdateState")]
    internal static class CockpitHeadRotationPatch
    {
        private static void Postfix(CameraStateManager cam)
        {
            ImmersionManager manager = ImmersionManager.Live;
            if (manager == null || cam == null || cam.currentState != cam.cockpitState) return;
            manager.ApplyCameraOffset(cam);
        }
    }

    [HarmonyPatch(typeof(CameraCockpitState), "LeaveState")]
    internal static class CockpitHeadResetPatch
    {
        private static void Prefix(CameraStateManager cam)
        {
            ImmersionManager.Live?.RemoveCameraOffset();
        }
    }

    [HarmonyPatch(typeof(Gun), "SpawnBullet")]
    internal static class GunShotShakePatch
    {
        private static void Postfix(Gun __instance)
        {
            if (ImmersionManager.IsCockpitActive && ReferenceEquals(__instance.attachedUnit, ImmersionManager.FollowingUnit))
            {
                ImmersionManager.OnGunShot(__instance);
            }
        }
    }

    [HarmonyPatch]
    internal static class PlayerHitPatch
    {
        private static MethodBase target;
        private static bool resolved;

        private static MethodBase TargetMethod()
        {
            if (resolved) return target;
            resolved = true;
            foreach (MethodInfo method in AccessTools.GetDeclaredMethods(typeof(Aircraft)))
                if (method.Name.StartsWith("UserCode_RpcDamage_", StringComparison.Ordinal)) { target = method; break; }
            if (target == null) Plugin.Logger?.LogWarning("[Immersion] Aircraft.UserCode_RpcDamage_* not found; pilot stress ignores hits.");
            return target;
        }

        private static bool Prepare() => TargetMethod() != null;

        private static void Postfix(Aircraft __instance, DamageInfo __1)
        {
            if (ImmersionManager.IsCockpitActive && ReferenceEquals(__instance, ImmersionManager.FollowingUnit))
            {
                float pierce = __1.pierceDamage.Decompress(), blast = __1.blastDamage.Decompress();
                BoscaliSummer.Core.Game.VisorEvents.Hit(pierce, blast);
                ImmersionManager.Live?.OnPlayerHit(pierce, blast);
            }
        }
    }
}
