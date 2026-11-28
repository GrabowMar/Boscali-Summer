using System;
using BoscaliSummer.Core.Flight.Control;

namespace BoscaliSummer.Core.Flight.Guidance
{
    internal enum ApDisengage : byte { None, Gloc, GearLow, Slow, Throttle }

    internal struct PilotInputs
    {
        public float Pitch, Roll, Yaw, Throttle;
        public bool Gloc, GearDown;
    }

    internal struct AutopilotTick
    {
        public bool WritePitch, WriteRoll, WriteYaw, WriteThrottle, Recaptured;
        public ApDisengage Disengaged;
    }

    internal sealed class AutopilotSession
    {
        public static float StickDeadzone = 0.08f, RecaptureSeconds = 0.4f, AltitudeRecaptureVs = 2f;
        public static float ThrottleDisengage = 0.05f, GearLowAgl = 20f, SlowFactor = 1.1f;

        public HoldSpec Spec;
        public bool LateralOverride { get; private set; }
        public bool VerticalOverride { get; private set; }
        private float lateralQuiet, verticalQuiet, throttleRef;
        private bool reseed;

        public bool Engaged => Spec.Lateral != LateralHold.None || Spec.Vertical != VerticalHold.None || Spec.Speed;

        public void SetLateral(LateralHold mode, in AircraftState s)
        {
            Spec.Lateral = mode;
            Spec.HeadingDeg = s.TrackDeg;
            LateralOverride = false;
            reseed = true;
        }

        public void SetVertical(VerticalHold mode, in AircraftState s)
        {
            Spec.Vertical = mode;
            Spec.AltitudeM = s.Pos.Y;
            Spec.VerticalSpeedMps = s.Vel.Y;
            VerticalOverride = false;
            reseed = true;
        }

        public void SetSpeed(bool on, in AircraftState s, float playerThrottle)
        {
            Spec.Speed = on;
            Spec.SpeedMps = s.Tas;
            throttleRef = playerThrottle;
            reseed = true;
        }

        public void Off()
        {
            Spec = default;
            LateralOverride = false;
            VerticalOverride = false;
        }

        public AutopilotTick Step(in AircraftState s, in PilotInputs pilot, float loadedMinimum, float dt)
        {
            var t = new AutopilotTick();
            if (!Engaged) return t;

            ApDisengage safety = pilot.Gloc ? ApDisengage.Gloc
                : pilot.GearDown && s.RadarAlt < GearLowAgl ? ApDisengage.GearLow
                : s.Eas < SlowFactor * loadedMinimum ? ApDisengage.Slow
                : ApDisengage.None;
            if (safety != ApDisengage.None)
            {
                Off();
                t.Disengaged = safety;
                return t;
            }

            t.Recaptured = reseed;
            reseed = false;

            if (Spec.Speed && System.Math.Abs(pilot.Throttle - throttleRef) > ThrottleDisengage)
            {
                Spec.Speed = false;
                t.Disengaged = ApDisengage.Throttle;
            }

            if (Spec.Lateral != LateralHold.None)
            {
                if (System.Math.Abs(pilot.Roll) > StickDeadzone || System.Math.Abs(pilot.Yaw) > StickDeadzone)
                {
                    LateralOverride = true;
                    lateralQuiet = 0f;
                }
                else if (LateralOverride)
                {
                    lateralQuiet += dt;
                    if (lateralQuiet >= RecaptureSeconds)
                    {
                        LateralOverride = false;
                        Spec.HeadingDeg = s.TrackDeg;
                        t.Recaptured = true;
                    }
                }
                t.WriteRoll = t.WriteYaw = !LateralOverride;
            }

            if (Spec.Vertical != VerticalHold.None)
            {
                if (System.Math.Abs(pilot.Pitch) > StickDeadzone)
                {
                    VerticalOverride = true;
                    verticalQuiet = 0f;
                }
                else if (VerticalOverride)
                {
                    verticalQuiet += dt;
                    bool settled = Spec.Vertical != VerticalHold.Altitude || System.Math.Abs(s.Vel.Y) < AltitudeRecaptureVs;
                    if (verticalQuiet >= RecaptureSeconds && settled)
                    {
                        VerticalOverride = false;
                        Spec.AltitudeM = s.Pos.Y;
                        Spec.VerticalSpeedMps = s.Vel.Y;
                        t.Recaptured = true;
                    }
                }
                t.WritePitch = !VerticalOverride;
            }

            t.WriteThrottle = Spec.Speed;
            return t;
        }
    }
}
