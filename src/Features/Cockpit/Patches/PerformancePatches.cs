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

[HarmonyPatch]
internal static class AudioSourcePlayGuardPatch
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        if (GameRefs.NativeCore.AudioSourcePlay != null) yield return GameRefs.NativeCore.AudioSourcePlay;
        if (GameRefs.NativeCore.AudioSourcePlayDelayed != null) yield return GameRefs.NativeCore.AudioSourcePlayDelayed;
        if (GameRefs.NativeCore.AudioSourcePlayOneShot != null) yield return GameRefs.NativeCore.AudioSourcePlayOneShot;
    }

    [HarmonyPrefix]
    private static bool Prefix(AudioSource __instance) =>
        __instance != null && __instance.enabled && BaseGameTuning.ShouldAllowAudioPlay(__instance);
}

[HarmonyPatch]
internal static class UnitAudioSpawnCullPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.UnitAwake;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPostfix]
    private static void Postfix(Unit __instance) => BaseGameTuning.OnUnitAudioAwake(__instance);
}

[HarmonyPatch]
internal static class UnitAudioInitWakePatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.UnitInitializeUnit;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPostfix]
    private static void Postfix(Unit __instance) => BaseGameTuning.OnUnitAudioInitialize(__instance);
}
