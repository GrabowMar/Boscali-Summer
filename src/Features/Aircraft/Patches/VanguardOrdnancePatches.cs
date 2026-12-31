using System;
using System.Reflection;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using Cysharp.Threading.Tasks;
using HarmonyLib;
using NuclearOption.PhysicalHUD;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Patches;

[HarmonyPatch]
internal static class WatchtowerSalvoPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.WeaponManagerSalvoFire;
    private static bool Prepare() => TargetMethod() != null;

    private static bool Prefix(WeaponManager __instance, ref UniTask __result)
    {
        try
        {
            if (__instance == null || !Watchtower2Store.IsWatchtowerStation(__instance.currentWeaponStation))
                return true;
            __instance.currentWeaponStation.SalvoInProgress = false;
            __result = UniTask.CompletedTask;
            return false;
        }
        catch (Exception ex)
        {
            PatchGuard.Report(nameof(WatchtowerSalvoPatch), ex);
            return true;
        }
    }
}

/// <summary>
/// Doubles the zoom of the target camera while the local player's aircraft carries a Watchtower pod, writing each new field
/// of view only once so it does not zoom further every frame.
/// </summary>
[HarmonyPatch]
internal static class WatchtowerTargetCamZoomPatch
{
    private static float lastWrittenFov = float.NaN;
    private static TargetCam lastCam;

    internal static void Reset()
    {
        lastWrittenFov = float.NaN;
        lastCam = null;
    }

    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.TargetCamAimCamera;
    private static bool Prepare() => TargetMethod() != null && GameRefs.AircraftRefs.TargetCamTargetFovRef != null;

    private static void Prefix(TargetCam __instance)
    {
        try
        {
            if (__instance == null || !MissionProfile.AllowsModule("vanguard")) return;
            if (!GameAccess.TryGetLiveLocalAircraft(out Aircraft me, allowEjected: true) || !Watchtower2Service.HasPod(me))
            {
                if (__instance == lastCam) Reset();
                return;
            }
            ref float fov = ref GameRefs.AircraftRefs.TargetCamTargetFovRef(__instance);
            float currentFov = fov;
            if (!float.IsFinite(currentFov)) return;
            if (__instance == lastCam && Mathf.Approximately(currentFov, lastWrittenFov)) return;

            float zoomed = WatchtowerDomain.ZoomedTargetCamFov(currentFov, fitted: true);
            fov = zoomed;
            lastCam = __instance;
            lastWrittenFov = zoomed;
        }
        catch (Exception ex)
        {
            PatchGuard.Report(nameof(WatchtowerTargetCamZoomPatch), ex);
        }
    }
}

[HarmonyPatch(typeof(Gun), nameof(Gun.AttachToHardpoint))]
internal static class HailstormAttachPatch
{
    private static void Postfix(Gun __instance, Hardpoint hardpoint)
    {
        try
        {
            if (!HailstormStore.IsHailstorm(__instance) || hardpoint == null) return;
            if (__instance.TryGetComponent(out HailstormMassTracker tracker))
                tracker.OnAttached(__instance, hardpoint);
        }
        catch (Exception ex)
        {
            PatchGuard.Report(nameof(HailstormAttachPatch), ex);
        }
    }
}

[HarmonyPatch]
internal static class HailstormSpawnBulletPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.GunSpawnBullet;
    private static bool Prepare() => TargetMethod() != null;

    private static void Postfix(Gun __instance)
    {
        try
        {
            if (!HailstormStore.IsHailstorm(__instance)) return;
            if (__instance.TryGetComponent(out HailstormMassTracker tracker))
                tracker.OnShotFired(__instance);
        }
        catch (Exception ex)
        {
            PatchGuard.Report(nameof(HailstormSpawnBulletPatch), ex);
        }
    }
}

[HarmonyPatch(typeof(Gun), nameof(Gun.Rearm))]
internal static class HailstormRearmPatch
{
    private static void Postfix(Gun __instance)
    {
        try
        {
            if (__instance == null || !HailstormStore.IsHailstorm(__instance)) return;
            if (__instance.TryGetComponent(out HailstormMassTracker tracker))
                tracker.OnRearmed(__instance);
        }
        catch (Exception ex)
        {
            PatchGuard.Report(nameof(HailstormRearmPatch), ex);
        }
    }
}

[HarmonyPatch(typeof(Gun), nameof(Gun.SetAmmoLevel))]
internal static class HailstormSetAmmoLevelPatch
{
    private static void Postfix(Gun __instance)
    {
        try
        {
            if (__instance == null || !HailstormStore.IsHailstorm(__instance)) return;
            if (__instance.TryGetComponent(out HailstormMassTracker tracker))
                tracker.OnAmmoLevelChanged(__instance);
        }
        catch (Exception ex)
        {
            PatchGuard.Report(nameof(HailstormSetAmmoLevelPatch), ex);
        }
    }
}

[HarmonyPatch]
internal static class VeilLineOfSightPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.UnitLineOfSight;
    private static bool Prepare() => TargetMethod() != null;

    private static bool Prefix(Unit __instance, Vector3 origin, ref bool __result)
    {
        if (!VeilCloudRegistry.HasActive) return true;
        try
        {
            if (__instance == null) return true;
            if (VeilCloudRegistry.IsObscured(origin, __instance.transform.position))
            {
                __result = false;
                return false;
            }
            return true;
        }
        catch (Exception ex)
        {
            PatchGuard.Report(nameof(VeilLineOfSightPatch), ex);
            return true;
        }
    }
}

[HarmonyPatch]
internal static class VeilLaserTrackPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.LaserSeekerTrackLaser;
    private static bool Prepare() => TargetMethod() != null;

    private static bool Prefix(LaserSeeker __instance, ref bool __result)
    {
        if (!VeilCloudRegistry.HasActive) return true;
        try
        {
            if (__instance == null || __instance.targetUnit == null) return true;
            if (VeilCloudRegistry.IsObscured(__instance.transform.position, __instance.targetUnit.transform.position))
            {
                __result = false;
                return false;
            }
            return true;
        }
        catch (Exception ex)
        {
            PatchGuard.Report(nameof(VeilLaserTrackPatch), ex);
            return true;
        }
    }
}

[HarmonyPatch]
internal static class VeilOpticalCheckPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.OpticalSeekerOpticalCheck;
    private static bool Prepare() => TargetMethod() != null;

    private static void Postfix(OpticalSeeker __instance)
    {
        if (!VeilCloudRegistry.HasActive) return;
        try
        {
            if (__instance == null || __instance.targetUnit == null) return;
            if (VeilCloudRegistry.IsObscured(__instance.transform.position, __instance.targetUnit.transform.position))
            {
                __instance.hasVisual = false;
                __instance.targetObstructed = true;
            }
        }
        catch (Exception ex)
        {
            PatchGuard.Report(nameof(VeilOpticalCheckPatch), ex);
        }
    }
}

[HarmonyPatch]
internal static class VeilIrLockCheckPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.IrSeekerIRLockCheck;
    private static bool Prepare() => TargetMethod() != null && GameRefs.NativeCore.IrSeekerIRTargetRef != null;

    private static bool Prefix(IRSeeker __instance, ref bool __result)
    {
        if (!VeilCloudRegistry.HasActive) return true;
        try
        {
            if (__instance == null) return true;
            IRSource irSource = GameRefs.NativeCore.IrSeekerIRTargetRef(__instance);
            if (irSource == null || irSource.transform == null || irSource.flare) return true;
            if (VeilCloudRegistry.IsObscured(__instance.transform.position, irSource.transform.position))
            {
                if (GameRefs.NativeCore.IrSeekerLoseLockFn != null)
                    GameRefs.NativeCore.IrSeekerLoseLockFn(__instance);
                GameRefs.NativeCore.IrSeekerIRTargetRef(__instance) = null;
                __result = false;
                return false;
            }
            return true;
        }
        catch (Exception ex)
        {
            PatchGuard.Report(nameof(VeilIrLockCheckPatch), ex);
            return true;
        }
    }
}

[HarmonyPatch]
internal static class VeilHangarInfoPatch
{
    private static readonly string RangeLabel = VeilProfile.TubeCount + "x Smoke";

    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.AircraftSelectionMenuDisplayInfo;
    private static bool Prepare() => TargetMethod() != null;

    private static void Postfix(AircraftSelectionMenu __instance, WeaponMount mount)
    {
        if (__instance == null || mount == null) return;
        // The game calls every energy weapon a laser.
        if (mount.jsonKey == VanguardKeys.CathodeMount && __instance.weaponSeeker != null) __instance.weaponSeeker.text = "Particle beam";
        if (mount.jsonKey != VanguardKeys.VeilMount) return;
        try
        {
            if (__instance.weaponSeeker != null) __instance.weaponSeeker.text = "CM / IR Smoke";
            if (__instance.weaponRange != null) __instance.weaponRange.text = RangeLabel;
            if (__instance.weaponAP != null) __instance.weaponAP.text = "IR / Opt.";
            if (__instance.weaponHE != null) __instance.weaponHE.text = "Laser";
            if (__instance.weaponRCS != null) __instance.weaponRCS.text = "RCS: " + mount.emptyRCS.ToString("0.##");
            if (__instance.weaponCost != null) __instance.weaponCost.text = "C: " + UnitConverter.ValueReading(mount.emptyCost);
        }
        catch (Exception ex)
        {
            PatchGuard.Report(nameof(VeilHangarInfoPatch), ex);
        }
    }
}

/// <summary>
/// The glass missile sight looks for a missile on the weapon's prefab without checking that there is one. The beam pod uses
/// that sight for its range ladder and has no missile, so the sight gets an object without one while it is set up.
/// </summary>
[HarmonyPatch(typeof(PhysicalHUDMissileState), nameof(PhysicalHUDMissileState.SetHUDWeaponState))]
internal static class CathodeGlassSightPatch
{
    private static void Prefix(PhysicalHUDMissileState __instance, WeaponStation weaponStation, out WeaponInfo __state)
    {
        __state = weaponStation?.WeaponInfo;
        if (__state != null && __state.name == VanguardKeys.CathodeInfo) __state.weaponPrefab = __instance.gameObject;
        else __state = null;
    }

    private static void Finalizer(WeaponInfo __state)
    {
        if (__state != null) __state.weaponPrefab = null;
    }
}
