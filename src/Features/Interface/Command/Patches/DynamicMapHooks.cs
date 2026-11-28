using System;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Features.Command.Presentation.MapUi;

namespace BoscaliSummer.Features.Command.Patches
{
    [HarmonyPatch(typeof(DynamicMap), "Maximize")]
    internal static class DynamicMapMaximizePatch
    {
        public static event Action OnMaximized;

        private static void Postfix()
        {
            if (DynamicMap.mapMaximized) OnMaximized?.Invoke();
        }
    }

    [HarmonyPatch(typeof(DynamicMap), "Minimize")]
    internal static class DynamicMapMinimizePatch
    {
        public static event Action OnMinimized;

        private static void Postfix()
        {
            OnMinimized?.Invoke();
        }
    }

    [HarmonyPatch(typeof(DynamicMap), "MapControls")]
    internal static class MapControlsPanelGuardPatch
    {
        [HarmonyAfter("com.marci.boscalisummer.module.wing")]
        private static bool Prefix(DynamicMap __instance)
        {
            if (MfdMapInteractions.BlockNativeControls(__instance)) return false;
            if (!MapUiPointer.OverControls()) return true;
            if (Input.mouseScrollDelta.y != 0f) return false;
            return !Input.GetMouseButton(0) && !Input.GetMouseButton(1);
        }

        private static void Postfix(DynamicMap __instance) => MfdTerrainRelief.PinNative(__instance);
    }

    [HarmonyPatch(typeof(UnitMapIcon), nameof(UnitMapIcon.ClickIcon))]
    internal static class MapBoxIconClickGuardPatch
    {
        [HarmonyAfter("com.marci.boscalisummer.module.wing")]
        private static bool Prefix(UnitMapIcon __instance, MapIcon.ClickSource clickSource)
        {
            if (MfdMapInteractions.BlockIconClick() || ReliefNavigator.BlockIconClick()) return false;
            bool pointer = clickSource == MapIcon.ClickSource.Mouse;
            if (!pointer && DynamicMap.mapMaximized &&
                (Input.GetMouseButton(0) || Input.GetMouseButtonDown(0) || Input.GetMouseButtonUp(0))) return false;

            return !MfdMapInteractions.HandleUnitClick(__instance, pointer);
        }
    }

    [HarmonyPatch(typeof(DynamicMap), nameof(DynamicMap.TryGetCursorCoordinates))]
    internal static class MapCursorPanelGuardPatch
    {
        private static bool Prefix(ref bool __result)
        {
            if (!MapUiPointer.OverControls()) return true;
            __result = false;
            return false;
        }
    }
}
