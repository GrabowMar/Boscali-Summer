using System;
using HarmonyLib;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Features.World.Runtime;

namespace BoscaliSummer.Features.World.Patches;

[HarmonyPatch(typeof(Encyclopedia), "AfterLoad", new Type[] { })]
internal static class SeaEncyclopediaPatch
{
    private static void Prefix(Encyclopedia __instance)
    {
        try
        {
            if (__instance != null && __instance.ships != null)
                __instance.ships.RemoveAll(d => d != null && (d.jsonKey == "BS_OilRig" || d.jsonKey == "BS_SeaFort"));
        }
        catch (Exception e) { PatchGuard.Report("SeaStructures.EncyclopediaPrefix", e); }
    }

    [HarmonyBefore("com.nikkorap.blueprinter")]
    private static void Postfix(Encyclopedia __instance)
    {
        try { SeaTemplates.EnsureDefinitions(__instance); }
        catch (Exception e) { PatchGuard.Report("SeaStructures.Definitions", e); }
    }
}

[HarmonyPatch(typeof(NetworkManagerNuclearOption), "RegisterPrefabs")]
internal static class SeaPrefabPatch
{
    private static void Postfix()
    {
        try { SeaTemplates.EnsureRegistered(force: true); }
        catch (Exception e) { PatchGuard.Report("SeaStructures.RegisterPrefabs", e); }
    }
}

[HarmonyPatch(typeof(InfoPanel_Faction), "SetupList")]
internal static class SeaFacilityCategoryPatch
{
    private static void Postfix(InfoPanel_Faction __instance, string typeName)
    {
        try
        {
            if (__instance == null || typeName != "Ships") return;
            string row = "Item_" + SeaFacility.PlatformType;
            foreach (InfoPanel_ItemPrefab entry in __instance.GetComponentsInChildren<InfoPanel_ItemPrefab>(true))
                if (entry.name == row) entry.SetTextIcon(SeaFacility.CategoryLabel,
                    GameAssets.i != null ? GameAssets.i.hangarSprite_helipad : null, fit: true);
        }
        catch (Exception e) { PatchGuard.Report("SeaStructures.FacilityCategory", e); }
    }
}

[HarmonyPatch(typeof(IRSeeker), "IRLockCheck")]
internal static class CloudSeekerPatch
{
    internal const float BreakChancePerCheck = 0.12f;

    [HarmonyPostfix]
    private static void Postfix(IRSeeker __instance, Missile ___missile, Unit ___targetUnit, ref bool __result)
    {
        try
        {
            if (!__result || __instance == null || ___missile == null || !___missile.IsServer || !___missile.LocalSim ||
                !(___targetUnit is Aircraft aircraft) || aircraft == null || aircraft.disabled) return;
            WeatherManager weather = WeatherManager.Live;
            if (weather == null || !weather.IsEnabled ||
                !weather.CloudBetween(___missile.GlobalPosition(), aircraft.GlobalPosition()) ||
                UnityEngine.Random.value >= BreakChancePerCheck) return;
            __instance.LoseLock();
            __result = false;
        }
        catch (Exception e) { PatchGuard.Report("Weather.CloudSeeker", e); }
    }
}

// Rain between a radar and its target weakens the return. The game's signal falls as range / distance, so a longer distance is a shorter range.
[HarmonyPatch(typeof(Radar), nameof(Radar.CanSeeRadarReturn))]
internal static class RainRadarPatch
{
    [HarmonyPrefix]
    private static void Prefix(Radar __instance, IRadarReturn radarReturn, ref float dist)
    {
        try
        {
            if (__instance == null) return;
            WeatherManager weather = WeatherManager.Live;
            if (weather == null || !weather.IsEnabled || !(radarReturn is Unit target) || target == null) return;
            dist /= weather.RadarRange(__instance.transform.GlobalPosition(), target.GlobalPosition());
        }
        catch (Exception e) { PatchGuard.Report("Weather.RainRadar", e); }
    }
}
