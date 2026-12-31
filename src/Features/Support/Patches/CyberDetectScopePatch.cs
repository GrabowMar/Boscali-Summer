using System;
using HarmonyLib;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Support.Runtime;

namespace BoscaliSummer.Features.Support.Patches;

internal static class CyberShareContext
{
    [ThreadStatic] internal static Unit DetectingUnit;
}

/// <summary>
/// Makes a jammed radar miss or delay contacts by patching TargetDetector.DetectTarget, and notes which unit is looking so
/// a comms blackout can stop it sharing the track.
/// </summary>
[HarmonyPatch(typeof(TargetDetector), nameof(TargetDetector.DetectTarget))]
internal static class CyberDetectScopePatch
{
    private static bool Prepare() => GameRefs.NativeCore.TargetDetectorDetectTarget != null;

    private static bool Prefix(TargetDetector __instance, Unit target, out (bool Saved, Unit Prev) __state)
    {
        __state = default;
        if (CyberOpsHandler.HasActiveBlackouts && GameAccess.IsServer())
        {
            Unit prev = CyberShareContext.DetectingUnit;
            __state = (true, prev);
            try
            {
                CyberShareContext.DetectingUnit = __instance != null ? __instance.GetAttachedUnit() : null;
            }
            catch (Exception e)
            {
                CyberShareContext.DetectingUnit = prev;
                PatchGuard.Report("Support.CyberDetectScopeSet", e);
            }
        }

        OpsService ops = OpsService.Active;
        if (ops == null) return true;
        try
        {
            return ops.EvaluateRadarDetection(__instance as Radar, target);
        }
        catch (Exception e)
        {
            PatchGuard.Report("Support.CyberDetectScope", e);
            return true;
        }
    }

    private static Exception Finalizer(Exception __exception, (bool Saved, Unit Prev) __state)
    {
        if (__state.Saved)
            CyberShareContext.DetectingUnit = __state.Prev;
        return __exception;
    }
}

[HarmonyPatch(typeof(Radar), nameof(Radar.GetRadarRange))]
internal static class CyberRadarRangePatch
{
    private static bool Prepare() => GameRefs.NativeCore.RadarGetRadarRange != null;

    private static void Postfix(Radar __instance, ref float __result)
    {
        OpsService ops = OpsService.Active;
        if (ops == null) return;
        try
        {
            __result = ops.GetEffectiveRadarRange(__instance, __result);
        }
        catch (Exception e)
        {
            PatchGuard.Report("Support.CyberRadarRange", e);
        }
    }
}
