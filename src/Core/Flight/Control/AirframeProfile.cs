using System;
using System.Collections.Generic;
using System.Reflection;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Core.Flight.Control
{
    internal enum AirframeClass { FixedWing, Rotary, Tiltwing }

    internal struct ProfileInputs
    {
        public string UnitName;
        public AirframeClass Class;
        public float GLimit, PidReferenceAirspeed, MaxSpeed, CornerSpeed, TakeoffSpeed, LandingSpeed;
        public float PublishedStallKmh, CruiseThrottle, MaxRadius;

        public float FbwMaxRollAngularVel, FbwGLimit, FbwCornerSpeed;

        public float HeloPitchRate, HeloYawRate, HeloRollRate, HeloGLimit, HoverCollective;

        public float SteerLockDeg, SteerRateDps, WheelbaseM, SpanM, LengthM;

        public float LiftStallSpeed;
    }

    internal sealed class AirframeProfile
    {
        public string Id = "generic";
        public AirframeClass Class = AirframeClass.FixedWing;
        public float StallSpeed = 55f, CornerSpeed = 170f, MaxSpeed = 300f, MilSpeed = 255f, RefAirspeed = 200f;

        public static float LiftStallCap = 2f;
        public float CruiseThrottle = 0.6f;
        public float GLimit = 9f, NegativeGLimit = 3f;

        public float RollRateMaxDps = 120f;
        public static float RollSeedCapDps = 120f;
        public float ClimbRateMax = 80f;
        public float BrakeDecel = 4f, AirbrakeDecel = 7f, ThrustAccelMax = 8f;
        public bool HasAfterburner = true;
        public float AfterburnerThrottle = 0.9f;
        public float MaxRadius = 8f;
        public float TauAlong = 6f, TauCross = 4f, TauVert = 5f, TauVel = 1.5f;
        public float RollGain = 2.5f;

        public float CruiseSpeed = 200f;

        public float MaxTiltDeg = 30f, HoverCollective = 0.5f, VerticalAccelMax = 3f;
        public float PitchRateMaxDps = 57f, YawRateMaxDps = 115f;

        public float ConversionLow = 50f, ConversionHigh = 65f;
        public static float ConversionLowFactor = 1.1f, ConversionHighFactor = 1.4f;
        public static float RotaryClimbRateMax = 8f;

        public float SteerLockDeg = 45f, SteerRateDps = 60f, WheelbaseM = 6f, SpanM = 12f, LengthM = 15f, TakeoffSpeed = 66f;
        public static float WheelbaseMin = 2f;

        public float MinimumSpeed(float loadFactor) => Class != AirframeClass.FixedWing
            ? 0f
            : StallSpeed * 1.2f * (float)System.Math.Sqrt(System.Math.Max(1f, loadFactor));

        public float WingMinimumSpeed(float loadFactor) => Class == AirframeClass.Rotary
            ? 0f
            : StallSpeed * 1.2f * (float)System.Math.Sqrt(System.Math.Max(1f, loadFactor));

        public float LiftLimitedG(float airspeed)
        {
            float r = airspeed / System.Math.Max(1f, StallSpeed);
            return r * r;
        }

        public AirframeProfile Clone() => (AirframeProfile)MemberwiseClone();

        public static AirframeProfile Derive(in ProfileInputs n)
        {
            var p = new AirframeProfile
            {
                Id = string.IsNullOrEmpty(n.UnitName) ? "generic" : n.UnitName,
                Class = n.Class,
            };
            if (n.PublishedStallKmh > 0f) p.StallSpeed = n.PublishedStallKmh / 3.6f;
            else if (n.LandingSpeed > 0f) p.StallSpeed = n.LandingSpeed / 1.3f;
            else if (n.TakeoffSpeed > 0f) p.StallSpeed = n.TakeoffSpeed / 1.15f;

            if (n.LiftStallSpeed > 0f && n.Class != AirframeClass.Rotary)
                p.StallSpeed = System.Math.Max(p.StallSpeed, System.Math.Min(n.LiftStallSpeed, LiftStallCap * p.StallSpeed));
            float corner = n.FbwCornerSpeed > 0f ? n.FbwCornerSpeed : n.CornerSpeed;
            if (corner > 0f) p.CornerSpeed = corner;
            if (n.MaxSpeed > 0f)
            {
                p.MaxSpeed = n.MaxSpeed;
                p.MilSpeed = n.MaxSpeed * 0.85f;
                p.ClimbRateMax = n.MaxSpeed * 0.3f;
            }
            p.RefAirspeed = n.PidReferenceAirspeed > 0f ? n.PidReferenceAirspeed : p.CornerSpeed;
            if (n.CruiseThrottle > 0f) p.CruiseThrottle = n.CruiseThrottle;
            float g = n.GLimit > 0f ? n.GLimit : p.GLimit;
            if (n.FbwGLimit > 0f) g = System.Math.Min(g, n.FbwGLimit);
            p.GLimit = g;
            if (n.FbwMaxRollAngularVel > 0f)
                p.RollRateMaxDps = System.Math.Min(RollSeedCapDps, 0.5f * n.FbwMaxRollAngularVel * Scalar.Rad2Deg);
            if (n.MaxRadius > 0f) p.MaxRadius = n.MaxRadius;
            p.CruiseSpeed = p.RefAirspeed;
            p.TakeoffSpeed = n.TakeoffSpeed > 0f ? n.TakeoffSpeed : 1.2f * p.StallSpeed;
            if (n.SteerLockDeg != 0f) p.SteerLockDeg = n.SteerLockDeg;
            if (n.SteerRateDps > 0f) p.SteerRateDps = n.SteerRateDps;
            if (n.WheelbaseM > 0f) p.WheelbaseM = System.Math.Max(WheelbaseMin, n.WheelbaseM);
            if (n.SpanM > 0f) p.SpanM = n.SpanM;
            if (n.LengthM > 0f) p.LengthM = n.LengthM;
            if (p.Class == AirframeClass.Rotary) DeriveRotary(p, n);
            if (p.Class == AirframeClass.Tiltwing)
            {
                p.ConversionLow = ConversionLowFactor * p.StallSpeed;
                p.ConversionHigh = ConversionHighFactor * p.StallSpeed;
            }
            return p;
        }

        public static float RotaryCruiseFraction = 0.5f;

        private static void DeriveRotary(AirframeProfile p, in ProfileInputs n)
        {
            p.CruiseSpeed = RotaryCruiseFraction * p.MaxSpeed;
            p.MilSpeed = p.MaxSpeed;
            p.HasAfterburner = false;
            p.ClimbRateMax = RotaryClimbRateMax;
            p.TauAlong = 4f;
            p.TauCross = 3f;
            p.TauVert = 3f;
            p.TauVel = 1.5f;
            p.RollRateMaxDps = 115f;
            if (n.HeloPitchRate > 0f) p.PitchRateMaxDps = n.HeloPitchRate * Scalar.Rad2Deg;
            if (n.HeloYawRate > 0f) p.YawRateMaxDps = n.HeloYawRate * Scalar.Rad2Deg;
            if (n.HeloRollRate > 0f) p.RollRateMaxDps = n.HeloRollRate * Scalar.Rad2Deg;
            if (n.HeloGLimit > 0f) p.GLimit = n.HeloGLimit;
            if (n.HoverCollective > 0f) p.HoverCollective = n.HoverCollective;
        }

        public List<string> ApplyOverrides(Dictionary<string, object> values)
        {
            var rejected = new List<string>();
            foreach (KeyValuePair<string, object> kv in values)
            {
                FieldInfo field = typeof(AirframeProfile).GetField(kv.Key,
                    BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
                if (field == null || !TryConvert(kv.Value, field.FieldType, out object value))
                {
                    rejected.Add(kv.Key);
                    continue;
                }
                field.SetValue(this, value);
            }
            return rejected;
        }

        private static bool TryConvert(object raw, Type type, out object value)
        {
            value = null;
            if (type == typeof(float))
            {
                if (raw is double d) value = (float)d;
                else if (raw is long l) value = (float)l;
            }
            else if (type == typeof(bool) && raw is bool b) value = b;
            else if (type == typeof(string) && raw is string s) value = s;
            else if (type.IsEnum && raw is string e && Enum.TryParse(type, e, true, out object parsed)) value = parsed;
            return value != null;
        }
    }
}
