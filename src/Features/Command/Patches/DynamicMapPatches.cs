using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Command.Presentation;
using BoscaliSummer.Features.Command.Presentation.MapUi;
using BoscaliSummer.Features.Command.Runtime;

namespace BoscaliSummer.Features.Command.Patches;

/// <summary>Esc closes the quick map, and the game reads the same press as Cancel, which would drop a target.</summary>
[HarmonyPatch(typeof(ExtraUiInput), "Update")]
internal static class QuickMapCancelPatch
{
    private static bool swallow;

    public static void Swallow() => swallow = true;

    private static bool Prefix()
    {
        if (!swallow) return true;
        Rewired.Player player = GameManager.playerInput;
        swallow = player != null && (player.GetButton("Cancel") || player.GetButtonUp("Cancel"));
        return !swallow;
    }
}

// Each selected unit's marker hides itself behind a later one. The game finds its own place with a closure and then walks
// every marker, reading positions past the answer; all of one box selection's markers do this in the same frame.
[HarmonyPatch(typeof(TargetMarker), nameof(TargetMarker.DynamicHide))]
internal static class TargetMarkerHidePatch
{
    private static bool Prefix(TargetMarker __instance, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        try
        {
            if (!SceneSingleton<MapOptions>.i.showTargetInfo || !DynamicMap.mapMaximized)
            {
                __instance.Show(false);
                return false;
            }
            if (!__instance.infoName.enabled) __instance.Show(true);
            var markers = SceneSingleton<DynamicMap>.i.mapMarkers;
            if (markers.Count <= 1) return false;
            int own = -1;
            for (int i = 0; i < markers.Count && own < 0; i++)
                if (markers[i] == __instance) own = i;
            Vector3 here = __instance.transform.position;
            bool covered = false;
            // Only a later target marker can cover this one, so the first that does settles it.
            for (int i = own + 1; i < markers.Count && !covered; i++)
            {
                MapMarker other = markers[i];
                covered = other != null && other != __instance && other is TargetMarker &&
                    Vector3.Distance(here, other.transform.position) < 80f;
            }
            if (covered) __instance.Mask();
            else __instance.Show(true);
            return false;
        }
        catch (Exception e)
        {
            PatchGuard.Report("Command.TargetMarkerHide", e);
            return true;
        }
    }
}

[HarmonyPatch(typeof(DynamicMap), "MapControls")]
internal static class MapControlsPanelGuardPatch
{
    [HarmonyAfter("com.marci.boscalisummer.module.wing")]
    private static bool Prefix(DynamicMap __instance)
    {
        try
        {
            if (__instance == null) return true;
            if (MfdMapInteractions.BlockNativeControls(__instance)) return false;
            if (!MapUiPointer.OverControls()) return true;
            if (Input.mouseScrollDelta.y != 0f) return false;
            return !Input.GetMouseButton(0) && !Input.GetMouseButton(1);
        }
        catch (Exception e)
        {
            PatchGuard.Report("Command.MapControlsGuard", e);
            return true;
        }
    }

    private static void Postfix(DynamicMap __instance)
    {
        try
        {
            if (__instance != null) MfdTerrainRelief.PinNative(__instance);
        }
        catch (Exception e)
        {
            PatchGuard.Report("Command.MapControlsPin", e);
        }
    }
}

[HarmonyPatch(typeof(UnitMapIcon), nameof(UnitMapIcon.ClickIcon))]
internal static class MapBoxIconClickGuardPatch
{
    [HarmonyAfter("com.marci.boscalisummer.module.wing")]
    private static bool Prefix(UnitMapIcon __instance, MapIcon.ClickSource clickSource)
    {
        try
        {
            if (__instance == null) return true;
            if (!UnitControlState.IsFireControlMapActive && MfdMapInteractions.BlockIconClick()) return false;
            if (ReliefNavigator.BlockIconClick()) return false;
            bool pointer = clickSource == MapIcon.ClickSource.Mouse;
            if (!pointer && DynamicMap.mapMaximized &&
                (Input.GetMouseButton(0) || Input.GetMouseButtonDown(0) || Input.GetMouseButtonUp(0))) return false;

            return !MfdMapInteractions.HandleUnitClick(__instance, pointer);
        }
        catch (Exception e)
        {
            PatchGuard.Report("Command.MapBoxIconClickGuard", e);
            return true;
        }
    }
}

[HarmonyPatch(typeof(DynamicMap), nameof(DynamicMap.TryGetCursorCoordinates))]
internal static class MapCursorPanelGuardPatch
{
    private static bool Prefix(ref bool __result)
    {
        try
        {
            if (StrCommanderController.SamplingCursor && !StrCommanderController.IsOverUiChrome(Input.mousePosition))
                return true;
            if (!MapUiPointer.OverControls()) return true;
            __result = false;
            return false;
        }
        catch (Exception e)
        {
            PatchGuard.Report("Command.MapCursorGuard", e);
            return true;
        }
    }
}

[HarmonyPatch]
internal static class AirbaseIconClickGuardPatch
{
    private static bool Prepare() => GameRefs.UiRefs.AirbaseMapIconClickIcon != null;
    private static MethodBase TargetMethod() => GameRefs.UiRefs.AirbaseMapIconClickIcon;

    private static bool Prefix()
    {
        try
        {
            return !StrCommanderController.ShouldBlockAirbaseClick() && !UnitControlState.IsFireControlMapActive;
        }
        catch (Exception e)
        {
            PatchGuard.Report("Command.AirbaseIconClickGuard", e);
            return true;
        }
    }
}

[HarmonyPatch]
internal static class DynamicMapJumpCameraGuardPatch
{
    private static bool Prepare() => GameRefs.UiRefs.DynamicMapJumpCameraTo != null;
    private static MethodBase TargetMethod() => GameRefs.UiRefs.DynamicMapJumpCameraTo;

    private static bool Prefix()
    {
        try
        {
            return !StrCommanderController.ShouldBlockJumpCamera() && !UnitControlState.IsFireControlMapActive;
        }
        catch (Exception e)
        {
            PatchGuard.Report("Command.DynamicMapJumpCameraGuard", e);
            return true;
        }
    }
}

[HarmonyPatch(typeof(DynamicMap), nameof(DynamicMap.DisplayExclusionZone))]
internal static class ExclusionZoneCirclePatch
{
    [HarmonyPostfix]
    private static void Postfix(DynamicMap __instance)
    {
        try
        {
            if (__instance == null) return;
            Transform layer = __instance.iconLayer != null ? __instance.iconLayer.transform : null;
            if (layer != null && layer.childCount > 0) ThreatMapOverlay.AddNativeZone(layer.GetChild(layer.childCount - 1).gameObject);
        }
        catch (Exception e)
        {
            PatchGuard.Report("Command.ExclusionZoneCircle", e);
        }
    }
}

[HarmonyPatch(typeof(MessageFeed), nameof(MessageFeed.Enqueue))]
internal static class TacticalLogFeedPatch
{
    private static void Postfix(string text)
    {
        try
        {
            if (!string.IsNullOrEmpty(text)) TacticalLog.Game(text);
        }
        catch (Exception e)
        {
            PatchGuard.Report("Command.TacticalLog", e);
        }
    }
}

[HarmonyPatch]
internal static class TacticalLogKillPatch
{
    private static MethodBase TargetMethod() => NativeRpc.KillMessage();

    [HarmonyAfter("com.marci.boscalisummer.module.radio", "com.marci.boscalisummer.module.wing")]
    private static void Prefix(PersistentID killedID, KillType killedType)
    {
        try
        {
            TacticalLog.BeginKill(killedID, killedType);
        }
        catch (Exception e)
        {
            TacticalLog.EndKill();
            PatchGuard.Report("Command.TacticalLogKill", e);
        }
    }

    private static void Postfix() => TacticalLog.EndKill();
}
