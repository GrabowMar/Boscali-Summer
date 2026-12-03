using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Features.FireAndDestruction.Runtime;
using BoscaliSummer.Core.Game;

namespace BoscaliSummer.Features.FireAndDestruction.Patches
{
    [HarmonyPatch(typeof(BulletSim.Bullet), "TrajectoryTrace")]
    internal static class BulletImpactPatch
    {
        private static bool Prepare() => AccessTools.Method(typeof(BulletSim.Bullet), "TrajectoryTrace") != null;

        private static void Prefix(bool ___impacted, out bool __state) => __state = ___impacted;

        private static void Postfix(
            bool __state,
            bool ___impacted,
            GlobalPosition ___position,
            WeaponInfo info,
            bool visualOnly)
        {
            try
            {
                if (!__state && ___impacted && info != null && !visualOnly)
                {
                    int salt = Mathf.RoundToInt(info.muzzleVelocity) ^ Mathf.RoundToInt(info.pierceDamage * 0.1f);
                    if (ImpactFireManager.Instance != null) ImpactFireManager.Instance.SubmitImpact(
                        ___position, false, salt);
                }
            }
            catch (Exception e)
            {
                PatchGuard.Report("Fire.BulletImpact", e);
            }
        }
    }

    [HarmonyPatch]
    internal static class MissileImpactPatch
    {
        private static MethodBase TargetMethod() =>
            NativeRpc.Find(typeof(Missile), "UserCode_RpcDetonate_");

        private static bool Prepare() => TargetMethod() != null;

        private static void Prefix(
            Missile __instance,
            Unit relativeUnit,
            Vector3 pos,
            bool armed,
            float ___blastYield)
        {
            if (!armed) return;
            if (__instance != null && __instance.UniqueName != null &&
                __instance.UniqueName.StartsWith("BoscaliSummer:Support:", StringComparison.Ordinal)) return;

            try
            {
                Vector3 world;
                if (relativeUnit != null) world = relativeUnit.transform.TransformPoint(pos);
                else if (Datum.origin != null) world = pos + Datum.origin.position;
                else return;
                GlobalPosition worldPosition = world.ToGlobalPosition();
                if (ImpactFireManager.Instance != null) ImpactFireManager.Instance.SubmitImpact(
                    worldPosition, true, Mathf.RoundToInt(___blastYield));
            }
            catch (Exception e)
            {
                PatchGuard.Report("Fire.MissileImpact", e);
            }
        }
    }

    [HarmonyPatch(typeof(GroundVehicle), nameof(GroundVehicle.UnitDisabled))]
    internal static class GroundVehicleDestructionPatch
    {
        private static bool Prepare() => AccessTools.Method(typeof(GroundVehicle), nameof(GroundVehicle.UnitDisabled)) != null;

        private static void Postfix(GroundVehicle __instance, bool oldState, bool newState)
        {
            try
            {
                if (!oldState && newState && __instance != null)
                {
                    GlobalPosition at = __instance.transform.position.ToGlobalPosition();
                    int id = __instance.GetInstanceID();
                    if (ImpactFireManager.Instance != null) ImpactFireManager.Instance.SubmitVehicleExplosion(at, id);
                }
            }
            catch (Exception e)
            {
                PatchGuard.Report("Fire.GroundVehicleDestruction", e);
            }
        }
    }
}
