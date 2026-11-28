using System;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Core.Util;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation.MapUi
{
    internal static partial class MfdTerrainRelief
    {
        private static void HideNativeGrid()
        {
            if (owner?.gridLabels == null) return;
            Transform labels = owner.gridLabels.transform;
            for (int i = 0; i < labels.childCount; i++)
            {
                GameObject child = labels.GetChild(i).gameObject;

                if (!nativeGrid.ContainsKey(child))
                {
                    if (otherLabels.Contains(child)) continue;
                    if (!child.name.StartsWith("mapGrid_", StringComparison.Ordinal) &&
                        child.name != "MajorParent" && child.name != "MinorParent")
                    {
                        otherLabels.Add(child);
                        continue;
                    }
                    nativeGrid.Add(child, child.activeSelf);
                }
                if (child.activeSelf) child.SetActive(false);
            }
        }

        internal static void RehideNativeGrid()
        {
            if (IsDrawing) HideNativeGrid();
        }

        private static void CaptureFieldLayers()
        {
            if (owner == null || owner.mapImage == null) return;
            if (controlImage == null)
            {
                Transform child = owner.mapImage.transform.Find("ComSectorGridOverlay");
                if (child != null)
                {
                    controlImage = child.GetComponent<RawImage>();
                    if (controlImage != null) controlWasEnabled = controlImage.enabled;
                }
            }
            bool controlOn = controlImage != null && controlImage.texture != null &&
                controlImage.gameObject.activeInHierarchy && Plugin.Settings.Command.FrontlinesOverlay.Value;
            foreach (MeshRenderer renderer in controlRenderers)
                if (renderer.enabled != controlOn) { renderer.enabled = controlOn; nextRender = 0f; }
            if (controlOn && controlMaterial.mainTexture != controlImage.texture)
            {
                controlMaterial.mainTexture = controlImage.texture;
                seaControlMaterial.mainTexture = controlImage.texture;
            }
            if (controlImage != null && controlImage.enabled) controlImage.enabled = false;
        }
    }

    [HarmonyPatch(typeof(GridLabels), "LateUpdate")]
    internal static class MfdReliefGridLabelsPatch
    {
        [HarmonyPostfix]
        private static void Postfix() => MfdTerrainRelief.RehideNativeGrid();
    }

    [HarmonyPatch(typeof(DynamicMap), nameof(DynamicMap.GetCursorCoordinates))]
    internal static class MfdReliefMapCursorPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(DynamicMap __instance, ref GlobalPosition __result)
        {
            if (!MfdTerrainRelief.TryMapCursor(__instance, out GlobalPosition point)) return true;
            __result = point;
            return false;
        }
    }

    [HarmonyPatch(typeof(DynamicMap), nameof(DynamicMap.IsCursorInMapRectangle))]
    internal static class MfdReliefMapBoundsPatch
    {
        [HarmonyPostfix]
        private static void Postfix(DynamicMap __instance, ref bool __result)
        {
            if (MfdTerrainRelief.IsDrawing) __result &= MfdTerrainRelief.CursorInTerrain(__instance);
        }
    }

    [HarmonyPatch(typeof(UnitMapIcon), nameof(UnitMapIcon.UpdateIcon))]
    internal static class MfdReliefUnitIconPatch
    {
        [HarmonyPostfix]
        [HarmonyAfter("com.marci.boscalisummer.module.wing")]
        private static void Postfix(UnitMapIcon __instance, float mapDisplayFactor)
        {
            MapSymbology.Apply(__instance, MfdTerrainRelief.IsDrawing);
            MfdTerrainRelief.ProjectIcon(__instance, mapDisplayFactor);
        }
    }

    [HarmonyPatch(typeof(AirbaseMapIcon), nameof(AirbaseMapIcon.UpdateIcon))]
    internal static class MfdReliefAirbaseIconPatch
    {
        [HarmonyPrefix]
        private static void Prefix(ref bool mapMaximized) => mapMaximized |= Runtime.MapHoldKey.ShowOverlays;

        [HarmonyPostfix]
        private static void Postfix(AirbaseMapIcon __instance, float mapDisplayFactor)
        {
            if (!DynamicMap.mapMaximized && Runtime.MapHoldKey.ShowOverlays &&
                SceneSingleton<MapOptions>.i != null && SceneSingleton<MapOptions>.i.showAirbaseIcon)
            {
                if (__instance.iconImage != null && !__instance.iconImage.enabled) __instance.iconImage.enabled = true;
            }
            MfdTerrainRelief.ProjectIcon(__instance, mapDisplayFactor);
        }
    }

    [HarmonyPatch(typeof(ObjectiveMarker), nameof(ObjectiveMarker.UpdateMarker))]
    internal static class MfdReliefObjectivePatch
    {
        [HarmonyPostfix]
        private static void Postfix(ObjectiveMarker __instance) =>
            MfdTerrainRelief.ProjectMarker(__instance.transform,
                SceneSingleton<DynamicMap>.i?.mapDisplayFactor ?? 0f);
    }

    [HarmonyPatch(typeof(TargetMarker), "Update")]
    internal static class MfdReliefSelectedInfoPatch
    {
        [HarmonyPostfix]
        private static void Postfix(TargetMarker __instance) => MfdTerrainRelief.FollowIcon(__instance);
    }
}
