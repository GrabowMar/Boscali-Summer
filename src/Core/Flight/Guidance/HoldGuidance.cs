using System;
using BoscaliSummer.Core.Flight.Control;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Core.Flight.Guidance
{
    internal enum LateralHold : byte { None, Level, Heading, Nav }
    internal enum VerticalHold : byte { None, Altitude, VerticalSpeed }

#pragma warning disable CS0649

    internal struct HoldSpec
    {
        public LateralHold Lateral;
        public VerticalHold Vertical;
        public bool Speed;
        public float HeadingDeg, AltitudeM, VerticalSpeedMps, SpeedMps;

        public float BankCapDeg;
    }
#pragma warning restore CS0649

    internal static class HoldGuidance
    {
        public static float HeadingGain = 0.5f;
        public static float AltitudeGain = 0.2f;
        public static float CaptureG = 0.3f;
        public static float VerticalTau = 2f, SpeedTau = 5f;

        public static GuidanceCommand Evaluate(in HoldSpec h, in AircraftState s, AirframeProfile p)
        {
            float speed = System.Math.Max(1f, s.Speed);
            Vec3 horizontal = s.Vel.Horizontal.Normalized;
            if (horizontal.SqrLength < 0.5f) horizontal = s.Fwd.Horizontal.Normalized;
            if (horizontal.SqrLength < 0.5f) horizontal = Vec3.Forward;
            Vec3 right = Vec3.Cross(Vec3.Up, horizontal).Normalized;
            Vec3 accel = Vec3.Zero;

            if (h.Lateral == LateralHold.Heading || h.Lateral == LateralHold.Nav)
            {
                float cap = h.BankCapDeg > 0f ? h.BankCapDeg : 30f;
                float maxRate = Scalar.G * (float)System.Math.Tan(cap * Scalar.Deg2Rad) / speed;
                float error = Scalar.Wrap180(h.HeadingDeg - s.TrackDeg);
                float rate = Scalar.Clamp(HeadingGain * error * Scalar.Deg2Rad, -maxRate, maxRate);
                accel += right * (speed * rate);
            }

            float vyCmd = s.Vel.Y;
            if (h.Vertical == VerticalHold.Altitude)
            {
                float dh = h.AltitudeM - s.Pos.Y;
                float capture = (float)System.Math.Sqrt(2f * Scalar.G * CaptureG * System.Math.Abs(dh));
                vyCmd = Scalar.Clamp(Scalar.Clamp(AltitudeGain * dh, -capture, capture), -p.ClimbRateMax, p.ClimbRateMax);
            }
            else if (h.Vertical == VerticalHold.VerticalSpeed)
                vyCmd = Scalar.Clamp(h.VerticalSpeedMps, -p.ClimbRateMax, p.ClimbRateMax);
            accel += Vec3.Up * ((vyCmd - s.Vel.Y) / VerticalTau);

            float targetSpeed = h.Speed ? h.SpeedMps : s.Tas;
            if (h.Speed)
                accel += horizontal * Scalar.Clamp((h.SpeedMps - s.Tas) / SpeedTau, -p.BrakeDecel, p.ThrustAccelMax);

            return new GuidanceCommand
            {
                Accel = accel,
                VelCmd = horizontal * targetSpeed + Vec3.Up * vyCmd,
                AfterburnerAllowed = false,
                AirbrakeAllowed = true,
            };
        }
    }
}
