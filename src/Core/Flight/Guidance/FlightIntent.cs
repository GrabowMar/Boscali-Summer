using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Core.Flight.Guidance
{
    internal readonly struct RefState
    {
        public readonly Vec3 Pos, Vel, Acc;

        public RefState(Vec3 pos, Vec3 vel, Vec3 acc)
        {
            Pos = pos;
            Vel = vel;
            Acc = acc;
        }
    }

    internal readonly struct SpeedLimits
    {
        public readonly float Min, Max;
        public readonly bool AfterburnerAllowed, AirbrakeAllowed;

        public SpeedLimits(float min, float max, bool afterburnerAllowed, bool airbrakeAllowed)
        {
            Min = min;
            Max = max;
            AfterburnerAllowed = afterburnerAllowed;
            AirbrakeAllowed = airbrakeAllowed;
        }
    }

    internal struct FlightIntent
    {
        public RefState Ref;
        public SpeedLimits Limits;

        public float Precision;

        public float Aggression;

        public float Spacing;
        public float TerrainClearance;

        public bool HasHeading;
        public float HeadingDeg;
    }

    internal struct GuidanceCommand
    {
        public Vec3 Accel, VelCmd;
        public bool AfterburnerAllowed, AirbrakeAllowed;
        public bool HasHeading;
        public float HeadingDeg;
    }

    internal struct AttitudeCommand
    {
        public float BankDeg, Nz, EnergyRate;
        public bool AfterburnerAllowed, AirbrakeAllowed, Gcas;
    }
}
