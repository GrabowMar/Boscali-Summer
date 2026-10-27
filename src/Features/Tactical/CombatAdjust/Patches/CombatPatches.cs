using System;
using HarmonyLib;
using NuclearOption.Jobs;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.CombatAdjust.Runtime;

namespace BoscaliSummer.Features.CombatAdjust.Patches
{
    internal static class CombatScope
    {
        [ThreadStatic] internal static TargetDetector Detecting;

        [ThreadStatic] internal static bool FogBypass;
    }

    [HarmonyPatch(typeof(TargetDetector), nameof(TargetDetector.DetectTarget))]
    internal static class CombatDetectScopePatch
    {
        private static void Prefix(TargetDetector __instance, out TargetDetector __state)
        {
            __state = null;
            CombatAdjustService s = CombatAdjustService.Active;
            if (s == null || !s.LinkOn || !GameAccess.IsServer()) return;
            __state = CombatScope.Detecting;
            CombatScope.Detecting = __instance;
        }

        private static Exception Finalizer(Exception __exception, TargetDetector __state)
        {
            CombatAdjustService s = CombatAdjustService.Active;
            if (s != null && s.LinkOn && GameAccess.IsServer()) CombatScope.Detecting = __state;
            return __exception;
        }
    }

    [HarmonyPatch(typeof(FactionHQ), nameof(FactionHQ.RpcUpdateTrackingInfo))]
    internal static class CombatShareGatePatch
    {
        private static bool Prefix(PersistentID id)
        {
            TargetDetector detector = CombatScope.Detecting;
            if (detector == null) return true;
            CombatAdjustService s = CombatAdjustService.Active;
            if (s == null || !s.LinkOn) return true;
            try { return s.LinkShares(detector, id); }
            catch (Exception e) { PatchGuard.Report("CombatAdjust.ShareGate", e); return true; }
        }
    }

    [HarmonyPatch(typeof(TrackingInfo), nameof(TrackingInfo.GetPosition))]
    internal static class CombatFogPatch
    {
        private static void Postfix(TrackingInfo __instance, ref GlobalPosition __result)
        {
            if (CombatScope.FogBypass) return;
            CombatAdjustService s = CombatAdjustService.Active;
            if (s == null || !s.FogOn) return;
            try { __result += s.FogOffset(__instance); }
            catch (Exception e) { PatchGuard.Report("CombatAdjust.Fog", e); }
        }
    }

    [HarmonyPatch(typeof(FactionHQ), nameof(FactionHQ.IsTargetPositionAccurate))]
    internal static class CombatAccuracyScopePatch
    {
        private static void Prefix(out bool __state)
        {
            __state = CombatScope.FogBypass;
            CombatScope.FogBypass = true;
        }

        private static Exception Finalizer(Exception __exception, bool __state)
        {
            CombatScope.FogBypass = __state;
            return __exception;
        }
    }

    [HarmonyPatch(typeof(Missile), "StartMissile")]
    internal static class CombatMissileStartPatch
    {
        private static void Postfix(Missile __instance)
        {
            try { if (CombatAdjustService.Active != null) CombatAdjustService.Active.OnMissileStart(__instance); }
            catch (Exception e) { PatchGuard.Report("CombatAdjust.MissileStart", e); }
        }
    }

    [HarmonyPatch(typeof(Missile), "LocalStart")]
    internal static class CombatMissileLocalStartPatch
    {
        private static void Prefix(Missile __instance)
        {
            try { if (CombatAdjustService.Active != null) CombatAdjustService.Active.OnLocalStart(__instance); }
            catch (Exception e) { PatchGuard.Report("CombatAdjust.LocalStart", e); }
        }
    }

    [HarmonyPatch(typeof(Missile), nameof(Missile.SetProxyFuse))]
    internal static class CombatProxyFusePatch
    {
        private static bool Prefix(Missile __instance, Transform targetTransform)
        {
            if (targetTransform == null) return true;
            CombatAdjustService s = CombatAdjustService.Active;
            return s == null || !s.IsDud(__instance);
        }
    }

    [HarmonyPatch(typeof(Missile), nameof(Missile.SetAimpoint))]
    internal static class CombatAimPatch
    {
        private static void Prefix(Missile __instance, ref GlobalPosition aimPoint)
        {
            CombatAdjustService s = CombatAdjustService.Active;
            if (s != null && s.TryAimOffset(__instance, out Vector3 offset)) aimPoint += offset;
        }
    }

    [HarmonyPatch(typeof(DetectorManager), nameof(DetectorManager.RequestLoSCheck))]
    internal static class CombatSmokeLosPatch
    {
        private static bool Prefix(TargetDetector detector, Unit target)
        {
            CombatAdjustService s = CombatAdjustService.Active;
            if (s == null || !s.SmokeOn || !s.AnySmoke) return true;
            try { return !s.SmokeBlocksSight(detector, target); }
            catch (Exception e) { PatchGuard.Report("CombatAdjust.SmokeLoS", e); return true; }
        }
    }
}
