using System;
using System.Reflection;
using BoscaliSummer.Core.Diagnostics;
using HarmonyLib;
using UnityEngine;

namespace BoscaliSummer.Fire
{
    [HarmonyPatch(typeof(BulletSim.Bullet), "TrajectoryTrace")]
    internal static class BulletImpactPatch
    {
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
                    ImpactFireManager.Instance?.SubmitImpact(
                        ___position, false, salt);

                    BuildingHitLedger.Instance?.SubmitGunHit(___position);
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
            AccessTools.Method(typeof(Missile), "UserCode_RpcDetonate_897349600");

        private static bool Prepare() => TargetMethod() != null;

        private static void Prefix(
            Unit relativeUnit,
            Vector3 pos,
            bool armed,
            float ___blastYield)
        {
            if (!armed) return;

            try
            {
                Vector3 world = relativeUnit != null
                    ? relativeUnit.transform.TransformPoint(pos)
                    : pos + Datum.origin.position;
                GlobalPosition worldPosition = world.ToGlobalPosition();
                ImpactFireManager.Instance?.SubmitImpact(
                    worldPosition, true, Mathf.RoundToInt(___blastYield));

                ImpactScorchManager.Instance?.SubmitExplosion(worldPosition, ___blastYield);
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
        private static void Postfix(GroundVehicle __instance, bool oldState, bool newState)
        {
            try
            {
                if (!oldState && newState && __instance != null)
                {
                    GlobalPosition at = __instance.transform.position.ToGlobalPosition();
                    int id = __instance.GetInstanceID();
                    ImpactFireManager.Instance?.SubmitVehicleExplosion(at, id);
                }
            }
            catch (Exception e)
            {
                PatchGuard.Report("Fire.GroundVehicleDestruction", e);
            }
        }
    }
}
