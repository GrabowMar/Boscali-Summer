using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;

namespace BoscaliSummer.Features.Effects.Buildings
{
    [HarmonyPatch]
    internal static class BulletHitMarkPatch
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(BulletSim.Bullet), "TrajectoryTrace");
        private static bool Prepare() => TargetMethod() != null;

        private static void Prefix(bool ___impacted, out bool __state) => __state = ___impacted;

        private static void Postfix(bool __state, bool ___impacted, GlobalPosition ___position, WeaponInfo info)
        {
            try
            {
                if (!__state && ___impacted && info != null && BuildingDamage.Active != null)
                {
                    if (info.blastDamage >= 5f || info.pierceDamage >= 60f)
                        BuildingDamage.Active.ShellImpact(___position, info.blastDamage, info.pierceDamage);
                    else
                        BuildingDamage.Active.Gun(___position);
                }
            }
            catch (Exception e)
            {
                PatchGuard.Report("Fire.BulletHitMark", e);
            }
        }
    }

    [HarmonyPatch]
    internal static class MissileScorchPatch
    {
        private static MethodBase TargetMethod() =>
            NativeRpc.Find(typeof(Missile), "UserCode_RpcDetonate_");

        private static bool Prepare() => TargetMethod() != null;

        private static void Prefix(Missile __instance, Unit relativeUnit, Vector3 pos, bool armed, float ___blastYield)
        {
            // Yields up to 200 already reach every peer through MapBuilding.TakeShockwave.
            if (!armed || ___blastYield <= 200f || BuildingDamage.Active == null) return;
            if (__instance != null && __instance.UniqueName != null &&
                __instance.UniqueName.StartsWith("BoscaliSummer:Support:", StringComparison.Ordinal)) return;

            try
            {
                Vector3 world;
                if (relativeUnit != null) world = relativeUnit.transform.TransformPoint(pos);
                else if (Datum.origin != null) world = pos + Datum.origin.position;
                else return;
                BuildingDamage.Active.Blast(world.ToGlobalPosition(), ___blastYield);
            }
            catch (Exception e)
            {
                PatchGuard.Report("Fire.MissileScorch", e);
            }
        }
    }
}
