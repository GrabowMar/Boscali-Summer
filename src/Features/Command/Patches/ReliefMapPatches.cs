using System;
using HarmonyLib;
using BoscaliSummer.Features.Command.Presentation.MapUi;
using BoscaliSummer.Features.Command.Runtime;

namespace BoscaliSummer.Features.Command.Patches;

[HarmonyPatch(typeof(GridLabels), "LateUpdate")]
internal static class MfdReliefGridLabelsPatch
{
    [HarmonyPostfix]
    private static void Postfix()
    {
        try
        {
            MfdTerrainRelief.RehideNativeGrid();
        }
        catch (Exception e)
        {
            PatchGuard.Report("Command.MfdReliefGridLabels", e);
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

[HarmonyPatch(typeof(UnitMapIcon), nameof(UnitMapIcon.UpdateIcon))]
internal static class MfdReliefUnitIconPatch
{
    [HarmonyPostfix]
    [HarmonyAfter("com.marci.boscalisummer.module.wing")]
    private static void Postfix(UnitMapIcon __instance, float mapDisplayFactor)
    {
        try
        {
            if (__instance == null) return;
            MapSymbology.Apply(__instance, MfdTerrainRelief.IsDrawing);
            MfdTerrainRelief.ProjectIcon(__instance, mapDisplayFactor);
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
            mapMaximized |= MapHoldKey.ShowOverlays;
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
            if (!DynamicMap.mapMaximized && MapHoldKey.ShowOverlays &&
                SceneSingleton<MapOptions>.i != null && SceneSingleton<MapOptions>.i.showAirbaseIcon)
            {
                if (__instance.iconImage != null && !__instance.iconImage.enabled) __instance.iconImage.enabled = true;
            }
            MfdTerrainRelief.ProjectIcon(__instance, mapDisplayFactor);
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
            if (__instance == null) return;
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

[HarmonyPatch(typeof(TargetMarker), "Update")]
internal static class MfdReliefSelectedInfoPatch
{
    [HarmonyPostfix]
    private static void Postfix(TargetMarker __instance)
    {
        try
        {
            if (__instance == null) return;
            MfdTerrainRelief.FollowIcon(__instance);
        }
        catch (Exception e)
        {
            PatchGuard.Report("Command.MfdReliefSelectedInfo", e);
        }
    }
}
