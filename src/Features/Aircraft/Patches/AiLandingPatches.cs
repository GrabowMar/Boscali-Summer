using BoscaliSummer.Features.Airframes.Runtime;
using HarmonyLib;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Patches;

// The game's landing pattern suits aircraft that pull 9 g: it points the nose at a spot a few seconds ahead, however steep the dive or the climb.
// These three carry little wing: they fly well below their nose and cannot pull out of that dive in time.
[HarmonyPatch(typeof(AutopilotPlane), nameof(AutopilotPlane.AutoAim))]
internal static class VtolLandingAimPatch
{
    private const float FinalLength = 4500f;

    internal static bool Flies(Aircraft aircraft) => aircraft.definition.jsonKey is SkylarkTemplate.Key or Sv78Template.Key or Rh68Template.Key or Tr59Template.Key
        && aircraft.Player == null && aircraft.pilots.Length > 0;

    private static void Prefix(Aircraft ___aircraft, ref GlobalPosition toDestination, ref bool aimVelocity, ref float bankAllowed, ref bool followTerrain, ref float altitudeHold, bool ___engineDamage)
    {
        if (!Flies(___aircraft)) return;

        // Banked further the wing does not carry them, and the Skylark rolls so fast that it would fly on its back at treetop height.
        float bank = ___aircraft.definition.jsonKey switch { Sv78Template.Key => Sv78Propulsion.AiBankLimit, Rh68Template.Key => Rh68Propulsion.AiBankLimit, Tr59Template.Key => Tr59Propulsion.AiBankLimit, _ => 60f };
        bankAllowed = Mathf.Min(bankAllowed, bank);

        // What the wing cannot stop near the ground the rotors and fans catch, so that nobody lands at more than 3 m/s down.
        Vector3 velocity = ___aircraft.rb.linearVelocity;
        float height = ___aircraft.radarAlt, maxSink = 3f + height * .2f, tooFast = -velocity.y - maxSink;
        bool power = !___engineDamage && ___aircraft.GetFuelLevel() > 0f;
        if (tooFast > 0f && height is > .5f and < 100f && power)
            ___aircraft.rb.AddForce(Vector3.up * (Mathf.Min(tooFast * 1.2f, 14f) * ___aircraft.GetMass()));

        if (___aircraft.pilots[0].currentState is not AIPilotLandingState landing || landing.landingMode == AIPilotLandingState.LandingMode.Aborting_Landing) return;
        ControlInputs inputs = ___aircraft.GetInputs();
        GlobalPosition from = ___aircraft.GlobalPosition();
        if (landing.landingMode == AIPilotLandingState.LandingMode.Touched_Down)
        {
            // The game brakes with the nose held up: that lifts these off again. The wheels alone take a kilometre, so the rotors and fans help.
            aimVelocity = height > .5f;
            toDestination.y = aimVelocity ? from.y - 4f : from.y;
            Vector3 rolling = velocity - landing.runwayUsage.Runway.GetVelocity();
            if (!aimVelocity && inputs.brake > .5f && rolling.magnitude > 12f)
                ___aircraft.rb.AddForce(rolling.normalized * (-4f * ___aircraft.GetMass()));
            return;
        }
        bool pattern = landing.landingMode is AIPilotLandingState.LandingMode.Joining_Pattern or AIPilotLandingState.LandingMode.Turning_to_Final;
        aimVelocity = true;
        // Down at 20 degrees from high up, at 12 lower down and level at the runway.
        float slope = Mathf.Min(Mathf.Lerp(.22f, .36f, Mathf.InverseLerp(200f, 800f, height)), maxSink / Mathf.Max(___aircraft.speed, 30f));
        var heading = new Vector3(velocity.x, 0f, velocity.z);
        Vector3 left = landing.runwayUsage.GetTouchdownPoint() - from, way = toDestination - from;
        if (pattern)
        {
            Vector3 line = landing.runwayUsage.GetDirection(), along = new Vector3(line.x, 0f, line.z).normalized, right = Vector3.Cross(Vector3.up, along);
            float toGo = Vector3.Dot(left, along), side = -Vector3.Dot(left, right), off = Mathf.Abs(side);
            float circle = Mathf.Max(heading.sqrMagnitude, 8000f) / (9.81f * Mathf.Tan(bank * Mathf.Deg2Rad));
            float room = off * 1.2f + 1500f;
            // Out beside the runway's line until there is room, round, and in along it. The way it flies already decides in between.
            bool inbound = toGo > (Vector3.Dot(heading, along) > 0f ? room : Mathf.Max(FinalLength, room) + 2f * circle);
            if (inbound && toGo < FinalLength && off < toGo * .12f && Vector3.Angle(heading, along) < 12f) landing.SwitchMode(AIPilotLandingState.LandingMode.Stabilized_Approach);
            way = inbound ? along * Mathf.Max(2f * circle, off * 1.2f) - right * side
                : right * (Mathf.Sign(side) * 2.2f * circle - side) - along * Mathf.Max(2f * circle, Mathf.Abs(2.2f * circle - off) * .8f);
            float turn = Vector3.SignedAngle(heading, way, Vector3.up);
            if (Mathf.Abs(turn) > 150f) turn = ___aircraft.transform.right.y > 0f ? -70f : 70f;
            way = Quaternion.AngleAxis(Mathf.Clamp(turn, -70f, 70f), Vector3.up) * heading.normalized;
            // On the runway's glide path, but clear of the hills, and no steeper than the slope: the game wants the height to hold this far ahead.
            followTerrain = true;
            float ahead = Mathf.Max(___aircraft.speed, 100f) * 54f / ___aircraft.GetAircraftParameters().aircraftGLimit;
            altitudeHold = Mathf.Max(100f, left.y + height + .06f * Mathf.Clamp(toGo, 0f, FinalLength) + (inbound ? 0f : 60f), height - ahead * Mathf.Min(slope, .15f));
        }
        else
        {
            // The game brakes with nozzles swung down and the power up. That only pushes these: too fast means no power,
            // but never below the speed the wing needs, nor while the stick is already at the stop.
            float wingSpeed = ___aircraft.definition.jsonKey switch { Sv78Template.Key => 92f, Rh68Template.Key => 85f, Tr59Template.Key => 86f, _ => 78f };
            if (inputs.customAxis1 < .1f && ___aircraft.speed > wingSpeed && inputs.pitch > -.8f) inputs.throttle = 0f;
            // Past the touchdown point the game turns back at it or floats off. Go around, or set down straight ahead when already low or without power.
            if (Vector3.Dot(heading, left) < 0f)
            {
                if (height > 40f && power) landing.SwitchMode(AIPilotLandingState.LandingMode.Aborting_Landing);
                way = heading - Vector3.up * heading.magnitude;
            }
            way.y = Mathf.Max(way.y, -new Vector2(way.x, way.z).magnitude * slope);
        }
        // Only the direction counts, but a spot off to the side and closer than 2 km sends the autopilot into a climb.
        toDestination = from + way * Mathf.Max(1f, 2100f / Mathf.Max(way.magnitude, 1f));
    }
}

// The game goes straight in as soon as the nose points at the runway, from any side, and lines up on the way. These three turn too wide for that:
// they cross the edge at an angle and roll off the side, or meet a building next to it. So only in line with the runway.
[HarmonyPatch(typeof(AIPilotLandingState), nameof(AIPilotLandingState.SwitchMode))]
internal static class VtolFinalPatch
{
    private static bool Prefix(AIPilotLandingState.LandingMode newMode, Aircraft ___aircraft, Airbase.Runway.RunwayUsage ___runwayUsage)
    {
        if (newMode != AIPilotLandingState.LandingMode.Stabilized_Approach || !VtolLandingAimPatch.Flies(___aircraft)) return true;
        Vector3 left = ___runwayUsage.GetTouchdownPoint() - ___aircraft.GlobalPosition(), along = ___runwayUsage.GetDirection();
        return Vector2.Angle(new Vector2(left.x, left.z), new Vector2(along.x, along.z)) < 8f;
    }
}

// The game's flare aims above the horizon. The Nightjar's big wing takes that for a climb: back up to 6 m, and from there it fell on its legs at 8 m/s.
[HarmonyPatch(typeof(AutopilotPlane), nameof(AutopilotPlane.AutoAim))]
internal static class NightjarFlarePatch
{
    private static void Prefix(Aircraft ___aircraft, ref GlobalPosition toDestination)
    {
        if (___aircraft.radarAlt > 15f || ___aircraft.definition.jsonKey != NightjarTemplate.Key || ___aircraft.Player != null || ___aircraft.pilots.Length == 0
            || ___aircraft.pilots[0].currentState is not AIPilotLandingState { landingMode: AIPilotLandingState.LandingMode.Stabilized_Approach }) return;
        GlobalPosition from = ___aircraft.GlobalPosition();
        Vector3 way = toDestination - from;
        toDestination.y = Mathf.Min(toDestination.y, from.y - .01f * new Vector2(way.x, way.z).magnitude);
    }
}

// In the pattern and on a go-around the game sets power and nozzles after the autopilot has filtered them.
[HarmonyPatch(typeof(AIPilotLandingState), nameof(AIPilotLandingState.FixedUpdateState))]
internal static class VtolLandingPowerPatch
{
    private static void Postfix(AIPilotLandingState __instance, Aircraft ___aircraft)
    {
        if (!VtolLandingAimPatch.Flies(___aircraft)) return;
        // It asks for up to 200 m/s far out. At that speed their turns take 3 km.
        ControlInputs inputs = ___aircraft.GetInputs();
        if (__instance.landingMode is AIPilotLandingState.LandingMode.Joining_Pattern or AIPilotLandingState.LandingMode.Turning_to_Final)
            inputs.throttle = Mathf.Min(inputs.throttle, Mathf.Clamp01(.5f - (___aircraft.speed - 1.1f * ___aircraft.GetAircraftParameters().cornerSpeed) * .05f));
        // Past the Skylark's own rule too: flat fans at three quarters power push the nose down harder than the tail can hold it up.
        if (___aircraft.TryGetComponent(out SkylarkFlightMode mode)) mode.HoldAiFans();
    }
}
