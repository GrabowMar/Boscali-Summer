using System;
using System.Collections.Generic;
using System.Reflection;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using BoscaliSummer.Features.Airframes.Runtime;
using HarmonyLib;
using NuclearOption.SavedMission;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Patches;

[HarmonyPatch]
internal static class Uc48LiveryPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.UnitPartSetLivery;

    [HarmonyPrepare]
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static bool Prefix(UnitPart __instance)
    {
        try
        {
            if (__instance == null || !(__instance.parentUnit is Aircraft ac) || !Uc48Template.Is(ac)) return true;
            if (ac.TryGetComponent(out Uc48LiverySwapper swapper) && swapper != null) swapper.SyncFromNetworkKey();
            return false;
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(Uc48LiveryPatch), e);
            return true;
        }
    }
}

// The wheels are bolted on: whatever the gear lever says, they stay down.
[HarmonyPatch(typeof(LandingGear), nameof(LandingGear.LandingGear_OnSetGear))]
internal static class Uc48FixedGearPatch
{
    [HarmonyPrefix]
    private static void Prefix(LandingGear __instance, ref Aircraft.OnSetGear e)
    {
        try
        {
            if (Uc48Template.Is(__instance.aircraft)) e.gearState = LandingGear.GearState.LockedExtended;
        }
        catch (Exception ex)
        {
            PatchGuard.Report(nameof(Uc48FixedGearPatch), ex);
        }
    }
}

// The AI flies presets only, and of those the ones it can use: its own picker takes no cargo at all.
[HarmonyPatch]
internal static class Uc48AiLoadoutPatch
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(AircraftParameters), nameof(AircraftParameters.GetRandomStandardLoadout));
    }

    [HarmonyPostfix]
    private static void Postfix(AircraftDefinition definition, FactionHQ hq, ref StandardLoadout __result)
    {
        try
        {
            if (definition != null && definition.jsonKey == Uc48Template.Key) __result = Uc48Weapons.ForAi(definition, hq);
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(Uc48AiLoadoutPatch), e);
        }
    }
}

// The game's pilot rolls to a far exit at up to 35 m/s. The Bustard flies at that speed: it hopped, and fell on its nose wheel.
[HarmonyPatch(typeof(AIPilotLandingState), "TouchedDown")]
internal static class Uc48AiRolloutPatch
{
    private const float RolloutSpeed = 18f;

    [HarmonyPostfix]
    private static void Postfix(Aircraft ___aircraft, ControlInputs ___controlInputs)
    {
        if (!Uc48Template.Is(___aircraft) || ___aircraft.speed < RolloutSpeed) return;
        ___controlInputs.throttle = 0f;
        ___controlInputs.brake = 1f;
    }
}

// The game points the nose at the runway. Without power the Bustard's blown wing sinks nine degrees below its nose, so one flew into a hill:
// its pilots steer by the path instead, less steep the closer the ground, down to one metre per second at the wheels.
[HarmonyPatch(typeof(AutopilotPlane), nameof(AutopilotPlane.AutoAim))]
internal static class Uc48AiDescentPatch
{
    [HarmonyPrefix]
    private static void Prefix(Aircraft ___aircraft, ref GlobalPosition toDestination, ref bool aimVelocity, ref float bankAllowed, bool followTerrain, ref float altitudeHold)
    {
        bool lawin = Fs9Template.Is(___aircraft);
        if (!lawin && !Uc48Template.Is(___aircraft) || ___aircraft.Player != null || ___aircraft.radarAlt < 1f || ___aircraft.pilots.Length == 0
            || ___aircraft.pilots[0].currentState is not AIPilotLandingState) return;
        // The game's flare made the Lawin climb, slow down and fall on the runway: it glides the last 60 m on this path. With the throttle open it goes around.
        if (lawin && !(___aircraft.radarAlt < 60f && ___aircraft.gearDeployed && ___aircraft.GetInputs().throttle < .5f)) return;
        GlobalPosition from = ___aircraft.GlobalPosition();
        float height = ___aircraft.radarAlt, slope = Mathf.Min(.2f, (1f + height * .15f) / Mathf.Max(___aircraft.speed, 30f));
        Vector3 way = toDestination - from;
        float down = -new Vector2(way.x, way.z).magnitude * slope;
        way.y = lawin ? down : Mathf.Max(way.y, down);
        toDestination = from + way;
        aimVelocity = true;
        bankAllowed = Mathf.Min(bankAllowed, 40f);
        if (followTerrain) altitudeHold = Mathf.Max(altitudeHold, height - 600f * slope);
    }
}

[HarmonyPatch]
internal static class Uc48AiPickPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.WeaponManagerSelectAiAircraftWeapons;

    [HarmonyPrepare]
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPostfix]
    private static void Postfix(WeaponManager __instance, ref Loadout __result)
    {
        try
        {
            Aircraft aircraft = __instance.aircraft;
            if (!Uc48Template.Is(aircraft)) return;
            StandardLoadout preset = Uc48Weapons.ForAi(aircraft.definition, aircraft.NetworkHQ);
            if (preset != null) __result = preset.loadout.Clone();
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(Uc48AiPickPatch), e);
        }
    }
}

/// The donor's engine gauges look for its one engine and its one propeller by name.
[HarmonyPatch]
internal static class Uc48EngineTelemetryPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.EngineTelemetryStart;

    [HarmonyPrepare]
    private static bool Prepare() => TargetMethod() != null;

    // shortcut: one gauge for two engines, it reads the left one; the panel dials show both. Clone the gauge if players miss it.
    [HarmonyPrefix]
    private static void Prefix(EngineTelemetry __instance)
    {
        try
        {
            CombatHUD hud = SceneSingleton<CombatHUD>.i;
            if (__instance == null || hud == null || !Uc48Template.Is(hud.aircraft)) return;
            __instance.engineName = __instance.engineName.IndexOf("prop", StringComparison.OrdinalIgnoreCase) >= 0 ? "Prop_L" : "Nacelle_L";
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(Uc48EngineTelemetryPatch), e);
        }
    }
}
