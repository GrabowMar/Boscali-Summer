using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Features.Cockpit.Runtime;

#pragma warning disable IDE0051

namespace BoscaliSummer.Features.Cockpit.Patches;

[HarmonyPatch(typeof(Turret), "DatalinkTargetSearch")]
internal static class RemoteTurretSearchPatch
{
    [HarmonyPrefix]
    private static bool Prefix(Turret __instance)
    {
        try
        {
            if (!ModuleServices.TryGet(out ClientSavings savings) || savings == null || !savings.SkipTurretSearch) return true;
            // Skip only turrets the host simulates: the pilot's own aircraft (LocalSim) still has to find its targets.
            Unit unit = __instance != null ? __instance.GetAttachedUnit() : null;
            return unit != null && unit.LocalSim;
        }
        catch (System.Exception e)
        {
            PatchGuard.Report("Cockpit.RemoteTurretSearch", e);
            return true;
        }
    }
}

[HarmonyPatch(typeof(Turret), "FixedUpdate")]
internal static class SleepingTurretPatch
{
    [HarmonyPrefix]
    private static bool Prefix(Turret __instance)
    {
        try
        {
            if (__instance == null || !ModuleServices.TryGet(out ClientSavings savings) || savings == null || !savings.HasSleeping)
                return true;
            Unit unit = __instance.GetAttachedUnit();
            return unit == null || !savings.Sleeping(unit) || unit.IsServer || unit.LocalSim;
        }
        catch (System.Exception e)
        {
            PatchGuard.Report("Cockpit.SleepingTurret", e);
            return true;
        }
    }
}

[HarmonyPatch(typeof(BulletSim), nameof(BulletSim.AddBullet))]
internal static class DistantTracerPatch
{
    [HarmonyPrefix]
    private static bool Prefix(bool ___visualOnly, Transform muzzle, bool tracer)
    {
        try
        {
            return !___visualOnly || muzzle == null || !ModuleServices.TryGet(out ClientSavings savings) || savings == null ||
                savings.KeepTracer(muzzle.position, tracer);
        }
        catch (System.Exception e)
        {
            PatchGuard.Report("Cockpit.DistantTracer", e);
            return true;
        }
    }
}

/// <summary>
/// Stops a sound before Unity plays it when its source is switched off, or when it is a non-looping 3D sound beyond
/// earshot; missiles are exempt from the distance check.
/// </summary>
[HarmonyPatch]
internal static class AudioSourcePlayGuardPatch
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        if (GameRefs.NativeCore.AudioSourcePlay != null) yield return GameRefs.NativeCore.AudioSourcePlay;
        if (GameRefs.NativeCore.AudioSourcePlayOneShot != null) yield return GameRefs.NativeCore.AudioSourcePlayOneShot;
    }

    [HarmonyPrefix]
    private static bool Prefix(AudioSource __instance)
    {
        try
        {
            return __instance != null && __instance.enabled && BaseGameTuning.ShouldAllowAudioPlay(__instance);
        }
        catch (System.Exception e)
        {
            PatchGuard.Report("Cockpit.AudioSourcePlayGuard", e);
            return true;
        }
    }
}

[HarmonyPatch]
internal static class UnitAudioSpawnCullPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.UnitAwake;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPostfix]
    private static void Postfix(Unit __instance)
    {
        try
        {
            if (__instance != null) BaseGameTuning.OnUnitAudioAwake(__instance);
        }
        catch (System.Exception e)
        {
            PatchGuard.Report("Cockpit.UnitAudioSpawnCull", e);
        }
    }
}

[HarmonyPatch]
internal static class UnitAudioInitWakePatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.UnitInitializeUnit;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPostfix]
    private static void Postfix(Unit __instance)
    {
        try
        {
            if (__instance != null) BaseGameTuning.OnUnitAudioInitialize(__instance);
        }
        catch (System.Exception e)
        {
            PatchGuard.Report("Cockpit.UnitAudioInitWake", e);
        }
    }
}
