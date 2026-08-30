using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Core.Flight.Control
{
    internal struct AircraftState
    {
        public Vec3 Pos, Vel, Acc;
        public Vec3 Fwd, Up, Right;
        public float BankDeg, PitchDeg, GammaDeg, SideslipDeg;
        public float P, Q, R;
        public float Tas, Qbar, Nz, RadarAlt, Throttle, Dt;
        public bool FbwActive, AirbrakeOpen;

        public float RotorRpm;

        public float Speed => Vel.Length;

        public float Eas => (float)System.Math.Sqrt(2f * System.Math.Max(0f, Qbar) / Isa.SeaLevelDensity);
        public float TrackDeg => Vec3.HeadingDeg(Vel);

        public float EnergyRate
        {
            get
            {
                float v = Vel.Length;
                if (v < 1f) return Vel.Y;
                return v * Vec3.Dot(Acc, Vel / v) / Scalar.G + Vel.Y;
            }
        }
    }
}
