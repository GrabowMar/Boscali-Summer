using System;
using System.Collections.Generic;
using System.Reflection;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using HarmonyLib;
using NuclearOption.PhysicalHUD;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Patches;

// The CH-56 needs the same five of the game's methods for its two rotors: its own patches are in Ch56LoadoutPatches.cs.

[HarmonyPatch]
internal static class Rh68RotorPhysicsPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.RotorShaftRotorPhysics;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static void Prefix(RotorShaft __instance, out Rh68RotorToken __state)
    {
        __state = default;
        try
        {
            if (__instance != null && Rh68Template.Is(__instance.aircraft) && __instance.aircraft.TryGetComponent(out Rh68Propulsion drive))
                __state = drive.BeginRotorStep(__instance);
        }
        catch (Exception ex) { PatchGuard.Report(nameof(Rh68RotorPhysicsPatch) + ".Prefix", ex); }
    }

    [HarmonyPostfix]
    private static void Postfix(RotorShaft __instance, Rh68RotorToken __state)
    {
        try
        {
            if (__state.Drive == null) return;
            // The game lets a stopped rotor creep just below zero, and Unity warns of the sound's pitch at every step.
            if (__instance.angularSpeed < 0f) __instance.angularSpeed = 0f;
            __state.Drive.EndRotorStep(__instance, in __state);
        }
        catch (Exception ex) { PatchGuard.Report(nameof(Rh68RotorPhysicsPatch) + ".Postfix", ex); }
    }
}

[HarmonyPatch]
internal static class Rh68PhysicalRpmGaugePatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.PhysicalRpmGaugeInitialize;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPostfix]
    private static void Postfix(PhysicalRPMGauge __instance, Aircraft aircraft)
    {
        try
        {
            if (__instance == null || !Rh68Template.Is(aircraft)) return;
            __instance.engineSources = new List<IEngine>();
            __instance.rotorSources = new List<RotorShaft>();
            // From aircraft.engines: a player's parts, the rotor included, are not below the aircraft's own transform.
            foreach (IEngine engine in aircraft.engines)
            {
                if (engine is not RotorShaft shaft || shaft == null) continue;
                __instance.engineSources.Add(shaft);
                __instance.rotorSources.Add(shaft);
            }
            __instance.maxRpm = Rh68Specs.RotorRpm * 1.06f;
            __instance.rpmWarningThreshold = Rh68Specs.RotorRpm * .88f;
        }
        catch (Exception ex) { PatchGuard.Report(nameof(Rh68PhysicalRpmGaugePatch), ex); }
    }
}

[HarmonyPatch]
internal static class Rh68RpmGaugePatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.RpmGaugeInitialize;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPostfix]
    private static void Postfix(RPMGauge __instance, Aircraft aircraft)
    {
        try
        {
            if (__instance == null || !Rh68Template.Is(aircraft)) return;
            __instance.sources = new List<IEngine>();
            foreach (IEngine engine in aircraft.engines)
                if (engine is RotorShaft shaft && shaft != null) __instance.sources.Add(shaft);
            __instance.maxRPM = Rh68Specs.RotorRpm * 1.06f;
            __instance.warningThreshold = Rh68Specs.RotorRpm * .88f;
        }
        catch (Exception ex) { PatchGuard.Report(nameof(Rh68RpmGaugePatch), ex); }
    }
}

/// <summary>The donor's tactical screen looks its engine gauges up by name among damage parts; the second rotor of the UH-90 is not here.</summary>
[HarmonyPatch]
internal static class Rh68EngineTelemetryPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.EngineTelemetryStart;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static bool Prefix(EngineTelemetry __instance)
    {
        try
        {
            CombatHUD hud = SceneSingleton<CombatHUD>.i;
            if (__instance == null || hud == null || !Rh68Template.Is(hud.aircraft)) return true;
            IEngine engine = Find(hud.aircraft.engineStates, __instance.engineName) ?? Find(hud.aircraft.engines, __instance.engineName);
            if (engine == null)
            {
                __instance.gameObject.SetActive(false);
                return false;
            }
            // The game's Start keeps an engine it finds set, and listens only to one it looked up itself.
            __instance.engineInterface = engine;
            engine.OnEngineDisable += __instance.EngineTelemetry_OnEngineFailure;
            engine.OnEngineDamage += __instance.EngineTelemetry_OnEngineDamage;
        }
        catch (Exception ex) { PatchGuard.Report(nameof(Rh68EngineTelemetryPatch), ex); }
        return true;
    }

    private static IEngine Find(IEnumerable<IEngine> engines, string name)
    {
        foreach (IEngine engine in engines)
            if (engine is Component part && part != null && part.name == name) return engine;
        return null;
    }
}

/// <summary>The blades pass low over the V-tail and the intakes: only what is not this aircraft may break them.</summary>
[HarmonyPatch]
internal static class Rh68BladeStrikePatch
{
    private static readonly RaycastHit[] Hits = new RaycastHit[16];
    private static readonly int Mask =
        ~((int)PhysicsLayers.ExclusionZonesMask | (int)PhysicsLayers.IgnoreCollisionsMask | (int)PhysicsLayers.MusicAreaMask);

    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.SwashRotorCheckCollisions;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static bool Prefix(SwashRotor __instance, ref bool __result)
    {
        try
        {
            if (__instance == null || !Rh68Template.Is(__instance.aircraft)) return true;
            Transform span = __instance.span;
            float length = __instance.length;
            __result = false;
            if (span == null || length <= .05f) return false;
            if (Datum.WaterPlane().Raycast(new Ray(span.position, span.forward), out float enter) && enter > 0f && enter < length) return true;
            int count = Physics.RaycastNonAlloc(span.position, span.forward, Hits, length, Mask);
            for (int i = 0; i < count; i++)
            {
                Collider hit = Hits[i].collider;
                if (hit == null || hit.transform.IsChildOf(__instance.aircraft.transform)) continue;
                UnitPart part = hit.GetComponentInParent<UnitPart>();
                if (part == null || part.parentUnit != __instance.aircraft) return true;
            }
            return false;
        }
        catch (Exception ex)
        {
            PatchGuard.Report(nameof(Rh68BladeStrikePatch), ex);
            return true;
        }
    }
}
