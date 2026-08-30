using BepInEx.Logging;
using UnityEngine;

namespace BoscaliSummer.Core.Flight.Game
{
    internal static class FlightAccess
    {
        // Kept as a no-op: feature modules still call it.
        public static void Initialise(ManualLogSource log) { }

        public static Vector3 WindOf(Aircraft a) => a.windVelocity;

        public static bool TryReadLandingGear(Aircraft a, out float lockDeg, out float rateDps, out float wheelbase)
        {
            lockDeg = rateDps = wheelbase = 0f;
            LandingGear steer = null;
            float brakedZ = 0f;
            int braked = 0;
            foreach (LandingGear g in a.GetComponentsInChildren<LandingGear>(true))
            {
                float z = a.transform.InverseTransformPoint(g.transform.position).z;
                if (steer == null && g.steering) steer = g;
                if (g.braked)
                {
                    brakedZ += z;
                    braked++;
                }
            }
            if (steer == null) return false;
            lockDeg = steer.steeringLock;
            rateDps = steer.steeringSpeed;
            if (braked > 0) wheelbase = System.Math.Abs(a.transform.InverseTransformPoint(steer.transform.position).z - brakedZ / braked);
            return true;
        }

        public static bool TryReadHeloFlyByWire(Aircraft a, out Vector3 maxAngularVel, out float gLimit)
        {
            maxAngularVel = Vector3.zero;
            gLimit = 0f;
            if (!(a.GetControlsFilter() is HeloControlsFilter filter)) return false;
            HeloControlsFilter.HeloFlyByWire fbw = filter.heloFlyByWire;
            if (fbw == null) return false;
            maxAngularVel = fbw.maxAngularVel;
            gLimit = fbw.gLimit;
            return true;
        }

        public static bool TryReadHoverThrottle(Aircraft a, out float hoverThrottle)
        {
            hoverThrottle = 0f;
            global::Autopilot autopilot = a.autopilot;
            global::Autopilot.HoverController controller = autopilot != null ? autopilot.hoverController : null;
            if (controller == null) return false;
            hoverThrottle = controller.hoverThrottle;
            return hoverThrottle > 0.05f && hoverThrottle < 0.95f;
        }

        public static bool TryReadFlyByWire(Aircraft a, out float maxRollAngularVel, out float gLimit, out float cornerSpeed)
        {
            maxRollAngularVel = gLimit = cornerSpeed = 0f;
            ControlsFilter filter = a.GetControlsFilter();
            ControlsFilter.FlyByWire fbw = filter != null ? filter.GetFlyByWire() : null;
            if (fbw == null) return false;
            maxRollAngularVel = fbw.maxRollAngularVel;
            gLimit = fbw.gLimitPositive;
            cornerSpeed = fbw.cornerSpeed;
            return true;
        }

        public static bool TryReadFbwGate(Aircraft a, out float minSpeed, out float minAlt)
        {
            minSpeed = minAlt = 0f;
            ControlsFilter filter = a.GetControlsFilter();
            if (filter == null) return false;
            minSpeed = filter.minSpeed;
            minAlt = filter.minAlt;
            return true;
        }

        public static Pilot PilotOf(PilotBaseState state) => state.pilot;

        public static float PilotStrength(PilotPlayerState state) => state.pilotStrength;
    }
}
