using System;
using System.Reflection;
using HarmonyLib;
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
        private static void Prefix(
            Missile __instance,
            Unit relativeUnit,
            Vector3 pos,
            ref bool armed)
        {
            try
            {
                if (__instance == null || __instance.UniqueName == null) return;

                string unique = __instance.UniqueName;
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
        }
    }
}
