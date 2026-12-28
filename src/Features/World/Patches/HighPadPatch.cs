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
/// On a map with caves, computer helicopters also follow CaveFlight routes instead of steering by the mountain's top.
/// </summary>
// shortcut: helicopters only; tiltwings steer by another rule, add AutopilotTiltwing.AutoAim when one has to land on a tower
[HarmonyPatch(typeof(AutopilotHelo), nameof(AutopilotHelo.AutoAim), typeof(GlobalPosition), typeof(float), typeof(Vector3), typeof(Vector3), typeof(bool))]
internal static class HighPadPatch
{
    private static bool Prefix(AutopilotHelo __instance, ref GlobalPosition toDestination, ref float altitudeHold, bool followTerrain)
    {
        try
        {
            Aircraft aircraft = __instance != null ? __instance.aircraft : null;
            // The game eases a new helicopter's aim point in from the map's centre: one heading away from there turned back first, and fell.
            if (aircraft != null && __instance.smoothedWaypoint == Vector3.zero)
                __instance.smoothedWaypoint = (aircraft.GlobalPosition() + aircraft.transform.forward * 700f).AsVector3();
            if (followTerrain && aircraft != null && Landing(aircraft))
                altitudeHold = HighPad.Hold(altitudeHold, toDestination.y, aircraft.GlobalPosition().y - aircraft.radarAlt);
        }
        catch (Exception e) { PatchGuard.Report("Maps.HighPad", e); }

        try
        {
            if (__instance != null && CaveFlight.Fly(__instance, ref toDestination, altitudeHold))
                return false;
        }
        catch (Exception e) { PatchGuard.Report("Maps.CaveFlight", e); }

        return true;
    }

    // Only on a map with bases off the ground: elsewhere a pad on a hill, seen from the sea, would count as a tower.
    internal static bool Landing(Aircraft aircraft) =>
        aircraft != null && MapCatalog.Loaded()?.Manifest.bases?.Length > 0 &&
        aircraft.pilots != null && aircraft.pilots.Length > 0 && aircraft.pilots[0] != null &&
        aircraft.pilots[0].currentState is AIHeloLandingState;
}

/// <summary>
/// Near its pad it slides in and climbs at once, and so into the deck's edge from below. For a high pad it waits 150 m out until it is well above it, slides in high and only lets down over the pad.
/// The waiting point stands still: the game's hover takes a moving one for a moving ship and drifts along with it.
/// Within 500 m of its pad inside a cave, a helicopter also follows CaveFlight around rock corners instead of hovering straight through rock.
/// </summary>
[HarmonyPatch(typeof(Autopilot), nameof(Autopilot.Hover))]
internal static class HighPadHoverPatch
{
    private static bool Prefix(Autopilot __instance, ref GlobalPosition destination, ref float altitudeHold, Vector3 aimDirection)
    {
        if (__instance is not AutopilotHelo helo || helo.aircraft == null) return true;

        try
        {
            if (HighPadPatch.Landing(helo.aircraft))
            {
                GlobalPosition at = helo.aircraft.GlobalPosition();
                float ground = at.y - helo.aircraft.radarAlt;
                float away = new Vector2(at.x - destination.x, at.z - destination.z).magnitude;
                if (destination.y - ground > HighPad.High && away >= 30f)
                {
                    altitudeHold = Mathf.Max(altitudeHold, 40f);
                    if (HighPad.Under(at.y, destination.y, away))
                    {
                        Vector3 outward = -aimDirection.normalized * 150f;
                        destination = new GlobalPosition(destination.x + outward.x, destination.y, destination.z + outward.z);
                    }
                }
            }
        }
        catch (Exception e) { PatchGuard.Report("Maps.HighPadHover", e); }

        try
        {
            if (CaveFlight.Routes() != null)
            {
                Vector3 from = helo.aircraft.transform.position;
                Vector3 to = destination.ToLocalPosition() + Vector3.up * 5f;
                if (new Vector2(to.x - from.x, to.z - from.z).sqrMagnitude >= 40f * 40f &&
                    Physics.Linecast(from, to, PhysicsLayers.StaticsMask))
                    return !CaveFlight.Fly(helo, ref destination, altitudeHold);
            }
        }
        catch (Exception e) { PatchGuard.Report("Maps.CaveHover", e); }

        return true;
    }
}
