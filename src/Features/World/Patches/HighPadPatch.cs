using System;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.World.Domain;
using BoscaliSummer.Features.World.Runtime;

namespace BoscaliSummer.Features.World.Patches;

/// <summary>
/// On its way to a landing pad a computer-flown helicopter holds 45 m over the ground below it and only looks at the pad's height within 200 m of it.
/// A pad on a tower is never within 200 m of the ground, so it circled below for good. Here the 45 m count from the pad when that is far above the ground.
/// </summary>
// shortcut: helicopters only; tiltwings steer by another rule, add AutopilotTiltwing.AutoAim when one has to land on a tower
[HarmonyPatch(typeof(AutopilotHelo), nameof(AutopilotHelo.AutoAim), typeof(GlobalPosition), typeof(float), typeof(Vector3), typeof(Vector3), typeof(bool))]
internal static class HighPadPatch
{
    private static void Prefix(AutopilotHelo __instance, GlobalPosition toDestination, ref float altitudeHold, bool followTerrain)
    {
        try
        {
            Aircraft aircraft = __instance.aircraft;
            if (!followTerrain || !Landing(aircraft)) return;
            altitudeHold = HighPad.Hold(altitudeHold, toDestination.y, aircraft.GlobalPosition().y - aircraft.radarAlt);
        }
        catch (Exception e) { PatchGuard.Report("Maps.HighPad", e); }
    }

    // Only on a map with bases off the ground: elsewhere a pad on a hill, seen from the sea, would count as a tower.
    internal static bool Landing(Aircraft aircraft) => MapCatalog.Loaded()?.Manifest.bases?.Length > 0 && aircraft.pilots.Length > 0 && aircraft.pilots[0].currentState is AIHeloLandingState;
}

/// <summary>
/// Near its pad it slides in and climbs at once, and so into the deck's edge from below. For a high pad it waits 150 m out until it is well above it, slides in high and only lets down over the pad.
/// The waiting point stands still: the game's hover takes a moving one for a moving ship and drifts along with it.
/// </summary>
[HarmonyPatch(typeof(Autopilot), nameof(Autopilot.Hover))]
internal static class HighPadHoverPatch
{
    private static void Prefix(Autopilot __instance, ref GlobalPosition destination, ref float altitudeHold, Vector3 aimDirection)
    {
        try
        {
            if (__instance is not AutopilotHelo helo || !HighPadPatch.Landing(helo.aircraft)) return;
            GlobalPosition at = helo.aircraft.GlobalPosition();
            float ground = at.y - helo.aircraft.radarAlt, away = new Vector2(at.x - destination.x, at.z - destination.z).magnitude;
            if (destination.y - ground <= HighPad.High || away < 30f) return;
            altitudeHold = Mathf.Max(altitudeHold, 40f);
            if (!HighPad.Under(at.y, destination.y, away)) return;
            Vector3 outward = -aimDirection.normalized * 150f;                    // the way it came: the approach is flown along the pad's own direction
            destination = new GlobalPosition(destination.x + outward.x, destination.y, destination.z + outward.z);
        }
        catch (Exception e) { PatchGuard.Report("Maps.HighPadHover", e); }
    }
}
