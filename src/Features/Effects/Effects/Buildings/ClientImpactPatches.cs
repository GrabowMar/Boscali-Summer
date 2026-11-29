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

        private static void Postfix(bool __state, bool ___impacted, GlobalPosition ___position, WeaponInfo info, bool visualOnly)
        {
            try
            {
                if (!__state && ___impacted && info != null && !visualOnly && BuildingDamage.Active != null)
                    BuildingDamage.Active.Gun(___position);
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

        private static void Prefix(Unit relativeUnit, Vector3 pos, bool armed, float ___blastYield)
        {
            // Yields up to 200 already reach every peer through MapBuilding.TakeShockwave.
            if (!armed || ___blastYield <= 200f || BuildingDamage.Active == null) return;

            try
            {
                Vector3 world = relativeUnit != null
                    ? relativeUnit.transform.TransformPoint(pos)
                    : pos + Datum.origin.position;
                BuildingDamage.Active.Blast(world.ToGlobalPosition(), ___blastYield);
            }
            catch (Exception e)
            {
                PatchGuard.Report("Fire.MissileScorch", e);
            }
        }
    }
}
