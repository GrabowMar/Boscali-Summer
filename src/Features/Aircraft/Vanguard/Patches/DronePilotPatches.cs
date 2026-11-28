using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Features.Vanguard.Presentation;
using BoscaliSummer.Features.Vanguard.Runtime;

namespace BoscaliSummer.Features.Vanguard.Patches
{
    [HarmonyPatch]

    [HarmonyAfter("com.marci.boscalisummer.module.autopilot")]
    internal static class DronePilotAxesPatch
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(PilotPlayerState), nameof(PilotPlayerState.FixedUpdateState), new[] { typeof(Pilot) });
        private static bool Prepare() => TargetMethod() != null && DronePilot.Supported;

        private static bool Prefix(Pilot pilot)
        {
            DronePilot station = DronePilot.Active;
            if (station == null || !station.Holds(pilot)) return true;
            try { station.HoldAircraft(); return false; }
            catch (Exception error) { PatchGuard.Report(nameof(DronePilotAxesPatch), error); station.Release(); return true; }
        }
    }

    [HarmonyPatch]
    internal static class DronePilotActionsPatch
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(PilotPlayerState), nameof(PilotPlayerState.UpdateState), new[] { typeof(Pilot) });
        private static bool Prepare() => TargetMethod() != null && DronePilot.Supported;

        private static bool Prefix(Pilot pilot)
        {
            DronePilot station = DronePilot.Active;
            return station == null || !station.Holds(pilot);
        }
    }

    [HarmonyPatch]
    internal static class DronePilotSteeringPatch
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(Missile), "Steering");
        private static bool Prepare() => TargetMethod() != null && DronePilot.Supported;

        private static bool Prefix(Missile __instance, ref Vector3 ___inputs, ref Vector3 ___localAngularVel)
        {
            try { return !DronePilot.ApplySteering(__instance, ref ___inputs, ref ___localAngularVel); }
            catch (Exception error) { PatchGuard.Report(nameof(DronePilotSteeringPatch), error); return true; }
        }
    }
}
