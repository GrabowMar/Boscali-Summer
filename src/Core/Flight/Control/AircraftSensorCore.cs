using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Core.Flight.Control
{
    internal struct RawAircraftSample
    {
        public Vec3 Pos, Vel, Fwd, Up, Right, AngularVelocity, Wind;
        public float AirDensity, RadarAlt, GroundSpeed, Throttle;

        public float RotorRpm;
        public bool HasFbwGate;
        public float FbwGateMinSpeed, FbwGateMinRadarAlt;

        public bool FbwAlwaysOn;
    }

    internal sealed class AircraftSensorCore
    {
        public static float AccelTau = 0.05f;
        public static float FbwMinSpeed = 25f, FbwMinRadarAlt = 1f;

        private Vec3 lastVel, acc;
        private bool primed;

        public void Restart()
        {
            primed = false;
            acc = Vec3.Zero;
        }

        public AircraftState Read(in RawAircraftSample r, float dt)
        {
            if (!primed)
            {
                lastVel = r.Vel;
                primed = true;
            }
            if (dt > 0f)
            {
                Vec3 raw = (r.Vel - lastVel) / dt;
                acc += (raw - acc) * (1f - (float)System.Math.Exp(-dt / AccelTau));
                lastVel = r.Vel;
            }

            Vec3 air = r.Vel - r.Wind;
            float tas = air.Length, speed = r.Vel.Length;
            return new AircraftState
            {
                Pos = r.Pos, Vel = r.Vel, Acc = acc, Fwd = r.Fwd, Up = r.Up, Right = r.Right,
                BankDeg = BankOf(r.Fwd, r.Right),
                PitchDeg = Asin(r.Fwd.Y),
                GammaDeg = speed > 1f ? Asin(r.Vel.Y / speed) : 0f,
                SideslipDeg = tas > 1f ? Asin(Vec3.Dot(air, r.Right) / tas) : 0f,
                P = -r.AngularVelocity.Z * Scalar.Rad2Deg,
                Q = -r.AngularVelocity.X * Scalar.Rad2Deg,
                R = r.AngularVelocity.Y * Scalar.Rad2Deg,
                Tas = tas,
                Qbar = 0.5f * r.AirDensity * tas * tas,
                Nz = Vec3.Dot(acc, r.Up) / Scalar.G + r.Up.Y,
                RadarAlt = r.RadarAlt,
                Throttle = r.Throttle,
                RotorRpm = r.RotorRpm,
                FbwActive = r.FbwAlwaysOn || (r.HasFbwGate
                    ? r.GroundSpeed >= r.FbwGateMinSpeed && r.RadarAlt >= r.FbwGateMinRadarAlt
                    : r.GroundSpeed >= FbwMinSpeed && r.RadarAlt >= FbwMinRadarAlt),
                AirbrakeOpen = r.Throttle <= 0f && r.RadarAlt > 1f,
                Dt = dt,
            };
        }

        public static float BankOf(Vec3 fwd, Vec3 right)
        {
            Vec3 horizon = Vec3.Cross(Vec3.Up, fwd);
            if (horizon.SqrLength < 0.02f) return 0f;
            horizon = horizon.Normalized;
            return (float)System.Math.Atan2(Vec3.Dot(Vec3.Cross(right, horizon), fwd), Vec3.Dot(right, horizon)) * Scalar.Rad2Deg;
        }

        private static float Asin(float x) => (float)System.Math.Asin(Scalar.Clamp(x, -1f, 1f)) * Scalar.Rad2Deg;
    }
}
