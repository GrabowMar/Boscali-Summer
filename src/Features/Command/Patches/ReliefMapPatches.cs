using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Command.Presentation;
using BoscaliSummer.Features.Command.Runtime;

namespace BoscaliSummer.Features.Command.Patches;

[HarmonyPatch(typeof(GridLabels), "LateUpdate")]
internal static class MfdReliefGridLabelsPatch
{
    [HarmonyPrefix]
    private static bool Prefix(GridLabels __instance, UnityEngine.UI.Text ___gridToolTip, UnityEngine.UI.Text ___gridAircraft)
    {
        try
        {
            return !MfdTerrainRelief.UseChartGrid(__instance, ___gridToolTip, ___gridAircraft);
        }
        catch (Exception e)
        {
            PatchGuard.Report("Command.MfdReliefGridLabels", e);
            return true;
        }
    }
}

[HarmonyPatch(typeof(DynamicMap), nameof(DynamicMap.GetCursorCoordinates))]
internal static class MfdReliefMapCursorPatch
{
    [HarmonyPrefix]
    private static bool Prefix(DynamicMap __instance, ref GlobalPosition __result)
    {
        try
        {
            if (__instance == null || !MfdTerrainRelief.TryMapCursor(__instance, out GlobalPosition point)) return true;
            __result = point;
            return false;
        }
        catch (Exception e)
        {
            PatchGuard.Report("Command.MfdReliefMapCursor", e);
            return true;
        }
    }
}

[HarmonyPatch(typeof(DynamicMap), nameof(DynamicMap.IsCursorInMapRectangle))]
internal static class MfdReliefMapBoundsPatch
{
    [HarmonyPostfix]
    private static void Postfix(DynamicMap __instance, ref bool __result)
    {
        try
        {
            if (__instance != null && MfdTerrainRelief.IsDrawing) __result &= MfdTerrainRelief.CursorInTerrain(__instance);
        }
        catch (Exception e)
        {
            PatchGuard.Report("Command.MfdReliefMapBounds", e);
        }
    }
}

/// <summary>
/// Patches UnitMapIcon.UpdateIcon: hides vehicle icons that belong to a battle group when a commander zooms out, enlarges
/// icons on the quick map, and places icons on the relief.
/// </summary>
[HarmonyPatch(typeof(UnitMapIcon), nameof(UnitMapIcon.UpdateIcon))]
internal static class MfdReliefUnitIconPatch
{
    private const float ClusterMinMetersPerPixel = 28f;
    private const float QuickMapIconGrowth = 1.35f;
    private static readonly HashSet<UnitMapIcon> clusteredHidden = new HashSet<UnitMapIcon>(256);
    private static readonly List<UnitMapIcon> flushScratch = new List<UnitMapIcon>(256);
    private static int clusterFrame = -1;
    private static bool clusterActive;
    private static bool wasClusterActive;

    private static float EstimateMetersPerPixel()
    {
        if (MfdTerrainRelief.IsDrawing)
            return MfdTerrainRelief.MetresPerViewportPixel();
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (map == null || map.mapImage == null || map.mapDisplayFactor <= 0f) return 0f;
        float scaleX = Mathf.Abs(map.mapImage.transform.lossyScale.x);
        Canvas canvas = map.maximizedMapCanvas;
        float canvasScale = canvas != null && canvas.scaleFactor > 0.001f ? canvas.scaleFactor : 1f;
        float pxPerMeter = map.mapDisplayFactor * (scaleX / canvasScale);
        return pxPerMeter > 1e-6f ? 1f / pxPerMeter : 0f;
    }

    private static void RefreshClusterState()
    {
        int frame = Time.frameCount;
        if (frame == clusterFrame) return;
        clusterFrame = frame;
        clusterActive = DynamicMap.mapMaximized
            && CommandOverlayState.IsCommanderActive
            && CommandOverlayState.ClusterUnitIcons
            && WarState.Available
            && EstimateMetersPerPixel() >= ClusterMinMetersPerPixel;
        if (wasClusterActive && !clusterActive && clusteredHidden.Count > 0)
            FlushClustered();
        wasClusterActive = clusterActive;
    }

    internal static void Reset()
    {
        clusteredHidden.Clear();
        flushScratch.Clear();
        clusterFrame = -1;
        clusterActive = false;
        wasClusterActive = false;
    }

    internal static void FlushClustered()
    {
        if (clusteredHidden.Count == 0) return;
        flushScratch.Clear();
        foreach (UnitMapIcon icon in clusteredHidden)
            flushScratch.Add(icon);
        clusteredHidden.Clear();
        clusterActive = false;
        wasClusterActive = false;
        clusterFrame = Time.frameCount;

        DynamicMap map = SceneSingleton<DynamicMap>.i;
        Transform mapTf = map != null && map.mapImage != null ? map.mapImage.transform : null;
        float factor = map != null ? map.mapDisplayFactor : 0f;
        float invScale = mapTf != null ? 1f / Mathf.Max(0.01f, Mathf.Abs(mapTf.localScale.x)) : 1f;
        bool maximized = DynamicMap.mapMaximized;

        for (int i = 0; i < flushScratch.Count; i++)
        {
            UnitMapIcon icon = flushScratch[i];
            if (icon == null || icon.iconImage == null) continue;
            if (icon.unit == null || icon.unit.disabled)
            {
                icon.iconImage.enabled = false;
                icon.iconImage.raycastTarget = false;
                MapSymbology.Sync(icon);
                continue;
            }
            bool visible = map == null || map.HQ == null || icon.unit.NetworkHQ == map.HQ ||
                (icon.trackingInfo != null && icon.trackingInfo.Observed());
            icon.iconImage.enabled = visible;
            icon.iconImage.raycastTarget = visible;
            if (visible && mapTf != null && factor > 0f)
                icon.UpdateIcon(factor, invScale, mapTf, maximized);
            else
                MapSymbology.Sync(icon);
        }
        flushScratch.Clear();
    }

    [HarmonyPrefix]
    private static bool Prefix(UnitMapIcon __instance)
    {
        try
        {
            if (!MfdTerrainRelief.IsDrawing && !MapTool.QuickMapActive && !DynamicMap.mapMaximized && clusteredHidden.Count == 0)
                return true;
            RefreshClusterState();
            if (!clusterActive && clusteredHidden.Count == 0) return true;
            if (__instance == null || __instance.iconImage == null || __instance.unit == null)
                return true;

            bool shouldCluster = clusterActive
                && __instance.unit is GroundVehicle gv
                && !gv.disabled
                && !__instance.isSelected
                && WarState.IsClusteredGroundUnit(gv.persistentID.Id)
                && !UnitControlState.IsUnitPossessed(gv.persistentID);

            if (shouldCluster)
            {
                bool newlyHidden = clusteredHidden.Add(__instance);
                if (newlyHidden || __instance.iconImage.enabled || __instance.iconImage.raycastTarget)
                {
                    __instance.iconImage.enabled = false;
                    __instance.iconImage.raycastTarget = false;
                    MapSymbology.Sync(__instance);
                }
                return false;
            }

            if (clusteredHidden.Count > 0 && clusteredHidden.Remove(__instance))
            {
                __instance.iconImage.enabled = true;
                __instance.iconImage.raycastTarget = true;
            }
            return true;
        }
        catch (Exception e)
        {
            PatchGuard.Report("Command.MfdReliefUnitIconCluster", e);
            return true;
        }
    }

    [HarmonyPostfix]
    [HarmonyAfter("com.marci.boscalisummer.module.wing")]
    private static void Postfix(UnitMapIcon __instance, float mapDisplayFactor, bool __runOriginal)
    {
        try
        {
            if (__instance == null) return;
            bool drawingRelief = MfdTerrainRelief.IsDrawing;
            bool quickMap = MapTool.QuickMapActive;
            if (!drawingRelief && !quickMap && !DynamicMap.mapMaximized && clusteredHidden.Count == 0) return;
            // The V map's square is much larger than the minimap these icons are sized for. The game has just set
            // the scale afresh, so this cannot compound; a skipped update leaves it alone.
            if (__runOriginal && quickMap && __instance.iconImage != null)
                __instance.iconImage.transform.localScale *= QuickMapIconGrowth;
            if (clusteredHidden.Count > 0 && __instance.iconImage != null && !__instance.iconImage.enabled && clusteredHidden.Contains(__instance))
                return;
            MapSymbology.Apply(__instance, drawingRelief);
            if (drawingRelief) MfdTerrainRelief.ProjectIcon(__instance, mapDisplayFactor);
        }
        catch (Exception e)
        {
            PatchGuard.Report("Command.MfdReliefUnitIcon", e);
        }
    }
}

[HarmonyPatch(typeof(AirbaseMapIcon), nameof(AirbaseMapIcon.UpdateIcon))]
internal static class MfdReliefAirbaseIconPatch
{
    [HarmonyPrefix]
    private static void Prefix(ref bool mapMaximized)
    {
        try
        {
            mapMaximized |= MapHoldKey.ShowAirfields;
        }
        catch (Exception e)
        {
            PatchGuard.Report("Command.MfdReliefAirbaseIconPre", e);
        }
    }

    [HarmonyPostfix]
    private static void Postfix(AirbaseMapIcon __instance, float mapDisplayFactor)
    {
        try
        {
            if (__instance == null) return;
            if (!DynamicMap.mapMaximized && MapHoldKey.ShowAirfields &&
                SceneSingleton<MapOptions>.i != null && SceneSingleton<MapOptions>.i.showAirbaseIcon)
            {
                if (__instance.iconImage != null && !__instance.iconImage.enabled) __instance.iconImage.enabled = true;
            }
            if (MfdTerrainRelief.IsDrawing) MfdTerrainRelief.ProjectIcon(__instance, mapDisplayFactor);
        }
        catch (Exception e)
        {
            PatchGuard.Report("Command.MfdReliefAirbaseIcon", e);
        }
    }
}

[HarmonyPatch(typeof(ObjectiveMarker), nameof(ObjectiveMarker.UpdateMarker))]
internal static class MfdReliefObjectivePatch
{
    [HarmonyPostfix]
    private static void Postfix(ObjectiveMarker __instance)
    {
        try
        {
            if (__instance == null || (!MfdTerrainRelief.IsDrawing && !MapTool.QuickMapActive)) return;
            MfdTerrainRelief.HaloObjective(__instance);
            MfdTerrainRelief.ProjectMarker(__instance.transform,
                SceneSingleton<DynamicMap>.i != null ? SceneSingleton<DynamicMap>.i.mapDisplayFactor : 0f);
        }
        catch (Exception e)
        {
            PatchGuard.Report("Command.MfdReliefObjective", e);
        }
    }
}
