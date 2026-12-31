using System;
using System.Collections.Generic;
using HarmonyLib;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.World.Domain;
using BoscaliSummer.Features.World.Runtime;
using BoscaliSummer.Features.World.Visuals;

namespace BoscaliSummer.Features.World.Patches;

// Moonlight comes from where the mod's sky shows the moon.
[HarmonyPatch(typeof(LevelInfo), nameof(LevelInfo.SetMoonPhase))]
internal static class MoonPlacePatch
{
    [HarmonyPostfix]
    private static void Postfix(LevelInfo __instance)
    {
        if (!AtmosphereSky.Shown) return;
        try
        {
            Transform axis = __instance.moonAxis.transform;
            axis.rotation = Quaternion.FromToRotation(-__instance.moon.transform.forward, AtmosphereSky.Places(__instance).Vela) * axis.rotation;
        }
        catch (Exception e) { PatchGuard.Report("Sky.MoonPlace", e); }
    }
}

[HarmonyPatch(typeof(Encyclopedia), "AfterLoad", new Type[] { })]
internal static class SeaEncyclopediaPatch
{
    private static void Prefix(Encyclopedia __instance)
    {
        try
        {
            if (__instance != null && __instance.ships != null)
                __instance.ships.RemoveAll(d => d != null && (d.jsonKey == "BS_OilRig" || d.jsonKey == "BS_SeaFort" || d.jsonKey == ClauseNineLayout.Key || d.jsonKey == FathomLayout.Key || d.jsonKey == CitadelLayout.Key || d.jsonKey == CaretLayout.Key || d.jsonKey == CommaLayout.Key));
        }
        catch (Exception e) { PatchGuard.Report("SeaStructures.EncyclopediaPrefix", e); }
    }

    [HarmonyBefore("com.nikkorap.blueprinter")]
    private static void Postfix(Encyclopedia __instance)
    {
        try { SeaTemplates.EnsureDefinitions(__instance); }
        catch (Exception e) { PatchGuard.Report("SeaStructures.Definitions", e); }
        try { ClauseNine.EnsureDefinitions(__instance); }
        catch (Exception e) { PatchGuard.Report("ClauseNine.Definitions", e); }
        try { Fathom.EnsureDefinitions(__instance); }
        catch (Exception e) { PatchGuard.Report("Fathom.Definitions", e); }
        try { Citadel.EnsureDefinitions(__instance); }
        catch (Exception e) { PatchGuard.Report("Citadel.Definitions", e); }
        try { Comma.EnsureDefinitions(__instance); }
        catch (Exception e) { PatchGuard.Report("Comma.Definitions", e); }
        try { Caret.EnsureDefinitions(__instance); }
        catch (Exception e) { PatchGuard.Report("Caret.Definitions", e); }
    }
}

[HarmonyPatch(typeof(NetworkManagerNuclearOption), "RegisterPrefabs")]
internal static class SeaPrefabPatch
{
    private static void Postfix()
    {
        try { SeaTemplates.EnsureRegistered(force: true); }
        catch (Exception e) { PatchGuard.Report("SeaStructures.RegisterPrefabs", e); }
        try { ClauseNine.RegisterPrefab(); }
        catch (Exception e) { PatchGuard.Report("ClauseNine.RegisterPrefab", e); }
        try { Fathom.RegisterPrefab(); }
        catch (Exception e) { PatchGuard.Report("Fathom.RegisterPrefab", e); }
        try { Citadel.RegisterPrefab(); }
        catch (Exception e) { PatchGuard.Report("Citadel.RegisterPrefab", e); }
        try { Comma.RegisterPrefab(); }
        catch (Exception e) { PatchGuard.Report("Comma.RegisterPrefab", e); }
        try { Caret.RegisterPrefab(); }
        catch (Exception e) { PatchGuard.Report("Caret.RegisterPrefab", e); }
    }
}

// The game takes a ship that is under water for sunk. A Fathom has her own rule.
[HarmonyPatch(typeof(Ship), "CheckShipBuoyancy")]
internal static class FathomAfloatPatch
{
    [HarmonyPrefix]
    private static bool Prefix(Ship __instance)
    {
        try
        {
            if (!__instance.TryGetComponent(out FathomRig rig)) return true;
            if (__instance.disabled || GameManager.gameState == GameState.Encyclopedia || !rig.Lost) return false;
            __instance.Networkdisabled = true;
            __instance.ReportKilled();
            return false;
        }
        catch (Exception e) { PatchGuard.Report("Fathom.Afloat", e); return true; }
    }
}

// Her missiles start under water, with the motor off,
[HarmonyPatch(typeof(Missile), "StartMissile")]
internal static class FathomMissilePatch
{
    [HarmonyPostfix]
    private static void Postfix(Missile __instance)
    {
        try { ColdLaunch.Begin(__instance); }
        catch (Exception e) { PatchGuard.Report("Fathom.Missile", e); }
    }
}

// where the game would brake any other missile and put its motor out.
[HarmonyPatch(typeof(Missile), "DetectCollisions")]
internal static class FathomWaterPatch
{
    [HarmonyPrefix]
    private static bool Prefix(Missile __instance) => ColdLaunch.Rising.Count == 0 || !ColdLaunch.Rising.Contains(__instance);
}

// Clause Nine has one strip for everything and no wires: only a plane that can stop on its brakes is sent there,
[HarmonyPatch(typeof(Airbase.Runway), nameof(Airbase.Runway.IsSuitable))]
internal static class ClauseNineStopPatch
{
    [HarmonyPostfix]
    private static void Postfix(Airbase.Runway __instance, RunwayQuery query, ref bool __result)
    {
        try
        {
            if (__result && __instance.Landing && ClauseNine.IsHers(__instance.airbase))
            {
                Unit ship = __instance.airbase.attachedUnit;
                float headwind = -Vector3.Dot(NetworkSceneSingleton<LevelInfo>.i.GetWind(), ship.transform.forward);
                __result = ClauseNineLayout.Stops(query.LandingSpeed - headwind, ship.speed, __instance.Length);
            }
        }
        catch (Exception e) { PatchGuard.Report("ClauseNine.Stop", e); }
    }
}

// it goes round again when somebody stands in its way (the game only looks for other landing planes),
[HarmonyPatch(typeof(AIPilotLandingState), nameof(AIPilotLandingState.StabilizedApproach))]
internal static class ClauseNineGoAroundPatch
{
    [HarmonyPostfix]
    private static void Postfix(AIPilotLandingState __instance, bool checkMode)
    {
        try
        {
            if (checkMode && __instance.landingMode == AIPilotLandingState.LandingMode.Stabilized_Approach && ClauseNine.IsHers(__instance.airbase) &&
                FastMath.InRange(__instance.runwayUsage.GetTouchdownPoint(), __instance.aircraft.GlobalPosition(), 500f) &&
                ClauseNine.StripTaken(__instance.airbase, __instance.aircraft))
                __instance.SwitchMode(AIPilotLandingState.LandingMode.Aborting_Landing);
        }
        catch (Exception e) { PatchGuard.Report("ClauseNine.GoAround", e); }
    }
}

// and no aircraft comes up in front of it.
[HarmonyPatch(typeof(Hangar), nameof(Hangar.CanSpawnAircraft))]
internal static class ClauseNineSpawnPatch
{
    [HarmonyPostfix]
    private static void Postfix(Hangar __instance, ref bool __result)
    {
        try
        {
            if (__result && ClauseNine.IsHers(__instance.parentAirbase))
                __result = !ClauseNine.PlaneLanding(__instance.parentAirbase) &&
                    (__instance.elevator || !ClauseNine.StripTaken(__instance.parentAirbase));
        }
        catch (Exception e) { PatchGuard.Report("ClauseNine.Spawn", e); }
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

// Stopped on the deck of the ship the pilot lives on, the eject key climbs out.
[HarmonyPatch(typeof(Aircraft), nameof(Aircraft.StartEjectionSequence))]
internal static class ClimbOutPatch
{
    private static bool Prefix(Aircraft __instance)
    {
        try { return !ClauseNineAboard.ClimbsOut(__instance); }
        catch (Exception e) { PatchGuard.Report("ClauseNine.ClimbOut", e); return true; }
    }
}

[HarmonyPatch(typeof(Aircraft), nameof(Aircraft.SetComplexPhysics))]
internal static class ParkedAircraftPatch
{
    private static bool Prefix(Aircraft __instance)
    {
        try { return !ClauseNineAboard.IsParked(__instance); }
        catch (Exception e) { PatchGuard.Report("ClauseNine.Parked", e); return true; }
    }
}

// Her engine room and her shops lie below the waterline and are dry: no murk, no muffled ears there.
[HarmonyPatch(typeof(CameraStateManager), nameof(CameraStateManager.IsUnderwater))]
internal static class DryBelowDeckPatch
{
    private static void Postfix(CameraStateManager __instance, ref bool __result)
    {
        try { if (__result && ClauseNineView.Dry(__instance.transform.position)) __result = false; }
        catch (Exception e) { PatchGuard.Report("ClauseNine.Dry", e); }
    }
}

// The game redraws its sky reflection every second: about 1,100 objects around one fixed point of the map, six faces, five slow frames
// each time. The clouds hold still, so only its light changes what it shows: it is drawn again for a change of light or weather
// (SkyReflectionCadence).
[HarmonyPatch(typeof(NuclearOption.ReflectionProbeManager), nameof(NuclearOption.ReflectionProbeManager.UpdateReflectionProbe))]
internal static class SkyReflectionPatch
{
    private static ReflectionProbe drawn;
    private static int seen, since, lit;

    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) => instructions.MethodReplacer(
        GameRefs.NativeCore.ReflectionProbeRenderProbe, AccessTools.Method(typeof(SkyReflectionPatch), nameof(Render)));

    private static int Render(ReflectionProbe probe)
    {
        if (probe != drawn) { drawn = probe; seen = 0; since = SkyReflectionCadence.MostSeconds; }
        int now = Lighting();
        if (!SkyReflectionCadence.Due(++seen, ++since, now != lit)) return 0;
        lit = now;
        since = 0;
        return probe.RenderProbe();
    }

    // What lights the reflected scene, in steps too small to see: sun or moon, ambient and fog, the weather and a flash.
    private static int Lighting()
    {
        LevelInfo level = LevelInfo.i;
        if (level == null) return 0;
        WeatherLight light = WeatherLighting.Resolve(level);
        float flash = WeatherState.StormFlash.w;
        if (WeatherState.TryGetNuclearFlash(Time.time, out Vector4 nuke)) flash = Mathf.Max(flash, nuke.w);
        return HashCode.Combine(
            HashCode.Combine(Steps(light.Direction, 80f), Steps((Vector4)light.Colour, 50f), Steps((Vector4)RenderSettings.fogColor, 50f),
                Steps((Vector4)RenderSettings.ambientSkyColor, 50f)),
            HashCode.Combine(Mathf.RoundToInt(Mathf.Log(Mathf.Max(RenderSettings.fogDensity, 1e-9f)) * 20f),
                Mathf.RoundToInt(level.conditions * 50f), Mathf.RoundToInt(level.cloudHeight / 50f),
                Mathf.RoundToInt(flash * 50f)));
    }

    private static int Steps(Vector3 value, float per) =>
        HashCode.Combine(Mathf.RoundToInt(value.x * per), Mathf.RoundToInt(value.y * per), Mathf.RoundToInt(value.z * per));
}
