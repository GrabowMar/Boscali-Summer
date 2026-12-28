using System;
using System.Reflection;
using BoscaliSummer.Core.Ai.Flight.Game;
using BoscaliSummer.Features.Airframes.Presentation;
using HarmonyLib;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Patches;

/// <summary>
/// Lets the rudder pedals steer the Nightjar while taxiing with mouse flight on: the rudder replaces the summed stick and
/// pedal input once moved; local player's aircraft only.
/// </summary>
[HarmonyPatch]
[HarmonyAfter(Plugin.PluginGuid + ".module.cockpit")]
internal static class NightjarTaxiSteeringPatch
{
    private static MethodBase TargetMethod() => GameRefs.TheaterAndAiRefs.PilotPlayerStatePlayerAxisControls;
    private static bool Prepare() => TargetMethod() != null;

    private static void Postfix(PilotPlayerState __instance)
    {
        try
        {
            if (!PlayerSettings.virtualJoystickEnabled || !GameManager.flightControlsEnabled) return;
            Pilot pilot = FlightAccess.PilotOf(__instance);
            Aircraft aircraft = pilot != null ? pilot.aircraft : null;
            if (aircraft == null || !GameManager.IsLocalAircraft(aircraft) ||
                !aircraft.TryGetComponent(out NightjarCockpit deck) || !deck.IsTaxiing()) return;
            if (aircraft.disabled || aircraft.cockpit == null || aircraft.cockpit.IsDetached() ||
                DynamicMap.mapMaximized || RadialMenuMain.IsInUse() || FlightAccess.PilotStrength(__instance) < .2f ||
                CockpitState.Autopilot.Engaged || CockpitState.Autopilot.LandingEngaged) return;

            // The game sums virtual stick X and rudder near the runway. A parked stick can
            // cancel the opposite pedal. Keep mouse steering when the rudder is idle.
            float rudder = __instance.player.GetAxis("Yaw");
            if (Mathf.Abs(rudder) > .05f)
                __instance.yawInput = aircraft.GetInputs().yaw = rudder;
        }
        catch (Exception ex) { PatchGuard.Report(nameof(NightjarTaxiSteeringPatch), ex); }
    }
}
