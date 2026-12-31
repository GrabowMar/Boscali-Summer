using System;
using System.Reflection;
using HarmonyLib;
using NuclearOption.PhysicalHUD;
using BoscaliSummer.Features.Cockpit.Runtime;

#pragma warning disable IDE0051

namespace BoscaliSummer.Features.Cockpit.Patches;

/// <summary>
/// Intercepts the local pilot's axis pass to suppress vanilla virtual-joystick deflection while mouse aim is active and
/// inject instructor-coordinated pitch, roll and yaw commands after autopilot holds and before gun aim assist.
/// </summary>
[HarmonyPatch]
internal static class MouseAimAxisPatch
{
    private static MethodBase TargetMethod() => GameRefs.TheaterAndAiRefs.PilotPlayerStatePlayerAxisControls;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    [HarmonyPriority(Priority.VeryHigh)]
    private static void Prefix(PilotPlayerState __instance, out MouseAimController.VJoySuppressState __state)
    {
        __state = default;
        try
        {
            MouseAimController.OnAxisControlsPrefix(__instance, out __state);
        }
        catch (Exception ex)
        {
            PatchGuard.Report("MouseAim.AxisPrefix", ex);
        }
    }

    [HarmonyFinalizer]
    private static Exception Finalizer(MouseAimController.VJoySuppressState __state, Exception __exception)
    {
        MouseAimController.OnAxisControlsFinalizer(__state);
        return __exception;
    }

    [HarmonyPostfix]
    [HarmonyPriority(Priority.Normal)]
    private static void Postfix(PilotPlayerState __instance)
    {
        try
        {
            MouseAimController.OnAxisControlsPostfix(__instance);
        }
        catch (Exception ex)
        {
            PatchGuard.Report("MouseAim.AxisPostfix", ex);
        }
    }
}

/// <summary>
/// Re-anchors the mouse-aim director to the aircraft nose whenever the local pilot enters an aircraft so spawning or
/// switching airframes never starts with a stale aim vector.
/// </summary>
[HarmonyPatch]
internal static class MouseAimEnterStatePatch
{
    private static MethodBase TargetMethod() => GameRefs.TheaterAndAiRefs.PilotPlayerStateEnterState;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPostfix]
    private static void Postfix(Pilot pilot)
    {
        try
        {
            MouseAimController.OnPilotEnterState(pilot);
        }
        catch (Exception ex)
        {
            PatchGuard.Report("MouseAim.EnterState", ex);
        }
    }
}

/// <summary>
/// Coordinates first-person cockpit head-look with mouse aim: holds head centered while aiming regardless of the game's
/// virtual-joystick setting, and hands smooth mouse look back to the cockpit camera whenever free-look is held.
/// </summary>
[HarmonyPatch]
internal static class MouseAimCockpitCameraPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.CameraCockpitStateUpdateState;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    [HarmonyPriority(Priority.High)]
    private static void Prefix(CameraStateManager cam, out MouseAimController.CockpitCamState __state)
    {
        __state = default;
        try
        {
            MouseAimController.OnCockpitCameraPrefix(cam, out __state);
        }
        catch (Exception ex)
        {
            PatchGuard.Report("MouseAim.CockpitCamPrefix", ex);
        }
    }

    [HarmonyFinalizer]
    private static Exception Finalizer(MouseAimController.CockpitCamState __state, Exception __exception)
    {
        MouseAimController.OnCockpitCameraFinalizer(__state);
        return __exception;
    }
}

/// <summary>
/// Drives the third-person orbit camera while mouse aim is active: stops vanilla mouse pan/tilt drift when aiming and
/// frames the aircraft smoothly along the blended aim/flight-path vector with free-look orbit support.
/// </summary>
[HarmonyPatch]
internal static class MouseAimOrbitCameraPatch
{
    private static MethodBase TargetMethod() => GameRefs.MouseAimRefs.CameraOrbitStateUpdateState;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    [HarmonyPriority(Priority.High)]
    private static void Prefix(CameraOrbitState __instance, CameraStateManager cam, out MouseAimController.OrbitCamState __state)
    {
        __state = default;
        try
        {
            MouseAimController.OnOrbitCameraPrefix(__instance, cam, out __state);
        }
        catch (Exception ex)
        {
            PatchGuard.Report("MouseAim.OrbitCamPrefix", ex);
        }
    }

    [HarmonyPostfix]
    [HarmonyPriority(Priority.Normal)]
    private static void Postfix(CameraOrbitState __instance, CameraStateManager cam, MouseAimController.OrbitCamState __state)
    {
        try
        {
            MouseAimController.OnOrbitCameraPostfix(__instance, cam, __state);
        }
        catch (Exception ex)
        {
            PatchGuard.Report("MouseAim.OrbitCamPostfix", ex);
        }
    }

    [HarmonyFinalizer]
    private static Exception Finalizer(CameraOrbitState __instance, MouseAimController.OrbitCamState __state, Exception __exception)
    {
        MouseAimController.OnOrbitCameraFinalizer(__instance, __state);
        return __exception;
    }
}

/// <summary>
/// Suppresses the 3D cockpit HUD's vanilla virtual-joystick vector updates while arcade mouse aim is active.
/// </summary>
[HarmonyPatch]
internal static class MouseAimPhysicalVJoySetPatch
{
    private static MethodBase TargetMethod() => GameRefs.MouseAimRefs.PhysicalHudCenterSetVirtualJoystick;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static bool Prefix(PhysicalHUDCenter __instance)
    {
        try
        {
            return MouseAimController.OnPhysicalHudSetVirtualJoystickPrefix(__instance);
        }
        catch (Exception ex)
        {
            PatchGuard.Report("MouseAim.PhysicalVJoySet", ex);
            return true;
        }
    }
}

/// <summary>
/// Keeps the 3D cockpit HUD's vanilla virtual-joystick mesh hidden during flight-instrument updates while mouse aim is active.
/// </summary>
[HarmonyPatch]
internal static class MouseAimPhysicalVJoyUpdatePatch
{
    private static MethodBase TargetMethod() => GameRefs.MouseAimRefs.PhysicalHudCenterUpdateFlightInstruments;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPostfix]
    private static void Postfix(PhysicalHUDCenter __instance)
    {
        try
        {
            MouseAimController.OnPhysicalHudUpdateFlightInstrumentsPostfix(__instance);
        }
        catch (Exception ex)
        {
            PatchGuard.Report("MouseAim.PhysicalVJoyUpdate", ex);
        }
    }
}
