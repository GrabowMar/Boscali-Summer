using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Core.Flight.Guidance
{
    internal static class AccelMapping
    {
        public static float MinLiftForBank = 0.2f;

        public static AttitudeCommand Map(in GuidanceCommand cmd, Vec3 velocity, float previousBankDeg)
        {
            var result = new AttitudeCommand
            {
                BankDeg = previousBankDeg,
                Nz = 1f,
                AfterburnerAllowed = cmd.AfterburnerAllowed,
                AirbrakeAllowed = cmd.AirbrakeAllowed,
            };
            float speed = velocity.Length;
            if (speed < 1f) return result;

            Vec3 v = velocity / speed;
            Vec3 total = cmd.Accel + Vec3.Up * Scalar.G;
            Vec3 lift = total - v * Vec3.Dot(total, v);
            result.Nz = lift.Length / Scalar.G;

            Vec3 right = Vec3.Cross(Vec3.Up, v);
            if (right.SqrLength > 1e-6f)
            {
                right = right.Normalized;
                Vec3 up = Vec3.Cross(v, right);
                float lateral = Vec3.Dot(lift, right), vertical = System.Math.Max(0f, Vec3.Dot(lift, up));
                result.Nz = (float)System.Math.Sqrt(lateral * lateral + vertical * vertical) / Scalar.G;
                if (result.Nz >= MinLiftForBank)
                    result.BankDeg = (float)System.Math.Atan2(lateral, vertical) * Scalar.Rad2Deg;
            }
            result.EnergyRate = speed * Vec3.Dot(cmd.Accel, v) / Scalar.G + cmd.VelCmd.Y;
            return result;
        }
    }
}
