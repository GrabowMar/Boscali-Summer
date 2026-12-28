using System;
using System.Reflection;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using BoscaliSummer.Features.Airframes.Runtime;
using HarmonyLib;

namespace BoscaliSummer.Features.Airframes.Patches;

[HarmonyPatch]
internal static class Fs9LiveryPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.UnitPartSetLivery;

    [HarmonyPrepare]
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static bool Prefix(UnitPart __instance)
    {
        if (!MissionProfile.AllowsModule(Fs9Domain.Subsystem)) return true;
        try
        {
            if (__instance == null || !(__instance.parentUnit is Aircraft ac) || !Fs9Template.Is(ac) || !Fs9Visuals.Owns(__instance))
                return true;
            Fs9Visuals.PaintPart(__instance, ac.NetworkLiveryKey);
            return false;
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(Fs9LiveryPatch), e);
            return true;
        }
    }
}

/// <summary>The HUD's engine gauge looks for a part by its name; the Lawin's engine sits on the aircraft itself.</summary>
[HarmonyPatch]
internal static class Fs9EngineTelemetryPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.EngineTelemetryStart;

    [HarmonyPrepare]
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static void Prefix(EngineTelemetry __instance)
    {
        try
        {
            CombatHUD hud = SceneSingleton<CombatHUD>.i;
            if (__instance != null && hud != null && Fs9Template.Is(hud.aircraft)) __instance.engineName = hud.aircraft.gameObject.name;
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(Fs9EngineTelemetryPatch), e);
        }
    }
}
