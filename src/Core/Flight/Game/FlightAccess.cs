using System;
using System.Reflection;
using HarmonyLib;
using BepInEx.Logging;
using UnityEngine;

namespace BoscaliSummer.Core.Flight.Game
{
    internal static class FlightAccess
    {
        private static AccessTools.FieldRef<ControlsFilter.FlyByWire, float> fbwMaxRollRef, fbwGLimitRef, fbwCornerRef;
        private static AccessTools.FieldRef<ControlsFilter, float> filterMinSpeedRef, filterMinAltRef;
        private static AccessTools.FieldRef<Aircraft, Vector3> windRef;
        private static AccessTools.FieldRef<PilotBaseState, Pilot> statePilotRef;
        private static AccessTools.FieldRef<PilotPlayerState, float> pilotStrengthRef;

        private static FieldInfo heloFbwField, heloMaxAngularVelField, heloGLimitField, hoverControllerField, hoverThrottleField;

        public static bool FlyByWireAvailable { get; private set; }
        public static bool FbwGateAvailable { get; private set; }
        public static bool WindAvailable { get; private set; }
        public static bool PilotStateAvailable { get; private set; }
        public static bool HeloFlyByWireAvailable { get; private set; }
        public static bool HoverThrottleAvailable { get; private set; }

        private static bool initialised;

        public static void Initialise(ManualLogSource log)
        {
            if (initialised) return;
            initialised = true;
            try
            {
                fbwMaxRollRef = Field<ControlsFilter.FlyByWire, float>("maxRollAngularVel");
                fbwGLimitRef = Field<ControlsFilter.FlyByWire, float>("gLimitPositive");
                fbwCornerRef = Field<ControlsFilter.FlyByWire, float>("cornerSpeed");
                FlyByWireAvailable = true;
            }
            catch (Exception e)
            {
                log.LogWarning("Fly-by-wire fields unreadable (" + e.Message + "); profiles use AircraftParameters only.");
            }
            try
            {
                filterMinSpeedRef = Field<ControlsFilter, float>("minSpeed");
                filterMinAltRef = Field<ControlsFilter, float>("minAlt");
                FbwGateAvailable = true;
            }
            catch (Exception e)
            {
                log.LogWarning("Controls filter gate unreadable (" + e.Message + "); fly-by-wire assumed from 25 m/s and 1 m.");
            }
            try
            {
                windRef = Field<Aircraft, Vector3>("windVelocity");
                WindAvailable = true;
            }
            catch (Exception e)
            {
                log.LogWarning("Aircraft wind unreadable (" + e.Message + "); airspeed ignores wind.");
            }
            try
            {
                heloFbwField = Required(typeof(HeloControlsFilter), "heloFlyByWire");
                heloMaxAngularVelField = Required(heloFbwField.FieldType, "maxAngularVel", typeof(Vector3));
                heloGLimitField = Required(heloFbwField.FieldType, "gLimit", typeof(float));
                HeloFlyByWireAvailable = true;
            }
            catch (Exception e)
            {
                log.LogWarning("Helicopter fly-by-wire unreadable (" + e.Message + "); rotary profiles use defaults.");
            }
            try
            {
                hoverControllerField = Required(typeof(global::Autopilot), "hoverController");
                hoverThrottleField = Required(hoverControllerField.FieldType, "hoverThrottle", typeof(float));
                HoverThrottleAvailable = true;
            }
            catch (Exception e)
            {
                log.LogWarning("Hover throttle unreadable (" + e.Message + "); rotary hover trim starts at 0.5.");
            }
            try
            {
                gearSteeringField = Required(typeof(LandingGear), "steering", typeof(bool));
                gearBrakedField = Required(typeof(LandingGear), "braked", typeof(bool));
                gearLockField = Required(typeof(LandingGear), "steeringLock", typeof(float));
                gearRateField = Required(typeof(LandingGear), "steeringSpeed", typeof(float));
                LandingGearAvailable = true;
            }
            catch (Exception e)
            {
                log.LogWarning("Landing gear unreadable (" + e.Message + "); ground steering uses defaults.");
            }
            try
            {
                statePilotRef = Field<PilotBaseState, Pilot>("pilot");
                pilotStrengthRef = Field<PilotPlayerState, float>("pilotStrength");
                PilotStateAvailable = true;
            }
            catch (Exception e)
            {
                log.LogWarning("Player state unreadable (" + e.Message + "); the player autopilot is disabled.");
            }
        }

        public static Vector3 WindOf(Aircraft a) => WindAvailable ? windRef(a) : Vector3.zero;

        private static FieldInfo gearSteeringField, gearBrakedField, gearLockField, gearRateField;
        public static bool LandingGearAvailable { get; private set; }

        public static bool TryReadLandingGear(Aircraft a, out float lockDeg, out float rateDps, out float wheelbase)
        {
            lockDeg = rateDps = wheelbase = 0f;
            if (!LandingGearAvailable) return false;
            LandingGear steer = null;
            float brakedZ = 0f;
            int braked = 0;
            foreach (LandingGear g in a.GetComponentsInChildren<LandingGear>(true))
            {
                float z = a.transform.InverseTransformPoint(g.transform.position).z;
                if (steer == null && (bool)gearSteeringField.GetValue(g)) steer = g;
                if ((bool)gearBrakedField.GetValue(g))
                {
                    brakedZ += z;
                    braked++;
                }
            }
            if (steer == null) return false;
            lockDeg = (float)gearLockField.GetValue(steer);
            rateDps = (float)gearRateField.GetValue(steer);
            if (braked > 0) wheelbase = System.Math.Abs(a.transform.InverseTransformPoint(steer.transform.position).z - brakedZ / braked);
            return true;
        }

        public static bool TryReadHeloFlyByWire(Aircraft a, out Vector3 maxAngularVel, out float gLimit)
        {
            maxAngularVel = Vector3.zero;
            gLimit = 0f;
            if (!HeloFlyByWireAvailable || !(a.GetControlsFilter() is HeloControlsFilter filter)) return false;
            object fbw = heloFbwField.GetValue(filter);
            if (fbw == null) return false;
            maxAngularVel = (Vector3)heloMaxAngularVelField.GetValue(fbw);
            gLimit = (float)heloGLimitField.GetValue(fbw);
            return true;
        }

        public static bool TryReadHoverThrottle(Aircraft a, out float hoverThrottle)
        {
            hoverThrottle = 0f;
            global::Autopilot autopilot = HoverThrottleAvailable ? a.autopilot : null;
            object controller = autopilot != null ? hoverControllerField.GetValue(autopilot) : null;
            if (controller == null) return false;
            hoverThrottle = (float)hoverThrottleField.GetValue(controller);
            return hoverThrottle > 0.05f && hoverThrottle < 0.95f;
        }

        private static AccessTools.FieldRef<TClass, TField> Field<TClass, TField>(string name) =>
            AccessTools.FieldRefAccess<TClass, TField>(Required(typeof(TClass), name));

        private static FieldInfo Required(Type type, string name, Type fieldType = null)
        {
            FieldInfo f = AccessTools.Field(type, name) ?? throw new MissingFieldException(type.Name, name);
            if (fieldType != null && f.FieldType != fieldType)
                throw new MissingFieldException($"{type.Name}.{name} is {f.FieldType.Name}, expected {fieldType.Name}");
            return f;
        }

        public static bool TryReadFlyByWire(Aircraft a, out float maxRollAngularVel, out float gLimit, out float cornerSpeed)
        {
            maxRollAngularVel = gLimit = cornerSpeed = 0f;
            ControlsFilter filter = FlyByWireAvailable ? a.GetControlsFilter() : null;
            ControlsFilter.FlyByWire fbw = filter != null ? filter.GetFlyByWire() : null;
            if (fbw == null) return false;
            maxRollAngularVel = fbwMaxRollRef(fbw);
            gLimit = fbwGLimitRef(fbw);
            cornerSpeed = fbwCornerRef(fbw);
            return true;
        }

        public static bool TryReadFbwGate(Aircraft a, out float minSpeed, out float minAlt)
        {
            minSpeed = minAlt = 0f;
            ControlsFilter filter = FbwGateAvailable ? a.GetControlsFilter() : null;
            if (filter == null) return false;
            minSpeed = filterMinSpeedRef(filter);
            minAlt = filterMinAltRef(filter);
            return true;
        }

        public static Pilot PilotOf(PilotBaseState state) => PilotStateAvailable ? statePilotRef(state) : null;

        public static float PilotStrength(PilotPlayerState state) => PilotStateAvailable ? pilotStrengthRef(state) : 1f;
    }
}
