using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering.Universal;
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
internal static class ReliefAmbientOcclusionPatch
{
    private static bool Prepare()
    {
        bool available = GameRefs.UrpRefs.SsaoAddRenderPasses != null &&
            GameRefs.UrpRefs.SsaoSettingsAfterOpaque != null &&
            GameRefs.UrpRefs.SsaoSettingsAfterOpaque.FieldType == typeof(bool);
        if (!available)
            Plugin.Logger?.LogWarning("Performance: relief AO tuning unavailable; native SSAO API does not match.");
        return available;
    }

    private static MethodBase TargetMethod() => GameRefs.UrpRefs.SsaoAddRenderPasses;

    internal static bool IsLightingOnly(object feature)
    {
        FieldInfo afterOpaque = GameRefs.UrpRefs.SsaoSettingsAfterOpaque;
        System.Type featureType = GameRefs.UrpRefs.SsaoFeatureType;
        FieldInfo ssaoSettings = GameRefs.UrpRefs.SsaoSettings;
        if (afterOpaque == null || afterOpaque.FieldType != typeof(bool) ||
            feature == null || featureType == null || ssaoSettings == null || !featureType.IsInstanceOfType(feature))
            return false;
        object settings = ssaoSettings.GetValue(feature);
        return settings != null && !(bool)afterOpaque.GetValue(settings);
    }

    [HarmonyPrefix]
    private static bool Prefix(object __instance, ref RenderingData renderingData) =>
        !(ModuleServices.TryGet(out RenderTuning tuning) && tuning != null &&
          tuning.SkipReliefAo(renderingData.cameraData.camera, __instance));
}
