using System;
using System.Reflection;
using HarmonyLib;
using NuclearOption.NetworkTransforms;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;

namespace BoscaliSummer.Features.Support.Patches
{
    [HarmonyPatch]
    internal static class SupportMissileDetonatePatch
    {
        private static MethodBase TargetMethod() =>
            NativeRpc.Find(typeof(Missile), "UserCode_RpcDetonate_");

        private static bool Prepare() => TargetMethod() != null;

        [HarmonyAfter("com.marci.boscalisummer.module.fire-and-destruction", "com.marci.boscalisummer.module.effects")]
        private static bool Prefix(
            Missile __instance,
            Unit relativeUnit,
            Vector3 pos,
            ref bool armed)
        {
            try
            {
                if (__instance == null || __instance.UniqueName == null) return true;

                string unique = __instance.UniqueName;
                if (Runtime.OrbitalLaunchRocket.Is(__instance))
                {
                    armed = false;
                    if (__instance.TryGetComponent(out Runtime.OrbitalLaunchRocket rocket)) rocket.Hide();
                    // Shell donors apply a fragmentation burst even when their warhead is unarmed.
                    return __instance.GetYield() > 200f;
                }
                Vector3 world = relativeUnit != null
                    ? relativeUnit.transform.TransformPoint(pos)
                    : pos + Datum.origin.position;

                if (unique.StartsWith("BoscaliSummer:Support:Rod:", StringComparison.Ordinal))
                {
                    if (Physics.Raycast(world + Vector3.up * 25f, Vector3.down, out var groundHit, 500f, PhysicsLayers.StaticsMask))
                    {
                        world = groundHit.point;
                    }

                    if (__instance.TryGetComponent<Visuals.KineticRodDescentEffect>(out var descent))
                    {
                        descent.MarkDetonated();
                    }

                    armed = false;
                    foreach (var r in __instance.GetComponentsInChildren<Renderer>())
                    {
                        r.enabled = false;
                    }

                    Runtime.SupportEffectPolicy.RodScales(unique, out _, out float rodRadius);
                    Visuals.KineticRodStrikeVisuals.TriggerImpact(world, rodRadius);
                }
                else if (unique.StartsWith("BoscaliSummer:Support:Emp:", StringComparison.Ordinal))
                {
                    armed = false;
                    foreach (var r in __instance.GetComponentsInChildren<Renderer>())
                    {
                        r.enabled = false;
                    }

                    float altitude = Datum.LocalSeaY + Runtime.SupportEffectPolicy.EmpBurstAltitude;
                    if (world.y < altitude)
                        world = new Vector3(world.x, altitude, world.z);

                    float radius = Runtime.SupportEffectPolicy.EmpRadius(unique);
                    Visuals.EmpVisualEffect.Trigger(world, radius);
                    Visuals.CockpitEmpDisruption.CheckLocalDisruption(world, radius, __instance.NetworkHQ);
                }
                else if (unique.StartsWith("BoscaliSummer:Support:Flare:", StringComparison.Ordinal))
                {
                    armed = false;
                    foreach (var r in __instance.GetComponentsInChildren<Renderer>())
                    {
                        r.enabled = false;
                    }

                    Runtime.SupportEffectPolicy.FlareBarrage(unique, out float radius, out float duration, out int count);
                    if (__instance.TryGetComponent<Runtime.Actions.FlareMissileFlightTracker>(out var tracker)) tracker.MarkDetonated();

                    Vector3 burstPos = world;
                    if (burstPos.y < Datum.LocalSeaY + 5f)
                    {
                        burstPos = new Vector3(burstPos.x, Datum.LocalSeaY + 12f, burstPos.z);
                    }

                    Visuals.FlareMissileBurstVisuals.TriggerBarrage(burstPos, radius, duration, count, __instance.NetworkHQ);
                }
            }
            catch (Exception e)
            {
                PatchGuard.Report("Support.RpcDetonate", e);
            }
            return true;
        }
    }

    [HarmonyPatch(typeof(Missile), "Detonate")]
    internal static class SupportMissileAuthorityPatch
    {
        private static void Prefix(Missile __instance, out bool __state)
        {
            __state = __instance != null && !__instance.disabled &&
                BoscaliSummer.Core.Game.GameAccess.IsServer() &&
                __instance.UniqueName?.StartsWith("BoscaliSummer:Support:Rod:", StringComparison.Ordinal) == true;
        }

        private static void Postfix(Missile __instance, bool __state)
        {
            if (__state && __instance != null && __instance.disabled)
            {
                Runtime.SupportEffectPolicy.RodScales(__instance.UniqueName, out float damage, out float radius);
                Runtime.RodBlast.Apply(__instance.transform.position, __instance.ownerID, damage, radius);
            }
        }
    }

    [HarmonyPatch(typeof(Missile), "OnStartClient")]
    internal static class SupportMissileDescentPatch
    {
        private static void Postfix(Missile __instance)
        {
            if (__instance == null) return;
            if (__instance.UniqueName?.StartsWith("BoscaliSummer:Support:Rod:", StringComparison.Ordinal) == true)
                Visuals.KineticRodStrikeVisuals.Track(__instance);
            if (Runtime.AsatAirStore.Is(__instance))
                Runtime.AsatAirFlight.Attach(__instance);
            if (Runtime.OrbitalLaunchRocket.Is(__instance))
            {
                try { Runtime.OrbitalLaunchRocket.Attach(__instance); }
                catch (Exception e) { PatchGuard.Report("Support.OrbitalLaunch.Client", e); }
            }
        }
    }

    [HarmonyPatch]
    internal static class OrbitalLaunchMotionPatch
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(Missile), "FixedUpdate");
        private static bool Prepare() => TargetMethod() != null;

        private static bool Prefix(Missile __instance)
        {
            if (!Runtime.OrbitalLaunchRocket.Is(__instance)) return true;
            try
            {
                if (__instance.TryGetComponent(out Runtime.OrbitalLaunchRocket rocket)) rocket.Drive(__instance);
            }
            catch (Exception e) { PatchGuard.Report("Support.OrbitalLaunch.Motion", e); }
            return false;
        }
    }

    [HarmonyPatch]
    internal static class OrbitalLaunchInterceptPatch
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(Missile), "InterceptPriority");
        private static bool Prepare() => TargetMethod() != null;

        private static void Postfix(Missile __instance, ref float __result)
        {
            try
            {
                // Stock AI may ignore an untargeted missile. The ascending launcher is an objective in its own right.
                if (Runtime.OrbitalLaunchRocket.Is(__instance) && __instance.speed > 5f) __result = 1f;
            }
            catch (Exception e) { PatchGuard.Report("Support.OrbitalLaunch.Intercept", e); }
        }
    }

    [HarmonyPatch]
    internal static class OrbitalLaunchDisarmPatch
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(Missile), "Arm");
        private static bool Prepare() => TargetMethod() != null;

        private static bool Prefix(Missile __instance)
        {
            try { return !Runtime.OrbitalLaunchRocket.Is(__instance); }
            catch (Exception e) { PatchGuard.Report("Support.OrbitalLaunch.Disarm", e); return true; }
        }
    }

    [HarmonyPatch]
    internal static class OrbitalLaunchSnapshotPatch
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(MissileNetworkTransform), "ApplySnapshot");
        private static bool Prepare() => TargetMethod() != null;

        private static void Postfix(MissileNetworkTransform __instance)
        {
            // Native missile orientation comes from velocity, which is zero through countdown.
            try { Runtime.OrbitalLaunchRocket.KeepRemoteUpright(__instance.Missile); }
            catch (Exception e) { PatchGuard.Report("Support.OrbitalLaunch.Snapshot", e); }
        }
    }
}
