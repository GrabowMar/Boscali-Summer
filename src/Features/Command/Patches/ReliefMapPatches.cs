using HarmonyLib;
using BoscaliSummer.Features.Command.Presentation.MapUi;
using BoscaliSummer.Features.Command.Runtime;

namespace BoscaliSummer.Features.Command.Patches;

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
    private static void Prefix(ref bool mapMaximized) => mapMaximized |= MapHoldKey.ShowOverlays;

    [HarmonyPostfix]
    private static void Postfix(AirbaseMapIcon __instance, float mapDisplayFactor)
    {
        if (!DynamicMap.mapMaximized && MapHoldKey.ShowOverlays &&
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
    private static void Postfix(ObjectiveMarker __instance)
    {
        MfdTerrainRelief.HaloObjective(__instance);
        MfdTerrainRelief.ProjectMarker(__instance.transform,
            SceneSingleton<DynamicMap>.i != null ? SceneSingleton<DynamicMap>.i.mapDisplayFactor : 0f);
    }
}

[HarmonyPatch(typeof(TargetMarker), "Update")]
internal static class MfdReliefSelectedInfoPatch
{
    [HarmonyPostfix]
    private static void Postfix(TargetMarker __instance) => MfdTerrainRelief.FollowIcon(__instance);
}
