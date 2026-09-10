using System;
using HarmonyLib;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Support.Runtime;

namespace BoscaliSummer.Features.Support.Patches
{
    [HarmonyPatch(typeof(WeaponStation), nameof(WeaponStation.LaunchMount))]
    internal static class CyberLaunchMountPatch
    {
        private static bool Prefix(Unit owner)
        {
            CyberService active = CyberService.Active;
            if (active == null || !active.BlocksLive) return true;
            try { return !(GameAccess.IsServer() && active.LaunchBlocked(owner)); }
            catch (Exception e) { PatchGuard.Report("Support.CyberLaunchMount", e); return true; }
        }
    }

    [HarmonyPatch(typeof(WeaponStation), nameof(WeaponStation.Fire))]
    internal static class CyberLaunchFirePatch
    {
        private static bool Prefix(Unit owner)
        {
            CyberService active = CyberService.Active;
            if (active == null || !active.BlocksLive) return true;
            try { return !(GameAccess.IsServer() && active.LaunchBlocked(owner)); }
            catch (Exception e) { PatchGuard.Report("Support.CyberLaunchFire", e); return true; }
        }
    }

    internal static class CyberShareContext
    {
        [ThreadStatic] internal static Unit Detecting;
    }

    [HarmonyPatch(typeof(TargetDetector), nameof(TargetDetector.DetectTarget))]
    internal static class CyberDetectScopePatch
    {
        private static void Prefix(TargetDetector __instance, out Unit __state)
        {
            __state = null;
            if (!GameAccess.IsServer()) return;
            CyberService active = CyberService.Active;
            if (active == null || !active.HasFactions) return;
            __state = CyberShareContext.Detecting;
            try { CyberShareContext.Detecting = __instance != null ? __instance.GetAttachedUnit() : null; }
            catch (Exception e) { CyberShareContext.Detecting = __state; PatchGuard.Report("Support.CyberDetectScope", e); }
        }

        private static Exception Finalizer(Exception __exception, Unit __state)
        {
            if (GameAccess.IsServer() && (CyberService.Active != null && CyberService.Active.HasFactions)) CyberShareContext.Detecting = __state;
            return __exception;
        }
    }

    internal static class CyberUnitKilledPatch
    {
        internal static void RecordKill(Unit unit)
        {
            try { if (GameAccess.IsServer() && CyberService.Active != null) CyberService.Active.NoteKill(unit); }
            catch (Exception e) { PatchGuard.Report("Support.CyberUnitKilled", e); }

            try { if (GameAccess.IsServer() && SofService.Active != null) SofService.Active.NoteKill(unit); }
            catch (Exception e) { PatchGuard.Report("Support.SofUnitKilled", e); }
        }
    }

    [HarmonyPatch(typeof(FactionHQ), nameof(FactionHQ.RpcUpdateTrackingInfo))]
    internal static class CyberShareBlockPatch
    {
        private static bool Prefix()
        {
            CyberService active = CyberService.Active;
            if (active == null || !active.BlocksLive) return true;
            try
            {
                Unit detecting = CyberShareContext.Detecting;
                return detecting == null || !GameAccess.IsServer() || !active.ShareBlocked(detecting);
            }
            catch (Exception e) { PatchGuard.Report("Support.CyberShareBlock", e); return true; }
        }
    }
}
