using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Wing.Domain.Combat
{
    internal static class ClearSix
    {
        public static float RearAngleDeg = 110f, RangeMetres = 6000f;

        public static bool OnSix(Vec3 toTarget, Vec3 leaderFwd, float range)
        {
            Vec3 h = toTarget.Horizontal, f = leaderFwd.Horizontal;
            if (h.SqrLength > range * range || h.SqrLength < 1f || f.SqrLength < 1e-6f) return false;
            return Vec3.Dot(h.Normalized, f.Normalized) < (float)Math.Cos(RearAngleDeg * Math.PI / 180.0);
        }
    }
}
