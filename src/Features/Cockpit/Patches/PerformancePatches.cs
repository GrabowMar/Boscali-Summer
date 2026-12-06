using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Features.Cockpit.Runtime;

#pragma warning disable IDE0051

namespace BoscaliSummer.Features.Cockpit.Patches;

[HarmonyPatch(typeof(Turret), "DatalinkTargetSearch")]
internal static class RemoteTurretSearchPatch
{
    [HarmonyPrefix]
    private static bool Prefix() =>
        !ModuleServices.TryGet(out ClientSavings savings) || savings == null || !savings.SkipTurretSearch;
}

[HarmonyPatch(typeof(Turret), "FixedUpdate")]
internal static class SleepingTurretPatch
{
    [HarmonyPrefix]
    private static bool Prefix(Turret __instance)
    {
        if (!ModuleServices.TryGet(out ClientSavings savings) || savings == null || !savings.HasSleeping) return true;
        Unit unit = __instance.GetAttachedUnit();
        return unit == null || !savings.Sleeping(unit) || unit.IsServer || unit.LocalSim;
    }
}

[HarmonyPatch(typeof(BulletSim), nameof(BulletSim.AddBullet))]
internal static class DistantTracerPatch
{
    [HarmonyPrefix]
    private static bool Prefix(bool ___visualOnly, Transform muzzle, bool tracer) =>
        !___visualOnly || muzzle == null || !ModuleServices.TryGet(out ClientSavings savings) || savings == null ||
        savings.KeepTracer(muzzle.position, tracer);
}
