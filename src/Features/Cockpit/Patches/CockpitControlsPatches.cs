using System;
using BepInEx.Configuration;
using HarmonyLib;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Features.Cockpit.Presentation;
using BoscaliSummer.Features.Cockpit.Runtime;

#pragma warning disable IDE0051

namespace BoscaliSummer.Features.Cockpit.Patches;

[HarmonyPatch(typeof(CountermeasureManager), nameof(CountermeasureManager.NextCountermeasure))]
internal static class ChaffNextPatch
{
    [HarmonyPrefix]
    private static bool Prefix(CountermeasureManager __instance)
    {
        try
        {
            ChaffDispenser chaff = ChaffDispenser.Active;
            return !(chaff != null && chaff.isActiveAndEnabled && chaff.TakeNext(__instance));
        }
        catch (Exception e)
        {
            PatchGuard.Report("Autopilot.ChaffNext", e);
            return true;
        }
    }
}

[HarmonyPatch(typeof(Aircraft), nameof(Aircraft.Countermeasures))]
internal static class ChaffTriggerPatch
{
    [HarmonyPrefix]
    private static bool Prefix(Aircraft __instance, bool active)
    {
        try
        {
            ChaffDispenser chaff = ChaffDispenser.Active;
            return !(chaff != null && chaff.isActiveAndEnabled && chaff.TakeTrigger(__instance, active));
        }
        catch (Exception e)
        {
            PatchGuard.Report("Autopilot.ChaffTrigger", e);
            return true;
        }
    }
}

[HarmonyPatch(typeof(IRFlare), nameof(IRFlare.LaunchFlare))]
internal static class FlareLookPatch
{
    [HarmonyPostfix]
    private static void Postfix(IRFlare __instance)
    {
        try { ChaffVisuals.BrightenFlare(__instance.flareParticles); }
        catch (Exception e) { PatchGuard.Report("Autopilot.FlareLook", e); }
    }
}

[HarmonyPatch(typeof(CountermeasureManager), nameof(CountermeasureManager.GetActiveCountermeasure))]
internal static class ChaffActivePatch
{
    [HarmonyPostfix]
    private static void Postfix(CountermeasureManager __instance, ref Countermeasure __result)
    {
        ChaffDispenser dispenser = ChaffDispenser.Active;
        if (dispenser == null || !dispenser.isActiveAndEnabled) return;
        Countermeasure chaff = dispenser.SelectedFor(__instance);
        if (chaff != null) __result = chaff;
    }
}

// The 3D HUD asks this way first.
[HarmonyPatch(typeof(CountermeasureManager), nameof(CountermeasureManager.TryGetActiveCountermeasure))]
internal static class ChaffActive3dPatch
{
    [HarmonyPostfix]
    private static void Postfix(CountermeasureManager __instance, ref Countermeasure countermeasure, ref bool __result)
    {
        ChaffDispenser dispenser = ChaffDispenser.Active;
        if (dispenser == null || !dispenser.isActiveAndEnabled) return;
        Countermeasure chaff = dispenser.SelectedFor(__instance);
        if (chaff == null) return;
        countermeasure = chaff;
        __result = true;
    }
}

/// <summary>Skips the game's cinematic TV camera when cycling views if the pilot turned it off: a switch from orbit view goes to the cockpit instead.</summary>
[HarmonyPatch(typeof(CameraStateManager), nameof(CameraStateManager.SwitchState))]
internal static class CinematicViewPatch
{
    private static ConfigEntry<bool> setting;
    private static bool settingValue = true;

    internal static ConfigEntry<bool> Setting
    {
        get => setting;
        set
        {
            if (ReferenceEquals(setting, value)) return;
            if (setting != null) setting.SettingChanged -= OnSettingChanged;
            setting = value;
            if (setting != null)
            {
                setting.SettingChanged += OnSettingChanged;
                settingValue = setting.Value;
            }
            else
            {
                settingValue = true;
            }
        }
    }

    private static void OnSettingChanged(object sender, EventArgs e) =>
        settingValue = setting == null || setting.Value;

    [HarmonyPrefix]
    private static bool Prefix(CameraStateManager __instance, ref CameraBaseState state)
    {
        try
        {
            if (UnitControlState.ShouldSuppressWingviewAndRadial) return true;
            if (setting == null || settingValue || state != __instance.TVState || __instance.currentState != __instance.orbitState) return true;
            if (__instance.followingUnit == null || __instance.followingUnit.cockpitViewPoint == null) return false;
            state = __instance.cockpitState;
            return true;
        }
        catch (Exception e)
        {
            PatchGuard.Report("Autopilot.CinematicView", e);
            return true;
        }
    }
}

[HarmonyPatch(typeof(RadialMenuMain))]
internal static class RadialMenuLifecyclePatches
{
    [HarmonyPatch("Update")]
    [HarmonyPrefix]
    private static bool Update_Prefix()
    {
        if (AceRadialMenuUi.IsOpenNow || UnitControlState.ShouldSuppressWingviewAndRadial) return false;
        Rewired.Player pad = AceRadialMenuUi.OwnsRadialButton ? GameManager.playerInput : null;
        return pad == null || !pad.GetButton(AceRadialInputSource.PadPress);
    }
}

[HarmonyPatch(typeof(ExtraUiInput), "Update")]
internal static class MenuCancelSwallowPatch
{
    private static bool swallow;

    public static void Swallow() => swallow = true;
    internal static void Reset() => swallow = false;

    [HarmonyPrefix]
    private static bool Prefix()
    {
        Rewired.Player p = GameManager.playerInput;
        if (p == null) return true;
        bool held = p.GetButton(AceRadialInputSource.PadCancel), up = p.GetButtonUp(AceRadialInputSource.PadCancel);
        if (AceRadialMenuUi.IsOpenNow && held) swallow = true;
        if (!held && !up) swallow = false;
        return !(swallow && (held || up));
    }
}
